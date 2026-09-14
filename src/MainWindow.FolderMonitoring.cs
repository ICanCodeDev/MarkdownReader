using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MarkdownReader;

public partial class MainWindow
{
    private FileSystemWatcher? _folderWatcher;
    private DispatcherTimer? _folderRefreshTimer;
    private DispatcherTimer? _folderReconcileTimer;
    private CancellationTokenSource? _folderMonitoringCancellation;
    private bool _folderScanRunning;
    private bool _folderRefreshPending;
    private bool _folderSearchPending;

    private void StartWatchingFolder()
    {
        StopWatchingFolder();
        if (_isClosed || IsSingleDocumentMode || string.IsNullOrWhiteSpace(_rootPath)) return;

        _folderMonitoringCancellation = new CancellationTokenSource();
        _folderRefreshTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _folderRefreshTimer.Tick += async (_, _) => await RefreshWatchedFolderAsync();

        // Reconcile periodically as well: notifications can be lost, a network share
        // can disconnect, or the watched root itself can be deleted and recreated.
        _folderReconcileTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _folderReconcileTimer.Tick += async (_, _) => await RefreshWatchedFolderAsync();
        _folderReconcileTimer.Start();
        EnsureFolderWatcher();
    }

    private void EnsureFolderWatcher()
    {
        if (!Directory.Exists(_rootPath))
        {
            _folderWatcher?.Dispose();
            _folderWatcher = null;
            return;
        }
        if (_folderWatcher is not null) return;

        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(_rootPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                    | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += FolderChanged;
            watcher.Deleted += FolderChanged;
            watcher.Renamed += FolderChanged;
            watcher.Changed += FolderChanged;
            watcher.Error += FolderWatcherError;
            _folderWatcher = watcher;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            watcher?.Dispose();
            _folderWatcher = null;
            // The reconciliation timer keeps the tree current and retries watching.
        }
    }

    private void FolderChanged(object sender, FileSystemEventArgs e)
    {
        // Directory content timestamps and unsupported file writes do not affect
        // the tree or search. Name changes still require a scan of moved subtrees.
        if (e.ChangeType == WatcherChangeTypes.Changed && !SupportedFileTypes.IsSupportedFile(e.FullPath)) return;
        QueueFolderRefresh(sender);
    }

    private void FolderWatcherError(object sender, ErrorEventArgs e) => QueueFolderRefresh(sender, restartWatcher: true);

    private void QueueFolderRefresh(object sender, bool restartWatcher = false)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            // Disposed watchers can still have callbacks queued after a tab switch.
            if (_isClosed || !ReferenceEquals(sender, _folderWatcher)) return;
            if (restartWatcher)
            {
                _folderWatcher.Dispose();
                _folderWatcher = null;
            }
            _folderSearchPending = true;
            _folderRefreshTimer?.Stop();
            _folderRefreshTimer?.Start();
        }));
    }

    private async Task RefreshWatchedFolderAsync()
    {
        _folderRefreshTimer?.Stop();
        if (_isClosed || _folderMonitoringCancellation is not { } monitoring) return;
        if (_folderScanRunning)
        {
            _folderRefreshPending = true;
            return;
        }

        _folderScanRunning = true;
        _folderRefreshPending = false;
        var refreshSearch = _folderSearchPending;
        _folderSearchPending = false;
        var rootPath = _rootPath;
        var exclusions = _settings.ExcludedFolders.ToArray();
        var cancellationToken = monitoring.Token;
        try
        {
            EnsureFolderWatcher();
            var files = await Task.Run(() => MarkdownSearch.EnumerateSupportedFiles(
                rootPath, cancellationToken, exclusions).ToList(), cancellationToken);
            if (_isClosed || !ReferenceEquals(monitoring, _folderMonitoringCancellation)) return;

            var previousFiles = FlattenTree(RootItems).Where(item => !item.IsDirectory)
                .Select(item => item.FullPath).ToHashSet(StringComparer.Ordinal);
            var treeChanged = !previousFiles.SetEquals(files);
            if (treeChanged)
            {
                var scrollOffset = FindVisualChild<ScrollViewer>(FileTree)?.VerticalOffset ?? 0;
                _isSynchronizingTreeSelection = true;
                try
                {
                    ReconcileTreeItems(RootItems, files.Count > 0
                        ? [MarkdownFileTreeBuilder.Build(rootPath, files)] : []);
                    HasFiles = files.Count > 0;
                }
                finally { _isSynchronizingTreeSelection = false; }

                // Keep surviving item objects, including their expansion/selection,
                // and restore the viewport after WPF lays out inserted/removed rows.
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_isClosed && ReferenceEquals(monitoring, _folderMonitoringCancellation))
                        FindVisualChild<ScrollViewer>(FileTree)?.ScrollToVerticalOffset(scrollOffset);
                }), DispatcherPriority.Loaded);
            }
            if ((treeChanged || refreshSearch) && MarkdownSearch.IsQueryLongEnough(SearchQuery))
                _ = RunSearchAsync(SearchQuery);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(monitoring, _folderMonitoringCancellation))
            {
                _folderScanRunning = false;
                if (_folderRefreshPending || _folderSearchPending) _folderRefreshTimer?.Start();
            }
        }
    }

    private static void ReconcileTreeItems(ObservableCollection<FileSystemItem> current, IEnumerable<FileSystemItem> updated)
    {
        var existing = current.ToDictionary(item => item.FullPath, StringComparer.Ordinal);
        var desired = updated.Select(item => existing.TryGetValue(item.FullPath, out var previous)
            && previous.IsDirectory == item.IsDirectory ? (Item: previous, Snapshot: item) : (Item: item, Snapshot: item)).ToList();
        var retained = desired.Select(pair => pair.Item).ToHashSet();
        for (var index = current.Count - 1; index >= 0; index--)
            if (!retained.Contains(current[index])) current.RemoveAt(index);

        for (var index = 0; index < desired.Count; index++)
        {
            var (item, snapshot) = desired[index];
            if (!ReferenceEquals(item, snapshot)) ReconcileTreeItems(item.Children, snapshot.Children);
            if (index < current.Count && ReferenceEquals(current[index], item)) continue;
            var oldIndex = current.IndexOf(item);
            if (oldIndex >= 0) current.Move(oldIndex, index);
            else current.Insert(index, item);
        }
    }

    private void StopWatchingFolder()
    {
        _folderMonitoringCancellation?.Cancel();
        _folderMonitoringCancellation?.Dispose();
        _folderMonitoringCancellation = null;
        _folderWatcher?.Dispose();
        _folderWatcher = null;
        _folderRefreshTimer?.Stop();
        _folderRefreshTimer = null;
        _folderReconcileTimer?.Stop();
        _folderReconcileTimer = null;
        _folderScanRunning = false;
        _folderRefreshPending = false;
        _folderSearchPending = false;
    }
}
