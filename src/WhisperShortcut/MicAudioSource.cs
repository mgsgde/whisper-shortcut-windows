using NAudio.Wave;

namespace WhisperShortcut;

/// <summary>
/// Records the chosen microphone (see <see cref="Microphones.DeviceNumber"/>; empty = the Windows
/// default, WAVE_MAPPER -1, not device 0) as 16 kHz mono 16-bit into an in-memory WAV. Stops itself at <see cref="MaxDuration"/>.
/// When a checkpoint mode is set, PCM is also spilled to
/// <see cref="Core.RecordingCheckpoint"/> so a crash does not lose the take.
/// </summary>
internal sealed class MicAudioSource : Core.IAudioSource
{
    /// <summary>Dictation can run this long; the recording is split into chunks before it is sent.</summary>
    public static readonly TimeSpan DictateLimit = Core.TakeProfile.DictateLimit;

    /// <summary>Dictate Prompt sends the audio inline in one request, so it stays at 5 minutes.</summary>
    public static readonly TimeSpan PromptLimit = Core.TakeProfile.PromptLimit;

    /// <summary>
    /// How long capture keeps running after Stop, so the last word is not cut off
    /// (Mac: MenuBarController.audioTailCaptureDelay).
    /// </summary>
    public static readonly TimeSpan TailCapture = TimeSpan.FromMilliseconds(200);

    /// <summary>Raised (on a background thread) when the recording hits <see cref="MaxDuration"/>.</summary>
    public event Action? MaxDurationReached;

    /// <summary>Raised (on a background thread) when the device vanishes mid-recording (e.g. USB headset unplugged, sleep).</summary>
    public event Action? DeviceLost;

    /// <summary>Raised once when the crash-spill file can no longer be written (usually a full disk).</summary>
    public event Action? CheckpointFailed;

    /// <summary>
    /// Raised on the capture thread with (buffer, bytes) after the buffer was written to the WAV (not after the
    /// limit was hit or after stop). Subscribers must copy what they keep: the buffer is reused.
    /// </summary>
    public event Action<byte[], int>? PcmAvailable;

    private readonly WaveFormat _format = new(Core.CaptureFormat.SampleRate, Core.CaptureFormat.BitsPerSample, Core.CaptureFormat.Channels);
    private readonly object _gate = new();
    private MicCapture? _mic;
    private MemoryStream? _buffer;
    private WaveFileWriter? _writer;
    private int _finalPeak;
    private bool _limitHit;
    private Core.RecordingCheckpoint? _checkpoint;
    private int _checkpointNotified;

    private readonly string? _microphone;
    private readonly string? _checkpointMode;

    /// <summary>
    /// Records until <paramref name="maxDuration"/>, then raises <see cref="MaxDurationReached"/>.
    /// <paramref name="microphone"/> is the stored device name; null or "" = Windows default.
    /// <paramref name="checkpointMode"/> is "Dictate" or "Prompt" when the take should survive a crash.
    /// </summary>
    public MicAudioSource(TimeSpan maxDuration, string? microphone = null, string? checkpointMode = null)
    {
        MaxDuration = maxDuration;
        _microphone = microphone;
        _checkpointMode = checkpointMode;
    }

    /// <summary>Stops the recording on its own once this time is reached.</summary>
    public TimeSpan MaxDuration { get; }

    /// <summary>
    /// Peak of the most recent capture buffer, 0..1. The overlay timer reads it every 50 ms
    /// from the UI thread while capture writes it, so the backing field is volatile.
    /// </summary>
    public float Level => _mic?.Level ?? 0;

    /// <summary>Loudest sample since <see cref="Start"/>, as 0..1. The overlay uses it to notice a blocked microphone.</summary>
    public float PeakSoFar => _mic?.PeakSoFar ?? Volatile.Read(ref _finalPeak) / 32768f;

