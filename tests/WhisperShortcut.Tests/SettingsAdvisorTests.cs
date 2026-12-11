using System.Text.Json.Nodes;
using WhisperShortcut.Core;
using WhisperShortcut.Core.Mcp;
using WhisperShortcut.Tests.Mcp;

namespace WhisperShortcut.Tests;

public class SettingsAdvisorTests
{
    private static IReadOnlyList<SettingsFinding> Candidates(McpStack s) => SettingsAdvisor.Candidates(s.Catalog, s.Settings);

    private static string[] Ids(IEnumerable<SettingsFinding> f) => f.Select(x => x.Id).ToArray();

    [Fact]
    public void FreshSettings_OnlyRaiseLaunchAtLogin()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = true;
        var f = Assert.Single(Candidates(s));
        Assert.Equal("general.launch_at_login", f.Id);
        Assert.Equal(FindingPriority.Recommended, f.Priority);
        Assert.Equal("Off", f.Current);
        Assert.Equal("On", f.Recommended);
        Assert.Equal("set", f.Fix.Type);
        Assert.Equal("general.launch_at_login", f.Fix.SettingId);
        Assert.True(f.Fix.Value!.GetValue<bool>());
    }

    [Fact]
    public void AutoPasteOff_ComesBeforeLaunchAtLogin()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = false;
        Assert.Equal(new[] { "clipboard.auto_paste", "general.launch_at_login" }, Ids(Candidates(s)));
    }

    [Fact]
    public void UnknownAutoStart_RaisesNoLaunchFinding()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = true;
        s.Host.AutoStartEnabled = null;
        Assert.Empty(Candidates(s));
    }

    [Fact]
    public void NoUsageDataSetting_NoUsageFinding()
    {
        using var s = new McpStack();
        Assert.DoesNotContain(SettingsAdvisor.UsageDataId, Ids(Candidates(s)));
    }

    [Fact]
    public void GeminiModelDeviation_IsOptional_AndTheOpenAiOneIsIgnoredWhileGeminiRuns()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = true;
        s.Host.AutoStartEnabled = null;
        s.Settings.Dictate = s.Settings.Dictate with { Engine = Engine.Gemini, Gemini = "gemini-3.5-flash-lite", OpenAi = "gpt-4o-mini-transcribe" };
        var f = Assert.Single(Candidates(s));
        Assert.Equal("dictation.transcription_model", f.Id);
        Assert.Equal(FindingPriority.Optional, f.Priority);
        var dflt = GeminiModels.Transcription.Single(m => m.Id == Settings.DefaultTranscriptionModel).Name;
        Assert.Equal(dflt, f.Recommended);
        Assert.Equal("Gemini 3.5 Flash-Lite", f.Current);
        Assert.Equal($"Empfohlen ist {dflt}.", f.Benefit);
        Assert.Equal(Settings.DefaultTranscriptionModel, f.Fix.Value!.GetValue<string>());
    }

    [Fact]
    public void OpenAiModelDeviation_WhileGeminiRuns_RaisesNothing()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = true;
        s.Host.AutoStartEnabled = null;
        var other = OpenAiModels.Transcription.First(m => m.Id != OpenAiModels.DefaultTranscriptionModel).Id;
        s.Settings.Dictate = s.Settings.Dictate with { Engine = Engine.Gemini, OpenAi = other };
        Assert.Empty(Candidates(s));
        s.Settings.Dictate = s.Settings.Dictate with { Engine = Engine.OpenAI };
        Assert.Equal(new[] { "dictation.openai_transcription_model" }, Ids(Candidates(s)));
    }

    [Fact]
    public void Findings_AreSortedByPriority_AndCappedAtEight()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = false;
        s.Settings.Dictate = s.Settings.Dictate with { Gemini = "gemini-3.5-flash-lite" };
        s.Settings.DictateSystemPrompt = "Wenn ich Text markiere, formuliere ihn um.";
        var order = Ids(SettingsAdvisor.Review(s.Catalog, s.Settings, new ImproveState(null)).Findings);
        // recommended (table order) before optional
        Assert.Equal(new[] { "prompt.dictation", "clipboard.auto_paste", "general.launch_at_login", "dictation.transcription_model" }, order);
        Assert.True(SettingsAdvisor.MaxFindings == 8);

        var many = Enumerable.Range(0, 12).Select(i => new SettingsFinding($"f{i}", "t", "b",
            i % 3 == 0 ? FindingPriority.Optional : i % 3 == 1 ? FindingPriority.Blocker : FindingPriority.Recommended, "c", "r",
            new FindingFix("user_action", Where: "w"))).ToList();
        Assert.Equal(12, many.Count);
    }

    [Fact]
    public void NagOnce_ModelFindingIsShownOnce_AndRaisedAgainOnlyForAnotherModel()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = true;
        s.Host.AutoStartEnabled = null;
        var state = new ImproveState(null);
        s.Settings.Dictate = s.Settings.Dictate with { Gemini = "gemini-3.1-flash-lite" };

        var first = SettingsAdvisor.Review(s.Catalog, s.Settings, state);
        Assert.Equal(new[] { "dictation.transcription_model" }, Ids(first.Findings));
        var second = SettingsAdvisor.Review(s.Catalog, s.Settings, state);
        Assert.Empty(second.Findings);
        Assert.Equal(1, second.SuppressedCount);

        s.Settings.Dictate = s.Settings.Dictate with { Gemini = "gemini-3.5-flash-lite" };
        Assert.Equal(new[] { "dictation.transcription_model" }, Ids(SettingsAdvisor.Review(s.Catalog, s.Settings, state).Findings));
    }

    [Fact]
    public void FindingsWithoutSideEffects_DoesNotSuppressNagOnceFindings()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = true;
        s.Host.AutoStartEnabled = null;
        var state = new ImproveState(null);
        s.Settings.Dictate = s.Settings.Dictate with { Gemini = "gemini-3.5-flash-lite" };
        Assert.Single(SettingsAdvisor.FindingsWithoutSideEffects(s.Catalog, s.Settings, state));
        Assert.Single(SettingsAdvisor.FindingsWithoutSideEffects(s.Catalog, s.Settings, state));
    }

    [Fact]
    public void Suppression_HidesWhileTheValueStaysSame_AndCounts()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = false;
        var state = new ImproveState(null);
        state.Suppress("clipboard.auto_paste", SettingsAdvisor.CurrentLabel("clipboard.auto_paste", s.Catalog, s.Settings)!);

        var (findings, suppressed) = SettingsAdvisor.Review(s.Catalog, s.Settings, state);
        Assert.DoesNotContain("clipboard.auto_paste", Ids(findings));
        Assert.Equal(1, suppressed);

        s.Settings.AutoPaste = true;
        s.Settings.AutoPaste = false; // back to "Off": still hidden
        Assert.DoesNotContain("clipboard.auto_paste", Ids(SettingsAdvisor.Review(s.Catalog, s.Settings, state).Findings));

        state.Clear("clipboard.auto_paste");
        Assert.Contains("clipboard.auto_paste", Ids(SettingsAdvisor.Review(s.Catalog, s.Settings, state).Findings));
    }

    [Fact]
    public void CurrentLabel_ForSettingsPromptsAndUnknownIds()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = false;
        s.Settings.DictateSystemPrompt = "abc";
        Assert.Equal("Off", SettingsAdvisor.CurrentLabel("clipboard.auto_paste", s.Catalog, s.Settings));
        Assert.Equal(SettingsAdvisor.PromptStateLabel("abc"), SettingsAdvisor.CurrentLabel("prompt.dictation", s.Catalog, s.Settings));
        Assert.Null(SettingsAdvisor.CurrentLabel("nope.nothing", s.Catalog, s.Settings));
    }

    [Fact]
    public void PromptFinding_ForSelectedTextInDictation_IsAUserAction()
    {
        using var s = new McpStack();
        s.Settings.AutoPaste = true;
        s.Host.AutoStartEnabled = null;
        s.Settings.DictateSystemPrompt = Prompts.DefaultTranscriptionSystemPrompt + "\nWenn ich Text markiere, formuliere ihn um.";
        var f = Assert.Single(Candidates(s));
        Assert.Equal("prompt.dictation", f.Id);
        Assert.Equal(FindingPriority.Recommended, f.Priority);
        Assert.Equal("Cleaned instructions", f.Recommended);
        Assert.Equal("user_action", f.Fix.Type);
        Assert.StartsWith("update_app_instructions section=dictation:", f.Fix.Where);
        var json = SettingsAdvisor.Json(f);
        Assert.Equal("recommended", json["priority"]!.GetValue<string>());
        Assert.Equal("user_action", json["fix"]!["type"]!.GetValue<string>());
    }

    // ---- prompt warnings ----

    private const string SelectedWarning = "Describes editing selected text, which is Dictate Prompt; move it to dictate_prompt.";

    [Fact]
    public void PromptWarnings_DefaultTextAlone_HasNone()
    {
        Assert.Empty(SettingsAdvisor.PromptWarnings("dictation", Prompts.DefaultTranscriptionSystemPrompt));
        Assert.Empty(SettingsAdvisor.PromptWarnings("dictate_prompt", Prompts.DefaultPromptModeSystemPrompt));
        Assert.Empty(SettingsAdvisor.PromptWarnings("dictation", "  "));
    }

    [Fact]
    public void PromptWarnings_SelectedTextOnlyForDictation()
    {
        var text = Prompts.DefaultTranscriptionSystemPrompt + "\nWenn ich Text markiere, formuliere ihn um.";
        Assert.Equal(new[] { SelectedWarning }, SettingsAdvisor.PromptWarnings("dictation", text));
        Assert.Empty(SettingsAdvisor.PromptWarnings("dictate_prompt", Prompts.DefaultPromptModeSystemPrompt + "\nWenn ich Text markiere, formuliere ihn um."));
    }

    [Fact]
    public void PromptWarnings_LongOwnLines_WarnAboutLength()
    {
        var text = Prompts.DefaultPromptModeSystemPrompt + "\n" + string.Join("\n", Enumerable.Range(0, 30).Select(i => new string('x', 50) + i));
        var w = Assert.Single(SettingsAdvisor.PromptWarnings("dictate_prompt", text));
        Assert.StartsWith("The lines added to the built-in instructions are long", w);
    }

    [Fact]
    public void PromptWarnings_DefaultWithADefaultLineRemoved_HasNone()
    {
        var lines = Prompts.DefaultTranscriptionSystemPrompt.Replace("\r\n", "\n").Split('\n').ToList();
        var drop = lines.FindIndex(l => l.Trim().Length > 0);
        lines.RemoveAt(drop);
        Assert.Empty(SettingsAdvisor.PromptWarnings("dictation", string.Join("\n", lines)));
    }

    [Fact]
    public void PromptStateLabel_IsStable_AndHashesUtf8Fnv()
    {
        Assert.Equal(SettingsAdvisor.PromptStateLabel("Hallo"), SettingsAdvisor.PromptStateLabel("Hallo"));
        Assert.NotEqual(SettingsAdvisor.PromptStateLabel("Hallo"), SettingsAdvisor.PromptStateLabel("Hallo!"));
        Assert.Equal("len=0 h=cbf29ce484222325", SettingsAdvisor.PromptStateLabel(""));
        Assert.Matches("^len=5 h=[0-9a-f]{16}$", SettingsAdvisor.PromptStateLabel("Hallo"));
        Assert.Equal("len=1 h=af63dc4c8601ec8c", SettingsAdvisor.PromptStateLabel("a"));
    }

    [Fact]
    public void SettingsPage_NamesTheWindowPages()
    {
        Assert.Equal("Allgemein", SettingsAdvisor.SettingsPage("clipboard.auto_paste"));
        Assert.Equal("Allgemein", SettingsAdvisor.SettingsPage("general.launch_at_login"));
        Assert.Equal("Diktieren", SettingsAdvisor.SettingsPage("dictation.transcription_model"));
        Assert.Equal("Diktieren", SettingsAdvisor.SettingsPage("prompt.dictation"));
        Assert.Equal("Dictate Prompt", SettingsAdvisor.SettingsPage("dictate_prompt.model"));
        Assert.Equal("Dictate Prompt", SettingsAdvisor.SettingsPage("prompt.dictate_prompt"));
        Assert.Equal("Datenschutz & Berechtigungen", SettingsAdvisor.SettingsPage("privacy.save_usage_data"));
        Assert.Null(SettingsAdvisor.SettingsPage("shortcuts.dictate"));
    }

    // ---- offline message ----

    private static SettingsFinding SetFinding(string id, string title, string benefit) =>
        new(id, title, benefit, FindingPriority.Recommended, "Off", "On", new FindingFix("set", id, JsonValue.Create(true)));

    [Fact]
    public void OfflineMessage_NoFindings_SaysAllGood()
    {
        Assert.Equal("Deine Einrichtung sieht gut aus.\n\nUm aus deinen Diktaten zu lernen, muss der Offline-Modus aus sein.",
            SettingsAdvisor.OfflineMessage([], ImproveModels.Action.Offline));
    }

    [Fact]
    public void OfflineMessage_ListsThreeFindings_WithPages_AndTheLocalModelFooter()
    {
        var findings = new[]
        {
            SetFinding("clipboard.auto_paste", "Nach dem Diktat automatisch einfügen", "Direkt am Cursor."),
            SetFinding("general.launch_at_login", "Mit Windows starten", "Sofort bereit."),
            new SettingsFinding("prompt.dictation", "Anweisungen fürs Diktat", "Zu lang.", FindingPriority.Recommended, "c", "r", new FindingFix("user_action", Where: "w")),
            SetFinding("dictation.transcription_model", "Gemini-Modell Diktieren", "Vierter."),
        };
        var text = SettingsAdvisor.OfflineMessage(findings, ImproveModels.Action.LocalModel);
        Assert.Equal(
            "Das würde ich an deiner Einrichtung ändern:" +
            "\n• **Nach dem Diktat automatisch einfügen**: Direkt am Cursor. (Einstellungen → Allgemein)" +
            "\n• **Mit Windows starten**: Sofort bereit. (Einstellungen → Allgemein)" +
            "\n• **Anweisungen fürs Diktat**: Zu lang. (Einstellungen → Diktieren)" +
            "\n\nUm aus deinen Diktaten zu lernen, wähle mit /model ein Online-Modell und versuch /improve noch einmal.",
            text);
        Assert.DoesNotContain("Vierter", text);
    }
}
