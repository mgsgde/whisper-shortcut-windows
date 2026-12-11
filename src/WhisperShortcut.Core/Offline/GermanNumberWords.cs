using System.Globalization;
using System.Text;

namespace WhisperShortcut.Core;

/// <summary>
/// German cardinal number words (0–999) written as digits where the text marks them as a quantity.
/// Port of the Mac app's GermanNumberWords.swift (Mac #462).
///
/// Parakeet writes the same spoken number sometimes as digits, sometimes as a word ("Blutdruck 140
/// zu neunzig", "Einzel GdB Psyche zwanzig"). A report wants digits for measured values, but prose
/// keeps small numbers as words ("seit drei Tagen", "um zehn Uhr", "drei Punkte erreicht"). The rule
/// follows the usual German writing convention (DIN 5008): numbers with a unit of measure and
/// assessment values are digits, other numbers up to twelve stay words. A year (exactly four
/// digits, 1900–2099) and a capitalised noun after the number are prose too ("Seit 2020 zwei
/// Operationen", "Zimmer 12 drei Betten", "2023 zu vier Terminen"; Mac #525).
///
/// A number word becomes digits only when one of these holds:
/// <list type="bullet">
/// <item>a unit of measure follows ("fünfhundert Meter", "zehn mg", "neunzig Prozent", "zwanzig %").
/// "Grad" counts only with a capital G, the noun ("achtunddreißig Grad"); lower-case "grad" is colloquial
/// "gerade" ("die zwei grad besprochenen Punkte"). "Schläge" or "schläge" counts only above twelve
/// ("Puls sechzig Schläge"); "drei Schläge auf den Rücken" stays words. "°" and "%" still count;</item>
/// <item>a time unit follows and the number is above twelve ("dreizehn Uhr", "zwanzig Jahre"), so
/// "um zehn Uhr" and "seit drei Tagen" stay words;</item>
/// <item>it is the minutes after a digit hour: the previous word is "Uhr", the token before that is digits,
/// the number is 0–59, and no noun follows. "um vierzehn Uhr dreißig" becomes "um 14 Uhr 30" once "vierzehn"
/// is digits. "um zehn Uhr dreißig" stays words, because "zehn" is not above twelve;</item>
/// <item>it is a GdB value: right after "GdB", after "GdB von", or after "GdB" and one capitalised
/// word ("Einzel GdB Psyche zwanzig");</item>
/// <item>it stands on one side of "zu" and the other side is digits that are not a year, and no noun follows,
/// or both sides are number words and one of them is above nine ("140 zu neunzig", "hundertvierzig zu neunzig";
/// "eins zu eins" and "2023 zu vier Terminen" stay);</item>
/// <item>digits that are not a year stand right next to it, separated only by spaces or "/", and no noun
/// follows ("140 neunzig", "4/fünf"). "Seit 2020 zwei Operationen" and "Zimmer 12 drei Betten" stay words.</item>
/// </list>
/// "ein" / "eine" are articles and are never read as a number; "eins" only in one of the contexts
/// above. Pure and rule-based: no model, no setting.
/// </summary>
public static class GermanNumberWords
{
    private enum Kind { Word, Digits, Other }

    private readonly record struct Token(string Text, Kind Kind);

