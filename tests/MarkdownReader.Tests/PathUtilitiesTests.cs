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
    public void SamePathComparesEquivalentPaths()
    {
        var path = Path.Combine(Path.GetTempPath(), "MarkdownReader", "note.md");
        var equivalent = Path.Combine(Path.GetTempPath(), "MarkdownReader", ".", "note.md");

        Assert.IsTrue(PathUtilities.SamePath(path, equivalent));
    }
}
