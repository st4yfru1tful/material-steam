using MaterialSteam.App.Infrastructure;
using MaterialSteam.Models;

namespace MaterialSteam.App.ViewModels;

public sealed class GameItemViewModel : ObservableObject
{
    private string? _coverPath;
    private string? _heroPath;
    private string? _logoPath;
    private bool _isFavorite;

    public GameItemViewModel(SteamAppManifest manifest, bool isFavorite = false)
    {
        Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        _isFavorite = isFavorite;
    }

    public SteamAppManifest Manifest { get; }
    public uint AppId => Manifest.AppId;
    public string Name => Manifest.Name;
    public string InstallPath => Manifest.InstallPath;
    public string? CoverPath { get => _coverPath; private set => SetProperty(ref _coverPath, value); }
    public string? HeroPath { get => _heroPath; private set => SetProperty(ref _heroPath, value); }
    public string? LogoPath { get => _logoPath; private set => SetProperty(ref _logoPath, value); }
    public bool HasCover => CoverPath is not null;
    public bool HasHero => HeroPath is not null;
    public bool IsAvailable => Manifest.IsInstallDirectoryAvailable;
    public bool IsInstalled => Manifest.IsFullyInstalled;
    public bool RequiresUpdate => Manifest.RequiresUpdate;
    public double? DownloadProgress => Manifest.DownloadProgress;
    public string StatusText => Manifest.Status switch
    {
        SteamInstallationStatus.Installed => "Ready to play",
        SteamInstallationStatus.UpdateRequired => "Update available",
        SteamInstallationStatus.Updating => "Updating in Steam",
        SteamInstallationStatus.UpdatePaused => "Update paused",
        SteamInstallationStatus.Validating => "Validating files",
        SteamInstallationStatus.Unavailable => "Library unavailable",
        SteamInstallationStatus.Corrupt => "Needs attention",
        _ => Manifest.Status.ToString()
    };
    public string SizeText => FormatBytes(Manifest.SizeOnDiskBytes);
    public string LastUpdatedText => Manifest.LastUpdatedAt is null ? "Update date unavailable" : $"Updated {FormatRelative(Manifest.LastUpdatedAt.Value)}";
    public string LastPlayedText => Manifest.LastPlayedAt is null ? "Installed" : $"Played {FormatRelative(Manifest.LastPlayedAt.Value)}";

    public bool IsFavorite
    {
        get => _isFavorite;
        set => SetProperty(ref _isFavorite, value);
    }

    public void SetArtwork(string? coverPath, string? heroPath, string? logoPath)
    {
        CoverPath = coverPath; HeroPath = heroPath; LogoPath = logoPath;
        OnPropertyChanged(nameof(HasCover)); OnPropertyChanged(nameof(HasHero));
    }

    private static string FormatBytes(ulong bytes)
    {
        string[] suffixes = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes; var suffix = 0;
        while (value >= 1024 && suffix < suffixes.Length - 1) { value /= 1024; suffix++; }
        return $"{value:0.#} {suffixes[suffix]}";
    }

    private static string FormatRelative(DateTimeOffset value)
    {
        var age = DateTimeOffset.Now - value.ToLocalTime();
        if (age.TotalMinutes < 2) return "just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}m ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours}h ago";
        if (age.TotalDays < 7) return $"{(int)age.TotalDays}d ago";
        return value.ToLocalTime().ToString("MMM d, yyyy", System.Globalization.CultureInfo.CurrentCulture);
    }
}
