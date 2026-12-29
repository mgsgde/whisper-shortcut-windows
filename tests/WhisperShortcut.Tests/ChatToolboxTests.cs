using System.Text.Json.Nodes;
using WhisperShortcut.Core;
using WhisperShortcut.Core.Mcp;
using WhisperShortcut.Tests.Mcp;

namespace WhisperShortcut.Tests;

public class ChatToolboxTests
{
    // The chat ignores the AI-app access level: every stack here is "read".
    private sealed class Rig : IDisposable
    {
        public McpStack Stack { get; } = new(McpAccessLevel.Read);
        public List<ChatApprovalRequest> Cards { get; } = new();
        public bool Allow { get; set; } = true;
        public ImproveState Improve { get; } = new(null);
        public ChatToolbox Box { get; }

        public Rig()
        {
            Box = new ChatToolbox(Stack.Settings, Stack.Host, Stack.Config, Stack.Changes, Stack.Applier, (req, _) =>
            {
                Cards.Add(req);
                return Task.FromResult(Allow);
            }, Improve);
        }

        public Task<ChatToolResult> Run(string name, string json) =>
            Box.RunAsync(new ChatToolCall("c1", name, json), CancellationToken.None);

        public void Dispose() => Stack.Dispose();
    }

    private static JsonObject Parse(ChatToolResult r) => JsonNode.Parse(r.Content)!.AsObject();

    [Fact]
    public void Declarations_AreTheFiveToolsWithoutMcpExtras()
    {
        using var rig = new Rig();
        Assert.Equal(
            new[] { "app_settings", "update_quick_instructions", "update_app_instructions", "remember_dictation_term", "read_config_history" },
            rig.Box.Declarations.Select(d => d.Name).ToArray());
        foreach (var d in rig.Box.Declarations)
        {
            var json = d.Parameters.ToJsonString();
            Assert.DoesNotContain("_meta", json);
            Assert.DoesNotContain("annotations", json);
            Assert.DoesNotContain("rationale", json);
            Assert.Equal("object", d.Parameters["type"]!.GetValue<string>());
        }
    }

    [Fact]
    public void Supports_NotTheLocalEngine()
    {
        Assert.False(ChatToolbox.Supports(Engine.Local));
        Assert.True(ChatToolbox.Supports(Engine.Gemini));
        Assert.True(ChatToolbox.Supports(Engine.OpenAI));
    }

    [Fact]
    public async Task AppSettingsReview_RunsWithoutApproval_AndReturnsFindings()
    {
        using var rig = new Rig();
        var r = await rig.Run("app_settings", """{"action":"review"}""");
        Assert.Equal(ChatToolOutcome.Ok, r.Outcome);
        Assert.Equal("Einstellungen geprüft", r.Label);
        var o = Parse(r);
        Assert.Equal("off", o["usage_data"]!.GetValue<string>());
        Assert.NotNull(o["findings"]!.AsArray());
        Assert.Equal(0, o["suppressed_count"]!.GetValue<int>());
        Assert.Null(o["settings"]);
        Assert.Empty(rig.Cards);
    }

    [Fact]
    public async Task AppSettingsReview_WithCategory_CarriesTheSettings()
    {
        using var rig = new Rig();
        var o = Parse(await rig.Run("app_settings", """{"action":"review","category":"clipboard"}"""));
        var settings = o["settings"]!.AsArray();
        Assert.Contains(settings, x => x!["id"]!.GetValue<string>() == "clipboard.auto_paste");
        Assert.All(settings, x => Assert.Equal("clipboard", x!["category"]!.GetValue<string>()));
    }

    [Fact]
    public async Task AppSettingsReview_OfflineMode_ReportsOffline()
    {
        using var rig = new Rig();
        rig.Stack.Settings.OfflineMode = true;
        Assert.Equal("offline", Parse(await rig.Run("app_settings", """{"action":"review"}"""))["usage_data"]!.GetValue<string>());
    }

    [Fact]
    public async Task BadArguments_AndUnknownTool_Fail()
    {
        using var rig = new Rig();
        var bad = await rig.Run("app_settings", "{nope");
        Assert.Equal(ChatToolOutcome.Failed, bad.Outcome);
        Assert.Contains("Arguments are not valid JSON.", bad.Content);
        var unknown = await rig.Run("nothing", "{}");
        Assert.Equal(ChatToolOutcome.Failed, unknown.Outcome);
        Assert.Contains("Unknown tool: nothing", unknown.Content);
    }

