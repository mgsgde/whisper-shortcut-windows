namespace WhisperShortcut;

/// <summary>
/// Vorlesen (Mac Read Aloud, MenuBarController triggerReadSelectedTextAloud / beginReadAloudProcessing): copy the
/// selection, optionally let the text model make it speakable (Smart Rewrite), synthesize it in chunks and play the chunks
/// as they arrive. Runs beside the tray's own state machine, like the Mac's <c>speaking</c> state: it does not count as
/// busy, so a dictation may start while it speaks. The same shortcut stops it.
/// </summary>
internal sealed class ReadAloudController : IDisposable
{
    private enum Phase { Idle, Preparing, Speaking }

    private readonly Core.Settings _settings;
    private readonly ClipboardPaster _paster;
    private readonly EngineSet _engines;
    private readonly Core.TtsClient _tts;
    private readonly Action<string, string, ToolTipIcon, Action?> _notify;
    private readonly Action _showSettings;
    private readonly Action _save;
    private readonly SynchronizationContext _ui;
    private readonly ReadAloudOverlay _overlay = new();

    private Phase _phase = Phase.Idle;
    private CancellationTokenSource? _cts;
    private Core.SpeechPlaybackBuffer? _buffer;
    private TtsPlayer? _player;
    // Counts runs so a late callback of a stopped run cannot touch the next one.
    private int _run;
    // Provider of the model the running read-aloud captured at start.
    private Core.TtsProvider _runningProvider;

    /// <summary>Raised on the UI thread when it starts, starts speaking or ends.</summary>
    public event Action? StateChanged;

    /// <summary>A text was synthesized (text, model id, voice): „Problem melden“ offers it (Mac LastResultStore.lastReadAloud).</summary>
    public event Action<string, string, string?>? Spoken;

    /// <summary>A Read Aloud request started on this text (model id, voice): one usage-log row (Mac logReadAloud at the entry).</summary>
    public event Action<string, string, string?>? Requested;

    /// <summary>The user stopped a reading that had not finished (Mac readAloudStopped).</summary>
    public event Action? StoppedByUser;

    private bool _requestOpen;

    public ReadAloudController(Core.Settings settings, ClipboardPaster paster,
        Action<string, string, ToolTipIcon, Action?> notify, Action showSettings, Action save, SynchronizationContext ui)
    {
        _settings = settings;
        _paster = paster;
        // Mac maybeRewriteForSpeech uses the chat model (Settings → Chat): the set's chat step reads that choice on every call.
        _engines = new EngineSet(settings, local: null);
        _tts = new Core.TtsClient(settings);
        _notify = notify;
        _showSettings = showSettings;
        _save = save;
        _ui = ui;
        _overlay.CommandClicked += OnCommand;
        _overlay.SeekClicked += share =>
        {
            if (_buffer is { } b) b.Seek(share * b.DurationSeconds);
        };
    }

    /// <summary>Preparing or speaking: the shortcut and the menu row stop it.</summary>
    public bool IsActive => _phase != Phase.Idle;

    /// <summary>Tray status line (Mac: „⏳ Preparing Read Aloud...“ / „🔊 Speaking...“).</summary>
    public string StatusText => _phase == Phase.Speaking ? "🔊 Spricht …" : "⏳ Vorlesen wird vorbereitet …";

    /// <summary>True while audio plays (or waits for its next chunk); false while still preparing.</summary>
    public bool IsSpeaking => _phase == Phase.Speaking;

    /// <summary>Hotkey or menu row: starts on the current selection, or stops what runs.</summary>
    public void Toggle()
    {
        if (IsActive)
        {
            Core.Log.Info("Read aloud: stopped by the user");
            StopByUser();
            return;
        }
        _ = StartAsync();
    }

    /// <summary>Offline mode was just switched on: a running cloud voice must stop (the Windows voice may go on).</summary>
    public void StopIfCloudWhileOffline()
    {
        if (IsActive && _settings.OfflineMode && _runningProvider != Core.TtsProvider.System)
        {
            Core.Log.Info("Read aloud: stopped, offline mode switched on");
            Stop();
        }
    }

    /// <summary>The shortcut, the menu's „Stopp“ or the card's ✕: a verdict on the reading when it was still going.</summary>
    public void StopByUser()
    {
        if (_requestOpen) StoppedByUser?.Invoke();
        Stop();
    }

    /// <summary>Stops synthesis and playback, hides the card. Safe to call when idle.</summary>
    public void Stop()
    {
        _requestOpen = false;
        _run++;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _player?.Dispose();
        _player = null;
        _buffer = null;
        _overlay.HideOverlay();
        SetPhase(Phase.Idle);
    }

