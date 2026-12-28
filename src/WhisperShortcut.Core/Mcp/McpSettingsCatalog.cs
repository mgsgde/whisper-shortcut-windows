using System.Globalization;
using System.Text.Json.Nodes;

namespace WhisperShortcut.Core.Mcp;

/// <summary>Kind of value a setting takes.</summary>
public enum McpSettingType
{
    /// <summary>true / false.</summary>
    Bool,
    /// <summary>One of a fixed list of options.</summary>
    Enum,
    /// <summary>A keyboard shortcut.</summary>
    Hotkey,
}

/// <summary>One choice of an enum setting.</summary>
/// <param name="Value">Stored value.</param>
/// <param name="Label">German label as the Settings window shows it.</param>
/// <param name="Available">False when it cannot be chosen right now.</param>
/// <param name="Reason">English reason for the AI app when not available.</param>
public sealed record McpSettingOption(string Value, string Label, bool Available, string? Reason);

/// <summary>A setting an AI app can read and (within the user's access level) change.</summary>
public sealed class McpSetting
{
    /// <summary>Stable id such as "shortcuts.dictate".</summary>
    public required string Id { get; init; }

    /// <summary>German title, shown to the user in the approval dialog and change log.</summary>
    public required string Title { get; init; }

    /// <summary>Category for filtering (models, shortcuts, read_aloud, clipboard, general).</summary>
    public required string Category { get; init; }

    /// <summary>Value kind.</summary>
    public required McpSettingType Type { get; init; }

    /// <summary>True when a change always waits for the user's approval.</summary>
    public bool ProposalOnly { get; init; }

    /// <summary>English hint for the AI app.</summary>
    public string? Description { get; init; }

    /// <summary>Current value as JSON (bool, string, or null when unknown).</summary>
    public required Func<JsonNode?> Read { get; init; }

    /// <summary>Options, for <see cref="McpSettingType.Enum"/> only; evaluated per call so availability is current.</summary>
    public Func<IReadOnlyList<McpSettingOption>>? Options { get; init; }

    /// <summary>Sets the value on Settings (or the host); the caller saves.</summary>
    public required Action<JsonNode?> Write { get; init; }

    /// <summary>English reason the setting cannot be changed right now (null = it can); a write is refused with it.</summary>
    public Func<string?>? UnavailableReason { get; init; }

    /// <summary>Null = the value is acceptable; otherwise an English message.</summary>
    public string? Validate(JsonNode? value)
    {
        if (UnavailableReason?.Invoke() is { } why) return why;
        switch (Type)
        {
            case McpSettingType.Bool:
                return value is JsonValue b && b.TryGetValue<bool>(out _) ? null : "Must be true or false.";
            case McpSettingType.Enum:
            {
                if (value is not JsonValue s || !s.TryGetValue<string>(out var text)) return "Must be one of the option values (a string).";
                var options = Options?.Invoke() ?? Array.Empty<McpSettingOption>();
                var hit = options.FirstOrDefault(o => o.Value == text);
                if (hit == null) return $"Unknown option \"{text}\". Allowed: {string.Join(", ", options.Select(o => o.Value))}.";
                return hit.Available ? null : hit.Reason ?? "This option is not available.";
            }
            default:
            {
                if (!McpSettingsCatalog.TryHotkey(value, out var n))
                    return "Not a valid shortcut. " + McpSettingsCatalog.ShortcutFormatHint;
                return HotkeyRules.IsSafe(n) ? null : "Not a safe shortcut. " + McpSettingsCatalog.ShortcutFormatHint;
            }
        }
    }

    /// <summary>A hotkey becomes its normalized string; other values are returned unchanged (deep clone).</summary>
    public JsonNode? Normalize(JsonNode? value)
    {
        if (Type == McpSettingType.Hotkey && McpSettingsCatalog.TryHotkey(value, out var n)) return JsonValue.Create(n);
        return value?.DeepClone();
    }

