namespace WhisperShortcut.Core;

/// <summary>Is a Dictate Prompt selection the previous answer being refined, and what kind of change is asked (Mac PromptFollowUp).</summary>
public static class PromptFollowUp
{
    public enum Kind { Style, Transform, Other }
    public static string Token(Kind k) => k switch { Kind.Style => "style", Kind.Transform => "transform", _ => "other" };

    public static readonly TimeSpan Window = TimeSpan.FromSeconds(300);
    public const double SimilarityThreshold = 0.6;

    private static readonly string[] TransformTerms =
    {
        "übersetz", "translate", "englisch", "english", "auf deutsch", "in german", "stichpunkt", "bullet", "aufzählung", "liste",
        "list|", "tabelle", "table", "zusammenfass", "summar", "json", "markdown",
    };

    private static readonly string[] StyleTerms =
    {
        "kürz", "kurz", "short", "knapp", "straff", "concise", "länger", "longer", "ausführlich", "locker", "lässig", "informell", "casual",
        "freundlich", "friendly", "förmlich", "formell", "formal", "professionell", "duz", "siez", "per du", "per sie", "anrede", "gruß", "grüß", "greet",
        "strich", "dash|", "emoji", "natürlich", "natural", "ton|", "tone", "floskel", "weniger", "ohne", "without", "less|",
        "nicht so", "klingt", "sound",
    };

    /// <summary>Lower-cased words, split on everything that is not a letter or digit.</summary>
    public static HashSet<string> Words(string text)
    {
        var words = new HashSet<string>();
        var current = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c)) current.Append(c);
            else if (current.Length > 0) { words.Add(current.ToString().ToLowerInvariant()); current.Clear(); }
        }
        if (current.Length > 0) words.Add(current.ToString().ToLowerInvariant());
        return words;
    }

    public static double Jaccard<T>(IReadOnlySet<T> a, IReadOnlySet<T> b)
    {
        int intersection = a.Count(b.Contains);
        int union = a.Count + b.Count - intersection;
        return (double)intersection / Math.Max(1, union);
    }

    public static bool IsFollowUp<T>(IReadOnlySet<T> selection, IReadOnlySet<T> previousResponse, TimeSpan gap) =>
        gap >= TimeSpan.Zero && gap < Window && selection.Count > 0 && Jaccard(selection, previousResponse) > SimilarityThreshold;

    /// <summary>Transform before style ("translate this shorter" is a request, not a style complaint).</summary>
    public static Kind Classify(string instruction)
    {
        var t = instruction.ToLowerInvariant();
        if (TransformTerms.Any(term => Matches(t, term))) return Kind.Transform;
        if (StyleTerms.Any(term => Matches(t, term))) return Kind.Style;
        return Kind.Other;
    }

    // A trailing "|" in the term lists marks a whole-word term.
    private static bool Matches(string text, string term) =>
        term.EndsWith('|') ? ContainsWholeWord(text, term[..^1]) : text.Contains(term, StringComparison.Ordinal);

    /// <summary>A hyphen is a boundary: "em-dash" matches "dash", "dashboard" does not.</summary>
    public static bool ContainsWholeWord(string text, string word)
    {
        int start = 0;
        while (start <= text.Length - word.Length)
        {
            int i = text.IndexOf(word, start, StringComparison.Ordinal);
            if (i < 0) return false;
            bool before = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
            bool after = i + word.Length >= text.Length || !char.IsLetterOrDigit(text[i + word.Length]);
            if (before && after) return true;
            start = i + 1;
        }
        return false;
    }
}
