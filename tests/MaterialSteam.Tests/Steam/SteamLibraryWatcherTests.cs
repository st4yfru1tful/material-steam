using MaterialSteam.Core;
using MaterialSteam.Models;
using MaterialSteam.Steam.Services;

namespace MaterialSteam.Tests.Steam;

public sealed class SteamLibraryWatcherTests
{
    [Fact]
    public async Task Watcher_DebouncesManifestChangesIntoOneRescanSignal()
    {
        using var temporary = new TemporaryDirectory();
        var steamApps = temporary.GetPath("steamapps");
        var config = temporary.GetPath("config");
        Directory.CreateDirectory(steamApps);
        Directory.CreateDirectory(config);
        var installation = new SteamInstallation(temporary.DirectoryPath, temporary.GetPath("steam.exe"));
        var library = new SteamLibraryFolder(
            0,
            temporary.DirectoryPath,
            null,
            null,
            null,
            new Dictionary<uint, ulong>(),
            true);
        var completion = new TaskCompletionSource<SteamLibraryChange>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new SteamLibraryWatcher(TimeSpan.FromMilliseconds(100));
        watcher.Changed += (_, eventArgs) => completion.TrySetResult(eventArgs.Change);
        watcher.Start(installation, [library]);
        var manifestPath = Path.Combine(steamApps, "appmanifest_10.acf");

        await File.WriteAllTextAsync(manifestPath, "first");
        await File.AppendAllTextAsync(manifestPath, "second");
        var change = await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(SteamLibraryChangeKind.ContentChanged, change.Kind);
        Assert.Contains(change.ChangedPaths, path =>
            string.Equals(path, manifestPath, StringComparison.OrdinalIgnoreCase));
    }
}