    [Fact]
    public async Task ReadDictation_ReturnsTheDefault()
    {
        using var rig = new Rig();
        var r = await rig.Run("update_app_instructions", """{"section":"dictation","action":"read"}""");
        var o = Parse(r);
        Assert.Equal("Anweisungen gelesen", r.Label);
        Assert.True(o["is_default"]!.GetValue<bool>());
        Assert.Equal(Prompts.DefaultTranscriptionSystemPrompt, o["instructions"]!.GetValue<string>());
        Assert.Empty(rig.Cards);
    }

    [Fact]
    public async Task ReplaceDictatePrompt_AsksThenApplies_WithoutDialogOrFile()
    {
        using var rig = new Rig();
        var r = await rig.Run("update_app_instructions", """{"section":"dictate_prompt","action":"replace","text":"Antworte immer kurz."}""");
        Assert.Equal(ChatToolOutcome.Ok, r.Outcome);
        Assert.Equal("applied", Parse(r)["status"]!.GetValue<string>());
        var card = Assert.Single(rig.Cards);
        Assert.StartsWith("Ersetzen: Anweisungen Dictate Prompt", card.Summary);
        Assert.Equal("Diese Änderung erlauben?", card.Headline);
        Assert.Equal(Prompts.DefaultPromptModeSystemPrompt, card.Preview!.Before);
        Assert.Equal("Antworte immer kurz.", card.Preview.After);
        Assert.Equal("Antworte immer kurz.", rig.Stack.Settings.PromptModeSystemPrompt);
        Assert.Equal(ChatToolbox.Rationale, rig.Stack.Changes.Changes[0].Rationale);
        Assert.Empty(rig.Stack.Host.Proposals);
        Assert.False(File.Exists(rig.Stack.ProposalsPath));
    }

    [Fact]
    public async Task Decline_LeavesSettingUnchanged_AndIsDenied()
    {
        using var rig = new Rig { Allow = false };
        var r = await rig.Run("update_app_instructions", """{"section":"dictate_prompt","action":"replace","text":"Neu."}""");
        Assert.Equal(ChatToolOutcome.Denied, r.Outcome);
        Assert.Contains("The user denied this update_app_instructions call.", r.Content);
        Assert.NotEqual("Neu.", rig.Stack.Settings.PromptModeSystemPrompt);
        Assert.Empty(rig.Stack.Changes.Changes);
    }

    [Fact]
    public async Task RememberTerm_WithMisheard_AddsAnnotatedLine()
    {
        using var rig = new Rig();
        var r = await rig.Run("remember_dictation_term", """{"term":"Term","misheard_as":"wrong"}""");
        Assert.Equal("Begriff ins Glossar übernommen", r.Label);
        Assert.Equal("applied", Parse(r)["status"]!.GetValue<string>());
        Assert.Equal("Zum Diktat-Glossar hinzufügen: Term", Assert.Single(rig.Cards).Summary);
        Assert.Contains("Term (not \"wrong\")", rig.Stack.Settings.Glossary);
    }

    [Fact]
    public async Task RememberTerm_WithoutTerm_Fails()
    {
        using var rig = new Rig();
        var r = await rig.Run("remember_dictation_term", """{"term":"  "}""");
        Assert.Equal(ChatToolOutcome.Failed, r.Outcome);
        Assert.Contains("term is required.", r.Content);
        Assert.Empty(rig.Cards);
    }

    [Fact]
    public async Task GlossaryReplace_DroppingAnEntry_IsRefused()
    {
        using var rig = new Rig();
        rig.Stack.Settings.Glossary = new List<string> { "Alpha", "Beta" };
        var r = await rig.Run("update_app_instructions", """{"section":"whisper_glossary","action":"replace","text":"Alpha"}""");
        Assert.Equal(ChatToolOutcome.Failed, r.Outcome);
        Assert.Contains("would drop glossary entries: Beta", r.Content);
        Assert.Empty(rig.Cards);
    }