    private async Task StartAsync()
    {
        // Mac availability check: offline the Windows voices speak (nothing leaves the PC); a cloud voice needs its key.
        var model = _settings.EffectiveReadAloudModel;
        if (MissingKeyMessage(model) is { } missing)
        {
            Sounds.Error();
            _notify("API-Schlüssel erforderlich", missing, ToolTipIcon.Warning, _showSettings);
            return;
        }

        int run = ++_run;
        _runningProvider = model.Provider;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetPhase(Phase.Preparing);
        try
        {
            string? selection = await _paster.CopySelectionAsync(ct);
            if (run != _run) return;
            var text = selection?.Trim() ?? "";
            if (text.Length == 0)
            {
                Core.Log.Info("Read aloud: no selection");
                Stop();
                _notify("📝 Nichts markiert", "Kein Text markiert. Markiere zuerst Text und drück dann das Tastenkürzel für „Vorlesen“.",
                    ToolTipIcon.Info, null);
                return;
            }
            Core.Log.Info($"Read aloud: selection {text.Length} chars, model {model.Id}, rewrite {(_settings.ReadAloudSmartRewrite ? "on" : "off")}");
            Requested?.Invoke(text, model.Id, _settings.ReadAloudVoiceFor(model.Provider));
            _requestOpen = true;
            _overlay.ShowPreparing();

            var spoken = await MaybeRewriteAsync(text, ct);
            if (run != _run) return;
            // Always last (Mac sanitizedForSpeech): even the rewrite can hand back Markdown. Nothing left = read the original.
            var plain = Core.SpeechTextSanitizer.PlainSpeech(spoken);
            if (plain.Length == 0) plain = spoken;

            var buffer = new Core.SpeechPlaybackBuffer
            {
                Speed = _settings.ReadAloudSpeed,
                EstimatedTotalSeconds = plain.Length * Core.ReadAloud.EstimatedSecondsPerCharacter,
            };
            _buffer = buffer;
            var voice = _settings.ReadAloudVoiceFor(model.Provider);
            void OnAudio(byte[] pcm)
            {
                buffer.Append(pcm);
                _ui.Post(_ => { if (run == _run) StartPlaybackOnce(buffer); }, null);
            }
            int failed = 0;
            if (model.Provider == Core.TtsProvider.System) await WindowsVoice.SynthesizeAsync(voice, plain, OnAudio, ct);
            else failed = await _tts.SynthesizeAsync(model, voice, plain, OnAudio, ct);
            buffer.MarkComplete();
            if (failed == 0) Spoken?.Invoke(plain, model.Id, voice);
            _ui.Post(_ =>
            {
                if (run == _run && _player == null && buffer.BufferedSeconds <= 0)
                {
                    Core.Log.Error("Read aloud: no audio produced");
                    Stop();
                    Sounds.Error();
                    _notify("Vorlesen fehlgeschlagen", "Der Text konnte nicht vorgelesen werden. Details stehen im Protokoll.", ToolTipIcon.Error, null);
                }
            }, null);
            if (failed > 0) Core.Log.Error($"Read aloud: {failed} chunk(s) failed, played with a gap");
        }
        catch (OperationCanceledException) when (run != _run || ct.IsCancellationRequested)
        {
            // Stopped by the user.
        }
        catch (InvalidOperationException e) when (model.Provider == Core.TtsProvider.System)
        {
            if (run != _run) return;
            Core.Log.Error("Read aloud: Windows voice failed", e);
            Stop();
            Sounds.Error();
            _notify("Vorlesen fehlgeschlagen", "Auf diesem PC ist keine Windows-Stimme eingerichtet. Unter Windows-Einstellungen → Zeit und "
                + "Sprache → Sprache eine Sprache mit Sprachausgabe hinzufügen.", ToolTipIcon.Error, null);
        }
        catch (Exception e)
        {
            if (run != _run) return;
            if (e is Core.CloudException g) Core.Log.Error($"Read aloud: {g.Provider} {g.Kind}");
            else if (e is not Core.SelectionUnreadableException) Core.Log.Error("Read aloud failed", e);
            var shown = Core.RunOutcomes.ForFailure(e, audioKept: false, Core.FailureContext.ReadAloud);
            Stop();
            if (shown.ErrorSound) Sounds.Error();
            // Only a missing or rejected key opens the settings (there is no recording to retry here).
            _notify(shown.Title, shown.Text, Toast.IconOf(shown.Icon), shown.Action == Core.FollowUp.None ? null : _showSettings);
        }
    }

