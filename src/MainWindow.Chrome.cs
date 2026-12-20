using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MarkdownReader;

public partial class MainWindow
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmSystemBackdropType = 38;
    private const int DwmBackdropMainWindow = 2;
    private const int WordsPerMinute = 230;
    private string _editorCaretPosition = "";

    /// <summary>Folders between the open folder and the active document, outermost first.</summary>
    public IReadOnlyList<string> BreadcrumbParents => BuildBreadcrumbSegments() is { Count: > 1 } segments
        ? segments.Take(segments.Count - 1).ToList()
        : [];

    /// <summary>Name of the active document, shown last in the breadcrumb.</summary>
    public string BreadcrumbCurrent => BuildBreadcrumbSegments() is { Count: > 0 } segments ? segments[^1] : "";

    /// <summary>The status bar's details: word count and reading time, or caret position and word count while editing.</summary>
    public string DocumentMeta => BuildDocumentMeta();

    /// <summary>The status bar shows for a file; the welcome page is not one.</summary>
    public Visibility StatusBarVisibility => _activeDocument is { IsSample: false } ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TitleBarDocumentTabsVisibility => DocumentTabsVisibility;
    public Visibility TitleBarAppNameVisibility => IsSingleDocumentMode ? Visibility.Visible : Visibility.Collapsed;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyBackdrop();
    }

    /// <summary>
    /// The preview is a native child window, which takes the mouse even over the window's resize border.
    /// Keep it out of the right and bottom resize strips so the edges and corner can still be dragged.
    /// </summary>
    private void UpdatePreviewResizeMargin()
    {
        var border = WindowState == WindowState.Maximized
            ? new Thickness()
            : System.Windows.Shell.WindowChrome.GetWindowChrome(this)?.ResizeBorderThickness ?? new Thickness();
        MarkdownPreview.Margin = new Thickness(0, 0, border.Right, border.Bottom);
    }

    private void ApplyBackdrop()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(handle);
        var dark = ThemeManager.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));

        var backdrop = DwmBackdropMainWindow;
        var supportsMica = Environment.OSVersion.Version.Build >= 22621
            && DwmSetWindowAttribute(handle, DwmSystemBackdropType, ref backdrop, sizeof(int)) == 0;

        if (supportsMica && source?.CompositionTarget is { } target)
        {
            target.BackgroundColor = Colors.Transparent;
            Background = System.Windows.Media.Brushes.Transparent;
        }
        else
        {
            SetResourceReference(BackgroundProperty, "WindowFallbackBrush");
        }
    }

    private void ThemeManager_ThemeChanged(object? sender, EventArgs e)
    {
        if (new WindowInteropHelper(this).Handle != IntPtr.Zero) ApplyBackdrop();
        ApplyPreviewColorScheme();

        // Mermaid picks its colours when it draws, so diagrams are drawn again in the new theme.
        if (_activeDocument is { IsEditor: false } document
            && MarkdownPreview.CoreWebView2 is not null
            && (document.Kind == SupportedFileKind.Mermaid
                || (document.Kind == SupportedFileKind.Markdown
                    && document.Content.Contains("mermaid", StringComparison.OrdinalIgnoreCase))))
        {
            RenderDocument(document);
        }
    }

    /// <summary>
    /// The preview pages style themselves with prefers-color-scheme, so telling WebView2 which scheme
    /// to use recolours the open page without reloading it.
    /// </summary>
    private void ApplyPreviewColorScheme()
    {
        MarkdownPreview.DefaultBackgroundColor = ThemeManager.IsDark
            ? System.Drawing.Color.FromArgb(0x27, 0x27, 0x27)
            : System.Drawing.Color.White;
        if (MarkdownPreview.CoreWebView2 is not { } webView) return;
        webView.Profile.PreferredColorScheme = ThemeManager.IsDark
            ? Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Dark
            : Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Light;
    }

    private void CollapseAllFolders_Click(object sender, RoutedEventArgs e)
    {
        foreach (var root in RootItems)
        {
            foreach (var item in FlattenTree(root.Children).Where(item => item.IsDirectory))
            {
                item.IsExpanded = false;
            }
        }
    }

    private void SearchCollapseAll_Click(object sender, RoutedEventArgs e)
    {
        var expand = SearchGroups.All(group => !group.IsExpanded);
        foreach (var group in SearchGroups)
        {
            group.IsExpanded = expand;
        }
    }

    private void EditorUndo_Click(object sender, RoutedEventArgs e)
    {
        if (FindEditorTextBox(_activeDocument) is { } editor)
        {
            editor.Undo();
            editor.Focus();
        }
    }

    private void EditorSave_Click(object sender, RoutedEventArgs e)
    {
        if (_activeDocument is { IsEditor: true } document)
        {
            SaveEditor(document);
            FindEditorTextBox(document)?.Focus();
        }
    }

    private void EditorDone_Click(object sender, RoutedEventArgs e)
    {
        if (_activeDocument is { IsEditor: true } document)
        {
            CloseEditor(document);
        }
    }

    /// <summary>HTML opens unwrapped so nested markup keeps its shape; Markdown and text follow Settings.</summary>
    private bool DefaultWordWrap(SupportedFileKind kind) => kind != SupportedFileKind.Html && _settings.EditorWordWrap;

    /// <summary>Shows "Ln 14, Col 38" for the active editor in the header.</summary>
    private void UpdateEditorCaretPosition(System.Windows.Controls.TextBox editor)
    {
        var text = editor.Text;
        var caret = Math.Clamp(editor.CaretIndex, 0, text.Length);
        var line = text.AsSpan(0, caret).Count('\n') + 1;
        var lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        _editorCaretPosition = string.Create(CultureInfo.CurrentCulture, $"Ln {line}, Col {caret - lineStart + 1}");
        OnPropertyChanged(nameof(DocumentMeta));
        OnPropertyChanged(nameof(StatusBarVisibility));
    }

    private System.Windows.Controls.TextBox? FindEditorTextBox(OpenDocument? document)
    {
        return document is null ? null : Find(this);

        System.Windows.Controls.TextBox? Find(DependencyObject parent)
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is System.Windows.Controls.TextBox { Name: "EditorTextBox" } editor
                    && ReferenceEquals(editor.DataContext, document))
                {
                    return editor;
                }

                if (Find(child) is { } found) return found;
            }

            return null;
        }
    }

    private void NotifyDocumentChrome()
    {
        OnPropertyChanged(nameof(BreadcrumbParents));
        OnPropertyChanged(nameof(BreadcrumbCurrent));
        OnPropertyChanged(nameof(DocumentMeta));
        OnPropertyChanged(nameof(StatusBarVisibility));
    }

    private IReadOnlyList<string> BuildBreadcrumbSegments()
    {
        if (_activeDocument is not { } document)
        {
            return [];
        }

        if (document.IsSample || string.IsNullOrWhiteSpace(document.FullPath))
        {
            return [document.Title];
        }

        var root = _rootPath;
        if (!IsSingleDocumentMode && !string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
        {
            var relative = Path.GetRelativePath(root, document.FullPath);
            if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            {
                var rootName = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
                return string.IsNullOrEmpty(rootName) ? parts : [rootName, .. parts];
            }
        }

        var parent = Path.GetFileName(Path.GetDirectoryName(document.FullPath) ?? "");
        return string.IsNullOrEmpty(parent) ? [document.Title] : [parent, document.Title];
    }

    private string BuildDocumentMeta()
    {
        // The welcome page is not a document, so a word count means nothing there.
        if (_activeDocument is not { } document || document.IsSample)
        {
            return "";
        }

        // Reading: word count and reading time. Editing: caret position, then word count.
        var caret = document.IsEditor ? _editorCaretPosition : "";
        var words = document.Kind is SupportedFileKind.Markdown or SupportedFileKind.Text
            ? Regex.Count(document.Content, @"[\p{L}\p{N}][\p{L}\p{N}'’\-]*")
            : 0;
        if (words == 0)
        {
            return caret;
        }

        if (document.IsEditor)
        {
            var count = string.Create(CultureInfo.CurrentCulture, $"{words:N0} words");
            return string.IsNullOrEmpty(caret) ? count : $"{caret} · {count}";
        }

        var minutes = Math.Max(1, (int)Math.Round(words / (double)WordsPerMinute));
        return string.Create(CultureInfo.CurrentCulture, $"{words:N0} words · {minutes} min read");
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
