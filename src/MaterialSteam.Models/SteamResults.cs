namespace MaterialSteam.Models;

public sealed record SteamScanWarning(string SourcePath, string Message);

public sealed record SteamLibraryCatalog(
    SteamInstallation Installation,
    IReadOnlyList<SteamLibraryFolder> Libraries,
    IReadOnlyList<SteamAppManifest> Apps,
    IReadOnlyList<SteamScanWarning> Warnings);

public sealed record SteamActionResult(bool Succeeded, string? ErrorMessage = null)
{
    public static SteamActionResult Success { get; } = new(true);

    public static SteamActionResult Failure(string message) => new(false, message);
}

public enum SteamLibraryChangeKind
{
    ContentChanged,
    LibrariesChanged,
    WatcherOverflow,
}

public sealed record SteamLibraryChange(
    SteamLibraryChangeKind Kind,
    IReadOnlyList<string> ChangedPaths,
    DateTimeOffset OccurredAt);
