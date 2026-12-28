using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class SettingsTests
{
    [Fact]
    public void DictateCleanup_OffByDefault_RoundTrips_AndStaysOffInNurDiktat()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wsw-cleanup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            Assert.False(Settings.Load(path, new PlainSecretProtector()).DictateCleanupEnabled);
            File.WriteAllText(path, "{}");
            var s = Settings.Load(path, new PlainSecretProtector());
            Assert.False(s.DictateCleanupEnabled);
            s.DictateCleanupEnabled = true;
            s.Save();
            var loaded = Settings.Load(path, new PlainSecretProtector());
            Assert.True(loaded.DictateCleanupEnabled);
            Assert.True(loaded.EffectiveDictateCleanup);
            loaded.DictationOnlyMode = true;
            Assert.False(loaded.EffectiveDictateCleanup);
            Assert.True(loaded.DictateCleanupEnabled); // hides, never deletes

            var row = Settings.Descriptors.Single(d => d.JsonKey == "dictateCleanupEnabled");
            Assert.Equal(SettingsPage.Dictate, row.Page);
            Assert.Equal(ControlKind.Toggle, row.Control);
            Assert.Equal("dictation.cleanup", row.McpId);
            Assert.Equal("Transkript vor dem Einfügen bereinigen", row.ReportTitle);
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class Reverse : ISecretProtector
    {
        public string Protect(string plain) => new(plain.Reverse().ToArray());
        public string? Unprotect(string stored) => new(stored.Reverse().ToArray());
    }

    [Fact]
    public void RoundTrip_KeyIsNotPlainOnDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new Reverse());
        Assert.Equal("Alt+1", s.Key(HotkeyAction.Dictate));
        Assert.Equal("Alt+2", s.Key(HotkeyAction.Prompt));
        Assert.Equal("Alt+7", s.Key(HotkeyAction.Glossary));
        Assert.Equal("gemini-3.5-transcribe", s.Dictate.Gemini);
        Assert.Equal("gemini-3.8-flash", s.Prompt.Gemini);

        s.ApiKey = "abc123SECRET";
        s.Glossary = new() { "Kubernetes", "Müller" };
        s.DictatePromptTemplate = "Mein Prompt";
        s.SetKey(HotkeyAction.Dictate, "Ctrl+Shift+X");
        s.SetKey(HotkeyAction.Glossary, "Ctrl+Alt+G");
        s.Save();

        Assert.DoesNotContain("abc123SECRET", File.ReadAllText(path));
        // '+' is written as \u002B, so the raw hotkey text is not in the file. The name is.
        Assert.Contains("\"glossaryHotkey\":", File.ReadAllText(path));
        var t = Settings.Load(path, new Reverse());
        Assert.Equal("abc123SECRET", t.ApiKey);
        Assert.Equal(new[] { "Kubernetes", "Müller" }, t.Glossary);
        Assert.Equal("Mein Prompt", t.DictatePromptTemplate);
        Assert.Equal("Ctrl+Shift+X", t.Key(HotkeyAction.Dictate));
        Assert.Equal("Ctrl+Alt+G", t.Key(HotkeyAction.Glossary));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void OfflineSettings_DefaultsAndRoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"dictateHotkey\":\"Ctrl+Shift+X\"}");
        var old = Settings.Load(path, new PlainSecretProtector());
        Assert.False(old.OfflineMode);
        Assert.Equal("", old.OfflineLlmId);
        Assert.Equal("Ctrl+Shift+K", old.Key(HotkeyAction.Glossary));

        old.OfflineMode = true;
        old.OfflineLlmId = "qwen3-4b-instruct-2507";
        old.Save();
        Assert.Contains("\"offlineMode\": true", File.ReadAllText(path));
        Assert.Contains("\"offlineLlmId\": \"qwen3-4b-instruct-2507\"", File.ReadAllText(path));
        Assert.Contains("\"glossaryHotkey\":", File.ReadAllText(path));
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.True(t.OfflineMode);
        Assert.Equal("qwen3-4b-instruct-2507", t.OfflineLlmId);
        Assert.Equal("Ctrl+Shift+K", t.Key(HotkeyAction.Glossary));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void CorruptFile_GivesDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{ nope");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("", s.ApiKey);
        Assert.True(File.Exists(path + ".bak"));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void DictateMode_DefaultsToDictateAndRoundTrips()
    {
        var path = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{}"); // an old file without the key
        var s = Settings.Load(path, new Reverse());
        Assert.Equal(DictateMode.Dictate, s.DictateMode);

        s.DictateMode = DictateMode.Live;
        s.Save();
        Assert.Contains("\"dictateMode\": \"live\"", File.ReadAllText(path));
        Assert.Equal(DictateMode.Live, Settings.Load(path, new Reverse()).DictateMode);

        File.WriteAllText(path, "{\"dictateMode\": \" LIVE \"}");
        Assert.Equal(DictateMode.Live, Settings.Load(path, new Reverse()).DictateMode);
        File.WriteAllText(path, "{\"dictateMode\": \"quatsch\"}");
        Assert.Equal(DictateMode.Dictate, Settings.Load(path, new Reverse()).DictateMode);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void PunctuationMode_DefaultsToAutomaticAndRoundTrips()
    {
        var path = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{}");
        var s = Settings.Load(path, new Reverse());
        Assert.Equal(PunctuationMode.Automatic, s.PunctuationMode);

        s.PunctuationMode = PunctuationMode.SpokenOnly;
        s.Save();
        Assert.Contains("\"punctuationMode\": \"spokenOnly\"", File.ReadAllText(path));
        Assert.Equal(PunctuationMode.SpokenOnly, Settings.Load(path, new Reverse()).PunctuationMode);

        File.WriteAllText(path, "{\"punctuationMode\": \"  SPOKENONLY \"}");
        Assert.Equal(PunctuationMode.SpokenOnly, Settings.Load(path, new Reverse()).PunctuationMode);
        File.WriteAllText(path, "{\"punctuationMode\": \"quatsch\"}");
        Assert.Equal(PunctuationMode.Automatic, Settings.Load(path, new Reverse()).PunctuationMode);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    private static string Tmp() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void RoundTrip_CustomPrompts()
    {
        var path = Tmp();
        var s = Settings.Load(path, new Reverse());
        s.DictateSystemPrompt = "Schreib alles klein.";
        s.PromptModeSystemPrompt = "Formuliere knapp.";
        s.Save();
        var l = Settings.Load(path, new Reverse());
        Assert.Equal("Schreib alles klein.", l.DictateSystemPrompt);
        Assert.Equal("Formuliere knapp.", l.PromptModeSystemPrompt);
    }

    [Fact]
    public void OldFile_WithoutPromptFields_LoadsEmpty()
    {
        var path = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"promptSystemPrompt\":\"Vorlage\"}");
        var l = Settings.Load(path, new Reverse());
        Assert.Equal("", l.DictateSystemPrompt);
        Assert.Equal("", l.PromptModeSystemPrompt);
        Assert.Equal("Vorlage", l.DictatePromptTemplate);
    }

    [Fact]
    public void Load_ReadsLegacyPromptSystemPrompt()
    {
        var path = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"promptSystemPrompt\":\"Alt\"}");
        var l = Settings.Load(path, new Reverse());
        Assert.Equal("Alt", l.DictatePromptTemplate);
        l.Save();
        var text = File.ReadAllText(path);
        Assert.Contains("dictatePromptTemplate", text);
        Assert.DoesNotContain("\"promptSystemPrompt\"", text);
    }

    [Fact]
    public void Load_NewKeyWinsOverLegacy()
    {
        var path = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"dictatePromptTemplate\":\"Neu\",\"promptSystemPrompt\":\"Alt\"}");
        var l = Settings.Load(path, new Reverse());
        Assert.Equal("Neu", l.DictatePromptTemplate);
    }

    [Fact]
    public void Load_NormalizesModels()
    {
        var path = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"promptModel\":\"gemini-3.7-flash\",\"transcriptionModel\":\"quatsch\",\"openAiPromptModel\":\"gpt-5\",\"openAiTranscriptionModel\":\"whisper-1\"}");
        var l = Settings.Load(path, new Reverse());
        Assert.Equal("gemini-3.8-flash", l.Prompt.Gemini);
        Assert.Equal(Settings.DefaultTranscriptionModel, l.Dictate.Gemini);
        Assert.Equal("gpt-6-sol", l.Prompt.OpenAi);
        Assert.Equal("gpt-transcribe", l.Dictate.OpenAi);
    }

    [Fact]
    public void Load_DropsNullGlossaryEntries_SoAddingATermDoesNotCrash()
    {
        var path = Tmp();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"glossary\":[null,\"Ramipril\",null]}");
        var l = Settings.Load(path, new Reverse());
        Assert.Equal(new[] { "Ramipril" }, l.Glossary);
        Assert.Equal(GlossaryAddResult.Added, GlossaryEdit.TryAdd(l.Glossary, "Goedde", out _));
        Assert.Equal(new[] { "Ramipril", "Goedde" }, l.Glossary);
    }

    [Fact]
    public void CustomOrEmpty_Cases()
    {
        var def = "Zeile eins\nZeile zwei";
        Assert.Equal("", Settings.CustomOrEmpty("Zeile eins\r\nZeile zwei\r\n", def));
        Assert.Equal("", Settings.CustomOrEmpty("  \r\n ", def));
        Assert.Equal("", Settings.CustomOrEmpty(null, def));
        Assert.Equal("a\nb", Settings.CustomOrEmpty("  a\r\nb \r\n", def));
    }

    private static string TempSettingsFile(string json)
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void Engines_OldFile_DefaultToGemini_OfflineUnchanged()
    {
        var path = TempSettingsFile("{\"offlineMode\":true,\"dictateHotkey\":\"Ctrl+Shift+X\"}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(Engine.Gemini, s.Dictate.Engine);
        Assert.Equal(Engine.Gemini, s.Prompt.Engine);
        Assert.True(s.OfflineMode);
        Assert.Equal("", s.OpenAiKey);
        Assert.Equal("gpt-transcribe", s.Dictate.OpenAi);
        Assert.Equal("gpt-6-sol", s.Prompt.OpenAi);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Engines_UnknownValue_IsGemini()
    {
        var path = TempSettingsFile("{\"speechEngine\":\"azure\",\"textEngine\":\"\"}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(Engine.Gemini, s.Dictate.Engine);
        Assert.Equal(Engine.Gemini, s.Prompt.Engine);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Engines_AndOpenAi_RoundTrip_KeyProtected()
    {
        var path = TempSettingsFile("{}");
        var s = Settings.Load(path, new Reverse());
        s.Dictate = s.Dictate with { Engine = Engine.Local };
        s.Prompt = s.Prompt with { Engine = Engine.OpenAI };
        s.OpenAiKey = "sk-SECRET123";
        s.Dictate = s.Dictate with { OpenAi = "gpt-4o-mini-transcribe" };
        s.Prompt = s.Prompt with { OpenAi = "gpt-6-luna" };
        s.Save();

        var raw = File.ReadAllText(path);
        Assert.DoesNotContain("sk-SECRET123", raw);
        Assert.Contains("\"speechEngine\": \"local\"", raw);
        Assert.Contains("\"textEngine\": \"openai\"", raw);

        var t = Settings.Load(path, new Reverse());
        Assert.Equal(Engine.Local, t.Dictate.Engine);
        Assert.Equal(Engine.OpenAI, t.Prompt.Engine);
        Assert.Equal("sk-SECRET123", t.OpenAiKey);
        Assert.Equal("gpt-4o-mini-transcribe", t.Dictate.OpenAi);
        Assert.Equal("gpt-6-luna", t.Prompt.OpenAi);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Load_MigratesPlaintextKeysAndRewritesFile()
    {
        var path = TempSettingsFile("""{"apiKey":"AIzaSyA1234567890abcdefghijklmnop","openAiKey":"sk-abcdefghijklmnopqrstuvwxyz123456"}""");
        var s = Settings.Load(path, new Reverse());
        Assert.Equal("AIzaSyA1234567890abcdefghijklmnop", s.ApiKey);
        Assert.Equal("sk-abcdefghijklmnopqrstuvwxyz123456", s.OpenAiKey);
        var raw = File.ReadAllText(path);
        Assert.DoesNotContain("AIzaSyA1234567890", raw);
        Assert.DoesNotContain("sk-abcdefghijklmnopqrstuvwxyz123456", raw);
        Assert.Contains("apiKeyProtected", raw);
        Assert.Contains("openAiKeyProtected", raw);
        Assert.DoesNotContain("\"apiKey\":", raw);
        Assert.DoesNotContain("\"openAiKey\":", raw);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void EffectiveEngines_OfflineMode_OverridesBoth()
    {
        var path = TempSettingsFile("{}");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.Dictate = s.Dictate with { Engine = Engine.OpenAI };
        s.Prompt = s.Prompt with { Engine = Engine.Gemini };
        Assert.Equal(Engine.OpenAI, s.EffectiveSpeechEngine);
        Assert.Equal(Engine.Gemini, s.EffectiveTextEngine);
        s.OfflineMode = true;
        Assert.Equal(Engine.Local, s.EffectiveSpeechEngine);
        Assert.Equal(Engine.Local, s.EffectiveTextEngine);
        s.Save();
        Assert.DoesNotContain("effective", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void MissingFile_GivesDefaults_WithoutCreatingIt()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("", s.ApiKey);
        Assert.Equal("", s.OpenAiKey);
        Assert.Equal("Alt+1", s.Key(HotkeyAction.Dictate));
        Assert.Equal(Engine.Gemini, s.Dictate.Engine);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void TrySave_WhenTheWriteFails_ReturnsGermanError_AndKeepsTheCallState()
    {
        var blocker = Path.GetTempFileName();
        try
        {
            var path = Path.Combine(blocker, "settings.json");
            var s = Settings.Load(path, new PlainSecretProtector());
            var before = s.Capture();
            s.ApiKey = "AIza-kept";
            s.OfflineMode = true;
            Assert.False(s.TrySave(out var error));
            Assert.Contains("Einstellungen", error);
            Assert.Equal("AIza-kept", s.ApiKey);
            Assert.True(s.OfflineMode);
            s.Restore(before);
            Assert.Equal("", s.ApiKey);
            Assert.False(s.OfflineMode);
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [Fact]
    public void TrySave_Success_WritesAndClearsTheError()
    {
        var path = TempSettingsFile("{}");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.Glossary = new() { "Alpha" };
        Assert.True(s.TrySave(out var error));
        Assert.Null(error);
        Assert.Contains("Alpha", File.ReadAllText(path));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Save_FlushesAndKeepsThePreviousFile()
    {
        var path = TempSettingsFile("{}");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.Glossary = new() { "Alpha" };
        s.Save();
        s.Glossary = new() { "Beta" };
        s.Save();

        Assert.Contains("Beta", File.ReadAllText(path));
        Assert.Contains("Alpha", File.ReadAllText(path + ".prev"));
        Assert.False(File.Exists(path + ".tmp"));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Load_EmptyOrCorruptFile_UsesPreviousBeforeDefaults()
    {
        var path = TempSettingsFile("{}");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.Glossary = new() { "Alpha" };
        s.SetKey(HotkeyAction.Dictate, "Ctrl+Shift+X");
        s.Save();
        s.Glossary = new() { "Beta" };
        s.Save();
        File.WriteAllText(path, "");
        var fromEmpty = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(new[] { "Alpha" }, fromEmpty.Glossary);
        Assert.Equal("Ctrl+Shift+X", fromEmpty.Key(HotkeyAction.Dictate));

        File.WriteAllText(path, "{ not json");
        var fromCorrupt = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(new[] { "Alpha" }, fromCorrupt.Glossary);
        Assert.True(File.Exists(path + ".bak"));

        File.WriteAllText(path + ".prev", "still not json");
        var fromNeither = Settings.Load(path, new PlainSecretProtector());
        Assert.Empty(fromNeither.Glossary);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Save_DoesNotReplacePreviousWithACorruptFile()
    {
        var path = TempSettingsFile("{}");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.Glossary = new() { "Alpha" };
        s.Save();
        s.Glossary = new() { "Beta" };
        s.Save();
        File.WriteAllText(path, "{ not json");
        var loaded = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(new[] { "Alpha" }, loaded.Glossary);
        loaded.Glossary = new() { "Gamma" };
        loaded.Save();
        Assert.Contains("Gamma", File.ReadAllText(path));
        Assert.Contains("Alpha", File.ReadAllText(path + ".prev"));
        Assert.DoesNotContain("not json", File.ReadAllText(path + ".prev"));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void UnprotectFailure_ClearsTheKey()
    {
        var path = TempSettingsFile("{\"apiKeyProtected\":\"x\",\"openAiKeyProtected\":\"y\"}");
        var s = Settings.Load(path, new ThrowingUnprotect());
        Assert.Equal("", s.ApiKey);
        Assert.Equal("", s.OpenAiKey);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void UnprotectNull_ClearsTheKey()
    {
        var path = TempSettingsFile("{\"apiKeyProtected\":\"x\",\"openAiKeyProtected\":\"y\"}");
        var s = Settings.Load(path, new NullUnprotect());
        Assert.Equal("", s.ApiKey);
        Assert.Equal("", s.OpenAiKey);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UndecryptableBlob_IsWrittenBackUntilTheUserSetsAKey(bool returnsNull)
    {
        ISecretProtector protector = returnsNull ? new NullUnprotect() : new ThrowingUnprotect();
        var path = TempSettingsFile("{\"apiKeyProtected\":\"blob-gemini\",\"openAiKeyProtected\":\"blob-openai\"}");
        var s = Settings.Load(path, protector);
        Assert.Equal("", s.ApiKey);
        Assert.Equal("", s.OpenAiKey);
        s.Glossary = new() { "Alpha" };
        s.Save();
        var raw = File.ReadAllText(path);
        Assert.Contains("\"apiKeyProtected\": \"blob-gemini\"", raw);
        Assert.Contains("\"openAiKeyProtected\": \"blob-openai\"", raw);

        var state = s.Capture();
        s.ApiKey = "replaced";
        s.Glossary = new() { "Beta" };
        s.Restore(state);
        Assert.Equal("", s.ApiKey);
        Assert.Equal(new[] { "Alpha" }, s.Glossary);
        s.Save();
        raw = File.ReadAllText(path);
        Assert.Contains("\"apiKeyProtected\": \"blob-gemini\"", raw);

        s.ApiKey = "new-key";
        s.Save();
        raw = File.ReadAllText(path);
        Assert.Contains("\"apiKeyProtected\": \"new-key\"", raw);
        Assert.Contains("\"openAiKeyProtected\": \"blob-openai\"", raw);

        s.OpenAiKey = "sk-new";
        s.OpenAiKey = "";
        s.Save();
        Assert.Contains("\"openAiKeyProtected\": \"\"", File.ReadAllText(path));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void EmptyKeys_AreStoredEmpty_NotProtected()
    {
        var path = TempSettingsFile("{}");
        var s = Settings.Load(path, new Reverse());
        s.ApiKey = "";
        s.OpenAiKey = "";
        s.Save();
        var raw = File.ReadAllText(path);
        Assert.Contains("\"apiKeyProtected\": \"\"", raw);
        Assert.Contains("\"openAiKeyProtected\": \"\"", raw);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void WhitespaceOnlyHotkeys_KeepDefaults()
    {
        var path = TempSettingsFile("{\"dictateHotkey\":\"  \",\"promptHotkey\":\"\",\"glossaryHotkey\":\"\\t\"}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("Ctrl+Shift+D", s.Key(HotkeyAction.Dictate));
        Assert.Equal("Ctrl+Shift+P", s.Key(HotkeyAction.Prompt));
        Assert.Equal("Ctrl+Shift+K", s.Key(HotkeyAction.Glossary));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    private sealed class ThrowingUnprotect : ISecretProtector
    {
        public string Protect(string plain) => plain;
        public string? Unprotect(string stored) => throw new InvalidOperationException("cannot decrypt");
    }

    private sealed class NullUnprotect : ISecretProtector
    {
        public string Protect(string plain) => plain;
        public string? Unprotect(string stored) => null;
    }
}

public class LogAndAudioTests
{
    [Fact]
    public async Task FileAudioSource_ReturnsFileBytes_AndWavDuration()
    {
        var path = Paths.TestAudio("diktat.wav");
        if (!File.Exists(path)) return;
        var src = new FileAudioSource(path);
        src.Start();
        var wav = await src.StopAsync();
        Assert.Equal(File.ReadAllBytes(path), wav);
        Assert.InRange(Wav.DurationSeconds(wav), 0.5, 120);
    }

    [Fact]
    public void AudioSilentException_HasGermanMicMessage()
    {
        var ex = new AudioSilentException();
        Assert.Contains("Mikrofon liefert Stille", ex.Message);
        Assert.Contains("Datenschutz", ex.Message);
    }

    [Fact]
    public void DurationSeconds_UnreadableOrNoFmt_IsZero()
    {
        Assert.Equal(0, Wav.DurationSeconds(new byte[8]));
        Assert.Equal(0, Wav.DurationSeconds(new byte[20]));
        var speech = TestWav.Speech();
        Assert.InRange(Wav.DurationSeconds(speech), 1.2, 1.4);
        Assert.Throws<InvalidDataException>(() => Wav.ReadMonoFloat("RIFFxxxxWAVE"u8.ToArray(), out _));
    }

    [Fact]
    public void Log_WritesLines_AndIsNoopBeforeInit()
    {
        Log.Init(null);
        Log.Info("ignored");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "wsw.log");
        Log.Init(path);
        Log.Info("hello");
        try { throw new InvalidOperationException("boom"); }
        catch (Exception ex) { Log.Error("bad", ex); }
        Log.Info("secret AIzaSyA1234567890abcdefghijklmnop");
        Log.Init(null);
        // Log is static and other test classes run in parallel: their lines may land here too, so look for ours only.
        var lines = File.ReadAllLines(path);
        Assert.DoesNotContain(lines, l => l.Contains("ignored"));
        int hello = Array.FindIndex(lines, l => l.Contains("INFO hello"));
        int bad = Array.FindIndex(lines, l => l.Contains("ERROR bad (InvalidOperationException: boom)"));
        Assert.True(hello >= 0 && bad > hello);
        Assert.Contains("Log_WritesLines_AndIsNoopBeforeInit", lines[bad]);
        Assert.DoesNotContain(lines, l => l.Contains("AIzaSyA1234567890"));
        Assert.Contains(lines, l => l.Contains("secret AIza…"));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Log_RotatesWhenFileExceedsLimit()
    {
        Log.Init(null);
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "wsw.log");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, new byte[Log.MaxFileBytes]);
        Log.Init(path);
        Log.Info("after-rotate");
        Log.Init(null);
        Assert.True(File.Exists(path + ".1"));
        Assert.Equal(Log.MaxFileBytes, new FileInfo(path + ".1").Length);
        Assert.Contains("after-rotate", File.ReadAllText(path));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Sounds_off_for_new_installs_on_for_old_files_and_round_trips()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.False(s.Sounds);

        s.Sounds = false;
        s.Save();
        Assert.False(Settings.Load(path, new PlainSecretProtector()).Sounds);

        File.WriteAllText(path, "{\"glossary\":[\"a\"]}"); // old file without the field
        Assert.True(Settings.Load(path, new PlainSecretProtector()).Sounds);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}

public class QuickActionTests
{
    private static string TempFile(string? json)
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        if (json != null) File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void OldFile_GetsDefaults()
    {
        var path = TempFile("{\"dictateHotkey\":\"Ctrl+Shift+X\"}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(QuickActionList.Defaults, s.QuickActions);
        Assert.Equal(5, s.QuickActions.Count);
    }

    private static readonly string[] OldDefaults =
    {
        "Als Anamnese, Befund und Therapie gliedern",
        "In Stichpunkten zusammenfassen",
        "Rechtschreibung und Grammatik korrigieren",
        "Kürzer fassen",
        "Freundlicher formulieren",
    };

    [Fact]
    public void OldMedicalDefaults_MigrateToNewDefaults()
    {
        var path = TempFile(System.Text.Json.JsonSerializer.Serialize(new { quickActions = OldDefaults }));
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(QuickActionList.Defaults, s.QuickActions);
        Assert.DoesNotContain("Als Anamnese, Befund und Therapie gliedern", s.QuickActions);
    }

    [Fact]
    public void CustomisedOldDefaults_AreKept()
    {
        var custom = (string[])OldDefaults.Clone();
        custom[4] = "Förmlicher formulieren";
        var path = TempFile(System.Text.Json.JsonSerializer.Serialize(new { quickActions = custom }));
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(custom, s.QuickActions);
    }

    [Fact]
    public void RoundTrip_KeepsCustomList()
    {
        var path = TempFile(null);
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(QuickActionList.Defaults, s.QuickActions);
        s.QuickActions = new() { "Eins", "Zwei" };
        s.Save();
        Assert.Contains("\"quickActions\":", File.ReadAllText(path));
        Assert.Equal(new[] { "Eins", "Zwei" }, Settings.Load(path, new PlainSecretProtector()).QuickActions);
    }

    [Fact]
    public void ExplicitEmptyList_StaysEmpty()
    {
        var path = TempFile(null);
        var s = Settings.Load(path, new PlainSecretProtector());
        s.QuickActions = new();
        s.Save();
        Assert.Empty(Settings.Load(path, new PlainSecretProtector()).QuickActions);
    }

    [Fact]
    public void Clean_TrimsCollapsesSkipsDedupesAndCaps()
    {
        var cleaned = QuickActionList.Clean(new string?[]
        {
            "  Kürzer   fassen ", "", "   ", null, "kürzer fassen", new string('x', 81), new string('y', 80),
            "A", "B", "C", "D", "E", "F", "G", "H", "I",
        });
        Assert.Equal(QuickActionList.Max, cleaned.Count);
        Assert.Equal(new[] { "Kürzer fassen", new string('y', 80), "A", "B", "C", "D", "E", "F", "G" }, cleaned);
    }
}

public class QuickActionRequestTests
{
    [Fact]
    public void SelectionAndBlankTranscript_UsesActionAlone() =>
        Assert.Equal(("Text", "Kürzer fassen", false), QuickActionRequest.Build("Kürzer fassen", "Text", "  ")!.Value);

    [Fact]
    public void SelectionAndTranscript_AppendsWhatWasSaid() =>
        Assert.Equal(("Text", "Kürzer fassen\n\nZusätzlich gesagt: bitte knapp", false),
            QuickActionRequest.Build("Kürzer fassen", "Text", " bitte knapp ")!.Value);

    [Fact]
    public void NoSelection_DictationBecomesTheText() =>
        Assert.Equal(("Patient klagt", "Kürzer fassen", true),
            QuickActionRequest.Build("Kürzer fassen", null, " Patient klagt ")!.Value);

    [Fact]
    public void NoSelection_IsComposeTurn_NoHistoryGoesAlong()
    {
        var r = QuickActionRequest.Build("Kürzer fassen", null, " Patient klagt ")!.Value;
        Assert.True(r.FromDictation);
        Assert.Equal("Patient klagt", r.Selection);
        Assert.False(PromptConversationMemory.Includes(isCompose: r.FromDictation, offline: false));
    }

    [Fact]
    public void WithSelection_IsNotFromDictation()
    {
        Assert.False(QuickActionRequest.Build("Kürzer fassen", "Text", "")!.Value.FromDictation);
        Assert.False(QuickActionRequest.Build("Kürzer fassen", "Text", "bitte knapp")!.Value.FromDictation);
    }

    [Fact]
    public void NothingToApplyTo_IsNull()
    {
        Assert.Null(QuickActionRequest.Build("Kürzer fassen", "", " "));
        Assert.Null(QuickActionRequest.Build("Kürzer fassen", null, ""));
    }

    [Fact]
    public void Microphone_DefaultsEmptyAndRoundTrips()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"dictateHotkey\":\"Ctrl+Shift+X\"}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("", s.Microphone);

        s.Microphone = "Headset (USB Audio)";
        s.Save();
        Assert.Contains("\"microphone\": \"Headset (USB Audio)\"", File.ReadAllText(path));
        Assert.Equal("Headset (USB Audio)", Settings.Load(path, new PlainSecretProtector()).Microphone);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void PasteOptions_Defaults_RoundTrip_AndOldFileLoadsAsRestore()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.True(s.AutoPaste);
        // New installs leave the dictation on the clipboard, like the Mac.
        Assert.Equal(ClipboardAfterPaste.KeepDictation, s.ClipboardAfterPaste);
        Assert.False(s.RestoreClipboard);

        s.AutoPaste = false;
        s.ClipboardAfterPaste = ClipboardAfterPaste.Clear;
        s.Save();
        Assert.Contains("\"clipboardAfterPaste\": \"clear\"", File.ReadAllText(path));
        Assert.Contains("\"restoreClipboard\": false", File.ReadAllText(path)); // still written for older versions
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.False(t.AutoPaste);
        Assert.Equal(ClipboardAfterPaste.Clear, t.ClipboardAfterPaste);

        t.ClipboardAfterPaste = ClipboardAfterPaste.RestorePrevious;
        t.Save();
        Assert.Contains("\"restoreClipboard\": true", File.ReadAllText(path));
        Assert.Equal(ClipboardAfterPaste.RestorePrevious, Settings.Load(path, new PlainSecretProtector()).ClipboardAfterPaste);

        File.WriteAllText(path, "{\"glossary\":[\"a\"]}"); // old file without the fields: restore was the old default
        var u = Settings.Load(path, new PlainSecretProtector());
        Assert.True(u.AutoPaste);
        Assert.Equal(ClipboardAfterPaste.RestorePrevious, u.ClipboardAfterPaste);

        File.WriteAllText(path, "{\"restoreClipboard\":false}"); // old file with the switch off
        Assert.Equal(ClipboardAfterPaste.KeepDictation, Settings.Load(path, new PlainSecretProtector()).ClipboardAfterPaste);
        File.WriteAllText(path, "{\"restoreClipboard\":true}");
        Assert.Equal(ClipboardAfterPaste.RestorePrevious, Settings.Load(path, new PlainSecretProtector()).ClipboardAfterPaste);
        // The new field wins over the old switch; an unknown value falls back to the switch.
        File.WriteAllText(path, "{\"restoreClipboard\":true,\"clipboardAfterPaste\":\"keep\"}");
        Assert.Equal(ClipboardAfterPaste.KeepDictation, Settings.Load(path, new PlainSecretProtector()).ClipboardAfterPaste);
        File.WriteAllText(path, "{\"restoreClipboard\":false,\"clipboardAfterPaste\":\"later\"}");
        Assert.Equal(ClipboardAfterPaste.KeepDictation, Settings.Load(path, new PlainSecretProtector()).ClipboardAfterPaste);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void RestoreClipboard_IsAViewOfTheMode()
    {
        var s = Settings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json"), new PlainSecretProtector());
        s.RestoreClipboard = true;
        Assert.Equal(ClipboardAfterPaste.RestorePrevious, s.ClipboardAfterPaste);
        s.RestoreClipboard = false;
        Assert.Equal(ClipboardAfterPaste.KeepDictation, s.ClipboardAfterPaste);
        s.ClipboardAfterPaste = ClipboardAfterPaste.Clear;
        s.RestoreClipboard = false; // "off" leaves "clear" alone
        Assert.Equal(ClipboardAfterPaste.Clear, s.ClipboardAfterPaste);
        Assert.False(s.RestoreClipboard);
    }

    [Fact]
    public void AutoUpdateCheck_defaults_on_and_round_trips()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.True(s.AutoUpdateCheck);

        s.AutoUpdateCheck = false;
        s.Save();
        Assert.False(Settings.Load(path, new PlainSecretProtector()).AutoUpdateCheck);

        File.WriteAllText(path, "{\"glossary\":[\"a\"]}");
        Assert.True(Settings.Load(path, new PlainSecretProtector()).AutoUpdateCheck);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    private static string TempSettingsPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "settings.json");
    }

    [Fact]
    public void Templates_RoundTrip()
    {
        var path = TempSettingsPath();
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Empty(s.Templates);
        Assert.Equal("", s.Key(HotkeyAction.TemplatePicker));
        Assert.Equal("", s.LastTemplateId);

        var a = new DictationTemplate { Name = "Anamnese", Instructions = "Zeile 1\nZeile 2\n\nZeile 4", Hotkey = "Ctrl+Shift+1" };
        var b = new DictationTemplate { Name = "Brief", Instructions = "Schreibe einen Brief.", Hotkey = "" };
        s.Templates = new() { a, b };
        s.SetKey(HotkeyAction.TemplatePicker, "Ctrl+Shift+T");
        s.LastTemplateId = b.Id;
        s.Save();

        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(2, t.Templates.Count);
        Assert.Equal(a.Id, t.Templates[0].Id);
        Assert.Equal("Anamnese", t.Templates[0].Name);
        Assert.Equal("Zeile 1\nZeile 2\n\nZeile 4", t.Templates[0].Instructions);
        Assert.Equal("Ctrl+Shift+1", t.Templates[0].Hotkey);
        Assert.Equal(b.Id, t.Templates[1].Id);
        Assert.Equal("", t.Templates[1].Hotkey);
        Assert.Equal("Ctrl+Shift+T", t.Key(HotkeyAction.TemplatePicker));
        Assert.Equal(b.Id, t.LastTemplateId);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Templates_OldFileWithoutTheKeys_LoadsEmptyAndKeepsOtherFields()
    {
        var path = TempSettingsPath();
        File.WriteAllText(path, "{\"dictateHotkey\":\"Ctrl+Shift+X\",\"glossary\":[\"Müller\"],\"sounds\":false}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Empty(s.Templates);
        Assert.Equal("", s.Key(HotkeyAction.TemplatePicker));
        Assert.Equal("", s.LastTemplateId);
        Assert.Equal("Ctrl+Shift+X", s.Key(HotkeyAction.Dictate));
        Assert.Equal(new[] { "Müller" }, s.Glossary);
        Assert.False(s.Sounds);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Templates_EntryWithMissingIdAndNullFields_GetsFreshIdAndEmptyStrings()
    {
        var path = TempSettingsPath();
        File.WriteAllText(path, "{\"templates\":[null,{\"name\":null,\"instructions\":null,\"hotkey\":null},{\"id\":\"  \",\"name\":\"X\",\"instructions\":\"a\\r\\nb\"}],\"templateHotkey\":null,\"glossary\":[\"G\"]}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(2, s.Templates.Count);
        Assert.True(Guid.TryParse(s.Templates[0].Id, out _));
        Assert.Equal("", s.Templates[0].Name);
        Assert.Equal("", s.Templates[0].Instructions);
        Assert.Equal("", s.Templates[0].Hotkey);
        Assert.True(Guid.TryParse(s.Templates[1].Id, out _));
        Assert.NotEqual(s.Templates[0].Id, s.Templates[1].Id);
        Assert.Equal("a\nb", s.Templates[1].Instructions);
        Assert.Equal("", s.Key(HotkeyAction.TemplatePicker));
        Assert.Equal(new[] { "G" }, s.Glossary);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Screenshots_DefaultsOffAndEmpty_OldFileLoadsDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"dictateHotkey\":\"Ctrl+Shift+X\"}");
        var old = Settings.Load(path, new PlainSecretProtector());
        Assert.False(old.SendScreenshots);
        Assert.Equal("", old.Key(HotkeyAction.Screenshot));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Screenshots_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.SendScreenshots = true;
        s.SetKey(HotkeyAction.Screenshot, "Ctrl+Shift+S");
        s.Save();
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.True(t.SendScreenshots);
        Assert.Equal("Ctrl+Shift+S", t.Key(HotkeyAction.Screenshot));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Meeting_settings_default_round_trip_and_unknown_mode()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("", s.Key(HotkeyAction.Meeting));
        Assert.Equal("auto", s.MeetingAudioMode);
        Assert.True(s.MeetingSummary);

        s.SetKey(HotkeyAction.Meeting, "Ctrl+Shift+M");
        s.MeetingAudioMode = "mix";
        s.MeetingSummary = false;
        s.Save();
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("Ctrl+Shift+M", t.Key(HotkeyAction.Meeting));
        Assert.Equal("mix", t.MeetingAudioMode);
        Assert.False(t.MeetingSummary);

        File.WriteAllText(path, "{\"meetingAudioMode\":\"bogus\",\"meetingHotkey\":\"\"}");
        var u = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("auto", u.MeetingAudioMode);
        Assert.Equal("", u.Key(HotkeyAction.Meeting));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void LiveDictateHotkey_defaults_to_suggestion_switched_off_and_round_trips()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("Alt+5", s.Key(HotkeyAction.LiveDictate));
        Assert.Equal("", s.ActiveKey(HotkeyAction.LiveDictate));

        s.SetKey(HotkeyAction.LiveDictate, "Ctrl+Alt+L");
        s.Save();
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("Ctrl+Alt+L", t.Key(HotkeyAction.LiveDictate));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
    [Fact]
    public void ReadAloud_WindowsVoiceAndRewritePrompt_DefaultsAndRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("", s.ReadAloudVoiceSystem);
        Assert.Equal("", s.ReadAloudRewritePrompt);
        Assert.Equal(ReadAloud.DefaultRewritePrompt, s.EffectiveReadAloudRewritePrompt);
        Assert.Equal(ReadAloud.DefaultModel, s.EffectiveReadAloudModel.Id);
        s.OfflineMode = true;
        Assert.Equal(TtsProvider.System, s.EffectiveReadAloudModel.Provider);

        s.ReadAloudVoiceSystem = "Microsoft Hedda Desktop";
        s.ReadAloudRewritePrompt = "Lies es kurz vor.";
        s.Save();
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("Microsoft Hedda Desktop", t.ReadAloudVoiceFor(TtsProvider.System));
        Assert.Equal("Lies es kurz vor.", t.EffectiveReadAloudRewritePrompt);

        // Saving the default text stores "", so a later improvement of the default reaches the user.
        t.ReadAloudRewritePrompt = ReadAloud.DefaultRewritePrompt;
        t.Save();
        Assert.Equal("", Settings.Load(path, new PlainSecretProtector()).ReadAloudRewritePrompt);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Meetings_NewInstall_MacDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(Engine.Gemini, s.MeetingTranscription.Engine);
        Assert.Equal(Settings.DefaultTranscriptionModel, s.MeetingTranscription.Gemini);
        Assert.Equal("gemini-3.5-flash-lite", s.MeetingText.Gemini);
        Assert.Equal(60, s.MeetingChunkSeconds);
        Assert.Equal(90, s.MeetingSafeguardMinutes);
        s.OfflineMode = true;
        Assert.Equal(Engine.Local, s.EffectiveMeetingSpeechEngine);
        Assert.Equal(Engine.Local, s.EffectiveMeetingTextEngine);
    }

    [Fact]
    public void Meetings_OlderFile_KeepsTheDictationProviders()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, """
            { "speechEngine": "openai", "textEngine": "local", "openAiTranscriptionModel": "gpt-4o-mini-transcribe",
              "transcriptionModel": "gemini-3.8-flash", "openAiPromptModel": "gpt-6-luna" }
            """);
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(Engine.OpenAI, s.MeetingTranscription.Engine);
        Assert.Equal("gpt-4o-mini-transcribe", s.MeetingTranscription.OpenAi);
        Assert.Equal("gemini-3.1-flash-lite", s.MeetingTranscription.Gemini);
        Assert.Equal(Engine.Local, s.MeetingText.Engine);
        Assert.Equal("gpt-6-luna", s.MeetingText.OpenAi);
        Assert.Equal("gemini-3.5-flash-lite", s.MeetingText.Gemini);
        Directory.Delete(dir, true);
    }

    private static Settings LoadJson(string json)
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, json);
        try { return Settings.Load(path, new PlainSecretProtector()); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void MeetingEngine_Unset_FollowsDictation()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.False(s.MeetingSpeechEngineExplicit);
        Assert.Equal(Engine.Gemini, s.EffectiveMeetingSpeechEngine); // unset + Gemini dictation
        s.Dictate = s.Dictate with { Engine = Engine.Local };
        Assert.Equal(Engine.Local, s.EffectiveMeetingSpeechEngine);  // unset + Local dictation: no cloud
        s.Dictate = s.Dictate with { Engine = Engine.OpenAI };
        Assert.Equal(Engine.OpenAI, s.EffectiveMeetingSpeechEngine);
    }

    [Fact]
    public void MeetingEngine_Explicit_IgnoresDictation()
    {
        var s = Settings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json"), new PlainSecretProtector());
        s.Dictate = s.Dictate with { Engine = Engine.Local };
        s.MeetingTranscription = s.MeetingTranscription with { Engine = Engine.OpenAI };
        s.MeetingSpeechEngineExplicit = true;
        Assert.Equal(Engine.OpenAI, s.EffectiveMeetingSpeechEngine);
        s.Dictate = s.Dictate with { Engine = Engine.Gemini };
        s.MeetingTranscription = s.MeetingTranscription with { Engine = Engine.Local };
        Assert.Equal(Engine.Local, s.EffectiveMeetingSpeechEngine);
        s.OfflineMode = true; // Offline-Modus wins over an explicit cloud pick
        s.MeetingTranscription = s.MeetingTranscription with { Engine = Engine.Gemini };
        Assert.Equal(Engine.Local, s.EffectiveMeetingSpeechEngine);
    }

    [Fact]
    public void MeetingEngine_ExplicitFlag_RoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.Dictate = s.Dictate with { Engine = Engine.Local };
        s.Save();
        Assert.False(Settings.Load(path, new PlainSecretProtector()).MeetingSpeechEngineExplicit);
        s.MeetingTranscription = s.MeetingTranscription with { Engine = Engine.Gemini };
        s.MeetingSpeechEngineExplicit = true;
        s.Save();
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.True(t.MeetingSpeechEngineExplicit);
        Assert.Equal(Engine.Gemini, t.EffectiveMeetingSpeechEngine);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void MeetingEngine_Migration_OldFileWithoutFlag()
    {
        // The old default was written into every file: Gemini = never chosen, so an offline-dictation user stays offline.
        var offline = LoadJson("""{ "speechEngine": "local", "meetingSpeechEngine": "gemini" }""");
        Assert.False(offline.MeetingSpeechEngineExplicit);
        Assert.Equal(Engine.Local, offline.EffectiveMeetingSpeechEngine);
        // A non-default value was a pick.
        var picked = LoadJson("""{ "speechEngine": "gemini", "meetingSpeechEngine": "local" }""");
        Assert.True(picked.MeetingSpeechEngineExplicit);
        Assert.Equal(Engine.Local, picked.EffectiveMeetingSpeechEngine);
        // No meeting key at all: follows dictation, as before.
        var none = LoadJson("""{ "speechEngine": "openai" }""");
        Assert.False(none.MeetingSpeechEngineExplicit);
        Assert.Equal(Engine.OpenAI, none.EffectiveMeetingSpeechEngine);
        // An explicit flag in the file wins over the guess.
        var flagged = LoadJson("""{ "speechEngine": "local", "meetingSpeechEngine": "gemini", "meetingSpeechEngineExplicit": true }""");
        Assert.Equal(Engine.Gemini, flagged.EffectiveMeetingSpeechEngine);
    }

    [Fact]
    public void Meetings_RoundTrip_AndUnknownValuesFallBack()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.MeetingTranscription = s.MeetingTranscription with { Engine = Engine.Local };
        s.MeetingText = s.MeetingText with { Engine = Engine.OpenAI };
        s.MeetingText = s.MeetingText with { OpenAi = "gpt-5.4-mini" };
        s.MeetingChunkSeconds = 30;
        s.MeetingSafeguardMinutes = 0;
        s.Save();
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(Engine.Local, t.MeetingTranscription.Engine);
        Assert.Equal(Engine.OpenAI, t.MeetingText.Engine);
        Assert.Equal("gpt-5.4-mini", t.MeetingText.OpenAi);
        Assert.Equal(30, t.MeetingChunkSeconds);
        Assert.Equal(0, t.MeetingSafeguardMinutes);

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"meetingChunkSeconds\": 30", "\"meetingChunkSeconds\": 25"));
        Assert.Equal(60, Settings.Load(path, new PlainSecretProtector()).MeetingChunkSeconds);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Chat_NewInstall_MacDefaults_AndRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("Alt+6", s.ActiveKey(HotkeyAction.Chat));
        Assert.Equal(Engine.Gemini, s.EffectiveChat.Engine);
        Assert.Equal("gemini-3.8-flash", s.EffectiveChat.Model);
        Assert.True(s.ChatWebSearch);
        Assert.True(s.ChatCloseOnFocusLoss);
        Assert.Equal("", s.ChatSystemPrompt);

        s.Chat = s.Chat with { Engine = Engine.OpenAI };
        s.Chat = s.Chat with { OpenAi = "gpt-6-luna" };
        s.ChatWebSearch = false;
        s.ChatCloseOnFocusLoss = false;
        s.ChatSystemPrompt = "Antworte knapp.";
        s.SetOn(HotkeyAction.Chat, false);
        s.Save();
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(Engine.OpenAI, t.Chat.Engine);
        Assert.Equal("gpt-6-luna", t.EffectiveChat.Model);
        Assert.False(t.ChatWebSearch);
        Assert.False(t.ChatCloseOnFocusLoss);
        Assert.Equal("Antworte knapp.", t.ChatSystemPrompt);
        Assert.Equal("", t.ActiveKey(HotkeyAction.Chat));
        t.OfflineMode = true;
        Assert.Equal(Engine.Local, t.EffectiveChat.Engine);
        Assert.Equal(ModelPickers.LocalId, t.EffectiveChat.Model);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Chat_OlderFile_FollowsDictatePrompt_AndKeyStaysOffWhenTaken()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, """
            { "textEngine": "openai", "openAiPromptModel": "gpt-5.4-mini", "templateHotkey": "Alt+6" }
            """);
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(Engine.OpenAI, s.Chat.Engine);
        Assert.Equal("gpt-5.4-mini", s.Chat.OpenAi);
        Assert.Equal("Alt+6", s.Key(HotkeyAction.Chat));
        Assert.False(s.IsOn(HotkeyAction.Chat)); // Alt+6 already opens the template picker

        File.WriteAllText(path, """{ "textEngine": "gemini" }""");
        Assert.Equal("Alt+6", Settings.Load(path, new PlainSecretProtector()).ActiveKey(HotkeyAction.Chat));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void ReadAloud_Defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(ReadAloud.DefaultModel, s.ReadAloudModel);
        Assert.Equal("gemini-3.8-flash-lite-tts", s.ReadAloudTtsModel.Id);
        Assert.Equal("Charon", s.ReadAloudVoiceGemini);
        Assert.Equal("alloy", s.ReadAloudVoiceOpenAi);
        Assert.Equal("Charon", s.ReadAloudVoiceFor(TtsProvider.Gemini));
        Assert.Equal("alloy", s.ReadAloudVoiceFor(TtsProvider.OpenAI));
        Assert.Equal(1.0, s.ReadAloudSpeed);
        Assert.True(s.ReadAloudSmartRewrite);
    }

    [Fact]
    public void ReadAloud_AllFieldsRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.SetKey(HotkeyAction.ReadAloud, "Alt+8");
        s.SetOn(HotkeyAction.ReadAloud, false);
        s.ReadAloudModel = "gemini-3.8-flash-tts";
        s.ReadAloudVoiceGemini = "Kore";
        s.ReadAloudVoiceOpenAi = "marin";
        s.ReadAloudSpeed = 1.5;
        s.ReadAloudSmartRewrite = false;
        s.Save();

        var json = File.ReadAllText(path);
        foreach (var name in new[] { "readAloudHotkey", "readAloudHotkeyEnabled", "readAloudModel", "readAloudVoiceGemini",
                     "readAloudVoiceOpenAi", "readAloudSpeed", "readAloudSmartRewrite" })
            Assert.Contains($"\"{name}\":", json);

        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal("Alt+8", t.Key(HotkeyAction.ReadAloud));
        Assert.False(t.IsOn(HotkeyAction.ReadAloud));
        Assert.Equal("gemini-3.8-flash-tts", t.ReadAloudModel);
        Assert.Equal(TtsProvider.Gemini, t.ReadAloudTtsModel.Provider);
        Assert.Equal("Kore", t.ReadAloudVoiceGemini);
        Assert.Equal("marin", t.ReadAloudVoiceOpenAi);
        Assert.Equal(1.5, t.ReadAloudSpeed);
        Assert.False(t.ReadAloudSmartRewrite);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void ReadAloud_BadValuesFallBackToDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"readAloudModel\":\"nope\",\"readAloudVoiceGemini\":\"charon\",\"readAloudVoiceOpenAi\":\"Kore\","
            + "\"readAloudSpeed\":3.3}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(ReadAloud.DefaultModel, s.ReadAloudModel);
        Assert.Equal("Charon", s.ReadAloudVoiceGemini);   // ids are case-sensitive
        Assert.Equal("alloy", s.ReadAloudVoiceOpenAi);
        Assert.Equal(1.0, s.ReadAloudSpeed);

        File.WriteAllText(path, "{\"readAloudModel\":\"gemini-3.1-flash-tts-preview\"}");
        Assert.Equal(ReadAloud.DefaultModel, Settings.Load(path, new PlainSecretProtector()).ReadAloudModel);
        Directory.Delete(dir, true);
    }

    private static string WriteSettings(string json)
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void Load_RetiredGpt4oTranscribe_ForwardsDictateAndMeeting()
    {
        var path = WriteSettings("""
            {
              "speechEngine": "openai",
              "openAiTranscriptionModel": "gpt-4o-transcribe",
              "meetingSpeechEngine": "openai",
              "meetingOpenAiTranscriptionModel": "gpt-4o-transcribe"
            }
            """);
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(OpenAiModels.KeywordModel, s.Dictate.OpenAi);
        Assert.Equal(OpenAiModels.KeywordModel, s.MeetingTranscription.OpenAi);
        var kept = WriteSettings("{\"openAiTranscriptionModel\":\"gpt-4o-mini-transcribe\"}");
        Assert.Equal("gpt-4o-mini-transcribe", Settings.Load(kept, new PlainSecretProtector()).Dictate.OpenAi);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
        Directory.Delete(Path.GetDirectoryName(kept)!, true);
    }

    [Fact]
    public void Load_RetiredMiniTts_MovesToGeminiWhenAKeyExists_ElseTheWindowsVoice_AndStays()
    {
        var withKey = WriteSettings("""{ "readAloudModel": "gpt-4o-mini-tts", "apiKey": "gemini-key" }""");
        var gemini = Settings.Load(withKey, new PlainSecretProtector());
        Assert.Equal(ReadAloud.DefaultModel, gemini.ReadAloudModel);
        Assert.Contains("\"readAloudModel\": \"gemini-3.8-flash-lite-tts\"", File.ReadAllText(withKey));
        Assert.DoesNotContain("gpt-4o-mini-tts", File.ReadAllText(withKey));

        var path = WriteSettings("""{ "readAloudModel": "gpt-4o-mini-tts", "openAiKey": "sk-test" }""");
        var windows = Settings.Load(path, new PlainSecretProtector());
        Assert.Equal(ReadAloud.SystemModel, windows.ReadAloudModel);
        Assert.Contains("\"readAloudModel\": \"system-windows\"", File.ReadAllText(path));

        // A Gemini key added later does not move the user off the Windows voice.
        windows.ApiKey = "gemini-key";
        windows.Save();
        Assert.Equal(ReadAloud.SystemModel, Settings.Load(path, new PlainSecretProtector()).ReadAloudModel);
        Directory.Delete(Path.GetDirectoryName(withKey)!, true);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
