using System.Globalization;
using System.Text.RegularExpressions;
using MaterialSteam.Core;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;
using MaterialSteam.Steam.Parsing;
using MaterialSteam.Steam.ValveKeyValues;

namespace MaterialSteam.Steam.Services;

public sealed partial class SteamLibraryService(
    SteamLibraryFoldersParser? libraryFoldersParser = null,
    SteamAppManifestParser? appManifestParser = null) : ISteamLibraryService
{
    private readonly SteamLibraryFoldersParser _libraryFoldersParser =
        libraryFoldersParser ?? new SteamLibraryFoldersParser();
    private readonly SteamAppManifestParser _appManifestParser =
        appManifestParser ?? new SteamAppManifestParser();

    public async Task<SteamLibraryCatalog> ScanAsync(
        SteamInstallation installation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(installation);
        var warnings = new List<SteamScanWarning>();
        var libraries = await DiscoverLibrariesAsync(installation, warnings, cancellationToken).ConfigureAwait(false);
        var apps = new Dictionary<uint, ManifestCandidate>();

        foreach (var library in libraries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!library.IsAvailable)
            {
                warnings.Add(new SteamScanWarning(library.DirectoryPath, "The Steam library is currently unavailable."));
                continue;
            }

            if (!Directory.Exists(library.SteamAppsDirectory))
            {
                warnings.Add(new SteamScanWarning(library.SteamAppsDirectory, "The library has no steamapps directory."));
                continue;
            }

            IEnumerable<string> manifestPaths;
            try
            {
                manifestPaths = Directory
                    .EnumerateFiles(library.SteamAppsDirectory, "appmanifest_*.acf", SearchOption.TopDirectoryOnly)
                    .Where(path => ManifestNameRegex().IsMatch(Path.GetFileName(path)))
                    .ToArray();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                warnings.Add(new SteamScanWarning(library.SteamAppsDirectory, exception.Message));
                continue;
            }

            foreach (var manifestPath in manifestPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var manifest = await ParseManifestWithRetryAsync(
                        manifestPath,
                        library.DirectoryPath,
                        cancellationToken).ConfigureAwait(false);
                    if (!uint.TryParse(
                            ManifestNameRegex().Match(Path.GetFileName(manifestPath)).Groups[1].Value,
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out var fileAppId))
                    {
                        warnings.Add(new SteamScanWarning(manifestPath, "The manifest filename contains an invalid App ID."));
                        continue;
                    }

                    if (manifest.AppId != fileAppId)
                    {
                        warnings.Add(new SteamScanWarning(
                            manifestPath,
                            "The App ID inside the manifest does not match its filename."));
                        continue;
                    }

                    var candidate = new ManifestCandidate(manifest, File.GetLastWriteTimeUtc(manifestPath));
                    if (!apps.TryGetValue(manifest.AppId, out var existing) || IsBetterCandidate(candidate, existing))
                    {
                        apps[manifest.AppId] = candidate;
                    }
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
                {
                    warnings.Add(new SteamScanWarning(manifestPath, exception.Message));
                }
            }
        }

        return new SteamLibraryCatalog(
            installation,
            libraries,
            apps.Values
                .Select(candidate => candidate.Manifest)
                .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(app => app.AppId)
                .ToArray(),
            warnings);
    }

    private async Task<IReadOnlyList<SteamLibraryFolder>> DiscoverLibrariesAsync(
        SteamInstallation installation,
        ICollection<SteamScanWarning> warnings,
        CancellationToken cancellationToken)
    {
        var candidates = new[]
        {
            Path.Combine(installation.SteamAppsDirectory, "libraryfolders.vdf"),
            Path.Combine(installation.ConfigurationDirectory, "libraryfolders.vdf"),
        };

        IReadOnlyList<SteamLibraryFolder> parsed = [];
        foreach (var libraryFile in candidates.Where(File.Exists))
        {
            try
            {
                var text = await SteamFileReader.ReadAllTextAsync(libraryFile, cancellationToken).ConfigureAwait(false);
                parsed = _libraryFoldersParser.Parse(text, installation.InstallDirectory);
                break;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ValveKeyValuesParseException or ArgumentException)
            {
                warnings.Add(new SteamScanWarning(libraryFile, exception.Message));
            }
        }

        var rootPath = PathSafety.NormalizeAbsolutePath(installation.InstallDirectory) ??
                       Path.GetFullPath(installation.InstallDirectory);
        var byPath = new Dictionary<string, SteamLibraryFolder>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in parsed)
        {
            byPath.TryAdd(library.DirectoryPath, library);
        }

        if (!byPath.ContainsKey(rootPath))
        {
            var usedIndexes = parsed.Select(library => library.Index).ToHashSet();
            var rootIndex = usedIndexes.Contains(0) ? FindFreeIndex(usedIndexes) : 0;
            byPath[rootPath] = new SteamLibraryFolder(
                rootIndex,
                rootPath,
                null,
                null,
                null,
                new Dictionary<uint, ulong>(),
                Directory.Exists(rootPath));
        }

        return byPath.Values
            .OrderBy(library => library.Index)
            .ToArray();
    }

    private async Task<SteamAppManifest> ParseManifestWithRetryAsync(
        string manifestPath,
        string libraryPath,
        CancellationToken cancellationToken)
    {
        FormatException? lastError = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var text = await SteamFileReader.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);
            try
            {
                return _appManifestParser.Parse(text, manifestPath, libraryPath);
            }
            catch (FormatException exception) when (attempt < 3)
            {
                lastError = exception;
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), cancellationToken).ConfigureAwait(false);
            }
        }

        throw lastError ?? new FormatException("The app manifest could not be parsed.");
    }

    private static bool IsBetterCandidate(ManifestCandidate candidate, ManifestCandidate existing) =>
        (candidate.Manifest.IsInstallDirectoryAvailable && !existing.Manifest.IsInstallDirectoryAvailable) ||
        (candidate.Manifest.IsInstallDirectoryAvailable == existing.Manifest.IsInstallDirectoryAvailable &&
         candidate.LastWriteTimeUtc > existing.LastWriteTimeUtc);

    private static int FindFreeIndex(IReadOnlySet<int> indexes)
    {
        var index = 0;
        while (indexes.Contains(index))
        {
            index++;
        }

        return index;
    }

    private sealed record ManifestCandidate(SteamAppManifest Manifest, DateTime LastWriteTimeUtc);

    [GeneratedRegex(@"^appmanifest_(\d+)\.acf$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ManifestNameRegex();
}
