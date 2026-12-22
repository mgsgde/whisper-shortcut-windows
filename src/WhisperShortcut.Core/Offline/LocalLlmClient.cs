using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WhisperShortcut.Core;

/// <summary>Builds the Dictate Prompt texts; shared by the Gemini and the local path so both say the same.</summary>
public static class DictatePromptText
{
    /// <summary>The custom system prompt (trimmed) or the default, plus the output rule.</summary>
    public static string SystemPrompt(string? customSystemPrompt)
    {
        var trimmed = customSystemPrompt?.Trim();
        return (string.IsNullOrEmpty(trimmed) ? Prompts.DefaultPromptModeSystemPrompt : trimmed)
            + Prompts.PromptModeOutputRule;
    }

    /// <summary>
    /// System prompt for a Dictate Prompt request: the user's editing prompt (or the default), plus the template for
    /// new texts when one is set. Null = plain default (callers then pass "" / null).
    /// </summary>
    public static string? BuildSystemPrompt(string? customEditPrompt, string? template)
    {
        var custom = customEditPrompt?.Trim();
        var hasCustom = !string.IsNullOrEmpty(custom);
        if (string.IsNullOrWhiteSpace(template)) return hasCustom ? custom : null;
        return (hasCustom ? custom! : Prompts.DefaultPromptModeSystemPrompt)
            + "\n\nTemplate for new texts — applies ONLY when the request is marked NO SELECTED TEXT, never when editing a selection. "
            + "Write the finished text in the language of the voice instruction and follow this template from the user exactly "
            + "(structure, sections, wording). Fill in only what was spoken; keep every [placeholder] the speaker did not fill:\n\n"
            + template.Trim();
    }

    /// <summary>
    /// Whether a Dictate Prompt recording goes to the text engine as a transcript instead of as audio. Only Gemini
    /// takes the WAV inline, and only up to <paramref name="inlineLimitSeconds"/> (the recording limit of Dictate
    /// Prompt); a longer take (a template recording replayed without its template) is transcribed in chunks first.
    /// </summary>
    public static bool UsesTranscript(Engine textEngine, double seconds, double inlineLimitSeconds) =>
        textEngine != Engine.Gemini || seconds > inlineLimitSeconds;

    /// <summary>The compose marker when nothing is selected, otherwise the selection under its header.</summary>
    public static string SelectionBlock(string? selection) =>
        string.IsNullOrEmpty(selection)
            ? Prompts.DictatePromptComposeMarker
            : $"{Prompts.ClipboardSelectionHeader}\n\n{selection}";

    /// <summary>User turn for a text-only model: selection block, then the transcribed instruction (Mac SpeechService).</summary>
    public static string LocalUserTurn(string? selection, string instruction) =>
        SelectionBlock(selection) + "\n\n" + Prompts.VoiceInstructionLabel + "\n" + instruction;
}

