namespace MaterialSteam.Models;

public sealed record SteamLibraryFolder(
    int Index,
    string DirectoryPath,
    string? Label,
    string? ContentId,
    ulong? ReportedTotalSizeBytes,
    IReadOnlyDictionary<uint, ulong> DeclaredApps,
    bool IsAvailable)
{
    public string SteamAppsDirectory => Path.Combine(DirectoryPath, "steamapps");

    public string CommonDirectory => Path.Combine(SteamAppsDirectory, "common");
}
