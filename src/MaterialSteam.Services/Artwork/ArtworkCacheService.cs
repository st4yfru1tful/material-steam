using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using MaterialSteam.Services.Paths;
using MaterialSteam.Services.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MaterialSteam.Services.Artwork;

public sealed record CachedArtwork(
    Uri SourceUri,
    string LocalPath,
    bool IsStale,
    DateTimeOffset CachedUtc,
    string? ContentType);

/// <summary>
/// Downloads official Steam artwork into a bounded local cache. Requests are
/// conditionally revalidated, globally throttled, and fall back to stale files
/// when the network is unavailable.
/// </summary>
public sealed class ArtworkCacheService
{
    private readonly HttpClient _httpClient;
    private readonly ArtworkCacheRepository _repository;
    private readonly AppDataPaths _paths;
    private readonly ArtworkCacheOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _downloadGate;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _keyedGates = new(StringComparer.Ordinal);

    public ArtworkCacheService(
        HttpClient httpClient,
        ArtworkCacheRepository repository,
        AppDataPaths paths,
        ArtworkCacheOptions? options = null,
        TimeProvider? timeProvider = null,
        ILogger<ArtworkCacheService>? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _options = options ?? new ArtworkCacheOptions();
        _options.Validate();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ArtworkCacheService>.Instance;
        _downloadGate = new SemaphoreSlim(_options.MaxConcurrentDownloads, _options.MaxConcurrentDownloads);
    }

