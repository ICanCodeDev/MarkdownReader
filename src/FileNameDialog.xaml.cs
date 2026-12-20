using System.IO;
using System.Windows;

namespace MarkdownReader;

/// <summary>Asks for a file name when creating or renaming a file.</summary>
public partial class FileNameDialog : Window
{
    private readonly string _folder;
    private readonly string? _currentPath;

    private FileNameDialog(string title, string action, string folder, string initialName, string? currentPath)
    {
        InitializeComponent();
        _folder = folder;
        _currentPath = currentPath;
        Title = title;
        HeadingText.Text = title;
        LocationText.Text = folder;
        LocationText.ToolTip = folder;
        OkButton.Content = action;
        NameBox.Text = initialName;

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            // Select the name without its extension, as File Explorer does.
            var stem = Path.GetFileNameWithoutExtension(initialName);
            NameBox.Select(0, stem.Length);
        };
    }

    /// <summary>The validated file name, including its extension.</summary>
    public string FileName { get; private set; } = "";

    public static string? AskForNewFile(Window owner, string folder)
    {
        var dialog = new FileNameDialog("New file", "Create", folder, "Untitled.md", null) { Owner = owner };
        return dialog.ShowDialog() == true ? Path.Combine(folder, dialog.FileName) : null;
    }

    public static string? AskForRename(Window owner, string path)
    {
        var folder = Path.GetDirectoryName(path) ?? "";
        var dialog = new FileNameDialog("Rename file", "Rename", folder, Path.GetFileName(path), path) { Owner = owner };
        return dialog.ShowDialog() == true ? Path.Combine(folder, dialog.FileName) : null;
    }

    private void NameBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        var name = FileNameRules.Normalize(NameBox.Text);
        if (FileNameRules.Validate(_folder, name, _currentPath) is { } error)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            NameBox.Focus();
            return;
        }

        FileName = name;
        DialogResult = true;
    }
}
