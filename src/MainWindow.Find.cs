using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TextBox = System.Windows.Controls.TextBox;

namespace MarkdownReader;

/// <summary>
/// Find in file (Ctrl+F). In the preview it searches the page as shown; in the editor it searches the
/// raw text and can replace. It belongs to one document in one mode: switching either closes it.
/// </summary>
public partial class MainWindow
{
    private OpenDocument? _findDocument;
    private bool _findInEditor;
    private TextBox? _findEditor;
    private IReadOnlyList<TextMatch> _editorMatches = [];
    private int _findIndex = -1;
    private int _findCount;
    private int _previewFindVersion;
    private bool _isReplacing;

    public bool CanFindInActiveDocument => _activeDocument is not null;

    private bool IsFindOpen => _findDocument is not null;

    private string FindQuery => FindTextBox.Text;
    private bool FindMatchCase => FindMatchCaseToggle.IsChecked == true;
    private bool FindWholeWord => FindWholeWordToggle.IsChecked == true;

    private void FindInFile_Click(object sender, RoutedEventArgs e) => OpenFind(showReplace: false);

    private void FindClose_Click(object sender, RoutedEventArgs e) => CloseFind(restoreFocus: true);

    private void FindNext_Click(object sender, RoutedEventArgs e) => MoveFind(1);

    private void FindPrevious_Click(object sender, RoutedEventArgs e) => MoveFind(-1);

    private void Replace_Click(object sender, RoutedEventArgs e) => ReplaceCurrent();

    private void ReplaceAll_Click(object sender, RoutedEventArgs e) => ReplaceAll();

