namespace MaterialSteam.Models;

public sealed record SteamDepotManifest(string ManifestId, ulong SizeBytes);

public sealed record SteamAppManifest(
    uint AppId,
    string Name,
    string ManifestPath,
    string LibraryPath,
    string InstallDirectoryName,
    string InstallPath,
    string LauncherPath,
    SteamAppState State,
    DateTimeOffset? LastUpdatedAt,
    DateTimeOffset? LastPlayedAt,
    ulong SizeOnDiskBytes,
    ulong StagingSizeBytes,
    string BuildId,
    string? TargetBuildId,
    ulong BytesToDownload,
    ulong BytesDownloaded,
    ulong BytesToStage,
    ulong BytesStaged,
    string? Language,
    IReadOnlyDictionary<uint, SteamDepotManifest> InstalledDepots,
    bool IsInstallDirectoryAvailable)
{
    private const SteamAppState BusyStates =
        SteamAppState.UpdateRunning |
        SteamAppState.UpdateStarted |
        SteamAppState.Downloading |
        SteamAppState.Staging |
        SteamAppState.Committing |
        SteamAppState.Preallocating |
        SteamAppState.AddingFiles |
        SteamAppState.Reconfiguring |
        SteamAppState.MovingFolder;

    public bool IsFullyInstalled => State.HasFlag(SteamAppState.FullyInstalled);

    public bool RequiresUpdate => State.HasFlag(SteamAppState.UpdateRequired);

    public bool IsBusy => (State & BusyStates) != 0;

    public double? DownloadProgress => BytesToDownload == 0
        ? null
        : Math.Clamp((double)BytesDownloaded / BytesToDownload, 0, 1);

    public SteamInstallationStatus Status
    {
        get
        {
            if (!IsInstallDirectoryAvailable && IsFullyInstalled)
            {
                return SteamInstallationStatus.Unavailable;
            }

            if (State.HasFlag(SteamAppState.Uninstalling))
            {
                return SteamInstallationStatus.Uninstalling;
            }

            if (State.HasFlag(SteamAppState.FilesCorrupt) || State.HasFlag(SteamAppState.FilesMissing))
            {
                return SteamInstallationStatus.Corrupt;
            }

            if (State.HasFlag(SteamAppState.Validating))
            {
                return SteamInstallationStatus.Validating;
            }

            if (State.HasFlag(SteamAppState.UpdatePaused))
            {
                return SteamInstallationStatus.UpdatePaused;
            }

            if (IsBusy)
            {
                return SteamInstallationStatus.Updating;
            }

            if (RequiresUpdate)
            {
                return SteamInstallationStatus.UpdateRequired;
            }

            if (IsFullyInstalled)
            {
                return SteamInstallationStatus.Installed;
            }

            if (State.HasFlag(SteamAppState.Uninstalled))
            {
                return SteamInstallationStatus.NotInstalled;
            }

            return SteamInstallationStatus.Unknown;
        }
    }
}
