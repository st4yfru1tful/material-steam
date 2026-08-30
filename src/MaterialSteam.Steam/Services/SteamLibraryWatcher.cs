using System.Text.RegularExpressions;
using MaterialSteam.Core;
using MaterialSteam.Models;

namespace MaterialSteam.Steam.Services;

public sealed partial class SteamLibraryWatcher : ISteamLibraryWatcher
{
    private readonly object _gate = new();
    private readonly TimeSpan _debounceDelay;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly HashSet<string> _pendingPaths = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _debounceCancellation;
    private SteamLibraryChangeKind _pendingKind = SteamLibraryChangeKind.ContentChanged;
    private bool _started;
    private bool _disposed;

    public SteamLibraryWatcher(TimeSpan? debounceDelay = null)
    {
        _debounceDelay = debounceDelay ?? TimeSpan.FromMilliseconds(450);
        if (_debounceDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(debounceDelay));
        }
    }

    public event EventHandler<SteamLibraryChangedEventArgs>? Changed;

    public void Start(SteamInstallation installation, IReadOnlyCollection<SteamLibraryFolder> libraries)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(libraries);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopCore();

            var directories = libraries
                .Select(library => library.SteamAppsDirectory)
                .Append(installation.SteamAppsDirectory)
                .Append(installation.ConfigurationDirectory)
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var directory in directories)
            {
                var watcher = new FileSystemWatcher(directory)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName |
                                   NotifyFilters.DirectoryName |
                                   NotifyFilters.LastWrite |
                                   NotifyFilters.Size,
                    Filter = "*",
                    InternalBufferSize = 16 * 1024,
                };
                watcher.Changed += OnChanged;
                watcher.Created += OnChanged;
                watcher.Deleted += OnChanged;
                watcher.Renamed += OnRenamed;
                watcher.Error += OnError;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }

            _started = true;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopCore();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            StopCore();
            _disposed = true;
        }

        GC.SuppressFinalize(this);
    }

    private void OnChanged(object sender, FileSystemEventArgs eventArgs)
    {
        if (!IsRelevant(eventArgs.Name))
        {
            return;
        }

        var kind = string.Equals(Path.GetFileName(eventArgs.FullPath), "libraryfolders.vdf", StringComparison.OrdinalIgnoreCase)
            ? SteamLibraryChangeKind.LibrariesChanged
            : SteamLibraryChangeKind.ContentChanged;
        QueueChange(eventArgs.FullPath, kind);
    }

    private void OnRenamed(object sender, RenamedEventArgs eventArgs)
    {
        if (IsRelevant(eventArgs.OldName))
        {
            QueueChange(eventArgs.OldFullPath, ClassifyPath(eventArgs.OldFullPath));
        }

        if (IsRelevant(eventArgs.Name))
        {
            QueueChange(eventArgs.FullPath, ClassifyPath(eventArgs.FullPath));
        }
    }

    private void OnError(object sender, ErrorEventArgs eventArgs)
    {
        var path = sender is FileSystemWatcher watcher ? watcher.Path : string.Empty;
        QueueChange(path, SteamLibraryChangeKind.WatcherOverflow);
    }

    private void QueueChange(string path, SteamLibraryChangeKind kind)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (!_started || _disposed)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                _pendingPaths.Add(path);
            }

            _pendingKind = HigherPriority(_pendingKind, kind);
            _debounceCancellation?.Cancel();
            _debounceCancellation?.Dispose();
            _debounceCancellation = new CancellationTokenSource();
            token = _debounceCancellation.Token;
        }

        _ = PublishAfterDelayAsync(token);
    }

    private async Task PublishAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_debounceDelay, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        SteamLibraryChange change;
        lock (_gate)
        {
            if (cancellationToken.IsCancellationRequested || !_started || _disposed)
            {
                return;
            }

            change = new SteamLibraryChange(
                _pendingKind,
                _pendingPaths.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
                DateTimeOffset.UtcNow);
            _pendingPaths.Clear();
            _pendingKind = SteamLibraryChangeKind.ContentChanged;
        }

        try
        {
            Changed?.Invoke(this, new SteamLibraryChangedEventArgs(change));
        }
        catch
        {
            // A consumer event handler cannot be allowed to stop filesystem monitoring.
        }
    }

    private void StopCore()
    {
        _started = false;
        _debounceCancellation?.Cancel();
        _debounceCancellation?.Dispose();
        _debounceCancellation = null;
        _pendingPaths.Clear();
        _pendingKind = SteamLibraryChangeKind.ContentChanged;

        foreach (var watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Changed -= OnChanged;
            watcher.Created -= OnChanged;
            watcher.Deleted -= OnChanged;
            watcher.Renamed -= OnRenamed;
            watcher.Error -= OnError;
            watcher.Dispose();
        }

        _watchers.Clear();
    }

    private static bool IsRelevant(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var fileName = Path.GetFileName(name);
        return string.Equals(fileName, "libraryfolders.vdf", StringComparison.OrdinalIgnoreCase) ||
               ManifestFileRegex().IsMatch(fileName);
    }

    private static SteamLibraryChangeKind ClassifyPath(string path) =>
        string.Equals(Path.GetFileName(path), "libraryfolders.vdf", StringComparison.OrdinalIgnoreCase)
            ? SteamLibraryChangeKind.LibrariesChanged
            : SteamLibraryChangeKind.ContentChanged;

    private static SteamLibraryChangeKind HigherPriority(SteamLibraryChangeKind left, SteamLibraryChangeKind right) =>
        Priority(left) >= Priority(right) ? left : right;

    private static int Priority(SteamLibraryChangeKind kind) => kind switch
    {
        SteamLibraryChangeKind.WatcherOverflow => 2,
        SteamLibraryChangeKind.LibrariesChanged => 1,
        _ => 0,
    };

    [GeneratedRegex(@"^appmanifest_\d+\.acf(?:\..+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ManifestFileRegex();
}
