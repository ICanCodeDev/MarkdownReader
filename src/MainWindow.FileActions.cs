using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.VisualBasic.FileIO;

namespace MarkdownReader;

/// <summary>Creating, renaming, deleting, and revealing files from the folder tree.</summary>
public partial class MainWindow
{
    private static FileSystemItem? ItemFromMenu(object sender) =>
        (sender as FrameworkElement)?.DataContext as FileSystemItem;

    private static string FolderOf(FileSystemItem item) =>
        item.IsDirectory ? item.FullPath : Path.GetDirectoryName(item.FullPath) ?? item.FullPath;

    private void TreeNewFile_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFromMenu(sender) is { } item) CreateNewFile(FolderOf(item));
    }

    private void TreeEdit_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFromMenu(sender) is not { IsDirectory: false } item) return;
        OpenFile(item.FullPath);
        if (_activeDocument is { } document && PathUtilities.SamePath(document.FullPath, item.FullPath))
        {
            // A file that is already being edited just comes to the front.
            if (!document.IsEditor) OpenEditor(document);
        }
    }

    /// <summary>
    /// Opens the file in a separate single-document window, just like opening it from File Explorer:
    /// a new instance of the app started with the file's path.
    /// </summary>
    private void TreeOpenInNewWindow_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFromMenu(sender) is not { IsDirectory: false } item || !File.Exists(item.FullPath)) return;
        if (Environment.ProcessPath is not { } exe) return;

        try
        {
            var startInfo = new ProcessStartInfo(exe) { UseShellExecute = false };
            startInfo.ArgumentList.Add(item.FullPath);
            Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowFileError("Couldn't open a new window", item.FullPath, ex);
        }
    }

    private void TreeRename_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFromMenu(sender) is { IsDirectory: false } item) RenameFile(item.FullPath);
    }

    private void TreeDelete_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFromMenu(sender) is { IsDirectory: false } item) DeleteFile(item.FullPath);
    }

    private void TreeShowInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFromMenu(sender) is { } item) ShowInExplorer(item.FullPath);
    }

    private void TreeCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFromMenu(sender) is { } item) CopyToClipboard(Path.TrimEndingDirectorySeparator(item.FullPath));
    }

    private void TreeCopyMarkdownPath_Click(object sender, RoutedEventArgs e)
    {
        if (ItemFromMenu(sender) is { IsDirectory: false } item && MarkdownRelativePath(item) is { } text)
        {
            CopyToClipboard(text);
        }
    }

    /// <summary>
    /// The file's path as markdown, relative to the Git repository root or else the open folder;
    /// null when the file is not inside the open folder.
    /// </summary>
    private string? MarkdownRelativePath(FileSystemItem item) =>
        IsSingleDocumentMode || !Directory.Exists(_rootPath) || !PathUtilities.IsWithinFolder(item.FullPath, _rootPath)
            ? null
            : PathUtilities.ToMarkdownRelativePath(item.FullPath, PathUtilities.MarkdownPathBase(_rootPath));

    /// <summary>Hides Copy path (markdown) for files outside the open folder.</summary>
    private void TreeItemContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ContextMenu { DataContext: FileSystemItem item } menu) return;

        foreach (var menuItem in menu.Items.OfType<System.Windows.Controls.MenuItem>())
        {
            if (menuItem.Tag is not "CopyMarkdownPath") continue;

            // A local value would override the style's folder trigger, so clear it unless hiding.
            if (!item.IsDirectory && MarkdownRelativePath(item) is null)
            {
                menuItem.Visibility = Visibility.Collapsed;
            }
            else
            {
                menuItem.ClearValue(VisibilityProperty);
            }
        }
    }

    private static void CopyToClipboard(string text)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program is holding the clipboard; copying is best effort.
        }
    }

    /// <summary>
    /// Right-clicking a document tab shows the same menu as the file's row in the tree, then Close others.
    /// </summary>
    private void DocumentTab_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: OpenDocument document } tab)
        {
            return;
        }

        var hasFile = !document.IsSample && File.Exists(document.FullPath);
        if (!hasFile && OpenDocuments.Count <= 1)
        {
            // Nothing to act on: no file actions and no other tabs to close.
            return;
        }

        // The resource is not shared, so each lookup is a new menu that can carry this file.
        var menu = hasFile
            ? (System.Windows.Controls.ContextMenu)FindResource("TreeItemContextMenu")
            : new System.Windows.Controls.ContextMenu();
        if (hasFile) menu.DataContext = new FileSystemItem(document.FullPath, isDirectory: false);

        // Closing a single tab is a middle-click or the tab's ×, so the menu only adds Close others, last.
        var closeOthersItem = new System.Windows.Controls.MenuItem
        {
            Header = "Close others",
            IsEnabled = OpenDocuments.Count > 1,
            Icon = new System.Windows.Controls.TextBlock
            {
                Text = char.ConvertFromUtf32(0xE711), // Cancel (×)
                FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"),
                FontSize = 12
            }
        };
        closeOthersItem.Click += (_, _) => CloseOtherDocuments(document);

        if (hasFile) menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(closeOthersItem);

        menu.PlacementTarget = tab;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>
    /// Closes every tab except <paramref name="keep"/>, which comes to the front. Each document with unsaved
    /// changes asks first; choosing Cancel stops closing the rest.
    /// </summary>
    private void CloseOtherDocuments(OpenDocument keep)
    {
        ActivateDocument(keep);
        foreach (var document in OpenDocuments.Where(other => other != keep).ToList())
        {
            CloseDocument(document);
            if (OpenDocuments.Contains(document)) break;
        }
    }

    private void FileTree_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (FileTree.SelectedItem is not FileSystemItem { IsDirectory: false } item || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        if (e.Key == Key.F2)
        {
            RenameFile(item.FullPath);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            DeleteFile(item.FullPath);
            e.Handled = true;
        }
    }

    private void CreateNewFile(string folder)
    {
        if (!Directory.Exists(folder)) return;
        if (FileNameDialog.AskForNewFile(this, folder) is not { } path) return;

        try
        {
            var content = SupportedFileTypes.GetKind(path) switch
            {
                SupportedFileKind.Markdown => $"# {Path.GetFileNameWithoutExtension(path)}{Environment.NewLine}{Environment.NewLine}",
                // An empty diagram can't be drawn, so a new one starts with a small flowchart.
                SupportedFileKind.Mermaid => $"flowchart TD{Environment.NewLine}    A[Start] --> B[Finish]{Environment.NewLine}",
                _ => ""
            };
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(content);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowFileError("Couldn't create the file", path, ex);
            return;
        }

        _ = RefreshTreeAfterFileChangeAsync(path);
        OpenFile(path);
        if (_activeDocument is { } document && PathUtilities.SamePath(document.FullPath, path))
        {
            OpenEditor(document);
        }
    }

    private void RenameFile(string path)
    {
        if (FindOpenDocuments(path).FirstOrDefault(document => document.IsDirty) is { } dirty)
        {
            MessageDialog.ShowInfo(this, "Unsaved changes",
                $"Save or discard your changes to {dirty.Title} before renaming it.");
            return;
        }

        if (FileNameDialog.AskForRename(this, path) is not { } newPath
            || string.Equals(path, newPath, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            File.Move(path, newPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowFileError("Couldn't rename the file", path, ex);
            return;
        }

        ReplaceOpenDocuments(path, document =>
        {
            var renamed = new OpenDocument(newPath, Path.GetFileName(newPath), document.Content, SupportedFileTypes.GetKind(newPath))
            {
                ViewState = CopyViewState(document.ViewState, newPath)
            };
            if (document.IsEditor) renamed.BeginEdit(document.WordWrap);
            return renamed;
        });
        foreach (var tab in FolderTabs)
        {
            foreach (var entry in tab.State.History.Entries.Where(entry => PathUtilities.SamePath(entry.Path, path)))
            {
                entry.Path = newPath;
            }
        }

        _ = RefreshTreeAfterFileChangeAsync(newPath);
    }

    private void DeleteFile(string path)
    {
        var name = Path.GetFileName(path);
        var hasUnsavedChanges = FindOpenDocuments(path).Any(document => document.IsDirty);
        var message = hasUnsavedChanges
            ? "It will be moved to the Recycle Bin. Your unsaved changes to it will be lost."
            : "It will be moved to the Recycle Bin, so you can restore it later.";
        if (!MessageDialog.ConfirmDestructive(this, $"Delete {name}?", message, "Delete"))
        {
            return;
        }

        try
        {
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowFileError("Couldn't delete the file", path, ex);
            return;
        }

        ReplaceOpenDocuments(path, _ => null);
        _ = RefreshTreeAfterFileChangeAsync(null);
    }

    private static void ShowInExplorer(string path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    private void ShowFileError(string heading, string path, Exception ex)
    {
        MessageDialog.ShowError(this, heading, Path.GetFileName(path), ex.Message);
    }

    /// <summary>Documents for <paramref name="path"/> in the current view and in inactive folder tabs.</summary>
    private IEnumerable<OpenDocument> FindOpenDocuments(string path) =>
        OpenDocuments
            .Concat(FolderTabs.Where(tab => !ReferenceEquals(tab, _activeFolderTab)).SelectMany(tab => tab.Documents))
            .Where(document => !document.IsSample && PathUtilities.SamePath(document.FullPath, path));

    /// <summary>
    /// Swaps every open document for <paramref name="path"/> with the result of <paramref name="replace"/>,
    /// or closes it when that returns null.
    /// </summary>
    private void ReplaceOpenDocuments(string path, Func<OpenDocument, OpenDocument?> replace)
    {
        bool Matches(OpenDocument document) => !document.IsSample && PathUtilities.SamePath(document.FullPath, path);

        foreach (var tab in FolderTabs.Where(tab => !ReferenceEquals(tab, _activeFolderTab)))
        {
            tab.Documents = tab.Documents
                .Select(document => Matches(document) ? replace(document) : document)
                .OfType<OpenDocument>()
                .ToList();
            if (PathUtilities.SamePath(tab.State.ActiveDocumentPath, path))
            {
                tab.State.ActiveDocumentPath = tab.Documents.FirstOrDefault()?.FullPath;
            }
        }

        var activeIndex = _activeDocument is { } active ? OpenDocuments.IndexOf(active) : -1;
        var activeWasReplaced = false;
        OpenDocument? newActive = null;
        for (var index = OpenDocuments.Count - 1; index >= 0; index--)
        {
            var document = OpenDocuments[index];
            if (!Matches(document)) continue;

            StopWatchingDocument(document);
            var replacement = replace(document);
            if (ReferenceEquals(document, _activeDocument))
            {
                activeWasReplaced = true;
                newActive = replacement;
            }

            if (replacement is null)
            {
                OpenDocuments.RemoveAt(index);
            }
            else
            {
                OpenDocuments[index] = replacement;
                WatchDocument(replacement);
            }
        }

        if (!activeWasReplaced) return;
        if (newActive is not null)
        {
            ActivateDocument(newActive);
        }
        else if (OpenDocuments.Count > 0)
        {
            ActivateDocument(OpenDocuments[Math.Clamp(activeIndex, 0, OpenDocuments.Count - 1)]);
        }
        else
        {
            ClearDocuments();
            OpenSampleDocument();
        }
    }

    private static DocumentViewState CopyViewState(DocumentViewState state, string path) => new()
    {
        Path = path,
        ScrollX = state.ScrollX,
        ScrollY = state.ScrollY,
        IsEditor = state.IsEditor,
        WordWrap = state.WordWrap,
        CaretIndex = state.CaretIndex,
        EditorScrollOffset = state.EditorScrollOffset
    };

    /// <summary>Refreshes the tree right away instead of waiting for the folder watcher.</summary>
    private async Task RefreshTreeAfterFileChangeAsync(string? selectPath)
    {
        await RefreshWatchedFolderAsync();
        if (selectPath is not null && _activeDocument is { } document && PathUtilities.SamePath(document.FullPath, selectPath))
        {
            SynchronizeTreeSelection(document);
        }
    }
}