    /// <summary>German label of a value: bool "An"/"Aus", the option label of an enum, the hotkey as "Strg+Umschalt+D".</summary>
    public string Label(JsonNode? value)
    {
        switch (Type)
        {
            case McpSettingType.Bool:
                return value is JsonValue b && b.TryGetValue<bool>(out var on) ? (on ? "An" : "Aus") : "Unbekannt";
            case McpSettingType.Enum:
            {
                var text = value is JsonValue s && s.TryGetValue<string>(out var t) ? t : null;
                var hit = Options?.Invoke().FirstOrDefault(o => o.Value == text);
                return hit?.Label ?? text ?? "Unbekannt";
            }
            default:
                if (value is JsonValue off && off.TryGetValue<string>(out var offText) && offText.Trim().Length == 0) return "Aus";
                return McpSettingsCatalog.TryHotkey(value, out var n) ? HotkeyRules.Display(n)
                    : value is JsonValue v && v.TryGetValue<string>(out var raw) ? raw : "Unbekannt";
        }
    }
}

/// <summary>
/// The settings AI apps may touch. Deliberately NOT in here: offline mode (switching it on turns this server off),
/// the microphone (device choice belongs to the user) and API keys (keys never go through AI apps).
/// </summary>
public static class McpSettingsCatalog
{
    /// <summary>How a shortcut value is written; sent to the AI app.</summary>
    public const string ShortcutFormatHint = "A string like \"Alt+1\" or \"Ctrl+Shift+D\": Alt plus a digit 0-9, or two of Ctrl/Alt/Shift (one of them Ctrl or Alt; Ctrl+Alt alone is AltGr on German keyboards and not allowed) plus a letter, digit or F1-F12. \"RightCtrl\" is the right Ctrl key alone (the Mac's rightControl). The object form {\"key\": \"1\", \"modifiers\": [\"alt\"]} is accepted too.";

    private const string NoSpeechModel = "The offline speech model is not downloaded. The user downloads it in WhisperShortcut Settings → Diktieren (speech) or Dictate Prompt (language model).";
    private const string NoLlm = "The offline language model is not downloaded. The user downloads it in WhisperShortcut Settings → Diktieren (speech) or Dictate Prompt (language model).";

    private static string SpeedToken(double speed) =>
        ReadAloud.NormalizeSpeed(speed).ToString("0.0#", CultureInfo.InvariantCulture);

    /// <summary>
    /// The descriptor (<see cref="Settings.Descriptors"/>) of the setting AI apps know as <paramref name="jsonKey"/>: its first
    /// <see cref="SettingDescriptor.McpIds"/> entry is the id and its report title the title. The catalog's ids and titles are
    /// declared in the table; what a setting offers and validates stays here.
    /// </summary>
    private static SettingDescriptor Row(string jsonKey)
    {
        var d = Settings.Descriptor(jsonKey);
        return d.McpId != null && d.ReportTitle != null ? d : throw new InvalidOperationException($"{jsonKey} has no MCP id or title in the descriptor table");
    }

    /// <summary>The category of ids like "clipboard.auto_paste": the part before the dot.</summary>
    private static string CategoryOf(string id) => id[..id.IndexOf('.')];

    private static McpSetting VoiceSetting(string jsonKey, TtsProvider provider, Func<string> get, Action<string> set) => new()
    {
        Id = Row(jsonKey).McpId!, Title = Row(jsonKey).ReportTitle!, Category = "read_aloud", Type = McpSettingType.Enum,
        Description = $"The {(provider == TtsProvider.Gemini ? "Gemini" : "OpenAI")} voice Read Aloud speaks with. Only used when a model of that provider is selected.",
        Read = () => JsonValue.Create(get()),
        Options = () => ReadAloud.Voices(provider).Select(v => new McpSettingOption(v.Id, v.DisplayName, true, null)).ToList(),
        Write = v => set(ReadAloud.NormalizeVoice(provider, Text(v))),
    };

