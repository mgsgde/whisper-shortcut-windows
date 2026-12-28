using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class GlossaryStarterListsTests
{
    private static GlossaryStarterList Ortho => GlossaryStarterLists.All.Single(l => l.Id == "orthopaedics");

    [Fact]
    public void EmptyGlossary_AddsEveryTermAsOwnLine()
    {
        var plan = GlossaryStarterLists.Plan(Ortho.Terms, new List<string?>());
        Assert.Equal(15, plan.Added.Count);
        Assert.Equal(Ortho.Terms, plan.Updated);
        Assert.Empty(plan.AlreadyThere);
        Assert.Empty(plan.DidNotFit);
    }

    [Fact]
    public void ExistingTerms_AreSkipped_CaseAndDiacriticsInsensitive_AndAnnotatedLines()
    {
        var lines = new List<string?> { "gonarthrose", "Lasegue", "Coxarthrose (not \"Coxarthrosis\")" };
        var plan = GlossaryStarterLists.Plan(Ortho.Terms, lines);
        Assert.Equal(new HashSet<string> { "Gonarthrose", "Coxarthrose", "Lasègue" }, plan.AlreadyThere.ToHashSet());
        Assert.Equal(12, plan.Added.Count);
        Assert.Equal(lines[0], plan.Updated[0]);
        Assert.Equal(lines[1], plan.Updated[1]);
        Assert.Equal(lines[2], plan.Updated[2]);
        Assert.Equal("Spondylarthrose", plan.Updated[3]);
    }

    [Fact]
    public void Budget_SkipsLongTerm_LaterShorterStillFits()
    {
        var plan = GlossaryStarterLists.Plan(new[] { "Versorgungsmedizin-Verordnung", "GdB" }, new List<string?> { "MdE" }, budget: 15);
        Assert.Equal(new[] { "Versorgungsmedizin-Verordnung" }, plan.DidNotFit);
        Assert.Equal(new[] { "GdB" }, plan.Added);
        Assert.Equal(new[] { "MdE", "GdB" }, plan.Updated);
    }

    [Fact]
    public void Budget_FullGlossary_AddsNothing()
    {
        var full = new string('a', GlossaryStarterLists.CharBudget);
        var plan = GlossaryStarterLists.Plan(Ortho.Terms, new List<string?> { full });
        Assert.Equal(15, plan.DidNotFit.Count);
        Assert.Empty(plan.Added);
        Assert.Equal(new[] { full }, plan.Updated);
    }

    [Fact]
    public void TrailingBlankLinesDropped_MiddleBlankLinesKept()
    {
        var plan = GlossaryStarterLists.Plan(new[] { "C" }, new List<string?> { "A", "", "B", "  ", "" });
        Assert.Equal(new[] { "A", "", "B", "C" }, plan.Updated);
    }

    [Fact]
    public void NullLines_AreTolerated()
    {
        var plan = GlossaryStarterLists.Plan(new[] { "C" }, new List<string?> { null, "A", null });
        Assert.Equal(new[] { "", "A", "C" }, plan.Updated);
        Assert.Equal(new[] { "C" }, plan.Added);
    }

    [Fact]
    public void DuplicateWithinInput_CountsAsAlreadyThere()
    {
        var plan = GlossaryStarterLists.Plan(new[] { "MdE", "mde" }, new List<string?>());
        Assert.Equal(new[] { "MdE" }, plan.Added);
        Assert.Equal(new[] { "mde" }, plan.AlreadyThere);
    }

    [Fact]
    public void AllListsTogether_FitAnEmptyGlossary()
    {
        var terms = GlossaryStarterLists.All.SelectMany(l => l.Terms).ToList();
        var plan = GlossaryStarterLists.Plan(terms, new List<string?>());
        Assert.Empty(plan.DidNotFit);
        Assert.Equal(terms.Count, plan.Added.Count);
    }

    [Fact]
    public void EveryTerm_IsValid()
    {
        Assert.Equal(3, GlossaryStarterLists.All.Count);
        Assert.Equal(3, GlossaryStarterLists.All.Select(l => l.Id).Distinct().Count());
        Assert.Equal(new[] { "Orthopädie", "Psychiatrie & Psychotherapie", "Gutachten" }, GlossaryStarterLists.All.Select(l => l.Name));
        foreach (var list in GlossaryStarterLists.All)
        {
            Assert.Equal(15, list.Terms.Count);
            foreach (var t in list.Terms)
            {
                Assert.True(t.Length <= GlossaryEdit.MaxTermLength, t);
                Assert.True(GlossaryPrompt.WithinWordCap(t), t);
                Assert.Equal(t.Trim(), t);
                Assert.True(t.IndexOfAny(new[] { '\r', '\n' }) < 0, t);
            }
        }
    }

    [Theory]
    [InlineData(0, 15, 0, "Alle Begriffe stehen schon im Glossar.")]
    [InlineData(13, 2, 0, "13 Begriffe hinzugefügt. 2 waren schon da.")]
    [InlineData(1, 1, 1, "1 Begriff hinzugefügt. 1 war schon da. 1 passte nicht mehr, das Glossar ist voll.")]
    [InlineData(0, 3, 12, "3 waren schon da. 12 passten nicht mehr, das Glossar ist voll.")]
    [InlineData(5, 0, 0, "5 Begriffe hinzugefügt.")]
    public void StatusText_Cases(int added, int already, int didNotFit, string expected) =>
        Assert.Equal(expected, GlossaryStarterLists.StatusText(added, already, didNotFit));
}
