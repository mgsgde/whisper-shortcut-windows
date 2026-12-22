using System.Text.Json.Nodes;
using WhisperShortcut.Core.Mcp;

namespace WhisperShortcut.Tests.Mcp;

public class McpClientSetupTests
{
    private const string Url = "http://127.0.0.1:47823/mcp";
    private const string Exe = @"C:\Apps\WhisperShortcut\WhisperShortcut.exe";

    [Fact]
    public void MergeClaudeDesktop_KeepsOtherServersAndKeys_AndAddsOurs()
    {
        var existing = "{\"globalShortcut\":\"Ctrl+Space\",\"mcpServers\":{\"other\":{\"command\":\"x\"}},\"theme\":\"dark\"}";
        var merged = JsonNode.Parse(McpClientSetup.MergeClaudeDesktop(existing, Url, "tok", Exe))!;
        Assert.Equal("Ctrl+Space", merged["globalShortcut"]!.GetValue<string>());
        Assert.Equal("dark", merged["theme"]!.GetValue<string>());
        Assert.Equal("x", merged["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        var ours = merged["mcpServers"]![McpClientSetup.ServerName]!;
        Assert.Equal(Exe, ours["command"]!.GetValue<string>());
        Assert.Equal(new[] { "--mcp-stdio" }, ours["args"]!.AsArray().Select(a => a!.GetValue<string>()));
        Assert.Equal(new[] { "WHISPERSHORTCUT_MCP_URL", "WHISPERSHORTCUT_MCP_AUTH" }, ((JsonObject)ours["env"]!).Select(p => p.Key));
        Assert.Equal(Url, ours["env"]!["WHISPERSHORTCUT_MCP_URL"]!.GetValue<string>());
        Assert.Equal("Bearer tok", ours["env"]!["WHISPERSHORTCUT_MCP_AUTH"]!.GetValue<string>());
        Assert.Equal(new[] { "globalShortcut", "mcpServers", "theme" }, ((JsonObject)merged).Select(p => p.Key));
    }

    [Fact]
    public void MergeClaudeDesktop_ReplacesOlderEntry_KeepingPosition()
    {
        var existing = "{\"mcpServers\":{\"a\":{},\"whisper-shortcut\":{\"command\":\"old\"},\"b\":{}}}";
        var merged = (JsonObject)JsonNode.Parse(McpClientSetup.MergeClaudeDesktop(existing, Url, "tok", Exe))!;
        var servers = (JsonObject)merged["mcpServers"]!;
        Assert.Equal(new[] { "a", "whisper-shortcut", "b" }, servers.Select(p => p.Key));
        Assert.Equal(Exe, servers["whisper-shortcut"]!["command"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n")]
    public void Merge_EmptyInput_StartsNewObject(string? existing)
    {
        var text = McpClientSetup.MergeClaudeDesktop(existing, Url, "tok", Exe);
        Assert.EndsWith("\n", text);
        Assert.NotNull(JsonNode.Parse(text)!["mcpServers"]![McpClientSetup.ServerName]);
        var code = JsonNode.Parse(McpClientSetup.MergeClaudeCode(existing, Url, "tok"))!["mcpServers"]![McpClientSetup.ServerName]!;
        Assert.Equal("http", code["type"]!.GetValue<string>());
        Assert.Equal(Url, code["url"]!.GetValue<string>());
        Assert.Equal("Bearer tok", code["headers"]!["Authorization"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    [InlineData("{\"mcpServers\":5}")]
    public void Merge_InvalidJson_Throws(string existing)
    {
        var ex = Assert.Throws<McpConfigException>(() => McpClientSetup.MergeClaudeDesktop(existing, Url, "tok", Exe));
        Assert.Contains("left untouched", ex.Message);
    }

    [Fact]
    public void Merge_ToleratesTrailingCommasAndComments()
    {
        var existing = "{\n // my servers\n \"mcpServers\": { \"other\": {}, },\n}";
        var merged = JsonNode.Parse(McpClientSetup.MergeClaudeDesktop(existing, Url, "tok", Exe))!;
        Assert.NotNull(merged["mcpServers"]!["other"]);
        Assert.NotNull(merged["mcpServers"]![McpClientSetup.ServerName]);
    }

    [Fact]
    public void WriteWithBackup_WritesBackupOfOldContent_AndNewFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wsw-setup-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "Claude", "claude_desktop_config.json");
        McpClientSetup.WriteWithBackup(path, old => McpClientSetup.MergeClaudeDesktop(old, Url, "t1", Exe));
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + McpClientSetup.BackupSuffix));
        var first = File.ReadAllText(path);

        McpClientSetup.WriteWithBackup(path, old => McpClientSetup.MergeClaudeDesktop(old, Url, "t2", Exe));
        Assert.Equal(first, File.ReadAllText(path + McpClientSetup.BackupSuffix));
        Assert.Contains("Bearer t2", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));

        File.WriteAllText(path, "{broken");
        var ex = Assert.Throws<McpConfigException>(() => McpClientSetup.WriteWithBackup(path, old => McpClientSetup.MergeClaudeDesktop(old, Url, "t3", Exe)));
        Assert.StartsWith("claude_desktop_config.json is not valid JSON", ex.Message);
        Assert.Equal("{broken", File.ReadAllText(path));
        Assert.Equal(first, File.ReadAllText(path + McpClientSetup.BackupSuffix));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void WriteWithBackup_KeepsTheOriginal_AcrossLaterConnects()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wsw-setup-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.json");
        McpClientSetup.WriteWithBackup(path, old => McpClientSetup.MergeClaudeCode(old, Url, "original"));
        var original = File.ReadAllText(path);
        McpClientSetup.WriteWithBackup(path, old => McpClientSetup.MergeClaudeCode(old, Url, "second"));
        McpClientSetup.WriteWithBackup(path, old => McpClientSetup.MergeClaudeCode(old, Url, "third"));

        Assert.Equal(original, File.ReadAllText(path + McpClientSetup.BackupSuffix));
        Assert.Contains("Bearer third", File.ReadAllText(path));
        Assert.DoesNotContain("Bearer third", File.ReadAllText(path + McpClientSetup.BackupSuffix));
        Directory.Delete(dir, true);
    }

    private const string Current = "http://127.0.0.1:47824/mcp";
    private const string OldUrl = "http://127.0.0.1:47823/mcp";
    private static readonly Func<string, bool> Exists = _ => true;
    private static readonly Func<string, bool> Missing = _ => false;

    private static string LegacyConfig(string url = OldUrl, string token = "oldTok") =>
        "{\"theme\":\"dark\",\"mcpServers\":{\"other\":{\"command\":\"x\"},\"whisper-shortcut\":{\"command\":\"npx\",\"args\":[\"-y\",\"mcp-remote@0.14.3\",\""
        + url + "\",\"--header\",\"Authorization:${AUTH_HEADER}\"],\"env\":{\"AUTH_HEADER\":\"Bearer " + token + "\"}}}}";

    private static JsonNode Ours(string json) => JsonNode.Parse(json)!["mcpServers"]![McpClientSetup.ServerName]!;

    [Fact]
    public void RewriteOwnUrl_MovesOurLoopbackPort_AndLeavesAForeignUrl()
    {
        var code = McpClientSetup.MergeClaudeCode(null, OldUrl, "writeTok");
        var rewritten = McpClientSetup.RewriteOwnUrl(code, Current, "writeTok", claudeCode: true, exePath: null);
        Assert.NotNull(rewritten);
        var entry = Ours(rewritten);
        Assert.Equal(Current, entry["url"]!.GetValue<string>());
        Assert.Equal("Bearer writeTok", entry["headers"]!["Authorization"]!.GetValue<string>());
        Assert.Null(McpClientSetup.RewriteOwnUrl(rewritten, Current, "writeTok", claudeCode: true, exePath: null));
        Assert.Null(McpClientSetup.RewriteOwnUrl(
            McpClientSetup.MergeClaudeCode(null, "http://example.com/mcp", "writeTok"), Current, "writeTok", claudeCode: true, exePath: null));

        var desktop = McpClientSetup.MergeClaudeDesktop(null, OldUrl, "writeTok", Exe);
        var desktopOut = McpClientSetup.RewriteOwnUrl(desktop, Current, "writeTok", claudeCode: false, exePath: Exe, fileExists: Exists);
        Assert.NotNull(desktopOut);
        Assert.Equal(Current, Ours(desktopOut)["env"]!["WHISPERSHORTCUT_MCP_URL"]!.GetValue<string>());
    }

    [Fact]
    public void RewriteOwnUrl_KeepsTheTokenAlreadyInTheEntry()
    {
        var code = McpClientSetup.MergeClaudeCode(null, OldUrl, "userTok");
        var rewritten = McpClientSetup.RewriteOwnUrl(code, Current, "currentLevelTok", claudeCode: true, exePath: null);
        Assert.NotNull(rewritten);
        Assert.Equal("Bearer userTok", Ours(rewritten)["headers"]!["Authorization"]!.GetValue<string>());
        Assert.DoesNotContain("currentLevelTok", rewritten);

        var desktop = McpClientSetup.MergeClaudeDesktop(null, OldUrl, "desktopTok", Exe);
        var desktopOut = McpClientSetup.RewriteOwnUrl(desktop, Current, "currentLevelTok", claudeCode: false, exePath: Exe, fileExists: Exists);
        Assert.NotNull(desktopOut);
        Assert.Equal("Bearer desktopTok", Ours(desktopOut)["env"]!["WHISPERSHORTCUT_MCP_AUTH"]!.GetValue<string>());
        Assert.DoesNotContain("currentLevelTok", desktopOut);
    }

    [Theory]
    [InlineData(OldUrl)]
    [InlineData(Current)]
    public void RewriteOwnUrl_MigratesTheLegacyNpxEntry_EvenWhenTheUrlIsCurrent(string entryUrl)
    {
        var migrated = McpClientSetup.RewriteOwnUrl(LegacyConfig(entryUrl), Current, "otherTok", claudeCode: false, exePath: Exe, fileExists: Exists);
        Assert.NotNull(migrated);
        var root = JsonNode.Parse(migrated)!;
        Assert.Equal("dark", root["theme"]!.GetValue<string>());
        Assert.Equal("x", root["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        var ours = Ours(migrated);
        Assert.Equal(Exe, ours["command"]!.GetValue<string>());
        Assert.Equal(new[] { "--mcp-stdio" }, ours["args"]!.AsArray().Select(a => a!.GetValue<string>()));
        Assert.Equal(Current, ours["env"]!["WHISPERSHORTCUT_MCP_URL"]!.GetValue<string>());
        Assert.Equal("Bearer oldTok", ours["env"]!["WHISPERSHORTCUT_MCP_AUTH"]!.GetValue<string>());
        Assert.Null(ours["env"]!["AUTH_HEADER"]);
    }

    [Fact]
    public void RewriteOwnUrl_SkipsTheLegacyMigration_WithoutAnExePath() =>
        Assert.Null(McpClientSetup.RewriteOwnUrl(LegacyConfig(), Current, "t", claudeCode: false, exePath: null, fileExists: Exists));

    [Theory]
    [InlineData("{\"mcpServers\":{\"whisper-shortcut\":{\"command\":\"npx\",\"args\":[\"-y\",\"mcp-remote\",\"https://example.com/mcp\"]}}}")]
    [InlineData("{\"mcpServers\":{\"whisper-shortcut\":{\"command\":\"npx\",\"args\":[\"-y\",\"mcp-remote@0.14.3\",\"http://127.0.0.1:47823/mcp\",\"--header\",\"X-Key:abc\"],\"env\":{\"AUTH_HEADER\":\"Bearer t\"}}}}")]
    [InlineData("{\"mcpServers\":{\"whisper-shortcut\":{\"command\":\"npx\",\"args\":[\"-y\",\"mcp-remote@0.14.3\",\"http://example.com/mcp\",\"--header\",\"Authorization:${AUTH_HEADER}\"],\"env\":{\"AUTH_HEADER\":\"Bearer t\"}}}}")]
    public void RewriteOwnUrl_LeavesUserWrittenNpxEntries(string json) =>
        Assert.Null(McpClientSetup.RewriteOwnUrl(json, Current, "t", claudeCode: false, exePath: Exe, fileExists: Exists));

    [Fact]
    public void RewriteOwnUrl_LeavesAUserWrittenWrapperAroundTheBridge()
    {
        var json = "{\"mcpServers\":{\"whisper-shortcut\":{\"command\":\"cmd\",\"args\":[\"/c\",\"my-bridge.cmd\"],\"env\":{\"WHISPERSHORTCUT_MCP_URL\":\""
            + Current + "\",\"WHISPERSHORTCUT_MCP_AUTH\":\"Bearer t\"}}}}";
        Assert.Null(McpClientSetup.RewriteOwnUrl(json, Current, "t", claudeCode: false, exePath: Exe, fileExists: Missing));
    }

    [Fact]
    public void RewriteOwnUrl_BridgeEntry_CurrentUrlAndCommandExists_IsLeftAlone()
    {
        var json = McpClientSetup.MergeClaudeDesktop(null, Current, "t", Exe);
        Assert.Null(McpClientSetup.RewriteOwnUrl(json, Current, "t", claudeCode: false, exePath: @"D:\New\WhisperShortcut.exe", fileExists: Exists));
    }

    [Fact]
    public void RewriteOwnUrl_BridgeEntry_MissingCommand_IsPointedAtTheCurrentExe()
    {
        var json = McpClientSetup.MergeClaudeDesktop(null, Current, "t", Exe);
        const string moved = @"D:\New\WhisperShortcut.exe";
        var fixedUp = McpClientSetup.RewriteOwnUrl(json, Current, "other", claudeCode: false, exePath: moved, fileExists: Missing);
        Assert.NotNull(fixedUp);
        Assert.Equal(moved, Ours(fixedUp)["command"]!.GetValue<string>());
        Assert.Equal("Bearer t", Ours(fixedUp)["env"]!["WHISPERSHORTCUT_MCP_AUTH"]!.GetValue<string>());
        Assert.Null(McpClientSetup.RewriteOwnUrl(json, Current, "other", claudeCode: false, exePath: null, fileExists: Missing));
    }

    [Fact]
    public void RewriteOwnUrl_BridgeEntry_OldPort_MovesTheUrlAndKeepsTheExistingCommand()
    {
        var json = McpClientSetup.MergeClaudeDesktop(null, OldUrl, "t", Exe);
        var moved = McpClientSetup.RewriteOwnUrl(json, Current, "other", claudeCode: false, exePath: @"D:\New\WhisperShortcut.exe", fileExists: Exists);
        Assert.NotNull(moved);
        Assert.Equal(Exe, Ours(moved)["command"]!.GetValue<string>());
        Assert.Equal(Current, Ours(moved)["env"]!["WHISPERSHORTCUT_MCP_URL"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("http://127.0.0.1:47823/mcp", true)]
    [InlineData("http://localhost:47839/mcp", true)]
    [InlineData("http://127.0.0.1:47840/mcp", false)]
    [InlineData("http://127.0.0.1:47822/mcp", false)]
    [InlineData("http://example.com/mcp", false)]
    [InlineData("http://127.0.0.1:47823/mcp/", false)]
    public void OwnLoopbackUrl_IsTheDefaultPort_AndTheNext16(string url, bool own) =>
        Assert.Equal(own, McpClientSetup.IsOwnLoopbackMcpUrl(url));

    [Fact]
    public void ClaudeDesktopConfigPath_PrefersAnExistingMsixFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "wsw-paths-" + Guid.NewGuid().ToString("N"));
        var appData = Path.Combine(root, "Roaming");
        var local = Path.Combine(root, "Local");
        Assert.Equal(Path.Combine(appData, "Claude", "claude_desktop_config.json"), McpClientSetup.ClaudeDesktopConfigPath(appData, local));
        Directory.CreateDirectory(Path.Combine(local, "Packages", "Claude_abc123", "LocalCache", "Local"));
        Assert.Equal(Path.Combine(appData, "Claude", "claude_desktop_config.json"), McpClientSetup.ClaudeDesktopConfigPath(appData, local)); // no Roaming\Claude yet
        var msix = Path.Combine(local, "Packages", "Claude_abc123", "LocalCache", "Roaming", "Claude");
        Directory.CreateDirectory(msix);
        Assert.Equal(Path.Combine(msix, "claude_desktop_config.json"), McpClientSetup.ClaudeDesktopConfigPath(appData, local));
        Directory.Delete(root, true);
    }

    [Fact]
    public void ClaudeCode_Paths_AndArguments()
    {
        Assert.Equal(Path.Combine("C:\\Users\\a", ".claude.json"), McpClientSetup.ClaudeCodeUserConfigPath("C:\\Users\\a"));
        Assert.Equal(new[] { "mcp", "add", "--transport", "http", "--scope", "user", "whisper-shortcut", Url, "--header", "Authorization: Bearer tok" },
            McpClientSetup.ClaudeCodeAddArguments(Url, "tok"));
        Assert.Equal(new[] { "mcp", "remove", "--scope", "user", "whisper-shortcut" }, McpClientSetup.ClaudeCodeRemoveArguments());
        var manual = McpClientSetup.ManualSetupText(Url, "tok", Exe);
        Assert.Contains("claude mcp add --transport http --scope user whisper-shortcut " + Url, manual);
        Assert.Contains("--mcp-stdio", manual);
        Assert.DoesNotContain("mcp-remote", manual);
    }
}
