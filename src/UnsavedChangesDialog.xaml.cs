using System.Windows;

namespace MarkdownReader;

public enum UnsavedChangesChoice
{
    Cancel,
    Discard,
    Save
}

public partial class UnsavedChangesDialog : Window
{
    public UnsavedChangesDialog(string documentTitle, bool allowSave = false)
    {
        InitializeComponent();

        HeadingText.Text = "Discard unsaved changes?";
        MessageText.Text = $"Closing the editor will discard your unsaved changes to {documentTitle}.";
        CancelButton.Content = "Keep editing";
        CancelButton.IsDefault = true;
        if (allowSave)
        {
            Width = 580;
            HeadingText.Text = "Save unsaved changes?";
            MessageText.Text = $"Save changes to {documentTitle} before continuing?";
            CancelButton.Content = "Cancel";
            // The standard Windows wording for this choice.
            DiscardButton.Content = "Don't save";
            SaveButton.Visibility = Visibility.Visible;
            SaveButton.IsDefault = true;
            CancelButton.IsDefault = false;
        }
    }

    public UnsavedChangesChoice Choice { get; private set; } = UnsavedChangesChoice.Cancel;

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedChangesChoice.Save;
        DialogResult = true;
    }

    private void DiscardButton_Click(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedChangesChoice.Discard;
        DialogResult = true;
    }
}
