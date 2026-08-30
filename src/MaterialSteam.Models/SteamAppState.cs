namespace MaterialSteam.Models;

[Flags]
public enum SteamAppState : uint
{
    Invalid = 0,
    Uninstalled = 1 << 0,
    UpdateRequired = 1 << 1,
    FullyInstalled = 1 << 2,
    Encrypted = 1 << 3,
    Locked = 1 << 4,
    FilesMissing = 1 << 5,
    AppRunning = 1 << 6,
    FilesCorrupt = 1 << 7,
    UpdateRunning = 1 << 8,
    UpdatePaused = 1 << 9,
    UpdateStarted = 1 << 10,
    Uninstalling = 1 << 11,
    BackupRunning = 1 << 12,
    AppToRun = 1 << 13,
    ComponentInUse = 1 << 14,
    MovingFolder = 1 << 15,
    Reconfiguring = 1 << 16,
    Validating = 1 << 17,
    AddingFiles = 1 << 18,
    Preallocating = 1 << 19,
    Downloading = 1 << 20,
    Staging = 1 << 21,
    Committing = 1 << 22,
    UpdateStopping = 1 << 23,
}

public enum SteamInstallationStatus
{
    Unknown,
    Unavailable,
    NotInstalled,
    Installed,
    UpdateRequired,
    Updating,
    UpdatePaused,
    Validating,
    Corrupt,
    Uninstalling,
}
