using System.Runtime.InteropServices;

namespace WhisperShortcut;

/// <summary>
/// Owns everything the offline mode needs at runtime: the downloads (so they keep running when the
/// settings window closes), the loaded Parakeet model and the local llama-server process.
/// Lives as long as the tray app.
/// </summary>
internal sealed class OfflineEngine : IDisposable
{
    /// <summary>The local language model's server stops after this long without a request and frees its RAM.</summary>
    private static readonly TimeSpan LlmIdleTimeout = TimeSpan.FromMinutes(15);

    private readonly Core.Settings _settings;
    private readonly HttpClient _http = Core.NetworkPolicy.CreateDownloadClient(Timeout.InfiniteTimeSpan);
    private readonly HttpClient _llmHttp = Core.NetworkPolicy.CreateApiClient();
    private readonly Core.ModelDownloader _downloader;
    private readonly Core.LocalLlmClient _llm;
    private readonly KillOnCloseJob _job = new();
    private readonly System.Windows.Forms.Timer _idleTimer = new() { Interval = 60_000 };
    private readonly SemaphoreSlim _parakeetLock = new(1, 1);

    private volatile Core.ParakeetTranscriber? _parakeet;
    private int _hotwordsLoads;
    private int _reloadRequested;
    private int _reloadRunning;
    private readonly object _llmGate = new();
    private Core.LlamaServerHost? _server;
    private string? _serverModelId;
    private bool _llmClosed;
    private Download? _download;

    public OfflineEngine(Core.Settings settings)
    {
        _settings = settings;
        _downloader = new Core.ModelDownloader(_http);
        _llm = new Core.LocalLlmClient(_llmHttp);
        _idleTimer.Tick += (_, _) =>
        {
            Core.LlamaServerHost? server;
            lock (_llmGate) server = _server;
            server?.StopIfIdle(LlmIdleTimeout);
        };
        _idleTimer.Start();
    }

    public static Architecture Arch => RuntimeInformation.ProcessArchitecture;

    /// <summary>Physical RAM of this PC, for the model recommendation.</summary>
    public static long TotalRam => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    public Core.LocalLlm SelectedLlm => Core.OfflineCatalog.LlmById(_settings.OfflineLlmId);

    public static bool SpeechInstalled => Core.ModelDownloader.IsInstalled(Core.OfflineCatalog.Parakeet);

    /// <summary>
    /// True once llama-server died with an illegal instruction on this PC (e.g. Apple M1 under Parallels).
    /// Remembered in a file, so the next attempt says so at once instead of loading for minutes and crashing again.
    /// </summary>
    public static bool LlmUnsupportedCpu => File.Exists(UnsupportedCpuMarker);

    private static string UnsupportedCpuMarker => Path.Combine(Core.OfflineCatalog.Root, "llm-unsupported-cpu.txt");

    /// <summary>Remembers that the GPU start failed, so the next start goes to the CPU at once.</summary>
    private static Core.LlmGpuFallbackMarker GpuFallbackMarker => new(Path.Combine(Core.OfflineCatalog.Root, "llm-gpu-fallback.txt"));

    public static bool LlmInstalled(Core.LocalLlm llm) =>
        Core.ModelDownloader.IsInstalled(llm.Component)
        && Core.ModelDownloader.IsInstalled(Core.OfflineCatalog.LlamaServer(Arch));

    // ---------------- downloads ----------------

    /// <summary>The running download, if any. Only one at a time: two parallel multi-GB downloads only slow each other down.</summary>
    public Download? CurrentDownload => _download;

    /// <summary>The last download that ended, kept so the settings can show why it failed.</summary>
    public Download? LastFinished { get; private set; }

    /// <summary>Raised on the UI thread whenever a download starts, progresses, finishes or fails.</summary>
    public event Action? DownloadChanged;

