namespace MaterialSteam.Services.Paths;

/// <summary>
/// Owns every writable Material Steam path. Keeping these paths in one object
/// makes the application easy to test and prevents caches from leaking into the
/// installation directory.
/// </summary>
public sealed record AppDataPaths
{
    public const string DefaultDirectoryName = "MaterialSteam";

    public AppDataPaths(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);

        RootDirectory = Path.GetFullPath(
            Environment.ExpandEnvironmentVariables(rootDirectory.Trim()));
        DatabasePath = Path.Combine(RootDirectory, "material-steam.db");
        SettingsPath = Path.Combine(RootDirectory, "settings.json");
        CacheDirectory = Path.Combine(RootDirectory, "cache");
        ArtworkCacheDirectory = Path.Combine(CacheDirectory, "artwork");
        MetadataCacheDirectory = Path.Combine(CacheDirectory, "metadata");
        LogsDirectory = Path.Combine(RootDirectory, "logs");
    }

    public string RootDirectory { get; }

    public string DatabasePath { get; }

    public string SettingsPath { get; }

    public string CacheDirectory { get; }

    public string ArtworkCacheDirectory { get; }

    public string MetadataCacheDirectory { get; }

    public string LogsDirectory { get; }

    public static AppDataPaths CreateDefault()
    {
        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create);

        if (string.IsNullOrWhiteSpace(localAppData))
        {
            throw new InvalidOperationException("Windows did not provide a local application data directory.");
        }

        return new AppDataPaths(Path.Combine(localAppData, DefaultDirectoryName));
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(ArtworkCacheDirectory);
        Directory.CreateDirectory(MetadataCacheDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
