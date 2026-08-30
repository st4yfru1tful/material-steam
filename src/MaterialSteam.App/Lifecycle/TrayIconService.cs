using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MaterialSteam.App.Lifecycle;

public sealed class TrayIconService : ITrayIconService
{
    private const int MaximumRecentGames = 8;

    private readonly Dispatcher _dispatcher;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _contextMenu;
    private readonly Forms.ToolStripMenuItem _recentlyPlayedMenu;
    private readonly Icon? _ownedIcon;
    private int _disposeState;
    private int _enabledState;

    public TrayIconService()
    {
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        if (!_dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("The tray icon service must be created on the application UI thread.");
        }

        _ownedIcon = TryLoadApplicationIcon();
        _contextMenu = new Forms.ContextMenuStrip();
        _recentlyPlayedMenu = new Forms.ToolStripMenuItem("Recently Played");

        BuildContextMenu();

        _notifyIcon = new Forms.NotifyIcon
        {
            ContextMenuStrip = _contextMenu,
            Icon = _ownedIcon ?? SystemIcons.Application,
            Text = "Material Steam",
            Visible = false,
        };
        _notifyIcon.DoubleClick += OnNotifyIconDoubleClick;
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? LibraryRequested;

    public event EventHandler? DownloadsRequested;

    public event EventHandler<RecentGameRequestedEventArgs>? RecentGameRequested;

    public event EventHandler? ExitRequested;

    public bool IsEnabled => Volatile.Read(ref _enabledState) != 0;

    public void SetEnabled(bool enabled)
    {
        ThrowIfDisposed();
        InvokeOnDispatcher(() =>
        {
            _notifyIcon.Visible = enabled;
            Volatile.Write(ref _enabledState, enabled ? 1 : 0);
        });
    }

    public void SetRecentlyPlayed(IEnumerable<TrayRecentGame> games)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(games);

        var snapshot = new List<TrayRecentGame>(MaximumRecentGames);
        var seenAppIds = new HashSet<uint>();
        foreach (var game in games)
        {
            if (game is null)
            {
                throw new ArgumentException("Recently played items cannot contain null values.", nameof(games));
            }

            if (seenAppIds.Add(game.AppId))
            {
                snapshot.Add(game);
            }

            if (snapshot.Count == MaximumRecentGames)
            {
                break;
            }
        }

        InvokeOnDispatcher(() => RebuildRecentlyPlayedMenu(snapshot));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        void DisposeCore()
        {
            Volatile.Write(ref _enabledState, 0);
            _notifyIcon.Visible = false;
            _notifyIcon.DoubleClick -= OnNotifyIconDoubleClick;
            _notifyIcon.ContextMenuStrip = null;
            _notifyIcon.Dispose();
            _contextMenu.Dispose();
            _ownedIcon?.Dispose();

            OpenRequested = null;
            LibraryRequested = null;
            DownloadsRequested = null;
            RecentGameRequested = null;
            ExitRequested = null;
        }

        if (_dispatcher.CheckAccess() || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            DisposeCore();
        }
        else
        {
            _dispatcher.Invoke(DisposeCore);
        }

        GC.SuppressFinalize(this);
    }

    private void BuildContextMenu()
    {
        var openItem = new Forms.ToolStripMenuItem("Open Material Steam");
        openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        var libraryItem = new Forms.ToolStripMenuItem("Library");
        libraryItem.Click += (_, _) => LibraryRequested?.Invoke(this, EventArgs.Empty);

        var downloadsItem = new Forms.ToolStripMenuItem("Downloads");
        downloadsItem.Click += (_, _) => DownloadsRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new Forms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _contextMenu.Items.Add(openItem);
        _contextMenu.Items.Add(new Forms.ToolStripSeparator());
        _contextMenu.Items.Add(libraryItem);
        _contextMenu.Items.Add(downloadsItem);
        _contextMenu.Items.Add(_recentlyPlayedMenu);
        _contextMenu.Items.Add(new Forms.ToolStripSeparator());
        _contextMenu.Items.Add(exitItem);

        RebuildRecentlyPlayedMenu([]);
    }

    private void RebuildRecentlyPlayedMenu(IReadOnlyList<TrayRecentGame> games)
    {
        while (_recentlyPlayedMenu.DropDownItems.Count > 0)
        {
            var oldItem = _recentlyPlayedMenu.DropDownItems[0];
            _recentlyPlayedMenu.DropDownItems.RemoveAt(0);
            oldItem.Dispose();
        }

        if (games.Count == 0)
        {
            _recentlyPlayedMenu.DropDownItems.Add(new Forms.ToolStripMenuItem("No recent games")
            {
                Enabled = false,
            });
            return;
        }

        foreach (var game in games)
        {
            var item = new Forms.ToolStripMenuItem(game.Title)
            {
                AccessibleName = $"Open {game.Title}",
                ToolTipText = game.Title,
            };
            item.Click += (_, _) => RecentGameRequested?.Invoke(this, new RecentGameRequestedEventArgs(game));
            _recentlyPlayedMenu.DropDownItems.Add(item);
        }
    }

    private void OnNotifyIconDoubleClick(object? sender, EventArgs e)
    {
        OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    private void InvokeOnDispatcher(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            throw new InvalidOperationException("The application dispatcher is shutting down.");
        }

        _dispatcher.Invoke(action);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
    }

    private static Icon? TryLoadApplicationIcon()
    {
        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
        {
            return null;
        }

        try
        {
            return Icon.ExtractAssociatedIcon(processPath);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (ExternalException)
        {
            return null;
        }
    }
}
