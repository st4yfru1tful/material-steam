using System.Globalization;
using MaterialSteam.Core;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;
using MaterialSteam.Steam.ValveKeyValues;

namespace MaterialSteam.Steam.Services;

public sealed class SteamScreenshotService(ValveKeyValuesParser? parser = null) : ISteamScreenshotService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
    };

    private readonly ValveKeyValuesParser _parser = parser ?? new ValveKeyValuesParser();

    public async Task<IReadOnlyList<SteamScreenshot>> DiscoverScreenshotsAsync(
        SteamInstallation installation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(installation);
        if (!Directory.Exists(installation.UserDataDirectory))
        {
            return [];
        }

        var screenshots = new List<SteamScreenshot>();
        IEnumerable<string> userDirectories;
        try
        {
            userDirectories = Directory.EnumerateDirectories(installation.UserDataDirectory).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        foreach (var userDirectory in userDirectories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!uint.TryParse(Path.GetFileName(userDirectory), NumberStyles.None, CultureInfo.InvariantCulture, out var accountId))
            {
                continue;
            }

            var remoteRoot = Path.Combine(userDirectory, "760", "remote");
            if (!Directory.Exists(remoteRoot))
            {
                continue;
            }

            var metadata = await ReadMetadataAsync(userDirectory, remoteRoot, cancellationToken).ConfigureAwait(false);
            foreach (var appDirectory in EnumerateDirectoriesSafely(remoteRoot))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!uint.TryParse(Path.GetFileName(appDirectory), NumberStyles.None, CultureInfo.InvariantCulture, out var appId))
                {
                    continue;
                }

                var screenshotDirectory = Path.Combine(appDirectory, "screenshots");
                foreach (var imagePath in EnumerateFilesSafely(screenshotDirectory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!SupportedExtensions.Contains(Path.GetExtension(imagePath)))
                    {
                        continue;
                    }

                    var normalizedImagePath = Path.GetFullPath(imagePath);
                    metadata.TryGetValue(normalizedImagePath, out var details);
                    var fallbackThumbnail = Path.Combine(screenshotDirectory, "thumbnails", Path.GetFileName(imagePath));

                    screenshots.Add(new SteamScreenshot(
                        accountId,
                        appId,
                        normalizedImagePath,
                        details?.ThumbnailPath ?? (File.Exists(fallbackThumbnail) ? fallbackThumbnail : null),
                        details?.CapturedAt ?? GetFileTimestamp(imagePath),
                        details?.Width,
                        details?.Height,
                        details?.IsImported ?? false,
                        details?.Permissions));
                }
            }
        }

        return screenshots
            .OrderByDescending(screenshot => screenshot.CapturedAt)
            .ThenBy(screenshot => screenshot.ImagePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<IReadOnlyDictionary<string, ScreenshotMetadata>> ReadMetadataAsync(
        string userDirectory,
        string remoteRoot,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(userDirectory, "760", "screenshots.vdf");
        var result = new Dictionary<string, ScreenshotMetadata>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
        {
            return result;
        }

        try
        {
            var text = await SteamFileReader.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var screenshotsRoot = _parser.Parse(text).GetObject("screenshots");
            if (screenshotsRoot is null)
            {
                return result;
            }

            foreach (var accountGroup in screenshotsRoot)
            {
                if (string.Equals(accountGroup.Key, "shortcutnames", StringComparison.OrdinalIgnoreCase) ||
                    accountGroup.Value is not ValveKeyValueObject entries)
                {
                    continue;
                }

                foreach (var entry in entries)
                {
                    if (entry.Value is not ValveKeyValueObject details ||
                        details.GetString("filename") is not { } relativeImage ||
                        !TryResolveSteamRelativePath(remoteRoot, relativeImage, out var imagePath))
                    {
                        continue;
                    }

                    string? thumbnailPath = null;
                    if (details.GetString("thumbnail") is { } relativeThumbnail &&
                        TryResolveSteamRelativePath(remoteRoot, relativeThumbnail, out var resolvedThumbnail) &&
                        File.Exists(resolvedThumbnail))
                    {
                        thumbnailPath = resolvedThumbnail;
                    }

                    result[imagePath] = new ScreenshotMetadata(
                        thumbnailPath,
                        ParseUnixTime(details.GetString("creation")),
                        ParseInt32(details.GetString("width")),
                        ParseInt32(details.GetString("height")),
                        details.GetString("imported") == "1",
                        ParseInt32(details.GetString("Permissions")));
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ValveKeyValuesParseException)
        {
            // Image enumeration remains useful if Steam's optional index is unavailable.
        }

        return result;
    }

    private static bool TryResolveSteamRelativePath(string remoteRoot, string value, out string path) =>
        PathSafety.TryResolveChildPath(
            remoteRoot,
            value.Replace('/', Path.DirectorySeparatorChar),
            out path);

    private static IEnumerable<string> EnumerateDirectoriesSafely(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.EnumerateDirectories(path).ToArray() : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> EnumerateFilesSafely(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly).ToArray() : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static DateTimeOffset? GetFileTimestamp(string path)
    {
        try
        {
            return File.GetCreationTimeUtc(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? ParseInt32(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

    private static DateTimeOffset? ParseUnixTime(string? value)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private sealed record ScreenshotMetadata(
        string? ThumbnailPath,
        DateTimeOffset? CapturedAt,
        int? Width,
        int? Height,
        bool IsImported,
        int? Permissions);
}
