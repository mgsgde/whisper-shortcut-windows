using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>Mac R287: the glossary-echo backstops only run when the glossary actually went to the model.</summary>
public class GlossaryEchoGateTests
{
    private sealed class ScriptedSpeech : ISpeechProvider
    {
        public List<IReadOnlyList<string>> GlossaryCalls { get; } = new();
        public Queue<string> Answers { get; } = new();
        public bool SeesGlossary { get; set; } = true;

        public Task<string> TranscribeAsync(byte[] wav, IReadOnlyList<string> glossary, CancellationToken ct = default)
        {
            GlossaryCalls.Add(glossary.ToList());
            return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : "");
        }

        public Task<string> TranscribeAsync(byte[] wav, IReadOnlyList<string> glossary, bool sendKeywords, CancellationToken ct = default) =>
            TranscribeAsync(wav, glossary, ct);

        public bool SendsGlossary(bool sendKeywords) => SeesGlossary;

        public IReadOnlyList<byte[]> SplitForUpload(byte[] wav) => WavChunker.Split(wav);

        public Task PrewarmConnection() => Task.CompletedTask;
    }

    // 5 s of audio: a lone 8-character glossary word is under 3 chars/s, which counts as an echo when the model saw the glossary.
    private static byte[] LoneWordRecording => TestWav.Speech(4000);

    private static TranscriptionPolicy Dictation =>
        TranscriptionPolicy.For(TranscribePurpose.Dictation, Engine.Gemini) with { SpeechGate = false };

    [Fact]
    public async Task AudioOnlyModel_LoneGlossaryWordIsKeptAndNotResent()
    {
        var speech = new ScriptedSpeech { SeesGlossary = false };
        speech.Answers.Enqueue("Ramipril");
        var text = await OnlineTranscription.TranscribeAsync(speech, LoneWordRecording, new[] { "Ramipril" }, Dictation, CancellationToken.None);
        Assert.Equal("Ramipril", text);
        Assert.Single(speech.GlossaryCalls);

        // The same answer from a model that was handed the glossary counts as an echo and is asked again.
        var prompted = new ScriptedSpeech { SeesGlossary = true };
        prompted.Answers.Enqueue("Ramipril");
        prompted.Answers.Enqueue("");
        await OnlineTranscription.TranscribeAsync(prompted, LoneWordRecording, new[] { "Ramipril" }, Dictation, CancellationToken.None);
        Assert.Equal(2, prompted.GlossaryCalls.Count);
    }

    [Fact]
    public async Task ModelThatGetsTheGlossary_EchoIsStillRetried()
    {
        var speech = new ScriptedSpeech { SeesGlossary = true };
        speech.Answers.Enqueue("sabaki.dance");
        speech.Answers.Enqueue("bitte den Termin verschieben");
        var glossary = new[] { "Sabaki", "Dance" };
        var text = await OnlineTranscription.TranscribeAsync(speech, TestWav.Speech(), glossary, Dictation, CancellationToken.None);
        Assert.Equal("bitte den Termin verschieben", text);
        Assert.Equal(2, speech.GlossaryCalls.Count);
        Assert.Equal(glossary, speech.GlossaryCalls[0]);
        Assert.Empty(speech.GlossaryCalls[1]);
    }

    [Fact]
    public void EndStrip_RunsOnlyWhenTheGlossaryWasSent()
    {
        var glossary = new[] { "Joschka" };
        const string raw = "Das ist ein 14 Zoll Notebook. Joschka.";
        var policy = TranscriptionPolicy.For(TranscribePurpose.Dictation, Engine.Gemini);
        Assert.Equal(raw, policy.ForGlossarySent(false).ApplyBackstops(raw, glossary));
        Assert.Equal("Das ist ein 14 Zoll Notebook.", policy.ForGlossarySent(true).ApplyBackstops(raw, glossary));
    }

    [Fact]
    public void SpellingFixes_StillRunWithoutTheGlossarySent()
    {
        var glossary = new[] { "Claude CLI (not \"Cloud CLI\")", "goedde", "Joschka", "SumUp" };
        var policy = TranscriptionPolicy.For(TranscribePurpose.Dictation, Engine.Gemini).ForGlossarySent(false);
        Assert.Equal("Herr Goedde nutzt die Claude CLI. Joschka SumUp",
            policy.ApplyBackstops("Herr Gödde nutzt die Cloud CLI. Joschka SumUp", glossary));
    }

    [Fact]
    public async Task MeetingChunk_WithGptTranscribe_SkipsTheEchoChecks()
    {
        Assert.False(TranscriptionPolicy.For(TranscribePurpose.MeetingChunk, Engine.OpenAI).ForGlossarySent(false).EchoStrip);

        var speech = new ScriptedSpeech { SeesGlossary = false };
        speech.Answers.Enqueue("Ramipril");
        var policy = TranscriptionPolicy.For(TranscribePurpose.MeetingChunk, Engine.OpenAI);
        var text = await OnlineTranscription.TranscribeAsync(speech, LoneWordRecording, new[] { "Ramipril" }, policy, CancellationToken.None);
        Assert.Equal("Ramipril", text);
        Assert.Single(speech.GlossaryCalls);
    }

    [Fact]
    public void OpenAiClient_SendsGlossary_DependsOnKeywordsOnlyForGptTranscribe()
    {
        var keywordModel = new OpenAiClient(() => "sk", () => "gpt-transcribe", () => "gpt-6-sol", new HttpClient(new FakeHandler()));
        Assert.False(keywordModel.SendsGlossary(false));
        Assert.True(keywordModel.SendsGlossary(true));

        var promptModel = new OpenAiClient(() => "sk", () => "gpt-4o-mini-transcribe", () => "gpt-6-sol", new HttpClient(new FakeHandler()));
        Assert.True(promptModel.SendsGlossary(false));
        Assert.True(promptModel.SendsGlossary(true));
    }

    [Fact]
    public void GeminiClient_SendsGlossary_IsFalseOnlyForAudioOnly35Transcribe()
    {
        var audioOnly = new GeminiClient(() => "k", () => "gemini-3.5-transcribe", () => "gemini-3.8-flash", new HttpClient(new FakeHandler()));
        Assert.False(audioOnly.SendsGlossary(true));
        var flash = new GeminiClient(() => "k", () => "gemini-3.1-flash-lite", () => "gemini-3.8-flash", new HttpClient(new FakeHandler()));
        Assert.True(flash.SendsGlossary(true));
    }

    [Fact]
    public void ForGlossarySent_True_ChangesNothing()
    {
        foreach (var purpose in Enum.GetValues<TranscribePurpose>())
            foreach (var engine in Enum.GetValues<Engine>())
            {
                var policy = TranscriptionPolicy.For(purpose, engine);
                Assert.Equal(policy, policy.ForGlossarySent(true));
            }
    }
}
