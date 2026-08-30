namespace MaterialSteam.Models;

public sealed record SteamInstallation(string InstallDirectory, string ExecutablePath)
{
    public string SteamAppsDirectory => Path.Combine(InstallDirectory, "steamapps");

    public string UserDataDirectory => Path.Combine(InstallDirectory, "userdata");

    public string ConfigurationDirectory => Path.Combine(InstallDirectory, "config");

    public string ArtworkCacheDirectory => Path.Combine(InstallDirectory, "appcache", "librarycache");
}

public sealed record SteamRunningState(bool IsRunning, int? ProcessId = null, string? ExecutablePath = null)
{
    public static SteamRunningState Stopped { get; } = new(false);
}
