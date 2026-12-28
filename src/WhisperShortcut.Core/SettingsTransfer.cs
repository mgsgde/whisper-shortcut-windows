using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WhisperShortcut.Core;

/// <summary>The file is not a WhisperShortcut settings export this app can read. The message is German user text.</summary>
public sealed class SettingsImportException : Exception
{
    /// <summary>Creates the error with the user message.</summary>
    public SettingsImportException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Portable settings file shared with the Mac app (<c>.whispershortcut.json</c>).
/// Templates and the glossary travel; the <c>windows</c> section is an allowlist of <c>settings.json</c> keys.
/// API keys, the microphone, shortcuts and offline mode never leave the PC.
/// </summary>
public static class SettingsTransfer
{
    /// <summary>Value of <c>format</c>. Anything else is refused.</summary>
    public const string Format = "whispershortcut-settings";

    /// <summary>Newest file version this app reads. A higher number is refused until the app is updated.</summary>
    public const int Version = 1;

    /// <summary>Suggested extension, including the dot.</summary>
    public const string FileExtension = ".whispershortcut.json";

    /// <summary>
    /// <c>settings.json</c> names copied into the <c>windows</c> section. A new setting is not exported until it is added here.
    /// </summary>
    public static readonly IReadOnlyList<string> WindowsKeys =
    [
        "speechEngine", "textEngine", "transcriptionModel", "openAiTranscriptionModel", "promptModel", "openAiPromptModel",
        "transcriptionLanguage", "transcriptionTemperature", "transcriptionThinking", "punctuationMode", "dictateMode",
        "dictateCleanupEnabled",
        "dictateSystemPrompt", "promptModeSystemPrompt", "dictatePromptTemplate", "readAloudModel", "readAloudVoiceGemini",
        "readAloudVoiceOpenAi", "readAloudSpeed", "readAloudSmartRewrite", "sendScreenshots", "meetingAudioMode", "meetingSummary",
        "quickActions", "autoPaste", "sounds", "restoreClipboard", "clipboardAfterPaste",
        "readAloudVoiceSystem", "readAloudRewritePrompt", "meetingSpeechEngine", "meetingSpeechEngineExplicit",
        "meetingTranscriptionModel", "meetingOpenAiTranscriptionModel", "meetingTextEngine", "meetingSummaryModel",
        "meetingOpenAiSummaryModel", "chatEngine", "chatModel", "chatOpenAiModel", "chatSystemPrompt", "chatWebSearch",
    ];

    private static readonly JsonSerializerOptions ExportJson = new()
    {
        WriteIndented = true,
        // WHY: the default is Environment.NewLine (CRLF on Windows); the format is shared with the Mac app and uses LF.
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// The settings file as indented UTF-8 JSON (umlauts stay unescaped). <paramref name="now"/> is <c>exportedAt</c>.
    /// Built from <see cref="Settings.Capture"/> so the windows section uses the stored names and values.
    /// </summary>
    public static string Export(Settings s, string appVersion, DateTimeOffset now)
    {
        var captured = JsonNode.Parse(s.Capture().Json)!.AsObject();
        var windows = new JsonObject();
        foreach (var key in WindowsKeys)
        {
            if (!TryPresent(captured, key, out var node)) continue;
            windows[key] = node.DeepClone();
        }

        var templates = new JsonArray();
        foreach (var t in s.Templates)
        {
            templates.Add(new JsonObject
            {
                ["name"] = t.Name,
                ["instructions"] = t.Instructions,
            });
        }

        var glossary = new JsonArray();
        foreach (var line in s.Glossary)
            glossary.Add(line);

        var root = new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["exportedAt"] = FormatExportedAt(now),
            ["source"] = new JsonObject
            {
                ["platform"] = "windows",
                ["appVersion"] = appVersion ?? "",
            },
            ["templates"] = templates,
            ["glossary"] = glossary,
            ["windows"] = windows,
        };
        return root.ToJsonString(ExportJson);
    }

    /// <summary>
    /// Reads a settings file. Templates without a name, or with blank instructions, are skipped.
    /// A missing templates or glossary list is empty. Throws <see cref="SettingsImportException"/> when the file is refused.
    /// </summary>
    public static SettingsImport Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException ex)
        {
            throw NotASettingsFile(ex);
        }
        if (node is not JsonObject root) throw NotASettingsFile();

