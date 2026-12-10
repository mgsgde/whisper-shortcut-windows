using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WhisperShortcut.Core.Mcp;

namespace WhisperShortcut.Core;

/// <summary>What the approval card shows next to the summary: the title and the text before and after the change.</summary>
public sealed record ChatApprovalPreview(string Title, string Before, string After);

/// <summary>The content of the approval card the chat shows before a change is applied.</summary>
public sealed record ChatApprovalRequest(string ToolName, string Headline, string Summary, ChatApprovalPreview? Preview);

/// <summary>
/// The chat's tools over the MCP providers: the same settings, change log and undo as AI apps, but the user is asking
/// themselves, so every write waits for the user on a card in the chat instead of an approval window.
/// RunAsync does no threading; the app calls it on the UI thread.
/// </summary>
public sealed class ChatToolbox : IChatToolbox
{
    /// <summary>Stored as the change's rationale ("Begründung"); also tells the change history that the chat made it.</summary>
    public const string Rationale = "Im Chat geändert";

    /// <summary>Appended to the system prompt when tools are on (Mac "CHANGING THE APP'S BEHAVIOR", adapted).</summary>
    public const string SystemPromptBlock =
        "CHANGING THE APP'S BEHAVIOR: The user can reconfigure WhisperShortcut by asking you, instead of opening Settings. " +
        "Route each kind of request to the right tool: a lasting rule for how a mode should behave → `update_app_instructions` " +
        "(sections 'dictation', 'dictate_prompt'); the correct spelling of a name or term for dictation → `update_app_instructions` " +
        "section 'whisper_glossary' or `remember_dictation_term`; a setting such as a model or a shortcut → `get_settings`, then " +
        "`update_settings`. With `update_app_instructions` ALWAYS read first and then replace or remove a conflicting rule instead " +
        "of appending a contradictory second one — two rules that fight each other degrade the mode in ways the user cannot trace " +
        "back. Change one thing at a time: one glossary term or one rule, not a rewrite. Never delete glossary entries the user did " +
        "not ask you to remove. Every change waits for the user to allow it on a card in this chat. Never claim you changed the " +
        "app's behavior unless the tool call succeeded.";

    private const string UpdateInstructions = "update_app_instructions";
    private const string RememberTerm = "remember_dictation_term";
    private const string ReadHistory = "read_config_history";
    private const int MaxHistoryLines = 30;
    private const int MaxHistoryLineLength = 200;

    private readonly McpToolContext _ctx;
    private readonly McpConfigTools _configTools;
    private readonly McpSettingsTools _settingsTools;
    private readonly Func<ChatApprovalRequest, CancellationToken, Task<bool>> _approve;
    private readonly List<ChatToolDeclaration> _declarations;

    /// <summary>
    /// <paramref name="settings"/>, <paramref name="host"/>, <paramref name="config"/>, <paramref name="log"/> and
    /// <paramref name="applier"/> are the app's MCP objects (McpService); the chat gets its own in-memory proposal store
    /// and a ForChat <see cref="McpToolContext"/> over them. <paramref name="approve"/> shows the card and returns the choice.
    /// </summary>
    public ChatToolbox(Settings settings, IMcpHost host, McpConfig config, McpChangeLog log, McpConfigApplier applier,
        Func<ChatApprovalRequest, CancellationToken, Task<bool>> approve)
    {
        _approve = approve;
        var store = new McpProposalStore { Applier = applier };
        _ctx = new McpToolContext(settings, host, config, store, log, applier) { ForChat = true };
        _configTools = new McpConfigTools(_ctx);
        _settingsTools = new McpSettingsTools(_ctx);
        _declarations = BuildDeclarations();
    }

    /// <summary>The local LLM gets no tools (like the Mac's MLX); the cloud engines do.</summary>
    public static bool Supports(Engine engine) => engine != Engine.Local;

    /// <inheritdoc />
    public IReadOnlyList<ChatToolDeclaration> Declarations => _declarations;

    // ---- declarations ------------------------------------------------------------------------------------------

