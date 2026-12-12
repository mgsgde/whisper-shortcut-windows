using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using WhisperShortcut.Core.Mcp;

namespace WhisperShortcut.Tests.Mcp;

public class McpStdioBridgeTests
{
    private const string NotRunning = "WhisperShortcut läuft nicht. WhisperShortcut öffnen und es noch einmal versuchen.";
    private const string Req1 = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}";

    private static JsonNode Parse(string? s) => JsonNode.Parse(s!)!;

    [Fact]
    public void Reply_200Json_IsForwardedOnOneLine()
    {
        var reply = McpStdioBridge.Reply(Req1, 200, "{\n  \"jsonrpc\": \"2.0\",\n  \"id\": 1,\n  \"result\": {\"t\": \"Gödde/ü\"}\n}");
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"t\":\"Gödde/ü\"}}", reply);
    }

    [Fact]
    public void Reply_202AndEmpty200_AreSilent()
    {
        Assert.Null(McpStdioBridge.Reply(Req1, 202, ""));
        Assert.Null(McpStdioBridge.Reply(Req1, 200, ""));
        Assert.Null(McpStdioBridge.Reply(Req1, 200, null));
    }

    [Fact]
    public void Reply_Unreachable_AnswersWithTheRequestId()
    {
        var e = Parse(McpStdioBridge.Reply(Req1, null, null));
        Assert.Equal("2.0", e["jsonrpc"]!.GetValue<string>());
        Assert.Equal(1, e["id"]!.GetValue<int>());
        Assert.Equal(-32000, e["error"]!["code"]!.GetValue<int>());
        Assert.Equal(NotRunning, e["error"]!["message"]!.GetValue<string>());

        var s = Parse(McpStdioBridge.Reply("{\"jsonrpc\":\"2.0\",\"id\":\"a\",\"method\":\"x\"}", null, null));
        Assert.Equal("a", s["id"]!.GetValue<string>());

        var n = Parse(McpStdioBridge.Reply("{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"x\"}", null, null));
        Assert.Null(n["id"]);
        Assert.True(((JsonObject)n).ContainsKey("id"));
    }

    [Fact]
    public void Reply_NotificationWithoutId_StaysSilent_EvenOnErrors()
    {
        const string note = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        Assert.Null(McpStdioBridge.Reply(note, null, null));
        Assert.Null(McpStdioBridge.Reply(note, 500, "x"));
    }

    [Fact]
    public void Reply_HttpErrors_HaveTheirMessages()
    {
        var unauthorized = Parse(McpStdioBridge.Reply(Req1, 401, "{}"));
        Assert.StartsWith("Der Zugriffsschlüssel von WhisperShortcut hat sich geändert.", unauthorized["error"]!["message"]!.GetValue<string>());
        Assert.Equal(-32000, unauthorized["error"]!["code"]!.GetValue<int>());
        var server = Parse(McpStdioBridge.Reply(Req1, 500, "boom"));
        Assert.Equal("WhisperShortcut hat mit HTTP 500 geantwortet.", server["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public void Reply_UnparseableLine_IsAParseErrorUnlessTheAppAnswered200()
    {
        var unreachable = Parse(McpStdioBridge.Reply("not json", null, null));
        Assert.Null(unreachable["id"]);
        Assert.Equal(-32700, unreachable["error"]!["code"]!.GetValue<int>());
        var badBody = Parse(McpStdioBridge.Reply("not json", 200, "also not json"));
        Assert.Equal(-32000, badBody["error"]!["code"]!.GetValue<int>());
        Assert.Equal("WhisperShortcut hat mit HTTP 200 geantwortet.", badBody["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public void Reply_Batch_ErrorsOnlyForElementsWithAnId()
    {
        var reply = Parse(McpStdioBridge.Reply("[{\"id\":1,\"method\":\"a\"},{\"method\":\"n\"},{\"id\":2,\"method\":\"b\"}]", null, null));
        var array = reply.AsArray();
        Assert.Equal(2, array.Count);
        Assert.Equal(1, array[0]!["id"]!.GetValue<int>());
        Assert.Equal(2, array[1]!["id"]!.GetValue<int>());
        Assert.Null(McpStdioBridge.Reply("[{\"method\":\"n\"}]", null, null));
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, string, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            lock (Bodies) Bodies.Add(body);
            return await respond(request, body);
        }
    }

    private static async Task<(int Code, string[] Lines)> Run(string input, HttpMessageHandler handler)
    {
        var output = new StringWriter { NewLine = "\n" };
        var code = await McpStdioBridge.RunAsync(new StringReader(input), output, new StringWriter(),
            new Uri("http://127.0.0.1:47823/mcp"), "Bearer secret", handler);
        return (code, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task RunAsync_PostsEachLine_AndWritesOneReplyPerRequest()
    {
        var handler = new FakeHandler((req, body) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("http://127.0.0.1:47823/mcp", req.RequestUri!.ToString());
            Assert.Equal("Bearer secret", req.Headers.GetValues("Authorization").Single());
            Assert.Equal("application/json", req.Content!.Headers.ContentType!.MediaType);
            Assert.Contains(req.Headers.Accept, a => a.MediaType == "application/json");
            var node = JsonNode.Parse(body)!;
            if (node["id"] is null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"{{\"jsonrpc\":\"2.0\",\"id\":{node["id"]},\"result\":{{}}}}", Encoding.UTF8, "application/json"),
            });
        });
        var input = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\"}\n\n   \n"
            + "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n"
            + "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n";
        var (code, lines) = await Run(input, handler);
        Assert.Equal(0, code);
        Assert.Equal(3, handler.Bodies.Count); // the blank lines were skipped
        Assert.Equal(2, lines.Length);
        Assert.Equal(new[] { 1, 2 }, lines.Select(l => JsonNode.Parse(l)!["id"]!.GetValue<int>()).OrderBy(i => i));
    }

    [Fact]
    public async Task RunAsync_UnreachableApp_AnswersWithNotRunning()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("refused"));
        var (code, lines) = await Run(Req1 + "\n", handler);
        Assert.Equal(0, code);
        var e = Parse(Assert.Single(lines));
        Assert.Equal(1, e["id"]!.GetValue<int>());
        Assert.Equal(NotRunning, e["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task RunAsync_AgainstTheRealServer_ReturnsServerInfo()
    {
        using var s = new McpStack(McpAccessLevel.Apply);
        using var server = new LoopbackHttpServer(0, req => McpHttpHandler.Handle(req, "r-token", "w-token", s.Dispatcher));
        using var handler = new SocketsHttpHandler { UseProxy = false };
        var output = new StringWriter { NewLine = "\n" };
        var line = "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"clientInfo\":{\"name\":\"t\",\"version\":\"1\"}}}";
        var code = await McpStdioBridge.RunAsync(new StringReader(line + "\n"), output, new StringWriter(),
            new Uri($"http://127.0.0.1:{server.Port}/mcp"), "Bearer w-token", handler);
        Assert.Equal(0, code);
        var reply = Parse(output.ToString().TrimEnd('\n'));
        Assert.Equal(7, reply["id"]!.GetValue<int>());
        Assert.Equal("whisper-shortcut", reply["result"]!["serverInfo"]!["name"]!.GetValue<string>());
    }
}
