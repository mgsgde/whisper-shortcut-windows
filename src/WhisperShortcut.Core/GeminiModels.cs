namespace WhisperShortcut.Core;

/// <summary>The models offered per mode, and the mapping of stored (possibly removed) ids onto them.</summary>
public static class GeminiModels
{
    /// <summary>Google's dedicated speech-to-text model (audio in, audioTranscription out).</summary>
    public const string Transcribe35 = "gemini-3.5-transcribe";

    /// <summary>Where stored Dictate selections of retired or prompt-only models land (Mac #608).</summary>
    public const string DictationMigrationTarget = "gemini-3.1-flash-lite";

    /// <summary>
    /// True when the request carries audio only, like the Mac's <c>honorsSystemPrompt == false</c>:
    /// neither the Diktieren system prompt nor the glossary reaches the model.
    /// </summary>
    public static bool IsAudioOnly(string? id) => string.Equals(id?.Trim(), Transcribe35, StringComparison.Ordinal);

    /// <summary>Models offered for Dictate, in display order.</summary>
    public static IReadOnlyList<ModelInfo> Transcription { get; } = new[]
    {
        new ModelInfo(Transcribe35, "Gemini 3.5 Transcribe", "Eigenes Spracherkennungsmodell • Schnell, erfindet bei Stille keinen Text • Ignoriert den Diktat-Prompt und das Glossar") { TranscriptionSpeed = 4 },
        new ModelInfo(DictationMigrationTarget, "Gemini 3.1 Flash-Lite", "Schnell und günstig, beachtet System-Prompt und Glossar") { TranscriptionSpeed = 5 },
        new ModelInfo("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite", "Neuer, etwas teurer") { TranscriptionSpeed = 6 },
    };

    /// <summary>Models offered for Dictate Prompt, in display order.</summary>
    public static IReadOnlyList<ModelInfo> Prompt { get; } = new[]
    {
        new ModelInfo("gemini-3.8-flash", "Gemini 3.8 Flash", "Schnell und gründlich, empfohlen") { PromptSpeed = 5 },
        new ModelInfo("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite", "Am schnellsten, für kurze Änderungen") { PromptSpeed = 1 },
        new ModelInfo("gemini-3.1-flash-lite", "Gemini 3.1 Flash-Lite", "Günstig, einfache Aufgaben") { PromptSpeed = 2 },
        new ModelInfo("gemini-4-hydrogen", "Gemini 4 Hydrogen", "Günstigstes Gemini 4 • Alltagsfragen und Agenten • Gratisstufe • Multimodal"),
        new ModelInfo("gemini-4-neon", "Gemini 4 Neon", "Stärkstes Gemini 4 für schwierige Rechercheaufgaben • Kostenpflichtig (keine Gratisstufe) • Multimodal"),
    };

    private static readonly HashSet<string> RejectsMinimalIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "gemini-4-hydrogen", "gemini-4-neon", "gemini-3.8-flash",
    };

    /// <summary>True when <paramref name="id"/> answers HTTP 400 to thinkingLevel "minimal" (the caller then sends "low").</summary>
    public static bool RejectsMinimalThinking(string? id)
    {
        var t = id?.Trim() ?? "";
        // The substring rules catch legacy and unknown ids still stored in old settings.json files.
        return RejectsMinimalIds.Contains(t)
            || t.Contains("gemini-3.7-flash", StringComparison.OrdinalIgnoreCase)
            || t.Contains("gemini-3.8-flash", StringComparison.OrdinalIgnoreCase)
            || t.Contains("-pro", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The thinkingLevel a model uses when the user keeps "default".</summary>
    public static string BuiltInThinking(string? id) => id switch
    {
        "gemini-4-neon" => "medium",
        "gemini-4-hydrogen" => "low",
        "gemini-3.8-flash" => "low",
        "gemini-3.1-flash-lite" or "gemini-3.5-flash-lite" => "minimal",
        _ => "low",
    };

    // Same migration as the Mac app: ids that no longer exist map to their successor.
    private static readonly Dictionary<string, string> Renamed = new(StringComparer.Ordinal)
    {
        // Argon was retired 2026-11-20 (dominated by Neon); stored ids forward to Neon.
        ["gemini-4-argon"] = "gemini-4-neon",
        ["gemini-3.7-flash"] = "gemini-3.8-flash",
        ["gemini-3.6-flash"] = "gemini-3.8-flash",
        ["gemini-3.5-flash"] = "gemini-3.8-flash",
        ["gemini-3-flash-preview"] = "gemini-3.8-flash",
        ["gemini-2.5-flash"] = "gemini-3.8-flash",
        ["gemini-2.0-flash"] = "gemini-3.1-flash-lite",
        ["gemini-2.5-flash-lite"] = "gemini-3.1-flash-lite",
        ["gemini-2.0-flash-lite"] = "gemini-3.1-flash-lite",
        ["gemini-3.1-flash-lite-preview"] = "gemini-3.1-flash-lite",
    };

    /// <summary>A valid Dictate model id: the id itself, its successor, or the default.</summary>
    public static string NormalizeTranscription(string? id) =>
        NormalizeDictation(id);

    /// <summary>A valid Dictate Prompt model id: the id itself, its successor, or the default.</summary>
    public static string NormalizePrompt(string? id) =>
        Normalize(id, Prompt, Settings.DefaultPromptModel);

    // Mac #608: a stored selection keeps a model that honours the dictation prompt; 3.5 Transcribe ignores it,
    // so it is only the default for new users. Known retired or prompt-only ids land on 3.1 Flash-Lite.
    private static string NormalizeDictation(string? id)
    {
        var t = id?.Trim();
        if (string.IsNullOrEmpty(t)) return Settings.DefaultTranscriptionModel;
        if (Transcription.Any(m => string.Equals(m.Id, t, StringComparison.Ordinal))) return t;
        var knownRetired = t == "gemini-3.8-flash" || t.Contains("-pro", StringComparison.Ordinal)
            || Renamed.ContainsKey(t) || Prompt.Any(m => m.Id == t);
        return knownRetired ? DictationMigrationTarget : Settings.DefaultTranscriptionModel;
    }

    private static string Normalize(string? id, IReadOnlyList<ModelInfo> list, string fallback)
    {
        var t = id?.Trim();
        if (string.IsNullOrEmpty(t)) return fallback;
        if (list.Any(m => string.Equals(m.Id, t, StringComparison.Ordinal))) return t;
        if (t.Contains("-pro", StringComparison.Ordinal)) return fallback;
        if (Renamed.TryGetValue(t, out var next) && list.Any(m => m.Id == next)) return next;
        return fallback;
    }
}
