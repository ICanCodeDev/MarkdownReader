using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;

namespace MarkdownReader;

/// <summary>
/// Draws the editor's text with syntax colours and the current-line band, behind a TextBox whose own
/// text is transparent. The TextBox still owns editing, the caret, selection and scrolling; this
/// element only paints the visible lines at the positions the TextBox reports.
/// </summary>
public sealed class EditorHighlighter : FrameworkElement
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(
        nameof(Editor), typeof(TextBox), typeof(EditorHighlighter),
        new PropertyMetadata(null, OnEditorChanged));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(SupportedFileKind), typeof(EditorHighlighter),
        new PropertyMetadata(SupportedFileKind.Text, OnKindChanged));


    private readonly List<int> _lineStarts = [0];
    private readonly List<int> _lineStates = [0];
    private const int MaxCachedRows = 4000;
    private readonly Dictionary<int, RowInfo?> _rows = [];
    private readonly Dictionary<int, List<SyntaxSpan>> _tokens = [];
    private object? _rowCacheKey;
    private double? _gridOrigin;
    private int _layoutVersion = -1;
    private int _version;
    private object? _layoutState;

    public EditorHighlighter()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        LayoutUpdated += OnLayoutUpdated;
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Rebuild();

    private IReadOnlyList<TextMatch> _findMatches = [];
    private int _currentFindMatch = -1;

    /// <summary>Find in file's matches, drawn behind the text; <paramref name="current"/> is drawn stronger.</summary>
    public void SetFindMatches(IReadOnlyList<TextMatch> matches, int current)
    {
        _findMatches = matches;
        _currentFindMatch = current;
        InvalidateVisual();
    }

    public TextBox? Editor
    {
        get => (TextBox?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    public SupportedFileKind Kind
    {
        get => (SupportedFileKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private static void OnEditorChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var highlighter = (EditorHighlighter)sender;
        if (e.OldValue is TextBox oldEditor)
        {
            oldEditor.TextChanged -= highlighter.OnTextChanged;
        }

        if (e.NewValue is TextBox newEditor)
        {
            newEditor.TextChanged += highlighter.OnTextChanged;
        }

        highlighter.Rebuild();
    }

    private static void OnKindChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((EditorHighlighter)sender).Rebuild();

    private void OnTextChanged(object sender, TextChangedEventArgs e) => Rebuild();

    /// <summary>Finds where each line starts and the colouring state each line starts in.</summary>
    private void Rebuild()
    {
        _version++;
        _rows.Clear();
        _gridOrigin = null;
        _tokens.Clear();
        _lineStarts.Clear();
        _lineStates.Clear();
        var text = Editor?.Text ?? "";
        var kind = Kind;
        var state = EditorSyntax.StateNone;
        var start = 0;
        while (true)
        {
            _lineStarts.Add(start);
            _lineStates.Add(state);
            var end = text.IndexOfAny(['\r', '\n'], start);
            var lineEnd = end < 0 ? text.Length : end;
            if (kind != SupportedFileKind.Text)
            {
                state = EditorSyntax.Tokenize(kind, text[start..lineEnd], state, null);
            }

            if (end < 0) break;
            start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
        }

        _layoutState = null;
        InvalidateVisual();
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
        var state = (_version, editor.CaretIndex, editor.SelectionLength, editor.VerticalOffset,
            editor.HorizontalOffset, editor.RenderSize, RenderSize, editor.Padding, editor.TextWrapping,
            editor.IsKeyboardFocusWithin);
        if (Equals(_layoutState, state))
        {
            return;
        }

        _layoutState = state;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (Editor is not { IsVisible: true, IsArrangeValid: true } editor
            || EditorGeometry.FindViewport(editor) is not { } viewport)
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

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var cacheKey = (_version, editor.ActualWidth, editor.Padding, editor.TextWrapping, editor.FontSize,
            editor.FontFamily, pixelsPerDip, lineCount, editor.ExtentHeight);
        if (!Equals(cacheKey, _rowCacheKey) || _rows.Count > MaxCachedRows)
        {
            _rows.Clear();
            _gridOrigin = null;
            _rowCacheKey = cacheKey;
        }

        var text = editor.Text;
        var origin = editor.TranslatePoint(new Point(), this);
        var scrollX = editor.HorizontalOffset;
        var scrollY = editor.VerticalOffset;
        var viewportRect = new Rect(viewport.TranslatePoint(new Point(), this), viewport.RenderSize);
        var caretLine = EditorGeometry.LogicalLineOf(_lineStarts, editor.CaretIndex);
        var showCurrentLine = editor.SelectionLength == 0;

        // Measure every visible row first, so empty rows can be placed on the grid found from rows with text.
        var rows = new List<RowInfo>(lastLine - firstLine + 1);
        for (var row = firstLine; row <= lastLine; row++)
        {
            if (GetRow(editor, text, row, scrollX, scrollY, pixelsPerDip) is { } measured) rows.Add(measured);
        }

        var pitch = EditorGeometry.RowPitch(editor);
        drawingContext.PushClip(new RectangleGeometry(new Rect(0, viewportRect.Top, ActualWidth, viewportRect.Height)));
        foreach (var info in rows)
        {
            if (showCurrentLine && info.LogicalLine == caretLine)
            {
                var bandTop = origin.Y - scrollY
                    + EditorGeometry.RowTop(info.ContentTop, info.Height, info.IsEmpty, pitch, _gridOrigin);
                drawingContext.DrawRectangle(EditorPalette.Current.CurrentLine, null,
                    new Rect(0, bandTop, Math.Min(ActualWidth, viewportRect.Right + 16), Math.Max(pitch, info.Height)));
            }
        }

        DrawFindMatches(drawingContext, editor, text, firstLine, lastLine, origin, viewportRect);

        foreach (var info in rows)
        {
            var top = origin.Y + info.ContentTop - scrollY;
            if (info.Segments.Length == 0) continue;
            drawingContext.PushClip(new RectangleGeometry(viewportRect));
            foreach (var segment in info.Segments)
            {
                drawingContext.DrawText(segment.Text, new Point(origin.X + segment.ContentX - scrollX, top));
            }

            drawingContext.Pop();
        }

        drawingContext.Pop();
    }

    /// <summary>Draws the find matches on the visible rows, one rectangle per row a match covers.</summary>
    private void DrawFindMatches(DrawingContext drawingContext, TextBox editor, string text, int firstLine, int lastLine,
        Point origin, Rect viewportRect)
    {
        if (_findMatches.Count == 0)
        {
            return;
        }

        var visibleStart = editor.GetCharacterIndexFromLineIndex(firstLine);
        var lastRowStart = editor.GetCharacterIndexFromLineIndex(lastLine);
        if (visibleStart < 0 || lastRowStart < 0)
        {
            return;
        }

        var visibleEnd = Math.Min(text.Length, lastRowStart + Math.Max(0, editor.GetLineLength(lastLine)));
        var palette = EditorPalette.Current;
        drawingContext.PushClip(new RectangleGeometry(viewportRect));
        // The first match that ends after the visible text begins (matches never overlap, so ends are sorted too).
        var index = 0;
        var high = _findMatches.Count;
        while (index < high)
        {
            var middle = (index + high) / 2;
            if (_findMatches[middle].End <= visibleStart) index = middle + 1;
            else high = middle;
        }

        for (; index < _findMatches.Count; index++)
        {
            var match = _findMatches[index];
            if (match.Start > visibleEnd || match.End > text.Length) break;
            var isCurrent = index == _currentFindMatch;
            var fill = isCurrent ? palette.FindCurrent : palette.FindMatch;
            var outline = isCurrent ? palette.FindCurrentOutline : null;

            // A wrapped match spans rows: draw each row's piece.
            var from = Math.Max(match.Start, visibleStart);
            var to = Math.Min(match.End, visibleEnd);
            while (from < to)
            {
                var row = editor.GetLineIndexFromCharacterIndex(from);
                if (row < 0) break;
                var rowStart = editor.GetCharacterIndexFromLineIndex(row);
                var rowEnd = rowStart + Math.Max(1, editor.GetLineLength(row));
                var pieceEnd = Math.Min(to, rowEnd);
                var startRect = editor.GetRectFromCharacterIndex(from);
                var endRect = editor.GetRectFromCharacterIndex(pieceEnd - 1, trailingEdge: true);
                if (!startRect.IsEmpty && !endRect.IsEmpty)
                {
                    var rect = new Rect(origin.X + startRect.Left, origin.Y + startRect.Top,
                        Math.Max(2, endRect.Left - startRect.Left), Math.Max(startRect.Height, endRect.Height));
                    drawingContext.DrawRoundedRectangle(fill, outline, rect, 2, 2);
                }

                if (pieceEnd <= from) break;
                from = pieceEnd;
            }
        }

        drawingContext.Pop();
    }

    /// <summary>
    /// Measures and formats a visual row once, in scroll-independent coordinates, so scrolling only
    /// has to draw rows it has already prepared.
    /// </summary>
    private RowInfo? GetRow(TextBox editor, string text, int row, double scrollX, double scrollY, double pixelsPerDip)
    {
        if (_rows.TryGetValue(row, out var cached)) return cached;

        var rowStart = editor.GetCharacterIndexFromLineIndex(row);
        // The TextBox can report the same wrapped row under two indexes; keep only the first.
        if (rowStart < 0 || rowStart > text.Length
            || (row > 0 && editor.GetCharacterIndexFromLineIndex(row - 1) == rowStart))
        {
            if (_layoutVersion == _version) _rows[row] = null;
            return null;
        }

        var rectangle = editor.GetRectFromCharacterIndex(rowStart);
        if (rectangle.IsEmpty)
        {
            return null;
        }

        var logicalLine = EditorGeometry.LogicalLineOf(_lineStarts, rowStart);
        var rowLength = TrimLineBreak(text, rowStart, Math.Min(editor.GetLineLength(row), text.Length - rowStart));
        var segments = rowLength == 0
            ? []
            : FormatRow(editor, text, row, rowStart, rowLength, logicalLine, rectangle, scrollX, rectangle.Height, pixelsPerDip);
        var isEmpty = EditorGeometry.IsEmptyRow(text, rowStart);
        var pitch = EditorGeometry.RowPitch(editor);
        if (!isEmpty && _gridOrigin is null && pitch > rectangle.Height)
        {
            _gridOrigin = rectangle.Y + scrollY - (pitch - rectangle.Height) / 2;
        }

        var info = new RowInfo(rectangle.Y + scrollY, rectangle.Height, logicalLine, isEmpty, segments);
        // Cache only rows measured after the TextBox finished laying out the current text.
        if (_layoutVersion == _version) _rows[row] = info;
        return info;
    }

    private List<SyntaxSpan> GetTokens(string text, int logicalLine)
    {
        if (_tokens.TryGetValue(logicalLine, out var spans)) return spans;

        spans = [];
        if (Kind != SupportedFileKind.Text && logicalLine < _lineStarts.Count)
        {
            var start = _lineStarts[logicalLine];
            var end = logicalLine + 1 < _lineStarts.Count ? _lineStarts[logicalLine + 1] : text.Length;
            var length = TrimLineBreak(text, start, Math.Min(end, text.Length) - start);
            EditorSyntax.Tokenize(Kind, text.Substring(start, length), _lineStates[logicalLine], spans);
        }

        _tokens[logicalLine] = spans;
        return spans;
    }

    /// <summary>Formats one visual row. Tabs split the row so each piece starts where the TextBox puts it.</summary>
    private RowSegment[] FormatRow(TextBox editor, string text, int row, int rowStart, int rowLength, int logicalLine,
        Rect rowRectangle, double scrollX, double height, double pixelsPerDip)
    {
        var spans = GetTokens(text, logicalLine);
        var lineStart = _lineStarts[logicalLine];
        var typeface = new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch);
        var segments = new List<RowSegment>();
        var rowEnd = rowStart + rowLength;
        var segmentStart = rowStart;
        while (segmentStart < rowEnd)
        {
            while (segmentStart < rowEnd && text[segmentStart] == '\t') segmentStart++;
            if (segmentStart >= rowEnd) break;
            var tab = text.IndexOf('\t', segmentStart, rowEnd - segmentStart);
            var segmentEnd = tab < 0 ? rowEnd : tab;

            var formatted = new FormattedText(text.Substring(segmentStart, segmentEnd - segmentStart),
                CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight, typeface,
                editor.FontSize, EditorPalette.Current.Text, pixelsPerDip)
            {
                LineHeight = height,
            };

            foreach (var span in spans)
            {
                var from = Math.Max(lineStart + span.Start, segmentStart);
                var to = Math.Min(lineStart + span.Start + span.Length, segmentEnd);
                if (to <= from) continue;
                var offset = from - segmentStart;
                var count = to - from;
                formatted.SetForegroundBrush(EditorPalette.Current.Tokens[span.Token], offset, count);
                if (span.Token is SyntaxToken.Heading or SyntaxToken.Bold)
                {
                    formatted.SetFontWeight(FontWeights.Bold, offset, count);
                }
                else if (span.Token is SyntaxToken.Italic or SyntaxToken.Quote or SyntaxToken.Comment)
                {
                    formatted.SetFontStyle(FontStyles.Italic, offset, count);
                }
            }

            var x = segmentStart == rowStart ? rowRectangle.X : editor.GetRectFromCharacterIndex(segmentStart).X;
            segments.Add(new RowSegment(x + scrollX, formatted));
            segmentStart = segmentEnd;
        }

        return [.. segments];
    }

    private sealed record RowSegment(double ContentX, FormattedText Text);

    private sealed record RowInfo(double ContentTop, double Height, int LogicalLine, bool IsEmpty, RowSegment[] Segments);

    private static int TrimLineBreak(string text, int start, int length)
    {
        while (length > 0 && text[start + length - 1] is '\r' or '\n') length--;
        return length;
    }
}

internal static class EditorGeometry
{
    /// <summary>
    /// The full height of a text row. The TextBox reports the glyph box, which is shorter than the
    /// row when a line height is set, so the band is widened to the line height around the glyphs.
    /// </summary>
    public static (double Top, double Height) LineBand(TextBox editor, double glyphTop, double glyphHeight)
    {
        var lineHeight = TextBlock.GetLineHeight(editor);
        if (double.IsNaN(lineHeight) || lineHeight <= glyphHeight)
        {
            return (glyphTop, glyphHeight);
        }

        return (glyphTop - (lineHeight - glyphHeight) / 2, lineHeight);
    }

    /// <summary>The fixed row height when the editor sets a line height, otherwise 0.</summary>
    public static double RowPitch(TextBox editor)
    {
        var lineHeight = TextBlock.GetLineHeight(editor);
        return double.IsNaN(lineHeight) ? 0 : lineHeight;
    }

    /// <summary>
    /// Top of a row's full line box, in scroll-independent coordinates. Rows with text report a glyph
    /// box centred in the line; empty rows report a box at an inconsistent position, so those are
    /// snapped to the row grid found from a row with text (<paramref name="gridOrigin"/>).
    /// </summary>
    public static double RowTop(double reportedTop, double reportedHeight, bool isEmpty, double pitch, double? gridOrigin)
    {
        if (pitch <= reportedHeight) return reportedTop;
        if (!isEmpty || gridOrigin is not { } origin) return reportedTop - (pitch - reportedHeight) / 2;
        return origin + Math.Floor((reportedTop - origin + 0.5) / pitch) * pitch;
    }

    public static bool IsEmptyRow(string text, int rowStart) =>
        rowStart >= text.Length || text[rowStart] is '\r' or '\n';

    public static int LogicalLineOf(List<int> lineStarts, int characterIndex)
    {
        var index = lineStarts.BinarySearch(characterIndex);
        return index >= 0 ? index : Math.Max(0, ~index - 1);
    }

    public static ScrollContentPresenter? FindViewport(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollContentPresenter viewport) return viewport;
            if (FindViewport(child) is { } descendant) return descendant;
        }

        return null;
    }
}
