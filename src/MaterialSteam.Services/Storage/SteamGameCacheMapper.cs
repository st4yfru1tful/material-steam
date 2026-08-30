using MaterialSteam.Models;

namespace MaterialSteam.Services.Storage;

public static class SteamGameCacheMapper
{
    public static GameCacheEntry ToCacheEntry(
        this SteamAppManifest manifest,
        DateTimeOffset cachedUtc,
        int? playtimeMinutes = null,
        string? metadataJson = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var sizeOnDisk = manifest.SizeOnDiskBytes > long.MaxValue
            ? long.MaxValue
            : (long)manifest.SizeOnDiskBytes;

        return new GameCacheEntry(
            manifest.AppId,
            manifest.Name,
            manifest.InstallPath,
            manifest.LibraryPath,
            sizeOnDisk,
            manifest.LastUpdatedAt,
            manifest.LastPlayedAt,
            playtimeMinutes,
            manifest.Status is not (SteamInstallationStatus.NotInstalled or SteamInstallationStatus.Unknown),
            manifest.IsInstallDirectoryAvailable,
            metadataJson,
            cachedUtc);
    }
}
