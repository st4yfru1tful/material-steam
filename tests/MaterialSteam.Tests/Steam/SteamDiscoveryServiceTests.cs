using System.Text.Json;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;
using MaterialSteam.Steam.Services;

namespace MaterialSteam.Tests.Steam;

public sealed class SteamDiscoveryServiceTests
{
    [Fact]
    public async Task InstallationService_UsesTheFirstValidatedCandidate()
    {
        using var temporary = new TemporaryDirectory();
        var invalid = temporary.GetPath("invalid");
        var valid = temporary.GetPath("Steam");
        Directory.CreateDirectory(invalid);
        Directory.CreateDirectory(Path.Combine(valid, "steamapps"));
        await File.WriteAllBytesAsync(Path.Combine(valid, "steam.exe"), []);
        var source = new StubPathSource(invalid, valid);

        var result = await new SteamInstallationService(source, new StubProcessProvider()).DetectAsync();

        Assert.NotNull(result);
        Assert.Equal(Path.GetFullPath(valid), result.InstallDirectory);
        Assert.Equal(Path.Combine(valid, "steam.exe"), result.ExecutablePath);
    }

    [Fact]
    public async Task InstallationService_PrefersTheRunningSteamExecutable()
    {
        using var temporary = new TemporaryDirectory();
        var registryPath = temporary.GetPath("RegistrySteam");
        var runningPath = temporary.GetPath("RunningSteam");
        Directory.CreateDirectory(registryPath);
        Directory.CreateDirectory(runningPath);
        await File.WriteAllBytesAsync(Path.Combine(registryPath, "steam.exe"), []);
        await File.WriteAllBytesAsync(Path.Combine(runningPath, "steam.exe"), []);

        var service = new SteamInstallationService(
            new StubPathSource(registryPath),
            new StubProcessProvider(new SteamProcessInfo(42, Path.Combine(runningPath, "steam.exe"))));

        var result = await service.DetectAsync();

        Assert.Equal(Path.GetFullPath(runningPath), result?.InstallDirectory);
    }