    public async Task<CachedArtwork?> GetOrDownloadAsync(
        Uri sourceUri,
        TimeSpan? lifetime = null,
        CancellationToken cancellationToken = default)
    {
        ValidateSourceUri(sourceUri);
        var effectiveLifetime = lifetime ?? _options.DefaultLifetime;
        if (effectiveLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime));
        }

        _paths.EnsureCreated();
        var cacheKey = ComputeCacheKey(sourceUri);
        var keyedGate = _keyedGates.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await keyedGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _timeProvider.GetUtcNow();
            var existing = await _repository.GetAsync(cacheKey, cancellationToken).ConfigureAwait(false);
            if (existing is not null && File.Exists(existing.LocalPath) && existing.ExpiresUtc > now)
            {
                await _repository.TouchAsync(cacheKey, now, cancellationToken).ConfigureAwait(false);
                return ToResult(existing, isStale: false);
            }

            await _downloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await DownloadCoreAsync(
                    cacheKey,
                    sourceUri,
                    existing,
                    now,
                    effectiveLifetime,
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _downloadGate.Release();
            }
        }
        finally
        {
            keyedGate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        _paths.EnsureCreated();
        foreach (var entry in await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            TryDeleteCacheFile(entry.LocalPath);
        }

        foreach (var file in Directory.EnumerateFiles(_paths.ArtworkCacheDirectory, "*", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            TryDeleteCacheFile(file);
        }

        await _repository.ClearAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> TrimToSizeAsync(long maximumBytes, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        var entries = await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var files = entries
            .Select(entry => (Entry: entry, Size: TryGetFileLength(entry.LocalPath)))
            .Where(item => item.Size >= 0)
            .ToList();
        var totalBytes = files.Sum(item => item.Size);

        foreach (var item in files)
        {
            if (totalBytes <= maximumBytes)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (TryDeleteCacheFile(item.Entry.LocalPath))
            {
                totalBytes -= item.Size;
                await _repository.DeleteAsync(item.Entry.CacheKey, cancellationToken).ConfigureAwait(false);
            }
        }

        return totalBytes;
    }

    private async Task<CachedArtwork?> DownloadCoreAsync(
        string cacheKey,
        Uri sourceUri,
        ArtworkCacheEntry? existing,
        DateTimeOffset now,
        TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, sourceUri);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/*"));
            request.Headers.UserAgent.ParseAdd("MaterialSteam/1.0");
            var hasExistingFile = existing is not null && File.Exists(existing.LocalPath);
            if (hasExistingFile
                && existing?.ETag is { } etag
                && EntityTagHeaderValue.TryParse(etag, out var entityTag))
            {
                request.Headers.IfNoneMatch.Add(entityTag);
            }

            if (hasExistingFile && existing?.LastModifiedUtc is { } lastModifiedUtc)
            {
                request.Headers.IfModifiedSince = lastModifiedUtc;
            }

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotModified && existing is not null && File.Exists(existing.LocalPath))
            {
                var refreshed = existing with
                {
                    ExpiresUtc = now + lifetime,
                    LastAccessedUtc = now,
                };
                await _repository.UpsertAsync(refreshed, cancellationToken).ConfigureAwait(false);
                return ToResult(refreshed, isStale: false);
            }

            response.EnsureSuccessStatusCode();
            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (contentType is null || !contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Artwork response had unsupported content type '{contentType ?? "<missing>"}'.");
            }

            if (response.Content.Headers.ContentLength is > 0 and var length && length > _options.MaxDownloadBytes)
            {
                throw new InvalidDataException("Artwork response exceeded the configured size limit.");
            }

            var extension = GetExtension(contentType);
            var finalPath = Path.Combine(_paths.ArtworkCacheDirectory, cacheKey + extension);
            var temporaryPath = finalPath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await CopyWithLimitAsync(source, temporaryPath, _options.MaxDownloadBytes, cancellationToken).ConfigureAwait(false);
                File.Move(temporaryPath, finalPath, overwrite: true);
            }
            finally
            {
                TryDeleteFile(temporaryPath);
            }

            if (existing is not null && !Path.GetFullPath(existing.LocalPath).Equals(
                    Path.GetFullPath(finalPath), StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteCacheFile(existing.LocalPath);
            }

            var entry = new ArtworkCacheEntry(
                cacheKey,
                sourceUri,
                finalPath,
                contentType,
                response.Headers.ETag?.ToString(),
                response.Content.Headers.LastModified,
                now,
                now + lifetime,
                now);
            await _repository.UpsertAsync(entry, cancellationToken).ConfigureAwait(false);
            return ToResult(entry, isStale: false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Artwork request timed out for {ArtworkHost}", sourceUri.Host);
            return ExistingOrNull(existing);
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "Artwork request failed for {ArtworkHost}", sourceUri.Host);
            return ExistingOrNull(existing);
        }
        catch (IOException exception)
        {
            _logger.LogWarning(exception, "Artwork could not be cached from {ArtworkHost}", sourceUri.Host);
            return ExistingOrNull(existing);
        }
        catch (InvalidDataException exception)
        {
            _logger.LogWarning(exception, "Artwork response was rejected from {ArtworkHost}", sourceUri.Host);
            return ExistingOrNull(existing);
        }
        catch (UnauthorizedAccessException exception)
        {
            _logger.LogWarning(exception, "Artwork cache was not writable for {ArtworkHost}", sourceUri.Host);
            return ExistingOrNull(existing);
        }
    }

    private CachedArtwork? ExistingOrNull(ArtworkCacheEntry? existing) =>
        existing is not null && File.Exists(existing.LocalPath) ? ToResult(existing, isStale: true) : null;

    private static CachedArtwork ToResult(ArtworkCacheEntry entry, bool isStale) =>
        new(entry.SourceUri, entry.LocalPath, isStale, entry.CachedUtc, entry.ContentType);

    private void ValidateSourceUri(Uri sourceUri)
    {
        ArgumentNullException.ThrowIfNull(sourceUri);
        if (!sourceUri.IsAbsoluteUri)
        {
            throw new ArgumentException("Artwork source URI must be absolute.", nameof(sourceUri));
        }

        var validScheme = sourceUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || (_options.AllowHttp && sourceUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));
        if (!validScheme)
        {
            throw new ArgumentException("Artwork source URI must use HTTPS.", nameof(sourceUri));
        }

        var allowed = _options.AllowedHostSuffixes.Any(suffix =>
            sourceUri.Host.Equals(suffix, StringComparison.OrdinalIgnoreCase)
            || sourceUri.Host.EndsWith('.' + suffix.TrimStart('.'), StringComparison.OrdinalIgnoreCase));
        if (!allowed)
        {
            throw new ArgumentException("Artwork source host is not allow-listed.", nameof(sourceUri));
        }
    }

    private static string ComputeCacheKey(Uri sourceUri)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sourceUri.AbsoluteUri));
        return Convert.ToHexStringLower(bytes);
    }

    private static string GetExtension(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        _ => throw new InvalidDataException($"Artwork content type '{contentType}' is not supported."),
    };

    private static async Task CopyWithLimitAsync(
        Stream source,
        string destinationPath,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        await using var destination = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maximumBytes)
            {
                throw new InvalidDataException("Artwork response exceeded the configured size limit.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private bool TryDeleteCacheFile(string path)
    {
        if (!IsWithinArtworkCache(path))
        {
            _logger.LogWarning("Refused to delete artwork outside the cache root: {ArtworkPath}", path);
            return false;
        }

        return TryDeleteFile(path);
    }

    private bool IsWithinArtworkCache(string path)
    {
        var relative = Path.GetRelativePath(_paths.ArtworkCacheDirectory, Path.GetFullPath(path));
        return !Path.IsPathRooted(relative)
            && !relative.Equals("..", StringComparison.Ordinal)
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static long TryGetFileLength(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : -1;
        }
        catch (IOException)
        {
            return -1;
        }
        catch (UnauthorizedAccessException)
        {
            return -1;
        }
    }
}
