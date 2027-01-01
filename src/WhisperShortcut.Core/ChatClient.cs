using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WhisperShortcut.Core;

/// <summary>A finished chat answer: the full text and the web sources it was grounded on (Gemini only).</summary>
public sealed record ChatReply(string Text, IReadOnlyList<ChatSource> Sources);

/// <summary>
/// Streaming chat against Gemini (streamGenerateContent over SSE, with Google Search grounding) and OpenAI
/// (chat completions with <c>stream: true</c>). Keys are read at call time. Transient failures are retried only
/// while nothing has reached the caller yet: once a piece of text was delivered, an error ends the answer.
/// </summary>
public sealed class ChatClient
{
    /// <summary>Extra tries after the first one.</summary>
    public const int MaxRetries = 2;

    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Func<string?> _geminiKey;
    private readonly Func<string?> _openAiKey;
    private readonly HttpClient _http;

    /// <summary>Base of the backoff between retries (1.5 s, doubling; tests set it to zero).</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Safety margin added to a Google RetryInfo delay (2 s; tests set it to zero).</summary>
    public TimeSpan RetryInfoBuffer { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the server may stay silent (before the first byte and between stream lines) before the request
    /// counts as timed out. Search grounding can think for a while before the first token.
    /// </summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Creates a client with key providers (evaluated on every call).</summary>
    public ChatClient(Func<string?> geminiKey, Func<string?> openAiKey, HttpClient? http = null)
    {
        _geminiKey = geminiKey;
        _openAiKey = openAiKey;
        _http = http ?? NetworkPolicy.CreateApiClient();
    }

    /// <summary>Maximum number of tool rounds before the model is forced to answer (Mac maxToolRounds).</summary>
    public const int MaxToolRounds = 16;

    /// <summary>
    /// Sends the conversation and streams the answer. <paramref name="onDelta"/> gets each text piece as it arrives
    /// (on the HTTP thread). <paramref name="webSearch"/> turns on Google Search grounding (Gemini only).
    /// With <paramref name="tools"/> the model may call functions: every call is run through the toolbox and the answers go back
    /// in the next request, up to <see cref="MaxToolRounds"/> times; <paramref name="onToolRound"/> gets the model turn and the
    /// tool turn after every completed round, and after a cancelled one in which at least one call had already run. The returned text is the text of the last round only; the sources are those of all rounds.
    /// Throws <see cref="CloudException"/> for key, HTTP, network and empty-answer problems,
    /// <see cref="OperationCanceledException"/> on cancel, and <see cref="ArgumentException"/> for <see cref="Engine.Local"/>.
    /// </summary>
    public async Task<ChatReply> SendAsync(Engine engine, string model, string systemPrompt,
        IReadOnlyList<ChatMessage> messages, Action<string>? onDelta, bool webSearch, CancellationToken ct, string? thinkingLevel = null,
        IChatToolbox? tools = null, Action<ChatMessage, ChatMessage>? onToolRound = null)
    {
        if (engine == Engine.Local)
            throw new ArgumentException("Der Offline-Motor wird von der App selbst bedient.", nameof(engine));
        var gemini = engine == Engine.Gemini;
        var api = gemini ? CloudApi.Gemini : CloudApi.OpenAi;
        var key = (gemini ? _geminiKey() : _openAiKey())?.Trim();
        if (string.IsNullOrEmpty(key)) throw api.NoKey(KeyHint.Settings);

        var declarations = tools is { Declarations.Count: > 0 } ? tools.Declarations : null;
        var maxRound = declarations == null ? 0 : MaxToolRounds;
        var working = new List<ChatMessage>(messages);
        var allSources = new List<ChatSource>();

        for (var round = 0; ; round++)
        {
            var finalRound = round == maxRound;
            var delivered = false;
            void Deliver(string piece)
            {
                if (piece.Length == 0) return;
                delivered = true;
                onDelta?.Invoke(piece);
            }

            // Gemini gets no tools at all on the final round; OpenAI keeps them and sets tool_choice "none".
            var roundTools = declarations != null && !(gemini && finalRound) ? declarations : null;
            var body = gemini
                ? BuildGeminiBody(model, systemPrompt, working, webSearch, thinkingLevel, roundTools)
                : BuildOpenAiBody(model, systemPrompt, working, thinkingLevel, roundTools, finalRound && declarations != null);

            // Once a piece of text reached the caller a retry would repeat it: the error ends the answer.
            var policy = new RetryPolicy(MaxRetries + 1, MaxRetries + 1, RetryDelay, gemini ? RetryInfoBuffer : TimeSpan.Zero);
            var expectCalls = declarations != null;
            var result = await HttpRetry.RunAsync(_ => gemini
                    ? StreamGeminiAsync(model, key, body, Deliver, expectCalls, ct)
                    : StreamOpenAiAsync(model, key, body, Deliver, expectCalls, ct),
                policy, $"Chat {api.Name} {model}", ct, mayRetry: () => !delivered).ConfigureAwait(false);

            foreach (var source in result.Sources)
                if (!allSources.Any(x => x.Url == source.Url)) allSources.Add(source);

            if (result.Calls.Count == 0 || tools == null || finalRound)
                return new ChatReply(result.Text, allSources);

            Log.Info($"Chat tools: round {round}, calls {string.Join(",", result.Calls.Select(c => c.Name))}");
            var results = new List<ChatToolResult>();
            var modelTurn = new ChatMessage(ChatRole.Model, result.Text.Trim(), DateTimeOffset.Now, Sources: null, Model: null,
                ToolCalls: result.Calls, GeminiParts: result.GeminiParts);
            try
            {
                foreach (var call in result.Calls)
                    results.Add(await RunToolAsync(tools, declarations!, call, ct).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (results.Count > 0)
            {
                // Stopped between two calls: what already ran (a changed setting) has to stay in the chat, or the next turn does
                // not know about it (Mac commitPartialOrRemove). OpenAI wants a result for every call, so the rest get one too.
                results.AddRange(result.Calls.Skip(results.Count).Select(c => new ChatToolResult(c.Id, c.Name,
                    new JsonObject { ["error"] = "Not run: the user stopped the answer." }.ToJsonString(Compact),
                    ChatToolOutcome.Denied, "nicht ausgeführt, Antwort abgebrochen")));
                onToolRound?.Invoke(modelTurn, new ChatMessage(ChatRole.Tool, "", DateTimeOffset.Now, ToolResults: results));
                throw;
            }

            var toolTurn = new ChatMessage(ChatRole.Tool, "", DateTimeOffset.Now, ToolResults: results);
            onToolRound?.Invoke(modelTurn, toolTurn);
            working.Add(modelTurn);
            working.Add(toolTurn);
        }
    }

    private static async Task<ChatToolResult> RunToolAsync(IChatToolbox tools, IReadOnlyList<ChatToolDeclaration> declarations,
        ChatToolCall call, CancellationToken ct)
    {
        if (!declarations.Any(d => d.Name == call.Name))
            return new ChatToolResult(call.Id, call.Name,
                new JsonObject { ["error"] = $"The tool {call.Name} is not available in this conversation." }.ToJsonString(Compact),
                ChatToolOutcome.Failed);
        try
        {
            return await tools.RunAsync(call, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error($"Chat tool {call.Name} failed", ex);
            return new ChatToolResult(call.Id, call.Name,
                new JsonObject { ["error"] = $"Tool failed: {ex.Message}" }.ToJsonString(Compact), ChatToolOutcome.Failed);
        }
    }

    /// <summary>One streamed round: its text, sources, the function calls and (Gemini) the model turn's parts.</summary>
    private sealed record RoundResult(string Text, IReadOnlyList<ChatSource> Sources, IReadOnlyList<ChatToolCall> Calls, string? GeminiParts);

    // ---- request bodies ----

    internal static string BuildGeminiBody(string model, string systemPrompt, IReadOnlyList<ChatMessage> messages, bool webSearch,
        string? thinkingLevel = null, IReadOnlyList<ChatToolDeclaration>? tools = null)
    {
        var contents = new JsonArray();
        List<string?>? pendingCallIds = null; // ids of the function calls of the model turn just before
        var skipTool = false;                 // the model turn before came from OpenAI: its tool turn is not sent
        foreach (var m in messages)
        {
            if (m.Role == ChatRole.Tool)
            {
                if (skipTool || pendingCallIds == null || m.ToolResults is not { Count: > 0 }) { skipTool = false; pendingCallIds = null; continue; }
                var responses = new JsonArray();
                for (var i = 0; i < m.ToolResults.Count; i++)
                {
                    var r = m.ToolResults[i];
                    var fr = new JsonObject { ["name"] = r.Name, ["response"] = ToResponseObject(r.Content) };
                    if (i < pendingCallIds.Count && pendingCallIds[i] is { } id) fr["id"] = id;
                    responses.Add(new JsonObject { ["functionResponse"] = fr });
                }
                contents.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
                pendingCallIds = null;
                continue;
            }
            pendingCallIds = null;
            skipTool = false;
            if (m.Role == ChatRole.Model && !string.IsNullOrEmpty(m.GeminiParts) && ParseParts(m.GeminiParts) is { } echo)
            {
                pendingCallIds = echo.OfType<JsonObject>().Where(IsFunctionCallPart).Select(CallIdOf).ToList();
                contents.Add(new JsonObject { ["role"] = "model", ["parts"] = echo });
                continue;
            }
            if (m.Role == ChatRole.Model && m.ToolCalls is { Count: > 0 }) skipTool = true; // OpenAI turn: only its text goes out
            var hasFiles = m.Attachments is { Count: > 0 };
            if (string.IsNullOrWhiteSpace(m.Text) && !hasFiles) continue; // Gemini rejects empty parts
            var parts = new JsonArray();
            // Every turn's attachments go out again on every request (like the Mac).
            if (hasFiles)
                foreach (var a in m.Attachments!)
                    parts.Add(new JsonObject
                    {
                        ["inline_data"] = new JsonObject { ["mime_type"] = a.MimeType, ["data"] = a.DataBase64 },
                    });
            if (!string.IsNullOrWhiteSpace(m.Text)) parts.Add(new JsonObject { ["text"] = m.Text });
            contents.Add(new JsonObject { ["role"] = m.Role == ChatRole.User ? "user" : "model", ["parts"] = parts });
        }
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray(new JsonObject { ["text"] = systemPrompt }),
            },
            ["contents"] = contents,
        };
        // "low", not "minimal", where the model rejects "minimal" (see ChatThinking).
        if (ChatThinking.GeminiConfig(model, thinkingLevel) is { } thinking)
            body["generationConfig"] = new JsonObject { ["thinkingConfig"] = thinking };
        var toolList = new JsonArray();
        if (webSearch) toolList.Add(new JsonObject { ["google_search"] = new JsonObject() });
        if (tools is { Count: > 0 })
        {
            var declarations = new JsonArray();
            foreach (var t in tools)
                declarations.Add(new JsonObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["parameters"] = t.Parameters.DeepClone(),
                });
            toolList.Add(new JsonObject { ["function_declarations"] = declarations });
            // Gemini 3 rejects built-in tools combined with function declarations without this.
            body["tool_config"] = new JsonObject { ["include_server_side_tool_invocations"] = true };
        }
        if (toolList.Count > 0) body["tools"] = toolList;
        return body.ToJsonString(Compact);
    }

    internal static string BuildOpenAiBody(string model, string systemPrompt, IReadOnlyList<ChatMessage> messages,
        string? thinkingLevel = null, IReadOnlyList<ChatToolDeclaration>? tools = null, bool finalRound = false)
    {
        var list = new JsonArray();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            list.Add(new JsonObject { ["role"] = "system", ["content"] = systemPrompt });
        foreach (var m in messages)
        {
            if (m.Role == ChatRole.Tool)
            {
                foreach (var r in m.ToolResults ?? Array.Empty<ChatToolResult>())
                    list.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = r.CallId, ["content"] = r.Content });
                continue;
            }
            if (m.Role == ChatRole.Model && m.ToolCalls is { Count: > 0 })
            {
                var calls = new JsonArray();
                foreach (var c in m.ToolCalls)
                    calls.Add(new JsonObject
                    {
                        ["id"] = c.Id,
                        ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments },
                    });
                list.Add(new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = string.IsNullOrWhiteSpace(m.Text) ? null : m.Text,
                    ["tool_calls"] = calls,
                });
                continue;
            }
            var hasFiles = m.Role == ChatRole.User && m.Attachments is { Count: > 0 };
            if (string.IsNullOrWhiteSpace(m.Text) && !hasFiles) continue;
            JsonNode content = m.Text;
            if (hasFiles)
            {
                var parts = new JsonArray();
                if (!string.IsNullOrWhiteSpace(m.Text)) parts.Add(new JsonObject { ["type"] = "text", ["text"] = m.Text });
                foreach (var a in m.Attachments!) parts.Add(OpenAiAttachmentPart(a));
                content = parts;
            }
            list.Add(new JsonObject { ["role"] = m.Role == ChatRole.User ? "user" : "assistant", ["content"] = content });
        }
        var body = new JsonObject { ["model"] = model, ["stream"] = true, ["messages"] = list };
        if (ChatThinking.OpenAiEffort(model, thinkingLevel) is { } effort) body["reasoning_effort"] = effort;
        if (tools is { Count: > 0 })
        {
            var declarations = new JsonArray();
            foreach (var t in tools)
                declarations.Add(new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = t.Name,
                        ["description"] = t.Description,
                        ["parameters"] = t.Parameters.DeepClone(),
                    },
                });
            body["tools"] = declarations;
            if (finalRound) body["tool_choice"] = "none";
        }
        return body.ToJsonString(Compact);
    }

    // The tool result as the object Gemini wants in functionResponse.response.
    private static JsonNode ToResponseObject(string content)
    {
        try
        {
            if (JsonNode.Parse(content) is JsonObject obj) return obj;
        }
        catch (JsonException) { }
        return new JsonObject { ["result"] = content };
    }

    private static JsonArray? ParseParts(string json)
    {
        try { return JsonNode.Parse(json) as JsonArray; }
        catch (JsonException) { return null; }
    }

    private static bool IsFunctionCallPart(JsonObject part) => part.ContainsKey("functionCall") || part.ContainsKey("function_call");

    // functionCall.id or part.id, null when the call carries none (generated ids are never sent back).
    private static string? CallIdOf(JsonObject part)
    {
        var call = (part["functionCall"] ?? part["function_call"]) as JsonObject;
        if (call?["id"] is JsonValue v && v.TryGetValue<string>(out var id) && id.Length > 0) return id;
        if (part["id"] is JsonValue pv && pv.TryGetValue<string>(out var pid) && pid.Length > 0) return pid;
        return null;
    }

    private static JsonObject OpenAiAttachmentPart(ChatAttachment a)
    {
        if (ChatAttachments.IsImage(a))
            return new JsonObject
            {
                ["type"] = "image_url",
                ["image_url"] = new JsonObject { ["url"] = $"data:{a.MimeType};base64,{a.DataBase64}" },
            };
        if (a.MimeType == "application/pdf")
            return new JsonObject
            {
                ["type"] = "file",
                ["file"] = new JsonObject
                {
                    ["filename"] = a.FileName,
                    ["file_data"] = $"data:application/pdf;base64,{a.DataBase64}",
                },
            };
        return new JsonObject
        {
            ["type"] = "text",
            ["text"] = $"Datei „{a.FileName}“:\n{ChatAttachments.DecodeText(a)}",
        };
    }

    // ---- Gemini ----

    private async Task<RoundResult> StreamGeminiAsync(string model, string key, string body, Action<string> deliver, bool expectCalls, CancellationToken ct)
    {
        using var watchdog = new IdleWatchdog(ct, IdleTimeout);
        return await CloudHttp.SendAsync(_http, CloudApi.Gemini, $"{CloudApi.Gemini.ApiBase}{model}:streamGenerateContent?alt=sse", key,
            new StringContent(body, Encoding.UTF8, "application/json"), $"Chat Gemini {model}", watchdog.Token, ct,
            async response =>
            {
                var reply = new StringBuilder();
                var sources = new List<ChatSource>();
                var turn = expectCalls ? new GeminiTurn() : null;
                using var stream = await response.Content.ReadAsStreamAsync(watchdog.Token).ConfigureAwait(false);
                // Chat re-arms on every line, comments and keep-alives included: any sign of life counts.
                await foreach (var json in Sse.DataPayloads(stream, watchdog.Token, () => watchdog.Rearm(IdleTimeout)).ConfigureAwait(false))
                {
                    if (json == "[DONE]") continue;
                    var piece = ParseGeminiChunk(json, sources, turn);
                    if (piece.Length == 0) continue;
                    reply.Append(piece);
                    deliver(piece);
                }
                var calls = turn?.Calls ?? Array.Empty<ChatToolCall>();
                if (reply.Length == 0 && calls.Count == 0)
                {
                    Log.Error($"Chat Gemini {model}: 2xx without any text");
                    throw new CloudException(CloudErrorKind.Server, "Gemini hat keine Antwort geliefert. Bitte noch einmal versuchen.");
                }
                Log.Info($"Chat Gemini {model}: {reply.Length} chars, {sources.Count} sources, {calls.Count} calls");
                return new RoundResult(reply.ToString(), sources, calls, calls.Count > 0 ? turn!.PartsJson() : null);
            }, HttpCompletionOption.ResponseHeadersRead, "stalled").ConfigureAwait(false);
    }

    /// <summary>
    /// One SSE object: the visible text (thought parts skipped; "" when none). New grounding sources are added to
    /// <paramref name="sources"/>, de-duplicated by URL. A top-level error or a blocked prompt throws.
    /// Unparseable JSON counts as an empty chunk. When <paramref name="turn"/> is given, the parts of the chunk are collected there too.
    /// </summary>
    internal static string ParseGeminiChunk(string json, List<ChatSource> sources, GeminiTurn? turn = null)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return ""; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return "";

            if (CloudApi.Gemini.StreamError(root, json, "Chat Gemini", "die Anfrage") is { } streamError) throw streamError;

            if (!root.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array
                || candidates.GetArrayLength() == 0 || candidates[0].ValueKind != JsonValueKind.Object) return "";
            var candidate = candidates[0];

            if (candidate.TryGetProperty("groundingMetadata", out var grounding) && grounding.ValueKind == JsonValueKind.Object
                && grounding.TryGetProperty("groundingChunks", out var chunks) && chunks.ValueKind == JsonValueKind.Array)
            {
                foreach (var chunk in chunks.EnumerateArray())
                {
                    if (chunk.ValueKind != JsonValueKind.Object || !chunk.TryGetProperty("web", out var web)
                        || web.ValueKind != JsonValueKind.Object) continue;
                    var uri = web.TryGetProperty("uri", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                    if (string.IsNullOrWhiteSpace(uri) || sources.Any(s => s.Url == uri)) continue;
                    var title = web.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                    sources.Add(new ChatSource(string.IsNullOrWhiteSpace(title) ? uri : title, uri));
                }
            }

            var sb = new StringBuilder();
            if (candidate.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object
                && content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
            {
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.ValueKind != JsonValueKind.Object) continue;
                    if (part.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True) continue;
                    turn?.Add(part);
                    if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                        sb.Append(text.GetString());
                }
            }
            return sb.ToString();
        }
    }

    // ---- OpenAI ----

    private async Task<RoundResult> StreamOpenAiAsync(string model, string key, string body, Action<string> deliver, bool expectCalls, CancellationToken ct)
    {
        using var watchdog = new IdleWatchdog(ct, IdleTimeout);
        return await CloudHttp.SendAsync(_http, CloudApi.OpenAi, CloudApi.OpenAi.ApiBase + "chat/completions", key,
            new StringContent(body, Encoding.UTF8, "application/json"), $"Chat OpenAI {model}", watchdog.Token, ct,
            async response =>
            {
                var reply = new StringBuilder();
                var openAiCalls = expectCalls ? new OpenAiCalls() : null;
                using var stream = await response.Content.ReadAsStreamAsync(watchdog.Token).ConfigureAwait(false);
                await foreach (var json in Sse.DataPayloads(stream, watchdog.Token, () => watchdog.Rearm(IdleTimeout)).ConfigureAwait(false))
                {
                    if (json == "[DONE]") break; // OpenAI ends the stream here
                    var piece = ParseOpenAiChunk(json, openAiCalls);
                    if (piece.Length == 0) continue;
                    reply.Append(piece);
                    deliver(piece);
                }
                var calls = openAiCalls?.Calls ?? Array.Empty<ChatToolCall>();
                if (reply.Length == 0 && calls.Count == 0)
                {
                    Log.Error($"Chat OpenAI {model}: 2xx without any text");
                    throw new CloudException("OpenAI", CloudErrorKind.Server, "OpenAI hat keine Antwort geliefert. Bitte noch einmal versuchen.");
                }
                Log.Info($"Chat OpenAI {model}: {reply.Length} chars, {calls.Count} calls");
                return new RoundResult(reply.ToString(), Array.Empty<ChatSource>(), calls, null);
            }, HttpCompletionOption.ResponseHeadersRead, "stalled").ConfigureAwait(false);
    }

    /// <summary>
    /// One OpenAI SSE object: choices[0].delta.content ("" when none). A top-level error object throws.
    /// Streamed <c>delta.tool_calls</c> are accumulated in <paramref name="calls"/> when given.
    /// </summary>
    internal static string ParseOpenAiChunk(string json, OpenAiCalls? calls = null)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return ""; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return "";
            if (CloudApi.OpenAi.StreamError(root, json, "Chat OpenAI", "") is { } streamError) throw streamError;
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array
                && choices.GetArrayLength() > 0 && choices[0].ValueKind == JsonValueKind.Object
                && choices[0].TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
            {
                if (calls != null && delta.TryGetProperty("tool_calls", out var toolCalls)) calls.Add(toolCalls);
                if (delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                    return content.GetString() ?? "";
            }
            return "";
        }
    }
}

