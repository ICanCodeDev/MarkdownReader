using System.IO;

namespace MarkdownReader.Tests;

[TestClass]
public sealed class RecentItemsTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MarkdownReader-recent-" + Guid.NewGuid());
    private string Storage => Path.Combine(_root, "recent.json");

    [TestInitialize]
    public void Initialize() => Directory.CreateDirectory(_root);

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_root, recursive: true);

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    [TestMethod]
    public void KeepsTheLastSevenNewestFirstWithoutDuplicates()
    {
        var folders = Enumerable.Range(0, 9).Select(index => Folder($"folder{index}")).ToList();
        foreach (var folder in folders) new RecentItems(Storage).Add(folder);
        new RecentItems(Storage).Add(folders[5].ToUpperInvariant() + Path.DirectorySeparatorChar);

        CollectionAssert.AreEqual(
            new[] { "FOLDER5", "folder8", "folder7", "folder6", "folder4", "folder3", "folder2" },
            new RecentItems(Storage).RemoveMissing().Select(item => Path.GetFileName(item.Path)).ToArray());
    }

    [TestMethod]
    public void MissingItemsAreRemovedForGood()
    {
        var folder = Folder("kept");
        var gone = Folder("gone");
        var file = Path.Combine(_root, "note.md");
        File.WriteAllText(file, "# Note");
        var recent = new RecentItems(Storage);
        foreach (var path in new[] { folder, gone, file }) recent.Add(path);

        Directory.Delete(gone);
        var expected = new[] { new RecentItem(file, IsFolder: false), new RecentItem(folder, IsFolder: true) };
        CollectionAssert.AreEqual(expected, recent.RemoveMissing().ToArray());

        // It left the stored list too, so it does not return when the folder does.
        Directory.CreateDirectory(gone);
        CollectionAssert.AreEqual(expected, recent.RemoveMissing().ToArray());
    }

    [TestMethod]
    public void RemoveForgetsOneItem()
    {
        var first = Folder("first");
        var second = Folder("second");
        var recent = new RecentItems(Storage);
        recent.Add(first);
        recent.Add(second);

        recent.Remove(first.ToUpperInvariant());
        CollectionAssert.AreEqual(new[] { new RecentItem(second, IsFolder: true) }, recent.RemoveMissing().ToArray());
    }

    [TestMethod]
    public void AMissingOrDamagedListIsEmpty()
    {
        Assert.IsEmpty(new RecentItems(Storage).RemoveMissing());
        File.WriteAllText(Storage, "{ not json");
        Assert.IsEmpty(new RecentItems(Storage).RemoveMissing());
        File.WriteAllText(Storage, "[null, \"\"]");
        Assert.IsEmpty(new RecentItems(Storage).RemoveMissing());
    }

    [TestMethod]
    public void WelcomePageListsRecentItemsEncoded()
    {
        Assert.DoesNotContain("<h3>Recent</h3>", WelcomePage.Render(null, false, []));
        var html = WelcomePage.Render(null, false,
            [new RecentItem(@"C:\R&D\notes", IsFolder: true), new RecentItem(@"D:\", IsFolder: true)]);
        StringAssert.Contains(html, "<h3>Recent</h3>");
        StringAssert.Contains(html, """data-action="open-recent:0" title="C:\R&amp;D\notes">""");
        StringAssert.Contains(html, """<span class="label">D:\</span>""");
        StringAssert.Contains(html, """data-action="remove-recent:1" title="Remove from Recent" aria-label="Remove D:\ from Recent">""");
    }
}
