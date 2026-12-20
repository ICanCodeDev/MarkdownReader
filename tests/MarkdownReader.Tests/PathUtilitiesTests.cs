using System.IO;

namespace MarkdownReader.Tests;

[TestClass]
public sealed class PathUtilitiesTests
{
    [TestMethod]
    public void SamePathReturnsFalseForEmptyPaths()
    {
        Assert.IsFalse(PathUtilities.SamePath("", @"C:\notes\Welcome.md"));
        Assert.IsFalse(PathUtilities.SamePath(@"C:\notes\Welcome.md", ""));
    }

    [TestMethod]
    public void ToMarkdownRelativePathUsesForwardSlashesInInlineCode()
    {
        Assert.AreEqual("`./docs/My Notes.md`",
            PathUtilities.ToMarkdownRelativePath(@"C:\notes\docs\My Notes.md", @"C:\notes"));
        Assert.AreEqual("`./Welcome.md`",
            PathUtilities.ToMarkdownRelativePath(@"C:\notes\Welcome.md", @"C:\notes\"));
    }

    [TestMethod]
    public void ToMarkdownRelativePathReturnsNullOutsideFolder()
    {
        Assert.IsNull(PathUtilities.ToMarkdownRelativePath(@"C:\other\Welcome.md", @"C:\notes"));
        Assert.IsNull(PathUtilities.ToMarkdownRelativePath(@"C:\notes-old\Welcome.md", @"C:\notes"));
        Assert.IsNull(PathUtilities.ToMarkdownRelativePath(@"C:\notes\Welcome.md", ""));
    }

    [TestMethod]
    public void ToMarkdownRelativePathFencesBackticks()
    {
        Assert.AreEqual("``./a`b.md``",
            PathUtilities.ToMarkdownRelativePath(@"C:\notes\a`b.md", @"C:\notes"));
        Assert.AreEqual("`` ./ab` ``",
            PathUtilities.ToMarkdownRelativePath(@"C:\notes\ab`", @"C:\notes"));
    }

    [TestMethod]
    public void MarkdownPathBaseIsTheGitRepositoryRoot()
    {
        var repo = CreateTempFolder();
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
            var open = Directory.CreateDirectory(Path.Combine(repo, "docs", "_plans")).FullName;

            Assert.IsTrue(PathUtilities.SamePath(repo, PathUtilities.MarkdownPathBase(open)));
            Assert.AreEqual("`./docs/_plans/somefile.md`", PathUtilities.ToMarkdownRelativePath(
                Path.Combine(open, "somefile.md"), PathUtilities.MarkdownPathBase(open)));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [TestMethod]
    public void MarkdownPathBaseAcceptsAGitFile()
    {
        var repo = CreateTempFolder();
        try
        {
            File.WriteAllText(Path.Combine(repo, ".git"), "gitdir: ../elsewhere");
            var open = Directory.CreateDirectory(Path.Combine(repo, "_plans")).FullName;

            Assert.IsTrue(PathUtilities.SamePath(repo, PathUtilities.MarkdownPathBase(open + Path.DirectorySeparatorChar)));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [TestMethod]
    public void MarkdownPathBaseOutsideGitIsTheOpenFolder()
    {
        var parent = CreateTempFolder();
        try
        {
            var open = Directory.CreateDirectory(Path.Combine(parent, "_plans")).FullName;

            // Skip if the temp folder itself happens to sit inside a Git repository.
            if (!PathUtilities.SamePath(PathUtilities.MarkdownPathBase(parent), parent))
            {
                Assert.Inconclusive("The temp folder is inside a Git repository.");
            }

            Assert.AreEqual("`./somefile.md`", PathUtilities.ToMarkdownRelativePath(
                Path.Combine(open, "somefile.md"), PathUtilities.MarkdownPathBase(open)));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    private static string CreateTempFolder() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "MarkdownReaderTests", Path.GetRandomFileName())).FullName;

    [TestMethod]
    public void SamePathComparesEquivalentPaths()
    {
        var path = Path.Combine(Path.GetTempPath(), "MarkdownReader", "note.md");
        var equivalent = Path.Combine(Path.GetTempPath(), "MarkdownReader", ".", "note.md");

        Assert.IsTrue(PathUtilities.SamePath(path, equivalent));
    }
}
