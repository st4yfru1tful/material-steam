using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using MaterialSteam.Services.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MaterialSteam.Services.Metadata;

/// <summary>
/// Best-effort adapter for Steam's public Store appdetails response. The endpoint
/// is deliberately isolated behind an interface because Valve does not promise a
/// stable client contract for it. Failures return a stale cache entry when possible.
/// </summary>
public sealed class SteamStoreMetadataProvider : ISteamStoreMetadataProvider
{
    private readonly HttpClient _httpClient;
    private readonly MetadataCacheRepository _cache;
    private readonly SteamStoreMetadataProviderOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _requestGate;

    public SteamStoreMetadataProvider(
        HttpClient httpClient,
        MetadataCacheRepository cache,
        SteamStoreMetadataProviderOptions? options = null,
        TimeProvider? timeProvider = null,
        ILogger<SteamStoreMetadataProvider>? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _options = options ?? new SteamStoreMetadataProviderOptions();
        _options.Validate();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<SteamStoreMetadataProvider>.Instance;
        _requestGate = new SemaphoreSlim(_options.MaxConcurrentRequests, _options.MaxConcurrentRequests);
    }

    public async Task<SteamStoreMetadataResult?> GetAsync(
        uint appId,
        bool allowNetwork = true,
        CancellationToken cancellationToken = default)
    {
        StorageConversions.ValidateAppId(appId);
        var now = _timeProvider.GetUtcNow();
        var cached = await _cache.GetAsync(appId, cancellationToken).ConfigureAwait(false);
        if (cached is not null && cached.ExpiresUtc > now && TryParse(cached.PayloadJson, appId, out var freshMetadata))
        {
            return new SteamStoreMetadataResult(freshMetadata, IsFromCache: true, IsStale: false, cached.FetchedUtc);
        }

        if (!allowNetwork)
        {
            return ToStaleResult(cached, appId);
        }

        await _requestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another caller may have refreshed the same app while this request waited.
            cached = await _cache.GetAsync(appId, cancellationToken).ConfigureAwait(false);
            now = _timeProvider.GetUtcNow();
            if (cached is not null && cached.ExpiresUtc > now && TryParse(cached.PayloadJson, appId, out freshMetadata))
            {
                return new SteamStoreMetadataResult(freshMetadata, IsFromCache: true, IsStale: false, cached.FetchedUtc);
            }

            try
            {
                var payload = await FetchPayloadAsync(appId, cancellationToken).ConfigureAwait(false);
                if (payload is null || !TryParse(payload, appId, out var metadata))
                {
                    return ToStaleResult(cached, appId);
                }

                var fetchedUtc = _timeProvider.GetUtcNow();
                await _cache.UpsertAsync(
                    new MetadataCacheEntry(appId, payload, fetchedUtc, fetchedUtc + _options.CacheLifetime),
                    cancellationToken).ConfigureAwait(false);
                return new SteamStoreMetadataResult(metadata, IsFromCache: false, IsStale: false, fetchedUtc);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Steam Store metadata request timed out for app {AppId}", appId);
                return ToStaleResult(cached, appId);
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "Steam Store metadata request failed for app {AppId}", appId);
                return ToStaleResult(cached, appId);
            }
            catch (JsonException exception)
            {
                _logger.LogWarning(exception, "Steam Store returned malformed metadata for app {AppId}", appId);
                return ToStaleResult(cached, appId);
            }
            catch (InvalidDataException exception)
            {
                _logger.LogWarning(exception, "Steam Store metadata response was rejected for app {AppId}", appId);
                return ToStaleResult(cached, appId);
            }
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private async Task<string?> FetchPayloadAsync(uint appId, CancellationToken cancellationToken)
    {
        var requestUri = BuildRequestUri(appId);
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("MaterialSteam/1.0");

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is { } length && length > _options.MaxResponseBytes)
        {
            throw new InvalidDataException("Steam Store metadata response exceeded the configured size limit.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var bytes = await ReadWithLimitAsync(stream, _options.MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(bytes);
        var appIdKey = appId.ToString(CultureInfo.InvariantCulture);
        if (!document.RootElement.TryGetProperty(appIdKey, out var envelope)
            || !envelope.TryGetProperty("success", out var success)
            || success.ValueKind != JsonValueKind.True
            || !envelope.TryGetProperty("data", out var data))
        {
            return null;
        }

        return data.GetRawText();
    }

    private Uri BuildRequestUri(uint appId)
    {
        var builder = new UriBuilder(_options.Endpoint)
        {
            Query = $"appids={appId.ToString(CultureInfo.InvariantCulture)}&cc={Uri.EscapeDataString(_options.CountryCode)}&l={Uri.EscapeDataString(_options.Language)}",
        };
        return builder.Uri;
    }

    private SteamStoreMetadataResult? ToStaleResult(MetadataCacheEntry? cached, uint appId)
    {
        if (cached is null || !TryParse(cached.PayloadJson, appId, out var metadata))
        {
            return null;
        }

        return new SteamStoreMetadataResult(metadata, IsFromCache: true, IsStale: true, cached.FetchedUtc);
    }

    private bool TryParse(string payload, uint requestedAppId, out SteamStoreMetadata metadata)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            var appId = TryGetUInt32(root, "steam_appid") ?? requestedAppId;
            if (appId != requestedAppId || !TryGetString(root, "name", out var name) || string.IsNullOrWhiteSpace(name))
            {
                metadata = null!;
                return false;
            }

            var releaseDate = root.TryGetProperty("release_date", out var releaseElement)
                ? releaseElement
                : default;
            var price = ParsePrice(root);
            metadata = new SteamStoreMetadata(
                appId,
                name,
                GetOptionalString(root, "type"),
                GetOptionalString(root, "short_description"),
                GetOptionalUri(root, "header_image"),
                GetOptionalUri(root, "capsule_image"),
                GetOptionalUri(root, "background"),
                new Uri($"https://store.steampowered.com/app/{appId.ToString(CultureInfo.InvariantCulture)}/", UriKind.Absolute),
                GetOptionalBoolean(root, "is_free"),
                price,
                ParsePlatforms(root),
                releaseDate.ValueKind == JsonValueKind.Object ? GetOptionalString(releaseDate, "date") : null,
                releaseDate.ValueKind == JsonValueKind.Object && GetOptionalBoolean(releaseDate, "coming_soon"),
                GetStringArray(root, "developers"),
                GetStringArray(root, "publishers"),
                GetDescriptionArray(root, "genres"),
                GetDescriptionArray(root, "categories"));
            return true;
        }
        catch (JsonException exception)
        {
            _logger.LogDebug(exception, "Could not parse cached Steam Store metadata for app {AppId}", requestedAppId);
            metadata = null!;
            return false;
        }
    }

    private static SteamStorePrice? ParsePrice(JsonElement root)
    {
        if (!root.TryGetProperty("price_overview", out var price) || price.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var currency = GetOptionalString(price, "currency");
        var initial = TryGetInt64(price, "initial");
        var final = TryGetInt64(price, "final");
        if (currency is null || initial is null || final is null)
        {
            return null;
        }

        return new SteamStorePrice(
            currency,
            initial.Value,
            final.Value,
            TryGetInt32(price, "discount_percent") ?? 0,
            GetOptionalString(price, "initial_formatted"),
            GetOptionalString(price, "final_formatted"));
    }

    private static SteamPlatformSupport ParsePlatforms(JsonElement root)
    {
        if (!root.TryGetProperty("platforms", out var platforms) || platforms.ValueKind != JsonValueKind.Object)
        {
            return new SteamPlatformSupport(false, false, false);
        }

        return new SteamPlatformSupport(
            GetOptionalBoolean(platforms, "windows"),
            GetOptionalBoolean(platforms, "mac"),
            GetOptionalBoolean(platforms, "linux"));
    }

    private static IReadOnlyList<string> GetStringArray(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        return array.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();
    }

    private static IReadOnlyList<string> GetDescriptionArray(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        return array.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.Object)
            .Select(item => GetOptionalString(item, "description"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();
    }

    private static Uri? GetOptionalUri(JsonElement root, string propertyName)
    {
        var value = GetOptionalString(root, propertyName);
        return value is not null
            && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                ? uri
                : null;
    }

    private static string? GetOptionalString(JsonElement root, string propertyName) =>
        TryGetString(root, propertyName, out var value) ? value : null;

    private static bool TryGetString(JsonElement root, string propertyName, out string? value)
    {
        if (root.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String)
        {
            value = property.GetString();
            return true;
        }

        value = null;
        return false;
    }

    private static bool GetOptionalBoolean(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.True;

    private static uint? TryGetUInt32(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var property) && property.TryGetUInt32(out var value) ? value : null;

    private static int? TryGetInt32(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var property) && property.TryGetInt32(out var value) ? value : null;

    private static long? TryGetInt64(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var property) && property.TryGetInt64(out var value) ? value : null;

    private static async Task<byte[]> ReadWithLimitAsync(
        Stream source,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        using var destination = new MemoryStream();
        var buffer = new byte[32 * 1024];
        long total = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return destination.ToArray();
            }

            total += read;
            if (total > maximumBytes)
            {
                throw new InvalidDataException("Steam Store metadata response exceeded the configured size limit.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }
}