/// <summary>The parts of one Gemini model turn, collected while it streams so they can be echoed back (see GeminiModelTurnAccumulator on the Mac).</summary>
internal sealed class GeminiTurn
{
    private readonly List<JsonObject> _parts = new();

    /// <summary>Adds one streamed part: thought parts must be filtered by the caller; plain text merges, calls with a known id replace.</summary>
    public void Add(JsonElement part)
    {
        if (JsonNode.Parse(part.GetRawText()) is not JsonObject node) return;
        if (IsFunctionCall(node))
        {
            var id = IdOf(node);
            var existing = id == null ? -1 : _parts.FindIndex(p => IsFunctionCall(p) && IdOf(p) == id);
            if (existing >= 0) _parts[existing] = node; else _parts.Add(node);
            return;
        }
        if (node.Count == 1 && node["text"] is JsonValue tv && tv.TryGetValue<string>(out var text))
        {
            if (text.Length == 0) return;
            if (_parts.Count > 0 && IsPlainText(_parts[^1]))
                _parts[^1] = new JsonObject { ["text"] = (string)_parts[^1]["text"]! + text };
            else
                _parts.Add(node);
            return;
        }
        _parts.Add(node);
    }

    /// <summary>The function calls in order; a call without an id gets "call_&lt;n&gt;".</summary>
    public IReadOnlyList<ChatToolCall> Calls
    {
        get
        {
            var list = new List<ChatToolCall>();
            foreach (var part in _parts.Where(IsFunctionCall))
            {
                var call = (part["functionCall"] ?? part["function_call"]) as JsonObject;
                var name = call?["name"] is JsonValue nv && nv.TryGetValue<string>(out var n) ? n : "";
                if (name.Length == 0) continue;
                var args = call?["args"] is JsonObject a ? a.ToJsonString() : "{}";
                list.Add(new ChatToolCall(IdOf(part) ?? $"call_{list.Count}", name, args));
            }
            return list;
        }
    }

