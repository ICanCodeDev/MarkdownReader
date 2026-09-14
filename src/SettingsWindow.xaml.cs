using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MarkdownReader;

public partial class SettingsWindow : Window
{
    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        DefaultWordWrapCheckBox.IsChecked = settings.EditorWordWrap;
        FolderViewModeComboBox.SelectedIndex = (int)settings.FolderViewMode;
        ExcludedFolders = new ObservableCollection<string>(FolderExclusions.Normalize(settings.ExcludedFolders));
        ExcludedFoldersList.ItemsSource = ExcludedFolders;
    }

    public bool DefaultWordWrap => DefaultWordWrapCheckBox.IsChecked == true;
    public FolderViewMode FolderViewMode => (FolderViewMode)Math.Max(0, FolderViewModeComboBox.SelectedIndex);
    public ObservableCollection<string> ExcludedFolders { get; }

    private bool AddFolder()
    {
        var name = FolderNameTextBox.Text.Trim();
        if (!FolderExclusions.IsValidName(name))
        {
            ValidationText.Text = "Enter one folder name, such as bin or obj, without a path or wildcard.";
            FolderNameTextBox.Focus();
            return false;
        }

        var existing = ExcludedFolders.FirstOrDefault(folder => string.Equals(folder, name, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            var index = 0;
            while (index < ExcludedFolders.Count && StringComparer.OrdinalIgnoreCase.Compare(ExcludedFolders[index], name) < 0)
            {
                index++;
            }

            ExcludedFolders.Insert(index, name);
        }

        ExcludedFoldersList.SelectedItem = existing ?? name;
        ExcludedFoldersList.ScrollIntoView(existing ?? name);
        FolderNameTextBox.Clear();
        ValidationText.Text = "";
        FolderNameTextBox.Focus();
        return true;
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e) => AddFolder();

    private void FolderNameTextBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            AddFolder();
        }
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        foreach (var folder in ExcludedFoldersList.SelectedItems.Cast<string>().ToList())
        {
            ExcludedFolders.Remove(folder);
        }

        ValidationText.Text = "";
    }

    private void ExcludedFoldersList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RemoveFolderButton is not null)
        {
            RemoveFolderButton.IsEnabled = ExcludedFoldersList.SelectedItems.Count > 0;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(FolderNameTextBox.Text) && !AddFolder())
        {
            return;
        }

        DialogResult = true;
    }
}