    [Fact]
    public async Task GlossaryRemove_AsksAndRemovesTheLine()
    {
        using var rig = new Rig();
        rig.Stack.Settings.Glossary = new List<string> { "Alpha", "Beta" };
        var r = await rig.Run("update_app_instructions", """{"section":"whisper_glossary","action":"remove","text":"beta"}""");
        Assert.Equal("applied", Parse(r)["status"]!.GetValue<string>());
        Assert.StartsWith("Entfernen aus: Glossar", Assert.Single(rig.Cards).Summary);
        Assert.Equal(new[] { "Alpha" }, rig.Stack.Settings.Glossary.ToArray());

        var none = await rig.Run("update_app_instructions", """{"section":"whisper_glossary","action":"remove","text":"zzz"}""");
        Assert.Equal("not_found", Parse(none)["status"]!.GetValue<string>());
        Assert.Single(rig.Cards);
    }

    [Fact]
    public async Task AppSettingsSet_BoolSetting_ShowsCardAndApplies()
    {
        using var rig = new Rig();
        var now = rig.Stack.Settings.Sounds;
        var r = await rig.Run("app_settings", $"{{\"action\":\"set\",\"changes\":[{{\"id\":\"general.sounds\",\"value\":\"{(!now).ToString().ToLowerInvariant()}\"}}]}}");
        Assert.Equal("Einstellungen geändert", r.Label);
        Assert.Equal("app_settings", r.Name);
        Assert.Equal("applied", Parse(r)["status"]!.GetValue<string>());
        var card = Assert.Single(rig.Cards);
        Assert.Equal("app_settings", card.ToolName);
        Assert.StartsWith("Einstellungen ändern:\n", card.Summary);
        Assert.Null(card.Preview);
        Assert.Equal("Diese Aktion erlauben?", card.Headline);
        Assert.Equal(!now, rig.Stack.Settings.Sounds);
    }

    [Fact]
    public async Task AppSettingsSet_Denied_IsDenied_AndRemembersTheDecline()
    {
        using var rig = new Rig { Allow = false };
        var now = rig.Stack.Settings.Sounds;
        var r = await rig.Run("app_settings", $"{{\"action\":\"set\",\"changes\":[{{\"id\":\"general.sounds\",\"value\":\"{(!now).ToString().ToLowerInvariant()}\"}}]}}");
        Assert.Equal(ChatToolOutcome.Denied, r.Outcome);
        Assert.Equal("The user denied this app_settings call.", Parse(r)["error"]!.GetValue<string>());
        Assert.Equal(now, rig.Stack.Settings.Sounds);
        var label = now ? "On" : "Off";
        Assert.Equal(label, rig.Improve.StoredLabel("general.sounds"));
        Assert.True(rig.Improve.IsSuppressed("general.sounds", label));
    }

    [Theory]
    [InlineData("""{"action":"set","changes":{"general.sounds":true}}""")]
    [InlineData("""{"action":"set","changes":[]}""")]
    [InlineData("""{"action":"set","changes":[{"id":"general.sounds"}]}""")]
    [InlineData("""{"action":"set"}""")]
    public async Task AppSettingsSet_BadChanges_FailsWithoutCard(string json)
    {
        using var rig = new Rig();
        var r = await rig.Run("app_settings", json);
        Assert.Equal(ChatToolOutcome.Failed, r.Outcome);
        Assert.Equal("changes must list at least one {id, value}.", Parse(r)["error"]!.GetValue<string>());
        Assert.Empty(rig.Cards);
    }

