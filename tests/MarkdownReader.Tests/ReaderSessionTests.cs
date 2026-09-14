using System.IO;
using System.Text.Json;

namespace MarkdownReader.Tests;

[TestClass]
public sealed class ReaderSessionTests
{
    [TestMethod]
    public void NewNavigationAfterBackDropsForwardHistoryAndKeepsScrollPositions()
    {
        var history = new NavigationHistory();
        history.Visit(@"C:\notes\a.md");
        history.Entries[0].ScrollY = 500;
        history.Visit(@"C:\notes\b.md");
        history.Visit(@"C:\notes\c.md");
        Assert.IsTrue(history.CanGoBack);
        Assert.IsFalse(history.CanGoForward);
        history.Index = 1;
        Assert.IsTrue(history.CanGoForward);
        history.Visit(@"C:\notes\d.md");
        CollectionAssert.AreEqual(new[] { @"C:\notes\a.md", @"C:\notes\b.md", @"C:\notes\d.md" },
            history.Entries.Select(entry => entry.Path).ToArray());
        Assert.AreEqual(500d, history.Entries[0].ScrollY);
        Assert.IsFalse(history.CanGoForward);
    }

    [TestMethod]
    public void RevisitingCurrentDocumentDoesNotAddHistoryOrClearForwardEntries()
    {
        var history = new NavigationHistory();
        history.Visit(@"C:\notes\a.md");
        history.Visit(@"C:\notes\b.md");
        history.Index = 0;
        history.Visit(@"c:\NOTES\A.md");
        Assert.HasCount(2, history.Entries);
        Assert.AreEqual(0, history.Index);
        Assert.IsTrue(history.CanGoForward);
    }

    [TestMethod]
    public void HistorySkipsMissingFilesWithoutCommittingNavigation()
    {
        var history = new NavigationHistory();
        foreach (var name in new[] { "a", "missing", "c" }) history.Visit($@"C:\notes\{name}.md");
        Assert.AreEqual(0, history.FindAvailable(-1, path => !path.Contains("missing")));
        Assert.AreEqual(2, history.Index, "A failed or canceled open must leave history unchanged.");
        Assert.AreEqual(-1, history.FindAvailable(1, _ => true));
        Assert.AreEqual(-1, history.FindAvailable(-1, _ => false));
    }

    [TestMethod]
    public void SessionRoundTripKeepsDuplicateFoldersAndIndependentViews()
    {
        var first = new FolderTabState
        {
            RootPath = @"C:\notes", ActiveDocumentPath = @"C:\notes\a.md", SearchQuery = "alpha",
            IsSearchVisible = true, FolderWidth = 300, SearchWidth = 450, TreeScrollOffset = 55,
            ExpandedFolders = [@"C:\notes", @"C:\notes\nested"], HasTreeState = true,
            Documents = [new DocumentViewState { Path = @"C:\notes\a.md", ScrollY = 750, IsEditor = true,
                WordWrap = true, CaretIndex = 40, EditorScrollOffset = 30 }]
        };
        first.History.Visit(@"C:\notes\a.md");
        var settings = new AppSettings
        {
            FolderViewMode = FolderViewMode.FolderTabs,
            Session = new ReaderSession
            {
                Tabs = [first, new FolderTabState { RootPath = @"C:\notes", SearchQuery = "beta" }], ActiveTabIndex = 1
            }
        };
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        Assert.AreEqual(FolderViewMode.FolderTabs, restored.FolderViewMode);
        Assert.HasCount(2, restored.Session!.Tabs);
        Assert.AreEqual(1, restored.Session.ActiveTabIndex);
        Assert.AreEqual("alpha", restored.Session.Tabs[0].SearchQuery);
        Assert.AreEqual("beta", restored.Session.Tabs[1].SearchQuery);
        Assert.AreEqual(750d, restored.Session.Tabs[0].Documents[0].ScrollY);
        Assert.AreEqual(40, restored.Session.Tabs[0].Documents[0].CaretIndex);
        Assert.IsTrue(restored.Session.Tabs[0].Documents[0].WordWrap);
        Assert.AreEqual(0, restored.Session.Tabs[0].History.Index);
        CollectionAssert.AreEqual(first.ExpandedFolders, restored.Session.Tabs[0].ExpandedFolders);
    }

    [TestMethod]
    public void MissingFoldersAreSkippedWhilePreservingTheActiveDuplicateTab()
    {
        var root = Path.GetTempPath();
        var first = new FolderTabState { RootPath = root, SearchQuery = "first" };
        var active = new FolderTabState { RootPath = root, SearchQuery = "active" };
        var session = new ReaderSession
        {
            Tabs = [new FolderTabState { RootPath = Path.Combine(root, Guid.NewGuid().ToString()) }, first, active],
            ActiveTabIndex = 2
        };
        session.RemoveUnavailableFolders();
        Assert.HasCount(2, session.Tabs);
        Assert.AreSame(active, session.Tabs[session.ActiveTabIndex]);
    }

    [TestMethod]
    public void OlderSettingsKeepDocumentTabsAndAnEmptyFolderSessionRemainsEmpty()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("{}")!;
        Assert.AreEqual(FolderViewMode.DocumentTabs, settings.FolderViewMode);
        Assert.IsNull(settings.Session);
        var session = new ReaderSession();
        session.RemoveUnavailableFolders();
        Assert.HasCount(0, session.Tabs);
        Assert.AreEqual(0, session.ActiveTabIndex);
    }

    [TestMethod]
    public void FolderBoundaryRecognizesNestedFilesButNotSiblingPrefixesOrParentTraversal()
    {
        Assert.IsTrue(PathUtilities.IsWithinFolder(@"C:\notes\nested\a.md", @"C:\NOTES\"));
        Assert.IsFalse(PathUtilities.IsWithinFolder(@"C:\notes-other\a.md", @"C:\notes"));
        Assert.IsFalse(PathUtilities.IsWithinFolder(@"C:\notes\..\outside.md", @"C:\notes"));
        Assert.IsTrue(PathUtilities.IsWithinFolder(@"C:\notes\a.md", @"C:\"));
    }
}