    /// <summary>String or macOS object form {key, modifiers} to the normalized hotkey string.</summary>
    internal static bool TryHotkey(JsonNode? value, out string normalized)
    {
        normalized = "";
        if (value is JsonValue v)
            return v.TryGetValue<string>(out var s) && HotkeyRules.TryNormalize(s, out normalized);
        if (value is JsonObject o && o["key"] is JsonValue kv && kv.TryGetValue<string>(out var key) && o["modifiers"] is JsonArray mods)
        {
            var parts = new List<string>();
            foreach (var m in mods)
            {
                if (m is not JsonValue mv || !mv.TryGetValue<string>(out var name)) return false;
                parts.Add(name.Trim().ToLowerInvariant() switch
                {
                    "control" or "ctrl" => "Ctrl",
                    "option" or "alt" => "Alt",
                    "shift" => "Shift",
                    "win" or "windows" or "command" => "Win",
                    _ => "?",
                });
            }
            parts.Add(key.Trim());
            return HotkeyRules.TryNormalize(string.Join("+", parts), out normalized);
        }
        return false;
    }

    /// <summary>An enum setting built from its choice table: tokens and labels are the Settings window's.</summary>
    private static McpSetting ChoiceSetting<T>(string jsonKey, string category, string description, ChoiceSet<T> set,
        Func<T> get, Action<T> put) => new()
    {
        Id = Row(jsonKey).McpId!, Title = Row(jsonKey).ReportTitle!, Category = category, Type = McpSettingType.Enum, Description = description,
        Read = () => JsonValue.Create(set.Token(get())),
        Options = () => set.All.Select(c => new McpSettingOption(c.Token, c.Label, true, null)).ToList(),
        Write = v => put(set.Parse(Text(v))),
    };

    private static string Text(JsonNode? v) => v is JsonValue s && s.TryGetValue<string>(out var t) ? t : "";

    private static IReadOnlyList<McpSettingOption> ModelOptions(IReadOnlyList<ModelInfo> models) =>
        models.Select(m => new McpSettingOption(m.Id, m.Name, true, null)).ToList();

    private static McpSetting ModelSetting(string id, string title, IReadOnlyList<ModelInfo> models, Func<string> get, Action<string> set, string? description = null) => new()
    {
        Id = id, Title = title, Category = "models", Type = McpSettingType.Enum, Description = description,
        Read = () => JsonValue.Create(get()),
        Options = () => ModelOptions(models),
        Write = v => set(Text(v)),
    };

    /// <summary>One <see cref="ModelSelection"/> of the settings: how the engine and model rows of a step read and write it.</summary>
    private sealed record Step(ModelStep Kind, Func<ModelSelection> Get, Action<ModelSelection> Set);

    private static McpSetting EngineSetting(Step step, string id, string title, string description, Func<IReadOnlyList<McpSettingOption>> options) => new()
    {
        Id = id, Title = title, Category = "models", Type = McpSettingType.Enum, Description = description,
        Read = () => JsonValue.Create(Choices.Engine.Token(step.Get().Engine)),
        Options = options,
        Write = v => step.Set(step.Get() with { Engine = Choices.Engine.Parse(Text(v)) }),
    };

    private static McpSetting GeminiModelSetting(Step step, string id, string title) =>
        ModelSetting(id, title, step.Kind.GeminiCatalog(), () => step.Get().Gemini, v => step.Set(step.Get() with { Gemini = v }));

    private static McpSetting OpenAiModelSetting(Step step, string id, string title) =>
        ModelSetting(id, title, step.Kind.OpenAiCatalog(), () => step.Get().OpenAi, v => step.Set(step.Get() with { OpenAi = v }));

    private static McpSetting BoolSetting(string id, string title, string category, Func<bool> get, Action<bool> set) => new()
    {
        Id = id, Title = title, Category = category, Type = McpSettingType.Bool,
        Read = () => JsonValue.Create(get()),
        Write = v => set(v is JsonValue b && b.TryGetValue<bool>(out var on) && on),
    };

