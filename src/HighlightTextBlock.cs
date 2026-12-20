using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Media = System.Windows.Media;

namespace MarkdownReader;

public sealed class HighlightTextBlock : TextBlock
{
    private static readonly Media.Brush MatchBackground = CreateMatchBackground();

    private static Media.Brush CreateMatchBackground()
    {
        var brush = new Media.SolidColorBrush(Media.Color.FromArgb(0x52, 0xF5, 0xB4, 0x28));
        brush.Freeze();
        return brush;
    }

    public static readonly DependencyProperty FullTextProperty =
        DependencyProperty.Register(
            nameof(FullText),
            typeof(string),
            typeof(HighlightTextBlock),
            new PropertyMetadata("", OnTextChanged));

    public static readonly DependencyProperty HighlightProperty =
        DependencyProperty.Register(
            nameof(Highlight),
            typeof(string),
            typeof(HighlightTextBlock),
            new PropertyMetadata("", OnTextChanged));

    public string FullText
    {
        get => (string)GetValue(FullTextProperty);
        set => SetValue(FullTextProperty, value);
    }

    public string Highlight
    {
        get => (string)GetValue(HighlightProperty);
        set => SetValue(HighlightProperty, value);
    }

    private static void OnTextChanged(DependencyObject source, DependencyPropertyChangedEventArgs e)
    {
        ((HighlightTextBlock)source).Refresh();
    }

    private void Refresh()
    {
        Inlines.Clear();

        if (string.IsNullOrEmpty(FullText) || string.IsNullOrEmpty(Highlight))
        {
            Inlines.Add(new Run(FullText ?? ""));
            return;
        }

        var comparison = StringComparison.CurrentCultureIgnoreCase;
        var current = 0;

        while (current < FullText.Length)
        {
            var index = FullText.IndexOf(Highlight, current, comparison);
            if (index < 0)
            {
                Inlines.Add(new Run(FullText[current..]));
                break;
            }

            if (index > current)
            {
                Inlines.Add(new Run(FullText[current..index]));
            }

            Inlines.Add(new Run(FullText.Substring(index, Highlight.Length))
            {
                Background = MatchBackground,
                FontWeight = FontWeights.SemiBold
            });

            current = index + Highlight.Length;
        }
    }
}
