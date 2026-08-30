using System.Diagnostics;
using System.Globalization;
using MaterialSteam.Core;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;

namespace MaterialSteam.Steam.Services;

public interface IExternalProcessLauncher
{
    void Start(ProcessStartInfo startInfo);
}

public sealed class ExternalProcessLauncher : IExternalProcessLauncher
{
    public void Start(ProcessStartInfo startInfo) => Process.Start(startInfo);
}

public sealed class SteamLauncherService(IExternalProcessLauncher? processLauncher = null) : ISteamLauncherService
{
    private readonly IExternalProcessLauncher _processLauncher = processLauncher ?? new ExternalProcessLauncher();

    public Task<SteamActionResult> LaunchGameAsync(uint appId, CancellationToken cancellationToken = default) =>
        OpenAppUriAsync(appId, $"steam://rungameid/{appId.ToString(CultureInfo.InvariantCulture)}", cancellationToken);

    public Task<SteamActionResult> OpenStorePageAsync(uint appId, CancellationToken cancellationToken = default) =>
        OpenAppUriAsync(appId, $"https://store.steampowered.com/app/{appId.ToString(CultureInfo.InvariantCulture)}/", cancellationToken);

    public Task<SteamActionResult> OpenCommunityHubAsync(uint appId, CancellationToken cancellationToken = default) =>
        OpenAppUriAsync(appId, $"https://steamcommunity.com/app/{appId.ToString(CultureInfo.InvariantCulture)}", cancellationToken);

    public Task<SteamActionResult> OpenWorkshopAsync(uint appId, CancellationToken cancellationToken = default) =>
        OpenAppUriAsync(appId, $"https://steamcommunity.com/app/{appId.ToString(CultureInfo.InvariantCulture)}/workshop/", cancellationToken);

    public Task<SteamActionResult> OpenGameInstallationFolderAsync(
        SteamAppManifest app,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        cancellationToken.ThrowIfCancellationRequested();

        string commonDirectory;
        try
        {
            commonDirectory = Path.Combine(app.LibraryPath, "steamapps", "common");
        }
        catch (ArgumentException)
        {
            return Task.FromResult(SteamActionResult.Failure("The game's installation folder is unavailable or unsafe."));
        }

        var normalizedInstallPath = PathSafety.NormalizeAbsolutePath(app.InstallPath);
        if (normalizedInstallPath is null ||
            !PathSafety.TryResolveChildPath(commonDirectory, app.InstallDirectoryName, out var expectedPath) ||
            !string.Equals(expectedPath, normalizedInstallPath, StringComparison.OrdinalIgnoreCase) ||
            !Directory.Exists(expectedPath))
        {
            return Task.FromResult(SteamActionResult.Failure("The game's installation folder is unavailable or unsafe."));
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "explorer.exe",
            UseShellExecute = true,
        };
        startInfo.ArgumentList.Add(expectedPath);
        return StartAsync(startInfo, cancellationToken);
    }

    private Task<SteamActionResult> OpenAppUriAsync(
        uint appId,
        string uri,
        CancellationToken cancellationToken) =>
        appId == 0
            ? Task.FromResult(SteamActionResult.Failure("A valid Steam App ID is required."))
            : OpenUriAsync(uri, cancellationToken);

    private Task<SteamActionResult> OpenUriAsync(string uri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) ||
            parsed.Scheme is not ("steam" or "https"))
        {
            return Task.FromResult(SteamActionResult.Failure("The requested Steam destination is invalid."));
        }

        return StartAsync(
            new ProcessStartInfo
            {
                FileName = parsed.AbsoluteUri,
                UseShellExecute = true,
            },
            cancellationToken);
    }

    private Task<SteamActionResult> StartAsync(
        ProcessStartInfo startInfo,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            _processLauncher.Start(startInfo);
            return Task.FromResult(SteamActionResult.Success);
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return Task.FromResult(SteamActionResult.Failure(exception.Message));
        }
    }
}
