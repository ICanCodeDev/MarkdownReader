using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace MarkdownReader;

public partial class MainWindow
{
    private FolderTab? _activeFolderTab;
    /// <summary>The active folder tab or, while the welcome page covers the open tabs, the one it was opened from.</summary>
    private FolderTab? _lastFolderTab;
    private FolderTabState _documentFolderState = new();
    private bool _restoreSession;
    private double _searchPaneWidth = 400;
    private string _previewToken = "";
    private ulong _previewNavigationId;
    private HwndSource? _windowSource;
    private readonly HashSet<System.Windows.Controls.TextBox> _restoringEditors = [];
    private int _workspaceVersion;

    public ObservableCollection<FolderTab> FolderTabs { get; } = [];
    public bool IsFolderTabMode => !IsSingleDocumentMode && _settings.FolderViewMode == FolderViewMode.FolderTabs;
    public Visibility FolderTabsVisibility => IsFolderTabMode ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DocumentTabsVisibility => !IsSingleDocumentMode && !IsFolderTabMode ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DocumentTitleVisibility => IsSingleDocumentMode || IsFolderTabMode ? Visibility.Visible : Visibility.Collapsed;
    public bool CanGoBack => IsFolderTabMode && _activeFolderTab?.State.History.CanGoBack == true;
    public bool CanGoForward => IsFolderTabMode && _activeFolderTab?.State.History.CanGoForward == true;

    private void NotifyNavigationMode()
    {
        foreach (var name in new[] { nameof(IsFolderTabMode), nameof(FolderTabsVisibility), nameof(DocumentTabsVisibility),
            nameof(DocumentTitleVisibility), nameof(TabArrowWidth), nameof(DocumentMenuToolTip),
            nameof(CanGoBack), nameof(CanGoForward), nameof(PreviewVisibility), nameof(EditorVisibility),
            nameof(TitleBarDocumentTabsVisibility), nameof(TitleBarAppNameVisibility) })
            OnPropertyChanged(name);
        NotifyDocumentChrome();
    }