    /// <summary>Downloads the speech model, or the llama.cpp program plus the given language model.</summary>
    public void StartDownload(string id, IReadOnlyList<Core.OfflineComponent> components)
    {
        if (_download != null) return;
        var download = new Download(id, components);
        _download = download;
        LastFinished = null;
        var ui = SynchronizationContext.Current;
        void Changed() => ui?.Post(_ => DownloadChanged?.Invoke(), null);

        long total = Math.Max(1, components.Sum(c => c.Files.Sum(f => f.Size)));
        _ = Task.Run(async () =>
        {
            long done = 0;
            try
            {
                foreach (var c in components)
                {
                    if (Core.ModelDownloader.IsInstalled(c)) { done += c.Files.Sum(f => f.Size); continue; }
                    long size = c.Files.Sum(f => f.Size);
                    long before = done;
                    // The downloader reports per 80 KB buffer; the UI needs one update per percent (or 250 ms)
                    // and must never see the bar move backwards (a restarted file reports 0 again).
                    int lastPercent = -1;
                    long lastTick = 0;
                    var progress = new Progress<double>(p =>
                    {
                        var fraction = Math.Max(download.Fraction, (before + p * size) / total);
                        var percent = (int)(fraction * 100);
                        var now = Environment.TickCount64;
                        if (percent == lastPercent && now - lastTick < 250) return;
                        lastPercent = percent;
                        lastTick = now;
                        download.Fraction = fraction;
                        Changed();
                    });
                    await _downloader.DownloadAsync(c, progress, download.Cancel.Token).ConfigureAwait(false);
                    done += size;
                }
                download.Fraction = 1;
            }
            catch (OperationCanceledException)
            {
                Core.Log.Info($"Download {id} cancelled");
            }
            catch (Exception e)
            {
                Core.Log.Error($"Download {id} failed", e);
                download.Error = e is Core.OfflineDownloadException ? e.Message : "Download fehlgeschlagen. Details im Protokoll.";
            }
            finally
            {
                ui?.Post(_ =>
                {
                    _download = null;
                    download.Finished = true;
                    LastFinished = download;
                    DownloadChanged?.Invoke();
                    download.Cancel.Dispose();
                }, null);
            }
        });
        DownloadChanged?.Invoke();
    }

    /// <summary>Removes a downloaded model; unloads it first so Windows lets go of the files.</summary>
    public void Delete(Core.OfflineComponent component)
    {
        if (Core.AppIdentity.Current.IsDev) throw new InvalidOperationException(Core.AppIdentity.OfflineDeleteLockedReason); // before unloading anything
        if (component == Core.OfflineCatalog.Parakeet)
        {
            _parakeetLock.Wait();
            try
            {
                _parakeet?.Dispose();
                _parakeet = null;
            }
            finally { _parakeetLock.Release(); }
        }
        else
        {
            StopServer();
        }
        Core.ModelDownloader.Delete(component);
    }

    // ---------------- inference ----------------

    /// <summary>Loads Parakeet in the background (app start with local speech recognition), so the first dictation does not wait 3 s.</summary>
    public void Prewarm()
    {
        if (_settings.EffectiveSpeechEngine != Core.Engine.Local || !SpeechInstalled) return;
        _ = Task.Run(async () =>
        {
            try { await LoadParakeetAsync().ConfigureAwait(false); }
            catch (Exception e) { Core.Log.Error("Parakeet prewarm failed", e); }
        });
    }

    /// <summary>
    /// Hands the speech gate this engine's downloader (own folder, own marker). Loads nothing: Silero is
    /// fetched on first cloud use (Mac R240).
    /// </summary>
    public void ConfigureSpeechGate(Func<bool> offlineMode) => Core.SpeechActivityGate.Configure(_downloader, offlineMode);

    /// <summary>
    /// Starts fetching and loading the Silero VAD in the background, the way the first cloud dictation does
    /// (the smoke run calls it before it waits). Nothing with the kill switch or offline mode. Never waits.
    /// </summary>
    public void PrepareSpeechGate() => Core.SpeechActivityGate.Prepare();

    /// <summary>Starts the language model while the user is still speaking the instruction.</summary>
    public void PrewarmLlm()
    {
        if (!LlmInstalled(SelectedLlm) || LlmUnsupportedCpu) return;
        _ = Task.Run(async () =>
        {
            try { await EnsureServerAsync(CancellationToken.None).ConfigureAwait(false); }
            catch (Exception e) { Core.Log.Error("LLM prewarm failed", e); }
        });
    }