    [Fact]
    public async Task AppSettingsSet_MoreThanFiveChanges_Fails()
    {
        using var rig = new Rig();
        var items = string.Join(",", Enumerable.Range(1, 6).Select(i => $"{{\"id\":\"x.{i}\",\"value\":\"true\"}}"));
        var r = await rig.Run("app_settings", $"{{\"action\":\"set\",\"changes\":[{items}]}}");
        Assert.Equal(ChatToolOutcome.Failed, r.Outcome);
        Assert.Equal("Send at most 5 changes per call.", Parse(r)["error"]!.GetValue<string>());
        Assert.Empty(rig.Cards);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"action":"nope"}""")]
    public async Task AppSettings_UnknownAction_Fails(string json)
    {
        using var rig = new Rig();
        var r = await rig.Run("app_settings", json);
        Assert.Equal(ChatToolOutcome.Failed, r.Outcome);
        Assert.Equal("action must be review, set or dismiss.", Parse(r)["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task AppSettingsDismiss_StoresTheFinding_AndTheNextReviewHidesIt()
    {
        using var rig = new Rig();
        rig.Stack.Settings.AutoPaste = false;
        var first = Parse(await rig.Run("app_settings", """{"action":"review"}"""));
        Assert.Contains(first["findings"]!.AsArray(), f => f!["id"]!.GetValue<string>() == "clipboard.auto_paste");

        var d = await rig.Run("app_settings", """{"action":"dismiss","ids":["clipboard.auto_paste","nope.unknown"]}""");
        Assert.Equal(ChatToolOutcome.Ok, d.Outcome);
        Assert.Equal("Vorschlag ausgeblendet", d.Label);
        Assert.Equal("dismissed", Parse(d)["status"]!.GetValue<string>());
        Assert.Equal(new[] { "clipboard.auto_paste" }, Parse(d)["ids"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray());
        Assert.Equal("Off", rig.Improve.StoredLabel("clipboard.auto_paste"));

        var again = Parse(await rig.Run("app_settings", """{"action":"review"}"""));
        Assert.DoesNotContain(again["findings"]!.AsArray(), f => f!["id"]!.GetValue<string>() == "clipboard.auto_paste");
        Assert.Equal(1, again["suppressed_count"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("""{"action":"dismiss"}""")]
    [InlineData("""{"action":"dismiss","ids":[]}""")]
    public async Task AppSettingsDismiss_WithoutIds_Fails(string json)
    {
        using var rig = new Rig();
        var r = await rig.Run("app_settings", json);
        Assert.Equal(ChatToolOutcome.Failed, r.Outcome);
        Assert.Equal("ids must list at least one finding id.", Parse(r)["error"]!.GetValue<string>());
    }

    [Fact]
    public void AppSettings_ChatSchemaIsAnArrayOfIdValue_McpSchemaStaysAnObject()
    {
        using var rig = new Rig();
        var props = rig.Box.Declarations.Single(d => d.Name == "app_settings").Parameters["properties"]!;
        var changes = props["changes"]!.AsObject();
        Assert.Equal("array", changes["type"]!.GetValue<string>());
        var item = changes["items"]!.AsObject();
        Assert.Equal(new[] { "id", "value" }, item["required"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray());
        Assert.Equal("string", item["properties"]!["value"]!["type"]!.GetValue<string>());
        Assert.Equal("array", props["ids"]!["type"]!.GetValue<string>());
        Assert.Equal(new[] { "action" }, rig.Box.Declarations.Single(d => d.Name == "app_settings").Parameters["required"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray());
        var mcp = rig.Stack.Settings; // MCP side untouched: its own definition still says object
        var def = new McpSettingsTools(new McpToolContext(mcp, rig.Stack.Host, rig.Stack.Config, new McpProposalStore(), rig.Stack.Changes, rig.Stack.Applier))
            .ToolDefinitions(McpAccess.Write).Single(d => d["name"]!.GetValue<string>() == "update_settings");
        Assert.Equal("object", def["inputSchema"]!["properties"]!["changes"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task ReadCustomizedDictatePrompt_CarriesTheBuiltInInstructions()
    {
        using var rig = new Rig();
        rig.Stack.Settings.PromptModeSystemPrompt = "Antworte immer kurz.";
        var o = Parse(await rig.Run("update_app_instructions", """{"section":"dictate_prompt","action":"read"}"""));
        Assert.False(o["is_default"]!.GetValue<bool>());
        Assert.Equal(Prompts.DefaultPromptModeSystemPrompt, o["built_in_instructions"]!.GetValue<string>());
        Assert.StartsWith("WhisperShortcut's default instructions for this section.", o["built_in_note"]!.GetValue<string>());
    }

    [Fact]
    public async Task ReadUncustomizedDictatePrompt_HasNoBuiltInExtras()
    {
        using var rig = new Rig();
        var o = Parse(await rig.Run("update_app_instructions", """{"section":"dictate_prompt","action":"read"}"""));
        Assert.Null(o["built_in_instructions"]);
        Assert.Null(o["built_in_note"]);
    }

    [Fact]
    public void SystemPromptBlock_RoutesSettingsThroughAppSettings_AndHasTheGeneralReview()
    {
        Assert.Contains("GENERAL REVIEW", ChatToolbox.SystemPromptBlock);
        Assert.Contains("app_settings", ChatToolbox.SystemPromptBlock);
        Assert.DoesNotContain("get_settings", ChatToolbox.SystemPromptBlock);
        Assert.DoesNotContain("update_settings", ChatToolbox.SystemPromptBlock);
        Assert.EndsWith(ChatToolbox.GeneralReviewBlock, ChatToolbox.SystemPromptBlock);
    }

    [Fact]
    public void Declarations_NoObjectPropertyWithoutProperties()
    {
        using var rig = new Rig();
        // Gemini rejects an OBJECT parameter with empty properties, below the top level.
        void Walk(JsonNode? node, string path)
        {
            if (node is JsonObject o)
            {
                if (path.Contains('/') && o["type"] is JsonValue t && t.TryGetValue<string>(out var ty) && ty == "object")
                    Assert.True(o["properties"] is JsonObject { Count: > 0 }, $"object without properties at {path}");
                foreach (var (k, v) in o) Walk(v, path + "/" + k);
            }
            else if (node is JsonArray a)
                for (var i = 0; i < a.Count; i++) Walk(a[i], path + "/" + i);
        }
        foreach (var d in rig.Box.Declarations) Walk(d.Parameters, d.Name);
    }

    [Fact]
    public async Task ReadConfigHistory_ShowsChatChangeWithAddedLines()
    {
        using var rig = new Rig();
        await rig.Run("remember_dictation_term", """{"term":"Quuxify"}""");
        var r = await rig.Run("read_config_history", """{"section":"whisper_glossary"}""");
        Assert.Equal("Änderungsverlauf gelesen", r.Label);
        var o = Parse(r);
        var change = Assert.Single(o["changes"]!.AsArray())!.AsObject();
        Assert.Equal("whisper_glossary", change["section"]!.GetValue<string>());
        Assert.Equal("Chat", change["source"]!.GetValue<string>());
        Assert.Contains("Quuxify", change["added"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(1, o["total_available"]!.GetValue<int>());
    }

    [Fact]
    public void RealMcpPath_StillShowsTheApprovalDialog()
    {
        using var s = new McpStack(McpAccessLevel.Propose);
        s.ToolJson("add_glossary_terms", McpStack.Args("""{"terms":["Zed"],"rationale":"x"}"""));
        Assert.Single(s.Host.Proposals);
    }

    /// <summary>The card waits while a recording starts: „Erlauben“ must not change settings under a running take (same rule as the approval window).</summary>
    [Theory]
    [InlineData("remember_dictation_term", """{"term":"Zed"}""")]
    [InlineData("update_app_instructions", """{"section":"whisper_glossary","action":"replace","text":"Alt\nZed"}""")]
    public async Task Allowed_WhileARecordingRuns_ChangesNothing(string tool, string args)
    {
        using var s = new McpStack(McpAccessLevel.Read);
        s.Settings.Glossary = new List<string> { "Alt" };
        var cards = 0;
        var box = new ChatToolbox(s.Settings, s.Host, s.Config, s.Changes, s.Applier, (_, _) =>
        {
            cards++;
            s.Host.BlockedReason = "recording";
            return Task.FromResult(true);
        });
        var r = await box.RunAsync(new ChatToolCall("c", tool, args), CancellationToken.None);
        Assert.Equal(1, cards);
        Assert.Equal(ChatToolOutcome.Failed, r.Outcome);
        Assert.Contains("recording", r.Content);
        Assert.Equal(new[] { "Alt" }, s.Settings.Glossary);
        Assert.Empty(s.Changes.Changes);
    }

    [Fact]
    public async Task Cancel_DeclinesTheProposal_AndRethrows()
    {
        using var s = new McpStack(McpAccessLevel.Read);
        var box = new ChatToolbox(s.Settings, s.Host, s.Config, s.Changes, s.Applier, (_, ct) => Task.FromCanceled<bool>(new CancellationToken(true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            box.RunAsync(new ChatToolCall("c", "remember_dictation_term", """{"term":"Zed"}"""), CancellationToken.None));
        Assert.DoesNotContain("Zed", s.Settings.Glossary);
    }
}
