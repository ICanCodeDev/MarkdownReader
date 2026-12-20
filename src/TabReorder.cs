using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Panel = System.Windows.Controls.Panel;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Point = System.Windows.Point;

namespace MarkdownReader;

/// <summary>
/// Drag-to-reorder for a horizontal strip of tabs, browser style: the dragged tab follows the pointer,
/// the other tabs slide out of its way, and it settles into its slot when released. The ItemsSource must
/// be an ObservableCollection; the move happens in the collection, so anything saved from it keeps the order.
/// </summary>
public static class TabReorder
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(TabReorder), new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly Duration SlideDuration = new(TimeSpan.FromMilliseconds(150));
    private const double EdgeScrollZone = 28;
    private const double EdgeScrollStep = 12;
    private static DragState? _drag;

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not ItemsControl strip) return;
        if ((bool)e.NewValue)
        {
            strip.PreviewMouseLeftButtonDown += Strip_PreviewMouseLeftButtonDown;
            strip.PreviewMouseMove += Strip_PreviewMouseMove;
            strip.PreviewMouseLeftButtonUp += Strip_PreviewMouseLeftButtonUp;
            strip.LostMouseCapture += Strip_LostMouseCapture;
        }
        else
        {
            strip.PreviewMouseLeftButtonDown -= Strip_PreviewMouseLeftButtonDown;
            strip.PreviewMouseMove -= Strip_PreviewMouseMove;
            strip.PreviewMouseLeftButtonUp -= Strip_PreviewMouseLeftButtonUp;
            strip.LostMouseCapture -= Strip_LostMouseCapture;
        }
    }

    private static void Strip_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var strip = (ItemsControl)sender;
        // The close button keeps its own click.
        if (e.OriginalSource is DependencyObject source && FindAncestor<ButtonBase>(source, strip) is not null) return;
        if (ItemsControl.ContainerFromElement(strip, (DependencyObject)e.OriginalSource) is not FrameworkElement container) return;

        // Only arm the drag here; the press itself still activates the tab as usual.
        _drag = new DragState(strip, container, e.GetPosition(strip));
    }

    private static void Strip_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_drag is not { } drag || !ReferenceEquals(drag.Strip, sender)) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }

        var position = e.GetPosition(drag.Strip);
        if (!drag.IsDragging)
        {
            if (Math.Abs(position.X - drag.Start.X) < SystemParameters.MinimumHorizontalDragDistance
                || drag.Strip.Items.Count < 2)
            {
                return;
            }

            drag.IsDragging = true;
            // Stop any settle animation left from a previous drag, keeping the tab where it is on screen.
            var transform = Translate(drag.Container);
            var currentOffset = transform.X;
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = currentOffset;
            drag.GrabOffset = drag.Start.X - (SlotLeft(drag.Container) + currentOffset);
            Panel.SetZIndex(drag.Container, 1);
            drag.Container.Opacity = 0.92;
            drag.Strip.CaptureMouse();
        }

        ScrollNearEdges(drag, e);
        position = e.GetPosition(drag.Strip);

        // Where the dragged tab wants to be, kept inside the strip.
        var width = drag.Container.ActualWidth;
        var left = Math.Clamp(position.X - drag.GrabOffset, 0, Math.Max(0, drag.Strip.ActualWidth - width));
        var right = left + width;

        // A neighbour swaps once the dragged tab's leading edge passes its middle: the right edge for tabs
        // after it, the left edge for tabs before it. Its new index is the number of tabs that end up before it.
        var containers = Containers(drag.Strip);
        var currentIndex = containers.IndexOf(drag.Container);
        var targetIndex = 0;
        for (var index = 0; index < containers.Count; index++)
        {
            if (index == currentIndex) continue;
            var middle = SlotLeft(containers[index]) + containers[index].ActualWidth / 2;
            if (index < currentIndex ? left > middle : right > middle) targetIndex++;
        }
        if (targetIndex != currentIndex && currentIndex >= 0)
        {
            MoveItem(drag, containers, currentIndex, targetIndex);
        }

        Translate(drag.Container).X = left - SlotLeft(drag.Container);
        e.Handled = true;
    }

    private static void Strip_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag is { IsDragging: true } drag && ReferenceEquals(drag.Strip, sender))
        {
            e.Handled = true;
        }

        EndDrag();
    }

    private static void Strip_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_drag is { IsDragging: true } drag && ReferenceEquals(drag.Strip, sender)) EndDrag();
    }

    private static void MoveItem(DragState drag, List<FrameworkElement> containers, int from, int to)
    {
        if (drag.Strip.ItemsSource is not IList items) return;
        var move = items.GetType().GetMethod("Move", [typeof(int), typeof(int)]);
        if (move is null) return;

        // Remember where every other tab sits, so the ones that move can slide to their new place.
        var before = containers.Where(other => !ReferenceEquals(other, drag.Container))
            .ToDictionary(other => other, other => SlotLeft(other) + Translate(other).X);
        move.Invoke(items, [from, to]);
        drag.Strip.UpdateLayout();

        foreach (var (other, oldLeft) in before)
        {
            var offset = oldLeft - SlotLeft(other);
            if (Math.Abs(offset) < 0.5) continue;
            var transform = Translate(other);
            transform.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(offset, 0, SlideDuration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    private static void EndDrag()
    {
        if (_drag is not { } drag) return;
        _drag = null;
        if (!drag.IsDragging) return;

        if (drag.Strip.IsMouseCaptured) drag.Strip.ReleaseMouseCapture();
        drag.Container.Opacity = 1;
        var transform = Translate(drag.Container);
        var settle = new DoubleAnimation(transform.X, 0, SlideDuration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        settle.Completed += (_, _) => Panel.SetZIndex(drag.Container, 0);
        transform.BeginAnimation(TranslateTransform.XProperty, settle);
    }

    /// <summary>Scrolls a strip that is wider than its scroll viewer when the pointer nears either end.</summary>
    private static void ScrollNearEdges(DragState drag, System.Windows.Input.MouseEventArgs e)
    {
        if (FindAncestor<ScrollViewer>(drag.Strip, null) is not { } viewer || viewer.ExtentWidth <= viewer.ViewportWidth) return;
        var x = e.GetPosition(viewer).X;
        if (x < EdgeScrollZone) viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - EdgeScrollStep);
        else if (x > viewer.ActualWidth - EdgeScrollZone) viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + EdgeScrollStep);
    }

    private static List<FrameworkElement> Containers(ItemsControl strip) =>
        Enumerable.Range(0, strip.Items.Count)
            .Select(index => strip.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement)
            .OfType<FrameworkElement>()
            .ToList();

    /// <summary>The tab's laid-out left edge in the strip, ignoring any slide or drag offset.</summary>
    private static double SlotLeft(FrameworkElement container) => LayoutInformation.GetLayoutSlot(container).X;

    private static TranslateTransform Translate(FrameworkElement container)
    {
        if (container.RenderTransform is TranslateTransform existing) return existing;
        var transform = new TranslateTransform();
        container.RenderTransform = transform;
        return transform;
    }

    /// <summary>The element itself or its nearest ancestor of type <typeparamref name="T"/>, stopping at <paramref name="stopAt"/>.</summary>
    private static T? FindAncestor<T>(DependencyObject? element, DependencyObject? stopAt) where T : DependencyObject
    {
        for (var current = element; current is not null && !ReferenceEquals(current, stopAt);
             current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is T match) return match;
        }

        return null;
    }

    private sealed class DragState(ItemsControl strip, FrameworkElement container, Point start)
    {
        public ItemsControl Strip { get; } = strip;
        public FrameworkElement Container { get; } = container;
        public Point Start { get; } = start;
        public bool IsDragging { get; set; }
        public double GrabOffset { get; set; }
    }
}
