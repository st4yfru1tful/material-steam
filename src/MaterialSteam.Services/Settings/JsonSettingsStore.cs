using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MaterialSteam.Services.Settings;

/// <summary>
/// Persists a settings document with serialized access and atomic replacement.
/// A malformed document is preserved next to the original before defaults are
/// returned, so one bad write can never prevent application startup.
/// </summary>
public sealed class JsonSettingsStore<T> where T : class
{
    private static readonly JsonSerializerOptions DefaultSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly Func<T> _defaultFactory;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonSettingsStore(
        string path,
        Func<T> defaultFactory,
        JsonSerializerOptions? serializerOptions = null,
        ILogger<JsonSettingsStore<T>>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(defaultFactory);

        _path = Path.GetFullPath(path);
        _defaultFactory = defaultFactory;
        _serializerOptions = serializerOptions ?? DefaultSerializerOptions;
        _logger = logger ?? NullLogger<JsonSettingsStore<T>>.Instance;
    }

    public async Task<T> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path))
            {
                return _defaultFactory();
            }

            try
            {
                await using var stream = new FileStream(
                    _path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    bufferSize: 16 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                return await JsonSerializer.DeserializeAsync<T>(stream, _serializerOptions, cancellationToken)
                    .ConfigureAwait(false) ?? _defaultFactory();
            }
            catch (JsonException exception)
            {
                var recoveryPath = BuildRecoveryPath();
                _logger.LogWarning(exception, "Settings file was malformed; preserving it at {RecoveryPath}", recoveryPath);
                TryPreserveMalformedFile(recoveryPath);
                return _defaultFactory();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(T settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? temporaryPath = null;
        try
        {
            var directory = Path.GetDirectoryName(_path)
                ?? throw new InvalidOperationException("Settings path has no parent directory.");
            Directory.CreateDirectory(directory);

            temporaryPath = Path.Combine(directory, $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 16 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, settings, _serializerOptions, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporaryPath, _path, overwrite: true);
            temporaryPath = null;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                TryDelete(temporaryPath);
            }

            _gate.Release();
        }
    }

    private string BuildRecoveryPath()
    {
        var directory = Path.GetDirectoryName(_path)!;
        var fileName = Path.GetFileNameWithoutExtension(_path);
        var extension = Path.GetExtension(_path);
        return Path.Combine(directory, $"{fileName}.invalid-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmssfff}{extension}");
    }

    private void TryPreserveMalformedFile(string recoveryPath)
    {
        try
        {
            File.Move(_path, recoveryPath, overwrite: false);
        }
        catch (IOException exception)
        {
            _logger.LogDebug(exception, "Could not preserve malformed settings file");
        }
        catch (UnauthorizedAccessException exception)
        {
            _logger.LogDebug(exception, "Could not preserve malformed settings file");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
