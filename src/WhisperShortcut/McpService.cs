using System.Diagnostics;
using System.Net.Sockets;
using WhisperShortcut.Core.Mcp;

namespace WhisperShortcut;

/// <summary>
/// The local MCP server inside the app (Settings → „Claude &amp; KI-Apps“): starts and stops the loopback
/// listener, runs every tool call on the UI thread (the one thread that touches <see cref="Core.Settings"/>),
/// shows the approval windows and writes the client configs behind the „Verbinden“ buttons.
/// Off by default, and off while offline mode is on: an AI app reading the glossary would send it to its provider.
/// </summary>
internal sealed class McpService : IMcpHost, IDisposable
{
    // How long a request waits for the UI thread. A modal dialog still pumps messages, so this only
    // runs out when the UI thread is really stuck.
    private static readonly TimeSpan MainWait = TimeSpan.FromSeconds(10);

    private readonly Core.Settings _settings;
    private readonly SynchronizationContext _ui;
    private readonly Func<bool> _processing;
    private readonly Action _afterApply;
    private readonly McpToolContext _context;
    private readonly McpDispatcher _dispatcher;
    private readonly Dictionary<string, McpApprovalDialog> _dialogs = new();
    private LoopbackHttpServer? _server;
    private string? _failure;

    /// <summary>Server, keys, access level and the clients that connected.</summary>
    public McpConfig Config { get; }

    /// <summary>What AI apps changed directly or through an accepted proposal, with Undo.</summary>
    public McpChangeLog ChangeLog { get; }

    /// <summary>Changes waiting for the user's „Übernehmen“.</summary>
    public McpProposalStore Proposals { get; }

    /// <summary>
    /// The chat's tools over the same settings, change log and undo as AI apps; <paramref name="approve"/> shows the chat's
    /// approval card instead of the approval window.
    /// </summary>
    public Core.ChatToolbox CreateChatToolbox(Func<Core.ChatApprovalRequest, CancellationToken, Task<bool>> approve) =>
        new(_settings, this, Config, ChangeLog, Proposals.Applier!, approve, Core.ImproveState.Shared);

    /// <summary>The settings AI apps and the chat can read and change; /improve reviews them without a model in offline mode.</summary>
    public IReadOnlyList<McpSetting> Catalog => Proposals.Applier!.Catalog;

    /// <summary>Anything the settings page shows changed (status, clients, changes, proposals). Raised on the UI thread.</summary>
    public event Action? Changed;

    /// <param name="processing">True while a recording or its processing runs: writes wait until it is done.</param>
    /// <param name="afterApply">Settings were changed and saved: re-register hotkeys, let the open settings window pull the new values.</param>
    public McpService(Core.Settings settings, SynchronizationContext ui, Func<bool> processing, Action afterApply)
    {
        _settings = settings;
        _ui = ui;
        _processing = processing;
        _afterApply = afterApply;
        Config = McpConfig.Load(McpConfig.DefaultPath, new DpapiProtector());
        ChangeLog = new McpChangeLog(McpChangeLog.DefaultPath);
        Proposals = new McpProposalStore(McpProposalStore.DefaultPath);
        var catalog = McpSettingsCatalog.Build(settings, this);
        var applier = new McpConfigApplier(settings, ChangeLog, catalog, this, () => Core.PromptHistory.Load(Core.PromptHistory.DefaultPath));
        Proposals.Applier = applier;
        _context = new McpToolContext(settings, this, Config, Proposals, ChangeLog, applier);
        var configTools = new McpConfigTools(_context);
        // Meeting tools come as one more provider here; the existing ones stay as they are.
        _dispatcher = new McpDispatcher(new IMcpToolProvider[] { configTools, new McpSettingsTools(_context) }, AppVersion, configTools)
        {
            OnInitialize = (name, version, access) => Config.RecordClient(name, version, access, DateTime.UtcNow),
            RunOnMain = RunOnMain,
        };
        Config.Changed += RaiseChanged;
        ChangeLog.Changed += RaiseChanged;
        Proposals.Changed += RaiseChanged;
    }