    /// <summary>First audio: switch to speaking and start the device. Later chunks only grow the buffer.</summary>
    private void StartPlaybackOnce(Core.SpeechPlaybackBuffer buffer)
    {
        if (_player != null || _buffer != buffer) return;
        try
        {
            int run = _run;
            _player = new TtsPlayer(buffer);
            _player.Finished += error =>
            {
                if (run != _run) return;
                if (error != null) Core.Log.Error("Read aloud: playback stopped", error);
                else Core.Log.Info("Read aloud: finished");
                Stop();
            };
            _player.Play();
            _overlay.ShowSpeaking(buffer, () => _player?.IsPaused == true);
            SetPhase(Phase.Speaking);
        }
        catch (Exception e)
        {
            // No output device (unplugged headset, broken driver).
            Core.Log.Error("Read aloud: audio output failed", e);
            Stop();
            Sounds.Error();
            _notify("Vorlesen fehlgeschlagen", "Kein Audioausgang gefunden. Bitte Lautsprecher oder Kopfhörer prüfen.", ToolTipIcon.Error, null);
        }
    }

    private void OnCommand(ReadAloudOverlay.Command command)
    {
        switch (command)
        {
            case ReadAloudOverlay.Command.Stop:
                Core.Log.Info("Read aloud: stopped from the card");
                StopByUser();
                break;
            case ReadAloudOverlay.Command.PlayPause:
                _player?.TogglePause();
                break;
            case ReadAloudOverlay.Command.Back:
                _buffer?.SkipBy(-10);
                break;
            case ReadAloudOverlay.Command.Forward:
                _buffer?.SkipBy(10);
                break;
            case ReadAloudOverlay.Command.Speed:
                if (_buffer == null) break;
                // Mac cycleReadAloudSpeed: the new speed is also the setting for the next time.
                var next = Core.ReadAloud.NextSpeed(_buffer.Speed);
                _buffer.Speed = next;
                _settings.ReadAloudSpeed = next;
                _save();
                break;
        }
    }

    /// <summary>
    /// Mac maybeRewriteForSpeech: only with the switch on, only when the text is not plain prose (prose comes back
    /// unchanged after a 2–6 s round trip), with the chat model. Any failure reads the original.
    /// </summary>
    private async Task<string> MaybeRewriteAsync(string text, CancellationToken ct)
    {
        if (!_settings.ReadAloudSmartRewrite) return text;
        // Offline nothing may leave the PC, and the local model would add seconds to a minute (the Mac skips on-device too).
        if (_settings.OfflineMode) return text;
        var prompt = _settings.EffectiveReadAloudRewritePrompt;
        if (Core.SpeechTextSanitizer.LooksLikePlainProse(text))
        {
            Core.Log.Info("Read aloud: plain prose, no rewrite");
            return text;
        }
        // The local model would add seconds to a minute before the first word; the Mac skips on-device too (the set has none).
        var provider = _engines.Check(EngineStep.Chat).MissingKey == null ? _engines.Text(EngineStep.Chat) : null;
        if (provider == null)
        {
            Core.Log.Info($"Read aloud: no rewrite with chat engine {_settings.EffectiveChat.Engine}");
            return text;
        }
        try
        {
            var rewritten = (await provider.CompleteTextAsync(prompt, text, null, ct)).Trim();
            if (rewritten.Length == 0) return text;
            if (!Core.ReadAloud.RewriteStaysWithinLengthBudget(rewritten, text))
            {
                Core.Log.Info($"Read aloud: rewrite discarded, {text.Length} → {rewritten.Length} chars is too long");
                return text;
            }
            Core.Log.Info($"Read aloud: rewrote {text.Length} → {rewritten.Length} chars");
            return rewritten;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            Core.Log.Error($"Read aloud: rewrite failed ({e.GetType().Name}), reading the original");
            return text;
        }
    }

    private string? MissingKeyMessage(Core.TtsModel model) => _settings.MissingKeyProvider(model.Provider switch
    {
        Core.TtsProvider.Gemini => Core.Engine.Gemini,
        Core.TtsProvider.OpenAI => Core.Engine.OpenAI,
        _ => Core.Engine.Local, // Windows voices: no key
    }) switch
    {
        "Gemini" => "Trag unter Einstellungen → Konten deinen Google-API-Schlüssel ein, um Vorlesen zu nutzen.",
        "OpenAI" => "Trag unter Einstellungen → Konten deinen OpenAI-API-Schlüssel ein, um Vorlesen zu nutzen, oder wähle unter "
            + "Einstellungen → Vorlesen ein anderes Sprachmodell.",
        _ => null,
    };

    private void SetPhase(Phase phase)
    {
        if (_phase == phase) return;
        _phase = phase;
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        StateChanged = null;
        Stop();
        _overlay.Dispose();
    }
}
