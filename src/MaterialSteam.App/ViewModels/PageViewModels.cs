using MaterialSteam.App.Infrastructure;
using MaterialSteam.Models;
using MaterialSteam.Services.Metadata;
using System.IO;

namespace MaterialSteam.App.ViewModels;

public enum AppSection
{
    Home, Library, Store, Downloads, Friends, Activity, Screenshots, Achievements, Profile, Settings, GameDetails
}

public abstract class PageViewModel(ShellViewModel shell) : ObservableObject
{
    public ShellViewModel Shell { get; } = shell;

    public void NotifyAll() => OnPropertyChanged(string.Empty);
}

public sealed class HomePageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class LibraryPageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class StorePageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class DownloadsPageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class FriendsPageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class ActivityPageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class ScreenshotsPageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class AchievementsPageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class ProfilePageViewModel(ShellViewModel shell) : PageViewModel(shell);
public sealed class SettingsPageViewModel(ShellViewModel shell) : PageViewModel(shell);

public sealed class GameDetailsPageViewModel : PageViewModel
{
    public GameDetailsPageViewModel(ShellViewModel shell, GameItemViewModel game) : base(shell) => Game = game;
    public GameItemViewModel Game { get; }
    public SteamStoreMetadata? Metadata { get; private set; }
    public bool IsMetadataLoading { get; private set; } = true;
    public string Description => Metadata?.ShortDescription ?? "Local installation details are available offline. Store information appears here when Steam is reachable.";
    public string DeveloperText => Metadata?.Developers.Count > 0 ? string.Join(", ", Metadata.Developers) : "Not available locally";
    public string PublisherText => Metadata?.Publishers.Count > 0 ? string.Join(", ", Metadata.Publishers) : "Not available locally";
    public string ReleaseDateText => Metadata?.ReleaseDateText ?? "Not available locally";
    public string GenresText => Metadata?.Genres.Count > 0 ? string.Join("  •  ", Metadata.Genres.Take(4)) : "Steam store metadata unavailable";

    public void SetMetadata(SteamStoreMetadata? metadata)
    {
        Metadata = metadata; IsMetadataLoading = false;
        Shell.NotifyCurrentGameMetadataChanged();
    }
}

public sealed class ScreenshotItemViewModel
{
    public ScreenshotItemViewModel(SteamScreenshot screenshot, string gameName)
    {
        Screenshot = screenshot ?? throw new ArgumentNullException(nameof(screenshot));
        GameName = gameName ?? throw new ArgumentNullException(nameof(gameName));
    }
    public SteamScreenshot Screenshot { get; }
    public string ImagePath => Screenshot.ImagePath;
    public string GameName { get; }
    public string CapturedText => Screenshot.CapturedAt?.ToLocalTime().ToString("MMM d, yyyy • h:mm tt") ?? "Capture date unavailable";
    public string FolderPath => Path.GetDirectoryName(Screenshot.ImagePath) ?? string.Empty;
}

public sealed class PaletteActionViewModel(string icon, string title, string subtitle, System.Windows.Input.ICommand command, object? parameter = null)
{
    public string Icon { get; } = icon;
    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public System.Windows.Input.ICommand Command { get; } = command;
    public object? Parameter { get; } = parameter;
}