    // ---------------- state ----------------

    /// <summary>The address the AI apps call.</summary>
    public string EndpointUrl => $"http://127.0.0.1:{_server?.Port ?? Config.Port}/mcp";

    /// <summary>True while the listener is up.</summary>
    public bool Running => _server != null;

    /// <summary>One German sentence for the settings page, and how to colour it.</summary>
    public (string Text, Tone Tone) Status
    {
        get
        {
            if (!Config.Enabled)
                return ("Aus. Eingeschaltet wartet WhisperShortcut auf diesem PC auf Claude; aus dem Netzwerk ist es nicht erreichbar.", Tone.Secondary);
            if (_settings.OfflineMode)
                return ("Pausiert, solange der Offline-Modus an ist: Was Claude liest, ginge an Anthropic.", Tone.Caution);
            if (_failure != null) return (_failure, Tone.Bad);
            if (_server != null)
                return ($"✓ Bereit auf diesem PC (Port {_server.Port}). Nur Apps mit dem Zugangsschlüssel kommen herein.", Tone.Good);
            return ("Startet …", Tone.Secondary);
        }
    }

    /// <summary>The key handed to apps by „Verbinden“: the read-only one while the user allows only reading.</summary>
    public string KeyForClients => Config.AccessLevel == McpAccessLevel.Read ? Config.ReadToken : Config.WriteToken;

    // ---------------- lifecycle ----------------

    /// <summary>At app start.</summary>
    public void StartIfEnabled() => Sync();

    /// <summary>The switch on the settings page.</summary>
    public void SetEnabled(bool enabled)
    {
        Config.Enabled = enabled;
        Config.Save();
        Core.Log.Info($"MCP: server {(enabled ? "on" : "off")}");
        Sync();
    }

    /// <summary>Read / suggest / apply, chosen on the settings page.</summary>
    public void SetAccessLevel(McpAccessLevel level)
    {
        if (Config.AccessLevel == level) return;
        Config.AccessLevel = level;
        Config.Save();
        Core.Log.Info($"MCP: access level {level}");
        RaiseChanged();
    }

    /// <summary>Offline mode was switched (tray or settings window): stop or restart the listener.</summary>
    public void SyncOfflineMode() => Sync();

    /// <summary>Dev never serves nor registers: the AI apps' configs and the loopback ports belong to the normal app.</summary>
    private const string DevBlocked = "In der Dev-Version aus: Die KI-Apps sind mit der normalen WhisperShortcut-App verbunden.";

