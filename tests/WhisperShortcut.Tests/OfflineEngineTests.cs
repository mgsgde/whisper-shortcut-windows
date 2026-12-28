using System.Buffers.Binary;
using System.Net;
using System.Text;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public sealed class ParakeetFactAttribute : FactAttribute
{
    public ParakeetFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSW_PARAKEET_DIR")))
            Skip = "WSW_PARAKEET_DIR not set";
    }
}

public sealed class LlamaFactAttribute : FactAttribute
{
    public LlamaFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSW_LLAMA_SERVER"))
            || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSW_LLM_GGUF")))
            Skip = "WSW_LLAMA_SERVER / WSW_LLM_GGUF not set";
    }
}

public class ParakeetTests
{
    [ParakeetFact]
    public void Diktat_ContainsHerrMeier_StilleIsEmpty()
    {
        using var t = ParakeetTranscriber.Load(Environment.GetEnvironmentVariable("WSW_PARAKEET_DIR")!, 4);
        var text = t.Transcribe(File.ReadAllBytes(Paths.TestAudio("diktat.wav")));
        Assert.True(text.Contains("Herr Meier") || text.Contains("Herr Meyer"), text);
        Assert.Equal("", t.Transcribe(File.ReadAllBytes(Paths.TestAudio("stille.wav"))));
    }

    [ParakeetFact]
    public void Hotwords_FixGlossaryTerms_AndDisposeIsSafe()
    {
        var work = Path.Combine(Path.GetTempPath(), "wsw-hot-" + Guid.NewGuid().ToString("N"));
        try
        {
            var t = ParakeetTranscriber.Load(Environment.GetEnvironmentVariable("WSW_PARAKEET_DIR")!, 4,
                new[] { "Goedde", "Ramipril" }, work);
            Assert.Equal(new[] { "Goedde", "Ramipril" }, t.Hotwords);
            var text = t.Transcribe(File.ReadAllBytes(Paths.TestAudio("glossar-goedde.wav")));
            Assert.Contains("Goedde", text);
            Assert.Contains("Ramipril", text);
            t.Dispose();
            t.Dispose();
            Assert.Throws<ObjectDisposedException>(() => t.Transcribe(File.ReadAllBytes(Paths.TestAudio("diktat.wav"))));
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    [Fact]
    public void Load_HotwordsWithoutWorkDir_Throws()
    {
        Assert.Throws<ArgumentException>(() => ParakeetTranscriber.Load("nowhere", 1, new[] { "x" }));
    }

    [Fact]
    public void Load_MissingModelFile_ThrowsBeforeSherpaLoads()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wsw-para-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "tokens.txt"), "x 0\n");
            var ex = Assert.Throws<FileNotFoundException>(() => ParakeetTranscriber.Load(dir, 1));
            Assert.Contains("encoder.int8.onnx", ex.FileName);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void FromGlossary_CleansDedupesAndLimits()
    {
        var r = ParakeetHotwords.FromGlossary(new[]
        {
            "Bachata (not \"Batchata\")", "  ", "", "Re:Zero  Anime", "goedde", "Goedde", "GOEDDE",
            new string('x', GlossaryEdit.MaxTermLength + 1), "Ramipril",
        });
        Assert.Equal(new[] { "Bachata", "Re Zero Anime", "goedde", "Goedde", "GOEDDE", "Ramipril" }, r);
    }

    [Fact]
    public void FromGlossary_AddsCapitalisedVariantForLowercaseTerms()
    {
        var r = ParakeetHotwords.FromGlossary(new[] { "goedde", "Ramipril", "iPhone" });
        Assert.Equal(new[] { "goedde", "Goedde", "Ramipril", "iPhone", "IPhone" }, r);
    }

    [Fact]
    public void FromGlossary_CapsAtMaxTerms()
    {
        var r = ParakeetHotwords.FromGlossary(Enumerable.Range(0, ParakeetHotwords.MaxTerms + 20).Select(i => "t" + i));
        Assert.Equal(ParakeetHotwords.MaxTerms, r.Count);
    }