    /// <summary>
    /// <paramref name="text"/> with quantity number words as digits. Text without such a word comes back unchanged.
    /// </summary>
    public static string DigitizingQuantities(string text)
    {
        var tokens = Tokenize(text);
        if (!tokens.Exists(t => t.Kind == Kind.Word && Value(t.Text) != null)) return text;
        var changed = false;
        // A conversion can give a neighbour its digit context ("hundertvierzig zu neunzig"), so a
        // second pass picks that up. Every pass only turns words into digits, so it ends.
        for (var pass = 0; pass < 3; pass++)
        {
            var passChanged = false;
            for (var index = 0; index < tokens.Count; index++)
            {
                if (tokens[index].Kind != Kind.Word) continue;
                if (Value(tokens[index].Text) is not int number) continue;
                if (!ShouldConvert(index, number, tokens)) continue;
                tokens[index] = new Token(number.ToString(CultureInfo.InvariantCulture), Kind.Digits);
                passChanged = true;
            }
            if (!passChanged) break;
            changed = true;
        }
        if (!changed) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var token in tokens) sb.Append(token.Text);
        return sb.ToString();
    }

    /// <summary>
    /// The value of one German cardinal word from 0 to 999, or null. Case-insensitive, "ß" or "ss",
    /// "ü" or "ue", "ö" or "oe" ("zwölf" / "zwoelf"). "ein" alone is null (an article); inside a compound it counts ("einundzwanzig").
    /// </summary>
    public static int? Value(string word)
    {
        var folded = word.ToLowerInvariant().Replace("ue", "ü").Replace("oe", "ö").Replace("ß", "ss");
        if (folded == "null") return 0;
        return BelowThousand(folded);
    }

    /// <summary>Measured quantities: always digits.</summary>
    private static readonly HashSet<string> MeasureUnits = new(StringComparer.Ordinal)
    {
        "meter", "metern", "m", "km", "kilometer", "kilometern", "cm", "zentimeter", "mm", "millimeter",
        "mg", "milligramm", "µg", "mikrogramm", "gramm", "kg", "kilo", "kilogramm", "ml", "milliliter",
        "liter", "prozent", "mmhg", "mmol", "ie", "euro",
    };

    /// <summary>Time units: digits only above twelve.</summary>
    private static readonly HashSet<string> TimeUnits = new(StringComparer.Ordinal)
    {
        "uhr", "sekunde", "sekunden", "minute", "minuten", "stunde", "stunden", "tag", "tage", "tagen",
        "woche", "wochen", "monat", "monate", "monaten", "jahr", "jahre", "jahren", "jahres",
        "lebensjahr", "lebensjahre", "lebensjahren",
    };

    private static readonly HashSet<string> EllipsisWords = new(StringComparer.Ordinal)
    {
        "pünktchen", "puenktchen", "punktchen",
    };

    private static bool ShouldConvert(int index, int number, List<Token> tokens)
    {
        string Lower(int i) => tokens[i].Text.ToLowerInvariant();
        var next = Neighbor(index, 1, tokens);
        var previous = Neighbor(index, -1, tokens);

        // "drei Pünktchen" is the spoken ellipsis; only "Only when spoken" turns it into "…" first.
        if (next is int ellipsis && EllipsisWords.Contains(Lower(ellipsis))) return false;

        if (next is int unit && tokens[unit].Kind == Kind.Word)
        {
            var name = Lower(unit);
            var nextText = tokens[unit].Text;
            if (MeasureUnits.Contains(name)) return true;
            if (TimeUnits.Contains(name) && number > 12) return true;
            // "Grad" is the noun (capital G); lower-case "grad" is "gerade". "Schläge" above twelve is a pulse.
            if (nextText == "Grad") return true;
            if (number > 12 && nextText is "Schläge" or "schläge") return true;
        }
        if (index + 1 < tokens.Count && tokens[index + 1].Kind == Kind.Other)
        {
            var rest = tokens[index + 1].Text.TrimStart(' ', '\t');
            if (rest.Length > 0 && (rest[0] == '%' || rest[0] == '°')) return true;
        }

        // Minutes once the hour is digits ("vierzehn Uhr" became "14 Uhr" earlier in this pass).
        if (previous is int uhr && Lower(uhr) == "uhr"
            && Neighbor(uhr, -1, tokens) is int hour && tokens[hour].Kind == Kind.Digits
            && number is >= 0 and <= 59
            && !FollowedByNoun(index, tokens))
            return true;

        if (previous is int prev)
        {
            if (Lower(prev) == "gdb") return true;
            if (tokens[prev].Kind == Kind.Word && Value(tokens[prev].Text) == null
                && (Lower(prev) == "von" || (tokens[prev].Text.Length > 0 && char.IsUpper(tokens[prev].Text[0])))
                && Neighbor(prev, -1, tokens) is int before
                && Lower(before) == "gdb")
                return true;
        }

        // "140 zu neunzig", "hundertvierzig zu neunzig".
        foreach (var (link, step) in new[] { (next, 1), (previous, -1) })
        {
            if (link is not int linkIndex || Lower(linkIndex) != "zu") continue;
            if (Neighbor(linkIndex, step, tokens) is not int other) continue;
            // A year, or a noun after the number ("2023 zu vier Terminen"), is a sentence, not a ratio.
            if (tokens[other].Kind == Kind.Digits)
            {
                if (!IsYear(tokens[other]) && !FollowedByNoun(index, tokens)) return true;
            }
            else if (tokens[other].Kind == Kind.Word && Value(tokens[other].Text) is int otherValue
                && Math.Max(number, otherValue) >= 10)
                return true;
        }

        foreach (var step in new[] { 1, -1 })
        {
            // Digits right next to it, unless that neighbour is a year or a noun follows.
            if (Neighbor(index, step, tokens, slash: true) is int other && tokens[other].Kind == Kind.Digits
                && !IsYear(tokens[other]) && !FollowedByNoun(index, tokens))
                return true;
        }
        return false;
    }

    /// <summary>A four-digit year, 1900–2099. "2,5" and "12" are not years.</summary>
    private static bool IsYear(Token token) =>
        token.Kind == Kind.Digits && token.Text.Length == 4 && token.Text.All(char.IsAsciiDigit)
        && int.Parse(token.Text, CultureInfo.InvariantCulture) is >= 1900 and <= 2099;

    /// <summary>
    /// The next word is a capitalised noun ("Operationen", "Betten"), so the number is a count in a sentence.
    /// A word in the measure or time units, or "GdB", is not a noun.
    /// </summary>
    private static bool FollowedByNoun(int index, List<Token> tokens)
    {
        if (Neighbor(index, 1, tokens) is not int next || tokens[next].Kind != Kind.Word) return false;
        var text = tokens[next].Text;
        if (!char.IsUpper(text[0]) || Value(text) != null) return false;
        var folded = text.ToLowerInvariant();
        if (MeasureUnits.Contains(folded) || TimeUnits.Contains(folded)) return false;
        return folded != "gdb";
    }

    /// <summary>
    /// The word or digit token next to <paramref name="index"/> in direction <paramref name="step"/>,
    /// when only spaces (or, with <paramref name="slash"/>, one "/") stand between them. A mark in between ends the context.
    /// </summary>
    private static int? Neighbor(int index, int step, List<Token> tokens, bool slash = false)
    {
        var gap = index + step;
        if ((uint)gap >= (uint)tokens.Count) return null;
        if (tokens[gap].Kind != Kind.Other) return gap;
        var gapText = tokens[gap].Text;
        var separator = gapText.Trim(' ', '\t');
        if (!(separator.Length == 0 || (slash && separator == "/")) || ContainsNewline(gapText)) return null;
        var target = gap + step;
        if ((uint)target >= (uint)tokens.Count || tokens[target].Kind == Kind.Other) return null;
        return target;
    }

    private static bool ContainsNewline(string text)
    {
        foreach (var ch in text)
            if (ch is '\n' or '\r' or '\u000B' or '\u000C' or '\u0085' or '\u2028' or '\u2029') return true;
        return false;
    }

    private static readonly Dictionary<string, int> Ones = new(StringComparer.Ordinal)
    {
        ["eins"] = 1, ["zwei"] = 2, ["drei"] = 3, ["vier"] = 4, ["fünf"] = 5, ["sechs"] = 6,
        ["sieben"] = 7, ["acht"] = 8, ["neun"] = 9,
    };

    /// <summary>The first part of a compound: "ein" counts here ("einundzwanzig", "einhundert").</summary>
    private static readonly Dictionary<string, int> CompoundOnes = new(StringComparer.Ordinal)
    {
        ["ein"] = 1, ["zwei"] = 2, ["drei"] = 3, ["vier"] = 4, ["fünf"] = 5, ["sechs"] = 6,
        ["sieben"] = 7, ["acht"] = 8, ["neun"] = 9,
    };

    private static readonly Dictionary<string, int> Teens = new(StringComparer.Ordinal)
    {
        ["zehn"] = 10, ["elf"] = 11, ["zwölf"] = 12, ["dreizehn"] = 13, ["vierzehn"] = 14,
        ["fünfzehn"] = 15, ["sechzehn"] = 16, ["siebzehn"] = 17, ["achtzehn"] = 18, ["neunzehn"] = 19,
    };

    private static readonly Dictionary<string, int> Tens = new(StringComparer.Ordinal)
    {
        ["zwanzig"] = 20, ["dreissig"] = 30, ["vierzig"] = 40, ["fünfzig"] = 50, ["sechzig"] = 60,
        ["siebzig"] = 70, ["achtzig"] = 80, ["neunzig"] = 90,
    };

    // ---- The spoken forms other rules match, generated from the tables above so there is one list ----

    /// <summary>The word and, when it has an umlaut, the way Parakeet writes it without ("fünf", "fuenf").</summary>
    private static IEnumerable<string> Spellings(string word)
    {
        yield return word;
        var plain = word.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue");
        if (plain != word) yield return plain;
    }

    /// <summary>"null", then 1 to 9 as "eins" and "ein" (for "ein Komma fünf"), each spelling, with its value.</summary>
    internal static readonly IReadOnlyList<(string Word, int Value)> SpokenDigits = BuildSpokenDigits();

    private static List<(string, int)> BuildSpokenDigits()
    {
        var digits = new List<(string, int)> { ("null", 0) };
        foreach (var (word, value) in Ones)
        {
            foreach (var spelling in Spellings(word)) digits.Add((spelling, value));
            if (value == 1) digits.Add((CompoundOnes.First(c => c.Value == 1).Key, 1));
        }
        return digits;
    }

    /// <summary>Regex alternation of <see cref="SpokenDigits"/>: "null|eins|ein|zwei|…|neun".</summary>
    internal static readonly string SpokenDigitAlternation = string.Join("|", SpokenDigits.Select(d => d.Word));

    /// <summary>Regex alternation of the words one to twelve ("eins|zwei|…|neun|zehn|elf|zwölf|zwoelf"): what "Punkt" followed by it is not a command.</summary>
    internal static readonly string OneToTwelveAlternation = string.Join("|",
        Ones.Keys.Concat(Teens.Where(t => t.Value <= 12).Select(t => t.Key)).SelectMany(Spellings));

    private static int? BelowThousand(string word)
    {
        var hundred = word.IndexOf("hundert", StringComparison.Ordinal);
        if (hundred < 0) return BelowHundred(word);
        var head = word.Substring(0, hundred);
        var tail = word.Substring(hundred + "hundert".Length);
        int hundreds;
        if (head.Length == 0) hundreds = 1;
        else if (CompoundOnes.TryGetValue(head, out var headValue)) hundreds = headValue;
        else return null;
        if (tail.StartsWith("und", StringComparison.Ordinal))
        {
            tail = tail.Substring(3);
            if (tail.Length == 0) return null;
        }
        if (tail.Length == 0) return hundreds * 100;
        if (BelowHundred(tail) is not int rest) return null;
        return hundreds * 100 + rest;
    }

    private static int? BelowHundred(string word)
    {
        if (Ones.TryGetValue(word, out var one)) return one;
        if (Teens.TryGetValue(word, out var teen)) return teen;
        if (Tens.TryGetValue(word, out var ten)) return ten;
        var link = word.IndexOf("und", StringComparison.Ordinal);
        if (link < 0) return null;
        if (!CompoundOnes.TryGetValue(word.Substring(0, link), out var ones)) return null;
        if (!Tens.TryGetValue(word.Substring(link + 3), out var tens)) return null;
        return ones + tens;
    }

    /// <summary>
    /// Letters, digit runs (with a "," or "." between digits, "2,5"), and everything else in between.
    /// Joining the tokens gives the text back unchanged.
    /// </summary>
    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var index = 0;
        while (index < text.Length)
        {
            var start = index;
            var character = text[index];
            Kind kind;
            if (char.IsLetter(character))
            {
                kind = Kind.Word;
                while (index < text.Length && char.IsLetter(text[index])) index++;
            }
            else if (char.IsNumber(character))
            {
                kind = Kind.Digits;
                while (index < text.Length)
                {
                    if (char.IsNumber(text[index])) index++;
                    else if ((text[index] == ',' || text[index] == '.')
                        && index + 1 < text.Length && char.IsNumber(text[index + 1]))
                        index++;
                    else break;
                }
            }
            else
            {
                kind = Kind.Other;
                while (index < text.Length && !char.IsLetter(text[index]) && !char.IsNumber(text[index]))
                    index++;
            }
            tokens.Add(new Token(text.Substring(start, index - start), kind));
        }
        return tokens;
    }
}