    private static IEnumerable<FileSystemItem> FlattenTree(IEnumerable<FileSystemItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in FlattenTree(item.Children)) yield return child;
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T result) return result;
            if (FindVisualChild<T>(child) is { } descendant) return descendant;
        }
        return null;
    }

    private void CaptureWorkspace()
    {
        var state = _activeFolderTab?.State ?? _documentFolderState;
        state.RootPath = _rootPath;
        state.ActiveDocumentPath = _activeDocument is { IsSample: false } document ? document.FullPath : null;
        state.SearchQuery = SearchQuery;
        state.IsSearchVisible = IsSearchVisible;
        state.SelectedSearchFile = SelectedSearchHit?.FilePath;
        state.SelectedSearchMatch = SelectedSearchHit?.MatchIndex ?? 0;
        state.ExpandedFolders = FlattenTree(RootItems).Where(item => item.IsDirectory && item.IsExpanded)
            .Select(item => item.FullPath).ToList();
        state.HasTreeState = true;
        state.FolderWidth = FolderColumn.Width.Value;
        state.SearchWidth = IsSearchVisible ? SearchColumn.Width.Value : _searchPaneWidth;
        state.TreeScrollOffset = FindVisualChild<ScrollViewer>(FileTree)?.VerticalOffset ?? 0;
        state.SearchScrollOffset = FindVisualChild<ScrollViewer>(SearchTree)?.VerticalOffset ?? 0;
        foreach (var open in OpenDocuments)
        {
            open.ViewState.Path = open.FullPath;
            open.ViewState.IsEditor = open.IsEditor;
            open.ViewState.WordWrap = open.WordWrap;
        }
        state.Documents = OpenDocuments.Where(open => !open.IsSample).Select(open => open.ViewState).ToList();
        if (_activeFolderTab is { } tab) tab.Documents = OpenDocuments.ToList();
        CaptureHistoryPosition();
    }

    private void CaptureHistoryPosition()
    {
        if (_activeFolderTab?.State.History is { } history && _activeDocument is { } document
            && history.Index >= 0 && history.Index < history.Entries.Count)
        {
            var entry = history.Entries[history.Index];
            if (PathUtilities.SamePath(entry.Path, document.FullPath))
            {
                entry.ScrollX = document.ViewState.ScrollX;
                entry.ScrollY = document.ViewState.ScrollY;
            }
        }
    }

    private List<OpenDocument> RestoreDocuments(FolderTabState state, bool oneDocument)
    {
        var documents = new List<OpenDocument>();
        foreach (var saved in state.Documents)
        {
            if (oneDocument && !PathUtilities.SamePath(saved.Path, state.ActiveDocumentPath)) continue;
            if (!SupportedFileTypes.IsSupportedFile(saved.Path) || !File.Exists(saved.Path)) continue;
            try
            {
                var document = new OpenDocument(saved.Path, Path.GetFileName(saved.Path), File.ReadAllText(saved.Path),
                    SupportedFileTypes.GetKind(saved.Path)) { ViewState = saved };
                // A restored session always opens documents for reading, never in the editor.
                saved.IsEditor = false;
                documents.Add(document);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return documents;
    }

    private void RestoreWorkspace(FolderTabState state, IEnumerable<OpenDocument> documents)
    {
        var version = ++_workspaceVersion;
        ClearDocuments();
        _rootPath = state.RootPath;
        _folderPaneWidth = new GridLength(Math.Clamp(state.FolderWidth, 240, 1200));
        FolderColumn.Width = _folderPaneWidth;
        _searchQuery = state.SearchQuery;
        OnPropertyChanged(nameof(SearchQuery));
        IsSearchVisible = state.IsSearchVisible;
        _searchPaneWidth = Math.Clamp(state.SearchWidth, 240, 1200);
        ApplySearchColumnWidths();
        var files = ReloadFileTree();
        foreach (var document in documents)
        {
            OpenDocuments.Add(document);
            WatchDocument(document);
        }
        var active = OpenDocuments.FirstOrDefault(document => PathUtilities.SamePath(document.FullPath, state.ActiveDocumentPath))
            ?? OpenDocuments.FirstOrDefault();
        if (active is not null) ActivateDocument(active);
        else if (MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, files) is { } initial) OpenFile(initial);
        else OpenSampleDocument();

        if (state.HasTreeState)
        {
            var expanded = new HashSet<string>(state.ExpandedFolders, StringComparer.OrdinalIgnoreCase);
            foreach (var item in FlattenTree(RootItems)) item.IsExpanded = expanded.Contains(item.FullPath);
        }
        Title = $"Simple Markdown Viewer - {_rootPath}";
        NotifyNavigationMode();
        _ = RestoreWorkspaceSearchAsync(state, version);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (version == _workspaceVersion)
                FindVisualChild<ScrollViewer>(FileTree)?.ScrollToVerticalOffset(state.TreeScrollOffset);
        }),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private async Task RestoreWorkspaceSearchAsync(FolderTabState state, int version)
    {
        var query = state.SearchQuery;
        await RunSearchAsync(query);
        if (version != _workspaceVersion || SearchQuery != query
            || !ReferenceEquals(state, _activeFolderTab?.State ?? _documentFolderState) || _isClosed) return;
        SelectedSearchHit = SearchGroups.SelectMany(group => group.Hits).FirstOrDefault(hit =>
            PathUtilities.SamePath(hit.FilePath, state.SelectedSearchFile) && hit.MatchIndex == state.SelectedSearchMatch);
        // Restore highlighting without jumping away from the saved document scroll position.
        await UpdatePreviewSearchHighlightsAsync(scrollToHit: false);
        if (version != _workspaceVersion) return;
        SearchTree.UpdateLayout();
        FindVisualChild<ScrollViewer>(SearchTree)?.ScrollToVerticalOffset(state.SearchScrollOffset);
    }

    private bool TryRestoreSession()
    {
        if (!_restoreSession || _settings.Session is not { } session) return false;
        session.RemoveUnavailableFolders();
        Width = Math.Clamp(session.WindowWidth, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
        Height = Math.Clamp(session.WindowHeight, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
        if (session.IsMaximized) WindowState = WindowState.Maximized;
        if (IsFolderTabMode)
        {
            foreach (var state in session.Tabs)
            {
                FolderTabs.Add(new FolderTab(state) { Documents = RestoreDocuments(state, oneDocument: true) });
            }
            if (FolderTabs.Count > 0) ActivateFolderTab(FolderTabs[session.ActiveTabIndex], captureCurrent: false);
            else ShowEmptyFolderScreen();
        }
        else if (session.Tabs.ElementAtOrDefault(session.ActiveTabIndex) is { } state)
        {
            _documentFolderState = state;
            RestoreWorkspace(state, RestoreDocuments(state, oneDocument: false));
        }
        else return false;
        return true;
    }

    private void SaveSession()
    {
        if (IsSingleDocumentMode) return;
        CaptureWorkspace();
        foreach (var tab in FolderTabs.Where(tab => !ReferenceEquals(tab, _activeFolderTab)))
        {
            foreach (var document in tab.Documents)
            {
                document.ViewState.IsEditor = document.IsEditor;
                document.ViewState.WordWrap = document.WordWrap;
            }
        }
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _settings.Session = new ReaderSession
        {
            Tabs = IsFolderTabMode ? FolderTabs.Select(tab => tab.State).ToList() : [_documentFolderState],
            ActiveTabIndex = Math.Max(0, FolderTabs.IndexOf(_activeFolderTab ?? _lastFolderTab!)),
            WindowWidth = bounds.Width,
            WindowHeight = bounds.Height,
            IsMaximized = WindowState == WindowState.Maximized
        };
        _settings.Save();
    }

    /// <summary>Opens the folder in a new tab, or switches to the tab that already has it open.</summary>
    private void AddFolderTab(string path)
    {
        if (!Directory.Exists(path)) return;
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var tab = FolderTabs.FirstOrDefault(open =>
            PathUtilities.SamePath(Path.TrimEndingDirectorySeparator(open.RootPath), path));
        if (tab is null)
        {
            tab = new FolderTab(new FolderTabState { RootPath = path });
            FolderTabs.Add(tab);
        }
        ActivateFolderTab(tab);
        SaveLastOpenedFolder(tab.RootPath);
    }

    private void ActivateFolderTab(FolderTab tab, bool captureCurrent = true)
    {
        if (ReferenceEquals(tab, _activeFolderTab)) return;
        if (captureCurrent && _activeFolderTab is not null) CaptureWorkspace();
        _activeFolderTab = _lastFolderTab = tab;
        foreach (var item in FolderTabs) item.IsActive = ReferenceEquals(item, tab);
        RestoreWorkspace(tab.State, tab.Documents.ToList());
    }

    private bool ConfirmFolderDocumentClose(OpenDocument document)
    {
        if (!document.IsDirty) return true;
        var dialog = new UnsavedChangesDialog(document.Title, allowSave: true) { Owner = this };
        dialog.ShowDialog();
        if (dialog.Choice == UnsavedChangesChoice.Cancel) return false;
        if (dialog.Choice == UnsavedChangesChoice.Discard)
        {
            document.DiscardEdit();
            ResumeResolvedDocument(document);
            return true;
        }
        try
        {
            File.WriteAllText(document.FullPath, document.Content);
            document.AcceptEdit();
            ResumeResolvedDocument(document);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.ShowError(this, "Couldn't save the file", "", ex.Message);
            return false;
        }
    }

    private void ResumeResolvedDocument(OpenDocument document)
    {
        // A later prompt may cancel the overall operation, leaving this document open.
        if (OpenDocuments.Contains(document)) WatchDocument(document);
        if (ReferenceEquals(document, _activeDocument)) ActivateDocument(document);
    }

    private void CloseFolderTab(FolderTab tab)
    {
        var documents = ReferenceEquals(tab, _activeFolderTab) ? OpenDocuments.ToList() : tab.Documents;
        if (!documents.All(ConfirmFolderDocumentClose)) return;
        var index = FolderTabs.IndexOf(tab);
        if (index < 0) return;
        FolderTabs.Remove(tab);
        if (ReferenceEquals(tab, _lastFolderTab))
            _lastFolderTab = FolderTabs.ElementAtOrDefault(Math.Min(index, FolderTabs.Count - 1));
        if (!ReferenceEquals(tab, _activeFolderTab)) return;
        _activeFolderTab = null;
        if (FolderTabs.Count > 0) ActivateFolderTab(FolderTabs[Math.Min(index, FolderTabs.Count - 1)], captureCurrent: false);
        else ShowEmptyFolderScreen();
    }

    /// <summary>Shows the welcome page to open another folder from; the open tabs stay and selecting one returns to it.</summary>
    private void AddFolderTab_Click(object sender, RoutedEventArgs e)
    {
        if (_activeFolderTab is { } tab)
        {
            CaptureWorkspace();
            tab.IsActive = false;
            _activeFolderTab = null;
        }
        ShowEmptyFolderScreen();
    }

    /// <summary>No folder tab is active: the welcome page offers to open a folder or a file.</summary>
    private void ShowEmptyFolderScreen()
    {
        _workspaceVersion++;
        StopWatchingFolder();
        ClearDocuments();
        _rootPath = "";
        RootItems.Clear();
        HasFiles = false;
        SearchQuery = "";
        IsSearchVisible = false;
        Title = "Simple Markdown Viewer";
        OpenSampleDocument();
        NotifyNavigationMode();
    }

    private bool ChangeFolderViewMode(FolderViewMode mode)
    {
        if (_settings.FolderViewMode == mode) return true;
        if (IsSingleDocumentMode)
        {
            _settings.FolderViewMode = mode;
            // Single-document windows keep their existing layout.
            if (_settings.Session is { } session && session.Tabs.ElementAtOrDefault(session.ActiveTabIndex) is { } savedState)
            {
                session.Tabs = [savedState];
                session.ActiveTabIndex = 0;
                savedState.Documents = savedState.Documents.Where(document => PathUtilities.SamePath(document.Path, savedState.ActiveDocumentPath)).ToList();
                if (savedState.ActiveDocumentPath is { } path) savedState.History.Visit(path);
            }
            return true;
        }
        // From the welcome page, the tab it was opened from is the one to keep.
        if (_activeFolderTab is null && _lastFolderTab is { } last && FolderTabs.Contains(last))
            ActivateFolderTab(last, captureCurrent: false);
        CaptureWorkspace();
        var closing = IsFolderTabMode
            ? FolderTabs.Where(tab => !ReferenceEquals(tab, _activeFolderTab)).SelectMany(tab => tab.Documents)
            : OpenDocuments.Where(document => !ReferenceEquals(document, _activeDocument));
        if (!closing.ToList().All(ConfirmFolderDocumentClose)) return false;
        var state = _activeFolderTab?.State ?? _documentFolderState;
        var current = _activeDocument;
        var documents = current is null ? new List<OpenDocument>() : new List<OpenDocument> { current };
        state.Documents = documents.Where(document => !document.IsSample).Select(document => document.ViewState).ToList();
        _settings.FolderViewMode = mode;
        FolderTabs.Clear();
        _activeFolderTab = null;
        if (mode == FolderViewMode.FolderTabs && Directory.Exists(state.RootPath))
        {
            var tab = new FolderTab(state) { Documents = documents };
            // The tab owns this state now; with no tab active, the window captures into a separate one.
            _documentFolderState = new FolderTabState();
            if (current is { IsSample: false }) state.History.Visit(current.FullPath);
            FolderTabs.Add(tab);
            ActivateFolderTab(tab, captureCurrent: false);
        }
        else if (mode == FolderViewMode.DocumentTabs && Directory.Exists(state.RootPath))
        {
            _documentFolderState = state;
            RestoreWorkspace(state, documents);
        }
        else ShowEmptyFolderScreen();
        NotifyNavigationMode();
        SaveSession();
        return true;
    }

    private bool NavigateFolderDocument(string path, int historyIndex = -1)
    {
        if (_activeFolderTab is not { } tab) return false;
        if (!SupportedFileTypes.IsSupportedFile(path)) return false;
        path = Path.GetFullPath(path);
        if (!PathUtilities.IsWithinFolder(path, tab.RootPath))
        {
            if (File.Exists(path)) new MainWindow(path).Show();
            return false;
        }
        if (PathUtilities.SamePath(_activeDocument?.FullPath, path) && historyIndex < 0) return true;
        try
        {
            var document = new OpenDocument(path, Path.GetFileName(path), File.ReadAllText(path), SupportedFileTypes.GetKind(path));
            if (_activeDocument is { } current && !ConfirmFolderDocumentClose(current))
            {
                SynchronizeTreeSelection(current);
                return false;
            }
            CaptureHistoryPosition();
            var history = tab.State.History;
            if (historyIndex >= 0)
            {
                history.Index = historyIndex;
                var entry = history.Entries[historyIndex];
                document.ViewState.ScrollX = entry.ScrollX;
                document.ViewState.ScrollY = entry.ScrollY;
            }
            else history.Visit(path);
            StopWatchingAllDocuments();
            OpenDocuments.Clear();
            OpenDocuments.Add(document);
            WatchDocument(document);
            ActivateDocument(document);
            NotifyNavigationMode();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.ShowError(this, "Couldn't open the file", path, ex.Message);
            if (_activeDocument is { } current) SynchronizeTreeSelection(current);
            return false;
        }
    }

    private void NavigateHistory(int direction)
    {
        if (!IsFolderTabMode || _activeFolderTab is not { } tab) return;
        var index = tab.State.History.FindAvailable(direction, path => File.Exists(path)
            && SupportedFileTypes.IsSupportedFile(path) && PathUtilities.IsWithinFolder(path, tab.RootPath));
        if (index < 0) return;
        if (NavigateFolderDocument(tab.State.History.Entries[index].Path, index))
        {
            SelectedSearchHit = null;
            _ = UpdatePreviewSearchHighlightsAsync(scrollToHit: false);
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => NavigateHistory(-1);
    private void Forward_Click(object sender, RoutedEventArgs e) => NavigateHistory(1);

    private void RestoreEditorPosition(System.Windows.Controls.TextBox editor)
    {
        if (editor.DataContext is not OpenDocument document) return;
        var caret = document.ViewState.CaretIndex;
        var offset = document.ViewState.EditorScrollOffset;
        _restoringEditors.Add(editor);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (editor.IsVisible)
            {
                editor.CaretIndex = Math.Clamp(caret, 0, editor.Text.Length);
                editor.ScrollToVerticalOffset(offset);
                editor.Focus();
                if (ReferenceEquals(document, _activeDocument)) UpdateEditorCaretPosition(editor);
            }
            _restoringEditors.Remove(editor);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void EditorSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox { IsVisible: true, DataContext: OpenDocument document } editor
            && !_restoringEditors.Contains(editor))
        {
            document.ViewState.CaretIndex = editor.CaretIndex;
        }

        if (sender is System.Windows.Controls.TextBox { IsVisible: true, DataContext: OpenDocument active } activeEditor
            && ReferenceEquals(active, _activeDocument))
        {
            UpdateEditorCaretPosition(activeEditor);
        }
    }

    private void EditorScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox { IsVisible: true, DataContext: OpenDocument document } editor
            && !_restoringEditors.Contains(editor)) document.ViewState.EditorScrollOffset = editor.VerticalOffset;
    }
    private void CloseFolderTab_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: FolderTab tab }) CloseFolderTab(tab);
    }
    private void FolderTab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: FolderTab tab }) return;
        if (e.OriginalSource is DependencyObject source && FindButtonAncestor(source) is not null) return;
        if (e.ChangedButton == MouseButton.Middle) CloseFolderTab(tab);
        else if (e.ChangedButton == MouseButton.Left) ActivateFolderTab(tab);
        e.Handled = true;
    }

    private static System.Windows.Controls.Button? FindButtonAncestor(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Button button) return button;
            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }
        return null;
    }

    private void InitializeBrowserMouseNavigation()
    {
        _windowSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _windowSource?.AddHook(BrowserAppCommand);
        PreviewMouseDown += (_, e) =>
        {
            if (!IsFolderTabMode || e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2)) return;
            e.Handled = true;
            NavigateHistory(e.ChangedButton == MouseButton.XButton1 ? -1 : 1);
        };
    }

    private IntPtr BrowserAppCommand(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int wmAppCommand = 0x0319;
        var command = (int)((lParam.ToInt64() >> 16) & 0x7ff);
        if (message == wmAppCommand && IsFolderTabMode && command is 1 or 2)
        {
            handled = true;
            Dispatcher.BeginInvoke(new Action(() => NavigateHistory(command == 1 ? -1 : 1)));
            return new IntPtr(1);
        }
        return IntPtr.Zero;
    }

    private bool HandlePreviewStateMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var json = JsonDocument.Parse(e.WebMessageAsJson);
            var root = json.RootElement;
            if (!root.TryGetProperty("type", out var type)) return false;
            if (type.GetString() == "reader-history")
            {
                if (IsFolderTabMode && root.GetProperty("token").GetString() == _previewToken)
                {
                    var direction = root.GetProperty("direction").GetInt32();
                    if (direction is -1 or 1)
                        Dispatcher.BeginInvoke(new Action(() => NavigateHistory(direction)));
                }
                return true;
            }
            if (type.GetString() != "reader-scroll") return false;
            if (_activeDocument is { } document && root.GetProperty("token").GetString() == _previewToken)
            {
                var x = root.GetProperty("x").GetDouble();
                var y = root.GetProperty("y").GetDouble();
                if (double.IsFinite(x) && double.IsFinite(y))
                {
                    document.ViewState.ScrollX = Math.Max(0, x);
                    document.ViewState.ScrollY = Math.Max(0, y);
                }
            }
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException) { return false; }
    }

    private async Task RestorePreviewPositionAsync(ulong navigationId)
    {
        if (navigationId != _previewNavigationId || _activeDocument is not { } document) return;
        var token = _previewToken;
        var x = JsonSerializer.Serialize(document.ViewState.ScrollX);
        var y = JsonSerializer.Serialize(document.ViewState.ScrollY);
        try
        {
            await MarkdownPreview.ExecuteScriptAsync($$"""
                globalThis.readerScrollToken = {{JsonSerializer.Serialize(token)}};
                globalThis.readerFolderNavigation = {{(IsFolderTabMode ? "true" : "false")}};
                globalThis.readerRestoringScroll = true;
                scrollTo({{x}}, {{y}});
                requestAnimationFrame(() => { globalThis.readerRestoringScroll = false; });
                if (!globalThis.readerScrollInstalled) {
                    globalThis.readerScrollInstalled = true;
                    addEventListener('scroll', () => {
                        if (!globalThis.readerRestoringScroll) chrome.webview.postMessage({
                            type: 'reader-scroll', token: globalThis.readerScrollToken, x: scrollX, y: scrollY
                        });
                    });
                    for (const name of ['mousedown', 'mouseup', 'auxclick']) {
                        addEventListener(name, event => {
                            if (!globalThis.readerFolderNavigation || (event.button !== 3 && event.button !== 4)) return;
                            event.preventDefault();
                            event.stopImmediatePropagation();
                            if (name === 'mouseup') chrome.webview.postMessage({
                                type: 'reader-history', token: globalThis.readerScrollToken,
                                direction: event.button === 3 ? -1 : 1
                            });
                        }, true);
                    }
                }
                """);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }
}
