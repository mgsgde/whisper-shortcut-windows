using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using WhisperShortcut.Core.Mcp;

namespace WhisperShortcut.Core;

/// <summary>How urgent a finding is (Mac SettingsFindingPriority); blockers sort first.</summary>
public enum FindingPriority
{
    /// <summary>Something that keeps a feature from working well.</summary>
    Blocker,
    /// <summary>Worth doing.</summary>
    Recommended,
    /// <summary>Nice to have.</summary>
    Optional,
}

/// <summary>The fix of a finding: Type "set" (<see cref="SettingId"/> + <see cref="Value"/>) or "user_action" (<see cref="Where"/>).</summary>
public sealed record FindingFix(string Type, string? SettingId = null, JsonNode? Value = null, string? Where = null);

/// <summary>One thing /improve may raise. <see cref="Current"/> and <see cref="Recommended"/> are English labels (what a suppression compares).</summary>
public sealed record SettingsFinding(string Id, string Title, string Benefit, FindingPriority Priority,
    string Current, string Recommended, FindingFix Fix);

/// <summary>
/// The findings of /improve (port of the Mac's SettingsAdvisor and SystemPromptSectionGuide): a ranked, capped list of
/// settings and instructions worth raising, minus what the user declined.
/// </summary>
public static class SettingsAdvisor
{
    /// <summary>The most findings one review returns.</summary>
    public const int MaxFindings = 8;
    /// <summary>Id of the usage-data finding; only raised when the catalog has such a setting.</summary>
    public const string UsageDataId = "privacy.save_usage_data";
    /// <summary>Id of the finding about the custom dictation instructions.</summary>
    public const string DictationPromptId = "prompt.dictation";
    /// <summary>Id of the finding about the custom Dictate Prompt instructions.</summary>
    public const string DictatePromptPromptId = "prompt.dictate_prompt";

    private const string OnLabel = "On", OffLabel = "Off", UnknownLabel = "Unknown";
    private const string CleanedLabel = "Cleaned instructions";
    private const int PromptLengthLimit = 1200;

    /// <summary>Nag-once model findings (Mac modelIDs; Windows has a Gemini and an OpenAI model per step and no chat.model in the catalog).</summary>
    public static IReadOnlyList<string> ModelIds { get; } = ["dictation.transcription_model", "dictation.openai_transcription_model",
        "dictate_prompt.model", "dictate_prompt.openai_model"];

    /// <summary>True for the model findings: they are suppressed as soon as they were shown once.</summary>
    public static bool IsNagOnce(string id) => ModelIds.Contains(id);

    private static readonly string[] SelectedTextPhrases =
    [
        "selected text", "markierten text", "ausgewählten text", "markierte text", "markiere", "markier ", "markiert",
        "auswahl", "ausgewählt", "selektier", "when i select", "highlighted text",
    ];

    // ---- candidates -------------------------------------------------------------------------------------------

    /// <summary>All findings that apply to <paramref name="settings"/>, in table order, before ranking, cap and suppression.</summary>
    public static IReadOnlyList<SettingsFinding> Candidates(IReadOnlyList<McpSetting> catalog, Settings settings)
    {
        var list = new List<SettingsFinding>();
        McpSetting? Find(string id) => catalog.FirstOrDefault(c => c.Id == id);
        bool IsFalse(McpSetting? s) => s?.Read() is JsonValue v && v.TryGetValue<bool>(out var b) && !b;
        SettingsFinding? TurnOn(string id, string title, string benefit, FindingPriority priority)
        {
            var s = Find(id);
            return IsFalse(s) && s!.Validate(JsonValue.Create(true)) == null
                ? new SettingsFinding(id, title, benefit, priority, OffLabel, OnLabel, new FindingFix("set", id, JsonValue.Create(true)))
                : null;
        }

        if (!settings.OfflineMode && TurnOn(UsageDataId, "Nutzungsdaten speichern",
                "Damit kann Verbessern aus deinen Diktaten lernen und Namen und Formulierungen korrigieren, die immer wieder falsch erkannt werden. Die Daten bleiben auf diesem PC.",
                FindingPriority.Blocker) is { } usage)
            list.Add(usage);

        if (PromptFinding(DictationPromptId, "dictation", "Anweisungen fürs Diktat", settings.DictateSystemPrompt) is { } p1) list.Add(p1);
        if (PromptFinding(DictatePromptPromptId, "dictate_prompt", "Anweisungen für Dictate Prompt", settings.PromptModeSystemPrompt) is { } p2) list.Add(p2);

        if (TurnOn("clipboard.auto_paste", "Nach dem Diktat automatisch einfügen",
                "Der diktierte Text landet direkt am Cursor, ohne Strg+V.", FindingPriority.Recommended) is { } paste)
            list.Add(paste);
        if (TurnOn("general.launch_at_login", "Mit Windows starten",
                "Diktieren ist direkt nach dem Start deines PCs bereit.", FindingPriority.Recommended) is { } login)
            list.Add(login);

        foreach (var id in ModelIds)
        {
            var s = Find(id);
            if (s == null || !UsesProvider(id, settings)) continue;
            var current = s.Read() is JsonValue cv && cv.TryGetValue<string>(out var c) ? c : null;
            var shipped = ShippedDefault(id);
            if (current == null || current == shipped) continue;
            var option = s.Options?.Invoke().FirstOrDefault(o => o.Value == shipped);
            if (option is not { Available: true }) continue;
            list.Add(new SettingsFinding(id, s.Title, $"Empfohlen ist {option.Label}.", FindingPriority.Optional,
                ValueLabel(s, s.Read()), option.Label, new FindingFix("set", id, JsonValue.Create(shipped))));
        }
        return list;
    }

