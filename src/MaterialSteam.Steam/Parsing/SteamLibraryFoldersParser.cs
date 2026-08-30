using System.Globalization;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;
using MaterialSteam.Steam.ValveKeyValues;

namespace MaterialSteam.Steam.Parsing;

public sealed class SteamLibraryFoldersParser(ValveKeyValuesParser? parser = null)
{
    private readonly ValveKeyValuesParser _parser = parser ?? new ValveKeyValuesParser();

    public IReadOnlyList<SteamLibraryFolder> Parse(string text, string steamInstallDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(steamInstallDirectory);
        var normalizedSteamPath = PathSafety.NormalizeAbsolutePath(steamInstallDirectory) ??
                                  throw new ArgumentException("Steam install directory is invalid.", nameof(steamInstallDirectory));

        var document = _parser.Parse(text);
        var root = document.GetObject("libraryfolders") ?? document;
        var libraries = new List<SteamLibraryFolder>();

        foreach (var property in root)
        {
            if (!int.TryParse(property.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0)
            {
                continue;
            }

            string? rawPath;
            string? label = null;
            string? contentId = null;
            ulong? totalSize = null;
            var apps = new Dictionary<uint, ulong>();

            switch (property.Value)
            {
                case ValveKeyValueString legacyPath:
                    rawPath = legacyPath.Value;
                    break;
                case ValveKeyValueObject modern:
                    rawPath = modern.GetString("path");
                    label = NullIfEmpty(modern.GetString("label"));
                    contentId = NullIfEmpty(modern.GetString("contentid"));
                    totalSize = TryParseUInt64(modern.GetString("totalsize"));

                    if (modern.GetObject("apps") is { } appEntries)
                    {
                        foreach (var appEntry in appEntries)
                        {
                            if (appEntry.Value is ValveKeyValueString size &&
                                uint.TryParse(appEntry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var appId) &&
                                ulong.TryParse(size.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var appSize))
                            {
                                apps[appId] = appSize;
                            }
                        }
                    }

                    break;
                default:
                    continue;
            }

            var normalizedPath = PathSafety.NormalizeAbsolutePath(rawPath, normalizedSteamPath);
            if (normalizedPath is null)
            {
                continue;
            }

            libraries.Add(new SteamLibraryFolder(
                index,
                normalizedPath,
                label,
                contentId,
                totalSize,
                apps,
                Directory.Exists(normalizedPath)));
        }

        return libraries
            .OrderBy(library => library.Index)
            .ToArray();
    }

    private static ulong? TryParseUInt64(string? value) =>
        ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
