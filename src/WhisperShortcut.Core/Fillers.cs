using System.Text;
using System.Text.RegularExpressions;

namespace WhisperShortcut.Core;

/// <summary>The hesitation fillers ("Mm-hmm", "Ähm") and the one way they are removed from a transcript.</summary>
public static class Fillers
{
    // "hmm" is two or more m's; "hm" is the single one. Longer forms come first so a word boundary
    // still decides, and "ähm" is not eaten as "äh". Also what FillerOnlyInstruction judges a spoken instruction by (Mac #507).
    internal static readonly Regex Pattern = new(
        @"[ \t]*\b(?:mm-hmm|mmhmm|m-hm|mhm|hm{2,}|hm|ähm|äh|öhm|ehm)\b[,.;]?[ \t]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex FillerSpaceRun = new(@"[ \t]{2,}", RegexOptions.Compiled);

    /// <summary>
    /// Drops hesitation fillers ("Mm-hmm", "Ähm", …) as whole words, case-insensitive, plus one
    /// comma, period or semicolon glued on and the spaces around them. The word list is
    /// <see cref="Pattern"/>, the one list. "Um", "ah", "aha", "achso" and "oh" stay.
    /// A filler at the start, or right after ". ", "! ", "? " or a newline, uppercases the next
    /// letter ("Ähm, ich komme" becomes "Ich komme"). A piece of only fillers comes back "".
    /// Port of TextProcessingUtility.removingFillers (Mac #507). The one remover: dictation, the offline finisher
    /// and live pieces all come here, so a filler that opens a sentence capitalises the next word everywhere.
    /// </summary>
    public static string Remove(string text)
    {
        var matches = Pattern.Matches(text);
        if (matches.Count == 0) return text;

        var rebuilt = new StringBuilder();
        var cursor = 0;
        var capitalizeNext = false;
        foreach (Match match in matches)
        {
            if (cursor < match.Index)
            {
                var gap = text[cursor..match.Index];
                rebuilt.Append(capitalizeNext ? CapitalizingFirstLetter(gap) : gap);
                capitalizeNext = false;
            }
            // The match, including the spaces and one glued mark around the filler, becomes one space.
            rebuilt.Append(' ');
            if (FillerRemovalStartsSentence(text, match.Index, match.Index + match.Length))
                capitalizeNext = true;
            cursor = match.Index + match.Length;
        }
        if (cursor < text.Length)
        {
            var gap = text[cursor..];
            rebuilt.Append(capitalizeNext ? CapitalizingFirstLetter(gap) : gap);
        }
        return FillerSpaceRun.Replace(rebuilt.ToString(), " ").Trim(' ', '\t');
    }

    /// <summary>
    /// True when this filler match sits at the start of <paramref name="text"/> (whitespace aside)
    /// or right after ". ", "! ", "? " or a newline. The spaces the filler pattern consumes count as the gap.
    /// </summary>
    private static bool FillerRemovalStartsSentence(string text, int matchStart, int matchEnd)
    {
        var wordStart = matchStart;
        while (wordStart < matchEnd && (text[wordStart] == ' ' || text[wordStart] == '\t'))
            wordStart++;
        if (wordStart == 0) return true;

        var index = wordStart;
        var sawSpace = false;
        while (index > 0)
        {
            var character = text[index - 1];
            if (character is ' ' or '\t')
            {
                sawSpace = true;
                index--;
                continue;
            }
            break;
        }
        if (index == 0) return true;
        var boundary = text[index - 1];
        if (boundary is '\n' or '\r') return true;
        return sawSpace && boundary is '.' or '!' or '?';
    }

    /// <summary>
    /// Uppercases the first letter of <paramref name="gap"/> when a filler just before it opened a sentence.
    /// Leading whitespace, including newlines, stays. A gap that does not start with a letter
    /// (once that whitespace is skipped) is returned unchanged.
    /// </summary>
    private static string CapitalizingFirstLetter(string gap)
    {
        var index = 0;
        while (index < gap.Length && char.IsWhiteSpace(gap[index])) index++;
        if (index >= gap.Length || !char.IsLetter(gap[index])) return gap;
        return string.Concat(gap.AsSpan(0, index), gap[index].ToString().ToUpperInvariant(), gap.AsSpan(index + 1));
    }
}
