using System.Diagnostics;

namespace WhisperShortcut.Core;

/// <summary>
/// Silero VAD in front of cloud dictation (Mac SpeechActivityGate). A chunk that is noise or a long
/// pause used to be uploaded anyway and came back as the glossary. This drops a chunk with almost no
/// speech and trims a long quiet head or tail. It never blocks: until the model is loaded, when it
/// failed to load, for anything but 16 kHz mono 16-bit PCM, and when a trim fails, the original goes
/// out. Offline engines never come through here. The model loads on first use, not at launch (Mac
/// R240): the first cloud dictation starts the load and uploads unfiltered. Dictate Prompt uses it
/// too (Mac #611) and may wait a moment for the load.
/// </summary>
public static class SpeechActivityGate
{
    private static ModelDownloader? _downloader;
    private static Func<bool> _offlineMode = () => false;

    private static readonly OnDemandLoad<SileroVad> Model =
        new(LoadAsync, () => _downloader != null && ShouldPrepare(Enabled, _offlineMode()));

    /// <summary>How long Dictate Prompt waits for the model on first use (Mac decide(waitForLoad: 1.0)).</summary>
    public static readonly TimeSpan PromptWait = TimeSpan.FromSeconds(1);

    /// <summary>Env WSW_SPEECH_GATE=0 switches the gate off (kill switch, no Settings row; Mac: speechActivityGateEnabled).</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("WSW_SPEECH_GATE") != "0";

    /// <summary>True once the model is loaded and decisions are made.</summary>
    public static bool IsReady => Model.IsReady;

    /// <summary>Mac shouldPrepare: the kill switch and offline mode both refuse the download.</summary>
    public static bool ShouldPrepare(bool gateEnabled, bool offlineMode) => gateEnabled && !offlineMode;

    /// <summary>
    /// A Dictate press starts the load when the recording goes to a cloud speech engine, so the first dictation after
    /// start is gated too (0.7.13: Gemini answered quiet audio with glossary words). Windows only: the Mac prepares at the
    /// Dictate Prompt press alone. Local or offline never downloads.
    /// </summary>
    public static bool DictationPressLoads(Engine speechEngine, bool offlineMode) => !offlineMode && speechEngine != Engine.Local;

    /// <summary>Hands the gate its downloader and the offline switch. Downloads and loads nothing (called at launch).</summary>
    public static void Configure(ModelDownloader downloader, Func<bool> offlineMode)
    {
        _downloader = downloader;
        _offlineMode = offlineMode;
    }

    /// <summary>Starts the load in the background when allowed. Never waits, never throws.</summary>
    public static void Prepare() => Model.Start();

    // Makes sure the model file exists (downloads it once, pinned by SHA-256) and loads it. A failure is
    // logged once and the gate stays off.
    private static async Task<SileroVad> LoadAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var component = OfflineCatalog.SileroVad;
            if (!ModelDownloader.IsInstalled(component))
                await _downloader!.DownloadAsync(component, null, ct).ConfigureAwait(false);
            var path = Path.Combine(component.FullPath, component.Files[0].RelativePath);
            var vad = await Task.Run(() => SileroVad.Load(path), ct).ConfigureAwait(false);
            Log.Info($"SPEECH-GATE: Silero VAD ready ({watch.ElapsedMilliseconds} ms)");
            return vad;
        }
        catch (Exception ex)
        {
            Log.Warn($"SPEECH-GATE: Silero VAD not available, uploading as before: {ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// Applies the gate to one recording or chunk. Returns null for no speech (do not upload), the same
    /// array to upload as is, or a trimmed copy. Never throws, never waits: the first cloud dictation
    /// starts the load and still uploads unfiltered.
    /// </summary>
    public static byte[]? Apply(byte[] wav)
    {
        if (!Enabled) return wav;
        Model.Start();
        var vad = Model.ReadyValue;
        return vad == null ? wav : Apply(wav, vad.Detect);
    }

    /// <summary>
    /// For Dictate Prompt: true only when Silero decided "no speech". Off, not loaded in time, failed or
    /// unreadable audio gives false (the caller goes on as before the gate existed).
    /// </summary>
    public static async Task<bool> HearsNoSpeechAsync(byte[] wav, TimeSpan waitForLoad, CancellationToken ct)
    {
        if (!Enabled) return false;
        var vad = await Model.GetAsync(waitForLoad, ct).ConfigureAwait(false);
        if (vad == null)
        {
            Log.Info("SPEECH-GATE: Silero VAD not ready, Dictate Prompt goes on without it");
            return false;
        }
        return Apply(wav, vad.Detect) == null;
    }

    /// <summary>The gate with an injectable detector (tests run it without the model).</summary>
    internal static byte[]? Apply(byte[] wav, Func<float[], IReadOnlyList<SpeechSpan>> detect)
    {
        var watch = Stopwatch.StartNew();
        SpeechDecision decision;
        double duration;
        IReadOnlyList<SpeechSpan> segments;
        try
        {
            if (!Wav.TryGetPcm16(wav, out var pcm) || pcm.SampleRate != SileroVad.SampleRate || pcm.Channels != 1)
                return wav; // the microphone and the chunker produce 16 kHz mono; anything else keeps the old behaviour
            var samples = Wav.ReadMonoFloat(wav, out _);
            duration = (double)samples.Length / SileroVad.SampleRate;
            segments = detect(samples);
            decision = SpeechActivity.Decide(segments, duration);
        }
        catch (Exception ex)
        {
            Log.Warn($"SPEECH-GATE: could not classify audio: {ex.GetType().Name}: {ex.Message}");
            return wav;
        }

        var speech = segments.Sum(s => s.Length);
        Log.Info(FormattableString.Invariant(
            $"SPEECH-GATE: {decision.Label} (audio {duration:0.0}s, speech {speech:0.0}s, {segments.Count} segments, {watch.ElapsedMilliseconds}ms)"));

        switch (decision.Verdict)
        {
            case SpeechVerdict.NoSpeech:
                return null;
            case SpeechVerdict.Trim:
                try { return SpeechActivity.TrimWav(wav, decision.Start, decision.End); }
                catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException)
                {
                    Log.Warn($"SPEECH-GATE: trim failed, uploading the original: {ex.GetType().Name}");
                    return wav;
                }
            default:
                return wav;
        }
    }
}
