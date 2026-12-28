namespace WhisperShortcut.Core;

/// <summary>
/// The glossary parsed once: the annotated entries, the sanitized terms and the lookups the transcript gates and
/// spelling fixes need. Built once per take (the glossary lines are the only input) instead of once per gate.
/// Immutable; a changed glossary is a new index (<see cref="GlossaryIndexCache"/>).
/// </summary>
public sealed class GlossaryIndex
{
    private readonly Dictionary<string, int> _termOfWord = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _termOfPhrase = new(StringComparer.Ordinal);
    private readonly int[] _wordCounts;

    public static GlossaryIndex Empty { get; } = new(Array.Empty<string>());

    /// <summary>Index of stored glossary lines (annotations, several terms per line).</summary>
    public GlossaryIndex(IReadOnlyList<string> lines) : this(GlossaryPrompt.Parse(lines)) { }

    /// <summary>Index of terms that are already sanitized (what the transcript gates take); no annotated entries.</summary>
    public static GlossaryIndex FromTerms(IReadOnlyList<string> terms) =>
        new(new GlossaryPrompt.Parsed(terms, Array.Empty<GlossaryPrompt.Correction>()));

    private GlossaryIndex(GlossaryPrompt.Parsed parsed)
    {
        Parsed = parsed;
        var terms = parsed.Terms;
        _wordCounts = new int[terms.Count];
        for (var t = 0; t < terms.Count; t++)
        {
            var words = TextCleanup.EchoWords(terms[t]).ToList();
            _wordCounts[t] = words.Count;
            // The first term wins when two fold alike.
            foreach (var w in words) _termOfWord.TryAdd(w, t);
            if (words.Count == 0) continue;
            _termOfPhrase.TryAdd(string.Join(' ', words), t);
            MaxPhraseWords = Math.Max(MaxPhraseWords, words.Count);
        }
        SpellingByKey = GlossaryPrompt.SpellingsByKey(terms);
    }

    public GlossaryPrompt.Parsed Parsed { get; }

    /// <summary>The sanitized reference terms (<see cref="GlossaryPrompt.EchoTerms"/>).</summary>
    public IReadOnlyList<string> Terms => Parsed.Terms;

    /// <summary>Longest term in words (0 when there are none).</summary>
    internal int MaxPhraseWords { get; }

    /// <summary>Single-word terms by transliteration key, for <see cref="GlossaryPrompt.ApplyTermSpellings(string, GlossaryIndex)"/>.</summary>
    internal IReadOnlyDictionary<string, string> SpellingByKey { get; }

    /// <summary>True when the folded word is a word of any term.</summary>
    internal bool HasWord(string foldedWord) => _termOfWord.ContainsKey(foldedWord);

    /// <summary>The first term the folded word belongs to.</summary>
    internal int? TermOfWord(string foldedWord) => _termOfWord.TryGetValue(foldedWord, out var i) ? i : null;

    internal bool TryTermOfPhrase(string foldedWords, out int term) => _termOfPhrase.TryGetValue(foldedWords, out term);

    internal int WordCountOfTerm(int term) => _wordCounts[term];
}

/// <summary>Hands out the <see cref="GlossaryIndex"/> of the current glossary list, rebuilding only when the list was swapped (Settings.Glossary is copy-on-write).</summary>
public sealed class GlossaryIndexCache
{
    private sealed record Entry(IReadOnlyList<string> Source, GlossaryIndex Index);
    private volatile Entry? _entry;

    /// <summary>The index for <paramref name="glossary"/>, built from a copy so a later edit of the list cannot change it.</summary>
    public GlossaryIndex For(IReadOnlyList<string> glossary)
    {
        var entry = _entry;
        if (entry != null && ReferenceEquals(entry.Source, glossary)) return entry.Index;
        var index = new GlossaryIndex(glossary.ToList());
        _entry = new Entry(glossary, index);
        return index;
    }
}

/// <summary>
/// The glossary fixes every transcript gets, as on the Mac: a glossary list tacked onto the end is cut off, a spelling the
/// user rejected (<c>Claude CLI (not "Cloud CLI")</c>) is corrected, and a name the model wrote the common way
/// ("Gödde" for "goedde") is set to the glossary spelling.
/// </summary>
public static class GlossaryBackstops
{
    /// <param name="echoStrip">False for a recognizer that was given no prompt to echo (Parakeet): only the spelling fixes run.</param>
    /// <param name="echoRemoved">Called when a glossary list tacked onto the end was cut off (Mac glossaryEchoRemoved).</param>
    public static string Apply(string raw, GlossaryIndex g, bool echoStrip, Action? echoRemoved = null)
    {
        var stripped = echoStrip ? TextCleanup.StripTrailingGlossaryEcho(raw, g) : raw;
        if (stripped != raw) echoRemoved?.Invoke();
        var corrected = GlossaryPrompt.CorrectRejectedSpellings(stripped, g);
        return GlossaryPrompt.ApplyTermSpellings(corrected, g);
    }
}
