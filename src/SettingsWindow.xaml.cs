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
        (settings.Theme switch
        {
            AppTheme.Light => LightThemeRadio,
            AppTheme.Dark => DarkThemeRadio,
            _ => SystemThemeRadio
        }).IsChecked = true;
        ThemeExpanderButton.Checked += (_, _) => ThemeOptionsPanel.Visibility = Visibility.Visible;
        ThemeExpanderButton.Unchecked += (_, _) => ThemeOptionsPanel.Visibility = Visibility.Collapsed;
        DefaultWordWrapCheckBox.IsChecked = settings.EditorWordWrap;
        FolderViewModeComboBox.SelectedIndex = (int)settings.FolderViewMode;
        ExcludedFolders = new ObservableCollection<string>(FolderExclusions.Normalize(settings.ExcludedFolders));
        ExcludedFolders.CollectionChanged += (_, _) => UpdateEmptyState();
        ExcludedFoldersList.ItemsSource = ExcludedFolders;
        UpdateEmptyState();
    }

    public AppTheme Theme =>
        LightThemeRadio.IsChecked == true ? AppTheme.Light
        : DarkThemeRadio.IsChecked == true ? AppTheme.Dark
        : AppTheme.System;

    public bool DefaultWordWrap => DefaultWordWrapCheckBox.IsChecked == true;
    public FolderViewMode FolderViewMode => (FolderViewMode)Math.Max(0, FolderViewModeComboBox.SelectedIndex);
    public ObservableCollection<string> ExcludedFolders { get; }

    private void UpdateEmptyState()
    {
        EmptyFoldersText.Visibility = ExcludedFolders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExcludedFoldersList.Visibility = ExcludedFolders.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowValidation(string message)
    {
        ValidationText.Text = message;
        ValidationText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool AddFolder()
    {
        var name = FolderNameTextBox.Text.Trim();
        if (!FolderExclusions.IsValidName(name))
        {
            ShowValidation("Enter one folder name, such as bin or obj, without a path or wildcard.");
            FolderNameTextBox.Focus();
            return false;
        }

        if (!ExcludedFolders.Any(folder => string.Equals(folder, name, StringComparison.OrdinalIgnoreCase)))
        {
            var index = 0;
            while (index < ExcludedFolders.Count && StringComparer.OrdinalIgnoreCase.Compare(ExcludedFolders[index], name) < 0)
            {
                index++;
            }

            ExcludedFolders.Insert(index, name);
        }

        FolderNameTextBox.Clear();
        ShowValidation("");
        FolderNameTextBox.Focus();
        return true;
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e) => AddFolder();

    private void FolderNameTextBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(FolderNameTextBox.Text))
        {
            e.Handled = true;
            AddFolder();
        }
    }

    private void FolderNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var hasText = FolderNameTextBox.Text.Length > 0;
        FolderNamePlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        AddFolderButton.IsEnabled = !string.IsNullOrWhiteSpace(FolderNameTextBox.Text);
        if (!hasText) ShowValidation("");
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string folder)
        {
            ExcludedFolders.Remove(folder);
        }

        ShowValidation("");
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(FolderNameTextBox.Text) && !AddFolder())
        {
            return;
        }

        DialogResult = true;
    }
}
