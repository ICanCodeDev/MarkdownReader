using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;

namespace MarkdownReader;

public sealed class LineNumberGutter : FrameworkElement
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(
        nameof(Editor), typeof(TextBox), typeof(LineNumberGutter),
        new PropertyMetadata(null, OnEditorChanged));

    private const double NumberRightMargin = 18;
    private object? _layoutState;
    private object? _rowCacheKey;
    private double? _gridOrigin;
    private int _layoutVersion = -1;
    private int _version;
    private double? _baseline;
    private readonly Dictionary<int, GutterRow?> _rows = [];
    private readonly Dictionary<(int Line, bool Current), FormattedText> _numbers = [];
    private readonly List<int> _lineStarts = [0];

    public LineNumberGutter()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        MinWidth = 44;
        LayoutUpdated += OnLayoutUpdated;
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    public TextBox? Editor
    {
        get => (TextBox?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private static void OnEditorChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var gutter = (LineNumberGutter)sender;
        if (e.OldValue is TextBox oldEditor)
        {
            oldEditor.TextChanged -= gutter.OnTextChanged;
            oldEditor.SelectionChanged -= gutter.OnSelectionChanged;
        }

        if (e.NewValue is TextBox newEditor)
        {
            newEditor.TextChanged += gutter.OnTextChanged;
            newEditor.SelectionChanged += gutter.OnSelectionChanged;
        }

        gutter.UpdateLineStarts();
        gutter.InvalidateVisual();
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => UpdateLineStarts();

    private void OnSelectionChanged(object sender, RoutedEventArgs e) => InvalidateVisual();

    private void UpdateLineStarts()
    {
        _lineStarts.Clear();
        _lineStarts.Add(0);
        var text = Editor?.Text ?? "";
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r')
            {
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                _lineStarts.Add(index + 1);
            }
            else if (text[index] == '\n')
            {
                _lineStarts.Add(index + 1);
            }
        }

        _version++;
        _rows.Clear();
        _gridOrigin = null;
        _layoutState = null;
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (!IsVisible || Editor is not { IsVisible: true, IsArrangeValid: true } editor)
        {
            return;
        }

        // Rows measured while the TextBox was still laying out new text are stale: forget them now
        // that layout has finished, and draw again.
        if (_layoutVersion != _version)
        {
            _layoutVersion = _version;
            _rows.Clear();
            _gridOrigin = null;
            _layoutState = null;
        }
        var lineCount = editor.LineCount;
        if (lineCount < 1)
        {
            return;
        }

        var state = (lineCount, editor.VerticalOffset, editor.HorizontalOffset,
            editor.RenderSize, RenderSize, editor.FontFamily, editor.FontSize,
            editor.Padding, editor.TextWrapping, VisualTreeHelper.GetDpi(this), editor.CaretIndex, editor.SelectionLength);
        if (Equals(_layoutState, state))
        {
            return;
        }

        _layoutState = state;
        var digits = _lineStarts.Count.ToString(CultureInfo.InvariantCulture).Length;
        Width = Math.Max(MinWidth, Math.Ceiling(FormatNumber(new string('9', digits), EditorPalette.Current.LineNumber).Width + NumberRightMargin + 14));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (Editor is not { IsVisible: true, IsArrangeValid: true } editor)
        {
            return;
        }

        // The TextBox's line count can lag a text change by one layout pass; never ask past the end.
        var lineCount = editor.LineCount;
        var firstLine = editor.GetFirstVisibleLineIndex();
        var lastLine = Math.Min(editor.GetLastVisibleLineIndex(), lineCount - 1);
        if (lineCount <= 0 || firstLine < 0 || lastLine < firstLine)
        {
            return;
        }

        // Use the actual text viewport so numbers never draw over the horizontal scrollbar.
        var viewport = FindViewport(editor);
        if (viewport is null)
        {
            return;
        }

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var cacheKey = (_version, editor.ActualWidth, editor.Padding, editor.TextWrapping, editor.FontSize,
            editor.FontFamily, pixelsPerDip, lineCount, editor.ExtentHeight, EditorPalette.Current);
        if (!Equals(cacheKey, _rowCacheKey) || _rows.Count > 4000)
        {
            _rows.Clear();
            _numbers.Clear();
            _baseline = null;
            _gridOrigin = null;
            _rowCacheKey = cacheKey;
        }

        var text = editor.Text;
        var originY = editor.TranslatePoint(new Point(), this).Y;
        var scrollY = editor.VerticalOffset;
        var viewportTop = viewport.TranslatePoint(new Point(), this).Y;
        drawingContext.PushClip(new RectangleGeometry(
            new Rect(0, viewportTop, ActualWidth, viewport.ActualHeight)));

        var caretLine = EditorGeometry.LogicalLineOf(_lineStarts, editor.CaretIndex);
        var showCurrentLine = editor.SelectionLength == 0;

        // Measure every visible row first, so empty rows can be placed on the grid found from rows with text.
        var rows = new List<GutterRow>(lastLine - firstLine + 1);
        for (var line = firstLine; line <= lastLine; line++)
        {
            if (GetRow(editor, text, line, scrollY) is { } measured) rows.Add(measured);
        }

        var pitch = EditorGeometry.RowPitch(editor);
        var editorText = new FormattedText("0", CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
            new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch),
            editor.FontSize, EditorPalette.Current.LineNumber, pixelsPerDip);

        // Every row sits on the same line grid, so numbers line up with their text even on empty lines.
        foreach (var row in rows)
        {
            var rowHeight = Math.Max(pitch, row.Height);
            var top = originY - scrollY + EditorGeometry.RowTop(row.ContentTop, row.Height, row.IsEmpty, pitch, _gridOrigin);
            var isCurrent = showCurrentLine && row.LogicalLine == caretLine;
            if (isCurrent)
            {
                drawingContext.DrawRectangle(EditorPalette.Current.CurrentLine, null,
                    new Rect(0, top, ActualWidth, rowHeight));
            }

            if (!row.IsLineStart)
            {
                // A wrapped continuation keeps its source line number; only label the first row.
                continue;
            }

            if (!_numbers.TryGetValue((row.LogicalLine, isCurrent), out var number))
            {
                number = FormatNumber((row.LogicalLine + 1).ToString(CultureInfo.InvariantCulture),
                    isCurrent ? EditorPalette.Current.CurrentLineNumber : EditorPalette.Current.LineNumber);
                _numbers[(row.LogicalLine, isCurrent)] = number;
            }

            // Put the number on the text's baseline: the text's glyph box is centred in the row.
            _baseline ??= (rowHeight - editorText.Height) / 2 + editorText.Baseline - number.Baseline;
            drawingContext.DrawText(number, new Point(ActualWidth - NumberRightMargin - number.Width, top + _baseline.Value));
        }

        drawingContext.Pop();
    }

    private GutterRow? GetRow(TextBox editor, string text, int line, double scrollY)
    {
        if (_rows.TryGetValue(line, out var cached)) return cached;

        var character = editor.GetCharacterIndexFromLineIndex(line);
        // The TextBox can report the same wrapped row under two indexes; keep only the first.
        if (character < 0 || character > text.Length
            || (line > 0 && editor.GetCharacterIndexFromLineIndex(line - 1) == character))
        {
            if (_layoutVersion == _version) _rows[line] = null;
            return null;
        }

        var rectangle = editor.GetRectFromCharacterIndex(character);
        if (rectangle.IsEmpty)
        {
            return null;
        }

        var isEmpty = EditorGeometry.IsEmptyRow(text, character);
        var pitch = EditorGeometry.RowPitch(editor);
        if (!isEmpty && _gridOrigin is null && pitch > rectangle.Height)
        {
            _gridOrigin = rectangle.Y + scrollY - (pitch - rectangle.Height) / 2;
        }

        var row = new GutterRow(rectangle.Y + scrollY, rectangle.Height,
            EditorGeometry.LogicalLineOf(_lineStarts, character), _lineStarts.BinarySearch(character) >= 0, isEmpty);
        // Cache only rows measured after the TextBox finished laying out the current text.
        if (_layoutVersion == _version) _rows[line] = row;
        return row;
    }

    private sealed record GutterRow(double ContentTop, double Height, int LogicalLine, bool IsLineStart, bool IsEmpty);
    private FormattedText FormatNumber(string number, System.Windows.Media.Brush brush) => new(
        number, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
        new Typeface(Editor!.FontFamily, Editor.FontStyle, Editor.FontWeight, Editor.FontStretch),
        Math.Max(9, Editor.FontSize - 2), brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static ScrollContentPresenter? FindViewport(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollContentPresenter viewport)
            {
                return viewport;
            }

            if (FindViewport(child) is { } descendant)
            {
                return descendant;
            }
        }

        return null;
    }
}
