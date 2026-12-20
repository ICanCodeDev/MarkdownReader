using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MarkdownReader;

/// <summary>A modern replacement for MessageBox: confirmations, errors and notices.</summary>
public partial class MessageDialog : Window
{
    private enum Tone { Destructive, Error, Info }

    private MessageDialog(Window owner, Tone tone, string heading, string message, string? detail,
        string? primaryText, string closeText)
    {
        InitializeComponent();
        Owner = owner;
        Title = heading;
        HeadingText.Text = heading;
        MessageText.Text = message;
        MessageText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        if (!string.IsNullOrWhiteSpace(detail))
        {
            DetailText.Text = detail;
            DetailText.Visibility = Visibility.Visible;
        }

        var danger = System.Windows.Media.Color.FromRgb(0xC4, 0x2B, 0x1C);
        var dark = ThemeManager.IsDark;
        var (glyphCode, foreground, background) = tone switch
        {
            Tone.Destructive or Tone.Error => (
                tone == Tone.Destructive ? "E74D" : "E783",
                dark ? System.Windows.Media.Color.FromRgb(0xFF, 0x99, 0xA4) : danger,
                dark ? System.Windows.Media.Color.FromRgb(0x44, 0x27, 0x26) : System.Windows.Media.Color.FromRgb(0xFD, 0xE7, 0xE9)),
            _ => (
                "E946",
                dark ? System.Windows.Media.Color.FromRgb(0x60, 0xCD, 0xFF) : System.Windows.Media.Color.FromRgb(0x00, 0x67, 0xC0),
                dark ? System.Windows.Media.Color.FromRgb(0x1F, 0x3A, 0x55) : System.Windows.Media.Color.FromRgb(0xE5, 0xF0, 0xFA))
        };
        // Segoe Fluent Icons code points: Delete, Error badge, Info.
        IconGlyph.Text = char.ConvertFromUtf32(Convert.ToInt32(glyphCode, 16));
        IconGlyph.Foreground = new SolidColorBrush(foreground);
        IconBadge.Background = new SolidColorBrush(background);

        CloseButton.Content = closeText;
        if (primaryText is null)
        {
            PrimaryButton.Visibility = Visibility.Collapsed;
            CloseButton.IsDefault = true;
        }
        else
        {
            PrimaryButton.Content = primaryText;
            if (tone == Tone.Destructive)
            {
                var red = new SolidColorBrush(danger);
                PrimaryButton.Background = red;
                PrimaryButton.BorderBrush = red;
            }
        }

        // Enter means the safe choice, so it never deletes by accident. Nothing is focused up front,
        // so no focus border shows until the user tabs.
        CloseButton.IsDefault = true;
    }

    /// <summary>Asks before a destructive action. Returns true when the user chose <paramref name="actionText"/>.</summary>
    public static bool ConfirmDestructive(Window owner, string heading, string message, string actionText) =>
        new MessageDialog(owner, Tone.Destructive, heading, message, null, actionText, "Cancel").ShowDialog() == true;

    public static void ShowError(Window owner, string heading, string message, string? detail = null) =>
        new MessageDialog(owner, Tone.Error, heading, message, detail, null, "OK").ShowDialog();

    public static void ShowInfo(Window owner, string heading, string message) =>
        new MessageDialog(owner, Tone.Info, heading, message, null, null, "OK").ShowDialog();

    private void PrimaryButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Surface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // There is no title bar, so let the dialog be dragged by its body.
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