/// <summary>Talks to llama-server's OpenAI-compatible chat endpoint.</summary>
public sealed class LocalLlmClient
{
    private static readonly Regex Think = new(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>
    /// Output-token limit of a dictation-template turn. WHY: a several-minute dictation comes back about as long as
    /// it went in (roughly 5-6k tokens for ten minutes of speech), so the 4096 default would cut it off; the
    /// server runs with <see cref="LocalLlm.ContextTokens"/> (<c>-c</c>), which holds this plus the transcript.
    /// </summary>
    public const int TemplateMaxTokens = 8192;

    /// <summary>
    /// Total cap and first-token limit of a local meeting summary. A long transcript on CPU can take several minutes
    /// before the first token and several more to write the summary.
    /// </summary>
    public static readonly TimeSpan SummaryDeadline = TimeSpan.FromMinutes(10);

    private readonly HttpClient _http;

    /// <summary>
    /// Total cap for one completion, the last-resort limit if the model keeps producing forever. The reply is streamed
    /// and normally ends by <see cref="IdleTimeout"/> or the model finishing long before this. WHY generous: CPU speed
    /// varies a lot, and a fixed 90 s total cut off a slow but working model (Windows bug report 2026-12-16).
    /// The caller still uses <c>HttpClient.Timeout = Timeout.InfiniteTimeSpan</c> and cancels through the token.
    /// Tests set this to a few hundred milliseconds. A local meeting summary passes <see cref="SummaryDeadline"/> instead.
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Limit until the first content token arrives (response headers plus prompt processing). WHY: llama-server sends
    /// nothing while it digests a long prompt, and on a slow CPU that takes minutes; a long dictated instruction or a
    /// template must not be mistaken for a hang. Measured (2026-12-22, mini PC, CPU): 78 s with Qwen3 4B for a
    /// two-minute instruction; Qwen3.5 9B is about twice as large, which left no room under the first limit of 3 min.
    /// A server that died is noticed at once through the lost connection. An explicit <c>deadline</c> passed to
    /// <see cref="CompleteAsync"/> replaces this limit, so a summary keeps its old behaviour.
    /// </summary>
    public TimeSpan FirstTokenTimeout { get; set; } = TimeSpan.FromMinutes(6);

    /// <summary>
    /// Limit between two received data events once the first content token has arrived. WHY: a model that writes slowly
    /// but steadily is working and must not be cut off by a total limit; only a model that stops producing is a failure.
    /// </summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Creates the client.</summary>
    public LocalLlmClient(HttpClient http) => _http = http;

    /// <summary>
    /// Runs one streamed chat completion (greedy, thinking off) and returns the trimmed answer. An answer that hits
    /// <paramref name="maxTokens"/> throws instead of being returned cut off. <paramref name="deadline"/> replaces the
    /// total cap (<see cref="RequestTimeout"/>) and the first-token limit (<see cref="FirstTokenTimeout"/>).
    /// </summary>
    public async Task<string> CompleteAsync(Uri baseUrl, string system, string user, CancellationToken ct, int maxTokens = 4096, TimeSpan? deadline = null)
    {
        var body = new JsonObject
        {
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user }),
            // Greedy like the Mac's Offline Mode: the same input should give the same output.
            ["temperature"] = 0,
            ["max_tokens"] = maxTokens,
            ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false },
            ["stream"] = true,
        };
        if (!baseUrl.IsLoopback)
            throw Failure(null);

        var firstTokenLimit = deadline ?? FirstTokenTimeout;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var sb = new System.Text.StringBuilder();
        var contentSeen = false;
        long firstTokenMs = 0;
        string? finishReason = null;
        var finished = false;

        using var total = CancellationTokenSource.CreateLinkedTokenSource(ct);
        total.CancelAfter(deadline ?? RequestTimeout);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
        idle.CancelAfter(firstTokenLimit);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUrl, "v1/chat/completions"))
            {
                Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
            };
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var errorText = await resp.Content.ReadAsStringAsync(idle.Token).ConfigureAwait(false);
                // Status and length only: the body can echo the patient text.
                Log.Error($"local LLM HTTP {(int)resp.StatusCode}, {errorText.Length} chars");
                throw Failure(null);
            }

            using var stream = await resp.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            try
            {
                while (!finished)
                {
                    var line = await reader.ReadLineAsync(idle.Token).ConfigureAwait(false);
                    if (line == null) break;
                    if (line.Length == 0 || line[0] == ':') continue;
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    // Only data counts as life: llama-server sends a ":" ping every 30 s even when the model is stuck.
                    if (contentSeen) idle.CancelAfter(IdleTimeout);
                    var data = line.AsSpan(5).Trim();
                    if (data.SequenceEqual("[DONE]")) break;

                    var node = JsonNode.Parse(data.ToString());
                    if (node?["error"] != null)
                    {
                        Log.Error("local LLM stream error");
                        throw Failure(null);
                    }
                    // A usage chunk carries an empty choices array.
                    var choice = node?["choices"] is JsonArray { Count: > 0 } choices ? choices[0] : null;
                    var piece = choice?["delta"]?["content"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(piece))
                    {
                        if (!contentSeen)
                        {
                            contentSeen = true;
                            firstTokenMs = watch.ElapsedMilliseconds;
                            idle.CancelAfter(IdleTimeout);
                        }
                        sb.Append(piece);
                    }
                    var fr = choice?["finish_reason"];
                    if (fr != null && fr.GetValueKind() != System.Text.Json.JsonValueKind.Null)
                    {
                        // The answer is complete. Waiting for [DONE] could lose it to the idle limit.
                        finishReason = fr.GetValue<string>();
                        finished = true;
                    }
                }
            }
            catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or InvalidOperationException)
            {
                Log.Error($"local LLM response unreadable ({sb.Length} chars so far)", ex);
                throw Failure(ex);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (total.IsCancellationRequested)
                Log.Error("local LLM deadline exceeded");
            else if (contentSeen)
                Log.Error($"local LLM stalled: no token for {(int)IdleTimeout.TotalSeconds} s");
            else
                Log.Error($"local LLM: no first token after {(int)firstTokenLimit.TotalSeconds} s");
            throw new LocalLlmException("Das lokale Sprachmodell hat nicht geantwortet. Details im Protokoll.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            Log.Error("local LLM request failed", ex);
            throw Failure(ex);
        }

        if (finishReason == null)
        {
            Log.Error("local LLM stream ended without finish_reason");
            throw Failure(null);
        }
        if (finishReason == "length")
        {
            // A cut-off answer would replace the user's whole selection with half a text.
            Log.Error("local LLM answer cut off at max_tokens");
            throw new LocalLlmException("Der Text ist für das Offline-Modell zu lang. Bitte kürzer diktieren oder einen kürzeren Abschnitt markieren.");
        }
        var reply = Think.Replace(sb.ToString(), "");
        // Qwen writes Cyrillic look-alikes inside German words. Fold them before the paste.
        // A word that is only Cyrillic is left alone (Mac #508).
        var homoglyphs = TextCleanup.FoldCyrillicHomoglyphs(reply);
        if (homoglyphs.Folded > 0)
            Log.Info($"PROMPT-MODE-LOCAL: Folded {homoglyphs.Folded} Cyrillic look-alike letter(s)");
        var answer = homoglyphs.Text.Trim();
        Log.Info($"local LLM: {answer.Length} chars, first token after {firstTokenMs} ms, total {watch.ElapsedMilliseconds} ms");
        return answer;
    }

    private static LocalLlmException Failure(Exception? inner) =>
        new("Das lokale Sprachmodell hat nicht geantwortet. Details im Protokoll.", inner);
}