    private List<ChatToolDeclaration> BuildDeclarations()
    {
        var defs = new Dictionary<string, JsonObject>();
        foreach (var provider in new IMcpToolProvider[] { _settingsTools, _configTools })
            foreach (var d in provider.ToolDefinitions(McpAccess.Write))
                if (d["name"] is JsonValue n && n.TryGetValue<string>(out var name)) defs[name] = d;

        ChatToolDeclaration FromMcp(string name)
        {
            var def = defs[name];
            var schema = (JsonObject)def["inputSchema"]!.DeepClone();
            if (schema["properties"] is JsonObject props) props.Remove("rationale");
            if (schema["required"] is JsonArray req)
            {
                for (var i = req.Count - 1; i >= 0; i--)
                    if (req[i] is JsonValue v && v.TryGetValue<string>(out var s) && s == "rationale") req.RemoveAt(i);
                if (req.Count == 0) schema.Remove("required");
            }
            // WHY only here: Gemini rejects an OBJECT parameter without properties, so the chat gets the Mac's id/value list
            // instead of the MCP "id → value" object (MCP clients keep theirs; RunAsync converts back).
            if (name == "update_settings" && schema["properties"] is JsonObject sp) sp["changes"] = ChangesListSchema();
            return new ChatToolDeclaration(name, def["description"]!.GetValue<string>(), schema);
        }

        return new List<ChatToolDeclaration>
        {
            FromMcp("get_settings"),
            FromMcp("update_settings"),
            FromMcp("update_quick_instructions"),
            InstructionsDeclaration(),
            TermDeclaration(),
            HistoryDeclaration(),
        };
    }

