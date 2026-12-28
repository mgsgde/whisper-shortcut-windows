using System.Buffers.Binary;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class DictationPipelineTests
{
    private const int Rate = 16000;

    private static byte[] Wav(int ms, double amp, double hz)
    {
        var n = Rate * ms / 1000;
        var data = n * 2;
        var wav = new byte[44 + data];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), 36 + data);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), Rate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), data);
        for (var i = 0; i < n; i++)
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2), (short)Math.Round(amp * Math.Sin(2 * Math.PI * hz * i / Rate) * 32767));
        return wav;
    }

    private static readonly byte[] Loud = Wav(2000, 0.3, 300);
    private static readonly byte[] Silence = Wav(2000, 0, 0);

    private sealed class FakeText : ITextProvider
    {
        public string Reply = "Antwort.";
        public string? Selection, System, User;
        public ScreenshotImage? Image;
        public int Calls;
        public Exception? Fail;
        public Task PrewarmConnection() => Task.CompletedTask;
        public Task<string> PromptTextAsync(string? selection, string instruction, string? customSystemPrompt, CancellationToken ct = default,
            IReadOnlyList<PromptTurn>? history = null) => PromptTextAsync(selection, instruction, customSystemPrompt, ct, history, null);
        public Task<string> PromptTextAsync(string? selection, string instruction, string? customSystemPrompt, CancellationToken ct,
            IReadOnlyList<PromptTurn>? history, ScreenshotImage? image)
        {
            Calls++; Selection = selection; User = instruction; System = customSystemPrompt; Image = image;
            return Task.FromResult(Reply);
        }
        public Task<string> CompleteTextAsync(string systemPrompt, string userText, ScreenshotImage? image, CancellationToken ct = default)
        {
            Calls++; System = systemPrompt; User = userText; Image = image;
            return Fail == null ? Task.FromResult(Reply) : Task.FromException<string>(Fail);
        }
    }

    private sealed class FakeHost : IPipelineHost
    {
        public bool FakeGemini { get; set; }
        public string PromptModeSystemPrompt { get; set; } = "";
        public string DictatePromptTemplate { get; set; } = "";
        public Engine TextEngine { get; set; } = Engine.Gemini;
        public IReadOnlyList<string> QuickActions { get; set; } = Array.Empty<string>();
        public double PromptInlineLimitSeconds => 300;
        public Func<TranscribePurpose, CancellationToken, string> Transcript = (_, _) => "";
        public FakeText Text = new();
        public string AudioReply = "Gemini-Antwort.";
        public ScreenshotImage? AudioImage;
        public string? AudioSystem;
        public List<(string? Selection, string Instruction, string Response)> Remembered = new();
        public bool OfflineMode { get; set; }
        public bool SileroNoSpeech;
        public int GateCalls;
        public int AudioCalls;
        public int TranscribeCalls;

        public Task<bool> HearsNoSpeechAsync(byte[] wav, CancellationToken ct) { GateCalls++; return Task.FromResult(SileroNoSpeech); }
        public List<(OutcomeSignal Kind, string Mode, IReadOnlyDictionary<string, string>? Detail)> Signals = new();
        public List<(string Name, string? Selection, string Transcript, string Response)> Templates = new();

        public TranscriptContext ContextFor(TranscribePurpose purpose, double audioSeconds) =>
            new(purpose, Engine.Gemini, PunctuationMode.Automatic, false, audioSeconds, GlossaryIndex.Empty);
        public GlossaryIndex CurrentGlossary => GlossaryIndex.Empty;
        public Task<string> RecognizeAsync(TranscribePurpose purpose, byte[] wav, TranscriptContext ctx, CancellationToken ct)
        {
            TranscribeCalls++;
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Transcript(purpose, ct));
        }
        public ITextProvider PromptProvider(IProgress<string> progress) => Text;
        public Task<string> PromptWithAudioAsync(byte[] wav, string? selection, string systemPrompt, ScreenshotImage? image,
            IReadOnlyList<PromptTurn>? history, CancellationToken ct)
        {
            AudioCalls++;
            AudioImage = image; AudioSystem = systemPrompt;
            return Task.FromResult(AudioReply);
        }
        public IReadOnlyList<PromptTurn>? HistoryFor(string? selection) => null;
        public void RememberPrompt(string? selection, string instruction, string response, string? reportInstruction = null) =>
            Remembered.Add((selection, instruction, response));
        public void RememberTemplate(string templateName, string? selection, string transcript, string response) =>
            Templates.Add((templateName, selection, transcript, response));
        public void UsageSignal(OutcomeSignal kind, string mode, IReadOnlyDictionary<string, string>? detail = null) =>
            Signals.Add((kind, mode, detail));

        public bool DictationCleanupEnabled { get; set; }
        public Engine DictationSpeechEngine { get; set; } = Engine.Gemini;
        public FakeText Cleanup = new() { Reply = "Bereinigter Text." };
        public bool NoCleanupKey;
        public ITextProvider? CleanupProvider(Engine engine, string model) => NoCleanupKey ? null : Cleanup;
    }

    private static Task<TakeResult> Run(FakeHost host, TakeInput input, CancellationToken ct = default) =>
        new DictationPipeline(host).RunAsync(input, new SyncProgress<string>(_ => { }), ct);

    private static TakeInput Input(RecordingKindName kind, byte[]? wav = null, double seconds = 2, string? selection = null,
        bool retry = false, DictationTemplate? template = null, string? quick = null, ScreenshotImage? shot = null,
        bool noNewText = false, Func<bool>? late = null) =>
        new(kind, wav ?? Loud, seconds, selection, retry, template, noNewText, quick, shot, late);

    private static void AssertStop(TakeResult r, string title, string text, bool errorSound, Severity icon = Severity.Info)
    {
        Assert.Equal("", r.Text);
        var stop = Assert.IsType<Presentation>(r.Stop);
        Assert.Equal(PresentationKind.Toast, stop.Kind);
        Assert.Equal(icon, stop.Icon);
        Assert.Equal(title, stop.Title);
        Assert.Equal(text, stop.Text);
        Assert.Equal(errorSound, stop.ErrorSound);
    }

    private const string Dictated = "der Patient hat seit gestern Kopfschmerzen";

    private static FakeHost CleanupHost() => new() { DictationCleanupEnabled = true, Transcript = (_, _) => Dictated };

    [Fact]
    public async Task Cleanup_OffByDefault_NeverCallsTheModel()
    {
        var host = new FakeHost { Transcript = (_, _) => Dictated };
        var r = await Run(host, Input(RecordingKindName.Dictate));
        Assert.Equal(0, host.Cleanup.Calls);
        Assert.Null(r.PreCleanupText);
        Assert.Null(r.CleanupOutcome);
    }

    [Fact]
    public async Task Cleanup_On_PastesTheReply_AndKeepsTheTextBefore()
    {
        var plain = (await Run(new FakeHost { Transcript = (_, _) => Dictated }, Input(RecordingKindName.Dictate))).Text;
        var host = CleanupHost();
        var progress = new List<string>();
        var r = await new DictationPipeline(host).RunAsync(Input(RecordingKindName.Dictate), new SyncProgress<string>(progress.Add), default);
        Assert.Equal("Bereinigter Text.", r.Text);
        Assert.Equal(Dictated, r.RawText);
        Assert.Equal(plain, r.PreCleanupText);
        Assert.Equal("cleaned", r.CleanupOutcome);
        Assert.Contains(UserCopy.CleaningUp, progress);
        Assert.Equal(DictationCleanup.UserTurn(plain), host.Cleanup.User);
    }

    [Fact]
    public async Task Cleanup_Failing_PastesTheUncleanedDictation()
    {
        var host = CleanupHost();
        host.Cleanup.Fail = new InvalidOperationException("boom");
        var r = await Run(host, Input(RecordingKindName.Dictate));
        Assert.Contains("Kopfschmerzen", r.Text);
        Assert.Null(r.PreCleanupText);
        Assert.Equal("fellBack:error", r.CleanupOutcome);
    }

    [Theory]
    [InlineData(Engine.Local, false, "skipped:no model")]
    [InlineData(Engine.Gemini, true, "skipped:no key")]
    public async Task Cleanup_WithoutModelOrKey_IsSkipped(Engine engine, bool noKey, string label)
    {
        var host = CleanupHost();
        host.DictationSpeechEngine = engine;
        host.NoCleanupKey = noKey;
        var r = await Run(host, Input(RecordingKindName.Dictate));
        Assert.Equal(0, host.Cleanup.Calls);
        Assert.Equal(label, r.CleanupOutcome);
        Assert.Contains("Kopfschmerzen", r.Text);
    }

    [Fact]
    public async Task Cleanup_FakeGemini_AndShortDictations_NeverCallTheModel()
    {
        var fake = CleanupHost();
        fake.FakeGemini = true;
        await Run(fake, Input(RecordingKindName.Dictate));
        Assert.Equal(0, fake.Cleanup.Calls);

        var brief = CleanupHost();
        brief.Transcript = (_, _) => "das geht so";
        var r = await Run(brief, Input(RecordingKindName.Dictate));
        Assert.Equal(0, brief.Cleanup.Calls);
        Assert.Equal("skipped:too short", r.CleanupOutcome);
    }

    [Fact]
    public async Task Cleanup_TemplateAndPromptRuns_NeverCallIt()
    {
        var host = CleanupHost();
        host.Text.Reply = "Der Patient hat seit gestern Kopfschmerzen.";
        await Run(host, Input(RecordingKindName.Template, template: new DictationTemplate { Name = "Brief", Instructions = "Formatiere." }));
        await Run(host, Input(RecordingKindName.Prompt, selection: "Hallo Welt"));
        Assert.Equal(0, host.Cleanup.Calls);
    }

    private const string NoInstruction = "In der Aufnahme war keine Anweisung zu hören. Sprich sie noch einmal.";

    [Fact]
    public async Task Dictation_WithoutWords_StopsWithNoSpeech_AndKeepsTheRawText()
    {
        var host = new FakeHost { Transcript = (_, _) => "" };
        var r = await Run(host, Input(RecordingKindName.Dictate));
        AssertStop(r, UserCopy.NoSpeechTitle, UserCopy.NoSpeechText, false);
        Assert.Equal("", r.RawText);
    }

    [Fact]
    public async Task Dictation_ReturnsCleanedTextAndRaw()
    {
        var host = new FakeHost { Transcript = (_, _) => "hallo welt" };
        var r = await Run(host, Input(RecordingKindName.Dictate));
        Assert.Null(r.Stop);
        Assert.Equal("hallo welt", r.RawText);
        Assert.StartsWith("Hallo welt", r.Text);
    }

    [Fact]
    public async Task Prompt_OnSilence_StopsWithNoInstruction()
    {
        var r = await Run(new FakeHost(), Input(RecordingKindName.Prompt, Silence, selection: "Text"));
        AssertStop(r, UserCopy.NoSpeechTitle, NoInstruction, false);
    }

    [Fact]
    public async Task Prompt_FillerInstruction_StopsWithNoInstruction()
    {
        var host = new FakeHost { Transcript = (_, _) => "Mhm." };
        var r = await Run(host, Input(RecordingKindName.Prompt, selection: "Text"));
        AssertStop(r, UserCopy.NoSpeechTitle, NoInstruction, false);
        Assert.Empty(host.Remembered);
    }

    [Fact]
    public async Task Prompt_BareEditCommandWithoutSelection_StopsWithNothingSelected_AndErrorSound()
    {
        var host = new FakeHost { Transcript = (_, _) => "korrigiere" };
        var r = await Run(host, Input(RecordingKindName.Prompt));
        AssertStop(r, UserCopy.NothingSelectedTitle, UserCopy.NothingSelectedText, true, Severity.Warning);
    }

    [Fact]
    public async Task PromptFromTranscript_Empty_Filler_And_BareEdit_Stop()
    {
        var host = new FakeHost { TextEngine = Engine.OpenAI, Transcript = (_, _) => "" };
        AssertStop(await Run(host, Input(RecordingKindName.Prompt, selection: "Text")), UserCopy.NoSpeechTitle, NoInstruction, false);
        host.Transcript = (_, _) => "Äh.";
        AssertStop(await Run(host, Input(RecordingKindName.Prompt, selection: "Text")), UserCopy.NoSpeechTitle, NoInstruction, false);
        host.Transcript = (_, _) => "mach das freundlicher";
        AssertStop(await Run(host, Input(RecordingKindName.Prompt)), UserCopy.NothingSelectedTitle, UserCopy.NothingSelectedText, true, Severity.Warning);
        Assert.Equal(0, host.Text.Calls);
    }

    [Fact]
    public async Task Template_NoTranscriptAndNoSelection_StopsWithNoSpeech()
    {
        var host = new FakeHost { Transcript = (_, _) => "" };
        var t = new DictationTemplate { Name = "Befund", Instructions = "Formatiere." };
        var r = await Run(host, Input(RecordingKindName.Template, template: t));
        AssertStop(r, UserCopy.NoSpeechTitle, UserCopy.NoSpeechText, false);
        Assert.Equal(0, host.Text.Calls);
    }

    [Fact]
    public async Task Template_ReplyIsNeverShortenedByThePlanningStrip()
    {
        const string note = "Plan: Kontrolle in zwei Wochen, Labor.\nTask: Labor\n\nMedikation: Ibuprofen";
        var host = new FakeHost { Transcript = (_, _) => "Kontrolle in zwei Wochen" };
        host.Text.Reply = note;
        var t = new DictationTemplate { Name = "Befund", Instructions = "Formatiere." };
        var r = await Run(host, Input(RecordingKindName.Template, template: t));
        Assert.Null(r.Stop);
        Assert.Equal(note, r.Text);
    }

    [Fact]
    public async Task QuickAction_WithNothingToApplyItTo_StopsWithErrorSound()
    {
        var host = new FakeHost { Transcript = (_, _) => "" };
        var r = await Run(host, Input(RecordingKindName.Prompt, Array.Empty<byte>(), seconds: 0, quick: "Fasse zusammen"));
        AssertStop(r, "Nichts zum Anwenden", $"Erst Text markieren oder etwas diktieren, dann {QuickActionCard.KeyRange} drücken.", true);
    }

    [Fact]
    public async Task Template_UsesTheInputsSelectionAndScreenshot()
    {
        var host = new FakeHost { Transcript = (_, _) => "Kopfschmerzen seit drei Tagen" };
        var shot = new ScreenshotImage(new byte[] { 1, 2, 3 }, "image/png");
        var t = new DictationTemplate { Name = "Befund", Instructions = "Formatiere den Befund." };
        var r = await Run(host, Input(RecordingKindName.Template, selection: "MARKIERTER TEXT", template: t, shot: shot));
        Assert.Null(r.Stop);
        Assert.Same(shot, host.Text.Image);
        Assert.Contains("MARKIERTER TEXT", host.Text.User);
        Assert.StartsWith("Formatiere den Befund.", host.Text.System);
    }

    [Fact]
    public async Task QuickAction_UsesTheInputsQuickActionSelectionAndScreenshot()
    {
        var host = new FakeHost { Transcript = (_, _) => "", PromptModeSystemPrompt = "Eigener Prompt" };
        var shot = new ScreenshotImage(new byte[] { 9 }, "image/png");
        var r = await Run(host, Input(RecordingKindName.Prompt, Array.Empty<byte>(), 0, selection: "Alt", quick: "Kürzer", shot: shot));
        Assert.Null(r.Stop);
        Assert.Equal("Alt", host.Text.Selection);
        Assert.Equal("Kürzer", host.Text.User);
        Assert.Same(shot, host.Text.Image);
        Assert.Equal(("Alt", "Kürzer", "Antwort."), host.Remembered.Single());
    }

    [Fact]
    public async Task Prompt_WithAudio_SendsTheInputsScreenshot_AndNoNewTextTemplateOmitsTheTemplate()
    {
        var host = new FakeHost { Transcript = (_, _) => "mach es kürzer", DictatePromptTemplate = "NEUER-TEXT-VORLAGE" };
        var shot = new ScreenshotImage(new byte[] { 7 }, "image/png");
        var withTemplate = await Run(host, Input(RecordingKindName.Prompt, selection: "Text", shot: shot));
        Assert.Null(withTemplate.Stop);
        Assert.Same(shot, host.AudioImage);
        Assert.Contains("NEUER-TEXT-VORLAGE", host.AudioSystem);
        await Run(host, Input(RecordingKindName.Prompt, selection: "Text", noNewText: true));
        Assert.DoesNotContain("NEUER-TEXT-VORLAGE", host.AudioSystem);
        Assert.Null(host.AudioImage);
    }

    [Fact]
    public async Task Prompt_LateCopyWithoutSelection_ThrowsUnlessItIsARetry()
    {
        var host = new FakeHost { Transcript = (_, _) => "schreib einen text" };
        await Assert.ThrowsAsync<SelectionUnreadableException>(() => Run(host, Input(RecordingKindName.Prompt, late: () => true)));
        var r = await Run(host, Input(RecordingKindName.Prompt, retry: true, late: () => true));
        Assert.Null(r.Stop);
    }

    // Mac #575 stores the prompt inputs so a retry edits the same selection; on Windows FailedRun carries
    // the Selection into the replay.
    [Fact]
    public async Task Prompt_Retry_EditsTheSelectionOfTheFailedRun()
    {
        var host = new FakeHost { Transcript = (_, _) => "mach das kürzer", TextEngine = Engine.OpenAI };
        var r = await Run(host, Input(RecordingKindName.Prompt, selection: "Alter Text", retry: true, late: () => true));
        Assert.Null(r.Stop);
        Assert.Equal("Alter Text", host.Text.Selection);
    }

    [Fact]
    public async Task Unsupported_WordsAreReturnedWithTheResult()
    {
        var host = new FakeHost { Transcript = (_, _) => "mach den befund", AudioReply = "Befund mit Ibuprofen 400 mg." };
        var r = await Run(host, Input(RecordingKindName.Prompt));
        Assert.True(r.HasUnsupported);
    }

    [Fact]
    public async Task Cancellation_PropagatesFromTheEngine_AndFromTheEnd()
    {
        using var cts = new CancellationTokenSource();
        var host = new FakeHost { Transcript = (_, c) => { cts.Cancel(); c.ThrowIfCancellationRequested(); return ""; } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(host, Input(RecordingKindName.Dictate), cts.Token));

        using var late = new CancellationTokenSource();
        var host2 = new FakeHost { Transcript = (_, _) => { late.Cancel(); return "hallo"; } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(host2, Input(RecordingKindName.Dictate), late.Token));
    }

    // Mac #611: Silero speech gate in Dictate Prompt.
    private static void AssertGateStop(TakeResult r, FakeHost host)
    {
        AssertStop(r, UserCopy.NoSpeechTitle, UserCopy.NoSpeechText, false);
        Assert.Equal(0, host.AudioCalls);
        Assert.Equal(0, host.Text.Calls);
        Assert.Equal(0, host.TranscribeCalls);
        Assert.Equal(1, host.GateCalls);
        // Mac logNoSpeechDetected(source: "speechGate", origin: .dictatePrompt)
        var s = Assert.Single(host.Signals);
        Assert.Equal(OutcomeSignal.NoSpeechDetected, s.Kind);
        Assert.Equal("speechGate", s.Detail!["source"]);
        Assert.Equal("dictatePrompt", s.Detail["origin"]);
    }

    [Fact]
    public async Task PromptGate_NoSpeech_WithSelection_StopsBeforeAnyModelCall()
    {
        var host = new FakeHost { SileroNoSpeech = true, Transcript = (_, _) => "" };
        AssertGateStop(await Run(host, Input(RecordingKindName.Prompt, selection: "Hallo Welt")), host);
    }

    [Fact]
    public async Task PromptGate_NoSpeech_WithoutSelection_StopsBeforeAnyModelCall()
    {
        var host = new FakeHost { SileroNoSpeech = true, Transcript = (_, _) => "" };
        AssertGateStop(await Run(host, Input(RecordingKindName.Prompt)), host);
    }

    [Fact]
    public async Task PromptGate_NoSpeech_OnTheTranscriptPath_Stops()
    {
        var host = new FakeHost { TextEngine = Engine.OpenAI, SileroNoSpeech = true, Transcript = (_, _) => "" };
        AssertGateStop(await Run(host, Input(RecordingKindName.Prompt, selection: "Hallo Welt")), host);
    }

    [Fact]
    public async Task PromptGate_LocalEngine_NeverAsksTheGate()
    {
        var host = new FakeHost { TextEngine = Engine.Local, SileroNoSpeech = true, Transcript = (_, _) => "mach das kürzer" };
        await Run(host, Input(RecordingKindName.Prompt, selection: "Hallo Welt"));
        Assert.Equal(0, host.GateCalls);
        Assert.Equal(1, host.Text.Calls);
    }

    [Fact]
    public async Task PromptGate_OfflineMode_NeverAsksTheGate()
    {
        var host = new FakeHost { OfflineMode = true, SileroNoSpeech = true, Transcript = (_, _) => "mach das kürzer" };
        await Run(host, Input(RecordingKindName.Prompt, selection: "Hallo Welt"));
        Assert.Equal(0, host.GateCalls);
    }

    [Fact]
    public async Task PromptGate_QuickAction_NeverAsksTheGate()
    {
        var host = new FakeHost { SileroNoSpeech = true };
        await Run(host, Input(RecordingKindName.Prompt, selection: "Hallo Welt", quick: "Kürzer"));
        Assert.Equal(0, host.GateCalls);
        Assert.Equal(1, host.Text.Calls);
    }

    [Fact]
    public async Task PromptGate_Template_NeverAsksTheGate()
    {
        var host = new FakeHost { SileroNoSpeech = true };
        var t = new DictationTemplate { Name = "Befund", Instructions = "Formatiere." };
        await Run(host, Input(RecordingKindName.Template, template: t));
        Assert.Equal(0, host.GateCalls);
    }

    [Fact]
    public async Task PromptGate_Silence_IsStoppedByTheLevelCheckFirst()
    {
        var host = new FakeHost { SileroNoSpeech = true };
        AssertStop(await Run(host, Input(RecordingKindName.Prompt, Silence, selection: "Text")), UserCopy.NoSpeechTitle, NoInstruction, false);
        Assert.Equal(0, host.GateCalls);
    }

    [Fact]
    public async Task PromptGate_Speech_GoesOn()
    {
        var host = new FakeHost { SileroNoSpeech = false, Transcript = (_, _) => "mach das kürzer" };
        var r = await Run(host, Input(RecordingKindName.Prompt, selection: "Hallo Welt"));
        Assert.Null(r.Stop);
        Assert.Equal(1, host.GateCalls);
        Assert.Equal(1, host.AudioCalls);
    }

    // ---- usage-log signals (Nutzungsdaten) ----

    private static (OutcomeSignal Kind, string Mode, IReadOnlyDictionary<string, string>? Detail) OneSignal(FakeHost host) => Assert.Single(host.Signals);

    [Fact]
    public async Task Signal_DictationWithoutWords_IsNoSpeechDetected()
    {
        var host = new FakeHost { Transcript = (_, _) => "" };
        await Run(host, Input(RecordingKindName.Dictate));
        var s = OneSignal(host);
        Assert.Equal(OutcomeSignal.NoSpeechDetected, s.Kind);
        Assert.Equal(InteractionMode.Transcription, s.Mode);
        Assert.Equal("dictation", s.Detail!["origin"]);
        Assert.Equal("DICTATION", s.Detail["logPrefix"]);
        Assert.Equal("emptyResult", s.Detail["source"]);
    }

    [Fact]
    public async Task Signal_ComposeTurn_OnlyWithoutSelectionQuickActionOrRetry()
    {
        var host = new FakeHost { Transcript = (_, _) => "schreib einen text" };
        await Run(host, Input(RecordingKindName.Prompt));
        var s = OneSignal(host);
        Assert.Equal(OutcomeSignal.PromptNoSelection, s.Kind);
        Assert.Equal(InteractionMode.Prompt, s.Mode);
        Assert.Equal("composeTurn", s.Detail!["reason"]);

        host.Signals.Clear();
        await Run(host, Input(RecordingKindName.Prompt, selection: "Text"));
        Assert.Empty(host.Signals);
        await Run(host, Input(RecordingKindName.Prompt, retry: true));
        Assert.Empty(host.Signals);
    }

    [Fact]
    public async Task Signal_FillerOnlyInstruction_BothPaths()
    {
        var audio = new FakeHost { Transcript = (_, _) => "Mhm." };
        await Run(audio, Input(RecordingKindName.Prompt, selection: "Text"));
        Assert.Equal("fillerOnlyInstruction", OneSignal(audio).Detail!["reason"]);

        var transcript = new FakeHost { TextEngine = Engine.OpenAI, Transcript = (_, _) => "Äh." };
        await Run(transcript, Input(RecordingKindName.Prompt, selection: "Text"));
        var s = OneSignal(transcript);
        Assert.Equal(OutcomeSignal.PromptNoSelection, s.Kind);
        Assert.Equal("fillerOnlyInstruction", s.Detail!["reason"]);
    }

    [Fact]
    public async Task Signal_BareEditCommandWithoutSelection_BothPaths()
    {
        var audio = new FakeHost { Transcript = (_, _) => "korrigiere" };
        await Run(audio, Input(RecordingKindName.Prompt, retry: true));
        Assert.Equal("bareEditCommandBlocked", OneSignal(audio).Detail!["reason"]);

        var transcript = new FakeHost { TextEngine = Engine.OpenAI, Transcript = (_, _) => "mach das freundlicher" };
        await Run(transcript, Input(RecordingKindName.Prompt));
        Assert.Equal("bareEditCommandBlocked", transcript.Signals.Single(x => x.Detail!["reason"] != "composeTurn").Detail!["reason"]);
    }

    [Fact]
    public async Task Signal_InstructionNotUnderstood_AndTheExceptionStillThrows()
    {
        var host = new FakeHost { TextEngine = Engine.OpenAI, Transcript = (_, _) => "00:00:01.000 --> 00:00:02.000" };
        await Assert.ThrowsAsync<InstructionNotUnderstoodException>(() => Run(host, Input(RecordingKindName.Prompt, selection: "Text")));
        var s = OneSignal(host);
        Assert.Equal(OutcomeSignal.PromptNoSelection, s.Kind);
        Assert.Equal("instructionNotUnderstood", s.Detail!["reason"]);
    }

    [Fact]
    public async Task Signal_SilentWavOnTheGeminiAudioPath_IsLocalSilenceGate()
    {
        var host = new FakeHost();
        await Run(host, Input(RecordingKindName.Prompt, Silence, selection: "Text"));
        var s = OneSignal(host);
        Assert.Equal(OutcomeSignal.NoSpeechDetected, s.Kind);
        Assert.Equal(InteractionMode.Transcription, s.Mode);
        Assert.Equal("localSilenceGate", s.Detail!["source"]);
        Assert.Equal("dictatePrompt", s.Detail["origin"]);
    }

    [Fact]
    public async Task Template_RunIsReportedAsATemplate_NotAsRememberedPrompt()
    {
        var host = new FakeHost { Transcript = (_, _) => "Kopfschmerzen seit drei Tagen" };
        host.Text.Reply = "Befund: Kopfschmerzen.";
        var t = new DictationTemplate { Name = "Befund", Instructions = "Formatiere den Befund." };
        var r = await Run(host, Input(RecordingKindName.Template, selection: "MARKIERT", template: t));
        var entry = Assert.Single(host.Templates);
        Assert.Equal(t.DisplayName, entry.Name);
        Assert.Equal("MARKIERT", entry.Selection);
        Assert.Equal("Kopfschmerzen seit drei Tagen", entry.Transcript);
        Assert.Equal(r.Text, entry.Response);
        Assert.Empty(host.Remembered);
    }

    [Fact]
    public async Task Signal_TemplateWithoutTranscript_IsNoSpeechDetected()
    {
        var host = new FakeHost { Transcript = (_, _) => "" };
        var t = new DictationTemplate { Name = "Befund", Instructions = "Formatiere." };
        await Run(host, Input(RecordingKindName.Template, template: t));
        var s = OneSignal(host);
        Assert.Equal("TEMPLATE", s.Detail!["logPrefix"]);
        Assert.Empty(host.Templates);
    }

    [Fact]
    public async Task Signal_DetailNeverCarriesTheTranscriptTheSelectionOrTheAnswer()
    {
        const string transcript = "mach es kürzer";
        const string selection = "GEHEIMER MARKIERTER TEXT";
        var all = new List<FakeHost>();
        async Task Go(FakeHost h, TakeInput i) { all.Add(h); try { await Run(h, i); } catch (InstructionNotUnderstoodException) { } }
        await Go(new FakeHost { Transcript = (_, _) => transcript }, Input(RecordingKindName.Prompt));
        await Go(new FakeHost { Transcript = (_, _) => "Mhm." }, Input(RecordingKindName.Prompt, selection: selection));
        await Go(new FakeHost { TextEngine = Engine.OpenAI, Transcript = (_, _) => "00:00:01.000 --> 00:00:02.000" }, Input(RecordingKindName.Prompt, selection: selection));
        await Go(new FakeHost { Transcript = (_, _) => "" }, Input(RecordingKindName.Dictate));
        var values = all.SelectMany(h => h.Signals).SelectMany(s => s.Detail?.Values ?? Enumerable.Empty<string>()).ToList();
        Assert.NotEmpty(values);
        Assert.DoesNotContain(values, v => v == transcript || v == selection || v == "Mhm." || v == "Gemini-Antwort." || v == "Antwort.");
    }
}