    [Fact]
    public void WriteBpeVocab_NegatesIds()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wsw-vocab-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tokens = Path.Combine(dir, "tokens.txt");
            File.WriteAllText(tokens, "<unk> 0\n\u2581o 299\n\u2581a b 7\n");
            var vocab = Path.Combine(dir, "bpe.vocab");
            ParakeetHotwords.WriteBpeVocab(tokens, vocab);
            var bytes = File.ReadAllBytes(vocab);
            Assert.NotEqual(0xEF, bytes[0]);
            Assert.Equal("<unk>\t0\n\u2581o\t-299\n\u2581a b\t-7\n", Encoding.UTF8.GetString(bytes));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static byte[] MakePcmWav(short[] pcm, int channels, int rate)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + pcm.Length * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * channels * 2);
        w.Write((short)(channels * 2)); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(pcm.Length * 2);
        foreach (var s in pcm) w.Write(s);
        return ms.ToArray();
    }

    [Fact]
    public void ReadMonoFloat_MonoAndStereo()
    {
        var mono = Wav.ReadMonoFloat(MakePcmWav(new short[] { 16384, -16384 }, 1, 16000), out var r1);
        Assert.Equal(16000, r1);
        Assert.Equal(new[] { 0.5f, -0.5f }, mono);
        var stereo = Wav.ReadMonoFloat(MakePcmWav(new short[] { 16384, 0, -16384, -16384 }, 2, 44100), out var r2);
        Assert.Equal(44100, r2);
        Assert.Equal(new[] { 0.25f, -0.5f }, stereo);
        Assert.Throws<InvalidDataException>(() => Wav.ReadMonoFloat(new byte[4], out _));
    }

    [Fact]
    public void DurationSeconds_UsesPcmRate_AndSurvivesHugeChunkSize()
    {
        var pcm = MakePcmWav(new short[] { 0, 0, 0, 0, 0, 0, 0, 0 }, 1, 16000);
        Assert.Equal(8 / 16000.0, Wav.DurationSeconds(pcm), 6);

        // fmt after data: the old walk returned 0 because it left at the data chunk with no rate yet.
        var swapped = SwapFmtAfterData(pcm);
        Assert.Equal(8 / 16000.0, Wav.DurationSeconds(swapped), 6);
        Assert.Equal(8, Wav.ReadMonoFloat(swapped, out var rate).Length);
        Assert.Equal(16000, rate);

        // A 2 GB LIST chunk used to wrap the 32-bit cursor and throw ArgumentOutOfRangeException.
        var huge = WithHugeListChunk(pcm);
        Assert.Equal(0, Wav.DurationSeconds(huge));
        Assert.Throws<InvalidDataException>(() => Wav.ReadMonoFloat(huge, out _));
    }

    private static byte[] SwapFmtAfterData(byte[] wav)
    {
        // Canonical layout is fmt@12 (24 bytes) then data@36. Swap the two chunks.
        var fmt = wav.AsSpan(12, 24).ToArray();
        var data = wav.AsSpan(36).ToArray();
        var swapped = new byte[wav.Length];
        wav.AsSpan(0, 12).CopyTo(swapped);
        data.CopyTo(swapped.AsSpan(12));
        fmt.CopyTo(swapped.AsSpan(12 + data.Length));
        return swapped;
    }

    private static byte[] WithHugeListChunk(byte[] wav)
    {
        // Insert LIST with size 0x80000000 between fmt and data so a 32-bit step wraps.
        var result = new byte[wav.Length + 8];
        wav.AsSpan(0, 36).CopyTo(result);
        Encoding.ASCII.GetBytes("LIST").CopyTo(result.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(40), 0x80000000);
        wav.AsSpan(36).CopyTo(result.AsSpan(44));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), result.Length - 8);
        return result;
    }
}

public class LocalLlmTests
{
    private static (LocalLlmClient Client, FakeHandler Handler) Make()
    {
        var h = new FakeHandler();
        return (new LocalLlmClient(new HttpClient(h)), h);
    }

    /// <summary>One SSE data event with a content piece (or none) and a finish_reason (or null).</summary>
    internal static string Chunk(string? content, string? finish = null) =>
        "data: " + System.Text.Json.JsonSerializer.Serialize(new
        {
            choices = new[] { new { delta = content == null ? (object)new { } : new { content }, finish_reason = finish } },
        }) + "\n\n";

    /// <summary>A complete llama-server style stream: the pieces, a closing chunk with finish_reason, then [DONE].</summary>
    internal static string Reply(string content, string finish = "stop")
    {
        var sb = new StringBuilder();
        // Split in a few pieces so the test also covers the joining.
        var mid = content.Length / 2;
        sb.Append(Chunk(content[..mid])).Append(Chunk(content[mid..])).Append(Chunk(null, finish));
        return sb.Append("data: [DONE]\n\n").ToString();
    }