    private void FindTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsFindOpen) RunFind(fromStart: true);
    }

    private void FindOption_Changed(object sender, RoutedEventArgs e)
    {
        if (IsFindOpen) RunFind(fromStart: true);
    }

    private void FindReplaceToggle_Changed(object sender, RoutedEventArgs e) => UpdateReplaceVisibility();

    private async void OpenFind(bool showReplace)
    {
        if (_activeDocument is not { } document)
        {
            return;
        }

        var seed = document.IsEditor ? EditorSelectionSeed(document) : await PreviewSelectionSeedAsync();
        if (!ReferenceEquals(_activeDocument, document))
        {
            return;
        }

        var wasOpen = IsFindOpen;
        if (!wasOpen)
        {
            _findDocument = document;
            _findInEditor = document.IsEditor;
            _findEditor = document.IsEditor ? FindEditorTextBox(document) : null;
            if (_findEditor is not null) _findEditor.TextChanged += FindEditor_TextChanged;
            _findIndex = -1;
            FindReplaceToggle.Visibility = _findInEditor ? Visibility.Visible : Visibility.Collapsed;
            FindReplaceToggle.IsChecked = false;
            FindBar.Visibility = Visibility.Visible;
            // Global search marks step aside while find is open.
            _ = UpdatePreviewSearchHighlightsAsync(scrollToHit: false);
        }

        if (showReplace && _findInEditor) FindReplaceToggle.IsChecked = true;
        UpdateReplaceVisibility();

        if (!string.IsNullOrEmpty(seed) && seed != FindTextBox.Text)
        {
            FindTextBox.Text = seed; // Runs the search.
        }
        else if (!wasOpen)
        {
            RunFind(fromStart: true);
        }

        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsFindOpen) return;
            FindTextBox.Focus();
            FindTextBox.SelectAll();
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void CloseFind(bool restoreFocus)
    {
        if (!IsFindOpen)
        {
            return;
        }

        var inEditor = _findInEditor;
        var editor = _findEditor;
        if (editor is not null)
        {
            editor.TextChanged -= FindEditor_TextChanged;
            SetEditorFindHighlights(editor, [], -1);
        }

        _findDocument = null;
        _findEditor = null;
        _editorMatches = [];
        _findIndex = -1;
        _findCount = 0;
        _previewFindVersion++;
        FindBar.Visibility = Visibility.Collapsed;

        if (!inEditor)
        {
            _ = ClearPreviewFindAsync();
            _ = UpdatePreviewSearchHighlightsAsync(scrollToHit: false);
        }

        if (restoreFocus)
        {
            if (editor is not null) editor.Focus();
            else MarkdownPreview.Focus();
        }
    }

    private void RunFind(bool fromStart)
    {
        if (_findInEditor)
        {
            var editor = _findEditor;
            var anchor = editor is null ? 0 : fromStart ? editor.SelectionStart : CurrentEditorMatchStart();
            FindInEditor(anchor, select: fromStart);
        }
        else
        {
            _ = RunPreviewFindAsync(fromStart ? -1 : _findIndex, scroll: true);
        }
    }

    private void MoveFind(int delta)
    {
        if (!IsFindOpen || _findCount == 0)
        {
            return;
        }

        if (_findInEditor)
        {
            _findIndex = ((_findIndex < 0 ? (delta > 0 ? -1 : 0) : _findIndex) + delta + _findCount) % _findCount;
            ShowEditorMatch(select: true);
        }
        else
        {
            var next = _findIndex < 0 ? (delta > 0 ? 0 : -1) : _findIndex + delta;
            _ = RunPreviewFindAsync(((next % _findCount) + _findCount) % _findCount, scroll: true);
        }
    }

    private void UpdateFindStatus()
    {
        FindStatusText.Text = DocumentFind.FormatStatus(FindQuery, _findCount, _findIndex);
        FindStatusText.SetResourceReference(TextBlock.ForegroundProperty,
            _findCount == 0 && FindQuery.Length > 0 ? "ErrorTextBrush" : "MutedTextBrush");
        FindNextButton.IsEnabled = _findCount > 0;
        FindPreviousButton.IsEnabled = _findCount > 0;
        ReplaceButton.IsEnabled = _findInEditor && _findCount > 0;
        ReplaceAllButton.IsEnabled = _findInEditor && _findCount > 0;
    }

    private void UpdateReplaceVisibility()
    {
        var visible = IsFindOpen && _findInEditor && FindReplaceToggle.IsChecked == true;
        ReplaceRow.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ReplaceButtons.Visibility = ReplaceRow.Visibility;
    }

    private void FindBar_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            CloseFind(restoreFocus: true);
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.Alt && key is Key.C or Key.W)
        {
            var toggle = key == Key.C ? FindMatchCaseToggle : FindWholeWordToggle;
            toggle.IsChecked = toggle.IsChecked != true;
            e.Handled = true;
            return;
        }

        if (key != Key.Enter)
        {
            return;
        }

        if (ReferenceEquals(e.OriginalSource, ReplaceTextBox))
        {
            if (modifiers == (ModifierKeys.Control | ModifierKeys.Alt)) ReplaceAll();
            else if (modifiers == ModifierKeys.None) ReplaceCurrent();
            else return;
            e.Handled = true;
            return;
        }

        if (ReferenceEquals(e.OriginalSource, FindTextBox) && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            MoveFind(modifiers == ModifierKeys.Shift ? -1 : 1);
            e.Handled = true;
        }
    }

    // ---- Editor: the raw text ----

    private string? EditorSelectionSeed(OpenDocument document)
    {
        var selected = FindEditorTextBox(document)?.SelectedText;
        return IsUsableSeed(selected) ? selected : null;
    }

    private static bool IsUsableSeed(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= 200 && text.IndexOfAny(['\r', '\n']) < 0;

    private int CurrentEditorMatchStart() =>
        _findIndex >= 0 && _findIndex < _editorMatches.Count ? _editorMatches[_findIndex].Start : _findEditor?.SelectionStart ?? 0;

    private void FindInEditor(int anchor, bool select)
    {
        if (_findEditor is not { } editor)
        {
            return;
        }

        _editorMatches = DocumentFind.FindAll(editor.Text, FindQuery, FindMatchCase, FindWholeWord);
        _findCount = _editorMatches.Count;
        _findIndex = DocumentFind.IndexAtOrAfter(_editorMatches, anchor);
        ShowEditorMatch(select);
    }

    /// <summary>Marks every match, and with <paramref name="select"/> selects the current one and scrolls to it.</summary>
    private void ShowEditorMatch(bool select)
    {
        if (_findEditor is not { } editor)
        {
            return;
        }

        SetEditorFindHighlights(editor, _editorMatches, _findIndex);
        UpdateFindStatus();
        if (!select || _findIndex < 0)
        {
            return;
        }

        var match = _editorMatches[_findIndex];
        editor.Select(match.Start, match.Length);
        ScrollEditorTo(editor, match);
    }

    private static void ScrollEditorTo(TextBox editor, TextMatch match)
    {
        var line = editor.GetLineIndexFromCharacterIndex(match.Start);
        if (line < 0) return;
        if (line < editor.GetFirstVisibleLineIndex() || line > editor.GetLastVisibleLineIndex() - 1)
        {
            editor.ScrollToLine(line);
            editor.UpdateLayout();
            // ScrollToLine puts the line at an edge; centre it so the match has context around it.
            var lineTop = editor.GetRectFromCharacterIndex(match.Start);
            if (!lineTop.IsEmpty)
            {
                editor.ScrollToVerticalOffset(Math.Max(0, editor.VerticalOffset + lineTop.Top - editor.ViewportHeight / 2));
                editor.UpdateLayout();
            }
        }

        if (editor.TextWrapping != TextWrapping.NoWrap) return;
        var start = editor.GetRectFromCharacterIndex(match.Start);
        var end = editor.GetRectFromCharacterIndex(match.End);
        if (start.IsEmpty || end.IsEmpty) return;
        var left = editor.Padding.Left;
        var right = editor.ViewportWidth - editor.Padding.Right;
        if (start.Left < left || end.Left > right)
        {
            editor.ScrollToHorizontalOffset(Math.Max(0, editor.HorizontalOffset + start.Left - editor.ViewportWidth / 3));
        }
    }

    private void FindEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Typing in the document keeps the marks current without moving the selection.
        if (!_isReplacing && IsFindOpen && _findInEditor) FindInEditor(CurrentEditorMatchStart(), select: false);
    }

    private void ReplaceCurrent()
    {
        if (_findEditor is not { } editor || _findIndex < 0 || _findIndex >= _editorMatches.Count)
        {
            return;
        }

        var match = _editorMatches[_findIndex];
        var replacement = ReplaceTextBox.Text;
        _isReplacing = true;
        try
        {
            // Through the selection, so Undo (Ctrl+Z) takes it back.
            editor.Select(match.Start, match.Length);
            editor.SelectedText = replacement;
        }
        finally
        {
            _isReplacing = false;
        }

        FindInEditor(match.Start + replacement.Length, select: true);
    }

    private void ReplaceAll()
    {
        if (_findEditor is not { } editor || _editorMatches.Count == 0)
        {
            return;
        }

        var matches = _editorMatches;
        var replacement = ReplaceTextBox.Text;
        var verticalOffset = editor.VerticalOffset;
        var horizontalOffset = editor.HorizontalOffset;
        var caret = editor.SelectionStart;
        var caretShift = 0;
        // One edit, from the first match to the last, so a single Undo takes the whole thing back.
        var text = editor.Text;
        var spanStart = matches[0].Start;
        var spanEnd = matches[^1].End;
        var rebuilt = new System.Text.StringBuilder(spanEnd - spanStart);
        var position = spanStart;
        foreach (var match in matches)
        {
            rebuilt.Append(text, position, match.Start - position).Append(replacement);
            position = match.End;
            if (match.End <= caret) caretShift += replacement.Length - match.Length;
        }

        _isReplacing = true;
        try
        {
            editor.Select(spanStart, spanEnd - spanStart);
            editor.SelectedText = rebuilt.ToString();
        }
        finally
        {
            _isReplacing = false;
        }

        editor.Select(Math.Clamp(caret + caretShift, 0, editor.Text.Length), 0);
        editor.ScrollToVerticalOffset(verticalOffset);
        editor.ScrollToHorizontalOffset(horizontalOffset);
        FindInEditor(editor.SelectionStart, select: false);
        FindStatusText.Text = $"Replaced {matches.Count:N0}";
        FindStatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
    }

    private static void SetEditorFindHighlights(TextBox editor, IReadOnlyList<TextMatch> matches, int current)
    {
        if (VisualTreeHelper.GetParent(editor) is not { } parent) return;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            if (VisualTreeHelper.GetChild(parent, index) is EditorHighlighter highlighter)
            {
                highlighter.SetFindMatches(matches, current);
            }
        }
    }

    // ---- Preview: the page as shown ----

    private async Task<string?> PreviewSelectionSeedAsync()
    {
        if (MarkdownPreview.CoreWebView2 is not { } webView) return null;
        try
        {
            var json = await webView.ExecuteScriptAsync("globalThis.markdownReaderFind?.selectedText() ?? ''");
            var text = JsonSerializer.Deserialize<string>(json)?.Trim();
            return IsUsableSeed(text) ? text : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException or JsonException)
        {
            return null;
        }
    }

    private async Task RunPreviewFindAsync(int index, bool scroll)
    {
        if (!IsFindOpen || _findInEditor || MarkdownPreview.CoreWebView2 is not { } webView)
        {
            return;
        }

        var version = ++_previewFindVersion;
        var script = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"JSON.stringify(globalThis.markdownReaderFind?.find({JsonSerializer.Serialize(FindQuery)}, {Js(FindMatchCase)}, {Js(FindWholeWord)}, {index}, {Js(scroll)}) ?? {{ count: 0, index: -1 }})");
        try
        {
            var json = await webView.ExecuteScriptAsync(script);
            if (version != _previewFindVersion || !IsFindOpen) return;
            using var result = JsonDocument.Parse(JsonSerializer.Deserialize<string>(json) ?? "{}");
            _findCount = result.RootElement.TryGetProperty("count", out var count) ? count.GetInt32() : 0;
            _findIndex = result.RootElement.TryGetProperty("index", out var current) ? current.GetInt32() : -1;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException or JsonException)
        {
            // Navigation can replace the page mid-call; the next page load finds again.
            return;
        }

        UpdateFindStatus();

        static string Js(bool value) => value ? "true" : "false";
    }

    private async Task ClearPreviewFindAsync()
    {
        if (MarkdownPreview.CoreWebView2 is not { } webView) return;
        try
        {
            await webView.ExecuteScriptAsync("globalThis.markdownReaderFind?.clear();");
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException)
        {
        }
    }
}
