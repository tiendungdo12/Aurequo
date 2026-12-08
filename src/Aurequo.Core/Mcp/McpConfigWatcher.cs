namespace Aurequo.Core.Mcp;

/// <summary>
/// Debounced <see cref="FileSystemWatcher"/> wrapper monitoring MCP configuration files across agents
/// and workspaces for external edits while ignoring Aurequo temporary/backup files.
/// </summary>
public sealed class McpConfigWatcher : IDisposable
{
    private readonly object _sync = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly HashSet<string> _watchedFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pendingChangedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _debounceDelay;
    private Timer? _debounceTimer;
    private bool _disposed;

    /// <summary>
    /// Raised on a background thread after the debounce window elapses following one or more external config changes.
    /// </summary>
    public event EventHandler<IReadOnlyList<string>>? ConfigsChanged;

    /// <summary>
    /// Initializes a new instance of <see cref="McpConfigWatcher"/>.
    /// </summary>
    /// <param name="debounceDelay">Debounce window for coalescing burst filesystem notifications (default: 350ms).</param>
    public McpConfigWatcher(TimeSpan? debounceDelay = null)
    {
        _debounceDelay = debounceDelay is { TotalMilliseconds: >= 10 } d ? d : TimeSpan.FromMilliseconds(350);
    }

    /// <summary>
    /// Starts or restarts watching the configuration files belonging to <paramref name="targets"/>.
    /// </summary>
    public void UpdateWatchedTargets(IEnumerable<McpTargetInstance> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);

        IEnumerable<string> paths = targets
            .Where(t => !string.IsNullOrWhiteSpace(t.ConfigPath))
            .Select(t => McpSafetyGuard.ResolveFinalTargetPath(t.ConfigPath));

        UpdateWatchedFiles(paths);
    }

    /// <summary>
    /// Starts or restarts watching the specified configuration file paths.
    /// </summary>
    public void UpdateWatchedFiles(IEnumerable<string> filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            DisposeWatchersUnlocked();
            _watchedFiles.Clear();

            var directoriesToWatch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawPath in filePaths)
            {
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                string fullPath;
                try
                {
                    fullPath = McpSafetyGuard.NormalizePath(McpSafetyGuard.ResolveFinalTargetPath(rawPath));
                }
                catch
                {
                    continue;
                }

                _watchedFiles.Add(fullPath);

                string? dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    directoriesToWatch.Add(dir);
                }
            }

            foreach (string dir in directoriesToWatch)
            {
                try
                {
                    var watcher = new FileSystemWatcher(dir)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime
                    };

                    watcher.Changed += OnFsEvent;
                    watcher.Created += OnFsEvent;
                    watcher.Deleted += OnFsEvent;
                    watcher.Renamed += OnFsRenamed;
                    watcher.EnableRaisingEvents = true;

                    _watchers.Add(watcher);
                }
                catch
                {
                    // Skip directories that cannot be watched
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
            DisposeWatchersUnlocked();
            _pendingChangedPaths.Clear();
        }
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(e.FullPath))
        {
            RecordChangeIfWatched(e.FullPath);
        }
    }

    private void OnFsRenamed(object sender, RenamedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(e.OldFullPath))
        {
            RecordChangeIfWatched(e.OldFullPath);
        }

        if (!string.IsNullOrWhiteSpace(e.FullPath))
        {
            RecordChangeIfWatched(e.FullPath);
        }
    }

    private void RecordChangeIfWatched(string path)
    {
        if (path.EndsWith(".aurequo.tmp", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".aurequo.bak", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string normalized;
        try
        {
            normalized = McpSafetyGuard.NormalizePath(path);
        }
        catch
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed || !_watchedFiles.Contains(normalized))
            {
                return;
            }

            _pendingChangedPaths.Add(normalized);
            if (_debounceTimer is null)
            {
                _debounceTimer = new Timer(OnDebounceElapsed, null, _debounceDelay, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _debounceTimer.Change(_debounceDelay, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void OnDebounceElapsed(object? state)
    {
        List<string> snapshot;
        lock (_sync)
        {
            if (_disposed || _pendingChangedPaths.Count == 0)
            {
                return;
            }

            snapshot = _pendingChangedPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            _pendingChangedPaths.Clear();
        }

        ConfigsChanged?.Invoke(this, snapshot);
    }

    private void DisposeWatchersUnlocked()
    {
        foreach (FileSystemWatcher watcher in _watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Changed -= OnFsEvent;
                watcher.Created -= OnFsEvent;
                watcher.Deleted -= OnFsEvent;
                watcher.Renamed -= OnFsRenamed;
                watcher.Dispose();
            }
            catch
            {
            }
        }

        _watchers.Clear();
    }
}