    [Fact]
    public async Task LibraryService_DiscoversMultipleLibrariesAndIgnoresTemporaryManifests()
    {
        using var temporary = new TemporaryDirectory();
        var steamRoot = temporary.GetPath("Steam");
        var secondary = temporary.GetPath("External", "SteamLibrary");
        var unavailable = temporary.GetPath("Disconnected", "SteamLibrary");
        CreateSteamRoot(steamRoot);
        Directory.CreateDirectory(Path.Combine(secondary, "steamapps", "common", "SecondGame"));
        Directory.CreateDirectory(Path.Combine(steamRoot, "steamapps", "common", "FirstGame"));

        var libraryFolders = $$"""
            "libraryfolders"
            {
                "0" { "path" "{{TestFixture.EscapePath(steamRoot)}}" "apps" { "10" "100" } }
                "1" { "path" "{{TestFixture.EscapePath(secondary)}}" "apps" { "20" "200" } }
                "4" { "path" "{{TestFixture.EscapePath(unavailable)}}" "apps" { "30" "300" } }
            }
            """;
        await File.WriteAllTextAsync(Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"), libraryFolders);
        await File.WriteAllTextAsync(
            Path.Combine(steamRoot, "steamapps", "appmanifest_10.acf"),
            CreateManifest(10, "First Game", "FirstGame"));
        await File.WriteAllTextAsync(
            Path.Combine(secondary, "steamapps", "appmanifest_20.acf"),
            CreateManifest(20, "Second Game", "SecondGame"));
        await File.WriteAllTextAsync(
            Path.Combine(steamRoot, "steamapps", "appmanifest_999.acf.123.tmp"),
            CreateManifest(999, "Temporary", "Temporary"));

        var installation = new SteamInstallation(steamRoot, Path.Combine(steamRoot, "steam.exe"));
        var result = await new SteamLibraryService().ScanAsync(installation);

        Assert.Equal(3, result.Libraries.Count);
        Assert.Equal([10U, 20U], result.Apps.OrderBy(app => app.AppId).Select(app => app.AppId));
        Assert.All(result.Apps, app => Assert.Equal(SteamInstallationStatus.Installed, app.Status));
        Assert.Contains(result.Warnings, warning => warning.SourcePath == Path.GetFullPath(unavailable));
        Assert.DoesNotContain(result.Apps, app => app.AppId == 999);
    }

    [Fact]
    public async Task AccountService_ReturnsOnlyMinimalProfileMetadataAndMergesUserdataFolders()
    {
        using var temporary = new TemporaryDirectory();
        var steamRoot = temporary.GetPath("Steam");
        CreateSteamRoot(steamRoot);
        Directory.CreateDirectory(Path.Combine(steamRoot, "config"));
        Directory.CreateDirectory(Path.Combine(steamRoot, "userdata", "42"));
        Directory.CreateDirectory(Path.Combine(steamRoot, "userdata", "123"));
        await File.WriteAllTextAsync(
            Path.Combine(steamRoot, "config", "loginusers.vdf"),
            TestFixture.Read("loginusers.vdf"));

        var installation = new SteamInstallation(steamRoot, Path.Combine(steamRoot, "steam.exe"));
        var accounts = await new SteamAccountService().DiscoverAccountsAsync(installation);

        Assert.Equal(3, accounts.Count);
        Assert.Equal(42U, accounts[0].AccountId);
        Assert.True(accounts[0].IsMostRecent);
        Assert.Equal("Local Player", accounts[0].PersonaName);
        Assert.NotNull(accounts[0].UserDataDirectory);
        Assert.Contains(accounts, account => account.AccountId == 99 && account.UserDataDirectory is null);
        Assert.Contains(accounts, account => account.AccountId == 123 && account.AccountName is null);
        Assert.DoesNotContain("must-not-escape", JsonSerializer.Serialize(accounts), StringComparison.Ordinal);
        Assert.DoesNotContain("RememberPassword", JsonSerializer.Serialize(accounts), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ScreenshotService_UsesSteamMetadataAndDoesNotReturnThumbnailsAsScreenshots()
    {
        using var temporary = new TemporaryDirectory();
        var steamRoot = temporary.GetPath("Steam");
        CreateSteamRoot(steamRoot);
        var base760 = Path.Combine(steamRoot, "userdata", "42", "760");
        var screenshotDirectory = Path.Combine(base760, "remote", "531510", "screenshots");
        var thumbnailDirectory = Path.Combine(screenshotDirectory, "thumbnails");
        Directory.CreateDirectory(thumbnailDirectory);
        await File.WriteAllBytesAsync(Path.Combine(screenshotDirectory, "20260808100758_1.jpg"), [1, 2, 3]);
        await File.WriteAllBytesAsync(Path.Combine(thumbnailDirectory, "20260808100758_1.jpg"), [1]);
        await File.WriteAllTextAsync(Path.Combine(base760, "screenshots.vdf"), TestFixture.Read("screenshots.vdf"));

        var installation = new SteamInstallation(steamRoot, Path.Combine(steamRoot, "steam.exe"));
        var result = await new SteamScreenshotService().DiscoverScreenshotsAsync(installation);

        var screenshot = Assert.Single(result);
        Assert.Equal(42U, screenshot.AccountId);
        Assert.Equal(531510U, screenshot.AppId);
        Assert.Equal(1920, screenshot.Width);
        Assert.Equal(1080, screenshot.Height);
        Assert.True(screenshot.IsImported);
        Assert.Equal(2, screenshot.Permissions);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), screenshot.CapturedAt);
        Assert.NotNull(screenshot.ThumbnailPath);
    }

    [Fact]
    public async Task RunningStateService_UsesAProcessSnapshotWithoutReadingAccountState()
    {
        var service = new SteamRunningStateService(
            new StubProcessProvider(new SteamProcessInfo(77, @"C:\Steam\steam.exe")));

        var result = await service.GetStateAsync();

        Assert.True(result.IsRunning);
        Assert.Equal(77, result.ProcessId);
        Assert.Equal(@"C:\Steam\steam.exe", result.ExecutablePath);
    }

    private static void CreateSteamRoot(string path)
    {
        Directory.CreateDirectory(Path.Combine(path, "steamapps"));
        Directory.CreateDirectory(Path.Combine(path, "userdata"));
        File.WriteAllBytes(Path.Combine(path, "steam.exe"), []);
    }

    private static string CreateManifest(uint appId, string name, string installDirectory) => $$"""
        "AppState"
        {
            "appid" "{{appId}}"
            "name" "{{name}}"
            "StateFlags" "4"
            "installdir" "{{installDirectory}}"
            "SizeOnDisk" "100"
            "buildid" "1"
            "InstalledDepots" { }
        }
        """;

    private sealed class StubPathSource(params string[] paths) : ISteamInstallPathSource
    {
        public IEnumerable<string> GetCandidateInstallDirectories() => paths;
    }

    private sealed class StubProcessProvider(params SteamProcessInfo[] processes) : ISteamProcessProvider
    {
        public IReadOnlyList<SteamProcessInfo> GetSteamProcesses() => processes;
    }
}
