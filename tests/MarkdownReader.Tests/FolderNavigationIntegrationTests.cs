using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;

namespace MarkdownReader.Tests;

[TestClass]
[DoNotParallelize]
[TestCategory("DesktopIntegration")]
public sealed class FolderNavigationIntegrationTests
{
    [TestMethod]
    public void FileTreeMonitorsChangesWithoutDisturbingSelectionOrUnsavedEdits()
    {
        RunOnDispatcher(async fixture =>
        {
            var window = await fixture.OpenAsync(fixture.Alpha);
            Invoke(window, "OpenFile", fixture.Nested);
            var document = window.ActiveDocument!;
            Invoke(window, "OpenEditor", document);
            document.EditableContent = "Unsaved local edits";
            var root = window.RootItems.Single();
            var nested = root.Children.Single(item => item.IsDirectory);
            var selected = nested.Children.Single();
            Assert.IsTrue(selected.IsSelected);
            nested.IsExpanded = false;

            var added = Path.Combine(fixture.Alpha, "new", "added.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(added)!);
            File.WriteAllText(added, "watchneedle");
            window.SearchQuery = "watchneedle";
            await WaitUntil(() => TreePaths(window).Contains(added) && window.SearchGroups.Count == 1);
            Assert.AreSame(root, window.RootItems.Single());
            Assert.AreSame(nested, root.Children.Single(item => item.FullPath == nested.FullPath));
            Assert.IsFalse(nested.IsExpanded);
            Assert.IsTrue(selected.IsSelected);

            File.WriteAllText(added, "replaced content");
            await WaitUntil(() => window.SearchGroups.Count == 0);
            File.WriteAllText(added, "watchneedle again");
            await WaitUntil(() => window.SearchGroups.Count == 1);

            var renamedFolder = Path.Combine(fixture.Alpha, "moved");
            Directory.Move(Path.GetDirectoryName(added)!, renamedFolder);
            var moved = Path.Combine(renamedFolder, "added.txt");
            await WaitUntil(() => TreePaths(window).Contains(moved) && !TreePaths(window).Contains(added));
            var renamed = Path.Combine(renamedFolder, "ADDED.txt");
            File.Move(moved, renamed);
            await WaitUntil(() => TreePaths(window).Contains(renamed) && !TreePaths(window).Contains(moved));
            var unsupported = Path.Combine(renamedFolder, "added.bin");
            File.Move(renamed, unsupported);
            await WaitUntil(() => !TreePaths(window).Contains(renamed) && window.SearchGroups.Count == 0);
            Assert.DoesNotContain(unsupported, TreePaths(window));
            Assert.DoesNotContain(renamedFolder, TreePaths(window));

            File.Delete(fixture.Nested);
            await WaitUntil(() => !TreePaths(window).Contains(fixture.Nested));
            Assert.AreSame(document, window.ActiveDocument);
            Assert.IsTrue(document.IsDirty);
            Assert.AreEqual("Unsaved local edits", document.Content);
        });
    }

    [TestMethod]
    public void FolderMonitoringFollowsTabSwitchesAndStopsWhenLastTabCloses()
    {
        RunOnDispatcher(async fixture =>
        {
            var window = await fixture.OpenAsync(fixture.Alpha);
            Invoke(window, "ChangeFolderViewMode", FolderViewMode.FolderTabs);
            var alpha = window.FolderTabs.Single();
            Invoke(window, "AddFolderTab", fixture.Beta);
            var beta = window.FolderTabs.Last();
            var alphaFile = Path.Combine(fixture.Alpha, "inactive.md");
            var betaFile = Path.Combine(fixture.Beta, "active.html");
            File.WriteAllText(alphaFile, "# Inactive change");
            File.WriteAllText(betaFile, "<p>Active change</p>");
            await WaitUntil(() => TreePaths(window).Contains(betaFile));
            Assert.DoesNotContain(alphaFile, TreePaths(window));
            Invoke(window, "ActivateFolderTab", alpha, true);
            Assert.Contains(alphaFile, TreePaths(window));
            var nextFile = Path.Combine(fixture.Alpha, "next.md");
            File.WriteAllText(nextFile, "# New active change");
            await WaitUntil(() => TreePaths(window).Contains(nextFile));
            Assert.DoesNotContain(betaFile, TreePaths(window));
            Invoke(window, "CloseFolderTab", beta);
            Invoke(window, "CloseFolderTab", alpha);
            File.WriteAllText(nextFile, "# Change after close");
            await Task.Delay(600);
            Assert.HasCount(0, window.RootItems);
            Assert.IsNull(typeof(MainWindow).GetField("_folderWatcher", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window));
        });
    }

    [TestMethod]
    public void FolderMonitoringRecoversWhenRootIsRemovedAndRecreated()
    {
        RunOnDispatcher(async fixture =>
        {
            var window = await fixture.OpenAsync(fixture.Beta);
            Directory.Delete(fixture.Beta, recursive: true);
            await WaitUntil(() => !window.HasFiles && window.RootItems.Count == 0);
            Directory.CreateDirectory(fixture.Beta);
            var restored = Path.Combine(fixture.Beta, "restored.md");
            File.WriteAllText(restored, "# Restored root");
            await WaitUntil(() => window.HasFiles && TreePaths(window).Contains(restored));
            File.Delete(restored);
            await WaitUntil(() => !window.HasFiles);
        });
    }

    private static HashSet<string> TreePaths(MainWindow window)
    {
        static IEnumerable<string> Walk(IEnumerable<FileSystemItem> items) =>
            items.SelectMany(item => new[] { item.FullPath }.Concat(Walk(item.Children)));
        return Walk(window.RootItems).ToHashSet(StringComparer.Ordinal);
    }

    [TestMethod]
    public void ImageLinkOpensViewerThatEscapeDismisses()
    {
        RunOnDispatcher(async fixture =>
        {
            File.WriteAllText(Path.Combine(fixture.Alpha, "big shot.svg"),
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"4000\" height=\"3000\"><rect width=\"4000\" height=\"3000\"/></svg>");
            File.WriteAllText(Path.Combine(fixture.Alpha, "README.md"),
                "# First\n\n[light](big%20shot.svg) [gone](missing.png)\n\n" + string.Join("\n\n", Enumerable.Range(1, 100)));
            var window = await fixture.OpenAsync(fixture.Alpha);
            var preview = (WebView2)window.FindName("MarkdownPreview");
            await WaitForPreview(preview, "First");
            async Task WaitForScript(string script) =>
                await WaitUntilAsync(async () => await preview.ExecuteScriptAsync(script) == "true");

            await preview.ExecuteScriptAsync("scrollTo(0, 20); document.querySelectorAll('a')[0].click()");
            await WaitForScript("document.querySelector('dialog[open] img')?.naturalWidth === 4000");
            await WaitForScript("!document.querySelector('.image-viewer-size').hidden");
            await preview.ExecuteScriptAsync("document.querySelector('.image-viewer-size').click()");
            await WaitForScript("document.querySelector('dialog img').clientWidth === 4000");

            const string escape = "\"key\":\"Escape\",\"code\":\"Escape\",\"windowsVirtualKeyCode\":27}";
            await preview.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyDown\"," + escape);
            await preview.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"keyUp\"," + escape);
            await WaitForScript("!document.querySelector('dialog')");
            Assert.AreEqual("20", await preview.ExecuteScriptAsync("scrollY"));

            await preview.ExecuteScriptAsync("document.querySelectorAll('a')[1].click()");
            await WaitForScript("Boolean(document.querySelector('dialog[open] .image-viewer-error'))");
            await preview.ExecuteScriptAsync("document.querySelector('.image-viewer-stage').click()");
            await WaitForScript("!document.querySelector('dialog')");
        });
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (!await condition())
        {
            Assert.IsTrue(DateTime.UtcNow < deadline, "Timed out waiting for the preview.");
            await Task.Delay(30);
        }
    }

    [TestMethod]
    public void PreviewMouseHistoryAndScrollSurviveTabSwitchAndRestart()
    {
        RunOnDispatcher(async fixture =>
        {
            var readme = Path.Combine(fixture.Alpha, "README.md");
            File.WriteAllText(readme, "# First\n\n" + string.Join("\n\n", Enumerable.Range(1, 100).Select(i => $"Paragraph {i}")));
            var window = await fixture.OpenAsync(fixture.Alpha);
            Invoke(window, "ChangeFolderViewMode", FolderViewMode.FolderTabs);
            var tab = window.FolderTabs[0];
            var preview = (WebView2)window.FindName("MarkdownPreview");
            await WaitForPreview(preview, "First");
            await preview.ExecuteScriptAsync("scrollTo(0, 700)");
            await WaitUntil(() => window.ActiveDocument!.ViewState.ScrollY >= 700);
            Invoke(window, "OpenFile", fixture.Second);
            await WaitForPreview(preview, "Second");
            await preview.ExecuteScriptAsync("dispatchEvent(new MouseEvent('mouseup', {button:3,bubbles:true,cancelable:true}))");
            await WaitUntil(() => window.ActiveDocument!.FullPath == readme);
            await WaitForPreview(preview, "First");
            Assert.AreEqual(700d, JsonSerializer.Deserialize<double>(await preview.ExecuteScriptAsync("scrollY")), 1d);
            Assert.IsTrue(window.CanGoForward);
            Invoke(window, "AddFolderTab", fixture.Beta);
            await WaitForPreview(preview, "Beta");
            Invoke(window, "ActivateFolderTab", tab, true);
            await WaitForPreview(preview, "First");
            Assert.AreEqual(700d, JsonSerializer.Deserialize<double>(await preview.ExecuteScriptAsync("scrollY")), 1d);
            window.Close();
            var restored = await fixture.OpenAsync(null);
            var restoredPreview = (WebView2)restored.FindName("MarkdownPreview");
            await WaitForPreview(restoredPreview, "First");
            Assert.AreEqual(700d, JsonSerializer.Deserialize<double>(await restoredPreview.ExecuteScriptAsync("scrollY")), 1d);
            await restoredPreview.ExecuteScriptAsync("dispatchEvent(new MouseEvent('mouseup', {button:4,bubbles:true,cancelable:true}))");
            await WaitUntil(() => restored.ActiveDocument!.FullPath == fixture.Second);
        });
    }

    [TestMethod]
    public void FindInFileSearchesThePageWhenReadingAndTheSourceWhenEditing()
    {
        RunOnDispatcher(async fixture =>
        {
            var readme = Path.Combine(fixture.Alpha, "README.md");
            File.WriteAllText(readme, "# First\n\nThe **quick** brown fox. quick QUICK\n\n[a link](https://example.com/quick)\n");
            var window = await fixture.OpenAsync(fixture.Alpha);
            var document = window.ActiveDocument!;
            var preview = (WebView2)window.FindName("MarkdownPreview");
            var findBar = (Border)window.FindName("FindBar");
            var findBox = (TextBox)window.FindName("FindTextBox");
            var status = (TextBlock)window.FindName("FindStatusText");
            await WaitForPreview(preview, "First");

            // Reading: the page as shown. Markup is gone, a match can cross it, and link addresses are not text.
            Invoke(window, "OpenFind", false);
            await WaitUntil(() => findBar.Visibility == Visibility.Visible);
            findBox.Text = "quick brown";
            await WaitUntil(() => status.Text == "1 of 1");
            findBox.Text = "quick";
            await WaitUntil(() => status.Text == "1 of 3");
            Invoke(window, "MoveFind", 1);
            await WaitUntil(() => status.Text == "2 of 3");
            Invoke(window, "MoveFind", -2);
            await WaitUntil(() => status.Text == "3 of 3");
            findBox.Text = "**quick**";
            await WaitUntil(() => status.Text == "No results");

            // Editing closes it; reopened, it searches the raw text and can replace.
            Invoke(window, "OpenEditor", document);
            Assert.AreEqual(Visibility.Collapsed, findBar.Visibility);
            TextBox? editor = null;
            await WaitUntil(() => (editor = (TextBox?)Invoke(window, "FindEditorTextBox", document)) is { IsVisible: true, IsLoaded: true });
            // The editor keeps no undo history until it has finished loading, which a person never beats.
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Invoke(window, "OpenFind", true);
            Assert.AreEqual(Visibility.Visible, ((FrameworkElement)window.FindName("ReplaceRow")).Visibility);
            findBox.Text = "**quick**";
            Assert.AreEqual("1 of 1", status.Text);
            findBox.Text = "quick";
            Assert.AreEqual("1 of 4", status.Text);
            ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("FindMatchCaseToggle")).IsChecked = true;
            Assert.AreEqual("1 of 3", status.Text);

            ((TextBox)window.FindName("ReplaceTextBox")).Text = "slow";
            Invoke(window, "ReplaceCurrent");
            StringAssert.StartsWith(document.EditableContent, "# First\n\nThe **slow** brown fox. quick QUICK");
            Assert.AreEqual("1 of 2", status.Text);
            Invoke(window, "ReplaceAll");
            Assert.AreEqual("# First\n\nThe **slow** brown fox. slow QUICK\n\n[a link](https://example.com/slow)\n", document.EditableContent);
            // Replace all is one undo step.
            Assert.IsTrue(editor!.CanUndo);
            editor.Undo();
            Assert.AreEqual("# First\n\nThe **slow** brown fox. quick QUICK\n\n[a link](https://example.com/quick)\n", document.EditableContent);
            Assert.AreEqual("1 of 2", status.Text);

            // Another document closes it.
            Invoke(window, "OpenFile", fixture.Second);
            Assert.AreEqual(Visibility.Collapsed, findBar.Visibility);
        });
    }

    [TestMethod]
    public void PlusShowsTheWelcomePageWithRecentItemsAndKeepsTheTabs()
    {
        RunOnDispatcher(async fixture =>
        {
            const string recentLabels = "[...document.querySelectorAll('.recent .label')].map(label => label.textContent).join()";
            var window = await fixture.OpenAsync(fixture.Alpha);
            Invoke(window, "ChangeFolderViewMode", FolderViewMode.FolderTabs);
            Invoke(window, "AddFolderTab", fixture.Beta);
            var gone = Directory.CreateDirectory(Path.Combine(fixture.Beta, "gone")).FullName;
            Invoke(window, "AddFolderTab", gone);
            Invoke(window, "CloseFolderTab", window.FolderTabs[2]);
            Directory.Delete(gone);
            Invoke(window, "ActivateFolderTab", window.FolderTabs[1], true);
            var edited = window.ActiveDocument!;
            Invoke(window, "OpenEditor", edited);
            edited.EditableContent = "# Unsaved";

            var preview = (WebView2)window.FindName("MarkdownPreview");
            Invoke(window, "AddFolderTab_Click", window, new RoutedEventArgs());
            await WaitForPreview(preview, "Markdown Reader");
            Assert.IsTrue(window.ActiveDocument is { IsSample: true });
            Assert.HasCount(2, window.FolderTabs);
            Assert.IsFalse(window.FolderTabs.Any(tab => tab.IsActive));
            Assert.AreEqual("beta,alpha", JsonSerializer.Deserialize<string>(await preview.ExecuteScriptAsync(recentLabels)));

            // Selecting the tab returns to it, unsaved edits included.
            Invoke(window, "ActivateFolderTab", window.FolderTabs[1], true);
            Assert.AreSame(edited, window.ActiveDocument);
            Assert.IsTrue(edited.IsDirty);
            edited.DiscardEdit();

            // A recent folder that is already open switches to its tab, however its path is written.
            Invoke(window, "AddFolderTab_Click", window, new RoutedEventArgs());
            await WaitForPreview(preview, "Markdown Reader");
            await preview.ExecuteScriptAsync("document.querySelectorAll('.recent .action')[1].click()");
            await WaitUntil(() => window.FolderTabs[0].IsActive);
            Assert.HasCount(2, window.FolderTabs);
            Invoke(window, "AddFolderTab", fixture.Beta.ToUpperInvariant() + Path.DirectorySeparatorChar);
            Assert.HasCount(2, window.FolderTabs);
            Assert.IsTrue(window.FolderTabs[1].IsActive);

            // One that is not open gets a new tab.
            Invoke(window, "CloseFolderTab", window.FolderTabs[0]);
            Invoke(window, "AddFolderTab_Click", window, new RoutedEventArgs());
            await WaitForPreview(preview, "Markdown Reader");
            await preview.ExecuteScriptAsync("document.querySelectorAll('.recent .action')[1].click()");
            await WaitUntil(() => window.FolderTabs.Count == 2);
            Assert.AreEqual(fixture.Alpha, window.FolderTabs[1].RootPath);
            Assert.IsTrue(window.FolderTabs[1].IsActive);
            window.FolderTabs.Move(1, 0);

            // Removing a recent item drops its row at once and forgets it, while the rows below still open theirs.
            var recentPath = Path.Combine(Path.GetDirectoryName(fixture.Alpha)!, "recent.json");
            Invoke(window, "AddFolderTab_Click", window, new RoutedEventArgs());
            await WaitForPreview(preview, "Markdown Reader");
            Assert.AreEqual("alpha,beta", JsonSerializer.Deserialize<string>(await preview.ExecuteScriptAsync(recentLabels)));
            await preview.ExecuteScriptAsync("document.querySelectorAll('.recent .remove')[0].click()");
            Assert.AreEqual("beta", JsonSerializer.Deserialize<string>(await preview.ExecuteScriptAsync(recentLabels)));
            await WaitUntil(() => !File.ReadAllText(recentPath).Contains("alpha", StringComparison.OrdinalIgnoreCase));
            await preview.ExecuteScriptAsync("document.querySelectorAll('.recent .remove')[0].click()");
            Assert.AreEqual("false", await preview.ExecuteScriptAsync("Boolean(document.querySelector('.recent, h3'))"));
            await WaitUntil(() => File.ReadAllText(recentPath) == "[]");
            new RecentItems(recentPath).Add(fixture.Beta);
            new RecentItems(recentPath).Add(fixture.Alpha);
            Invoke(window, "ActivateFolderTab", window.FolderTabs[0], true);

            // Closing the window from the welcome page restores the tab it was opened from.
            Invoke(window, "ActivateFolderTab", window.FolderTabs[1], true);
            Invoke(window, "AddFolderTab_Click", window, new RoutedEventArgs());
            window.Close();
            var restored = await fixture.OpenAsync(null);
            Assert.HasCount(2, restored.FolderTabs);
            Assert.IsTrue(restored.FolderTabs[1].IsActive);

            // Changing the mode from the welcome page keeps that tab's folder.
            Invoke(restored, "AddFolderTab_Click", restored, new RoutedEventArgs());
            Assert.IsTrue((bool)Invoke(restored, "ChangeFolderViewMode", FolderViewMode.DocumentTabs)!);
            Assert.AreEqual(fixture.Beta, restored.RootItems[0].FullPath);

            // A file opened by itself is remembered; one opened from a folder is not.
            Invoke(restored, "OpenSelectedFile", fixture.Second);
            Assert.IsTrue(restored.IsSingleDocumentMode);
            Invoke(restored, "OpenFile", fixture.Nested);
            var recent = AppSettings.Load(Path.Combine(Path.GetDirectoryName(fixture.Alpha)!, "settings.json")).RecentItems.RemoveMissing();
            CollectionAssert.AreEqual(new[] { fixture.Second, fixture.Alpha, fixture.Beta }, recent.Select(item => item.Path).ToArray());
        });
    }

    private static async Task WaitForPreview(WebView2 preview, string heading)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var ready = await preview.ExecuteScriptAsync($"Boolean(globalThis.readerScrollToken) && document.querySelector('h1')?.textContent === {JsonSerializer.Serialize(heading)}");
            if (ready == "true") return;
            await Task.Delay(30);
        }
        Assert.Fail($"Preview did not load {heading}.");
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(30);
        Assert.IsTrue(condition());
    }

    [TestMethod]
    public void ModeChangesHistorySearchAndSessionRestoreStayIndependent()
    {
        RunOnDispatcher(async fixture =>
        {
            var window = await fixture.OpenAsync(fixture.Alpha);
            var first = window.ActiveDocument!;
            Invoke(window, "OpenFile", fixture.Second);
            Assert.HasCount(2, window.OpenDocuments);
            Assert.IsTrue((bool)Invoke(window, "ChangeFolderViewMode", FolderViewMode.FolderTabs)!);
            Assert.IsTrue(window.IsFolderTabMode);
            Assert.HasCount(1, window.FolderTabs);
            Assert.HasCount(1, window.OpenDocuments);
            Assert.AreEqual(fixture.Second, window.ActiveDocument!.FullPath);

            var alpha = window.FolderTabs[0];
            Invoke(window, "OpenFile", first.FullPath);
            Assert.IsTrue(window.CanGoBack);
            Invoke(window, "NavigateHistory", -1);
            Assert.AreEqual(fixture.Second, window.ActiveDocument!.FullPath);
            Assert.IsTrue(window.CanGoForward);
            Invoke(window, "NavigateHistory", 1);
            Assert.AreEqual(first.FullPath, window.ActiveDocument!.FullPath);
            Invoke(window, "ToggleSearch", false);
            window.SearchQuery = "nestedneedle";
            await (Task)Invoke(window, "RunSearchAsync", window.SearchQuery)!;
            Assert.HasCount(1, window.SearchGroups);
            Assert.AreEqual(fixture.Nested, window.SearchGroups[0].FilePath);
            var hitButton = new Button { DataContext = window.SearchGroups[0].Hits[0] };
            Invoke(window, "SearchHit_Click", hitButton, new RoutedEventArgs());
            Assert.AreEqual(fixture.Nested, window.ActiveDocument!.FullPath);
            Assert.HasCount(1, window.OpenDocuments);
            Invoke(window, "NavigateHistory", -1);
            Assert.AreEqual(first.FullPath, window.ActiveDocument!.FullPath);

            Invoke(window, "AddFolderTab", fixture.Beta);
            Assert.AreEqual("", window.SearchQuery);
            Assert.IsFalse(window.IsSearchVisible);
            window.SearchQuery = "nestedneedle";
            await (Task)Invoke(window, "RunSearchAsync", window.SearchQuery)!;
            Assert.HasCount(0, window.SearchGroups);
            var pendingSearch = (Task)Invoke(window, "RunSearchAsync", "nestedneedle")!;
            Invoke(window, "AddFolderTab", fixture.Gamma);
            await pendingSearch;
            Assert.AreEqual("", window.SearchQuery);
            Assert.HasCount(0, window.SearchGroups, "A completed search from another folder must not replace this tab's results.");
            Assert.HasCount(3, window.FolderTabs);
            Invoke(window, "OpenFile", fixture.GammaSecond);
            var gamma = window.FolderTabs[2];
            Invoke(window, "ActivateFolderTab", alpha, true);
            Assert.AreEqual(first.FullPath, window.ActiveDocument!.FullPath);
            Assert.AreEqual("nestedneedle", window.SearchQuery);
            Assert.IsTrue(window.IsSearchVisible);
            await (Task)Invoke(window, "RunSearchAsync", window.SearchQuery)!;
            Assert.HasCount(1, window.SearchGroups);

            Invoke(window, "ActivateFolderTab", gamma, true);
            Assert.AreEqual(fixture.GammaSecond, window.ActiveDocument!.FullPath);
            Invoke(window, "SaveSession");
            window.Close();
            var restored = await fixture.OpenAsync(null);
            Assert.HasCount(3, restored.FolderTabs);
            Assert.AreEqual(fixture.GammaSecond, restored.ActiveDocument!.FullPath);
            Assert.IsTrue(restored.FolderTabs[2].IsActive);
            Assert.AreEqual("nestedneedle", restored.FolderTabs[0].State.SearchQuery);

            Assert.IsTrue((bool)Invoke(restored, "ChangeFolderViewMode", FolderViewMode.DocumentTabs)!);
            Assert.IsFalse(restored.IsFolderTabMode);
            Assert.HasCount(0, restored.FolderTabs);
            Assert.HasCount(1, restored.OpenDocuments);
            Assert.AreEqual(fixture.GammaSecond, restored.ActiveDocument!.FullPath);
            Assert.AreEqual(fixture.Gamma, restored.RootItems[0].FullPath);
            Invoke(restored, "ChangeFolderViewMode", FolderViewMode.FolderTabs);
            Invoke(restored, "CloseFolderTab", restored.FolderTabs[0]);
            Assert.HasCount(0, restored.FolderTabs);
            // With no folder tab left, the welcome page shows.
            Assert.IsTrue(restored.ActiveDocument is { IsSample: true });
            Assert.AreEqual(Visibility.Visible, restored.PreviewVisibility);
            restored.Close();
            var empty = await fixture.OpenAsync(null, expectDocument: false);
            Assert.HasCount(0, empty.FolderTabs);
            Assert.IsTrue(empty.ActiveDocument is { IsSample: true });
            Assert.AreEqual(Visibility.Visible, empty.PreviewVisibility);
        });
    }

    [TestMethod]
    public void CancelSaveAndDiscardProtectEditsDuringNavigationAndModeChanges()
    {
        RunOnDispatcher(async fixture =>
        {
            var window = await fixture.OpenAsync(fixture.Alpha);
            Invoke(window, "ChangeFolderViewMode", FolderViewMode.FolderTabs);
            var firstTab = window.FolderTabs[0];
            var document = window.ActiveDocument!;
            Invoke(window, "OpenEditor", document);
            document.EditableContent = "# Edited content";
            var index = firstTab.State.History.Index;
            using (ReplyToPrompt(window, "CancelButton")) Invoke(window, "OpenFile", fixture.Second);
            Assert.AreSame(document, window.ActiveDocument);
            Assert.IsTrue(document.IsDirty);
            Assert.AreEqual(index, firstTab.State.History.Index);
            using (ReplyToPrompt(window, "SaveButton")) Invoke(window, "OpenFile", fixture.Second);
            Assert.AreEqual("# Edited content", File.ReadAllText(document.FullPath));
            Assert.AreEqual(fixture.Second, window.ActiveDocument!.FullPath);

            var second = window.ActiveDocument!;
            Invoke(window, "OpenEditor", second);
            second.EditableContent = "# Discard me";
            Invoke(window, "AddFolderTab", fixture.Beta);
            using (ReplyToPrompt(window, "CancelButton"))
                Assert.IsFalse((bool)Invoke(window, "ChangeFolderViewMode", FolderViewMode.DocumentTabs)!);
            Assert.IsTrue(window.IsFolderTabMode);
            Assert.HasCount(2, window.FolderTabs);
            Assert.IsTrue(second.IsDirty);
            using (ReplyToPrompt(window, "DiscardButton"))
                Assert.IsTrue((bool)Invoke(window, "ChangeFolderViewMode", FolderViewMode.DocumentTabs)!);
            Assert.AreEqual("# Second", File.ReadAllText(fixture.Second));
            Assert.AreEqual(Path.Combine(fixture.Beta, "README.md"), window.ActiveDocument!.FullPath);
        });
    }

    private static object? Invoke(MainWindow window, string name, params object[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);

    private static IDisposable ReplyToPrompt(MainWindow owner, string buttonName)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) =>
        {
            if (owner.OwnedWindows.OfType<UnsavedChangesDialog>().FirstOrDefault() is not { } dialog) return;
            timer.Stop();
            if (buttonName == "CancelButton") dialog.Close();
            else ((Button)dialog.FindName(buttonName)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        timer.Start();
        return new StopTimer(timer);
    }

    private sealed class StopTimer(DispatcherTimer timer) : IDisposable
    {
        public void Dispose() => timer.Stop();
    }

    private static void RunOnDispatcher(Func<Fixture, Task> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    using (var fixture = new Fixture()) await test(fixture);
                    completion.SetResult();
                }
                catch (Exception ex) { completion.SetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        completion.Task.WaitAsync(TimeSpan.FromSeconds(45)).GetAwaiter().GetResult();
        thread.Join(TimeSpan.FromSeconds(5));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "MarkdownReader-tests-" + Guid.NewGuid());
        private readonly List<MainWindow> _windows = [];
        public string Alpha => Path.Combine(_root, "alpha");
        public string Beta => Path.Combine(_root, "beta");
        public string Gamma => Path.Combine(_root, "gamma");
        public string GammaSecond => Path.Combine(Gamma, "second.md");
        public string Second => Path.Combine(Alpha, "second.md");
        public string Nested => Path.Combine(Alpha, "nested", "third.md");
        public Fixture()
        {
            Directory.CreateDirectory(Path.Combine(Alpha, "nested"));
            Directory.CreateDirectory(Beta);
            File.WriteAllText(Path.Combine(Alpha, "README.md"), "# First");
            File.WriteAllText(Second, "# Second");
            File.WriteAllText(Nested, "# nestedneedle");
            File.WriteAllText(Path.Combine(Beta, "README.md"), "# Beta");
            Directory.CreateDirectory(Gamma);
            File.WriteAllText(Path.Combine(Gamma, "README.md"), "# Gamma");
            File.WriteAllText(GammaSecond, "# Gamma second");
        }

        public async Task<MainWindow> OpenAsync(string? path, bool expectDocument = true)
        {
            var settings = AppSettings.Load(Path.Combine(_root, "settings.json"));
            var window = new MainWindow(path, settings) { ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            _windows.Add(window);
            window.Show();
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while ((expectDocument ? window.ActiveDocument is null : !window.IsLoaded) && DateTime.UtcNow < deadline)
                await Task.Delay(30);
            if (expectDocument) Assert.IsNotNull(window.ActiveDocument, "Reader did not finish loading.");
            else await Task.Delay(300);
            return window;
        }

        public void Dispose()
        {
            foreach (var window in _windows.Where(window => window.IsLoaded))
            {
                foreach (var document in window.OpenDocuments.Concat(window.FolderTabs.SelectMany(tab => tab.Documents)))
                    document.DiscardEdit();
                window.Close();
            }
            Directory.Delete(_root, recursive: true);
        }
    }
}