    /// <summary>Speech to text with Parakeet. Throws <see cref="Core.OfflineNotReadyException"/> if the model is missing.</summary>
    public async Task<string> TranscribeAsync(byte[] wav, CancellationToken ct)
    {
        if (!SpeechInstalled) throw new Core.OfflineNotReadyException("Die Offline-Spracherkennung ist noch nicht geladen.");
        // Decoding cannot be interrupted; a cancel just drops the result (a minute of audio takes ~1 s).
        var text = await WithParakeetAsync(parakeet => parakeet.Transcribe(wav)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        // Parakeet sometimes glues a comma to the next word; the Mac spaces it in every output.
        return Core.ParakeetPunctuationTiming.SpacingGluedCommas(text);
    }

    /// <summary>
    /// The one Parakeet decode: with "Only when spoken" the text keeps the model's marks only where the token timings show
    /// speech time behind them (<see cref="TranscribeSpokenMarksAsync"/>) and is timed whatever the timings said; otherwise
    /// the plain text (<see cref="TranscribeAsync(byte[], CancellationToken)"/>). <c>TimedMarks</c> tells the finisher which it got.
    /// </summary>
    public async Task<(string Text, bool TimedMarks)> DecodeAsync(byte[] wav, Core.PunctuationMode mode, CancellationToken ct)
    {
        if (mode != Core.PunctuationMode.SpokenOnly) return (await TranscribeAsync(wav, ct), false);
        var (text, _) = await TranscribeSpokenMarksAsync(wav, ct);
        return (text, true);
    }

    /// <summary>
    /// Speech to text for "Only when spoken" punctuation: the text with the marks Parakeet guessed removed
    /// by token timing. Timed is false when no usable timings came back; the text is then
    /// <see cref="Core.ParakeetPunctuationTiming.FallbackWithoutTiming"/> (commas, "?" and "!" stay).
    /// </summary>
    public async Task<(string Text, bool Timed)> TranscribeSpokenMarksAsync(byte[] wav, CancellationToken ct)
    {
        if (!SpeechInstalled) throw new Core.OfflineNotReadyException("Die Offline-Spracherkennung ist noch nicht geladen.");
        var decode = await WithParakeetAsync(parakeet => parakeet.TranscribeDetailed(wav)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var text = Core.ParakeetPunctuationTiming.KeepSpokenMarks(decode.Text, decode.Tokens, decode.AudioSeconds, out var timed);
        return (text, timed);
    }

    /// <summary>Selection + spoken instruction (already transcribed) to the local language model.</summary>
    public Task<string> PromptAsync(string? selection, string instruction, string? customSystemPrompt, CancellationToken ct, TimeSpan? deadline = null) =>
        CompleteAsync(Core.DictatePromptText.SystemPrompt(customSystemPrompt),
            Core.DictatePromptText.LocalUserTurn(selection, instruction), 4096, ct, deadline);

    /// <summary>A complete system prompt and user turn to the local language model, answer limited to <paramref name="maxTokens"/>.</summary>
    public async Task<string> CompleteAsync(string systemPrompt, string userText, int maxTokens, CancellationToken ct, TimeSpan? deadline = null)
    {
        if (!LlmInstalled(SelectedLlm)) throw new Core.OfflineNotReadyException("Das Offline-Sprachmodell ist noch nicht geladen.");
        if (LlmUnsupportedCpu) throw new Core.LocalLlmException(Core.LlamaServerHost.UnsupportedCpuMessage);
        var server = await EnsureServerAsync(ct).ConfigureAwait(false);
        server.MarkUsed();
        // A model switch or Delete can stop the server between the start and here: start it again once.
        var baseUrl = server.BaseUrl;
        if (baseUrl == null)
        {
            server = await EnsureServerAsync(ct).ConfigureAwait(false);
            baseUrl = server.BaseUrl ?? throw new Core.LocalLlmException("Das Sprachmodell wurde beendet. Bitte noch einmal versuchen.");
        }
        try
        {
            var answer = await _llm.CompleteAsync(baseUrl, systemPrompt, userText, ct, maxTokens, deadline).ConfigureAwait(false);
            server.MarkUsed();
            return answer;
        }
        catch (Core.LocalLlmException e)
        {
            // Give the process a moment to report its exit code; it dies while answering. A lost connection makes that likely.
            var lostConnection = e.InnerException is HttpRequestException or IOException;
            await server.WaitForExitAsync(TimeSpan.FromMilliseconds(lostConnection ? 3000 : 500)).ConfigureAwait(false);
            if (server.CrashedOnUnsupportedCpu)
            {
                RememberUnsupportedCpu();
                throw new Core.LocalLlmException(Core.LlamaServerHost.UnsupportedCpuMessage, e);
            }
            // Only a dead GPU process counts. A connection error with a running server stays an ordinary error.
            if (!server.SwitchToCpuIfCrashed(baseUrl)) throw;
        }
        // The GPU server died under this request: start on CPU and ask once more.
        ct.ThrowIfCancellationRequested();
        server = await EnsureServerAsync(ct).ConfigureAwait(false);
        server.MarkUsed();
        baseUrl = server.BaseUrl ?? throw new Core.LocalLlmException("Das Sprachmodell wurde beendet. Bitte noch einmal versuchen.");
        var retried = await _llm.CompleteAsync(baseUrl, systemPrompt, userText, ct, maxTokens, deadline).ConfigureAwait(false);
        server.MarkUsed();
        return retried;
    }

    private static void RememberUnsupportedCpu()
    {
        Core.Log.Error("llama-server crashed with an illegal instruction: this CPU cannot run the llama.cpp build");
        try { File.WriteAllText(UnsupportedCpuMarker, $"llama-server crashed with 0xC000001D on {DateTime.Now:yyyy-MM-dd HH:mm}. Delete this file to try again.\r\n"); }
        catch (Exception m) { Core.Log.Error("Could not write the unsupported-CPU marker", m); }
    }

    /// <summary>Model folder and thread count shared by the first load and a glossary reload.</summary>
    private readonly record struct ParakeetLoadSpec(string Directory, int Threads);

    private static ParakeetLoadSpec ParakeetSpec() => new(
        Path.Combine(Core.OfflineCatalog.Root, Core.OfflineCatalog.Parakeet.Directory),
        // Half the cores: decoding stays fast and Word keeps responding while it runs.
        Math.Clamp(Environment.ProcessorCount / 2, 1, 8));

    /// <summary>
    /// Runs <paramref name="work"/> on the loaded model. A glossary reload may dispose the instance
    /// between the fetch and the call; the disposed one is tried again on the instance that replaced it.
    /// </summary>
    private async Task<T> WithParakeetAsync<T>(Func<Core.ParakeetTranscriber, T> work)
    {
        var parakeet = await LoadParakeetAsync().ConfigureAwait(false);
        return await Task.Run(async () =>
        {
            try { return work(parakeet); }
            catch (ObjectDisposedException)
            {
                var current = await LoadParakeetAsync().ConfigureAwait(false);
                return work(current);
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<Core.ParakeetTranscriber> LoadParakeetAsync()
    {
        if (_parakeet != null) return _parakeet;
        await _parakeetLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_parakeet != null) return _parakeet;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var spec = ParakeetSpec();
            var terms = Core.ParakeetHotwords.FromGlossary(_settings.Glossary);
            var loaded = await Task.Run(() => LoadWithHotwords(spec.Directory, spec.Threads, terms)).ConfigureAwait(false);
            _parakeet = loaded;
            Core.Log.Info($"Parakeet loaded in {sw.ElapsedMilliseconds} ms ({spec.Threads} threads, {terms.Count} glossary terms)");
            return loaded;
        }
        finally { _parakeetLock.Release(); }
    }

    // Per instance (not in the shared models folder): the cleanup below deletes every hotwords file in this folder,
    // which would pull the file out from under the other instance, and both count their files from 1.
    private static string HotwordsDir => Path.Combine(Core.AppData.LocalFolder, "parakeet-hotwords");

    private Core.ParakeetTranscriber LoadWithHotwords(string dir, int threads, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0) return Core.ParakeetTranscriber.Load(dir, threads);
        // Own file per load: an older instance may still be reading its hotwords file.
        var name = $"hotwords-{Interlocked.Increment(ref _hotwordsLoads)}.txt";
        var loaded = Core.ParakeetTranscriber.Load(dir, threads, terms, HotwordsDir, name);
        try
        {
            foreach (var old in Directory.EnumerateFiles(HotwordsDir, "hotwords-*.txt"))
                if (!string.Equals(Path.GetFileName(old), name, StringComparison.Ordinal))
                    try { File.Delete(old); } catch { /* still open or locked: next load cleans up */ }
        }
        catch { /* best effort */ }
        return loaded;
    }

    /// <summary>
    /// Call after the Glossary changed. Parakeet bakes the terms in at load time, so a changed list
    /// loads a new instance in the background and swaps it in; dictation keeps using the old one meanwhile.
    /// Does nothing while no instance is loaded (the next load reads the Glossary anyway).
    /// </summary>
    public void GlossaryChanged()
    {
        if (_parakeet == null) return;
        Volatile.Write(ref _reloadRequested, 1);
        if (Interlocked.CompareExchange(ref _reloadRunning, 1, 0) != 0) return; // the running loop re-checks
        _ = Task.Run(async () =>
        {
            try
            {
                while (Interlocked.Exchange(ref _reloadRequested, 0) == 1)
                    await ReloadParakeetForGlossaryAsync().ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref _reloadRunning, 0);
                // A request that arrived after the last check must not be lost.
                if (Volatile.Read(ref _reloadRequested) == 1) GlossaryChanged();
            }
        });
    }

    private async Task ReloadParakeetForGlossaryAsync()
    {
        try
        {
            await _parakeetLock.WaitAsync().ConfigureAwait(false);
            try
            {
                var old = _parakeet;
                if (old == null) return;
                var terms = Core.ParakeetHotwords.FromGlossary(_settings.Glossary);
                if (old.Hotwords.SequenceEqual(terms, StringComparer.Ordinal)) return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var spec = ParakeetSpec();
                var fresh = await Task.Run(() => LoadWithHotwords(spec.Directory, spec.Threads, terms)).ConfigureAwait(false);
                _parakeet = fresh;
                old.Dispose(); // waits for a running Transcribe; later callers retry on the new instance
                Core.Log.Info($"Parakeet reloaded for glossary ({terms.Count} terms) in {sw.ElapsedMilliseconds} ms");
            }
            finally { _parakeetLock.Release(); }
        }
        catch (Exception e) { Core.Log.Error("Parakeet reload for glossary failed; keeping the old instance", e); }
    }

    private async Task<Core.LlamaServerHost> EnsureServerAsync(CancellationToken ct)
    {
        while (true)
        {
            Core.LlamaServerHost? retiring = null;
            lock (_llmGate)
            {
                var llm = SelectedLlm;
                if (_server != null && _serverModelId != llm.Id)
                {
                    retiring = _server;
                    _server = null;
                    _serverModelId = null;
                }
            }
            if (retiring != null)
            {
                DisposeHost(retiring);
                continue;
            }

            Core.LlamaServerHost server;
            lock (_llmGate)
            {
                // The app is quitting or resetting: a server started now would outlive it.
                if (_llmClosed) throw new Core.LocalLlmException("Das Sprachmodell wurde beendet. Bitte noch einmal versuchen.");
                var llm = SelectedLlm;
                if (_server != null && _serverModelId != llm.Id) continue;
                if (_server == null)
                {
                    var exe = Core.OfflineCatalog.LlamaServerExe(Arch);
                    PlaceVcRuntime(Path.GetDirectoryName(exe)!);
                    var file = Path.GetFileName(llm.GgufPath);
                    var version = UpdateService.CurrentVersion;
                    var remembered = GpuFallbackMarker.Matches(version, file);
                    var adapters = DisplayAdapters.Names();
                    var slowGpu = Core.LlmGpuChoice.PrefersCpu(adapters);
                    Core.Log.Info($"Display adapters: {string.Join(", ", adapters)}");
                    _server = new Core.LlamaServerHost(exe, llm.GgufPath, _job.Assign,
                        remembered || slowGpu ? Core.LlamaStartMode.Cpu : Core.LlamaStartMode.Auto,
                        remembered ? Core.LlamaStartReason.Remembered : slowGpu ? Core.LlamaStartReason.SlowGpu : Core.LlamaStartReason.Default,
                        () => GpuFallbackMarker.Write(version, file));
                    _serverModelId = llm.Id;
                }
                server = _server;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool wasRunning = server.IsRunning;
            Task start;
            lock (_llmGate)
            {
                if (!ReferenceEquals(_server, server)) continue;
                start = server.EnsureStartedAsync(ct);
            }
            var started = false;
            try
            {
                await start.ConfigureAwait(false);
                started = true;
            }
            catch (Core.UnsupportedCpuException)
            {
                // Crashed while loading, before any request: remember it too, so the next try fails at once.
                RememberUnsupportedCpu();
                throw;
            }
            catch (ObjectDisposedException)
            {
                // Stop disposed the host, or an idle stop ended this start, while the poll loop was running.
            }
            lock (_llmGate)
            {
                if (started && ReferenceEquals(_server, server) && _serverModelId == SelectedLlm.Id)
                {
                    if (!wasRunning) Core.Log.Info($"llama-server ready with {_serverModelId} after {sw.ElapsedMilliseconds} ms");
                    return server;
                }
                // Cleared by Stop/Delete: do not start another host in this call.
                if (_server == null)
                    throw new Core.LocalLlmException("Das Sprachmodell wurde beendet. Bitte noch einmal versuchen.");
            }
        }
    }

    private static void DisposeHost(Core.LlamaServerHost host)
    {
        try { host.Dispose(); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// Copies the VC++ runtime DLLs embedded in this exe next to llama-server.exe (Windows looks there
    /// first). Without them llama-server dies at load time on PCs that never installed the VC++ redistributable.
    /// </summary>
    private static void PlaceVcRuntime(string dir)
    {
        const string prefix = "WhisperShortcut.vcruntime.";
        var asm = typeof(OfflineEngine).Assembly;
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var target = Path.Combine(dir, name[prefix.Length..]);
            if (File.Exists(target)) continue;
            try
            {
                using var src = asm.GetManifestResourceStream(name)!;
                using var dst = File.Create(target + ".part");
                src.CopyTo(dst);
                dst.Close();
                File.Move(target + ".part", target);
                Core.Log.Info($"Placed {Path.GetFileName(target)} beside llama-server");
            }
            catch (Exception e) { Core.Log.Error($"Could not place {Path.GetFileName(target)}", e); }
        }
    }

    /// <summary>True while the language model is loaded, so the tray can say "Sprachmodell wird geladen" only when it is not.</summary>
    public bool LlmReady
    {
        get { lock (_llmGate) return _server?.IsRunning == true && _serverModelId == SelectedLlm.Id; }
    }

    private void StopServer()
    {
        Core.LlamaServerHost? old;
        lock (_llmGate)
        {
            old = _server;
            _server = null;
            _serverModelId = null;
        }
        // At once, also while the model is still loading: closing the job first would kill the process, and the start
        // would take that for a failed GPU start and retry on CPU, outside the job.
        if (old != null) DisposeHost(old);
    }

    public void Dispose()
    {
        _idleTimer.Dispose();
        _download?.Cancel.Cancel();
        lock (_llmGate) _llmClosed = true;
        StopServer();
        _parakeet?.Dispose();
        _job.Dispose();
        _http.Dispose();
        _llmHttp.Dispose();
    }

    internal sealed class Download
    {
        public Download(string id, IReadOnlyList<Core.OfflineComponent> components) { Id = id; Components = components; }
        public string Id { get; }
        public IReadOnlyList<Core.OfflineComponent> Components { get; }
        public double Fraction { get; set; }
        public string? Error { get; set; }
        public bool Finished { get; set; }
        public CancellationTokenSource Cancel { get; } = new();
    }
}

/// <summary>
/// Windows job object with KILL_ON_JOB_CLOSE: llama-server is assigned to it, so it dies with the app
/// even when the app is killed in Task Manager or crashes. Otherwise a 6 GB process would stay behind.
/// </summary>
internal sealed class KillOnCloseJob : IDisposable
{
    private readonly object _gate = new();
    private IntPtr _handle;
    private bool _closed;

    public KillOnCloseJob()
    {
        _handle = NativeMethods.CreateJobObject(IntPtr.Zero, null);
        if (_handle == IntPtr.Zero) { Core.Log.Error($"CreateJobObject failed ({Marshal.GetLastWin32Error()})"); return; }
        var info = new NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        int size = Marshal.SizeOf(info);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!NativeMethods.SetInformationJobObject(_handle, NativeMethods.JobObjectExtendedLimitInformation, ptr, (uint)size))
                Core.Log.Error($"SetInformationJobObject failed ({Marshal.GetLastWin32Error()})");
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    /// <summary>
    /// Ties the process to the app; throws when that fails, and the caller kills it. Without a job at all (Windows
    /// refused to create one, logged at start) the server still runs, only its cleanup after a crash of the app is missing.
    /// </summary>
    public void Assign(System.Diagnostics.Process process)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (_handle == IntPtr.Zero) return;
            if (!NativeMethods.AssignProcessToJobObject(_handle, process.Handle))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            if (_handle != IntPtr.Zero) NativeMethods.CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
