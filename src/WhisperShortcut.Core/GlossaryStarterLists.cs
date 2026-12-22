namespace WhisperShortcut.Core;

/// <summary>A ready-made set of domain terms the user can add to the glossary in one click.</summary>
public sealed record GlossaryStarterList(string Id, string Name, IReadOnlyList<string> Terms);

/// <summary>What adding a starter list would do: the new glossary lines and where each term ended up.</summary>
public sealed record GlossaryStarterPlan(
    IReadOnlyList<string> Updated,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> AlreadyThere,
    IReadOnlyList<string> DidNotFit);

/// <summary>Starter glossaries for common professional domains, and the logic to merge one into a glossary.</summary>
public static class GlossaryStarterLists
{
    /// <summary>
    /// Same budget as the Mac's SystemPromptsStore.glossaryCharBudget. Whisper reads about 224 tokens;
    /// 1 200 characters is the Mac's conservative stand-in.
    /// </summary>
    public const int CharBudget = 1200;

    /// <summary>The built-in starter lists, in display order.</summary>
    public static readonly IReadOnlyList<GlossaryStarterList> All = new[]
    {
        new GlossaryStarterList("orthopaedics", "Orthopädie", new[]
        {
            "Gonarthrose", "Coxarthrose", "Spondylarthrose", "Osteochondrose", "Lumboischialgie",
            "Zervikobrachialgie", "Spondylolisthesis", "Bandscheibenprotrusion", "Impingement-Syndrom",
            "Rotatorenmanschette", "Supraspinatussehne", "Epicondylitis humeri radialis",
            "Chondromalazie", "Iliosakralgelenk", "Lasègue",
        }),
        new GlossaryStarterList("psychiatry", "Psychiatrie & Psychotherapie", new[]
        {
            "Anhedonie", "Antriebsminderung", "Affektverflachung", "Agoraphobie", "Dysthymie",
            "Hypomanie", "Derealisation", "Depersonalisation", "Suizidalität", "formalgedanklich",
            "Psychoedukation", "Escitalopram", "Venlafaxin", "Mirtazapin", "Quetiapin",
        }),
        new GlossaryStarterList("expertReports", "Gutachten", new[]
        {
            "Minderung der Erwerbsfähigkeit", "MdE", "Grad der Behinderung", "GdB",
            "Erwerbsminderungsrente", "Leistungsvermögen", "haftungsbegründende Kausalität",
            "Aggravation", "Beschwerdevalidierung", "Anknüpfungstatsachen", "Beweisfrage",
            "Berufsgenossenschaft", "Gliedertaxe", "Invaliditätsgrad", "Versorgungsmedizin-Verordnung",
        }),
    };

    /// <summary>
    /// Same budget arithmetic as the Mac's GlossaryStarterLists.plan: a term that does not fit is skipped;
    /// a shorter one later in the list may still fit.
    /// </summary>
    public static GlossaryStarterPlan Plan(IEnumerable<string> terms, IReadOnlyList<string?> glossaryLines, int budget = CharBudget)
    {
        var updated = glossaryLines.Select(l => l ?? "").ToList();
        while (updated.Count > 0 && string.IsNullOrWhiteSpace(updated[^1])) updated.RemoveAt(updated.Count - 1);

        var nonEmpty = updated.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var used = string.Join(", ", nonEmpty.Select(l => l.Trim())).Length;
        var known = new HashSet<string>(nonEmpty.Select(l => GlossaryPrompt.Fold(GlossaryPrompt.LineTermText(l))));

        var added = new List<string>();
        var already = new List<string>();
        var didNotFit = new List<string>();
        foreach (var term in terms)
        {
            var key = GlossaryPrompt.Fold(term);
            if (known.Contains(key)) { already.Add(term); continue; }
            if (used + term.Length + 2 > budget) { didNotFit.Add(term); continue; }
            updated.Add(term);
            known.Add(key);
            used = used == 0 ? term.Length : used + 2 + term.Length;
            added.Add(term);
        }
        return new GlossaryStarterPlan(updated, added, already, didNotFit);
    }

    /// <summary>One-line German summary of a <see cref="Plan"/> result.</summary>
    public static string StatusText(int added, int alreadyThere, int didNotFit)
    {
        if (added == 0 && didNotFit == 0) return "Alle Begriffe stehen schon im Glossar.";
        var parts = new List<string>();
        if (added > 0) parts.Add(added == 1 ? "1 Begriff hinzugefügt." : $"{added} Begriffe hinzugefügt.");
        if (alreadyThere > 0) parts.Add(alreadyThere == 1 ? "1 war schon da." : $"{alreadyThere} waren schon da.");
        if (didNotFit > 0)
            parts.Add(didNotFit == 1
                ? "1 passte nicht mehr, das Glossar ist voll."
                : $"{didNotFit} passten nicht mehr, das Glossar ist voll.");
        return string.Join(" ", parts);
    }
}