    /// <summary>The chat's shape of update_settings.changes (Mac app_settings): a list of {id, value} pairs.</summary>
    private static JsonObject ChangesListSchema() => new()
    {
        ["type"] = "array",
        ["description"] = "Settings to change, at most 20. Ids come from get_settings.",
        ["items"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["id"] = new JsonObject { ["type"] = "string", ["description"] = "Setting id, as in get_settings." },
                ["value"] = new JsonObject { ["type"] = "string", ["description"] = "The new value: true/false for a switch, the option value for a choice, a shortcut like Ctrl+Shift+D." },
            },
            ["required"] = new JsonArray("id", "value"),
        },
    };

    /// <summary>
    /// The chat's {id, value} list as the MCP "id → value" object: "true"/"false" become booleans, everything else stays a
    /// string. Null when it is not a list with at least one well-formed item.
    /// </summary>
    private static JsonObject? ChangesObject(JsonNode? node)
    {
        if (node is not JsonArray list || list.Count == 0) return null;
        var o = new JsonObject();
        foreach (var item in list)
        {
            if (item is not JsonObject it || Str(it, "id") is not { Length: > 0 } id) return null;
            if (it["value"] is not JsonValue v) return null;
            string? text = v.TryGetValue<string>(out var s) ? s : null;
            if (text == null)
            {
                if (v.TryGetValue<bool>(out var b)) o[id] = b;
                else return null;
            }
            else if (text.Equals("true", StringComparison.OrdinalIgnoreCase)) o[id] = true;
            else if (text.Equals("false", StringComparison.OrdinalIgnoreCase)) o[id] = false;
            else o[id] = text;
        }
        return o;
    }

    private static ChatToolDeclaration InstructionsDeclaration() => new(UpdateInstructions,
        "Reads and edits WhisperShortcut's own instructions, so the user can tune how the app behaves by asking instead of editing Settings. " +
        "Sections: 'dictation' (the full instructions Gemini speech recognition follows when it turns speech into text; Parakeet and OpenAI take no instructions), " +
        "'whisper_glossary' (names and terms every speech engine should spell right, one per line, optionally Term (not \"wrong\", \"wrong2\")), " +
        "'dictate_prompt' (the full instructions for Dictate Prompt, which rewrites selected text or writes new text). " +
        "An instruction section that was never customized reads as the built-in default; changing it replaces that default, so keep its rules unless the user asked to drop them. " +
        "Call it when the user states a lasting preference about how a mode should behave, or asks you to fix a recurring mistake. " +
        "If it is unclear what the user wants, ask instead of guessing. Prefer adding one glossary term or one rule over rewriting a section. " +
        "Never delete glossary entries the user did not ask to delete. Before adding a term or rule, call read_config_history so a term the user removed on purpose is not re-added. " +
        "ALWAYS call action='read' on the section first and check whether an existing rule already covers or contradicts the request: then 'replace' or 'remove' that rule rather than appending a second, conflicting one. " +
        "Use 'append' for one genuinely new rule or glossary term. 'remove' on whisper_glossary only when the user asked to drop that entry. " +
        "Every change is shown to the user for approval. For a single dictation term, remember_dictation_term also works.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["section"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray("dictation", "whisper_glossary", "dictate_prompt"),
                },
                ["action"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray("read", "append", "replace", "remove"),
                    ["description"] = "'read' returns the current text (do this first). 'append' adds one rule, or one glossary line (never removes anything). 'replace' overwrites the whole section: keep every existing rule and glossary entry the user did not ask to change; a whisper_glossary replace that drops an entry is refused. 'remove' deletes every line containing the given text.",
                },
                ["text"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "For 'append': the new rule as one short imperative sentence, or for whisper_glossary one term line. For 'replace': the complete new section text. For 'remove': text identifying the line(s) to delete. Omit for 'read'.",
                },
            },
            ["required"] = new JsonArray("section", "action"),
        });

    private static ChatToolDeclaration TermDeclaration() => new(RememberTerm,
        "Adds a name or term to the dictation glossary so speech recognition spells it right from now on. Use it when the user says a word was misheard or tells you how a name is spelled. Every change is shown to the user for approval.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["term"] = new JsonObject { ["type"] = "string", ["description"] = "The correct spelling." },
                ["misheard_as"] = new JsonObject { ["type"] = "string", ["description"] = "Optional: how the app wrote it wrongly." },
            },
            ["required"] = new JsonArray("term"),
        });

    private static ChatToolDeclaration HistoryDeclaration() => new(ReadHistory,
        "Lists recent changes to WhisperShortcut's instructions, glossary, quick instructions and settings made from AI apps and from this chat, newest first, with the lines each change added and removed. Call it before adding a glossary term or rule, so you do not add again what the user removed on purpose. Full texts are never returned.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["section"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray("dictation", "dictate_prompt", "whisper_glossary", "quick_instructions", "settings"),
                },
                ["since"] = new JsonObject { ["type"] = "string", ["description"] = "ISO-8601 date or a span like 14d or 48h" },
                ["limit"] = new JsonObject { ["type"] = "integer", ["description"] = "How many changes, default 20, at most 100." },
            },
        });

    // ---- running -----------------------------------------------------------------------------------------------

    /// <inheritdoc />
    public async Task<ChatToolResult> RunAsync(ChatToolCall call, CancellationToken ct)
    {
        JsonObject args;
        try
        {
            args = string.IsNullOrWhiteSpace(call.Arguments) ? new JsonObject() : JsonNode.Parse(call.Arguments) as JsonObject
                ?? throw new JsonException("not an object");
        }
        catch (JsonException)
        {
            Log.Info($"Chat tool {call.Name}: arguments not valid");
            return Failed(call, """{"error":"Arguments are not valid JSON."}""", null);
        }

        try
        {
            var result = call.Name switch
            {
                "get_settings" => await RunMcpAsync(call, args, _settingsTools, "Einstellungen gelesen", null, ct),
                "update_settings" => ChangesObject(args["changes"]) is { } changes
                    ? await RunMcpAsync(call, new JsonObject { ["changes"] = changes }, _settingsTools, "Einstellungen geändert", null, ct)
                    : Failed(call, Error("changes must list at least one {id, value}."), "Einstellungen geändert"),
                "update_quick_instructions" => await RunMcpAsync(call, args, _configTools, "Schnellanweisungen geändert", null, ct),
                UpdateInstructions => await RunInstructionsAsync(call, args, ct),
                RememberTerm => await RunTermAsync(call, args, ct),
                ReadHistory => RunHistory(call, args),
                _ => Failed(call, Error("Unknown tool: " + call.Name), null),
            };
            Log.Info($"Chat tool {call.Name}: {result.Outcome}");
            return result;
        }
        catch (OperationCanceledException)
        {
            Log.Info($"Chat tool {call.Name}: cancelled");
            throw;
        }
    }

    private static string Error(string message) => new JsonObject { ["error"] = message }.ToJsonString();

    private static ChatToolResult Failed(ChatToolCall call, string content, string? label) =>
        new(call.Id, call.Name, content, ChatToolOutcome.Failed, label);

    private static string? Str(JsonObject args, string key) =>
        args[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static string NormNewlines(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');

    private static string CleanTermText(string? s)
    {
        var t = (s ?? "").Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        return t.Length > 100 ? t[..100].Trim() : t;
    }

    // A tool that is just one MCP call (plus the card when it becomes a proposal).
    private async Task<ChatToolResult> RunMcpAsync(ChatToolCall call, JsonObject args, IMcpToolProvider provider, string label,
        Func<McpProposal, ChatApprovalRequest>? describe, CancellationToken ct)
    {
        args["rationale"] = Rationale;
        var r = provider.Call(call.Name, args, McpAccess.Write);
        return await FinishAsync(call, args, r, label, describe ?? (p => DescribeStandard(call.Name, args, p)), ct);
    }

    private async Task<ChatToolResult> FinishAsync(ChatToolCall call, JsonObject args, McpToolResult r, string label,
        Func<McpProposal, ChatApprovalRequest> describe, CancellationToken ct)
    {
        var proposal = PendingProposal(r);
        if (proposal == null)
            return new ChatToolResult(call.Id, call.Name, r.Text, r.IsError ? ChatToolOutcome.Failed : ChatToolOutcome.Ok, label);

        var request = describe(proposal);
        bool allowed;
        try
        {
            allowed = await _approve(request, ct);
        }
        catch (OperationCanceledException)
        {
            _ctx.Proposals.Decline(proposal.Id);
            throw;
        }

        if (!allowed)
        {
            _ctx.Proposals.Decline(proposal.Id);
            return new ChatToolResult(call.Id, call.Name, Error($"The user denied this {call.Name} call."), ChatToolOutcome.Denied, label);
        }
        try
        {
            var changeId = _ctx.Proposals.Accept(proposal.Id);
            var ok = new JsonObject
            {
                ["status"] = "applied",
                ["change_id"] = changeId,
                ["note"] = "Applied. Tell the user briefly what changed; it can be undone in Settings → Claude & KI-Apps.",
            };
            return new ChatToolResult(call.Id, call.Name, ok.ToJsonString(), ChatToolOutcome.Ok, label);
        }
        catch (McpConfigException ex)
        {
            _ctx.Proposals.Decline(proposal.Id);
            return Failed(call, Error(ex.Message), label);
        }
    }

    // The proposal a pending_review result points to, or null for every other result.
    private McpProposal? PendingProposal(McpToolResult r)
    {
        if (r.IsError) return null;
        try
        {
            if (JsonNode.Parse(r.Text) is JsonObject o && Str(o, "status") == "pending_review" && Str(o, "id") is { } id)
                return _ctx.Proposals.Find(id);
        }
        catch (JsonException) { }
        return null;
    }

    private static string SectionName(string? section) => section switch
    {
        "dictation" => "Anweisungen Diktieren",
        "dictate_prompt" => "Anweisungen Dictate Prompt",
        "whisper_glossary" => "Glossar",
        _ => section ?? "",
    };

    private static ChatApprovalRequest Card(string tool, string summary, ChatApprovalPreview? preview) =>
        new(tool, preview != null ? "Diese Änderung erlauben?" : "Diese Aktion erlauben?", summary, preview);

    private static string DefaultFor(string section) =>
        section == "dictation" ? Prompts.DefaultTranscriptionSystemPrompt : Prompts.DefaultPromptModeSystemPrompt;

    private string Effective(string section)
    {
        var stored = _ctx.Applier.CurrentSystemPrompt(section);
        return string.IsNullOrWhiteSpace(stored) ? DefaultFor(section) : stored;
    }

    private ChatApprovalRequest DescribeStandard(string tool, JsonObject args, McpProposal p)
    {
        switch (tool)
        {
            case "update_settings":
            {
                var lines = (p.SettingsChanges ?? new()).Select(i => $"\n{i.Title}: {i.FromLabel} → {i.ToLabel}");
                return Card(tool, "Einstellungen ändern:" + string.Concat(lines), null);
            }
            case "update_quick_instructions":
                return Card(tool, "Ändern: Schnellanweisungen",
                    new ChatApprovalPreview("Schnellanweisungen", p.PreviousContent ?? "", p.ProposedContent ?? ""));
            default:
                return Card(tool, "Ändern", null);
        }
    }

    // ---- update_app_instructions -------------------------------------------------------------------------------

    private async Task<ChatToolResult> RunInstructionsAsync(ChatToolCall call, JsonObject args, CancellationToken ct)
    {
        var section = Str(args, "section");
        var action = Str(args, "action");
        if (section is not ("dictation" or "whisper_glossary" or "dictate_prompt"))
            return Failed(call, Error("section must be dictation, whisper_glossary or dictate_prompt."), null);
        if (action is not ("read" or "append" or "replace" or "remove"))
            return Failed(call, Error("action must be read, append, replace or remove."), null);

        var isGlossary = section == "whisper_glossary";
        if (action == "read")
        {
            var o = new JsonObject { ["ok"] = true, ["section"] = section };
            if (isGlossary)
            {
                o["instructions"] = string.Join("\n", _ctx.Settings.Glossary);
                o["purpose"] = "Names and terms every speech engine should spell right, one per line.";
            }
            else
            {
                o["instructions"] = Effective(section);
                o["is_default"] = string.IsNullOrWhiteSpace(_ctx.Applier.CurrentSystemPrompt(section));
                o["purpose"] = section == "dictation"
                    ? "How Gemini speech recognition turns speech into text."
                    : "How Dictate Prompt rewrites or writes text.";
            }
            return new ChatToolResult(call.Id, call.Name, o.ToJsonString(), ChatToolOutcome.Ok, "Anweisungen gelesen");
        }

        const string label = "Anweisungen geändert";
        var text = Str(args, "text") ?? "";
        if (text.Trim().Length == 0)
            return Failed(call, Error($"text is required for '{action}'."), label);

        string Summary(McpProposal p)
        {
            var head = action switch { "append" => "Hinzufügen zu: ", "replace" => "Ersetzen: ", _ => "Entfernen aus: " };
            return head + SectionName(section) + "\n\n" + Cut(text, 600);
        }
        ChatApprovalRequest Describe(McpProposal p)
        {
            var before = p.PreviousContent ?? "";
            if (!isGlossary && string.IsNullOrWhiteSpace(before)) before = DefaultFor(section);
            return Card(call.Name, Summary(p), new ChatApprovalPreview(SectionName(section), before, p.ProposedContent ?? ""));
        }

        McpToolResult r;
        if (isGlossary)
        {
            var current = _ctx.Settings.Glossary.ToList();
            switch (action)
            {
                case "append":
                {
                    var terms = new JsonArray();
                    foreach (var l in NormNewlines(text).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) terms.Add(l);
                    r = _configTools.Call("add_glossary_terms", new JsonObject { ["terms"] = terms, ["rationale"] = Rationale }, McpAccess.Write);
                    break;
                }
                case "replace":
                {
                    var lines = NormNewlines(text).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                    var kept = lines.Select(l => GlossaryPrompt.Fold(GlossaryPrompt.LineTermText(l))).ToHashSet();
                    var dropped = current.Where(l => !kept.Contains(GlossaryPrompt.Fold(GlossaryPrompt.LineTermText(l))))
                        .Select(l => GlossaryPrompt.LineTermText(l)).ToList();
                    if (dropped.Count > 0)
                        return Failed(call, Error($"That replace would drop glossary entries: {string.Join(", ", dropped)}. Keep every entry the user did not ask to remove."), label);
                    r = GlossaryProposal(current, lines);
                    break;
                }
                default:
                {
                    var needle = text.Trim().ToLowerInvariant();
                    var lines = current.Where(l => !l.ToLowerInvariant().Contains(needle)).ToList();
                    if (lines.Count == current.Count) return NotFound(call, text, label);
                    r = GlossaryProposal(current, lines);
                    break;
                }
            }
        }
        else
        {
            var effective = Effective(section);
            string content;
            switch (action)
            {
                case "append": content = effective + "\n" + text.Trim(); break;
                case "replace": content = text; break;
                default:
                {
                    var needle = text.Trim().ToLowerInvariant();
                    var lines = NormNewlines(effective).Split('\n').ToList();
                    var left = lines.Where(l => !l.ToLowerInvariant().Contains(needle)).ToList();
                    if (left.Count == lines.Count) return NotFound(call, text, label);
                    content = string.Join("\n", left);
                    break;
                }
            }
            r = _configTools.Call("update_system_prompt",
                new JsonObject { ["section"] = section, ["content"] = content, ["rationale"] = Rationale }, McpAccess.Write);
        }
        return await FinishAsync(call, args, r, label, Describe, ct);
    }

    private static ChatToolResult NotFound(ChatToolCall call, string text, string label) =>
        new(call.Id, call.Name, new JsonObject
        {
            ["ok"] = false,
            ["status"] = "not_found",
            ["note"] = $"No line contained '{text}'. Call action='read' and match an existing line.",
        }.ToJsonString(), ChatToolOutcome.Ok, label);

    // A glossary replace/remove has no MCP tool (add_glossary_terms only adds), so it becomes a proposal here.
    private McpToolResult GlossaryProposal(List<string> current, List<string> lines)
    {
        if (lines.SequenceEqual(current))
            return new McpToolResult(new JsonObject { ["status"] = "no_change", ["message"] = "That is already the current glossary." }.ToJsonString(), false);
        if (lines.Sum(l => l.Length) > McpConfigTools.GlossaryCharBudget)
            return new McpToolResult(Error($"That would grow the glossary past {McpConfigTools.GlossaryCharBudget} characters. Add only the terms the user's dictations get wrong most often."), true);
        try
        {
            var p = _ctx.Proposals.Create(McpProposalKind.Glossary, "Glossar ändern", Rationale,
                previousContent: string.Join("\n", current), proposedContent: string.Join("\n", lines));
            return _ctx.Pending(p);
        }
        catch (McpConfigException ex)
        {
            return new McpToolResult(Error(ex.Message), true);
        }
    }

    // ---- remember_dictation_term -------------------------------------------------------------------------------

    private async Task<ChatToolResult> RunTermAsync(ChatToolCall call, JsonObject args, CancellationToken ct)
    {
        const string label = "Begriff ins Glossar übernommen";
        var term = CleanTermText(Str(args, "term"));
        if (term.Length == 0) return Failed(call, Error("term is required."), label);
        var heard = CleanTermText(Str(args, "misheard_as"));
        var line = heard.Length == 0 ? term : $"{term} (not \"{heard}\")";
        var r = _configTools.Call("add_glossary_terms",
            new JsonObject { ["terms"] = new JsonArray(line), ["rationale"] = Rationale }, McpAccess.Write);
        return await FinishAsync(call, args, r, label, _ => Card(call.Name, "Zum Diktat-Glossar hinzufügen: " + term, null), ct);
    }

    // ---- read_config_history -----------------------------------------------------------------------------------

    private static readonly Regex Span = new(@"^\s*(\d+)\s*([dh])\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string SectionOf(McpChange c) => c.Target == "glossary" ? "whisper_glossary" : c.Target;

    private ChatToolResult RunHistory(ChatToolCall call, JsonObject args)
    {
        const string label = "Änderungsverlauf gelesen";
        var section = Str(args, "section");
        DateTime? since = null;
        if (Str(args, "since") is { } s && s.Trim().Length > 0)
        {
            var m = Span.Match(s);
            if (m.Success)
            {
                var n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                since = DateTime.UtcNow - (m.Groups[2].Value.ToLowerInvariant() == "d" ? TimeSpan.FromDays(n) : TimeSpan.FromHours(n));
            }
            else if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
                since = when.UtcDateTime;
            else
                return Failed(call, Error("since must be an ISO-8601 date or a span like 14d or 48h."), label);
        }
        var limit = 20;
        if (args["limit"] is JsonValue lv && lv.TryGetValue<double>(out var ld)) limit = (int)Math.Clamp(ld, 1, 100);

        var all = _ctx.Log.Changes
            .Where(c => section == null || SectionOf(c) == section)
            .Where(c => since == null || c.AppliedUtc >= since)
            .ToList();

        var changes = new JsonArray();
        foreach (var c in all.Take(limit))
        {
            var o = new JsonObject
            {
                ["ts"] = DateTime.SpecifyKind(c.AppliedUtc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                ["source"] = c.Rationale == Rationale ? "Chat" : "AI app (MCP)",
                ["section"] = SectionOf(c),
                ["title"] = c.Title,
                ["undone"] = c.UndoneUtc != null,
                ["via_proposal"] = c.ViaProposal,
            };
            if (c.Kind == McpChangeKind.Settings)
            {
                var items = new JsonArray();
                foreach (var i in c.SettingsChanges ?? new())
                    items.Add(new JsonObject { ["id"] = i.Id, ["title"] = i.Title, ["from"] = i.FromLabel, ["to"] = i.ToLabel });
                o["changes"] = items;
            }
            else
            {
                var before = c.PreviousContent ?? "";
                if (c.Kind == McpChangeKind.SystemPrompt && string.IsNullOrWhiteSpace(before)) before = DefaultFor(c.Target);
                var after = c.NewContent ?? "";
                o["previous_length"] = before.Length;
                o["new_length"] = after.Length;
                var (added, removed) = Diff(before, after);
                AddLines(o, "added", added);
                AddLines(o, "removed", removed);
            }
            changes.Add(o);
        }

        var result = new JsonObject
        {
            ["changes"] = changes,
            ["total_available"] = all.Count,
            ["note"] = "Full texts are never returned. undone=true means the user took the change back in Settings.",
        };
        return new ChatToolResult(call.Id, call.Name, result.ToJsonString(), ChatToolOutcome.Ok, label);
    }

    private static List<string> NonBlankLines(string text) =>
        NormNewlines(text).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    // Line multiset difference: lines only in `after` were added, lines only in `before` were removed.
    private static (List<string> Added, List<string> Removed) Diff(string before, string after)
    {
        List<string> Minus(List<string> from, List<string> take)
        {
            var counts = new Dictionary<string, int>();
            foreach (var l in take) counts[l] = counts.GetValueOrDefault(l) + 1;
            var rest = new List<string>();
            foreach (var l in from)
            {
                if (counts.GetValueOrDefault(l) > 0) counts[l]--;
                else rest.Add(l);
            }
            return rest;
        }
        var b = NonBlankLines(before);
        var a = NonBlankLines(after);
        return (Minus(a, b), Minus(b, a));
    }

    private static void AddLines(JsonObject o, string key, List<string> lines)
    {
        var arr = new JsonArray();
        foreach (var l in lines.Take(MaxHistoryLines)) arr.Add(Cut(l, MaxHistoryLineLength));
        o[key] = arr;
        if (lines.Count > MaxHistoryLines) o[key + "_more"] = lines.Count - MaxHistoryLines;
    }
}
