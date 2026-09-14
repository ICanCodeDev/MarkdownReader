using System.IO;

namespace MarkdownReader.Tests;

[TestClass]
public sealed class MarkdownSearchTests
{
    private string _rootPath = "";

    [TestInitialize]
    public void SetUp()
    {
        _rootPath = Path.Combine(Path.GetTempPath(), "MarkdownReaderTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootPath);
    }

    [TestCleanup]
    public void TearDown()
    {
        if (Directory.Exists(_rootPath))
        {
            Directory.Delete(_rootPath, recursive: true);
        }
    }

    [TestMethod]
    public void SearchDocumentUsesOnlySuppliedContentAndPreservesLineAndMatchIndices()
    {
        var filePath = Path.Combine(_rootPath, "current.md");
        File.WriteAllText(filePath, "stale disk content");
        File.WriteAllText(Path.Combine(_rootPath, "other.md"), "needle in another file");

        var groups = MarkdownSearch.SearchDocument(filePath, "needle and NEEDLE\r\n\r\nlast needle", "needle");

        Assert.HasCount(1, groups);
        Assert.AreEqual(filePath, groups[0].FilePath);
        CollectionAssert.AreEqual(new[] { 1, 3 }, groups[0].Hits.Select(hit => hit.LineNumber).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 2 }, groups[0].Hits.Select(hit => hit.MatchIndex).ToArray());
    }

    [TestMethod]
    public void SearchDocumentNeedsNoDirectoryAndHonorsQueryAndCancellation()
    {
        var missingPath = Path.Combine(_rootPath, "missing", "notes.html");
        Assert.HasCount(1, MarkdownSearch.SearchDocument(missingPath, "<p>needle</p>", "needle"));
        Assert.HasCount(0, MarkdownSearch.SearchDocument(missingPath, "needle", "n"));
        Assert.HasCount(0, MarkdownSearch.SearchDocument(missingPath, "needle", " "));
        Assert.HasCount(0, MarkdownSearch.SearchDocument(missingPath, "needle", "needle", new CancellationToken(true)));
    }

    [TestMethod]
    public void SearchReturnsGroupedHitsForSupportedFilesOnly()
    {
        var notesPath = Path.Combine(_rootPath, "Notes");
        Directory.CreateDirectory(notesPath);

        var readmePath = Path.Combine(_rootPath, "README.md");
        var todoPath = Path.Combine(notesPath, "Todo.markdown");
        var textPath = Path.Combine(notesPath, "Notes.txt");
        var htmlPath = Path.Combine(notesPath, "Index.html");
        var ignoredPath = Path.Combine(notesPath, "Ignore.bin");

        File.WriteAllText(readmePath, "# Markdown Guide\nA small markdown viewer.\nNo match here.");
        File.WriteAllText(todoPath, "Todo\nMARKDOWN item\nAnother markdown item");
        File.WriteAllText(textPath, "plain markdown note");
        File.WriteAllText(htmlPath, "<p>markdown in html</p>");
        File.WriteAllText(ignoredPath, "markdown should not be searched");

        var groups = MarkdownSearch.Search(_rootPath, "markdown", CancellationToken.None);

        Assert.HasCount(4, groups);
        Assert.IsTrue(groups.Any(group => group.FilePath == readmePath && group.Count == 2));
        Assert.IsTrue(groups.Any(group => group.FilePath == todoPath && group.Count == 2));
        Assert.IsTrue(groups.Any(group => group.FilePath == textPath && group.Count == 1));
        Assert.IsTrue(groups.Any(group => group.FilePath == htmlPath && group.Count == 1));
        Assert.IsFalse(groups.Any(group => group.FilePath == ignoredPath));
    }

    [TestMethod]
    public void SearchSkipsExcludedDirectoriesAtAnyDepthAndRestoresRemovedExclusions()
    {
        foreach (var relative in new[] { "README.md", "Bin/deep/notes.txt", "src/obj/index.html" })
        {
            var path = Path.Combine(_rootPath, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "needle");
        }

        var groups = MarkdownSearch.Search(_rootPath, "needle", CancellationToken.None, ["bin", "obj"]);
        Assert.HasCount(1, groups);
        Assert.AreEqual(Path.Combine(_rootPath, "README.md"), groups[0].FilePath);

        var restored = MarkdownSearch.Search(_rootPath, "needle", CancellationToken.None, []);
        Assert.HasCount(3, restored);

        var excludedRoot = MarkdownSearch.EnumerateSupportedFiles(Path.Combine(_rootPath, "Bin"), excludedFolders: ["bin"]);
        Assert.IsFalse(excludedRoot.Any());
    }

    [TestMethod]
    public void SearchReturnsNoResultsForCanceledSearchWithoutThrowing()
    {
        File.WriteAllText(Path.Combine(_rootPath, "README.md"), "# Markdown Guide");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var groups = MarkdownSearch.Search(_rootPath, "markdown", cancellation.Token);

        Assert.HasCount(0, groups);
    }

    [TestMethod]
    public void SearchRequiresAtLeastTwoCharacters()
    {
        File.WriteAllText(Path.Combine(_rootPath, "README.md"), "User one");

        var oneCharacterGroups = MarkdownSearch.Search(_rootPath, "U", CancellationToken.None);
        var twoCharacterGroups = MarkdownSearch.Search(_rootPath, "Us", CancellationToken.None);

        Assert.HasCount(0, oneCharacterGroups);
        Assert.HasCount(1, twoCharacterGroups);
        Assert.HasCount(1, twoCharacterGroups[0].Hits);
    }

    [TestMethod]
    public void SearchHitsTrackTheFirstMatchIndexForEachMatchingLine()
    {
        var path = Path.Combine(_rootPath, "README.md");
        File.WriteAllText(path, "term and TERM\nNo match\nthird term");

        var groups = MarkdownSearch.Search(_rootPath, "term", CancellationToken.None);

        Assert.HasCount(1, groups);
        Assert.HasCount(2, groups[0].Hits);
        Assert.AreEqual(0, groups[0].Hits[0].MatchIndex);
        Assert.AreEqual(2, groups[0].Hits[1].MatchIndex);
    }

    [TestMethod]
    public void EnumerateSupportedFilesIncludesNestedSupportedFiles()
    {
        var nestedPath = Path.Combine(_rootPath, "Journal", "2026");
        Directory.CreateDirectory(nestedPath);

        var welcomePath = Path.Combine(_rootPath, "Welcome.md");
        var journalPath = Path.Combine(nestedPath, "Day.markdown");
        var textPath = Path.Combine(nestedPath, "Day.txt");
        var htmlPath = Path.Combine(nestedPath, "Day.htm");
        var binaryPath = Path.Combine(nestedPath, "Day.bin");

        File.WriteAllText(welcomePath, "# Welcome");
        File.WriteAllText(journalPath, "# Journal");
        File.WriteAllText(textPath, "Text");
        File.WriteAllText(htmlPath, "<h1>HTML</h1>");
        File.WriteAllText(binaryPath, "Not supported");

        var files = MarkdownSearch.EnumerateSupportedFiles(_rootPath).ToList();

        CollectionAssert.Contains(files, welcomePath);
        CollectionAssert.Contains(files, journalPath);
        CollectionAssert.Contains(files, textPath);
        CollectionAssert.Contains(files, htmlPath);
        CollectionAssert.DoesNotContain(files, binaryPath);
    }
}
