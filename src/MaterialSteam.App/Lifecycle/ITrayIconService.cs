namespace MaterialSteam.App.Lifecycle;

public interface ITrayIconService : IDisposable
{
    event EventHandler? OpenRequested;

    event EventHandler? LibraryRequested;

    event EventHandler? DownloadsRequested;

    event EventHandler<RecentGameRequestedEventArgs>? RecentGameRequested;

    event EventHandler? ExitRequested;

    bool IsEnabled { get; }

    void SetEnabled(bool enabled);

    void SetRecentlyPlayed(IEnumerable<TrayRecentGame> games);
}