    private static readonly Uri Url = new("http://127.0.0.1:9/");
    private const string NoAnswer = "Das lokale Sprachmodell hat nicht geantwortet. Details im Protokoll.";

    /// <summary>Answers 200 with a stream whose chunks arrive with delays; a null chunk text means "hang until cancelled".</summary>
    private sealed class SlowStreamHandler(Func<Stream, CancellationToken, Task> produce) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var pipe = new System.IO.Pipelines.Pipe();
            _ = Task.Run(async () =>
            {
                try
                {
                    await produce(pipe.Writer.AsStream(), ct);
                    await pipe.Writer.CompleteAsync();
                }
                catch (Exception ex)
                {
                    await pipe.Writer.CompleteAsync(ex);
                }
            });
            var content = new StreamContent(pipe.Reader.AsStream());
            content.Headers.ContentType = new("text/event-stream");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private static async Task Send(Stream s, string text, CancellationToken ct)
    {
        await s.WriteAsync(Encoding.UTF8.GetBytes(text), ct);
        await s.FlushAsync(ct);
    }

    private static LocalLlmClient SlowClient(Func<Stream, CancellationToken, Task> produce) =>
        new(new HttpClient(new SlowStreamHandler(produce)) { Timeout = Timeout.InfiniteTimeSpan });

    [Fact]
    public async Task RequestShape_AndThinkStripping()
    {
        var (c, h) = Make();
        h.Responses.Enqueue((HttpStatusCode.OK, Reply("<think>\nhmm\n</think>\n\n  Hallo Welt \n")));
        var text = await c.CompleteAsync(new Uri("http://127.0.0.1:1234/"), "SYS", "USER", CancellationToken.None);
        Assert.Equal("Hallo Welt", text);
        Assert.Equal("http://127.0.0.1:1234/v1/chat/completions", h.Calls[0].Request.RequestUri!.ToString());
        var j = h.Json(0);
        Assert.Equal("system", (string?)j["messages"]![0]!["role"]);
        Assert.Equal("SYS", (string?)j["messages"]![0]!["content"]);
        Assert.Equal("USER", (string?)j["messages"]![1]!["content"]);
        Assert.Equal(0, (int?)j["temperature"]);
        Assert.Equal(4096, (int?)j["max_tokens"]);
        Assert.False((bool?)j["chat_template_kwargs"]!["enable_thinking"]);
        Assert.True((bool?)j["stream"]);
    }

