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

    private static readonly System.Windows.Media.Brush NumberBrush = System.Windows.Media.Brushes.SlateGray;
    private object? _layoutState;
    private readonly List<int> _lineStarts = [0];

    public LineNumberGutter()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        MinWidth = 44;
        LayoutUpdated += OnLayoutUpdated;
    }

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
        }

        if (e.NewValue is TextBox newEditor)
        {
            newEditor.TextChanged += gutter.OnTextChanged;
        }

        gutter.UpdateLineStarts();
        gutter.InvalidateVisual();
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => UpdateLineStarts();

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

        _layoutState = null;
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (!IsVisible || Editor is not { IsVisible: true, IsArrangeValid: true } editor)
        {
            return;
        }

        var lineCount = editor.LineCount;
        if (lineCount < 1)
        {
            return;
        }

        var state = (lineCount, editor.VerticalOffset, editor.HorizontalOffset,
            editor.RenderSize, RenderSize, editor.FontFamily, editor.FontSize,
            editor.Padding, editor.TextWrapping, VisualTreeHelper.GetDpi(this));
        if (Equals(_layoutState, state))
        {
            return;
        }

        _layoutState = state;
        var digits = _lineStarts.Count.ToString(CultureInfo.InvariantCulture).Length;
        Width = Math.Max(MinWidth, Math.Ceiling(FormatNumber(new string('9', digits)).Width + 24));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (Editor is not { IsVisible: true, IsArrangeValid: true } editor)
        {
            return;
        }

        var firstLine = editor.GetFirstVisibleLineIndex();
        var lastLine = editor.GetLastVisibleLineIndex();
        if (firstLine < 0 || lastLine < firstLine)
        {
            return;
        }

        // Use the actual text viewport so numbers never draw over the horizontal scrollbar.
        var viewport = FindViewport(editor);
        if (viewport is null)
        {
            return;
        }

        var viewportTop = viewport.TranslatePoint(new Point(), this).Y;
        drawingContext.PushClip(new RectangleGeometry(
            new Rect(0, viewportTop, ActualWidth, viewport.ActualHeight)));

        // Draw only visible lines, using the TextBox's own geometry for exact scroll alignment.
        for (var line = firstLine; line <= lastLine; line++)
        {
            var character = editor.GetCharacterIndexFromLineIndex(line);
            var logicalLine = _lineStarts.BinarySearch(character);
            if (logicalLine < 0)
            {
                // A wrapped continuation keeps its source line number; only label the first row.
                continue;
            }

            var rectangle = editor.GetRectFromCharacterIndex(character);
            if (rectangle.IsEmpty)
            {
                continue;
            }

            var number = FormatNumber((logicalLine + 1).ToString(CultureInfo.InvariantCulture));
            var top = editor.TranslatePoint(rectangle.TopLeft, this).Y;
            drawingContext.DrawText(number, new Point(ActualWidth - 12 - number.Width, top));
        }

        drawingContext.Pop();
    }

    private FormattedText FormatNumber(string number) => new(
        number, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
        new Typeface(Editor!.FontFamily, Editor.FontStyle, Editor.FontWeight, Editor.FontStretch),
        Editor.FontSize, NumberBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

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
