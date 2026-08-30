using MaterialSteam.Services.Paths;
using MaterialSteam.Services.Settings;

namespace MaterialSteam.Tests.Services;

public sealed class AppDataAndSettingsTests
{
    [Fact]
    public void EnsureCreated_CreatesExpectedWritableDirectories()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(System.IO.Path.Combine(temporary.Path, "data"));

        paths.EnsureCreated();

        Assert.True(Directory.Exists(paths.RootDirectory));
        Assert.True(Directory.Exists(paths.ArtworkCacheDirectory));
        Assert.True(Directory.Exists(paths.MetadataCacheDirectory));
        Assert.True(Directory.Exists(paths.LogsDirectory));
        Assert.StartsWith(paths.RootDirectory, paths.DatabasePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task JsonSettingsStore_RoundTripsAndRecoversMalformedDocument()
    {
        using var temporary = new TemporaryDirectory();
        var path = System.IO.Path.Combine(temporary.Path, "nested", "settings.json");
        var store = new JsonSettingsStore<TestSettings>(path, static () => new TestSettings("system", 0));

        await store.SaveAsync(new TestSettings("dark", 42));
        var loaded = await store.LoadAsync();

        Assert.Equal(new TestSettings("dark", 42), loaded);

        await File.WriteAllTextAsync(path, "{ malformed");
        var recovered = await store.LoadAsync();

        Assert.Equal(new TestSettings("system", 0), recovered);
        Assert.Single(Directory.EnumerateFiles(System.IO.Path.GetDirectoryName(path)!, "settings.invalid-*.json"));
    }

    public sealed record TestSettings(string Theme, int ArtworkCacheMegabytes);
}
