using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WhisperShortcut.Core.Mcp;

/// <summary>
/// Stdio to HTTP bridge for clients that can only launch a local process (Claude Desktop). The running tray app keeps
/// serving <c>POST /mcp</c>; Claude starts this same exe with <c>--mcp-stdio</c>. That process reads one JSON-RPC
/// message per stdin line, POSTs it to the URL in the environment and writes the reply to stdout (Mac MCPStdioBridge).
/// stdout carries only JSON-RPC lines: no Log, no Console.WriteLine here. Diagnostics go to stderr.
/// </summary>
public static class McpStdioBridge
{
    public const string Argument = "--mcp-stdio";
    public const string UrlEnv = "WHISPERSHORTCUT_MCP_URL";
    public const string AuthEnv = "WHISPERSHORTCUT_MCP_AUTH";

    // These reach the user through Claude.
    private const string NotRunning = "WhisperShortcut läuft nicht. WhisperShortcut öffnen und es noch einmal versuchen.";
    private const string AccessKeyChanged =
        "Der Zugriffsschlüssel von WhisperShortcut hat sich geändert. In WhisperShortcut unter Einstellungen → Claude & KI-Apps bei Claude Desktop noch einmal „Verbinden“ klicken.";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(300);
    private static readonly JsonSerializerOptions LineOptions = new() { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// One JSON-RPC reply line, or null when the client should hear nothing (notification, HTTP 202, empty HTTP 200).
    /// <paramref name="status"/> null means the app was unreachable.
    /// </summary>
    public static string? Reply(string line, int? status, string? body)
    {
        if (status == 200 && !string.IsNullOrEmpty(body))
        {
            if (CompactJson(body) is { } forwarded) return forwarded;
        }
        else if (status == 202 || (status == 200 && string.IsNullOrEmpty(body)))
        {
            return null;
        }

        var message = status switch
        {
            null => NotRunning,
            401 => AccessKeyChanged,
            _ => $"WhisperShortcut hat mit HTTP {status} geantwortet.",
        };
        // A line that is not JSON is a parse error, unless the app already answered 200 and the failure is the body.
        var shape = ShapeOf(line);
        var code = shape.Unparseable && status != 200 ? -32700 : -32000;
        return ErrorLine(shape, code, message);
    }

    private sealed record Shape(bool Unparseable, bool IsBatch, List<JsonNode?> Ids);

    /// <summary>Object with an id (JSON null included) gives that id; array gives the ids of its elements that have one; else unparseable.</summary>
    private static Shape ShapeOf(string line)
    {
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(line); }
        catch (Exception e) when (e is JsonException or ArgumentException) { return new Shape(true, false, new()); }
        switch (parsed)
        {
            case JsonObject obj:
                return new Shape(false, false, obj.TryGetPropertyValue("id", out var id) ? new() { id } : new());
            case JsonArray array:
                var ids = new List<JsonNode?>();
                foreach (var element in array)
                    if (element is JsonObject o && o.TryGetPropertyValue("id", out var elementId)) ids.Add(elementId);
                return new Shape(false, true, ids);
            default:
                return new Shape(true, false, new());
        }
    }

    private static string? ErrorLine(Shape shape, int code, string message)
    {
        if (shape.Unparseable) return RpcError(null, code, message).ToJsonString(LineOptions);
        if (shape.Ids.Count == 0) return null;
        if (!shape.IsBatch) return RpcError(shape.Ids[0], code, message).ToJsonString(LineOptions);
        var array = new JsonArray();
        foreach (var id in shape.Ids) array.Add(RpcError(id, code, message));
        return array.ToJsonString(LineOptions);
    }

    private static JsonObject RpcError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    private static string? CompactJson(string body)
    {
        try { return JsonNode.Parse(body)?.ToJsonString(LineOptions) ?? "null"; }
        catch (Exception e) when (e is JsonException or ArgumentException) { return null; }
    }

    /// <summary>
    /// Reads <paramref name="input"/> until EOF, forwards each non-blank line concurrently, writes every reply as one
    /// line to <paramref name="output"/>, then returns 0 once all requests are answered.
    /// </summary>
    public static async Task<int> RunAsync(TextReader input, TextWriter output, TextWriter error, Uri url, string auth,
        HttpMessageHandler handler, TimeSpan? timeout = null)
    {
        using var http = new HttpClient(handler, disposeHandler: false) { Timeout = timeout ?? DefaultTimeout };
        var gate = new object();
        var pending = new List<Task>();
        while (input.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            pending.Add(Task.Run(async () =>
            {
                var (status, body) = await PostAsync(http, url, auth, line);
                if (Reply(line, status, body) is not { } reply) return;
                lock (gate)
                {
                    try
                    {
                        output.Write(reply);
                        output.Write('\n');
                        output.Flush();
                    }
                    catch (IOException) { } // Claude closed the pipe; nobody is left to answer.
                }
            }));
        }
        await Task.WhenAll(pending);
        return 0;
    }

    private static async Task<(int? Status, string? Body)> PostAsync(HttpClient http, Uri url, string auth, string line)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(line, Encoding.UTF8, "application/json"),
            };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("Authorization", auth);
            using var response = await http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            return ((int)response.StatusCode, body);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            return (null, null);
        }
    }

    /// <summary>Production entry: URL and bearer come from the environment Claude Desktop passes.</summary>
    public static int Run()
    {
        var urlText = Environment.GetEnvironmentVariable(UrlEnv);
        var auth = Environment.GetEnvironmentVariable(AuthEnv);
        var utf8 = new UTF8Encoding(false);
        using var stderr = new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true, NewLine = "\n" };
        if (string.IsNullOrEmpty(urlText) || string.IsNullOrEmpty(auth) || !Uri.TryCreate(urlText, UriKind.Absolute, out var url))
        {
            stderr.WriteLine($"WhisperShortcut: {Argument} braucht {UrlEnv} und {AuthEnv}.");
            return 1;
        }
        using var stdin = new StreamReader(Console.OpenStandardInput(), utf8);
        using var stdout = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = false, NewLine = "\n" };
        using var handler = new SocketsHttpHandler { UseProxy = false };
        return RunAsync(stdin, stdout, stderr, url, auth, handler).GetAwaiter().GetResult();
    }
}