        if (ReadString(root, "format") != Format) throw NotASettingsFile();
        if (IsNewerVersion(root["version"]))
            throw new SettingsImportException(
                "Die Datei stammt aus einer neueren WhisperShortcut-Version. Bitte zuerst WhisperShortcut aktualisieren.");

        var source = root["source"] as JsonObject;
        var templates = new List<(string Name, string Instructions)>();
        if (root["templates"] is JsonArray templateArray)
        {
            foreach (var item in templateArray)
            {
                if (item is not JsonObject row) continue;
                var name = ReadString(row, "name");
                var instructions = ReadString(row, "instructions");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(instructions)) continue;
                templates.Add((name, instructions));
            }
        }

        var glossary = new List<string>();
        if (root["glossary"] is JsonArray glossaryArray)
        {
            foreach (var item in glossaryArray)
            {
                var line = ReadString(item);
                if (line != null) glossary.Add(line);
            }
        }

        JsonObject? windows = root["windows"] is JsonObject w ? (JsonObject)w.DeepClone()! : null;
        // WHY the whole file is refused: a damaged or hand-edited file must not be taken over in part.
        if (windows != null)
        {
            var wrong = WindowsKeys.Where(key => TryPresent(windows, key, out var node) && !Settings.FitsStoredType(key, node)).ToList();
            if (wrong.Count > 0)
                throw new SettingsImportException("Die Datei enthält ungültige Werte (" + string.Join(", ", wrong)
                    + "). Es wurde nichts übernommen.");
        }
        return new SettingsImport(
            source == null ? "" : ReadString(source, "platform") ?? "",
            source == null ? "" : ReadString(source, "appVersion") ?? "",
            templates, glossary, windows, root["mac"] is JsonObject);
    }

    /// <summary>What <see cref="Apply"/> would change. Nothing is written.</summary>
    public static SettingsImportPlan Plan(Settings current, SettingsImport imp)
    {
        var (added, replaced) = CountTemplates(current.Templates, imp.Templates);
        var glossaryAdded = GlossaryAdditions(current.Glossary, imp.Glossary).Count;
        var changed = 0;
        if (imp.Windows is { } windows)
        {
            var snapshot = JsonNode.Parse(current.Capture().Json)!.AsObject();
            foreach (var key in WindowsKeys)
            {
                if (!TryPresent(windows, key, out var incoming)) continue;
                TryPresent(snapshot, key, out var have);
                if (!JsonNode.DeepEquals(have, incoming)) changed++;
            }
        }
        // WHY a trial run and not the file's keys: the engine in use also depends on offline mode and on meetings following dictation.
        var after = current.Copy();
        Apply(after, imp);
        return new SettingsImportPlan(added, replaced, glossaryAdded, changed, imp.HasOtherPlatformSection)
        {
            DictationToCloud = LeavesPc(current.EffectiveSpeechEngine, after.EffectiveSpeechEngine),
            MeetingsToCloud = LeavesPc(current.EffectiveMeetingSpeechEngine, after.EffectiveMeetingSpeechEngine),
            ScreenshotsTurnedOn = (!current.SendScreenshots && after.SendScreenshots)
                || (!ScreenshotPolicy.Allowed(current) && ScreenshotPolicy.Allowed(after)),
        };
    }

    /// <summary>The cloud engine that takes over from local recognition, or null when nothing changes in that direction.</summary>
    private static Engine? LeavesPc(Engine before, Engine after) =>
        before == Engine.Local && after != Engine.Local ? after : null;

    /// <summary>
    /// German preview of <paramref name="plan"/>, one line per kind of change, joined by a newline.
    /// A count of zero is left out. When every count is zero, the text is "Die Datei enthält nichts Neues."
    /// A skipped Mac section adds its own line. Recognition moving to the cloud and screenshots being switched on are named.
    /// </summary>
    public static string Summary(SettingsImportPlan plan)
    {
        var lines = new List<string>();
        var added = TemplateClause(plan.TemplatesAdded, "neu");
        var replaced = TemplateClause(plan.TemplatesReplaced, "ersetzt");
        if (added != null && replaced != null) lines.Add(added + ", " + replaced);
        else if (added != null) lines.Add(added);
        else if (replaced != null) lines.Add(replaced);

        if (plan.GlossaryAdded == 1)
            lines.Add("1 Begriff fürs Glossar");
        else if (plan.GlossaryAdded > 1)
            lines.Add($"{plan.GlossaryAdded} Begriffe fürs Glossar");

        if (plan.PlatformSettingsChanged == 1)
            lines.Add("1 Einstellung für Windows (Modelle, Anweisungen …)");
        else if (plan.PlatformSettingsChanged > 1)
            lines.Add($"{plan.PlatformSettingsChanged} Einstellungen für Windows (Modelle, Anweisungen …)");

        if (plan.DictationToCloud is { } dictation && plan.MeetingsToCloud == dictation)
            lines.Add(ToCloud("Diktate und Meetings", dictation));
        else
        {
            if (plan.DictationToCloud is { } d) lines.Add(ToCloud("Diktate", d));
            if (plan.MeetingsToCloud is { } m) lines.Add(ToCloud("Meetings", m));
        }
        if (plan.ScreenshotsTurnedOn)
            lines.Add("Achtung: Das Mitschicken von Bildschirmfotos ist danach eingeschaltet.");

        if (lines.Count == 0)
            lines.Add("Die Datei enthält nichts Neues.");
        if (plan.OtherPlatformSkipped)
            lines.Add("Einstellungen vom Mac werden übersprungen, Vorlagen und Glossar passen für beide.");
        return string.Join("\n", lines);
    }

    private static string ToCloud(string what, Engine engine) =>
        $"Achtung: {what} werden danach nicht mehr auf diesem PC erkannt, sondern in der Cloud ({CloudProviders.For(engine)!.Name}).";

    private static string? TemplateClause(int count, string how) => count switch
    {
        <= 0 => null,
        1 => "1 Vorlage " + how,
        _ => $"{count} Vorlagen {how}",
    };

    /// <summary>
    /// Merges <paramref name="imp"/> into <paramref name="s"/> in memory. Does not save; the caller calls
    /// <see cref="Settings.TrySave"/>. Keys outside the allowlist, including API keys, the microphone and shortcuts, stay.
    /// When it throws, <paramref name="s"/> is as before.
    /// </summary>
    public static void Apply(Settings s, SettingsImport imp)
    {
        var state = s.Capture();
        var obj = JsonNode.Parse(state.Json)!.AsObject();

        if (imp.Windows is { } windows)
        {
            foreach (var key in WindowsKeys)
            {
                if (!TryPresent(windows, key, out var incoming)) continue;
                obj[key] = incoming.DeepClone();
            }
        }

        MergeTemplates(obj, imp.Templates);
        MergeGlossary(obj, imp.Glossary);
        try
        {
            s.Restore(new SettingsState(obj.ToJsonString(), state.RetainedApiKeyBlob, state.RetainedOpenAiKeyBlob));
        }
        catch
        {
            s.Restore(state);
            throw;
        }
    }

    private static (int Added, int Replaced) CountTemplates(
        IReadOnlyList<DictationTemplate> current, IReadOnlyList<(string Name, string Instructions)> incoming)
    {
        var slots = current.Select(t => (Name: t.Name, Original: Newlines(t.Instructions), Current: Newlines(t.Instructions), IsNew: false)).ToList();
        var added = 0;
        foreach (var (name, instructions) in incoming)
        {
            var key = name.Trim();
            var text = Newlines(instructions);
            var idx = slots.FindIndex(slot => string.Equals(slot.Name.Trim(), key, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                added++;
                slots.Add((key, text, text, true));
                continue;
            }
            var found = slots[idx];
            slots[idx] = (found.Name, found.Original, text, found.IsNew);
        }
        var replaced = slots.Count(slot => !slot.IsNew && !string.Equals(slot.Original, slot.Current, StringComparison.Ordinal));
        return (added, replaced);
    }

    private static void MergeTemplates(JsonObject obj, IReadOnlyList<(string Name, string Instructions)> incoming)
    {
        if (obj["templates"] is not JsonArray templates)
        {
            templates = new JsonArray();
            obj["templates"] = templates;
        }
        foreach (var (name, instructions) in incoming)
        {
            var key = name.Trim();
            var text = Newlines(instructions);
            JsonObject? match = null;
            foreach (var item in templates)
            {
                if (item is not JsonObject row) continue;
                var existing = ReadString(row, "name");
                if (existing != null && string.Equals(existing.Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    match = row;
                    break;
                }
            }
            if (match != null)
            {
                match["instructions"] = text;
                continue;
            }
            templates.Add(new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString("D"),
                ["name"] = key,
                ["instructions"] = text,
                ["hotkey"] = "",
            });
        }
    }

    private static void MergeGlossary(JsonObject obj, IReadOnlyList<string> incoming)
    {
        if (obj["glossary"] is not JsonArray glossary)
        {
            glossary = new JsonArray();
            obj["glossary"] = glossary;
        }
        foreach (var line in GlossaryAdditions(ReadGlossary(glossary), incoming))
            glossary.Add(line);
    }

    private static List<string> GlossaryAdditions(IEnumerable<string> existing, IReadOnlyList<string> incoming)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in existing)
            seen.Add(line.Trim());
        var add = new List<string>();
        foreach (var line in incoming)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            if (!seen.Add(trimmed)) continue;
            add.Add(trimmed);
        }
        return add;
    }

    private static List<string> ReadGlossary(JsonArray glossary)
    {
        var lines = new List<string>();
        foreach (var item in glossary)
        {
            var line = ReadString(item);
            if (line != null) lines.Add(line);
        }
        return lines;
    }

    /// <summary>True when the property is present and not JSON null.</summary>
    private static bool TryPresent(JsonObject obj, string key, [NotNullWhen(true)] out JsonNode? node)
    {
        node = null;
        if (!obj.TryGetPropertyValue(key, out var value) || value is null) return false;
        if (value.ToJsonString() == "null") return false;
        node = value;
        return true;
    }

    private static string? ReadString(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var node) ? ReadString(node) : null;

    private static string? ReadString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool IsNewerVersion(JsonNode? node)
    {
        if (node is not JsonValue value) return false;
        if (value.TryGetValue<int>(out var i)) return i > Version;
        if (value.TryGetValue<long>(out var l)) return l > Version;
        if (value.TryGetValue<double>(out var d)) return d > Version;
        return false;
    }

    private static string Newlines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string FormatExportedAt(DateTimeOffset now)
    {
        var body = now.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
        var zone = now.Offset == TimeSpan.Zero ? "Z" : now.ToString("zzz", CultureInfo.InvariantCulture);
        return body + zone;
    }

    private static SettingsImportException NotASettingsFile(Exception? inner = null) =>
        new("Die Datei ist keine WhisperShortcut-Einstellungsdatei.", inner);
}

