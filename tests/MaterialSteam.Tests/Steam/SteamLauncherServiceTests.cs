using System.Diagnostics;
using MaterialSteam.Models;
using MaterialSteam.Steam.Services;

namespace MaterialSteam.Tests.Steam;

public sealed class SteamLauncherServiceTests
{
    [Fact]
    public async Task LaunchGame_UsesSteamProtocolWithNumericAppId()
    {
        var processLauncher = new CapturingProcessLauncher();
        var service = new SteamLauncherService(processLauncher);

        var result = await service.LaunchGameAsync(4000);

        Assert.True(result.Succeeded);
        var start = Assert.Single(processLauncher.Starts);
        Assert.Equal("steam://rungameid/4000", start.FileName);
        Assert.True(start.UseShellExecute);
    }

    [Fact]
    public async Task OpenGameInstallationFolder_ValidatesContainmentBeforeOpeningExplorer()
    {
        using var temporary = new TemporaryDirectory();
        var installPath = temporary.GetPath("steamapps", "common", "SafeGame");
        Directory.CreateDirectory(installPath);
        var processLauncher = new CapturingProcessLauncher();
        var service = new SteamLauncherService(processLauncher);
        var manifest = CreateManifest(temporary.DirectoryPath, installPath, "SafeGame");

        var result = await service.OpenGameInstallationFolderAsync(manifest);

        Assert.True(result.Succeeded);
        var start = Assert.Single(processLauncher.Starts);
        Assert.Equal("explorer.exe", start.FileName);
        Assert.Equal(Path.GetFullPath(installPath), Assert.Single(start.ArgumentList));
    }

    [Fact]
    public async Task OpenGameInstallationFolder_RejectsAManifestPointingOutsideItsLibrary()
    {
        using var temporary = new TemporaryDirectory();
        var outside = temporary.GetPath("private");
        Directory.CreateDirectory(outside);
        var processLauncher = new CapturingProcessLauncher();
        var service = new SteamLauncherService(processLauncher);
        var manifest = CreateManifest(temporary.GetPath("library"), outside, "..\\private");

        var result = await service.OpenGameInstallationFolderAsync(manifest);

        Assert.False(result.Succeeded);
        Assert.Empty(processLauncher.Starts);
    }

    private static SteamAppManifest CreateManifest(string libraryPath, string installPath, string installDirectoryName) =>
        new(
            4000,
            "Test Game",
            Path.Combine(libraryPath, "steamapps", "appmanifest_4000.acf"),
            libraryPath,
            installDirectoryName,
            installPath,
            Path.Combine(libraryPath, "steam.exe"),
            SteamAppState.FullyInstalled,
            null,
            null,
            0,
            0,
            "1",
            null,
            0,
            0,
            0,
            0,
            null,
            new Dictionary<uint, SteamDepotManifest>(),
            true);

    private sealed class CapturingProcessLauncher : IExternalProcessLauncher
    {
        public List<ProcessStartInfo> Starts { get; } = [];

        public void Start(ProcessStartInfo startInfo) => Starts.Add(startInfo);
    }
}
