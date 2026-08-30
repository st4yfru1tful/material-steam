using System.Globalization;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;
using MaterialSteam.Steam.ValveKeyValues;

namespace MaterialSteam.Steam.Parsing;

public sealed class SteamAppManifestParser(ValveKeyValuesParser? parser = null)
{
    private readonly ValveKeyValuesParser _parser = parser ?? new ValveKeyValuesParser();

    public SteamAppManifest Parse(string text, string manifestPath, string libraryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryPath);

        var document = _parser.Parse(text);
        var appState = document.GetObject("AppState") ??
                       throw new FormatException("The manifest does not contain an AppState object.");

        var appId = RequiredUInt32(appState, "appid");
        var name = RequiredString(appState, "name");
        var installDirectoryName = RequiredString(appState, "installdir");
        var commonDirectory = Path.Combine(libraryPath, "steamapps", "common");

        if (!PathSafety.TryResolveChildPath(commonDirectory, installDirectoryName, out var installPath))
        {
            throw new FormatException("The app manifest contains an unsafe install directory.");
        }

        var state = (SteamAppState)OptionalUInt32(appState, "StateFlags");
        var depots = ParseDepots(appState.GetObject("InstalledDepots"));
        var targetBuildId = NullIfZero(appState.GetString("TargetBuildID"));
        var language = appState.GetObject("UserConfig")?.GetString("language") ??
                       appState.GetObject("MountedConfig")?.GetString("language");

        return new SteamAppManifest(
            appId,
            name,
            Path.GetFullPath(manifestPath),
            Path.GetFullPath(libraryPath),
            installDirectoryName,
            installPath,
            appState.GetString("LauncherPath") ?? string.Empty,
            state,
            ParseUnixTime(appState.GetString("lastupdated")),
            ParseUnixTime(appState.GetString("LastPlayed")),
            OptionalUInt64(appState, "SizeOnDisk"),
            OptionalUInt64(appState, "StagingSize"),
            appState.GetString("buildid") ?? string.Empty,
            targetBuildId,
            OptionalUInt64(appState, "BytesToDownload"),
            OptionalUInt64(appState, "BytesDownloaded"),
            OptionalUInt64(appState, "BytesToStage"),
            OptionalUInt64(appState, "BytesStaged"),
            NullIfEmpty(language),
            depots,
            Directory.Exists(installPath));
    }

    private static IReadOnlyDictionary<uint, SteamDepotManifest> ParseDepots(ValveKeyValueObject? depots)
    {
        var result = new Dictionary<uint, SteamDepotManifest>();
        if (depots is null)
        {
            return result;
        }

        foreach (var depot in depots)
        {
            if (!uint.TryParse(depot.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var depotId) ||
                depot.Value is not ValveKeyValueObject details)
            {
                continue;
            }

            var manifestId = details.GetString("manifest");
            if (string.IsNullOrWhiteSpace(manifestId))
            {
                continue;
            }

            result[depotId] = new SteamDepotManifest(manifestId, OptionalUInt64(details, "size"));
        }

        return result;
    }

    private static string RequiredString(ValveKeyValueObject source, string key) =>
        !string.IsNullOrWhiteSpace(source.GetString(key))
            ? source.GetString(key)!
            : throw new FormatException($"The app manifest is missing '{key}'.");

    private static uint RequiredUInt32(ValveKeyValueObject source, string key) =>
        uint.TryParse(source.GetString(key), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : throw new FormatException($"The app manifest contains an invalid '{key}'.");

    private static uint OptionalUInt32(ValveKeyValueObject source, string key) =>
        uint.TryParse(source.GetString(key), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static ulong OptionalUInt64(ValveKeyValueObject source, string key) =>
        ulong.TryParse(source.GetString(key), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static DateTimeOffset? ParseUnixTime(string? raw)
    {
        if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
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

    private static string? NullIfZero(string? value) => value is null or "" or "0" ? null : value;

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