/// <summary>A settings file after <see cref="SettingsTransfer.Read"/>.</summary>
/// <param name="SourcePlatform">Value of <c>source.platform</c>, or "" when the file has none.</param>
/// <param name="SourceAppVersion">Value of <c>source.appVersion</c>, or "" when the file has none.</param>
/// <param name="Templates">Portable templates (name and instructions only).</param>
/// <param name="Glossary">Glossary lines as stored in the file, including blanks. <see cref="SettingsTransfer.Apply"/> skips blanks.</param>
/// <param name="Windows">The <c>windows</c> object, or null when the file has none.</param>
/// <param name="HasOtherPlatformSection">True when the file has a <c>mac</c> object. This app does not apply it.</param>
public sealed record SettingsImport(
    string SourcePlatform,
    string SourceAppVersion,
    IReadOnlyList<(string Name, string Instructions)> Templates,
    IReadOnlyList<string> Glossary,
    JsonObject? Windows,
    bool HasOtherPlatformSection);

/// <summary>Counts for the import preview. Each figure is what <see cref="SettingsTransfer.Apply"/> would change.</summary>
/// <param name="TemplatesAdded">Templates whose name is not already there.</param>
/// <param name="TemplatesReplaced">Existing templates whose instructions would change. The shortcut stays.</param>
/// <param name="GlossaryAdded">Glossary lines that are not already there.</param>
/// <param name="PlatformSettingsChanged">Allowlisted windows keys whose JSON value differs.</param>
/// <param name="OtherPlatformSkipped">True when a <c>mac</c> section was left unused.</param>
public sealed record SettingsImportPlan(
    int TemplatesAdded,
    int TemplatesReplaced,
    int GlossaryAdded,
    int PlatformSettingsChanged,
    bool OtherPlatformSkipped)
{
    /// <summary>Set when dictation is recognized on this PC now and would go to this cloud engine.</summary>
    public Engine? DictationToCloud { get; init; }

    /// <summary>Set when meetings are recognized on this PC now and would go to this cloud engine.</summary>
    public Engine? MeetingsToCloud { get; init; }

    /// <summary>True when sending screenshots would be switched on, or start to take effect.</summary>
    public bool ScreenshotsTurnedOn { get; init; }
}
