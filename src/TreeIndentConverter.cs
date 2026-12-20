using System.Globalization;
using System.Windows;
using ItemsControl = System.Windows.Controls.ItemsControl;
using TreeView = System.Windows.Controls.TreeView;
using TreeViewItem = System.Windows.Controls.TreeViewItem;
using System.Windows.Data;
using System.Windows.Media;

namespace MarkdownReader;

/// <summary>
/// Indents a tree row by its nesting depth so the row's highlight can span the full width of the tree.
/// The top-level item is drawn as a section header, so its children start at depth zero.
/// An optional numeric converter parameter adds a fixed offset in pixels.
/// </summary>
public sealed class TreeIndentConverter : IValueConverter
{
    public double Indent { get; set; } = 18;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var depth = -1;
        DependencyObject? current = value as TreeViewItem;
        while (current is not null)
        {
            current = ItemsControl.ItemsControlFromItemContainer(current) ?? VisualTreeHelper.GetParent(current);
            if (current is TreeViewItem) depth++;
            if (current is TreeView) break;
        }

        var offset = parameter is string text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var extra)
            ? extra
            : 0;
        return new Thickness(Math.Max(0, depth) * Indent + offset, 0, 0, 0);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
