using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class GlossaryIndexTests
{
    private static readonly string[] Lines = { "Claude CLI (not \"Cloud CLI\")", "goedde", "Joschka", "SumUp", "Sabaki, Dance" };

    // The three steps GlossaryBackstops.Apply replaced, written out with the list-based API.
    private static string Composed(string raw, IReadOnlyList<string> lines, bool echoStrip)
    {
        var stripped = echoStrip ? TextCleanup.StripTrailingGlossaryEcho(raw, GlossaryPrompt.EchoTerms(lines)) : raw;
        var corrected = GlossaryPrompt.CorrectRejectedSpellings(stripped, lines);
        return GlossaryPrompt.ApplyTermSpellings(corrected, GlossaryPrompt.EchoTerms(lines));
    }

    [Theory]
    [InlineData("Herr Gödde nutzt die Cloud CLI. Joschka SumUp", true)]
    [InlineData("Herr Gödde nutzt die Cloud CLI. Joschka SumUp", false)]
    [InlineData("Wir reden heute über den Plan und mehr. Sabaki Dance", true)]
    [InlineData("Nichts zu tun.", true)]
    [InlineData("", true)]
    public void Apply_DoesWhatTheListBasedStepsDo(string raw, bool echoStrip)
    {
        var expected = Composed(raw, Lines, echoStrip);
        Assert.Equal(expected, GlossaryBackstops.Apply(raw, new GlossaryIndex(Lines), echoStrip));
    }

    [Fact]
    public void Apply_StripsRespellsAndCorrects()
    {
        Assert.Equal("Herr Goedde nutzt die Claude CLI.",
            GlossaryBackstops.Apply("Herr Gödde nutzt die Cloud CLI. Joschka SumUp", new GlossaryIndex(Lines), echoStrip: true));
    }

    [Fact]
    public void Apply_WithoutEchoStrip_KeepsTheTrailingList()
    {
        var raw = "Wir reden heute über den Plan und mehr. Joschka SumUp";
        Assert.Equal(raw, GlossaryBackstops.Apply(raw, new GlossaryIndex(Lines), echoStrip: false));
    }

    [Fact]
    public void EmptyGlossary_ChangesNothing()
    {
        Assert.Equal("Herr Gödde.", GlossaryBackstops.Apply("Herr Gödde.", GlossaryIndex.Empty, echoStrip: true));
    }

    [Fact]
    public void Cache_RebuildsOnlyWhenTheListIsSwapped()
    {
        var cache = new GlossaryIndexCache();
        var first = new List<string> { "Joschka" };
        var a = cache.For(first);
        Assert.Same(a, cache.For(first));
        // Copy-on-write: a term added mid-run arrives as a new list and is seen by the next call.
        var second = new List<string>(first) { "goedde" };
        var b = cache.For(second);
        Assert.NotSame(a, b);
        Assert.Equal("Herr Goedde", GlossaryBackstops.Apply("Herr Gödde", b, echoStrip: true));
        Assert.Equal("Herr Gödde", GlossaryBackstops.Apply("Herr Gödde", a, echoStrip: true));
    }
}
