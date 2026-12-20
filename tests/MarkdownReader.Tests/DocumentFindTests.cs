namespace MarkdownReader.Tests;

[TestClass]
public sealed class DocumentFindTests
{
    [TestMethod]
    public void FindAllIgnoresCaseUnlessAsked()
    {
        const string text = "Needle, needle, NEEDLE";

        CollectionAssert.AreEqual(
            new[] { new TextMatch(0, 6), new TextMatch(8, 6), new TextMatch(16, 6) },
            DocumentFind.FindAll(text, "needle", matchCase: false, wholeWord: false).ToArray());
        CollectionAssert.AreEqual(
            new[] { new TextMatch(8, 6) },
            DocumentFind.FindAll(text, "needle", matchCase: true, wholeWord: false).ToArray());
    }

    [TestMethod]
    public void WholeWordSkipsMatchesInsideWords()
    {
        var matches = DocumentFind.FindAll("cat concat cat_x cat.", "cat", matchCase: false, wholeWord: true);

        CollectionAssert.AreEqual(new[] { 0, 17 }, matches.Select(match => match.Start).ToArray());
    }

    [TestMethod]
    public void QueryIsLiteralTextNotAPattern()
    {
        var matches = DocumentFind.FindAll("a.b axb [link](url) **x**", "[link](url)", false, false);
        Assert.HasCount(1, matches);
        Assert.AreEqual(8, matches[0].Start);

        Assert.HasCount(1, DocumentFind.FindAll("a.b axb", "a.b", false, false));
        Assert.HasCount(4, DocumentFind.FindAll("**x** and **y**", "**", false, false));
    }

    [TestMethod]
    public void EmptyQueryOrTextFindsNothing()
    {
        Assert.IsEmpty(DocumentFind.FindAll("text", "", false, false));
        Assert.IsEmpty(DocumentFind.FindAll("", "text", false, false));
        Assert.IsNull(DocumentFind.BuildPattern("", false, false));
    }

    [TestMethod]
    public void IndexAtOrAfterPicksTheNextMatchAndWraps()
    {
        TextMatch[] matches = [new(2, 1), new(10, 1), new(20, 1)];

        Assert.AreEqual(0, DocumentFind.IndexAtOrAfter(matches, 0));
        Assert.AreEqual(1, DocumentFind.IndexAtOrAfter(matches, 10));
        Assert.AreEqual(2, DocumentFind.IndexAtOrAfter(matches, 11));
        Assert.AreEqual(0, DocumentFind.IndexAtOrAfter(matches, 21));
        Assert.AreEqual(-1, DocumentFind.IndexAtOrAfter([], 0));
    }

    [TestMethod]
    public void StatusShowsPositionOrNoResults()
    {
        Assert.AreEqual("", DocumentFind.FormatStatus("", 0, -1));
        Assert.AreEqual("No results", DocumentFind.FormatStatus("x", 0, -1));
        Assert.AreEqual("3 of 12", DocumentFind.FormatStatus("x", 12, 2));
    }
}
