using System.Net;
using System.Text.Json.Nodes;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>Mac #608: Gemini 3.5 Transcribe, the audio-only speech model, replaces 3.8 Flash in Diktieren.</summary>
public class Gemini35TranscribeTests
{
    private static readonly byte[] Wav = { 1, 2, 3, 4 };

    private const string Real = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Hallo, das ist ein Test.\",\"audioTranscription\":{\"text\":\"Hallo, das ist ein Test.\"}}],\"role\":\"model\"},\"finishReason\":\"STOP\",\"index\":0}],\"usageMetadata\":{\"promptTokenCount\":44,\"candidatesTokenCount\":7,\"totalTokenCount\":51},\"modelVersion\":\"gemini-3.5-transcribe\"}";

    [Fact]
    public void Lists_TranscriptionHasTranscribeAndFlashLite_NotFlash38_PromptKeepsFlash38()
    {
        Assert.Contains(GeminiModels.Transcription, m => m.Id == "gemini-3.5-transcribe");
        Assert.Contains(GeminiModels.Transcription, m => m.Id == "gemini-3.1-flash-lite");
        Assert.DoesNotContain(GeminiModels.Transcription, m => m.Id == "gemini-3.8-flash");
        Assert.Contains(GeminiModels.Prompt, m => m.Id == "gemini-3.8-flash");
        Assert.Equal("gemini-3.8-flash", Settings.DefaultPromptModel);
    }

    [Fact]
    public void Default_IsTranscribe()
    {
        Assert.Equal("gemini-3.5-transcribe", Settings.DefaultTranscriptionModel);
        Assert.Equal("gemini-3.5-transcribe", ModelSelection.Default(ModelStep.Transcription).Gemini);
    }

    [Theory]
    [InlineData("gemini-3.8-flash")]
    [InlineData("gemini-2.5-flash")]
    [InlineData("gemini-3.6-flash")]
    [InlineData("gemini-3.7-flash")]
    [InlineData("gemini-3-flash-preview")]
    [InlineData("gemini-3.5-flash")]
    [InlineData("gemini-2.5-flash-lite")]
    [InlineData("gemini-3.1-pro-preview")]
    public void Migration_RetiredIdsLandOnFlashLite(string id) =>
        Assert.Equal("gemini-3.1-flash-lite", GeminiModels.NormalizeTranscription(id));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("quatsch")]
    [InlineData("gemini-3.5-transcribe")]
    public void Migration_EmptyGarbageAndTranscribeGoToTranscribe(string? id) =>
        Assert.Equal("gemini-3.5-transcribe", GeminiModels.NormalizeTranscription(id));

    [Fact]
    public void Load_StoredDictation38MigratesButPromptSlotKeeps38()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, """{ "transcriptionModel": "gemini-3.8-flash", "promptModel": "gemini-3.8-flash" }""");
            var s = Settings.Load(path, new PlainSecretProtector());
            Assert.Equal("gemini-3.1-flash-lite", s.Dictate.Gemini);
            Assert.Equal("gemini-3.8-flash", s.Prompt.Gemini);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Body_AudioOnly_HasOneInlineDataPartAndNothingElse()
    {
        var json = GeminiClient.BuildTranscriptionBody("gemini-3.5-transcribe", Wav, new[] { "Bachata" }, customPrompt: "X");
        var root = JsonNode.Parse(json)!.AsObject();
        Assert.False(root.ContainsKey("generationConfig"));
        var parts = root["contents"]![0]!["parts"]!.AsArray();
        Assert.Single(parts);
        Assert.True(parts[0]!.AsObject().ContainsKey("inline_data") || parts[0]!.AsObject().ContainsKey("inlineData"));
        Assert.False(parts[0]!.AsObject().ContainsKey("text"));
        Assert.DoesNotContain("Bachata", json);
    }

    [Fact]
    public void Body_FlashLite_StillHasTextPartAndGenerationConfig()
    {
        var root = JsonNode.Parse(GeminiClient.BuildTranscriptionBody("gemini-3.1-flash-lite", Wav, new[] { "Bachata" }))!.AsObject();
        Assert.True(root.ContainsKey("generationConfig"));
        Assert.NotNull(root["contents"]![0]!["parts"]![0]!["text"]);
    }

    [Fact]
    public async Task Transcribe_Transcribe35_PostsToItsModelAndReadsAudioTranscription()
    {
        var h = new FakeHandler();
        h.Responses.Enqueue((HttpStatusCode.OK, Real));
        var c = new GeminiClient(() => "k", () => "gemini-3.5-transcribe", () => "gemini-3.8-flash", new HttpClient(h))
        { RetryDelay = TimeSpan.Zero, RetryInfoBuffer = TimeSpan.Zero };
        var text = await c.TranscribeAsync(Wav, new[] { "Bachata" });
        Assert.Equal("Hallo, das ist ein Test.", text);
        Assert.EndsWith("/models/gemini-3.5-transcribe:generateContent", h.Calls[0].Request.RequestUri!.AbsolutePath);
    }

    [Theory]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"audioTranscription\":{\"text\":\"Hallo Welt.\"}}]}}]}", "Hallo Welt.")]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"audioTranscription\":{}}]}}]}", "")]
    public async Task Transcribe_Transcribe35_AudioTranscriptionOnlyAndSilentReplies(string response, string expected)
    {
        var h = new FakeHandler();
        h.Responses.Enqueue((HttpStatusCode.OK, response));
        var c = new GeminiClient(() => "k", () => "gemini-3.5-transcribe", () => "gemini-3.8-flash", new HttpClient(h))
        { RetryDelay = TimeSpan.Zero, RetryInfoBuffer = TimeSpan.Zero };
        Assert.Equal(expected, await c.TranscribeAsync(Wav, Array.Empty<string>()));
    }

    [Fact]
    public void ExtractAudioTranscription_ConcatenatesAndTrims()
    {
        const string json = "{\"candidates\":[{\"content\":{\"parts\":[{\"audioTranscription\":{\"text\":\" Hallo \"}},{\"audioTranscription\":{\"text\":\"Welt. \"}}]}}]}";
        Assert.Equal("Hallo Welt.", GeminiClient.ExtractAudioTranscription(json));
    }

    [Fact]
    public void ExtractAudioTranscription_NoTranscription_IsSilence()
    {
        const string json = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"irgendwas\"}]}}]}";
        Assert.Equal("", GeminiClient.ExtractAudioTranscription(json));
    }

    [Fact]
    public void ExtractAudioTranscription_CandidateWithoutContent_IsSilence() =>
        Assert.Equal("", GeminiClient.ExtractAudioTranscription("{\"candidates\":[{\"finishReason\":\"STOP\"}]}"));

    [Fact]
    public void ExtractAudioTranscription_MalformedThrows()
    {
        var ex = Assert.Throws<CloudException>(() => GeminiClient.ExtractAudioTranscription("{}"));
        Assert.Equal(CloudErrorKind.Malformed, ex.Kind);
    }

    [Theory]
    [InlineData("gemini-3.5-transcribe", true)]
    [InlineData("  gemini-3.5-transcribe ", true)]
    [InlineData("gemini-3.1-flash-lite", false)]
    [InlineData("gemini-3.8-flash", false)]
    [InlineData(null, false)]
    public void IsAudioOnly_Cases(string? id, bool expected) => Assert.Equal(expected, GeminiModels.IsAudioOnly(id));
}