    private void Sync()
    {
        if (Core.AppIdentity.Current.IsDev)
        {
            Stop();
            _failure = DevBlocked;
            RaiseChanged();
            return;
        }
        bool wanted = Config.Enabled && !_settings.OfflineMode && !_settings.DictationOnlyMode; // Mac DictationOnlyMCPLifecycle
        if (!wanted)
        {
            Stop();
            _failure = null;
            RaiseChanged();
            return;
        }
        if (_server != null) return;
        SocketException? inUse = null;
        foreach (var port in McpPorts.ForConfigured(Config.Port))
        {
            try
            {
                _server = new LoopbackHttpServer(port, Handle, reason => _ui.Post(_ => OnServerFailed(reason), null));
                break;
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            {
                inUse = e;
                Core.Log.Info($"MCP: port {port} is not available ({e.SocketErrorCode}), trying the next");
            }
            catch (SocketException e)
            {
                _failure = "Der Dienst konnte nicht starten. Details stehen im Protokoll.";
                Core.Log.Error($"MCP: start failed ({e.SocketErrorCode})");
                RaiseChanged();
                return;
            }
        }
        if (_server == null)
        {
            // The old sentence, and only once every candidate failed (Mac #492).
            _failure = $"Port {Config.Port} ist schon von einem anderen Programm belegt. Das Programm beenden oder WhisperShortcut neu starten.";
            Core.Log.Error($"MCP: start failed ({inUse?.SocketErrorCode})");
        }
        else
        {
            if (Config.Port != _server.Port) Config.Port = _server.Port;
            _failure = null;
            Core.Log.Info($"MCP: listening on 127.0.0.1:{_server.Port}");
            TryRewriteClientUrls();
        }
        RaiseChanged();
    }

    private void OnServerFailed(string reason)
    {
        Core.Log.Error($"MCP: listener stopped: {reason}");
        Stop();
        _failure = "Der Dienst ist stehen geblieben. Bitte aus- und wieder einschalten.";
        RaiseChanged();
    }

    private void Stop()
    {
        if (_server == null) return;
        _server.Dispose();
        _server = null;
        Core.Log.Info("MCP: stopped");
    }

    // Runs on a thread-pool thread for every request.
    private McpHttpResponse Handle(McpHttpRequest request)
    {
        // Checked per request: offline mode switched on in the tray must take effect before the listener is down.
        if (_settings.OfflineMode) return McpHttpResponse.Empty(503);
        return McpHttpHandler.Handle(request, Config.ReadToken, Config.WriteToken, _dispatcher);
    }

    /// <summary>Runs a tool call on the UI thread; null = it did not get there in time (the dispatcher answers "busy").</summary>
    private McpToolResult? RunOnMain(Func<McpToolResult> call)
    {
        // 0 = queued, 1 = running, 2 = given up. A call given up before it started must not run later:
        // the AI app was already told that nothing changed.
        int state = 0;
        McpToolResult? result = null;
        Exception? error = null;
        using var done = new ManualResetEventSlim();
        _ui.Post(_ =>
        {
            if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
            try { result = call(); }
            catch (Exception e) { error = e; }
            finally { done.Set(); }
        }, null);
        if (!done.Wait(MainWait) && Interlocked.CompareExchange(ref state, 2, 0) == 0) return null;
        done.Wait(); // it started: let it finish rather than report a change as not made
        if (error != null) throw error;
        return result;
    }

    private void RaiseChanged() => _ui.Post(_ => Changed?.Invoke(), null);

    // ---------------- IMcpHost ----------------

    /// <inheritdoc />
    public string AppVersion => Application.ProductVersion.Split('+')[0];

    /// <inheritdoc />
    public bool SpeechModelInstalled => OfflineEngine.SpeechInstalled;

    /// <inheritdoc />
    public bool LocalLlmInstalled(string llmId) => OfflineEngine.LlmInstalled(Core.OfflineCatalog.LlmById(llmId));

    /// <inheritdoc />
    public bool? AutoStartEnabled => AutoStart.IsEnabled;

    /// <inheritdoc />
    public bool SetAutoStart(bool enabled) => enabled ? AutoStart.Enable() : AutoStart.Disable();

    /// <inheritdoc />
    public string? WriteBlockedReason()
    {
        if (_processing()) return "WhisperShortcut is recording or processing a dictation right now. Nothing was changed. Try again in a moment.";
        return null;
    }

    /// <summary>The same check in German, for „Übernehmen“ in the approval window.</summary>
    public string? AcceptBlockedReason()
    {
        if (_processing()) return "Gerade läuft eine Aufnahme. Bitte warten, bis der Text da ist, dann noch einmal „Übernehmen“.";
        return null;
    }

    /// <inheritdoc />
    public void AfterApply()
    {
        _afterApply();
        RaiseChanged();
    }

    /// <inheritdoc />
    public void ProposalCreated(McpProposal proposal) =>
        // Posted: the tool call answers first, the window opens right after.
        _ui.Post(_ => ShowProposal(proposal), null);

    /// <inheritdoc />
    public bool OpenProblemReport(string path)
    {
        Core.Log.Info("MCP: problem report saved");
        // Mac #549: the AI app's report opens in „Problem melden“ without taking the keyboard; the user sends it from
        // there with the configuration. One window at a time: an open window stays, and the AI app is told.
        if (ProblemReportWindow.IsShowing)
        {
            Core.Log.Info("MCP: problem report left in its file; a report window is already open");
            return false;
        }
        string message;
        try { message = Core.Mcp.McpProblemReport.MessageFor(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Core.Log.Error($"Reading the problem report failed: {e.GetType().Name}");
            return false;
        }
        // asDraft: the AI app's text is the user's to send; opening the window from the tray must not replace it.
        _ui.Post(_ => ProblemReportWindow.Open(message: message, startOnGeneral: true, activate: false, asDraft: true), null);
        return true;
    }

    // ---------------- proposals ----------------

    /// <summary>Opens the approval window for every pending proposal (the „Ansehen“ button).</summary>
    public void ShowPendingProposals()
    {
        foreach (var p in Proposals.Pending) ShowProposal(p);
    }

    private void ShowProposal(McpProposal proposal)
    {
        if (Proposals.Find(proposal.Id)?.Status != McpProposalStatus.Pending) return;
        if (_dialogs.TryGetValue(proposal.Id, out var open) && !open.IsDisposed)
        {
            open.Activate();
            return;
        }
        var dialog = new McpApprovalDialog(this, proposal, ClientName());
        _dialogs[proposal.Id] = dialog;
        dialog.FormClosed += (_, _) => _dialogs.Remove(proposal.Id);
        dialog.Show();
        dialog.Activate();
    }

    /// <summary>„Claude“ when the app that last connected is a Claude client, else neutral.</summary>
    public string ClientName()
    {
        var latest = Config.Clients.FirstOrDefault();
        return latest != null && latest.Name.StartsWith("claude", StringComparison.OrdinalIgnoreCase) ? "Claude" : "Die KI-App";
    }

    /// <summary>Undo of one change in the list; the German message says what happened.</summary>
    public McpUndoResult Undo(string changeId)
    {
        if (AcceptBlockedReason() is { } blocked) return new McpUndoResult(McpUndoOutcome.Failed, blocked);
        return Proposals.Applier!.Undo(changeId);
    }

    // ---------------- connecting apps ----------------

    /// <summary>
    /// A port change leaves Claude Desktop and Claude Code pointing at the old URL. Rewrite our own loopback
    /// entries to the port that just bound; a foreign URL is left alone. Failures are logged, the server stays up.
    /// </summary>
    private void TryRewriteClientUrls()
    {
        if (Core.AppIdentity.Current.IsDev) return; // never touch the normal app's entries
        try
        {
            var url = EndpointUrl;
            var key = KeyForClients;
            Rewrite(McpClientSetup.ClaudeDesktopConfigPath(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
                existing => McpClientSetup.RewriteOwnUrl(existing, url, key, claudeCode: false,
                    exePath: InstallState.MayRegister ? Environment.ProcessPath : null)); // a debug build or test run never writes its bin path
            Rewrite(McpClientSetup.ClaudeCodeUserConfigPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
                existing => McpClientSetup.RewriteOwnUrl(existing, url, key, claudeCode: true, exePath: null));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or McpConfigException)
        {
            Core.Log.Error("MCP: client URL rewrite failed", e);
        }
    }

    private static void Rewrite(string path, Func<string?, string?> rewrite)
    {
        if (!File.Exists(path)) return;
        var updated = rewrite(File.ReadAllText(path));
        if (updated == null) return;
        McpClientSetup.WriteWithBackup(path, _ => updated);
        Core.Log.Info("MCP: client config URL updated: " + Path.GetFileName(path));
    }

    /// <summary>The exe Claude Desktop starts as the stdio bridge; null while running from a temporary folder (it would vanish).</summary>
    private static string? BridgeExePath() =>
        InstallState.Place == Core.InstallPlace.Temporary ? null : Environment.ProcessPath;

    /// <summary>Writes our entry into Claude Desktop's config (backup first). Returns the German result for the user.</summary>
    public string ConnectClaudeDesktop()
    {
        if (Core.AppIdentity.Current.IsDev) return DevBlocked;
        var path = McpClientSetup.ClaudeDesktopConfigPath(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        if (BridgeExePath() is not { } exe)
            return "WhisperShortcut läuft gerade aus einem temporären Ordner (zum Beispiel direkt aus der ZIP-Datei). Erst in den Programmordner verschieben, dann noch einmal „Verbinden“.";
        var (url, key) = (EndpointUrl, KeyForClients);
        McpClientSetup.WriteWithBackup(path, existing => McpClientSetup.MergeClaudeDesktop(existing, url, key, exe));
        Core.Log.Info("MCP: Claude Desktop config written");
        return "Eingetragen. Jetzt Claude Desktop ganz beenden (Rechtsklick auf das Claude-Symbol unten rechts → Beenden) und neu öffnen.";
    }

    /// <summary>
    /// Adds the server to Claude Code with <c>claude mcp add</c> (user scope); without the command line tool it
    /// writes %USERPROFILE%\.claude.json instead. Runs off the UI thread. Returns the German result for the user.
    /// </summary>
    public async Task<string> ConnectClaudeCodeAsync()
    {
        if (Core.AppIdentity.Current.IsDev) return DevBlocked;
        var (url, key) = (EndpointUrl, KeyForClients);
        var claude = FindClaude();
        if (claude != null)
        {
            // An older entry (other port or key) makes "add" fail: remove it first, its failure does not matter.
            await RunAsync(claude, McpClientSetup.ClaudeCodeRemoveArguments());
            var (exit, output) = await RunAsync(claude, McpClientSetup.ClaudeCodeAddArguments(url, key));
            Core.Log.Info($"MCP: claude mcp add exit {exit}");
            if (exit == 0)
                return "Eingetragen. In Claude Code eine neue Sitzung starten; „/mcp“ zeigt dann „whisper-shortcut“.";
            Core.Log.Error($"MCP: claude mcp add failed: {Core.ProblemReport.Redact(output.Replace(key, "…"))}");
        }
        var file = McpClientSetup.ClaudeCodeUserConfigPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        await Task.Run(() => McpClientSetup.WriteWithBackup(file, existing => McpClientSetup.MergeClaudeCode(existing, url, key)));
        Core.Log.Info("MCP: Claude Code user config written");
        return "Eingetragen (in .claude.json im Benutzerordner). Claude Code ganz beenden und eine neue Sitzung starten; "
            + "„/mcp“ zeigt dann „whisper-shortcut“.";
    }

    /// <summary>Address, key and both setups as text, for an app without a „Verbinden“ button.</summary>
    public string ManualSetup() => McpClientSetup.ManualSetupText(EndpointUrl, KeyForClients, Environment.ProcessPath ?? InstallState.CanonicalExe);

    /// <summary>New keys for both access levels; every connected app has to be connected again.</summary>
    public void RegenerateKeys()
    {
        Config.RegenerateTokens();
        Core.Log.Info("MCP: keys regenerated");
        RaiseChanged();
    }

    private static string? FindClaude()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        // Native installer (~/.local/bin) and npm (%APPDATA%\npm) put it outside PATH when the shell was never restarted.
        foreach (var candidate in new[] { Path.Combine(home, ".local", "bin", "claude.exe"), Path.Combine(roaming, "npm", "claude.cmd") })
            if (File.Exists(candidate)) return candidate;
        return FindOnPath("claude.exe", "claude.cmd");
    }

    private static string? FindOnPath(params string[] names)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                try
                {
                    var path = Path.Combine(dir.Trim('"'), name);
                    if (File.Exists(path)) return path;
                }
                catch (ArgumentException) { } // a broken PATH entry
            }
        }
        return null;
    }

    private static async Task<(int Exit, string Output)> RunAsync(string exe, IReadOnlyList<string> args)
    {
        try
        {
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var a in args) info.ArgumentList.Add(a);
            using var p = Process.Start(info)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return (-1, "timeout");
            }
            return (p.ExitCode, (await stdout) + (await stderr));
        }
        catch (Exception e)
        {
            return (-1, e.GetType().Name);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Stop();
        foreach (var d in _dialogs.Values.ToList()) d.Close();
    }
}
