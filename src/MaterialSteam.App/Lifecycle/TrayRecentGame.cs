namespace MaterialSteam.App.Lifecycle;

public sealed record TrayRecentGame
{
    public TrayRecentGame(uint appId, string title)
    {
        if (appId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(appId), "A Steam App ID must be greater than zero.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        AppId = appId;
        Title = title.Trim();
    }

    public uint AppId { get; }

    public string Title { get; }
}

public sealed class RecentGameRequestedEventArgs(TrayRecentGame game) : EventArgs
{
    public TrayRecentGame Game { get; } = game ?? throw new ArgumentNullException(nameof(game));
}