    /// <summary>The collected parts as JSON array text.</summary>
    public string PartsJson() => new JsonArray(_parts.Select(p => p.DeepClone()).ToArray()).ToJsonString(new JsonSerializerOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    private static bool IsFunctionCall(JsonObject part) => part.ContainsKey("functionCall") || part.ContainsKey("function_call");

    private static bool IsPlainText(JsonObject part) => part.Count == 1 && part["text"] is JsonValue v && v.TryGetValue<string>(out _);

    private static string? IdOf(JsonObject part)
    {
        var call = (part["functionCall"] ?? part["function_call"]) as JsonObject;
        if (call?["id"] is JsonValue v && v.TryGetValue<string>(out var id) && id.Length > 0) return id;
        if (part["id"] is JsonValue pv && pv.TryGetValue<string>(out var pid) && pid.Length > 0) return pid;
        return null;
    }
}

/// <summary>Accumulates the streamed <c>tool_calls</c> deltas of one OpenAI round by their index.</summary>
internal sealed class OpenAiCalls
{
    private readonly SortedDictionary<int, (string Id, string Name, StringBuilder Args)> _byIndex = new();

    /// <summary>Adds the <c>delta.tool_calls</c> array of one chunk: id and name (first non-empty wins), arguments appended.</summary>
    public void Add(JsonElement toolCalls)
    {
        if (toolCalls.ValueKind != JsonValueKind.Array) return;
        foreach (var tc in toolCalls.EnumerateArray())
        {
            if (tc.ValueKind != JsonValueKind.Object) continue;
            var index = tc.TryGetProperty("index", out var ix) && ix.ValueKind == JsonValueKind.Number ? ix.GetInt32() : 0;
            if (!_byIndex.TryGetValue(index, out var entry)) entry = ("", "", new StringBuilder());
            if (tc.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && entry.Id.Length == 0)
                entry.Id = id.GetString() ?? "";
            if (tc.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.Object)
            {
                if (fn.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String && entry.Name.Length == 0)
                    entry.Name = nm.GetString() ?? "";
                if (fn.TryGetProperty("arguments", out var ar) && ar.ValueKind == JsonValueKind.String)
                    entry.Args.Append(ar.GetString());
            }
            _byIndex[index] = entry;
        }
    }

    /// <summary>The calls in index order; calls without a name are dropped.</summary>
    public IReadOnlyList<ChatToolCall> Calls => _byIndex
        .Where(e => e.Value.Name.Length > 0)
        .Select(e => new ChatToolCall(e.Value.Id.Length > 0 ? e.Value.Id : $"call_{e.Key}", e.Value.Name,
            e.Value.Args.Length > 0 ? e.Value.Args.ToString() : "{}"))
        .ToList();
}