    public void Start()
    {
        // 90 s at 16 kHz mono: typical dictations fit without MemoryStream doubling copies.
        _buffer = new MemoryStream(Core.CaptureFormat.BytesPerSecond * 90 + 64);
        _writer = new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(_buffer), _format);
        Volatile.Write(ref _finalPeak, 0);
        _limitHit = false;
        _checkpointNotified = 0;
        if (!string.IsNullOrEmpty(_checkpointMode))
            _checkpoint = Core.RecordingCheckpoint.TryBegin(Core.RecordingCheckpoint.DefaultDirectory, _checkpointMode);
        try
        {
            // 20 ms: Stop waits for the last buffer, so this is ~30 ms less tail than 50 ms and is still safe for WinMM.
            _mic = MicCapture.Open(_microphone, 20, OnData);
        }
        catch
        {
            _checkpoint?.Discard();
            _checkpoint = null;
            _writer?.Dispose();
            _writer = null;
            _buffer = null;
            throw;
        }
        _mic.Lost += () => DeviceLost?.Invoke();
    }

    private void OnData(byte[] buffer, int bytes)
    {
        bool limit = false;
        bool checkpointFailed = false;
        lock (_gate)
        {
            if (_writer == null || _limitHit) return;
            _writer.Write(buffer, 0, bytes);
            if (_checkpoint != null && !_checkpoint.TryAppend(buffer.AsSpan(0, bytes))
                && Interlocked.Exchange(ref _checkpointNotified, 1) == 0)
                checkpointFailed = true;
            if (_writer.TotalTime >= MaxDuration)
            {
                _limitHit = true;
                limit = true;
            }
        }
        PcmAvailable?.Invoke(buffer, bytes); // outside _gate; only reached when the buffer was written
        if (checkpointFailed) CheckpointFailed?.Invoke();
        if (limit) MaxDurationReached?.Invoke();
    }

    public async Task<byte[]> StopAsync()
    {
        MicCapture? mic;
        lock (_gate)
        {
            mic = _mic;
            if (mic == null || _writer == null || _buffer == null) return Array.Empty<byte>();
        }
        mic.BeginUserStop();
        // Keep the device open briefly so the last syllable after the hotkey is still captured.
        // A max-duration stop already has everything; waiting would only add silence.
        if (!_limitHit) await Task.Delay(TailCapture);
        mic.Stop();
        await Task.WhenAny(mic.Stopped, Task.Delay(2000));
        Volatile.Write(ref _finalPeak, (int)(mic.PeakSoFar * 32768f));

        WaveFileWriter? writer;
        MemoryStream? buffer;
        Core.RecordingCheckpoint? checkpoint;
        lock (_gate)
        {
            // Drop the writer first so a late DataAvailable cannot Write after Dispose.
            writer = _writer;
            buffer = _buffer;
            checkpoint = _checkpoint;
            _mic = null;
            _writer = null;
            _buffer = null;
            _checkpoint = null;
        }
        // WaveIn.Dispose may wait for the capture callback; do not hold _gate across it.
        mic.Dispose();
        writer?.Dispose(); // writes the RIFF sizes; the stream stays open
        var bytes = buffer?.ToArray() ?? Array.Empty<byte>();
        checkpoint?.Dispose(); // keep the file until processing succeeds
        var peak = Volatile.Read(ref _finalPeak);
        Core.Log.Info($"Mic: {bytes.Length} bytes, peak {peak * 100 / 32768} %");
        // Only digital silence (peak below ~-60 dBFS, what a privacy-blocked device delivers) is a device
        // problem. A quiet room is judged by the speech gate, which says "Nichts erkannt" instead.
        // Ultra-short recordings (< 0.5 s = 16000 bytes at 16 kHz mono 16-bit) are not judged.
        if (peak < 33 && bytes.Length > 44 + Core.CaptureFormat.BytesPerSecond / 2) throw new Core.AudioSilentException();
        return bytes;
    }

    /// <summary>
    /// Stops capture without returning audio. <paramref name="discardCheckpoint"/> deletes the crash
    /// spill (Esc). Leave it when the process is quitting, so the next start can recover.
    /// </summary>
    public void Cancel(bool discardCheckpoint = true)
    {
        MicCapture? mic;
        WaveFileWriter? writer;
        Core.RecordingCheckpoint? checkpoint;
        lock (_gate)
        {
            mic = _mic;
            writer = _writer;
            checkpoint = _checkpoint;
            _mic = null;
            _writer = null;
            _buffer = null;
            _checkpoint = null;
        }
        mic?.Dispose();
        writer?.Dispose();
        if (discardCheckpoint) checkpoint?.Discard();
        else checkpoint?.Dispose();
    }
}
