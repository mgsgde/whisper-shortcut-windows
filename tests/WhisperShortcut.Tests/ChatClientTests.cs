using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class ChatClientTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly ChatMessage[] Conversation =
    {
        new(ChatRole.User, "Hallo", T0),
        new(ChatRole.Model, "Hi!", T0),
        new(ChatRole.User, "Wetter?", T0),
    };

    private sealed class Handler : HttpMessageHandler
    {
        private readonly Func<int, HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>> _answer;
        private int _calls;
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = new();
        public int CallCount => Volatile.Read(ref _calls);

        public Handler(Func<int, HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>> answer) => _answer = answer;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            int n;
            lock (Calls)
            {
                Calls.Add((request, body));
                n = ++_calls;
            }
            return await _answer(n, request, body, ct);
        }
    }

    private static ChatClient Client(Handler h, string? gemini = "g-key", string? openAi = "o-key") =>
        new(() => gemini, () => openAi, new HttpClient(h)) { RetryDelay = TimeSpan.Zero, RetryInfoBuffer = TimeSpan.Zero };

    private static Task<HttpResponseMessage> Sse(string body) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/event-stream"),
    });

    private static Task<HttpResponseMessage> Status(HttpStatusCode code, string body = "{}") =>
        Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });

    private static string GeminiObject(string? text = null, bool thought = false, string[]? sources = null, string? finish = null)
    {
        var candidate = new JsonObject();
        if (text != null)
        {
            var part = new JsonObject { ["text"] = text };
            if (thought) part["thought"] = true;
            candidate["content"] = new JsonObject { ["role"] = "model", ["parts"] = new JsonArray(part) };
        }
        if (sources != null)
        {
            var chunks = new JsonArray();
            foreach (var s in sources)
            {
                var (uri, title) = s.Split('|') is { Length: 2 } p ? (p[0], p[1]) : (s, "");
                chunks.Add(new JsonObject { ["web"] = new JsonObject { ["uri"] = uri, ["title"] = title } });
            }
            candidate["groundingMetadata"] = new JsonObject { ["groundingChunks"] = chunks };
        }
        if (finish != null) candidate["finishReason"] = finish;
        return "data: " + new JsonObject { ["candidates"] = new JsonArray(candidate) }.ToJsonString() + "\r\n\r\n";
    }

    private static string OpenAiObject(string? content, string? finish = null) =>
        "data: " + new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject
            {
                ["delta"] = content == null ? new JsonObject() : new JsonObject { ["content"] = content },
                ["finish_reason"] = finish,
            }),
        }.ToJsonString() + "\n\n";

    /// <summary>A body that yields <c>first</c>, then throws like a dropped connection.</summary>
    private sealed class DroppingStream(byte[] first) : Stream
    {
        private bool _sent;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_sent) throw new IOException("connection reset");
            _sent = true;
            first.CopyTo(buffer);
            return new ValueTask<int>(first.Length);
        }
    }

    private static Task<HttpResponseMessage> Dropping(string firstSse) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StreamContent(new DroppingStream(Encoding.UTF8.GetBytes(firstSse))),
    });

    private static Task<ChatReply> Gemini(ChatClient c, List<string>? deltas = null, bool webSearch = true, CancellationToken ct = default) =>
        c.SendAsync(Engine.Gemini, "gemini-3.8-flash", "SYSTEM", Conversation, deltas == null ? null : deltas.Add, webSearch, ct);

    private static Task<ChatReply> OpenAi(ChatClient c, List<string>? deltas = null, CancellationToken ct = default) =>
        c.SendAsync(Engine.OpenAI, "gpt-5", "SYSTEM", Conversation, deltas == null ? null : deltas.Add, false, ct);

    // ---- Gemini ----

    [Fact]
    public async Task Gemini_streams_text_skips_thoughts_and_collects_deduplicated_sources()
    {
        var h = new Handler((_, _, _, _) => Sse(
            GeminiObject("denke nach", thought: true)
            + GeminiObject("Heute ")
            + GeminiObject("ist es sonnig.", sources: new[] { "https://a.example|Seite A", "https://b.example|Seite B" })
            + GeminiObject(null, sources: new[] { "https://a.example|Seite A", "https://c.example|", }, finish: "STOP")));
        var deltas = new List<string>();
        var reply = await Gemini(Client(h), deltas);

        Assert.Equal("Heute ist es sonnig.", reply.Text);
        Assert.Equal(new[] { "Heute ", "ist es sonnig." }, deltas);
        Assert.Equal(new[] { "https://a.example", "https://b.example", "https://c.example" }, reply.Sources.Select(s => s.Url));
        Assert.Equal("Seite A", reply.Sources[0].Title);
        Assert.Equal("https://c.example", reply.Sources[2].Title); // no title: the URL stands in
    }

    [Fact]
    public async Task Gemini_request_has_url_key_system_roles_thinking_and_search_tool()
    {
        var h = new Handler((_, _, _, _) => Sse(GeminiObject("ok")));
        await Gemini(Client(h), webSearch: true);

        var (request, body) = h.Calls[0];
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:streamGenerateContent?alt=sse",
            request.RequestUri!.ToString());
        Assert.Equal("g-key", request.Headers.GetValues("x-goog-api-key").Single());
        var json = JsonNode.Parse(body)!;
        Assert.Equal("SYSTEM", (string?)json["systemInstruction"]!["parts"]![0]!["text"]);
        var contents = json["contents"]!.AsArray();
        Assert.Equal(new[] { "user", "model", "user" }, contents.Select(c => (string?)c!["role"]));
        Assert.Equal("Wetter?", (string?)contents[2]!["parts"]![0]!["text"]);
        Assert.Equal("low", (string?)json["generationConfig"]!["thinkingConfig"]!["thinkingLevel"]);
        Assert.NotNull(json["tools"]![0]!["google_search"]);
    }

    [Fact]
    public async Task Gemini_request_has_no_tools_without_web_search()
    {
        var h = new Handler((_, _, _, _) => Sse(GeminiObject("ok")));
        await Gemini(Client(h), webSearch: false);
        Assert.Null(JsonNode.Parse(h.Calls[0].Body)!["tools"]);
    }

    [Fact]
    public async Task Gemini_ignores_non_data_lines_and_garbage()
    {
        var h = new Handler((_, _, _, _) => Sse(": keep-alive\r\n\r\ndata: not json\r\n\r\n" + GeminiObject("Text") + "data: [DONE]\r\n"));
        Assert.Equal("Text", (await Gemini(Client(h))).Text);
    }

    [Fact]
    public async Task Gemini_empty_answer_throws_server_error_without_retry()
    {
        var h = new Handler((_, _, _, _) => Sse(GeminiObject(null, finish: "STOP")));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h)));
        Assert.Equal(CloudErrorKind.Server, ex.Kind);
        Assert.Equal(1, h.CallCount);
    }

    [Fact]
    public async Task Gemini_blocked_prompt_throws_server_error()
    {
        var h = new Handler((_, _, _, _) => Sse("data: {\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}\r\n\r\n"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h)));
        Assert.Equal(CloudErrorKind.Server, ex.Kind);
        Assert.Contains("SAFETY", ex.Message);
        Assert.Equal(1, h.CallCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, CloudErrorKind.InvalidKey)]
    [InlineData(HttpStatusCode.Forbidden, CloudErrorKind.InvalidKey)]
    [InlineData(HttpStatusCode.NotFound, CloudErrorKind.Server)]
    public async Task Gemini_permanent_http_errors_are_mapped_and_not_retried(HttpStatusCode code, CloudErrorKind kind)
    {
        var h = new Handler((_, _, _, _) => Status(code));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h)));
        Assert.Equal(kind, ex.Kind);
        Assert.Equal(1, h.CallCount);
    }

    [Fact]
    public async Task Gemini_daily_quota_is_not_retried()
    {
        var h = new Handler((_, _, _, _) => Status((HttpStatusCode)429, "{\"error\":{\"message\":\"PerDay limit\"}}"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h)));
        Assert.Equal(CloudErrorKind.Quota, ex.Kind);
        Assert.Equal(1, h.CallCount);
    }

    // ---- OpenAI ----

    [Fact]
    public async Task OpenAi_streams_deltas_and_stops_at_done()
    {
        var h = new Handler((_, _, _, _) => Sse(
            OpenAiObject("") + OpenAiObject("Guten ") + OpenAiObject("Tag") + OpenAiObject(null, "stop")
            + "data: [DONE]\n\n" + OpenAiObject("NACH DONE")));
        var deltas = new List<string>();
        var reply = await OpenAi(Client(h), deltas);

        Assert.Equal("Guten Tag", reply.Text);
        Assert.Equal(new[] { "Guten ", "Tag" }, deltas);
        Assert.Empty(reply.Sources);
    }

    [Fact]
    public async Task OpenAi_request_has_url_bearer_stream_and_roles()
    {
        var h = new Handler((_, _, _, _) => Sse(OpenAiObject("ok") + "data: [DONE]\n\n"));
        await OpenAi(Client(h));

        var (request, body) = h.Calls[0];
        Assert.Equal("https://api.openai.com/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal("o-key", request.Headers.Authorization.Parameter);
        var json = JsonNode.Parse(body)!;
        Assert.Equal("gpt-5", (string?)json["model"]);
        Assert.True((bool)json["stream"]!);
        Assert.Null(json["tools"]);
        var messages = json["messages"]!.AsArray();
        Assert.Equal(new[] { "system", "user", "assistant", "user" }, messages.Select(m => (string?)m!["role"]));
        Assert.Equal("SYSTEM", (string?)messages[0]!["content"]);
        Assert.Equal("Hi!", (string?)messages[2]!["content"]);
    }

    [Fact]
    public async Task OpenAi_empty_answer_throws_server_error()
    {
        var h = new Handler((_, _, _, _) => Sse(OpenAiObject(null, "stop") + "data: [DONE]\n\n"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => OpenAi(Client(h)));
        Assert.Equal(CloudErrorKind.Server, ex.Kind);
        Assert.Equal("OpenAI", ex.Provider);
    }

    [Fact]
    public async Task OpenAi_invalid_key_and_empty_account_are_mapped()
    {
        var h = new Handler((_, _, _, _) => Status(HttpStatusCode.Unauthorized));
        var ex = await Assert.ThrowsAsync<CloudException>(() => OpenAi(Client(h)));
        Assert.Equal(CloudErrorKind.InvalidKey, ex.Kind);

        var h2 = new Handler((_, _, _, _) => Status((HttpStatusCode)429, "{\"error\":{\"code\":\"insufficient_quota\"}}"));
        var ex2 = await Assert.ThrowsAsync<CloudException>(() => OpenAi(Client(h2)));
        Assert.Equal(CloudErrorKind.Billing, ex2.Kind);
        Assert.Equal(1, h2.CallCount);
    }

    // ---- retry ----

    [Fact]
    public async Task Retries_transient_failures_before_the_first_delta()
    {
        var h = new Handler((n, _, _, _) => n switch
        {
            1 => Status(HttpStatusCode.ServiceUnavailable),
            2 => Status((HttpStatusCode)429),
            _ => Sse(GeminiObject("geschafft")),
        });
        var reply = await Gemini(Client(h));
        Assert.Equal("geschafft", reply.Text);
        Assert.Equal(3, h.CallCount);
    }

    [Fact]
    public async Task Retries_network_errors_and_gives_up_after_two_extra_tries()
    {
        var h = new Handler((_, _, _, _) => throw new HttpRequestException("offline"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => OpenAi(Client(h)));
        Assert.Equal(CloudErrorKind.Network, ex.Kind);
        Assert.Equal(3, h.CallCount);
    }

    [Fact]
    public async Task Gives_up_with_the_mapped_error_when_the_server_keeps_failing()
    {
        var h = new Handler((_, _, _, _) => Status(HttpStatusCode.BadGateway));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h)));
        Assert.Equal(CloudErrorKind.Server, ex.Kind);
        Assert.Equal(3, h.CallCount);
    }

    [Fact]
    public async Task Does_not_retry_after_the_first_delta_was_delivered()
    {
        var h = new Handler((_, _, _, _) => Dropping(GeminiObject("Anfang")));
        var deltas = new List<string>();
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h), deltas));
        Assert.Equal(CloudErrorKind.Network, ex.Kind);
        Assert.Equal(1, h.CallCount);
        Assert.Equal(new[] { "Anfang" }, deltas);
    }

    [Fact]
    public async Task OpenAi_does_not_retry_after_the_first_delta_either()
    {
        var h = new Handler((_, _, _, _) => Dropping(OpenAiObject("Anfang")));
        var ex = await Assert.ThrowsAsync<CloudException>(() => OpenAi(Client(h)));
        Assert.Equal(CloudErrorKind.Network, ex.Kind);
        Assert.Equal(1, h.CallCount);
    }

    [Fact]
    public async Task A_stream_that_drops_before_any_text_is_retried()
    {
        var h = new Handler((n, _, _, _) => n == 1 ? Dropping(": hello\r\n\r\n") : Sse(GeminiObject("zweiter Versuch")));
        Assert.Equal("zweiter Versuch", (await Gemini(Client(h))).Text);
        Assert.Equal(2, h.CallCount);
    }

    [Fact]
    public async Task A_silent_server_times_out_as_a_timeout_error()
    {
        var h = new Handler(async (_, _, _, ct) => { await Task.Delay(Timeout.Infinite, ct); return null!; });
        var client = Client(h);
        client.IdleTimeout = TimeSpan.FromMilliseconds(50);
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(client));
        Assert.Equal(CloudErrorKind.Timeout, ex.Kind);
        Assert.Equal(3, h.CallCount);
    }

    // ---- keys, engine, cancellation ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Missing_gemini_key_throws_NoKey_without_a_request(string? key)
    {
        var h = new Handler((_, _, _, _) => Sse(GeminiObject("x")));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h, gemini: key)));
        Assert.Equal(CloudErrorKind.NoKey, ex.Kind);
        Assert.Equal("Gemini", ex.Provider);
        Assert.Equal(0, h.CallCount);
    }

    [Fact]
    public async Task Missing_openai_key_throws_NoKey_without_a_request()
    {
        var h = new Handler((_, _, _, _) => Sse(OpenAiObject("x")));
        var ex = await Assert.ThrowsAsync<CloudException>(() => OpenAi(Client(h, openAi: null)));
        Assert.Equal(CloudErrorKind.NoKey, ex.Kind);
        Assert.Equal("OpenAI", ex.Provider);
        Assert.Equal(0, h.CallCount);
    }

    [Fact]
    public async Task Local_engine_is_refused()
    {
        var h = new Handler((_, _, _, _) => Sse(""));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Client(h).SendAsync(Engine.Local, "m", "s", Conversation, null, false, CancellationToken.None));
        Assert.Equal(0, h.CallCount);
    }

    [Fact]
    public async Task Cancellation_propagates_as_OperationCanceledException_without_retry()
    {
        using var cts = new CancellationTokenSource();
        var h = new Handler(async (_, _, _, ct) => { cts.Cancel(); await Task.Delay(Timeout.Infinite, ct); return null!; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Gemini(Client(h), ct: cts.Token));
        Assert.Equal(1, h.CallCount);
    }

    [Fact]
    public async Task Already_cancelled_token_sends_nothing()
    {
        var h = new Handler((_, _, _, _) => Sse(GeminiObject("x")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Gemini(Client(h), ct: new CancellationToken(true)));
        Assert.Equal(0, h.CallCount);
    }

    // ---- thinking depth ----

    [Fact]
    public async Task Gemini_sends_the_chosen_thinking_level()
    {
        var h = new Handler((_, _, _, _) => Sse(GeminiObject("ok")));
        await Client(h).SendAsync(Engine.Gemini, "gemini-3.5-flash-lite", "S", Conversation, null, false,
            CancellationToken.None, "high");
        Assert.Equal("high", (string?)JsonNode.Parse(h.Calls[0].Body)!["generationConfig"]!["thinkingConfig"]!["thinkingLevel"]);
    }

    [Fact]
    public async Task Gemini_minimal_on_3_8_flash_is_sent_as_low()
    {
        var h = new Handler((_, _, _, _) => Sse(GeminiObject("ok")));
        await Client(h).SendAsync(Engine.Gemini, "gemini-3.8-flash", "S", Conversation, null, false,
            CancellationToken.None, "minimal");
        Assert.Equal("low", (string?)JsonNode.Parse(h.Calls[0].Body)!["generationConfig"]!["thinkingConfig"]!["thinkingLevel"]);
    }

    [Fact]
    public void Gemini_image_model_has_no_generation_config()
    {
        var body = ChatClient.BuildGeminiBody("gemini-3-pro-image", "S", Conversation, false, null);
        Assert.Null(JsonNode.Parse(body)!["generationConfig"]);
    }

    [Fact]
    public async Task OpenAi_sends_reasoning_effort_only_when_there_is_one()
    {
        var h = new Handler((_, _, _, _) => Sse("data: {\"choices\":[{\"delta\":{\"content\":\"x\"}}]}\n\ndata: [DONE]\n\n"));
        await Client(h).SendAsync(Engine.OpenAI, "gpt-6-sol", "S", Conversation, null, false, CancellationToken.None, "minimal");
        await Client(h).SendAsync(Engine.OpenAI, "gpt-6-sol", "S", Conversation, null, false, CancellationToken.None);
        await Client(h).SendAsync(Engine.OpenAI, "gpt-4o", "S", Conversation, null, false, CancellationToken.None);
        Assert.Equal("none", (string?)JsonNode.Parse(h.Calls[0].Body)!["reasoning_effort"]);
        Assert.Equal("low", (string?)JsonNode.Parse(h.Calls[1].Body)!["reasoning_effort"]);
        Assert.Null(JsonNode.Parse(h.Calls[2].Body)!["reasoning_effort"]);
    }

    // ---- attachments ----

    private static ChatAttachment Png => new("a.png", "image/png", "QUJD");
    private static ChatAttachment Pdf => new("b.pdf", "application/pdf", "UERG");
    private static ChatAttachment Txt => new("c.txt", "text/plain", Convert.ToBase64String(Encoding.UTF8.GetBytes("Zeile äö")));

    [Fact]
    public void Gemini_body_puts_inline_data_before_the_text_and_keeps_attachment_only_messages()
    {
        var msgs = new[]
        {
            new ChatMessage(ChatRole.User, "Was ist das?", T0, null, null, new[] { Png, Pdf }),
            new ChatMessage(ChatRole.Model, "Ein Bild.", T0),
            new ChatMessage(ChatRole.User, "  ", T0, null, null, new[] { Txt }),
        };
        var contents = JsonNode.Parse(ChatClient.BuildGeminiBody("gemini-3.8-flash", "S", msgs, false, null))!["contents"]!.AsArray();
        Assert.Equal(3, contents.Count);
        var p0 = contents[0]!["parts"]!.AsArray();
        Assert.Equal(3, p0.Count);
        Assert.Equal("image/png", (string?)p0[0]!["inline_data"]!["mime_type"]);
        Assert.Equal("QUJD", (string?)p0[0]!["inline_data"]!["data"]);
        Assert.Equal("application/pdf", (string?)p0[1]!["inline_data"]!["mime_type"]);
        Assert.Equal("Was ist das?", (string?)p0[2]!["text"]);
        var p2 = contents[2]!["parts"]!.AsArray();
        Assert.Single(p2);
        Assert.NotNull(p2[0]!["inline_data"]);
    }

    [Fact]
    public void Gemini_body_still_skips_blank_messages_without_attachments()
    {
        var msgs = new[] { new ChatMessage(ChatRole.User, "x", T0), new ChatMessage(ChatRole.User, " ", T0) };
        Assert.Single(JsonNode.Parse(ChatClient.BuildGeminiBody("gemini-3.8-flash", "S", msgs, false, null))!["contents"]!.AsArray());
    }

    [Fact]
    public void OpenAi_body_uses_content_parts_for_image_pdf_and_text_files()
    {
        var msgs = new[]
        {
            new ChatMessage(ChatRole.User, "Schau", T0, null, null, new[] { Png, Pdf, Txt }),
            new ChatMessage(ChatRole.Model, "ok", T0),
            new ChatMessage(ChatRole.User, "weiter", T0),
        };
        var list = JsonNode.Parse(ChatClient.BuildOpenAiBody("gpt-6-sol", "S", msgs))!["messages"]!.AsArray();
        var parts = list[1]!["content"]!.AsArray();
        Assert.Equal("text", (string?)parts[0]!["type"]);
        Assert.Equal("Schau", (string?)parts[0]!["text"]);
        Assert.Equal("image_url", (string?)parts[1]!["type"]);
        Assert.Equal("data:image/png;base64,QUJD", (string?)parts[1]!["image_url"]!["url"]);
        Assert.Equal("file", (string?)parts[2]!["type"]);
        Assert.Equal("b.pdf", (string?)parts[2]!["file"]!["filename"]);
        Assert.Equal("data:application/pdf;base64,UERG", (string?)parts[2]!["file"]!["file_data"]);
        Assert.Equal("text", (string?)parts[3]!["type"]);
        Assert.Equal("Datei „c.txt“:\nZeile äö", (string?)parts[3]!["text"]);
        // Without attachments the content stays a plain string.
        Assert.Equal("ok", (string?)list[2]!["content"]);
        Assert.Equal("weiter", (string?)list[3]!["content"]);
    }

    [Fact]
    public void OpenAi_body_omits_the_text_part_of_a_blank_message()
    {
        var msgs = new[] { new ChatMessage(ChatRole.User, "", T0, null, null, new[] { Png }) };
        var parts = JsonNode.Parse(ChatClient.BuildOpenAiBody("gpt-6-sol", "", msgs))!["messages"]![0]!["content"]!.AsArray();
        Assert.Single(parts);
        Assert.Equal("image_url", (string?)parts[0]!["type"]);
    }

    // ---- Retry-After / RetryInfo / daily quota ----

    private const string RetryInfo100s =
        "{\"error\":{\"code\":429,\"status\":\"RESOURCE_EXHAUSTED\",\"details\":[{\"@type\":\"type.googleapis.com/google.rpc.RetryInfo\",\"retryDelay\":\"100s\"}]}}";
    private const string RetryInfo0s =
        "{\"error\":{\"code\":429,\"status\":\"RESOURCE_EXHAUSTED\",\"details\":[{\"@type\":\"type.googleapis.com/google.rpc.RetryInfo\",\"retryDelay\":\"0s\"}]}}";

    [Fact]
    public async Task Gemini_gives_up_at_once_when_RetryInfo_asks_for_longer_than_a_minute()
    {
        var h = new Handler((_, _, _, _) => Status((HttpStatusCode)429, RetryInfo100s));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h)));
        Assert.Equal(CloudErrorKind.Quota, ex.Kind);
        Assert.Equal(1, h.CallCount);
    }

    [Fact]
    public async Task Gemini_retries_a_429_with_a_short_RetryInfo()
    {
        var h = new Handler((n, _, _, _) => n == 1 ? Status((HttpStatusCode)429, RetryInfo0s) : Sse(GeminiObject("danach")));
        Assert.Equal("danach", (await Gemini(Client(h))).Text);
        Assert.Equal(2, h.CallCount);
    }

    [Fact]
    public async Task Gemini_does_not_retry_a_daily_quota()
    {
        var h = new Handler((_, _, _, _) => Status((HttpStatusCode)429, "{\"error\":{\"message\":\"Quota exceeded ... PerDay ...\"}}"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(h)));
        Assert.Equal(CloudErrorKind.Quota, ex.Kind);
        Assert.Equal(1, h.CallCount);
    }

    [Fact]
    public async Task OpenAi_gives_up_at_once_when_Retry_After_is_longer_than_a_minute()
    {
        var h = new Handler((_, _, _, _) =>
        {
            var r = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("{}") };
            r.Headers.TryAddWithoutValidation("retry-after", "120");
            return Task.FromResult(r);
        });
        var ex = await Assert.ThrowsAsync<CloudException>(() => OpenAi(Client(h)));
        Assert.Equal(CloudErrorKind.Quota, ex.Kind);
        Assert.Equal(1, h.CallCount);
    }

    [Fact]
    public async Task OpenAi_retries_a_429_with_a_short_Retry_After()
    {
        var h = new Handler((n, _, _, _) =>
        {
            if (n > 1) return Sse(OpenAiObject("danach"));
            var r = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("{}") };
            r.Headers.TryAddWithoutValidation("retry-after-ms", "0");
            return Task.FromResult(r);
        });
        Assert.Equal("danach", (await OpenAi(Client(h))).Text);
        Assert.Equal(2, h.CallCount);
    }

    [Fact]
    public async Task A_blocked_prompt_and_an_empty_answer_are_not_retried()
    {
        var blocked = new Handler((_, _, _, _) => Sse("data: {\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}\r\n\r\n"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(blocked)));
        Assert.Equal("Gemini hat die Anfrage abgelehnt (SAFETY).", ex.Message);
        Assert.Equal(1, blocked.CallCount);

        var empty = new Handler((_, _, _, _) => Sse(": nothing\r\n\r\n"));
        var ex2 = await Assert.ThrowsAsync<CloudException>(() => Gemini(Client(empty)));
        Assert.Equal("Gemini hat keine Antwort geliefert. Bitte noch einmal versuchen.", ex2.Message);
        Assert.Equal(1, empty.CallCount);
    }

    [Fact]
    public async Task OpenAi_empty_answer_message_is_pinned()
    {
        var empty = new Handler((_, _, _, _) => Sse("data: [DONE]\r\n\r\n"));
        var ex = await Assert.ThrowsAsync<CloudException>(() => OpenAi(Client(empty)));
        Assert.Equal("OpenAI hat keine Antwort geliefert. Bitte noch einmal versuchen.", ex.Message);
        Assert.Equal(1, empty.CallCount);
    }

    // ---- tools ----

    private static readonly ChatToolDeclaration[] Decls =
    {
        new("get_time", "Returns the time.", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["zone"] = new JsonObject { ["type"] = "string" } },
        }),
    };

    private sealed class FakeToolbox(Func<ChatToolCall, ChatToolResult>? run = null) : IChatToolbox
    {
        public List<ChatToolCall> Calls { get; } = new();
        public IReadOnlyList<ChatToolDeclaration> Declarations => Decls;
        public Task<ChatToolResult> RunAsync(ChatToolCall call, CancellationToken ct)
        {
            Calls.Add(call);
            return Task.FromResult(run?.Invoke(call) ?? new ChatToolResult(call.Id, call.Name, "{\"time\":\"12:00\"}"));
        }
    }

    private static string GeminiPartsChunk(params JsonObject[] parts) =>
        "data: " + new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonObject { ["role"] = "model", ["parts"] = new JsonArray(parts.Select(p => (JsonNode)p).ToArray()) },
            }),
        }.ToJsonString() + "\r\n\r\n";

    private static JsonObject CallPart(string name, string? id = null, string? signature = null)
    {
        var fc = new JsonObject { ["name"] = name, ["args"] = new JsonObject { ["zone"] = "UTC" } };
        if (id != null) fc["id"] = id;
        var part = new JsonObject { ["functionCall"] = fc };
        if (signature != null) part["thoughtSignature"] = signature;
        return part;
    }

    private static string OpenAiCallChunk(int index, string? id, string? name, string? args) =>
        "data: " + new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject
            {
                ["delta"] = new JsonObject
                {
                    ["tool_calls"] = new JsonArray(new JsonObject
                    {
                        ["index"] = index,
                        ["id"] = id,
                        ["function"] = new JsonObject { ["name"] = name, ["arguments"] = args },
                    }),
                },
            }),
        }.ToJsonString() + "\n\n";

    /// <summary>
    /// Two changes in one round: the first is applied, on the second card the user stops the answer. The applied one has to
    /// reach the chat history (Mac commitPartialOrRemove), and every call needs a result or OpenAI refuses the next request.
    /// </summary>
    [Fact]
    public async Task Cancel_on_the_second_call_still_hands_over_the_round_with_the_first_result()
    {
        using var cts = new CancellationTokenSource();
        var h = new Handler((_, _, _, _) => Sse(GeminiPartsChunk(CallPart("get_time", "c-1"), CallPart("get_time", "c-2"), CallPart("get_time", "c-3"))));
        var box = new FakeToolbox(call =>
        {
            if (call.Id == "c-1") return new ChatToolResult(call.Id, call.Name, "{\"status\":\"applied\"}", Label: "Einstellungen geändert");
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });
        var rounds = new List<(ChatMessage Model, ChatMessage Tool)>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(h).SendAsync(Engine.Gemini, "gemini-3.8-flash", "S",
            Conversation, null, false, cts.Token, null, box, (m, t) => rounds.Add((m, t))));

        var (model, tool) = Assert.Single(rounds);
        Assert.Equal(new[] { "c-1", "c-2", "c-3" }, model.ToolCalls!.Select(c => c.Id));
        Assert.Equal(new[] { "c-1", "c-2", "c-3" }, tool.ToolResults!.Select(r => r.CallId));
        Assert.Equal(new[] { ChatToolOutcome.Ok, ChatToolOutcome.Denied, ChatToolOutcome.Denied }, tool.ToolResults!.Select(r => r.Outcome));
        Assert.Equal(new[] { "c-1", "c-2" }, box.Calls.Select(c => c.Id)); // nothing runs after the stop
    }

    [Fact]
    public async Task Cancel_on_the_first_call_hands_over_no_round()
    {
        using var cts = new CancellationTokenSource();
        var h = new Handler((_, _, _, _) => Sse(GeminiPartsChunk(CallPart("get_time", "c-1"), CallPart("get_time", "c-2"))));
        var box = new FakeToolbox(_ => { cts.Cancel(); throw new OperationCanceledException(cts.Token); });
        var rounds = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(h).SendAsync(Engine.Gemini, "gemini-3.8-flash", "S",
            Conversation, null, false, cts.Token, null, box, (_, _) => rounds++));
        Assert.Equal(0, rounds);
    }

    [Fact]
    public void Gemini_body_with_tools_has_search_declarations_and_tool_config()
    {
        var body = JsonNode.Parse(ChatClient.BuildGeminiBody("gemini-3.8-flash", "S", Conversation, true, null, Decls))!;
        var tools = body["tools"]!.AsArray();
        Assert.NotNull(tools[0]!["google_search"]);
        var decl = tools[1]!["function_declarations"]![0]!;
        Assert.Equal("get_time", (string?)decl["name"]);
        Assert.Equal("Returns the time.", (string?)decl["description"]);
        Assert.Equal("object", (string?)decl["parameters"]!["type"]);
        Assert.True((bool?)body["tool_config"]!["include_server_side_tool_invocations"]);

        var plain = JsonNode.Parse(ChatClient.BuildGeminiBody("gemini-3.8-flash", "S", Conversation, true))!;
        Assert.Null(plain["tool_config"]);
        Assert.Single(plain["tools"]!.AsArray());
        Assert.Null(JsonNode.Parse(ChatClient.BuildGeminiBody("gemini-3.8-flash", "S", Conversation, false))!["tools"]);
    }

    [Fact]
    public void Gemini_body_history_echoes_parts_and_answers_with_function_responses()
    {
        const string parts = "[{\"text\":\"Ich schaue nach.\",\"thoughtSignature\":\"SIG\"},{\"functionCall\":{\"name\":\"get_time\",\"args\":{},\"id\":\"c-1\"}},{\"functionCall\":{\"name\":\"get_time\",\"args\":{}}}]";
        var messages = new ChatMessage[]
        {
            new(ChatRole.User, "Zeit?", T0),
            new(ChatRole.Model, "Ich schaue nach.", T0, ToolCalls: new[] { new ChatToolCall("c-1", "get_time", "{}"), new ChatToolCall("call_1", "get_time", "{}") }, GeminiParts: parts),
            new(ChatRole.Tool, "", T0, ToolResults: new[]
            {
                new ChatToolResult("c-1", "get_time", "{\"time\":\"12:00\"}"),
                new ChatToolResult("call_1", "get_time", "plain text"),
            }),
        };
        var contents = JsonNode.Parse(ChatClient.BuildGeminiBody("gemini-3.8-flash", "S", messages, false, null, Decls))!["contents"]!.AsArray();
        Assert.Equal(3, contents.Count);
        Assert.Equal("model", (string?)contents[1]!["role"]);
        Assert.Equal("SIG", (string?)contents[1]!["parts"]![0]!["thoughtSignature"]);
        Assert.Equal("c-1", (string?)contents[1]!["parts"]![1]!["functionCall"]!["id"]);
        var responses = contents[2]!["parts"]!.AsArray();
        Assert.Equal("user", (string?)contents[2]!["role"]);
        Assert.Equal("c-1", (string?)responses[0]!["functionResponse"]!["id"]);
        Assert.Equal("12:00", (string?)responses[0]!["functionResponse"]!["response"]!["time"]);
        Assert.Null(responses[1]!["functionResponse"]!["id"]);
        Assert.Equal("plain text", (string?)responses[1]!["functionResponse"]!["response"]!["result"]);
    }

    [Fact]
    public void Gemini_body_sends_only_the_text_of_an_openai_made_tool_turn()
    {
        var messages = new ChatMessage[]
        {
            new(ChatRole.User, "Zeit?", T0),
            new(ChatRole.Model, "Ich schaue nach.", T0, ToolCalls: new[] { new ChatToolCall("c-1", "get_time", "{}") }),
            new(ChatRole.Tool, "", T0, ToolResults: new[] { new ChatToolResult("c-1", "get_time", "{}") }),
            new(ChatRole.Model, "Es ist 12 Uhr.", T0),
            new(ChatRole.User, "Danke", T0),
        };
        var contents = JsonNode.Parse(ChatClient.BuildGeminiBody("gemini-3.8-flash", "S", messages, false))!["contents"]!.AsArray();
        Assert.Equal(4, contents.Count);
        Assert.Equal("Ich schaue nach.", (string?)contents[1]!["parts"]![0]!["text"]);
        Assert.Null(contents[1]!["parts"]![0]!["functionCall"]);
        Assert.Equal("Es ist 12 Uhr.", (string?)contents[2]!["parts"]![0]!["text"]);
    }

    [Fact]
    public void OpenAi_body_has_tools_assistant_tool_calls_tool_messages_and_tool_choice_none_on_the_final_round()
    {
        var messages = new ChatMessage[]
        {
            new(ChatRole.User, "Zeit?", T0),
            new(ChatRole.Model, "", T0, ToolCalls: new[] { new ChatToolCall("c-1", "get_time", "{\"zone\":\"UTC\"}") }),
            new(ChatRole.Tool, "", T0, ToolResults: new[] { new ChatToolResult("c-1", "get_time", "{\"time\":\"12:00\"}") }),
        };
        var body = JsonNode.Parse(ChatClient.BuildOpenAiBody("gpt-5", "S", messages, null, Decls))!;
        Assert.Equal("function", (string?)body["tools"]![0]!["type"]);
        Assert.Equal("get_time", (string?)body["tools"]![0]!["function"]!["name"]);
        Assert.Null(body["tool_choice"]);
        var list = body["messages"]!.AsArray();
        Assert.Equal(4, list.Count); // system, user, assistant, tool
        Assert.Equal("assistant", (string?)list[2]!["role"]);
        Assert.Null(list[2]!["content"]);
        Assert.Equal("c-1", (string?)list[2]!["tool_calls"]![0]!["id"]);
        Assert.Equal("{\"zone\":\"UTC\"}", (string?)list[2]!["tool_calls"]![0]!["function"]!["arguments"]);
        Assert.Equal("tool", (string?)list[3]!["role"]);
        Assert.Equal("c-1", (string?)list[3]!["tool_call_id"]);
        Assert.Equal("{\"time\":\"12:00\"}", (string?)list[3]!["content"]);

        var last = JsonNode.Parse(ChatClient.BuildOpenAiBody("gpt-5", "S", messages, null, Decls, finalRound: true))!;
        Assert.Equal("none", (string?)last["tool_choice"]);
        Assert.Null(JsonNode.Parse(ChatClient.BuildOpenAiBody("gpt-5", "S", Conversation))!["tools"]);
    }

    [Fact]
    public void ParseGeminiChunk_collects_calls_drops_thoughts_keeps_signatures_and_merges_text()
    {
        var turn = new GeminiTurn();
        var sources = new List<ChatSource>();
        var json1 = new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonObject
                {
                    ["parts"] = new JsonArray(
                        new JsonObject { ["text"] = "grübel", ["thought"] = true },
                        new JsonObject { ["text"] = "Ich " },
                        new JsonObject { ["text"] = "schaue nach." }),
                },
            }),
        }.ToJsonString();
        var json2 = GeminiPartsChunk(CallPart("get_time", signature: "SIG"))[6..].TrimEnd();
        Assert.Equal("Ich schaue nach.", ChatClient.ParseGeminiChunk(json1, sources, turn));
        Assert.Equal("", ChatClient.ParseGeminiChunk(json2, sources, turn));

        var parts = JsonNode.Parse(turn.PartsJson())!.AsArray();
        Assert.Equal(2, parts.Count);
        Assert.Equal("Ich schaue nach.", (string?)parts[0]!["text"]);
        Assert.Equal("SIG", (string?)parts[1]!["thoughtSignature"]);
        var call = Assert.Single(turn.Calls);
        Assert.Equal(new ChatToolCall("call_0", "get_time", "{\"zone\":\"UTC\"}"), call);
    }

    [Fact]
    public void GeminiTurn_replaces_a_resent_call_with_the_same_id()
    {
        var turn = new GeminiTurn();
        foreach (var chunk in new[] { CallPart("get_time", "a"), CallPart("get_time", "a"), CallPart("get_time", "b") })
            ChatClient.ParseGeminiChunk(GeminiPartsChunk(chunk)[6..].TrimEnd(), new List<ChatSource>(), turn);
        Assert.Equal(new[] { "a", "b" }, turn.Calls.Select(c => c.Id));
    }

    [Fact]
    public void ParseOpenAiChunk_builds_one_call_from_streamed_pieces()
    {
        var calls = new OpenAiCalls();
        foreach (var chunk in new[]
        {
            OpenAiCallChunk(0, "call_abc", "get_time", ""),
            OpenAiCallChunk(0, null, null, "{\"zone\":"),
            OpenAiCallChunk(0, null, null, "\"UTC\"}"),
        })
            Assert.Equal("", ChatClient.ParseOpenAiChunk(chunk[6..].TrimEnd(), calls));
        Assert.Equal(new ChatToolCall("call_abc", "get_time", "{\"zone\":\"UTC\"}"), Assert.Single(calls.Calls));
    }

    [Fact]
    public async Task Gemini_tool_loop_runs_the_call_and_sends_the_function_response()
    {
        var h = new Handler((n, _, _, _) => Sse(n == 1
            ? GeminiPartsChunk(new JsonObject { ["text"] = "Moment. " }, CallPart("get_time", "c-1", "SIG"))
            : GeminiObject("Es ist 12 Uhr.", sources: new[] { "https://a.example|A" })));
        var toolbox = new FakeToolbox();
        var rounds = new List<(ChatMessage Model, ChatMessage Tool)>();
        var reply = await Client(h).SendAsync(Engine.Gemini, "gemini-3.8-flash", "S", Conversation, null, false, CancellationToken.None,
            tools: toolbox, onToolRound: (m, t) => rounds.Add((m, t)));

        Assert.Equal("Es ist 12 Uhr.", reply.Text);
        Assert.Equal("https://a.example", Assert.Single(reply.Sources).Url);
        Assert.Equal(2, h.CallCount);
        Assert.Equal("get_time", Assert.Single(toolbox.Calls).Name);
        var (model, tool) = Assert.Single(rounds);
        Assert.Equal("Moment.", model.Text);
        Assert.Equal("c-1", Assert.Single(model.ToolCalls!).Id);
        Assert.Contains("SIG", model.GeminiParts);
        Assert.Equal(ChatRole.Tool, tool.Role);
        Assert.Equal(ChatToolOutcome.Ok, Assert.Single(tool.ToolResults!).Outcome);

        var second = JsonNode.Parse(h.Calls[1].Body)!;
        var contents = second["contents"]!.AsArray();
        Assert.Equal("SIG", (string?)contents[^2]!["parts"]![1]!["thoughtSignature"]);
        Assert.Equal("c-1", (string?)contents[^1]!["parts"]![0]!["functionResponse"]!["id"]);
    }

    [Fact]
    public async Task Openai_tool_loop_runs_the_call_and_sends_the_tool_message()
    {
        var h = new Handler((n, _, _, _) => Sse(n == 1
            ? OpenAiCallChunk(0, "call_1", "get_time", "{}") + "data: [DONE]\n\n"
            : OpenAiObject("Es ist 12 Uhr.") + "data: [DONE]\n\n"));
        var toolbox = new FakeToolbox();
        var rounds = 0;
        var reply = await Client(h).SendAsync(Engine.OpenAI, "gpt-5", "S", Conversation, null, false, CancellationToken.None,
            tools: toolbox, onToolRound: (_, _) => rounds++);

        Assert.Equal("Es ist 12 Uhr.", reply.Text);
        Assert.Equal(1, rounds);
        var list = JsonNode.Parse(h.Calls[1].Body)!["messages"]!.AsArray();
        Assert.Equal("tool", (string?)list[^1]!["role"]);
        Assert.Equal("call_1", (string?)list[^1]!["tool_call_id"]);
        Assert.Null(list[^2]!["content"]);
    }

    [Fact]
    public async Task Tool_loop_answers_an_undeclared_tool_with_the_mac_error()
    {
        var h = new Handler((n, _, _, _) => Sse(n == 1
            ? GeminiPartsChunk(CallPart("delete_everything", "x"))
            : GeminiObject("Okay.")));
        var toolbox = new FakeToolbox();
        ChatMessage? toolTurn = null;
        await Client(h).SendAsync(Engine.Gemini, "gemini-3.8-flash", "S", Conversation, null, false, CancellationToken.None,
            tools: toolbox, onToolRound: (_, t) => toolTurn = t);

        Assert.Empty(toolbox.Calls);
        var result = Assert.Single(toolTurn!.ToolResults!);
        Assert.Equal(ChatToolOutcome.Failed, result.Outcome);
        Assert.Equal("{\"error\":\"The tool delete_everything is not available in this conversation.\"}", result.Content);
    }

    [Fact]
    public async Task Tool_loop_turns_a_throwing_tool_into_a_failed_result()
    {
        var h = new Handler((n, _, _, _) => Sse(n == 1 ? GeminiPartsChunk(CallPart("get_time", "x")) : GeminiObject("Okay.")));
        var toolbox = new ThrowingToolbox();
        ChatMessage? toolTurn = null;
        await Client(h).SendAsync(Engine.Gemini, "gemini-3.8-flash", "S", Conversation, null, false, CancellationToken.None,
            tools: toolbox, onToolRound: (_, t) => toolTurn = t);
        var result = Assert.Single(toolTurn!.ToolResults!);
        Assert.Equal(ChatToolOutcome.Failed, result.Outcome);
        Assert.Equal("{\"error\":\"Tool failed: boom\"}", result.Content);
    }

    private sealed class ThrowingToolbox : IChatToolbox
    {
        public IReadOnlyList<ChatToolDeclaration> Declarations => Decls;
        public Task<ChatToolResult> RunAsync(ChatToolCall call, CancellationToken ct) => throw new InvalidOperationException("boom");
    }

    [Fact]
    public async Task Tool_loop_forces_an_answer_on_the_final_round()
    {
        var h = new Handler((n, _, _, _) => Sse(n <= ChatClient.MaxToolRounds
            ? OpenAiCallChunk(0, "call_" + n, "get_time", "{}") + "data: [DONE]\n\n"
            : OpenAiObject("Fertig.") + "data: [DONE]\n\n"));
        var reply = await Client(h).SendAsync(Engine.OpenAI, "gpt-5", "S", Conversation, null, false, CancellationToken.None,
            tools: new FakeToolbox());

        Assert.Equal("Fertig.", reply.Text);
        Assert.Equal(ChatClient.MaxToolRounds + 1, h.CallCount);
        Assert.Null(JsonNode.Parse(h.Calls[^2].Body)!["tool_choice"]);
        Assert.Equal("none", (string?)JsonNode.Parse(h.Calls[^1].Body)!["tool_choice"]);
    }

    [Fact]
    public async Task Gemini_final_round_sends_no_tools()
    {
        var h = new Handler((n, _, _, _) => Sse(n <= ChatClient.MaxToolRounds
            ? GeminiPartsChunk(CallPart("get_time", "c" + n))
            : GeminiObject("Fertig.")));
        var reply = await Client(h).SendAsync(Engine.Gemini, "gemini-3.8-flash", "S", Conversation, null, false, CancellationToken.None,
            tools: new FakeToolbox());
        Assert.Equal("Fertig.", reply.Text);
        Assert.NotNull(JsonNode.Parse(h.Calls[^2].Body)!["tools"]);
        Assert.Null(JsonNode.Parse(h.Calls[^1].Body)!["tools"]);
    }

    [Fact]
    public async Task A_round_without_text_and_without_calls_is_still_an_empty_answer_with_tools()
    {
        var h = new Handler((_, _, _, _) => Sse(GeminiObject(null, finish: "STOP")));
        await Assert.ThrowsAsync<CloudException>(() => Client(h).SendAsync(Engine.Gemini, "gemini-3.8-flash", "S", Conversation, null, false,
            CancellationToken.None, tools: new FakeToolbox()));
    }
}
