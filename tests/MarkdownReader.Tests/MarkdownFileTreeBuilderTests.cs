using System.IO;

namespace MarkdownReader.Tests;

[TestClass]
public sealed class MarkdownFileTreeBuilderTests
{
    private string _rootPath = "";

    [TestInitialize]
    public void SetUp()
    {
        _rootPath = Path.Combine(Path.GetTempPath(), "MarkdownReaderTreeTests", Guid.NewGuid().ToString("N"));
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
    public void InitialFilePrefersReadmeThenGettingStartedBeforeAlphabeticalFiles()
    {
        var alphabetical = Path.Combine(_rootPath, "aaa.md");
        var gettingStarted = Path.Combine(_rootPath, "GETTING-STARTED.md");
        var readme = Path.Combine(_rootPath, "readme.HTML");

        Assert.AreEqual(readme, MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, [alphabetical, gettingStarted, readme]));
        Assert.AreEqual(gettingStarted, MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, [alphabetical, gettingStarted]));
        Assert.AreEqual(alphabetical, MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, [Path.Combine(_rootPath, "zzz.md"), alphabetical]));
    }

    [TestMethod]
    public void InitialFilePrefersMarkdownThenTextThenHtmlForMatchingNames()
    {
        foreach (var name in new[] { "README", "GETTING-STARTED", "notes" })
        {
            var md = Path.Combine(_rootPath, name + ".MD");
            var txt = Path.Combine(_rootPath, name + ".txt");
            var html = Path.Combine(_rootPath, name + ".html");
            Assert.AreEqual(md, MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, [html, txt, md]));
            Assert.AreEqual(txt, MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, [html, txt]));
            Assert.AreEqual(html, MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, [html]));
        }
    }

    [TestMethod]
    public void InitialFileIgnoresNestedAndUnsupportedFilesAndSupportsExtensionAliases()
    {
        var rootFile = Path.Combine(_rootPath, "notes.markdown");
        var nestedReadme = Path.Combine(_rootPath, "nested", "README.md");
        var unsupportedReadme = Path.Combine(_rootPath, "README.pdf");
        Assert.AreEqual(rootFile, MarkdownFileTreeBuilder.SelectInitialFile(_rootPath,
            [nestedReadme, unsupportedReadme, Path.Combine(_rootPath, "notes.text"), Path.Combine(_rootPath, "notes.htm"), rootFile]));
        Assert.IsNull(MarkdownFileTreeBuilder.SelectInitialFile(_rootPath, [nestedReadme, unsupportedReadme]));
    }

    [TestMethod]
    public void BuildIncludesOnlyFoldersWithSupportedDescendants()
    {
        var keepPath = Path.Combine(_rootPath, "Keep", "Nested");
        var emptyPath = Path.Combine(_rootPath, "Empty");
        Directory.CreateDirectory(keepPath);
        Directory.CreateDirectory(emptyPath);

        File.WriteAllText(Path.Combine(keepPath, "Plan.md"), "# Plan");
        File.WriteAllText(Path.Combine(keepPath, "Notes.txt"), "Notes");
        File.WriteAllText(Path.Combine(keepPath, "Index.html"), "<h1>Plan</h1>");
        File.WriteAllText(Path.Combine(emptyPath, "ignored.bin"), "Not supported");

        var files = MarkdownSearch.EnumerateSupportedFiles(_rootPath).ToList();
        var tree = MarkdownFileTreeBuilder.Build(_rootPath, files);
        var names = FlattenNames(tree).ToList();

        CollectionAssert.Contains(names, "Keep");
        CollectionAssert.Contains(names, "Nested");
        CollectionAssert.Contains(names, "Plan.md");
        CollectionAssert.Contains(names, "Notes.txt");
        CollectionAssert.Contains(names, "Index.html");
        CollectionAssert.DoesNotContain(names, "Empty");
        CollectionAssert.DoesNotContain(names, "ignored.bin");
    }

    [TestMethod]
    public void BuildReturnsEmptyRootWhenNoSupportedFilesExist()
    {
        Directory.CreateDirectory(Path.Combine(_rootPath, "Empty"));
        File.WriteAllText(Path.Combine(_rootPath, "Empty", "notes.bin"), "Not supported");

        var files = MarkdownSearch.EnumerateSupportedFiles(_rootPath).ToList();
        var tree = MarkdownFileTreeBuilder.Build(_rootPath, files);

        Assert.HasCount(0, tree.Children);
    }

    [TestMethod]
    public void ExclusionsPruneNestedFilesAndEmptyParentsButKeepOtherDescendants()
    {
        var relativeFiles = new[]
        {
            "OnlyExcluded/Bin/deep/generated.txt",
            "OnlyExcluded/obj/generated.html",
            "Keep/bin/generated.md",
            "Keep/notes.md",
            "binary/readme.txt",
            "objects/index.htm"
        };
        foreach (var relative in relativeFiles)
        {
            var path = Path.Combine(_rootPath, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "document");
        }

        var files = MarkdownSearch.EnumerateSupportedFiles(_rootPath, excludedFolders: ["bin", "OBJ"]);
        var tree = MarkdownFileTreeBuilder.Build(_rootPath, files);
        CollectionAssert.AreEquivalent(
            new[] { "Keep", "notes.md", "binary", "readme.txt", "objects", "index.htm" },
            FlattenNames(tree).ToArray());

        var restoredTree = MarkdownFileTreeBuilder.Build(_rootPath, MarkdownSearch.EnumerateSupportedFiles(_rootPath));
        CollectionAssert.Contains(FlattenNames(restoredTree).ToList(), "OnlyExcluded");
    }

    [TestMethod]
    public void ExcludingAllSupportedDescendantsProducesEmptyTree()
    {
        var excludedPath = Path.Combine(_rootPath, "Parent", "obj");
        Directory.CreateDirectory(excludedPath);
        File.WriteAllText(Path.Combine(excludedPath, "generated.markdown"), "document");

        var files = MarkdownSearch.EnumerateSupportedFiles(_rootPath, excludedFolders: ["obj"]);
        var tree = MarkdownFileTreeBuilder.Build(_rootPath, files);
        Assert.HasCount(0, tree.Children);
    }

    private static IEnumerable<string> FlattenNames(FileSystemItem item)
    {
        foreach (var child in item.Children)
        {
            yield return child.Name;

            foreach (var descendant in FlattenNames(child))
            {
                yield return descendant;
            }
        }
    }
}