    /// <summary>An on/off setting that the descriptor table fully declares: id, title, category (the id's prefix), read and write.</summary>
    private static McpSetting DescribedBool(Settings settings, string jsonKey)
    {
        var d = Row(jsonKey);
        return BoolSetting(d.McpId!, d.ReportTitle!, CategoryOf(d.McpId!), () => d.Get<bool>(settings), v => d.Set(settings, v));
    }

    // Shortcuts with an on switch: off reads as "" (the stored key is only a suggestion);
    // Write("") switches off (needed by undo and the applier's rollback), a real key switches on.
    private static McpSetting HotkeySetting(Settings settings, HotkeySlot slot) => new()
    {
        Id = slot.McpId!, Title = "Tastenkürzel " + slot.Owner, Category = "shortcuts", Type = McpSettingType.Hotkey,
        Read = () => !slot.IsOn(settings)
            ? JsonValue.Create("")
            : JsonValue.Create(HotkeyRules.TryNormalize(slot.Get(settings), out var n) ? n : slot.Get(settings)),
        Write = v =>
        {
            if (v is JsonValue j && j.TryGetValue<string>(out var text) && text.Trim().Length == 0)
            {
                slot.SetOn(settings, false);
                return;
            }
            if (!TryHotkey(v, out var n)) throw new McpConfigException("Not a valid shortcut.");
            slot.Set(settings, n);
            slot.SetOn(settings, true);
        },
    };