    private static SettingsFinding? PromptFinding(string id, string section, string title, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var warnings = PromptWarnings(section, text);
        if (warnings.Count == 0) return null;
        return new SettingsFinding(id, title, string.Join(" ", warnings), FindingPriority.Recommended, PromptStateLabel(text), CleanedLabel,
            new FindingFix("user_action", Where: $"update_app_instructions section={section}: read it, compare with built_in_instructions, propose a cleaned version"));
    }

    // dictation.* belongs to the Dictate step, dictate_prompt.* to the Dictate Prompt step; a model matters only while its provider runs.
    private static bool UsesProvider(string id, Settings s)
    {
        var selection = id.StartsWith("dictation.", StringComparison.Ordinal) ? s.Dictate : s.Prompt;
        var openAi = id.Contains("openai", StringComparison.Ordinal);
        return selection.Engine == (openAi ? Engine.OpenAI : Engine.Gemini);
    }

    private static string ShippedDefault(string id) => id switch
    {
        "dictation.transcription_model" => Settings.DefaultTranscriptionModel,
        "dictation.openai_transcription_model" => OpenAiModels.DefaultTranscriptionModel,
        "dictate_prompt.model" => Settings.DefaultPromptModel,
        _ => OpenAiModels.DefaultPromptModel,
    };

    /// <summary>English label of a value: "On"/"Off" for a switch ("Unknown" when it has none), otherwise the catalog's label.</summary>
    private static string ValueLabel(McpSetting s, JsonNode? v)
    {
        if (s.Type != McpSettingType.Bool) return s.Label(v);
        return v is JsonValue b && b.TryGetValue<bool>(out var on) ? (on ? OnLabel : OffLabel) : UnknownLabel;
    }

    // ---- ranking, suppression -----------------------------------------------------------------------------------

    private static string SuppressionValue(SettingsFinding f) => IsNagOnce(f.Id) ? $"{f.Current}→{f.Recommended}" : f.Current;

    private static IReadOnlyList<SettingsFinding> Sorted(IEnumerable<SettingsFinding> findings) =>
        findings.OrderBy(f => (int)f.Priority).Take(MaxFindings).ToList(); // OrderBy is stable

    /// <summary>
    /// The findings to show (ranked, at most <see cref="MaxFindings"/>, without what the user declined) and how many were
    /// hidden by a suppression. Every nag-once model finding shown is suppressed at once, so it is raised only one time.
    /// </summary>
    public static (IReadOnlyList<SettingsFinding> Findings, int SuppressedCount) Review(IReadOnlyList<McpSetting> catalog, Settings settings, ImproveState state)
    {
        var candidates = Candidates(catalog, settings);
        var suppressed = candidates.Count(f => state.IsSuppressed(f.Id, SuppressionValue(f)));
        var shown = Sorted(candidates.Where(f => !state.IsSuppressed(f.Id, SuppressionValue(f))));
        foreach (var f in shown.Where(f => IsNagOnce(f.Id))) state.Suppress(f.Id, SuppressionValue(f));
        return (shown, suppressed);
    }

    /// <summary>The same list as <see cref="Review"/> but without suppressing the nag-once findings.</summary>
    public static IReadOnlyList<SettingsFinding> FindingsWithoutSideEffects(IReadOnlyList<McpSetting> catalog, Settings settings, ImproveState state) =>
        Sorted(Candidates(catalog, settings).Where(f => !state.IsSuppressed(f.Id, SuppressionValue(f))));

    /// <summary>The label a suppression of <paramref name="id"/> stores now: the prompt state for prompt findings, else the setting's value label; null for an unknown id.</summary>
    public static string? CurrentLabel(string id, IReadOnlyList<McpSetting> catalog, Settings settings)
    {
        if (id == DictationPromptId) return PromptStateLabel(settings.DictateSystemPrompt ?? "");
        if (id == DictatePromptPromptId) return PromptStateLabel(settings.PromptModeSystemPrompt ?? "");
        return catalog.FirstOrDefault(c => c.Id == id) is { } s ? ValueLabel(s, s.Read()) : null;
    }