    [Fact]
    public async Task LengthFinish_Throws_SoThePartialTextNeverReplacesTheSelection()
    {
        var (c, h) = Make();
        h.Responses.Enqueue((HttpStatusCode.OK, Reply("abgeschnitten", "length")));
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(new Uri("http://127.0.0.1:9/"), "s", "u", CancellationToken.None));
        Assert.Equal("Der Text ist für das Offline-Modell zu lang. Bitte kürzer diktieren oder einen kürzeren Abschnitt markieren.", e.Message);
    }

    [Fact]
    public async Task NonLoopback_IsRejectedWithoutNetwork()
    {
        var (c, h) = Make();
        await Assert.ThrowsAsync<LocalLlmException>(() =>
            c.CompleteAsync(new Uri("https://evil.example/"), "s", "u", CancellationToken.None));
        Assert.Empty(h.Calls);
    }

    [Fact]
    public async Task Stall_ThrowsSameUserMessage()
    {
        var c = new LocalLlmClient(new HttpClient(new HangHandler())) { RequestTimeout = TimeSpan.FromMilliseconds(200), FirstTokenTimeout = TimeSpan.FromMilliseconds(100) };
        var e = await Assert.ThrowsAsync<LocalLlmException>(() =>
            c.CompleteAsync(new Uri("http://127.0.0.1:9/"), "s", "u", CancellationToken.None));
        Assert.Equal("Das lokale Sprachmodell hat nicht geantwortet. Details im Protokoll.", e.Message);
    }

    [Fact]
    public async Task SlowButSteadyStream_IsNotCutOff()
    {
        var c = SlowClient(async (s, ct) =>
        {
            for (var i = 0; i < 15; i++)
            {
                await Send(s, Chunk($"w{i} "), ct);
                await Task.Delay(100, ct);
            }
            await Send(s, Chunk(null, "stop") + "data: [DONE]\n\n", ct);
        });
        // The stream outlasts the idle and first-token limits; the 10x margin per gap keeps it stable on a loaded CI runner.
        c.IdleTimeout = TimeSpan.FromSeconds(1);
        c.FirstTokenTimeout = TimeSpan.FromSeconds(1);
        c.RequestTimeout = TimeSpan.FromSeconds(10);
        var text = await c.CompleteAsync(Url, "s", "u", CancellationToken.None);
        Assert.Equal(string.Join(" ", Enumerable.Range(0, 15).Select(i => $"w{i}")), text);
    }

    [Fact]
    public async Task StallAfterFirstToken_Throws()
    {
        var c = SlowClient(async (s, ct) =>
        {
            await Send(s, Chunk("Hal"), ct);
            await Task.Delay(Timeout.Infinite, ct);
        });
        c.IdleTimeout = TimeSpan.FromMilliseconds(200);
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(Url, "s", "u", CancellationToken.None));
        Assert.Equal(NoAnswer, e.Message);
    }

    [Fact]
    public async Task ServerPings_DoNotHideAStall()
    {
        var c = SlowClient(async (s, ct) =>
        {
            await Send(s, Chunk("Hal"), ct);
            while (true)
            {
                await Send(s, ":\n\n", ct); // llama-server's keep-alive
                await Task.Delay(50, ct);
            }
        });
        c.IdleTimeout = TimeSpan.FromMilliseconds(400);
        c.RequestTimeout = TimeSpan.FromSeconds(20);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(Url, "s", "u", CancellationToken.None));
        Assert.Equal(NoAnswer, e.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), "the idle limit must fire, not the total cap");
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("length")]
    public async Task FinishReason_EndsTheAnswer_EvenWhenTheStreamStaysOpen(string finish)
    {
        var c = SlowClient(async (s, ct) =>
        {
            await Send(s, Chunk("Hallo") + Chunk(null, finish), ct);
            await Task.Delay(Timeout.Infinite, ct); // no [DONE], no end of the connection
        });
        c.IdleTimeout = TimeSpan.FromSeconds(3);
        var answer = c.CompleteAsync(Url, "s", "u", CancellationToken.None);
        if (finish == "stop")
            Assert.Equal("Hallo", await answer);
        else
            Assert.Contains("zu lang", (await Assert.ThrowsAsync<LocalLlmException>(() => answer)).Message);
    }

    [Fact]
    public async Task UsageChunkWithEmptyChoices_IsIgnored()
    {
        var (c, h) = Make();
        h.Responses.Enqueue((HttpStatusCode.OK, Chunk("Hal") + "data: {\"choices\":[],\"usage\":{}}\n\n" + Chunk("lo", "stop") + "data: [DONE]\n\n"));
        Assert.Equal("Hallo", await c.CompleteAsync(Url, "s", "u", CancellationToken.None));
    }

    [Fact]
    public async Task TotalCap_Throws()
    {
        var c = SlowClient(async (s, ct) =>
        {
            while (true)
            {
                await Send(s, Chunk("x"), ct);
                await Task.Delay(100, ct);
            }
        });
        c.RequestTimeout = TimeSpan.FromMilliseconds(500);
        // Idle and first-token limits are far above the cap: the bound proves the cap fired, with room for a loaded CI runner.
        c.IdleTimeout = TimeSpan.FromSeconds(10);
        c.FirstTokenTimeout = TimeSpan.FromSeconds(10);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(Url, "s", "u", CancellationToken.None));
        Assert.Equal(NoAnswer, e.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8), "the total cap must fire, not the idle limit");
    }

    [Fact]
    public async Task ConnectionDroppedMidStream_ThrowsLocalLlmException()
    {
        var c = SlowClient(async (s, ct) =>
        {
            await Send(s, Chunk("Hal"), ct);
            throw new IOException("connection reset");
        });
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(Url, "s", "u", CancellationToken.None));
        Assert.Equal(NoAnswer, e.Message);
    }

    [Fact]
    public async Task ErrorEventInStream_Throws()
    {
        var (c, h) = Make();
        h.Responses.Enqueue((HttpStatusCode.OK, Chunk("Hal") + "data: {\"error\":{\"message\":\"boom\"}}\n\n"));
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(Url, "s", "u", CancellationToken.None));
        Assert.Equal(NoAnswer, e.Message);
    }

    [Fact]
    public async Task StreamWithoutFinishReason_Throws()
    {
        var (c, h) = Make();
        h.Responses.Enqueue((HttpStatusCode.OK, Chunk("Hal") + "data: [DONE]\n\n"));
        h.Responses.Enqueue((HttpStatusCode.OK, Chunk("Hal")));
        var e = await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(Url, "s", "u", CancellationToken.None));
        Assert.Equal(NoAnswer, e.Message);
        await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(Url, "s", "u", CancellationToken.None));
    }

    [Fact]
    public async Task UserCancel_PropagatesOperationCanceled()
    {
        var c = SlowClient(async (s, ct) =>
        {
            await Send(s, Chunk("Hal"), ct);
            await Task.Delay(Timeout.Infinite, ct);
        });
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c.CompleteAsync(Url, "s", "u", cts.Token));
    }

    [Fact]
    public async Task ExplicitDeadline_AlsoCoversTheFirstToken()
    {
        var c = SlowClient(async (s, ct) =>
        {
            await Task.Delay(400, ct);
            await Send(s, Chunk("Hallo") + Chunk(null, "stop") + "data: [DONE]\n\n", ct);
        });
        c.FirstTokenTimeout = TimeSpan.FromMilliseconds(100);
        var text = await c.CompleteAsync(Url, "s", "u", CancellationToken.None, deadline: TimeSpan.FromSeconds(2));
        Assert.Equal("Hallo", text);
    }

    [Fact]
    public async Task ErrorsMapToLocalLlmException()
    {
        var (c, h) = Make();
        h.Responses.Enqueue((HttpStatusCode.InternalServerError, "boom"));
        h.Responses.Enqueue((HttpStatusCode.OK, "data: not json\n\n"));
        var u = new Uri("http://127.0.0.1:9/");
        var e1 = await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(u, "s", "u", CancellationToken.None));
        Assert.Equal("Das lokale Sprachmodell hat nicht geantwortet. Details im Protokoll.", e1.Message);
        await Assert.ThrowsAsync<LocalLlmException>(() => c.CompleteAsync(u, "s", "u", CancellationToken.None));
        var down = new LocalLlmClient(new HttpClient());
        await Assert.ThrowsAsync<LocalLlmException>(() =>
            down.CompleteAsync(new Uri("http://127.0.0.1:1/"), "s", "u", CancellationToken.None));
    }

    [Fact]
    public void PromptText_MatchesGeminiBuilding()
    {
        Assert.Equal(Prompts.DefaultPromptModeSystemPrompt + Prompts.PromptModeOutputRule, DictatePromptText.SystemPrompt(null));
        Assert.Equal("Eigener" + Prompts.PromptModeOutputRule, DictatePromptText.SystemPrompt("  Eigener \n"));
        Assert.Equal(Prompts.DictatePromptComposeMarker, DictatePromptText.SelectionBlock(""));
        Assert.Equal(Prompts.ClipboardSelectionHeader + "\n\nText", DictatePromptText.SelectionBlock("Text"));
        Assert.Equal(Prompts.ClipboardSelectionHeader + "\n\nText\n\nVOICE INSTRUCTION:\nmach kürzer",
            DictatePromptText.LocalUserTurn("Text", "mach kürzer"));
    }

    [LlamaFact]
    public async Task Live_HostStarts_AndAnswers()
    {
        using var host = new LlamaServerHost(
            Environment.GetEnvironmentVariable("WSW_LLAMA_SERVER")!,
            Environment.GetEnvironmentVariable("WSW_LLM_GGUF")!);
        Assert.False(host.IsRunning);
        await host.EnsureStartedAsync(CancellationToken.None);
        await host.EnsureStartedAsync(CancellationToken.None);
        Assert.True(host.IsRunning);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var answer = await new LocalLlmClient(http).CompleteAsync(host.BaseUrl!,
            DictatePromptText.SystemPrompt(null),
            DictatePromptText.LocalUserTurn("Hallo, das Teil kommt nächste Woche.", "mach das freundlicher"),
            CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(answer));
        Console.WriteLine("LLM answer: " + answer);
        host.Stop();
        Assert.False(host.IsRunning);
        Assert.Null(host.BaseUrl);
    }

    [Fact]
    public async Task Host_BadExecutable_ThrowsLocalLlmException()
    {
        using var host = new LlamaServerHost("/definitely/not/here", "x.gguf");
        await Assert.ThrowsAsync<LocalLlmException>(() => host.EnsureStartedAsync(CancellationToken.None));
    }
}
