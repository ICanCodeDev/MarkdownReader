using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace MarkdownReader;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const string PreviewAssetHost = "markdownreader.assets";
    private static readonly TimeSpan DocumentReloadDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SearchDebounceDelay = TimeSpan.FromMilliseconds(300);

    private readonly AppSettings _settings;
    private readonly MarkdownRenderer _renderer = new();
    private readonly Dictionary<OpenDocument, FileSystemWatcher> _documentWatchers = [];
    private readonly Dictionary<OpenDocument, DispatcherTimer> _documentReloadTimers = [];
    private readonly Dictionary<OpenDocument, int> _documentReloadAttempts = [];
    private readonly DispatcherTimer _searchDebounceTimer;
    private readonly string _startPath;
    private CancellationTokenSource? _searchCancellation;
    private string _rootPath = "";
    private string _searchQuery = "";
    private IReadOnlyList<SearchResultGroup> _searchGroups = [];
    private string _searchFooter = "0 results found in 0 files";
    private string _fileStatus = "No file selected";
    private bool _hasFiles = true;
    private bool _isSearchVisible;
    private bool _isSynchronizingTreeSelection;
    private bool _isSingleDocumentMode;
    private bool _isClosed;
    private GridLength _folderPaneWidth = new(365);
    private OpenDocument? _activeDocument;
    private IReadOnlyList<RecentItem> _welcomeRecentItems = [];
    private SearchHit? _selectedSearchHitValue;

    /// <summary>The search result the preview is scrolled to; marked in the search pane.</summary>
    private SearchHit? SelectedSearchHit
    {
        get => _selectedSearchHitValue;
        set
        {
            if (ReferenceEquals(_selectedSearchHitValue, value)) return;
            if (_selectedSearchHitValue is { } previous) previous.IsSelected = false;
            _selectedSearchHitValue = value;
            if (value is not null) value.IsSelected = true;
        }
    }

    public MainWindow(string? startPath, AppSettings? settings = null)
    {
        _settings = settings ?? AppSettings.Load();
        InitializeComponent();
        DataContext = this;
        ApplySearchColumnWidths();
        StateChanged += (_, _) => UpdatePreviewResizeMargin();
        UpdatePreviewResizeMargin();

        _searchDebounceTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = SearchDebounceDelay
        };
        _searchDebounceTimer.Tick += SearchDebounceTimer_Tick;

        _startPath = ResolveStartPath(startPath, _settings);
        _restoreSession = string.IsNullOrWhiteSpace(startPath);
        IsSingleDocumentMode = File.Exists(_startPath) && SupportedFileTypes.IsSupportedFile(_startPath);
        Loaded += Window_Loaded;
        Closing += Window_Closing;
        Closed += Window_Closed;
        ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
        ApplyPreviewColorScheme();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<FileSystemItem> RootItems { get; } = [];
    public ObservableCollection<OpenDocument> OpenDocuments { get; } = [];

    public IReadOnlyList<SearchResultGroup> SearchGroups
    {
        get => _searchGroups;
        private set => SetField(ref _searchGroups, value);
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetField(ref _searchQuery, value))
            {
                QueueSearch(value);
            }
        }
    }

    public string SearchFooter
    {
        get => _searchFooter;
        private set => SetField(ref _searchFooter, value);
    }

    public string FileStatus
    {
        get => _fileStatus;
        private set
        {
            SetField(ref _fileStatus, value);
            NotifyDocumentChrome();
        }
    }

    public bool HasFiles
    {
        get => _hasFiles;
        private set => SetField(ref _hasFiles, value);
    }

    public bool IsSearchVisible
    {
        get => _isSearchVisible;
        private set
        {
            if (_isSearchVisible && !value) _searchPaneWidth = SearchColumn.Width.Value;
            if (!SetField(ref _isSearchVisible, value))
            {
                return;
            }

            ApplySearchColumnWidths();
            OnPropertyChanged(nameof(SearchVisibility));
            _ = UpdatePreviewSearchHighlightsAsync();
        }
    }

    public Visibility SearchVisibility => IsSearchVisible ? Visibility.Visible : Visibility.Collapsed;
    public bool CanEditActiveDocument => _activeDocument is { CanEdit: true };
    public OpenDocument? ActiveDocument => _activeDocument;
    public bool IsSingleDocumentMode
    {
        get => _isSingleDocumentMode;
        private set
        {
            if (!SetField(ref _isSingleDocumentMode, value))
            {
                return;
            }

            if (value)
            {
                _folderPaneWidth = FolderColumn.Width;
                StopWatchingFolder();
            }

            FolderColumn.MinWidth = value ? 0 : 240;
            FolderColumn.Width = value ? new GridLength(0) : _folderPaneWidth;
            FolderSplitterColumn.Width = new GridLength(value ? 0 : 4);
            OnPropertyChanged(nameof(FolderViewVisibility));
            OnPropertyChanged(nameof(SingleDocumentVisibility));
            OnPropertyChanged(nameof(TabArrowWidth));
            OnPropertyChanged(nameof(DocumentMenuToolTip));
            NotifyNavigationMode();
        }
    }
    public Visibility FolderViewVisibility => IsSingleDocumentMode ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SingleDocumentVisibility => IsSingleDocumentMode ? Visibility.Visible : Visibility.Collapsed;
    public GridLength TabArrowWidth => new(IsSingleDocumentMode || IsFolderTabMode ? 0 : 36);
    public string DocumentMenuToolTip => IsSingleDocumentMode ? "Open" : IsFolderTabMode ? "Open folders" : "Open tabs";
    public Visibility PreviewVisibility => _activeDocument is { IsEditor: true }
        ? Visibility.Collapsed
        : Visibility.Visible;
    public Visibility EditorVisibility => _activeDocument is { IsEditor: true }
        ? Visibility.Visible
        : Visibility.Collapsed;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= Window_Loaded;
        InitializeBrowserMouseNavigation();

        try
        {
            await InitializeMarkdownPreviewAsync();
        }
        catch (Exception ex)
        {
            if (_isClosed)
            {
                return;
            }

            System.Windows.MessageBox.Show(
                this,
                $"The document preview could not be started. Make sure the Microsoft Edge WebView2 Runtime is installed.\n\n{ex.Message}",
                "Preview unavailable",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
            return;
        }

        if (_isClosed)
        {
            return;
        }

        if (IsSingleDocumentMode)
        {
            OpenIndividualFile(_startPath);
        }
        else
        {
            if (!TryRestoreSession()) OpenRoot(_startPath);
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _isClosed = true;
        ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
        _windowSource?.RemoveHook(BrowserAppCommand);
        if (_activeDocument is { } document)
        {
            document.PropertyChanged -= ActiveDocument_PropertyChanged;
        }
        StopWatchingAllDocuments();
        StopWatchingFolder();
        _searchDebounceTimer.Stop();
        _searchCancellation?.Cancel();
        MarkdownPreview.Dispose();
    }

    private async Task InitializeMarkdownPreviewAsync()
    {
        var assetDirectory = Path.Combine(AppContext.BaseDirectory, "Assets");
        var searchHighlightsPath = Path.Combine(assetDirectory, "Preview", "search-highlights.js");
        var findInPagePath = Path.Combine(assetDirectory, "Preview", "find-in-page.js");
        if (!File.Exists(Path.Combine(assetDirectory, "Mermaid", "mermaid.min.js"))
            || !File.Exists(Path.Combine(assetDirectory, "Mermaid", "mermaid-bootstrap.js"))
            || !File.Exists(Path.Combine(assetDirectory, "Preview", "markdown-links.js"))
            || !File.Exists(Path.Combine(assetDirectory, "Preview", "image-viewer.js"))
            || !File.Exists(searchHighlightsPath)
            || !File.Exists(findInPagePath))
        {
            throw new FileNotFoundException("The bundled document preview assets are missing.");
        }

        var userDataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MarkdownReader",
            "WebView2");
        Directory.CreateDirectory(userDataDirectory);

        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataDirectory);
        await MarkdownPreview.EnsureCoreWebView2Async(environment);
        MarkdownPreview.CoreWebView2.SetVirtualHostNameToFolderMapping(
            PreviewAssetHost,
            assetDirectory,
            CoreWebView2HostResourceAccessKind.DenyCors);
        await MarkdownPreview.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
            await File.ReadAllTextAsync(searchHighlightsPath));
        await MarkdownPreview.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
            await File.ReadAllTextAsync(findInPagePath));
        MarkdownPreview.CoreWebView2.AddWebResourceRequestedFilter(
            $"https://{MarkdownRenderer.LocalImageHost}/*",
            CoreWebView2WebResourceContext.All);
        MarkdownPreview.CoreWebView2.WebResourceRequested += MarkdownPreview_WebResourceRequested;
        MarkdownPreview.CoreWebView2.WebMessageReceived += MarkdownPreview_WebMessageReceived;
        MarkdownPreview.CoreWebView2.NewWindowRequested += MarkdownPreview_NewWindowRequested;
        MarkdownPreview.CoreWebView2.NavigationCompleted += MarkdownPreview_NavigationCompleted;
        MarkdownPreview.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
        ApplyPreviewColorScheme();
    }

    private static string ResolveStartPath(string? startPath, AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(startPath))
        {
            var trimmed = startPath.Trim('"');
            if (Directory.Exists(trimmed) || File.Exists(trimmed))
            {
                return Path.GetFullPath(trimmed);
            }
        }

        if (!string.IsNullOrWhiteSpace(settings.LastOpenedFolder) && Directory.Exists(settings.LastOpenedFolder))
        {
            return Path.GetFullPath(settings.LastOpenedFolder);
        }

        return Directory.GetCurrentDirectory();
    }

    private bool OpenRoot(string path)
    {
        if (_settings.FolderViewMode == FolderViewMode.FolderTabs)
        {
            if (IsSingleDocumentMode)
            {
                if (!ConfirmCloseEditors()) return false;
                ClearDocuments();
                FolderTabs.Clear();
                _activeFolderTab = null;
                IsSingleDocumentMode = false;
            }
            AddFolderTab(path);
            return true;
        }
        if (!ConfirmCloseEditors())
        {
            return false;
        }

        IsSingleDocumentMode = false;
        _documentFolderState = new FolderTabState();
        _rootPath = File.Exists(path)
            ? Path.GetDirectoryName(path) ?? Directory.GetCurrentDirectory()
            : path;

        SaveLastOpenedFolder(_rootPath);

        Title = $"Simple Markdown Viewer - {_rootPath}";
        var supportedFiles = ReloadFileTree();

        ClearDocuments();
        SearchQuery = "";
        SearchFooter = FormatSearchStatus(0, 0);
        FileStatus = "No file selected";

        var initialFile = MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, supportedFiles);
        if (initialFile is not null)
        {
            OpenFile(initialFile);
        }
        else
        {
            OpenSampleDocument();
            FileStatus = HasFiles ? "Welcome" : "No files";
        }

        return true;
    }

    private void FileTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_isSynchronizingTreeSelection)
        {
            return;
        }

        if (e.NewValue is not FileSystemItem item)
        {
            return;
        }

        if (item.IsDirectory)
        {
            FileStatus = "No file selected";
            return;
        }

        if (IsFolderTabMode)
        {
            if (NavigateFolderDocument(item.FullPath)) SelectedSearchHit = null;
        }
        else OpenFile(item.FullPath);
    }

    private void Tab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: OpenDocument document })
        {
            return;
        }

        if (e.ChangedButton == MouseButton.Middle)
        {
            CloseDocument(document);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left)
        {
            ActivateDocument(document);
        }
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: OpenDocument document })
        {
            return;
        }

        CloseDocument(document);
    }

    private void EditDocument_Click(object sender, RoutedEventArgs e)
    {
        if (_activeDocument is { } document)
        {
            OpenEditor(document);
        }
    }

    private void EditorTextBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox editor && editor.IsVisible)
        {
            UpdateEditorCaretPosition(editor);
            RestoreEditorPosition(editor);
        }
    }


    private void ScrollTabsLeft_Click(object sender, RoutedEventArgs e)
    {
        ScrollTabs(-260);
    }

    private void ScrollTabsRight_Click(object sender, RoutedEventArgs e)
    {
        ScrollTabs(260);
    }

    private void TabScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        ScrollTabs(e.Delta > 0 ? -160 : 160);
        e.Handled = true;
    }

    private void TabOverflow_Click(object sender, RoutedEventArgs e)
    {
        // The tab strip's overflow button: the open tabs first, then the commands for opening more.
        var menu = new System.Windows.Controls.ContextMenu();
        var iconFont = (System.Windows.Media.FontFamily)FindResource("IconFont");
        TextBlock MenuIcon(string glyph, System.Windows.Media.Brush? foreground = null) => new()
        {
            Text = glyph,
            FontFamily = iconFont,
            FontSize = 14,
            Foreground = foreground ?? (System.Windows.Media.Brush)FindResource("PrimaryTextBrush")
        };

        if (IsFolderTabMode)
        {
            foreach (var tab in FolderTabs)
            {
                var folderItem = new System.Windows.Controls.MenuItem
                {
                    Header = tab.Title.Replace("_", "__"), // A single "_" would be taken as an access key.
                    ToolTip = tab.RootPath,
                    Icon = MenuIcon("\uE8B7"),
                    FontWeight = tab.IsActive ? FontWeights.SemiBold : FontWeights.Normal
                };
                folderItem.Click += (_, _) => ActivateFolderTab(tab);
                menu.Items.Add(folderItem);
            }
        }
        else if (!IsSingleDocumentMode)
        {
            foreach (var document in OpenDocuments)
            {
                var menuItem = new System.Windows.Controls.MenuItem
                {
                    Header = document.DisplayTitle.Replace("_", "__"),
                    Icon = MenuIcon(document.Glyph, document.GlyphBrush),
                    FontWeight = document.IsActive ? FontWeights.SemiBold : FontWeights.Normal,
                    Tag = document
                };
                menuItem.Click += OverflowTab_Click;
                menu.Items.Add(menuItem);
            }

            if (OpenDocuments.Count == 0)
            {
                menu.Items.Add(new System.Windows.Controls.MenuItem { Header = "No open files", IsEnabled = false });
            }
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new System.Windows.Controls.Separator());
        }

        var openFileItem = new System.Windows.Controls.MenuItem { Header = "Open file\u2026", Icon = MenuIcon("\uE8E5") };
        openFileItem.Click += OpenFile_Click;
        menu.Items.Add(openFileItem);

        var openFolderItem = new System.Windows.Controls.MenuItem { Header = "Open folder\u2026", Icon = MenuIcon("\uE838") };
        openFolderItem.Click += OpenFolder_Click;
        menu.Items.Add(openFolderItem);

        if (IsSingleDocumentMode)
        {
            // Opens the document's own folder in the app's folder view.
            var containingFolderItem = new System.Windows.Controls.MenuItem
            {
                Header = "Open containing folder",
                IsEnabled = _activeDocument is { IsSample: false },
                Icon = MenuIcon("\uE8DA")
            };
            containingFolderItem.Click += SeeInFolder_Click;
            menu.Items.Add(containingFolderItem);
        }

        menu.PlacementTarget = TabOverflowButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OverflowTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem { Tag: OpenDocument document })
        {
            ActivateDocument(document);
        }
    }

    private void ToggleSearch_Click(object sender, RoutedEventArgs e)
    {
        ToggleSearch(focusSearch: !IsSearchVisible);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var exclusionsChanged = !_settings.ExcludedFolders.SequenceEqual(
            dialog.ExcludedFolders, StringComparer.OrdinalIgnoreCase);
        if (!ChangeFolderViewMode(dialog.FolderViewMode)) return;
        _settings.EditorWordWrap = dialog.DefaultWordWrap;
        _settings.Theme = dialog.Theme;
        ThemeManager.SetPreference(dialog.Theme);
        _settings.ExcludedFolders = dialog.ExcludedFolders.ToList();
        _settings.Save();

        if (exclusionsChanged)
        {
            ReloadFileTree();
            if (_activeDocument is { } document)
            {
                SynchronizeTreeSelection(document);
            }

            SearchGroups = [];
            SelectedSearchHit = null;
            _ = RunSearchAsync(SearchQuery);
            _ = UpdatePreviewSearchHighlightsAsync();
        }
    }

    private void CloseDocument(OpenDocument document)
    {
        if (IsFolderTabMode && _activeFolderTab is { } tab)
        {
            CloseFolderTab(tab);
            return;
        }
        if (IsSingleDocumentMode)
        {
            Close();
            return;
        }

        var index = OpenDocuments.IndexOf(document);
        if (index < 0)
        {
            return;
        }

        if (!ConfirmCloseEditor(document))
        {
            return;
        }

        StopWatchingDocument(document);
        OpenDocuments.Remove(document);

        if (OpenDocuments.Count == 0)
        {
            OpenSampleDocument();
            return;
        }

        ActivateDocument(OpenDocuments[Math.Clamp(index, 0, OpenDocuments.Count - 1)]);
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            InitialDirectory = Directory.Exists(_rootPath) ? _rootPath : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Filter = "Supported files (*.md;*.markdown;*.txt;*.text;*.html;*.htm;*.mmd;*.mermaid)|*.md;*.markdown;*.txt;*.text;*.html;*.htm;*.mmd;*.mermaid|Markdown files (*.md;*.markdown)|*.md;*.markdown|Text files (*.txt;*.text)|*.txt;*.text|HTML files (*.html;*.htm)|*.html;*.htm|Mermaid files (*.mmd;*.mermaid)|*.mmd;*.mermaid|All files (*.*)|*.*",
            Title = "Open file"
        };

        if (dialog.ShowDialog(this) == true)
        {
            OpenSelectedFile(dialog.FileName);
        }
    }

    private void OpenSelectedFile(string path)
    {
        if (IsFolderTabMode)
        {
            new MainWindow(path).Show();
            return;
        }
        SaveSession();
        OpenIndividualFile(path);
    }

    /// <summary>Opens a file the user picked by itself, rather than from a folder or a link, and remembers it.</summary>
    private void OpenIndividualFile(string path)
    {
        OpenFileCore(path, singleDocument: true);
        if (IsSingleDocumentMode && PathUtilities.SamePath(_activeDocument?.FullPath, path))
        {
            _settings.RecentItems.Add(path);
        }
    }

    private void OpenRecentItem(RecentItem item)
    {
        if (item.IsFolder && Directory.Exists(item.Path)) OpenRoot(item.Path);
        else if (!item.IsFolder && File.Exists(item.Path)) OpenSelectedFile(item.Path);
        else
        {
            // It went away while the page was showing.
            MessageDialog.ShowInfo(this, item.IsFolder ? "Folder unavailable" : "File unavailable",
                $"{item.Path} is no longer available.");
            if (_activeDocument is { IsSample: true } welcome) RenderDocument(welcome);
        }
    }

    private void SeeInFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!IsSingleDocumentMode || _activeDocument is not { IsSample: false } document)
        {
            return;
        }

        var directory = Path.GetDirectoryName(document.FullPath);
        if (directory is null || !Directory.Exists(directory))
        {
            MessageDialog.ShowInfo(this, "Folder unavailable", "The document's folder is no longer available.");
            return;
        }

        IsSingleDocumentMode = false;
        _rootPath = directory;
        if (IsFolderTabMode)
        {
            FolderTabs.Clear();
            var state = new FolderTabState { RootPath = directory, ActiveDocumentPath = document.FullPath };
            state.History.Visit(document.FullPath);
            var tab = new FolderTab(state) { Documents = [document] };
            FolderTabs.Add(tab);
            _activeFolderTab = null;
            ActivateFolderTab(tab, captureCurrent: false);
            SaveLastOpenedFolder(directory);
            return;
        }
        SaveLastOpenedFolder(directory);
        Title = $"Simple Markdown Viewer - {directory}";
        ReloadFileTree();
        // Keep the current document and any unsaved edits while revealing its folder.
        ActivateDocument(document);
        QueueSearch(SearchQuery);
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Open a folder of markdown, text, or HTML files",
            SelectedPath = Directory.Exists(_rootPath) ? _rootPath : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            OpenRoot(dialog.SelectedPath);
        }
    }

    private void SearchHit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SearchHit hit })
        {
            return;
        }

        if (IsFolderTabMode)
        {
            if (!NavigateFolderDocument(hit.FilePath)) return;
            SelectedSearchHit = hit;
            _scrollToSelectedHit = true;
            _ = UpdatePreviewSearchHighlightsAsync();
        }
        else
        {
            SelectedSearchHit = hit;
            _scrollToSelectedHit = true;
            OpenFile(hit.FilePath);
        }
    }

    private void OpenFile(string path)
    {
        if (IsFolderTabMode) NavigateFolderDocument(path);
        else OpenFileCore(path, IsSingleDocumentMode);
    }

    private void OpenFileCore(string path, bool singleDocument)
    {
        if (!SupportedFileTypes.IsSupportedFile(path))
        {
            return;
        }

        path = Path.GetFullPath(path);
        var existing = OpenDocuments.FirstOrDefault(d => !d.IsSample
            && PathUtilities.SamePath(d.FullPath, path));
        if (existing is not null && (!singleDocument || IsSingleDocumentMode))
        {
            ActivateDocument(existing);
            return;
        }

        try
        {
            var document = existing ?? new OpenDocument(
                path, Path.GetFileName(path), File.ReadAllText(path), SupportedFileTypes.GetKind(path));
            if (singleDocument)
            {
                foreach (var other in OpenDocuments.Where(openDocument => !ReferenceEquals(openDocument, document)))
                {
                    if (!ConfirmCloseEditor(other))
                    {
                        return;
                    }
                }

                ClearDocuments();
                IsSingleDocumentMode = true;
                RootItems.Clear();
                HasFiles = false;
                _rootPath = Path.GetDirectoryName(path) ?? "";
                Title = $"Simple Markdown Viewer - {path}";
            }

            RemoveSampleDocuments();
            OpenDocuments.Add(document);
            WatchDocument(document);
            ActivateDocument(document);
            if (IsSingleDocumentMode && MarkdownSearch.IsQueryLongEnough(SearchQuery))
            {
                _ = RunSearchAsync(SearchQuery);
            }
        }
        catch (Exception ex)
        {
            MessageDialog.ShowError(this, "Couldn't open the file", path, ex.Message);
        }
    }

    private void OpenEditor(OpenDocument sourceDocument)
    {
        if (!sourceDocument.CanEdit)
        {
            return;
        }

        try
        {
            sourceDocument.UpdateContent(File.ReadAllText(sourceDocument.FullPath));
            StopWatchingDocument(sourceDocument);
            sourceDocument.BeginEdit(DefaultWordWrap(sourceDocument.Kind));
            ActivateDocument(sourceDocument);
        }
        catch (Exception ex)
        {
            MessageDialog.ShowError(this, "Couldn't edit the file", sourceDocument.FullPath, ex.Message);
        }
    }

    private bool SaveEditor(OpenDocument document)
    {
        if (!document.IsEditor || document.IsSample)
        {
            return true;
        }

        try
        {
            // Saving keeps the editor open; Done (or Esc) returns to the preview.
            File.WriteAllText(document.FullPath, document.Content);
            document.MarkSaved();

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                _ = RunSearchAsync(SearchQuery);
            }

            return true;
        }
        catch (Exception ex)
        {
            MessageDialog.ShowError(this, "Couldn't save the file", document.FullPath, ex.Message);
            return false;
        }
    }

    private void CloseEditor(OpenDocument document)
    {
        if (!document.IsEditor)
        {
            return;
        }

        if (document.IsDirty)
        {
            var choice = ShowUnsavedChangesDialog(document);
            if (choice != UnsavedChangesChoice.Discard)
            {
                return;
            }
        }

        document.DiscardEdit();
        WatchDocument(document);
        ActivateDocument(document);
    }

    private bool ConfirmCloseEditor(OpenDocument document)
    {
        if (!document.IsDirty)
        {
            return true;
        }

        return ShowUnsavedChangesDialog(document) == UnsavedChangesChoice.Discard;
    }

    private UnsavedChangesChoice ShowUnsavedChangesDialog(OpenDocument document)
    {
        var dialog = new UnsavedChangesDialog(document.Title)
        {
            Owner = this
        };
        dialog.ShowDialog();
        return dialog.Choice;
    }

    private bool ConfirmCloseEditors()
    {
        var documents = IsFolderTabMode
            ? OpenDocuments.Concat(FolderTabs.Where(tab => !ReferenceEquals(tab, _activeFolderTab)).SelectMany(tab => tab.Documents))
            : OpenDocuments;
        foreach (var document in documents.Where(d => d.IsDirty).Distinct().ToList())
        {
            if (!(IsFolderTabMode ? ConfirmFolderDocumentClose(document) : ConfirmCloseEditor(document)))
            {
                return false;
            }
        }

        return true;
    }

    private void OpenSampleDocument()
    {
        var sample = OpenDocuments.FirstOrDefault(d => d.IsSample);
        if (sample is null)
        {
            sample = new OpenDocument(
                fullPath: "",
                title: "Welcome",
                content: SampleMarkdown.Content,
                kind: SupportedFileKind.Markdown,
                isSample: true);
            OpenDocuments.Add(sample);
        }

        ActivateDocument(sample);
    }

    private void RemoveSampleDocuments()
    {
        for (var index = OpenDocuments.Count - 1; index >= 0; index--)
        {
            if (OpenDocuments[index].IsSample)
            {
                OpenDocuments.RemoveAt(index);
            }
        }
    }

    private void ActivateDocument(OpenDocument document)
    {
        if (_activeDocument is { } previous)
        {
            previous.PropertyChanged -= ActiveDocument_PropertyChanged;
        }

        // Find belongs to one document in one mode: another document, or switching view and edit, closes it.
        if (IsFindOpen && (!ReferenceEquals(_findDocument, document) || _findInEditor != document.IsEditor))
        {
            CloseFind(restoreFocus: false);
        }

        _previewToken = Guid.NewGuid().ToString();
        _activeDocument = document;
        document.PropertyChanged += ActiveDocument_PropertyChanged;
        OnPropertyChanged(nameof(ActiveDocument));
        OnPropertyChanged(nameof(CanEditActiveDocument));
        OnPropertyChanged(nameof(CanFindInActiveDocument));
        OnPropertyChanged(nameof(PreviewVisibility));
        OnPropertyChanged(nameof(EditorVisibility));
        foreach (var openDocument in OpenDocuments)
        {
            openDocument.IsActive = ReferenceEquals(openDocument, document);
        }

        SynchronizeTreeSelection(document);

        if (!document.IsSample && !document.IsEditor)
        {
            var reloadResult = TryReloadDocumentFromDisk(document);
            if (reloadResult == DocumentReloadResult.Retry)
            {
                QueueDocumentReload(document);
            }
            else if (reloadResult == DocumentReloadResult.Reloaded
                && MarkdownSearch.IsQueryLongEnough(SearchQuery))
            {
                _ = RunSearchAsync(SearchQuery);
            }
        }

        RenderDocument(document);
    }

    private void ActiveDocument_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsSingleDocumentMode && e.PropertyName == nameof(OpenDocument.Content))
        {
            QueueSearch(SearchQuery);
        }
    }

    private void ClearDocuments()
    {
        _scrollToSelectedHit = false;
        _searchDebounceTimer.Stop();
        _searchCancellation?.Cancel();
        SearchGroups = [];
        SelectedSearchHit = null;
        SearchFooter = FormatSearchStatus(0, 0);
        StopWatchingAllDocuments();
        if (_activeDocument is { } document)
        {
            document.PropertyChanged -= ActiveDocument_PropertyChanged;
        }

        CloseFind(restoreFocus: false);
        _activeDocument = null;
        _previewToken = Guid.NewGuid().ToString();
        OpenDocuments.Clear();
        OnPropertyChanged(nameof(ActiveDocument));
        OnPropertyChanged(nameof(CanEditActiveDocument));
        OnPropertyChanged(nameof(CanFindInActiveDocument));
        OnPropertyChanged(nameof(PreviewVisibility));
        OnPropertyChanged(nameof(EditorVisibility));
    }

    private void RenderDocument(OpenDocument document)
    {
        var statusPath = document.IsSample
            ? document.Title
            : document.FullPath;
        if (document.IsEditor)
        {
            FileStatus = $"{statusPath} — Editing";
            return;
        }

        _previewToken = Guid.NewGuid().ToString();

        _previewNavigationId = 0;
        if (document.IsSample)
        {
            var folderName = !IsSingleDocumentMode && Directory.Exists(_rootPath)
                ? Path.GetFileName(Path.TrimEndingDirectorySeparator(_rootPath))
                : null;
            FileStatus = statusPath;
            _ = ShowWelcomePageAsync(folderName, HasFiles, _previewToken);
            return;
        }

        switch (document.Kind)
        {
            case SupportedFileKind.Markdown:
                MarkdownPreview.NavigateToString(_renderer.RenderMarkdownHtml(document.Content, document.FullPath));
                break;
            case SupportedFileKind.Mermaid:
                MarkdownPreview.NavigateToString(_renderer.RenderMermaidHtml(document.Content, document.FullPath));
                break;
            case SupportedFileKind.Text:
                MarkdownPreview.NavigateToString(_renderer.RenderTextHtml(document.Content));
                break;
            case SupportedFileKind.Html when !string.IsNullOrWhiteSpace(document.FullPath):
                MarkdownPreview.CoreWebView2.Navigate(new Uri(document.FullPath).AbsoluteUri);
                break;
            case SupportedFileKind.Html:
                MarkdownPreview.NavigateToString(document.Content);
                break;
        }

        FileStatus = statusPath;
    }

    private async Task ShowWelcomePageAsync(string? folderName, bool folderHasFiles, string previewToken)
    {
        var recentItems = await Task.Run(_settings.RecentItems.RemoveMissing);

        // Something else may have been opened while the recent items were being checked.
        if (_isClosed || previewToken != _previewToken) return;
        _welcomeRecentItems = recentItems;
        MarkdownPreview.NavigateToString(WelcomePage.Render(folderName, folderHasFiles, recentItems));
    }

    private void WatchDocument(OpenDocument document)
    {
        if (document.IsSample || document.IsEditor || _documentWatchers.ContainsKey(document))
        {
            return;
        }

        var directory = Path.GetDirectoryName(document.FullPath);
        var fileName = Path.GetFileName(document.FullPath);
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }

        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(directory, fileName)
            {
                NotifyFilter = NotifyFilters.FileName
                    | NotifyFilters.CreationTime
                    | NotifyFilters.LastWrite
                    | NotifyFilters.Size
            };

            watcher.Changed += (_, _) => QueueDocumentReload(document);
            watcher.Created += (_, _) => QueueDocumentReload(document);
            watcher.Deleted += (_, _) => QueueDocumentReload(document);
            watcher.Renamed += (_, _) => QueueDocumentReload(document);
            watcher.Error += (_, _) => QueueDocumentReload(document);
            watcher.EnableRaisingEvents = true;
            _documentWatchers[document] = watcher;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            watcher?.Dispose();
            // Activating the tab still checks the file when watching is unavailable.
        }
    }

    private void QueueDocumentReload(OpenDocument document)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => QueueDocumentReload(document));
            return;
        }

        if (!OpenDocuments.Contains(document) || document.IsEditor)
        {
            return;
        }

        if (!_documentReloadTimers.TryGetValue(document, out var timer))
        {
            timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = DocumentReloadDelay
            };
            timer.Tick += (_, _) => ReloadWatchedDocument(document, timer);
            _documentReloadTimers[document] = timer;
        }

        _documentReloadAttempts[document] = 0;
        timer.Stop();
        timer.Start();
    }

    private void ReloadWatchedDocument(OpenDocument document, DispatcherTimer timer)
    {
        timer.Stop();

        if (!OpenDocuments.Contains(document) || document.IsEditor)
        {
            return;
        }

        var result = TryReloadDocumentFromDisk(document);
        if (result == DocumentReloadResult.Retry
            && _documentReloadAttempts.GetValueOrDefault(document) < 3)
        {
            _documentReloadAttempts[document] = _documentReloadAttempts.GetValueOrDefault(document) + 1;
            timer.Start();
            return;
        }

        _documentReloadAttempts.Remove(document);
        if (result == DocumentReloadResult.Reloaded
            && ReferenceEquals(_activeDocument, document))
        {
            RenderDocument(document);
        }

        if (result != DocumentReloadResult.Unchanged
            && MarkdownSearch.IsQueryLongEnough(SearchQuery))
        {
            _ = RunSearchAsync(SearchQuery);
        }
    }

    private static DocumentReloadResult TryReloadDocumentFromDisk(OpenDocument document)
    {
        try
        {
            if (!File.Exists(document.FullPath))
            {
                return DocumentReloadResult.Retry;
            }

            var content = File.ReadAllText(document.FullPath);
            return document.UpdateContent(content)
                ? DocumentReloadResult.Reloaded
                : DocumentReloadResult.Unchanged;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DocumentReloadResult.Retry;
        }
    }

    private void StopWatchingDocument(OpenDocument document)
    {
        if (_documentWatchers.Remove(document, out var watcher))
        {
            watcher.Dispose();
        }

        if (_documentReloadTimers.Remove(document, out var timer))
        {
            timer.Stop();
        }

        _documentReloadAttempts.Remove(document);
    }

    private void StopWatchingAllDocuments()
    {
        foreach (var watcher in _documentWatchers.Values)
        {
            watcher.Dispose();
        }

        foreach (var timer in _documentReloadTimers.Values)
        {
            timer.Stop();
        }

        _documentWatchers.Clear();
        _documentReloadTimers.Clear();
        _documentReloadAttempts.Clear();
    }

    private enum DocumentReloadResult
    {
        Unchanged,
        Reloaded,
        Retry
    }

    private void SynchronizeTreeSelection(OpenDocument document)
    {
        _isSynchronizingTreeSelection = true;
        try
        {
            SelectTreeItem(RootItems, document.IsSample ? null : document.FullPath);
        }
        finally
        {
            _isSynchronizingTreeSelection = false;
        }
    }

    private static bool SelectTreeItem(IEnumerable<FileSystemItem> items, string? selectedPath)
    {
        var selectionFound = false;

        foreach (var item in items)
        {
            var isSelected = !item.IsDirectory
                && !string.IsNullOrWhiteSpace(selectedPath)
                && PathUtilities.SamePath(item.FullPath, selectedPath);
            var childSelected = SelectTreeItem(item.Children, selectedPath);

            item.IsSelected = isSelected;
            if (childSelected)
            {
                item.IsExpanded = true;
            }

            selectionFound |= isSelected || childSelected;
        }

        return selectionFound;
    }

    // Serves local images referenced by the rendered document (see MarkdownRenderer.CreateLocalImageUrl).
    private void MarkdownPreview_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var environment = MarkdownPreview.CoreWebView2.Environment;
        var path = MarkdownRenderer.TryGetLocalImagePath(e.Request.Uri);
        var contentType = path is null ? null : MarkdownRenderer.GetImageContentType(path);
        if (path is null || contentType is null)
        {
            e.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
            return;
        }

        try
        {
            var content = new MemoryStream(File.ReadAllBytes(path));
            e.Response = environment.CreateWebResourceResponse(
                content,
                200,
                "OK",
                $"Content-Type: {contentType}\r\nCache-Control: no-cache");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            e.Response = environment.CreateWebResourceResponse(null, 404, "Not Found", "");
        }
    }

    private void MarkdownPreview_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri))
        {
            return;
        }

        if (uri.IsFile)
        {
            if (IsFolderTabMode && SupportedFileTypes.IsSupportedFile(uri.LocalPath)
                && !PathUtilities.SamePath(_activeDocument?.FullPath, uri.LocalPath))
            {
                e.Cancel = true;
                OpenFile(uri.LocalPath);
                return;
            }
            if (IsMarkdownDocument(uri.LocalPath)
                || (IsSingleDocumentMode && SupportedFileTypes.IsSupportedFile(uri.LocalPath)
                    && !PathUtilities.SamePath(_activeDocument?.FullPath ?? "", uri.LocalPath)))
            {
                e.Cancel = true;
                OpenFile(uri.LocalPath);
            }

            if (!e.Cancel) _previewNavigationId = e.NavigationId;
            return;
        }

        if (uri.Scheme == "about"
            || uri.Scheme == "data"
            || string.Equals(uri.Host, PreviewAssetHost, StringComparison.OrdinalIgnoreCase))
        {
            _previewNavigationId = e.NavigationId;
            return;
        }

        e.Cancel = true;
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
        {
            UseShellExecute = true
        });
    }

    private async void MarkdownPreview_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.IsSuccess && e.NavigationId == _previewNavigationId)
        {
            await RestorePreviewPositionAsync(e.NavigationId);
            if (!_isClosed && e.NavigationId == _previewNavigationId)
                await UpdatePreviewSearchHighlightsAsync(scrollToHit: _scrollToSelectedHit);
            _scrollToSelectedHit = false;
            // The page was rebuilt (the file changed on disk, say): find again in the new page.
            if (!_isClosed && e.NavigationId == _previewNavigationId)
                await RunPreviewFindAsync(_findIndex, scroll: false);
        }
    }

    private void MarkdownPreview_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (HandlePreviewStateMessage(e)) return;
        if (_activeDocument is { IsSample: true })
        {
            HandleWelcomeMessage(e);
            return;
        }

        if (_activeDocument is not { Kind: SupportedFileKind.Markdown })
        {
            return;
        }

        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var root = message.RootElement;
            if (!root.TryGetProperty("type", out var type)
                || type.ValueKind != JsonValueKind.String
                || !string.Equals(type.GetString(), "open-markdown", StringComparison.Ordinal)
                || !root.TryGetProperty("uri", out var uriValue)
                || uriValue.ValueKind != JsonValueKind.String
                || !Uri.TryCreate(uriValue.GetString(), UriKind.Absolute, out var uri)
                || !uri.IsFile
                || !IsMarkdownDocument(uri.LocalPath))
            {
                return;
            }

            OpenFile(uri.LocalPath);
        }
        catch (JsonException)
        {
            // Ignore malformed messages from preview content.
        }
    }

    /// <summary>Acts on the welcome page's cards. Only the welcome page, never a user's file, gets here.</summary>
    private void HandleWelcomeMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        string? action;
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var root = message.RootElement;
            if (!root.TryGetProperty("type", out var type) || type.GetString() != "welcome"
                || !root.TryGetProperty("action", out var actionValue) || actionValue.ValueKind != JsonValueKind.String)
            {
                return;
            }

            action = actionValue.GetString();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return;
        }

        // Let WebView2 finish delivering the message before a dialog opens.
        Dispatcher.BeginInvoke(() =>
        {
            switch (action)
            {
                case WelcomePage.OpenFolderAction:
                    OpenFolder_Click(this, new RoutedEventArgs());
                    break;
                case WelcomePage.OpenFileAction:
                    OpenFile_Click(this, new RoutedEventArgs());
                    break;
                case WelcomePage.NewFileAction when Directory.Exists(_rootPath):
                    CreateNewFile(_rootPath);
                    break;
                case not null when action.StartsWith(WelcomePage.OpenRecentActionPrefix, StringComparison.Ordinal)
                    && int.TryParse(action.AsSpan(WelcomePage.OpenRecentActionPrefix.Length), out var index)
                    && _welcomeRecentItems.ElementAtOrDefault(index) is { } recentItem:
                    OpenRecentItem(recentItem);
                    break;
                // The page already dropped the row, and the other rows keep their indices, so the list stays as rendered.
                case not null when action.StartsWith(WelcomePage.RemoveRecentActionPrefix, StringComparison.Ordinal)
                    && int.TryParse(action.AsSpan(WelcomePage.RemoveRecentActionPrefix.Length), out var removeIndex)
                    && _welcomeRecentItems.ElementAtOrDefault(removeIndex) is { } removedItem:
                    _settings.RecentItems.Remove(removedItem.Path);
                    break;
            }
        });
    }

    private void MarkdownPreview_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (!e.IsUserInitiated || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri))
        {
            return;
        }

        if (uri.IsFile && (IsMarkdownDocument(uri.LocalPath)
            || ((IsSingleDocumentMode || IsFolderTabMode) && SupportedFileTypes.IsSupportedFile(uri.LocalPath))))
        {
            e.Handled = true;
            OpenFile(uri.LocalPath);
            return;
        }

        if (uri.Scheme is "http" or "https" or "mailto")
        {
            e.Handled = true;
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
    }

    private static bool IsMarkdownDocument(string path)
    {
        return SupportedFileTypes.TryGetKind(path, out var kind)
            && kind == SupportedFileKind.Markdown;
    }

    private void QueueSearch(string query)
    {
        _searchCancellation?.Cancel();
        _searchDebounceTimer.Stop();
        SelectedSearchHit = null;
        SearchGroups = [];
        _ = UpdatePreviewSearchHighlightsAsync();

        if (ShouldSkipSearch(query))
        {
            return;
        }

        _searchDebounceTimer.Start();
    }

    private void SearchDebounceTimer_Tick(object? sender, EventArgs e)
    {
        _searchDebounceTimer.Stop();
        _ = RunSearchAsync(SearchQuery);
    }

    private bool ShouldSkipSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query)
            || (IsSingleDocumentMode ? _activeDocument is null || _activeDocument.IsSample : !Directory.Exists(_rootPath)))
        {
            SearchGroups = [];
            SearchFooter = FormatSearchStatus(0, 0);
            return true;
        }

        if (!MarkdownSearch.IsQueryLongEnough(query))
        {
            SearchGroups = [];
            SearchFooter = $"Enter at least {MarkdownSearch.MinimumQueryLength} characters to search";
            return true;
        }

        return false;
    }

    private async Task RunSearchAsync(string query)
    {
        _searchDebounceTimer.Stop();
        _searchCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;

        try
        {
            if (ShouldSkipSearch(query))
            {
                return;
            }

            SearchFooter = "Searching...";

            var excludedFolders = _settings.ExcludedFolders.ToArray();
            var singleDocument = IsSingleDocumentMode;
            var filePath = _activeDocument?.FullPath ?? "";
            var content = _activeDocument?.Content ?? "";
            var rootPath = _rootPath;
            var groups = await Task.Run(() => singleDocument
                ? MarkdownSearch.SearchDocument(filePath, content, query, cancellation.Token)
                : MarkdownSearch.Search(rootPath, query, cancellation.Token, excludedFolders));
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            SearchGroups = groups;
            ReconcileSelectedSearchHit(groups);
            var count = groups.Sum(group => group.Count);
            SearchFooter = FormatSearchStatus(count, groups.Count);
            await UpdatePreviewSearchHighlightsAsync(scrollToHit: false);
        }
        finally
        {
            if (ReferenceEquals(_searchCancellation, cancellation))
            {
                _searchCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var navigationKey = e.Key == Key.System ? e.SystemKey : e.Key;
        if (IsFolderTabMode && ((Keyboard.Modifiers == ModifierKeys.Alt && navigationKey is Key.Left or Key.Right)
            || navigationKey is Key.BrowserBack or Key.BrowserForward))
        {
            e.Handled = true;
            if (!e.IsRepeat) Dispatcher.BeginInvoke(new Action(() =>
                NavigateHistory(navigationKey is Key.Left or Key.BrowserBack ? -1 : 1)));
            return;
        }
        if (IsFolderTabMode && e.Key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat && _activeFolderTab is { } tab)
                Dispatcher.BeginInvoke(new Action(() => CloseFolderTab(tab)));
            return;
        }
        if (e.Key is not (Key.E or Key.F4) || Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key;
        if (!e.IsRepeat && _activeDocument is { } document)
        {
            // Let WebView2 finish forwarding the key before changing the preview or showing a dialog.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(_activeDocument, document))
                {
                    if (key == Key.F4)
                    {
                        CloseDocument(document);
                    }
                    else
                    {
                        OpenEditor(document);
                    }
                }
            }));
        }
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.S
            && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)
            && _activeDocument is { IsEditor: true } editor)
        {
            SaveEditor(editor);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape
            && Keyboard.Modifiers == ModifierKeys.None
            && Keyboard.FocusedElement is System.Windows.Controls.TextBox { DataContext: OpenDocument { IsEditor: true } focused }
            && ReferenceEquals(focused, _activeDocument))
        {
            // The first Esc closes find; the next one leaves the editor.
            if (IsFindOpen) CloseFind(restoreFocus: true);
            else CloseEditor(focused);
            e.Handled = true;
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.F && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ToggleSearch(focusSearch: !IsSearchVisible);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F && modifiers == ModifierKeys.Control)
        {
            OpenFind(showReplace: false);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.H && modifiers == ModifierKeys.Control && _activeDocument is { IsEditor: true })
        {
            OpenFind(showReplace: true);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F3 && IsFindOpen && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            MoveFind(modifiers == ModifierKeys.Shift ? -1 : 1);
            e.Handled = true;
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmCloseEditors())
        {
            e.Cancel = true;
            return;
        }
        SaveSession();
    }

    private void ToggleSearch(bool focusSearch)
    {
        IsSearchVisible = !IsSearchVisible;

        if (IsSearchVisible && focusSearch)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SearchTextBox.Focus();
                SearchTextBox.SelectAll();
            }));
        }
    }

    private void ReconcileSelectedSearchHit(IReadOnlyList<SearchResultGroup> groups)
    {
        if (SelectedSearchHit is not { } selectedHit)
        {
            return;
        }

        SelectedSearchHit = groups
            .SelectMany(group => group.Hits)
            .FirstOrDefault(hit => hit.LineNumber == selectedHit.LineNumber
                && PathUtilities.SamePath(hit.FilePath, selectedHit.FilePath));
    }

    private bool _scrollToSelectedHit;

    private async Task UpdatePreviewSearchHighlightsAsync(bool scrollToHit = true)
    {
        var webView = MarkdownPreview.CoreWebView2;
        if (webView is null || _activeDocument is null || _activeDocument.IsEditor)
        {
            return;
        }

        var query = "";
        var selectedMatchIndex = -1;
        // While find in file is open its marks are the only ones on the page, so the two never mix.
        if (!IsFindOpen
            && IsSearchVisible
            && MarkdownSearch.IsQueryLongEnough(SearchQuery)
            && !_activeDocument.IsSample
            && SearchGroups.Any(group => PathUtilities.SamePath(group.FilePath, _activeDocument.FullPath)))
        {
            query = SearchQuery;
            if (SelectedSearchHit is { } selectedHit
                && PathUtilities.SamePath(selectedHit.FilePath, _activeDocument.FullPath))
            {
                selectedMatchIndex = selectedHit.MatchIndex;
            }
        }

        try
        {
            var serializedQuery = JsonSerializer.Serialize(query);
            await webView.ExecuteScriptAsync(
                $"globalThis.markdownReaderSearch?.highlight({serializedQuery}, {selectedMatchIndex}, {(scrollToHit ? "true" : "false")});");
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException)
        {
            // Navigation can replace the page while a highlight update is in flight.
        }
    }

    private void ApplySearchColumnWidths()
    {
        if (SearchColumn is null || SearchSplitterColumn is null)
        {
            return;
        }

        SearchColumn.Width = IsSearchVisible ? new GridLength(_searchPaneWidth) : new GridLength(0);
        SearchSplitterColumn.Width = IsSearchVisible ? new GridLength(4) : new GridLength(0);
    }

    private void ScrollTabs(double delta)
    {
        var targetOffset = Math.Clamp(
            TabScrollViewer.HorizontalOffset + delta,
            0,
            TabScrollViewer.ScrollableWidth);

        TabScrollViewer.ScrollToHorizontalOffset(targetOffset);
    }

    private List<string> ReloadFileTree()
    {
        StartWatchingFolder();
        if (IsSingleDocumentMode)
        {
            return [];
        }

        var supportedFiles = Directory.Exists(_rootPath)
            ? MarkdownSearch.EnumerateSupportedFiles(_rootPath, excludedFolders: _settings.ExcludedFolders)
                .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase)
                .ToList()
            : [];

        RootItems.Clear();
        HasFiles = supportedFiles.Count > 0;
        if (HasFiles)
        {
            RootItems.Add(MarkdownFileTreeBuilder.Build(_rootPath, supportedFiles));
        }

        return supportedFiles;
    }

    private void SaveLastOpenedFolder(string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            return;
        }

        _settings.LastOpenedFolder = Path.GetFullPath(folderPath);
        _settings.Save();
        _settings.RecentItems.Add(folderPath);
    }

    private static string Pluralize(int count, string word)
    {
        return count == 1 ? word : word + "s";
    }

    private static string FormatSearchStatus(int resultCount, int fileCount)
    {
        return $"{resultCount} {Pluralize(resultCount, "result")} found in {fileCount} {Pluralize(fileCount, "file")}";
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