    /// <summary>The German page of the settings window where the user changes <paramref name="id"/>; null when unknown.</summary>
    public static string? SettingsPage(string id)
    {
        if (id is "clipboard.auto_paste" or "general.launch_at_login") return "Allgemein";
        if (id.StartsWith("dictation.", StringComparison.Ordinal) || id == DictationPromptId) return "Diktieren";
        if (id.StartsWith("dictate_prompt.", StringComparison.Ordinal) || id == DictatePromptPromptId) return "Dictate Prompt";
        if (id == UsageDataId) return "Datenschutz & Berechtigungen";
        return null;
    }

    /// <summary>The finding as the model sees it.</summary>
    public static JsonObject Json(SettingsFinding f)
    {
        var fix = f.Fix.Type == "set"
            ? new JsonObject { ["type"] = "set", ["id"] = f.Fix.SettingId, ["value"] = f.Fix.Value?.DeepClone() }
            : new JsonObject { ["type"] = "user_action", ["where"] = f.Fix.Where };
        return new JsonObject
        {
            ["id"] = f.Id,
            ["title"] = f.Title,
            ["benefit"] = f.Benefit,
            ["priority"] = f.Priority.ToString().ToLowerInvariant(),
            ["current"] = f.Current,
            ["recommended"] = f.Recommended,
            ["fix"] = fix,
        };
    }

    // ---- prompts ------------------------------------------------------------------------------------------------

    /// <summary>
    /// What is wrong with a customized instruction section (empty = nothing). A custom text replaces the built-in default, so
    /// the checks look only at the user's own lines: lines of the custom text that are not lines of the default.
    /// </summary>
    public static IReadOnlyList<string> PromptWarnings(string section, string customText)
    {
        var warnings = new List<string>();
        if (string.IsNullOrWhiteSpace(customText)) return warnings;
        var builtIn = section == "dictation" ? Prompts.DefaultTranscriptionSystemPrompt : Prompts.DefaultPromptModeSystemPrompt;
        var builtInLines = Lines(builtIn).ToHashSet(StringComparer.Ordinal);
        var own = Lines(customText).Where(l => !builtInLines.Contains(l)).ToList();
        var folded = string.Join("\n", own).ToLowerInvariant();
        if (section == "dictation" && SelectedTextPhrases.Any(folded.Contains))
            warnings.Add("Describes editing selected text, which is Dictate Prompt; move it to dictate_prompt.");
        if (own.Sum(l => l.Length) > PromptLengthLimit)
            warnings.Add("The lines added to the built-in instructions are long, and long additions water down the built-in rules; keep only the few rules the user needs.");
        return warnings;
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None).Select(l => l.Trim()).Where(l => l.Length > 0);

    /// <summary>A stable fingerprint of an instruction text ("len=… h=…"): a changed text is a new state for a suppression.</summary>
    public static string PromptStateLabel(string text) =>
        $"len={new StringInfo(text).LengthInTextElements} h={Fnv1a64Hex(text)}";

    private static string Fnv1a64Hex(string text)
    {
        unchecked
        {
            var hash = 0xcbf29ce484222325UL;
            foreach (var b in Encoding.UTF8.GetBytes(text))
            {
                hash ^= b;
                hash *= 0x100000001b3UL;
            }
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }
    }

    // ---- offline ------------------------------------------------------------------------------------------------

    /// <summary>What /improve answers without a model (Mac improveOfflineMessage): up to 3 findings and why the learning part is missing.</summary>
    public static string OfflineMessage(IReadOnlyList<SettingsFinding> findings, ImproveModels.Action action)
    {
        var sb = new StringBuilder();
        if (findings.Count == 0) sb.Append("Deine Einrichtung sieht gut aus.");
        else
        {
            sb.Append("Das würde ich an deiner Einrichtung ändern:");
            foreach (var f in findings.Take(3))
            {
                sb.Append("\n• **").Append(f.Title).Append("**: ").Append(f.Benefit);
                var showPage = f.Fix.Type == "set" || f.Id.StartsWith("prompt.", StringComparison.Ordinal);
                if (showPage && SettingsPage(f.Id) is { } page) sb.Append(" (Einstellungen → ").Append(page).Append(')');
            }
        }
        var footer = action switch
        {
            ImproveModels.Action.Offline => "Um aus deinen Diktaten zu lernen, muss der Offline-Modus aus sein.",
            ImproveModels.Action.LocalModel => "Um aus deinen Diktaten zu lernen, wähle mit /model ein Online-Modell und versuch /improve noch einmal.",
            _ => null,
        };
        if (footer != null) sb.Append("\n\n").Append(footer);
        return sb.ToString();
    }
}
