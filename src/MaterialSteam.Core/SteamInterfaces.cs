using MaterialSteam.Models;

namespace MaterialSteam.Core;

public interface ISteamInstallationService
{
    Task<SteamInstallation?> DetectAsync(CancellationToken cancellationToken = default);
}

public interface ISteamLibraryService
{
    Task<SteamLibraryCatalog> ScanAsync(
        SteamInstallation installation,
        CancellationToken cancellationToken = default);
}

public interface ISteamAccountService
{
    Task<IReadOnlyList<SteamAccount>> DiscoverAccountsAsync(
        SteamInstallation installation,
        CancellationToken cancellationToken = default);
}

public interface ISteamScreenshotService
{
    Task<IReadOnlyList<SteamScreenshot>> DiscoverScreenshotsAsync(
        SteamInstallation installation,
        CancellationToken cancellationToken = default);
}

public interface ISteamRunningStateService
{
    Task<SteamRunningState> GetStateAsync(CancellationToken cancellationToken = default);
}

public interface ISteamLauncherService
{
    Task<SteamActionResult> LaunchGameAsync(uint appId, CancellationToken cancellationToken = default);

    Task<SteamActionResult> OpenGameInstallationFolderAsync(
        SteamAppManifest app,
        CancellationToken cancellationToken = default);

    Task<SteamActionResult> OpenStorePageAsync(uint appId, CancellationToken cancellationToken = default);

    Task<SteamActionResult> OpenCommunityHubAsync(uint appId, CancellationToken cancellationToken = default);

    Task<SteamActionResult> OpenWorkshopAsync(uint appId, CancellationToken cancellationToken = default);
}

public sealed class SteamLibraryChangedEventArgs(SteamLibraryChange change) : EventArgs
{
    public SteamLibraryChange Change { get; } = change;
}

public interface ISteamLibraryWatcher : IDisposable
{
    event EventHandler<SteamLibraryChangedEventArgs>? Changed;

    void Start(SteamInstallation installation, IReadOnlyCollection<SteamLibraryFolder> libraries);

    void Stop();
}
