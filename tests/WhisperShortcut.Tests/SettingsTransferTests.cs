using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class SettingsTransferTests
{
    private static Settings Fresh() =>
        Settings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json"), new PlainSecretProtector());

    private static Settings Configured()
    {
        var s = Fresh();
        s.ApiKey = "AIza-test-123";
        s.Microphone = "Mic X";
        s.OfflineMode = true;
        s.SetKey(HotkeyAction.Dictate, "Ctrl+Shift+9");
        s.DictateSystemPrompt = "Diktier bitte ärztlich.";
        s.PromptModeSystemPrompt = "Formuliere höflich.";
        s.ChatSystemPrompt = "Antworte im Chat knapp.";
        s.DictatePromptTemplate = "Vorlage für neue Texte";
        s.Dictate = s.Dictate.Choose(ModelStep.Transcription, Engine.Gemini, GeminiModels.DictationMigrationTarget);
        s.Prompt = s.Prompt.Choose(ModelStep.Text, Engine.Gemini, "gemini-3.5-flash-lite");
        s.TranscriptionLanguage = "de";
        s.TranscriptionTemperature = 0.2;
        s.TranscriptionThinking = "high";
        s.PunctuationMode = PunctuationMode.SpokenOnly;
        s.DictateMode = DictateMode.Live;
        s.Sounds = true;
        s.AutoPaste = false;
        s.SendScreenshots = false;
        s.ReadAloudSmartRewrite = false;
        s.ReadAloudSpeed = 1.25;
        s.MeetingAudioMode = "mic";
        s.MeetingSummary = false;
        s.ClipboardAfterPaste = ClipboardAfterPaste.Clear;
        s.QuickActions = ["Eigene Aktion", "Kürzer fassen"];
        s.Glossary = ["Osteopathie", "Müller", "Faszien (not \"Faszin\")"];
        s.Templates =
        [
            new DictationTemplate
            {
                Id = "11111111-1111-1111-1111-111111111111",
                Name = "Behandlung",
                Instructions = "Gliedere den Text.",
                Hotkey = "Ctrl+Shift+1",
            },
        ];
        return s;
    }

    [Theory]
    [InlineData("readAloudSpeed", "\"abc\"")]
    [InlineData("autoPaste", "\"ja\"")]
    [InlineData("chatModel", "5")]
    [InlineData("quickActions", "\"Kürzer\"")]
    [InlineData("quickActions", "[null]")]
    public void Import_WithWrongType_IsRefusedAndChangesNothing(string key, string value)
    {
        var s = Configured();
        var before = s.Capture().Json;
        var file = $$"""
            {"format":"whispershortcut-settings","version":1,"glossary":["Neu"],
             "windows":{"dictateSystemPrompt":"Anders","{{key}}":{{value}}} }
            """;

        var ex = Assert.Throws<SettingsImportException>(() => SettingsTransfer.Read(file));

        Assert.Contains(key, ex.Message);
        Assert.Equal(before, s.Capture().Json);
    }

    [Fact]
    public void Apply_ThatThrows_LeavesSettingsUnchanged()
    {
        var s = Configured();
        var before = s.Capture().Json;
        var bad = new SettingsImport("windows", "0.7.23", [], ["Neu"],
            new JsonObject { ["readAloudSpeed"] = "abc" }, false);

        Assert.ThrowsAny<Exception>(() => SettingsTransfer.Apply(s, bad));

        Assert.Equal(before, s.Capture().Json);
    }

    [Fact]
    public void Export_WritesPortableFileWithoutSecrets()
    {
        var json = SettingsTransfer.Export(Configured(), "0.7.23", new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var root = JsonNode.Parse(json)!.AsObject();

        Assert.StartsWith("{\n  \"format\": \"whispershortcut-settings\"", json);
        Assert.Equal(SettingsTransfer.Format, root["format"]!.GetValue<string>());
        Assert.Equal(SettingsTransfer.Version, root["version"]!.GetValue<int>());
        Assert.Equal("2026-12-17T10:00:00Z", root["exportedAt"]!.GetValue<string>());
        Assert.Equal("windows", root["source"]!["platform"]!.GetValue<string>());
        Assert.Equal("0.7.23", root["source"]!["appVersion"]!.GetValue<string>());
        Assert.Contains("Müller", json);
        Assert.Contains("Kürzer", json);
        Assert.DoesNotContain("\\u00", json);

        var templates = root["templates"]!.AsArray();
        Assert.Equal("Behandlung", templates[0]!["name"]!.GetValue<string>());
        Assert.Equal("Gliedere den Text.", templates[0]!["instructions"]!.GetValue<string>());
        Assert.False(templates[0]!.AsObject().ContainsKey("id"));
        Assert.False(templates[0]!.AsObject().ContainsKey("hotkey"));

        var glossary = root["glossary"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(["Osteopathie", "Müller", "Faszien (not \"Faszin\")"], glossary);

        var windows = root["windows"]!.AsObject();
        Assert.Equal("gemini", windows["speechEngine"]!.GetValue<string>());
        Assert.Equal(GeminiModels.DictationMigrationTarget, windows["transcriptionModel"]!.GetValue<string>());
        Assert.Equal("gemini-3.5-flash-lite", windows["promptModel"]!.GetValue<string>());
        Assert.Equal("Diktier bitte ärztlich.", windows["dictateSystemPrompt"]!.GetValue<string>());
        Assert.Equal(0.2, windows["transcriptionTemperature"]!.GetValue<double>());
        Assert.True(windows["sounds"]!.GetValue<bool>());
        foreach (var key in windows.Select(p => p.Key))
            Assert.Contains(key, SettingsTransfer.WindowsKeys);

        Assert.DoesNotContain("AIza-test-123", json);
        Assert.DoesNotContain("apiKey", json);
        Assert.DoesNotContain("microphone", json);
        Assert.DoesNotContain("Mic X", json);
        Assert.DoesNotContain("Hotkey", json);
        Assert.DoesNotContain("Ctrl+Shift+1", json);
        Assert.DoesNotContain("offlineMode", json);
    }

    [Fact]
    public void RoundTrip_CopiesPortableSettingsAndKeepsLocalSecrets()
    {
        var a = Configured();
        var json = SettingsTransfer.Export(a, "0.7.23", DateTimeOffset.Parse("2026-12-17T10:00:00Z"));
        var imp = SettingsTransfer.Read(json);

        var b = Fresh();
        b.ApiKey = "B-local-key";
        b.Microphone = "Mic B";
        b.OfflineMode = false;
        b.SetKey(HotkeyAction.Dictate, "Ctrl+Alt+B");
        b.DictateSystemPrompt = "B bleibt nicht";

        var plan = SettingsTransfer.Plan(b, imp);
        Assert.Equal(1, plan.TemplatesAdded);
        Assert.Equal(0, plan.TemplatesReplaced);
        Assert.Equal(3, plan.GlossaryAdded);
        Assert.True(plan.PlatformSettingsChanged > 0);
        Assert.False(plan.OtherPlatformSkipped);

        SettingsTransfer.Apply(b, imp);

        Assert.Equal("B-local-key", b.ApiKey);
        Assert.Equal("Mic B", b.Microphone);
        Assert.False(b.OfflineMode);
        Assert.Equal("Ctrl+Alt+B", b.Key(HotkeyAction.Dictate));

        Assert.Equal("Diktier bitte ärztlich.", b.DictateSystemPrompt);
        Assert.Equal("Formuliere höflich.", b.PromptModeSystemPrompt);
        Assert.Equal("Antworte im Chat knapp.", b.ChatSystemPrompt);
        Assert.Equal("Vorlage für neue Texte", b.DictatePromptTemplate);
        Assert.Equal(GeminiModels.DictationMigrationTarget, b.Dictate.Gemini);
        Assert.Equal("gemini-3.5-flash-lite", b.Prompt.Gemini);
        Assert.Equal(Engine.Gemini, b.Dictate.Engine);
        Assert.Equal("de", b.TranscriptionLanguage);
        Assert.Equal(0.2, b.TranscriptionTemperature);
        Assert.Equal("high", b.TranscriptionThinking);
        Assert.Equal(PunctuationMode.SpokenOnly, b.PunctuationMode);
        Assert.Equal(DictateMode.Live, b.DictateMode);
        Assert.True(b.Sounds);
        Assert.False(b.AutoPaste);
        Assert.False(b.SendScreenshots);
        Assert.False(b.ReadAloudSmartRewrite);
        Assert.Equal(1.25, b.ReadAloudSpeed);
        Assert.Equal("mic", b.MeetingAudioMode);
        Assert.False(b.MeetingSummary);
        Assert.Equal(ClipboardAfterPaste.Clear, b.ClipboardAfterPaste);
        Assert.Equal(["Eigene Aktion", "Kürzer fassen"], b.QuickActions);
        Assert.Equal(["Osteopathie", "Müller", "Faszien (not \"Faszin\")"], b.Glossary);

        Assert.Single(b.Templates);
        Assert.Equal("Behandlung", b.Templates[0].Name);
        Assert.Equal("Gliedere den Text.", b.Templates[0].Instructions);
        Assert.Equal("", b.Templates[0].Hotkey);
        Assert.NotEqual("11111111-1111-1111-1111-111111111111", b.Templates[0].Id);
        Assert.True(Guid.TryParseExact(b.Templates[0].Id, "D", out _));
    }

    [Fact]
    public void TemplateMerge_ReplacesByNameAndKeepsHotkey()
    {
        var b = Fresh();
        var behandlungId = "22222222-2222-2222-2222-222222222222";
        var eigeneId = "33333333-3333-3333-3333-333333333333";
        b.Templates =
        [
            new DictationTemplate { Id = behandlungId, Name = "Behandlung", Instructions = "Alt", Hotkey = "Ctrl+Shift+1" },
            new DictationTemplate { Id = eigeneId, Name = "Eigene", Instructions = "Bleibt", Hotkey = "Ctrl+Shift+2" },
        ];
        b.ApiKey = "B-local-key";
        b.Microphone = "Mic B";
        b.SetKey(HotkeyAction.Prompt, "Alt+2");

        var json = """
            {
              "format": "whispershortcut-settings",
              "version": 1,
              "templates": [
                { "name": "behandlung ", "instructions": "Neuer Text" },
                { "name": "", "instructions": "weg" },
                { "name": "Leer", "instructions": "   " },
                { "name": "Nachricht", "instructions": "Kurz und freundlich" }
              ]
            }
            """;
        var imp = SettingsTransfer.Read(json);
        Assert.Equal(2, imp.Templates.Count);

        var plan = SettingsTransfer.Plan(b, imp);
        Assert.Equal(1, plan.TemplatesAdded);
        Assert.Equal(1, plan.TemplatesReplaced);

        SettingsTransfer.Apply(b, imp);

        Assert.Equal(3, b.Templates.Count);
        Assert.Equal(behandlungId, b.Templates[0].Id);
        Assert.Equal("Behandlung", b.Templates[0].Name);
        Assert.Equal("Neuer Text", b.Templates[0].Instructions);
        Assert.Equal("Ctrl+Shift+1", b.Templates[0].Hotkey);
        Assert.Equal(eigeneId, b.Templates[1].Id);
        Assert.Equal("Eigene", b.Templates[1].Name);
        Assert.Equal("Bleibt", b.Templates[1].Instructions);
        Assert.Equal("Ctrl+Shift+2", b.Templates[1].Hotkey);
        Assert.Equal("Nachricht", b.Templates[2].Name);
        Assert.Equal("Kurz und freundlich", b.Templates[2].Instructions);
        Assert.Equal("", b.Templates[2].Hotkey);
        Assert.True(Guid.TryParseExact(b.Templates[2].Id, "D", out _));
        Assert.Equal("B-local-key", b.ApiKey);
        Assert.Equal("Mic B", b.Microphone);
        Assert.Equal("Alt+2", b.Key(HotkeyAction.Prompt));
    }

    [Fact]
    public void GlossaryMerge_DedupesCaseInsensitively()
    {
        var b = Fresh();
        b.Glossary = ["Osteopathie", "Faszien"];
        var json = """
            {
              "format": "whispershortcut-settings",
              "version": 1,
              "glossary": [ " osteopathie", "Faszien", "", "  Neu  ", "neu" ]
            }
            """;
        var imp = SettingsTransfer.Read(json);
        var plan = SettingsTransfer.Plan(b, imp);
        Assert.Equal(1, plan.GlossaryAdded);

        SettingsTransfer.Apply(b, imp);
        Assert.Equal(["Osteopathie", "Faszien", "Neu"], b.Glossary);
    }

    [Fact]
    public void MacSection_ChangesOnlyTemplatesAndGlossary()
    {
        var b = Fresh();
        var eigeneId = "44444444-4444-4444-4444-444444444444";
        b.Templates = [new DictationTemplate { Id = eigeneId, Name = "Eigene", Instructions = "Bleibt", Hotkey = "Ctrl+Shift+3" }];
        b.Glossary = ["Alt"];
        b.DictateSystemPrompt = "B bleibt";
        b.Microphone = "Mic B";
        b.ApiKey = "B-local-key";
        b.SetKey(HotkeyAction.Dictate, "Ctrl+Alt+B");
        var model = b.Dictate.Gemini;

        var json = """
            {
              "format": "whispershortcut-settings",
              "version": 1,
              "source": { "platform": "mac", "appVersion": "1.2.3" },
              "templates": [ { "name": "Nachricht", "instructions": "Kurz." } ],
              "glossary": [ "Neu" ],
              "mac": { "dictationPrompt": "nur auf dem Mac" }
            }
            """;
        var imp = SettingsTransfer.Read(json);
        Assert.Equal("mac", imp.SourcePlatform);
        Assert.Equal("1.2.3", imp.SourceAppVersion);
        Assert.Null(imp.Windows);
        Assert.True(imp.HasOtherPlatformSection);

        var plan = SettingsTransfer.Plan(b, imp);
        Assert.True(plan.OtherPlatformSkipped);
        Assert.Equal(0, plan.PlatformSettingsChanged);
        Assert.Equal(1, plan.TemplatesAdded);
        Assert.Equal(0, plan.TemplatesReplaced);
        Assert.Equal(1, plan.GlossaryAdded);

        SettingsTransfer.Apply(b, imp);

        Assert.Equal(2, b.Templates.Count);
        Assert.Equal(eigeneId, b.Templates[0].Id);
        Assert.Equal("Ctrl+Shift+3", b.Templates[0].Hotkey);
        Assert.Equal("Nachricht", b.Templates[1].Name);
        Assert.Equal("Kurz.", b.Templates[1].Instructions);
        Assert.Equal("", b.Templates[1].Hotkey);
        Assert.Equal(["Alt", "Neu"], b.Glossary);
        Assert.Equal("B bleibt", b.DictateSystemPrompt);
        Assert.Equal(model, b.Dictate.Gemini);
        Assert.Equal("Mic B", b.Microphone);
        Assert.Equal("B-local-key", b.ApiKey);
        Assert.Equal("Ctrl+Alt+B", b.Key(HotkeyAction.Dictate));
    }

    [Fact]
    public void Read_RejectsGarbageWrongFormatAndNewerVersion()
    {
        var garbage = Assert.Throws<SettingsImportException>(() => SettingsTransfer.Read("not json"));
        Assert.Equal("Die Datei ist keine WhisperShortcut-Einstellungsdatei.", garbage.Message);

        var wrong = Assert.Throws<SettingsImportException>(() => SettingsTransfer.Read("{\"format\":\"x\"}"));
        Assert.Equal("Die Datei ist keine WhisperShortcut-Einstellungsdatei.", wrong.Message);

        var newer = Assert.Throws<SettingsImportException>(() =>
            SettingsTransfer.Read("{\"format\":\"whispershortcut-settings\",\"version\":2}"));
        Assert.Equal(
            "Die Datei stammt aus einer neueren WhisperShortcut-Version. Bitte zuerst WhisperShortcut aktualisieren.",
            newer.Message);
    }

    [Fact]
    public void WindowsKeys_AreJsonNamesOnTheDto()
    {
        // The compiled nested type already merges every partial of Settings.Dto.
        var dto = typeof(Settings).GetNestedType("Dto", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Settings.Dto");
        var names = new HashSet<string>(StringComparer.Ordinal);
        CollectJsonNames(dto, names);
        foreach (var key in SettingsTransfer.WindowsKeys)
            Assert.Contains(key, names);
    }

    [Fact]
    public void Summary_NamesOnlyWhatWouldChange()
    {
        Assert.Equal(
            "2 Vorlagen neu, 1 Vorlage ersetzt\n5 Begriffe fürs Glossar\n12 Einstellungen für Windows (Modelle, Anweisungen …)",
            SettingsTransfer.Summary(new SettingsImportPlan(2, 1, 5, 12, false)));
        Assert.Equal(
            "1 Vorlage neu\n1 Begriff fürs Glossar\n1 Einstellung für Windows (Modelle, Anweisungen …)",
            SettingsTransfer.Summary(new SettingsImportPlan(1, 0, 1, 1, false)));
        Assert.Equal("1 Vorlage ersetzt", SettingsTransfer.Summary(new SettingsImportPlan(0, 1, 0, 0, false)));
        Assert.Equal("2 Vorlagen ersetzt", SettingsTransfer.Summary(new SettingsImportPlan(0, 2, 0, 0, false)));
        Assert.Equal("1 Vorlage neu, 2 Vorlagen ersetzt", SettingsTransfer.Summary(new SettingsImportPlan(1, 2, 0, 0, false)));
        Assert.Equal("Die Datei enthält nichts Neues.", SettingsTransfer.Summary(new SettingsImportPlan(0, 0, 0, 0, false)));
        Assert.Equal(
            "2 Vorlagen neu\nEinstellungen vom Mac werden übersprungen, Vorlagen und Glossar passen für beide.",
            SettingsTransfer.Summary(new SettingsImportPlan(2, 0, 0, 0, true)));
        Assert.Equal(
            "Die Datei enthält nichts Neues.\nEinstellungen vom Mac werden übersprungen, Vorlagen und Glossar passen für beide.",
            SettingsTransfer.Summary(new SettingsImportPlan(0, 0, 0, 0, true)));
    }

    private static SettingsImport WindowsFile(string windows) =>
        SettingsTransfer.Read($$"""{"format":"whispershortcut-settings","version":1,"windows":{{windows}}}""");

    private static Settings LocalWithoutScreenshots()
    {
        var s = Fresh();
        s.Dictate = s.Dictate with { Engine = Engine.Local };
        s.Prompt = s.Prompt with { Engine = Engine.Gemini };
        s.SendScreenshots = false;
        return s;
    }

    [Theory]
    [InlineData("gemini", "Gemini")]
    [InlineData("openai", "OpenAI")]
    public void Preview_NamesRecognitionMovingToTheCloud(string engine, string name)
    {
        var s = LocalWithoutScreenshots();
        var before = s.Capture().Json;

        var summary = SettingsTransfer.Summary(SettingsTransfer.Plan(s, WindowsFile($$"""{"speechEngine":"{{engine}}"}""")));

        // Meetings follow dictation until an engine was picked for them.
        Assert.Contains($"Achtung: Diktate und Meetings werden danach nicht mehr auf diesem PC erkannt, sondern in der Cloud ({name}).", summary);
        Assert.DoesNotContain("Bildschirmfotos", summary);
        Assert.Equal(before, s.Capture().Json);
    }

    [Fact]
    public void Preview_NamesOnlyMeetings_WhenOnlyTheyMoveToTheCloud()
    {
        var plan = SettingsTransfer.Plan(LocalWithoutScreenshots(),
            WindowsFile("""{"meetingSpeechEngine":"gemini","meetingSpeechEngineExplicit":true}"""));

        Assert.Null(plan.DictationToCloud);
        Assert.Contains("Achtung: Meetings werden danach nicht mehr", SettingsTransfer.Summary(plan));
    }

    [Fact]
    public void Preview_NamesScreenshotsBeingSwitchedOn()
    {
        var summary = SettingsTransfer.Summary(SettingsTransfer.Plan(LocalWithoutScreenshots(), WindowsFile("""{"sendScreenshots":true}""")));

        Assert.Contains("Achtung: Das Mitschicken von Bildschirmfotos ist danach eingeschaltet.", summary);
        Assert.DoesNotContain("Cloud", summary);
    }

    /// <summary>The switch was on already, but the local text model never got a picture: the cloud model would.</summary>
    [Fact]
    public void Preview_NamesScreenshots_WhenTheTextEngineMakesThemTakeEffect()
    {
        var s = LocalWithoutScreenshots();
        s.SendScreenshots = true;
        s.Prompt = s.Prompt with { Engine = Engine.Local };

        Assert.True(SettingsTransfer.Plan(s, WindowsFile("""{"textEngine":"gemini"}""")).ScreenshotsTurnedOn);
    }

    [Fact]
    public void Preview_DoesNotWarn_WhenNothingNewLeavesThePc()
    {
        var file = WindowsFile("""{"speechEngine":"gemini","textEngine":"gemini","sendScreenshots":true}""");
        var cloud = LocalWithoutScreenshots();
        cloud.Dictate = cloud.Dictate with { Engine = Engine.Gemini };
        cloud.SendScreenshots = true;
        Assert.DoesNotContain("Achtung", SettingsTransfer.Summary(SettingsTransfer.Plan(cloud, file)));

        // Offline mode is not in the file and still keeps recognition on this PC.
        var offline = LocalWithoutScreenshots();
        offline.OfflineMode = true;
        Assert.Null(SettingsTransfer.Plan(offline, file).DictationToCloud);

        var toLocal = SettingsTransfer.Plan(cloud, WindowsFile("""{"speechEngine":"local","sendScreenshots":false}"""));
        Assert.DoesNotContain("Achtung", SettingsTransfer.Summary(toLocal));
    }

    private static void CollectJsonNames(Type type, HashSet<string> names)
    {
        foreach (var prop in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var attr = prop.GetCustomAttribute<JsonPropertyNameAttribute>();
            if (attr != null) names.Add(attr.Name);
        }
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            CollectJsonNames(nested, names);
    }
}