    /// <summary>Builds the catalog over live <paramref name="settings"/>; options are evaluated on every call.</summary>
    public static IReadOnlyList<McpSetting> Build(Settings settings, IMcpHost host)
    {
        McpSettingOption Cloud(Engine e)
        {
            var missing = settings.MissingKeyProvider(e) != null;
            return new McpSettingOption(Choices.Engine.Token(e), Choices.Engine.Label(e), !missing,
                missing ? CloudProviders.For(e)!.MissingKeyText : null);
        }

        var dictate = new Step(ModelStep.Transcription, () => settings.Dictate, v => settings.Dictate = v);
        var prompt = new Step(ModelStep.Text, () => settings.Prompt, v => settings.Prompt = v);

        return
        [
            EngineSetting(dictate, "dictation.engine", "Spracherkennung (Anbieter)",
                "Where speech recognition runs. Cloud providers send the audio to that provider.",
                () => new[]
                {
                    new McpSettingOption(Choices.Engine.Token(Engine.Local), "Auf diesem PC (Parakeet)", host.SpeechModelInstalled, host.SpeechModelInstalled ? null : NoSpeechModel),
                    Cloud(Engine.Gemini), Cloud(Engine.OpenAI),
                }),
            EngineSetting(prompt, "dictate_prompt.engine", "Texte bearbeiten (Anbieter)",
                "Where Dictate Prompt (editing and composing text) runs. Cloud providers send the text to that provider.",
                () =>
                {
                    var llm = host.LocalLlmInstalled(OfflineCatalog.LlmById(settings.OfflineLlmId).Id);
                    return new[]
                    {
                        new McpSettingOption(Choices.Engine.Token(Engine.Local), "Auf diesem PC (Sprachmodell)", llm, llm ? null : NoLlm),
                        Cloud(Engine.Gemini), Cloud(Engine.OpenAI),
                    };
                }),
            GeminiModelSetting(dictate, "dictation.transcription_model", "Gemini-Modell Diktieren"),
            OpenAiModelSetting(dictate, "dictation.openai_transcription_model", "OpenAI-Modell Diktieren"),
            ChoiceSetting("punctuationMode", "models",
                "Offline speech recognition only (Parakeet on this PC). automatic: the model sets punctuation. spokenOnly: only spoken marks (Punkt, Komma, Fragezeichen, Ausrufezeichen, Doppelpunkt, Schrägstrich) are written and no final period is added. Cloud models and meetings always use automatic.",
                Choices.Punctuation, () => settings.PunctuationMode, v => settings.PunctuationMode = v),
            ChoiceSetting("dictateMode", "models",
                "What the Dictate shortcut and right Ctrl start. dictate: the text is inserted when the recording stops. live: Live diktieren, the text appears at the cursor after each pause (offline Parakeet only; without it the key starts nothing and says why). The Live diktieren shortcut always starts Live diktieren. During a live meeting the Dictate shortcut records a meeting segment either way.",
                Choices.DictateMode, () => settings.DictateMode, v => settings.DictateMode = v),
            new()
            {
                Id = Row("transcriptionLanguage").McpId!, Title = Row("transcriptionLanguage").ReportTitle!, Category = "models", Type = McpSettingType.Enum,
                Description = "Spoken language for OpenAI transcription (ISO 639-1). auto lets the model detect it. Gemini and offline Parakeet ignore it.",
                Read = () => JsonValue.Create(TranscriptionLanguages.Normalize(settings.TranscriptionLanguage)),
                Options = () => TranscriptionLanguages.All.Select(l => new McpSettingOption(l.Code, l.Name, true, null)).ToList(),
                Write = v => settings.TranscriptionLanguage = TranscriptionLanguages.Normalize(Text(v)),
            },
            new()
            {
                Id = Row("transcriptionTemperature").McpId!, Title = Row("transcriptionTemperature").ReportTitle!, Category = "models", Type = McpSettingType.Enum,
                Description = "Sampling temperature for Gemini transcription. 0.0 (default) reproduces what was said; higher values are the most likely source of invented or swapped words. OpenAI and Parakeet ignore it.",
                Read = () => JsonValue.Create(TranscriptionTuning.Format(settings.TranscriptionTemperature)),
                Options = () => TranscriptionTuning.Temperatures.Select(t => new McpSettingOption(TranscriptionTuning.Format(t.Value), t.Label, true, null)).ToList(),
                Write = v => settings.TranscriptionTemperature = double.TryParse(Text(v), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var t) ? TranscriptionTuning.NormalizeTemperature(t)
                    : throw new McpConfigException("Use 0.0, 0.2, 0.5 or 1.0."),
            },
            new()
            {
                Id = Row("transcriptionThinking").McpId!, Title = Row("transcriptionThinking").ReportTitle!, Category = "models", Type = McpSettingType.Enum,
                Description = "Gemini thinking level before transcribing: minimal (default), low, medium, high. Models that reject minimal (3.7/3.8 Flash, Pro) run at low. OpenAI and Parakeet ignore it.",
                Read = () => JsonValue.Create(TranscriptionTuning.NormalizeThinking(settings.TranscriptionThinking)),
                Options = () => TranscriptionTuning.ThinkingLevels.Select(t => new McpSettingOption(t.Value, t.Label, true, null)).ToList(),
                Write = v => settings.TranscriptionThinking = TranscriptionTuning.NormalizeThinking(Text(v)),
            },
            new()
            {
                Id = Row("dictateCleanupEnabled").McpId!, Title = Row("dictateCleanupEnabled").ReportTitle!, Category = "models", Type = McpSettingType.Bool,
                ProposalOnly = true,
                Description = "Clean Up Dictation: after a Dictate recording is transcribed, a second, fast text model of the same provider (Gemini 3.5 Flash-Lite or GPT-5.4 mini) removes filler words and self-corrections and turns spoken punctuation into marks; the transcript is sent to that model. Only from 4 words; on a timeout or error the plain transcript is inserted. Off by default. Always waits for the user's approval.",
                Read = () => JsonValue.Create(settings.DictateCleanupEnabled),
                Write = v => settings.DictateCleanupEnabled = v is JsonValue b && b.TryGetValue<bool>(out var on) && on,
                UnavailableReason = () => DictationCleanup.ModelFor(settings.EffectiveSpeechEngine) == null
                    ? "Needs Gemini or OpenAI for speech recognition (WhisperShortcut Settings → Diktieren). It does not run with speech recognition on this PC or in offline mode."
                    : null,
            },
            GeminiModelSetting(prompt, "dictate_prompt.model", "Gemini-Modell Text bearbeiten"),
            OpenAiModelSetting(prompt, "dictate_prompt.openai_model", "OpenAI-Modell Text bearbeiten"),
            new()
            {
                Id = Row("offlineLlmId").McpId!, Title = Row("offlineLlmId").ReportTitle!, Category = "models", Type = McpSettingType.Enum,
                Description = "The language model used for Dictate Prompt on this PC. If it is not downloaded yet, the user downloads it in WhisperShortcut Settings → Dictate Prompt.",
                Read = () => JsonValue.Create(OfflineCatalog.LlmById(settings.OfflineLlmId).Id),
                Options = () => OfflineCatalog.Llms.Select(l => new McpSettingOption(l.Id, l.DisplayName, true, null)).ToList(),
                Write = v => settings.OfflineLlmId = Text(v),
            },
            ..HotkeySlots.All.Where(x => x.McpId != null).Select(x => HotkeySetting(settings, x)),
            new()
            {
                Id = Row("readAloudModel").McpId!, Title = Row("readAloudModel").ReportTitle!, Category = "models", Type = McpSettingType.Enum,
                Description = "The text-to-speech model Read Aloud uses. The selected text is sent to that provider.",
                Read = () => JsonValue.Create(ReadAloud.NormalizeModel(settings.ReadAloudModel)),
                Options = () => ReadAloud.Models.Select(m =>
                {
                    var needsKey = m.Provider == TtsProvider.OpenAI && settings.MissingKeyProvider(Engine.OpenAI) != null;
                    return new McpSettingOption(m.Id, m.Name, !needsKey, needsKey ? CloudProviders.OpenAi.MissingKeyText : null);
                }).ToList(),
                Write = v => settings.ReadAloudModel = ReadAloud.NormalizeModel(Text(v)),
            },
            VoiceSetting("readAloudVoiceGemini", TtsProvider.Gemini,
                () => settings.ReadAloudVoiceFor(TtsProvider.Gemini), v => settings.ReadAloudVoiceGemini = v),
            VoiceSetting("readAloudVoiceOpenAi", TtsProvider.OpenAI,
                () => settings.ReadAloudVoiceFor(TtsProvider.OpenAI), v => settings.ReadAloudVoiceOpenAi = v),
            new()
            {
                Id = Row("readAloudSpeed").McpId!, Title = Row("readAloudSpeed").ReportTitle!, Category = "read_aloud", Type = McpSettingType.Enum,
                Description = "Playback speed of Read Aloud as a number string. The pitch of the voice stays the same.",
                Read = () => JsonValue.Create(SpeedToken(settings.ReadAloudSpeed)),
                Options = () => ReadAloud.Speeds.Select(x => new McpSettingOption(SpeedToken(x), ReadAloud.SpeedLabel(x), true, null)).ToList(),
                Write = v => settings.ReadAloudSpeed = double.TryParse(Text(v), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                    ? ReadAloud.NormalizeSpeed(x) : ReadAloud.DefaultSpeed,
            },
            DescribedBool(settings, "readAloudSmartRewrite"),
            DescribedBool(settings, "autoPaste"),
            new()
            {
                Id = Row("clipboardAfterPaste").McpId!, Title = Row("clipboardAfterPaste").ReportTitle!, Category = "clipboard", Type = McpSettingType.Enum,
                Description = "What happens to the clipboard after auto-paste (no effect while clipboard.auto_paste is off). keep: the dictated text stays (default). restore: the previous clipboard comes back 3 s after pasting. clear: the clipboard is emptied 3 s after pasting, if it still holds the dictation.",
                Read = () => JsonValue.Create(Choices.AfterPaste.Token(settings.ClipboardAfterPaste)),
                Options = () => Choices.AfterPaste.All.Select(c => new McpSettingOption(c.Token, c.Label, true, null)).ToList(),
                Write = v => settings.ClipboardAfterPaste = Choices.AfterPaste.TryParse(Text(v), out var m) ? m
                    : throw new McpConfigException("Use keep, restore or clear."),
            },
            BoolSetting("clipboard.restore_after_paste", "Zwischenablage wiederherstellen (alt, siehe clipboard.after_paste)", "clipboard", () => settings.RestoreClipboard, v => settings.RestoreClipboard = v),
            DescribedBool(settings, "sounds"),
            DescribedBool(settings, "autoUpdateCheck"),
            new()
            {
                Id = "general.launch_at_login", Title = "Mit Windows starten", Category = "general", Type = McpSettingType.Bool,
                ProposalOnly = true,
                Description = "Start WhisperShortcut when the user signs in to Windows. Always waits for the user's approval.",
                Read = () => host.AutoStartEnabled is { } on ? JsonValue.Create(on) : null,
                Write = v =>
                {
                    var on = v is JsonValue b && b.TryGetValue<bool>(out var x) && x;
                    if (!host.SetAutoStart(on)) throw new McpConfigException("Der automatische Start konnte nicht geändert werden.");
                },
            },
        ];
    }

    private static JsonNode? Canonical(JsonNode? v)
    {
        if (v is JsonObject && TryHotkey(v, out var n)) return JsonValue.Create(n);
        if (v is JsonValue s && s.TryGetValue<string>(out var text) && HotkeyRules.TryNormalize(text, out var h)) return JsonValue.Create(h);
        return v;
    }

    /// <summary>Equal values (a hotkey in any accepted spelling equals its normalized form).</summary>
    public static bool SameValue(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(Canonical(a), Canonical(b));

    /// <summary>The active keys of features AI apps cannot change (empty ones are skipped by the caller).</summary>
    public static IReadOnlyList<(string Owner, string Key)> FixedHotkeys(Settings s) =>
        HotkeySlots.Assignments(s).Where(a => !IsMcpSlot(a)).Select(a => (OwnerLabel(a), a.Key)).ToList();

    private static bool IsMcpSlot(HotkeyAssignment a) =>
        a.TemplateId == null && !a.IsRightCtrlSwitch && HotkeySlots.Of(a.Action).McpId != null;

    // AI apps get the owner of a fixed key, not the user's template names.
    private static string OwnerLabel(HotkeyAssignment a) =>
        a.IsRightCtrlSwitch ? a.Owner : a.TemplateId != null ? "Tastenkürzel einer Vorlage" : "Tastenkürzel " + a.Owner;

    /// <summary>Validates the state the whole batch would leave: the hotkeys must stay distinct (also against the unchanged ones). Null = ok.</summary>
    public static string? ValidateBatch(IReadOnlyList<McpSetting> catalog, IReadOnlyList<(string Id, JsonNode? Value)> items, Settings settings)
    {
        var titles = catalog.Where(c => c.Type == McpSettingType.Hotkey).ToDictionary(c => c.Id, c => c.Title);
        // The batch's value for a shortcut ("" or one that is no key = off); the others stay as they are.
        string? Override(HotkeySlot slot)
        {
            if (slot.McpId == null || !items.Any(i => i.Id == slot.McpId)) return null;
            var value = items.First(i => i.Id == slot.McpId).Value;
            return TryHotkey(value, out var key) ? key : "";
        }
        var conflict = HotkeySlots.Check(settings, new HotkeyOverrides(Override), IsMcpSlot, takenOnly: true);
        if (conflict?.Other is not { } other) return null;
        string Title(HotkeyAssignment a) => titles.GetValueOrDefault(HotkeySlots.Of(a.Action).McpId ?? "") ?? "Tastenkürzel " + a.Owner;
        var shown = conflict.Display;
        bool offenderMcp = IsMcpSlot(conflict.Offender), otherMcp = IsMcpSlot(other);
        if (offenderMcp && otherMcp)
            return $"{Title(other)} and {Title(conflict.Offender)} would both be {shown}. Each shortcut must be different.";
        var (mine, fixedOne) = offenderMcp ? (conflict.Offender, other) : (other, conflict.Offender);
        return $"{Title(mine)} would be {shown}, which {OwnerLabel(fixedOne)} already uses. Each shortcut must be different.";
    }
}
