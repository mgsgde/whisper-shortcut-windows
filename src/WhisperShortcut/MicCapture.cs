using System.Runtime.InteropServices;
using NAudio.Wave;
using WhisperShortcut.Core;

namespace WhisperShortcut;

/// <summary>
/// One WaveInEvent microphone capture (16 kHz mono 16-bit) shared by dictation, the meeting and the mic test,
/// so a fix to loss detection or stop handling reaches all three. <see cref="Lost"/> fires at most once.
/// </summary>
internal sealed class MicCapture : IDisposable
{
    private readonly WaveInEvent _waveIn;
    private readonly Action<byte[], int> _onData;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _lostGate = new();
    private Action? _lost;
    private bool _lostRaised;
    private System.Threading.Timer? _watch;
    private int _userStop;
    private int _disposed;
    private long _lastBufferMs;
    private int _peakSoFar;
    private volatile float _level;

    private MicCapture(WaveInEvent waveIn, Action<byte[], int> onData)
    {
        _waveIn = waveIn;
        _onData = onData;
    }

    /// <summary>
    /// Opens and starts the microphone. <paramref name="microphone"/> is the stored device name (null or "" = Windows default).
    /// <paramref name="onData"/> runs on the capture thread with (buffer, bytes); the buffer is reused, so copy what you keep.
    /// Throws <see cref="MicrophoneUnavailableException"/> when the device cannot be opened.
    /// </summary>
    public static MicCapture Open(string? microphone, int bufferMs, Action<byte[], int> onData)
    {
        // NAudio's WaveInEvent captures SynchronizationContext.Current in its constructor and posts
        // RecordingStopped to it. A caller that blocks the UI thread waiting for that event would only be
        // released by its timeout, so build it without a context: every event then runs on the capture
        // thread and consumers re-post to the UI themselves.
        WaveInEvent waveIn;
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            waveIn = new WaveInEvent
            {
                DeviceNumber = Microphones.DeviceNumber(microphone),
                WaveFormat = new WaveFormat(CaptureFormat.SampleRate, CaptureFormat.BitsPerSample, CaptureFormat.Channels),
                BufferMilliseconds = bufferMs,
            };
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        var capture = new MicCapture(waveIn, onData);
        waveIn.DataAvailable += capture.OnData;
        waveIn.RecordingStopped += (_, e) => capture.OnStopped(e.Exception);
        Volatile.Write(ref capture._lastBufferMs, Environment.TickCount64);
        try
        {
            waveIn.StartRecording();
        }
        catch (Exception e)
        {
            capture.Dispose();
            throw new MicrophoneUnavailableException(e);
        }
        // Own timer (not a UI one): the watchdog has to work while the UI thread is busy or blocked.
        capture._watch = new System.Threading.Timer(_ => capture.CheckStall(), null, 1000, 1000);
        return capture;
    }

    /// <summary>
    /// Raised once, on a background thread, when the device is gone: an error stop, a stop nobody asked for
    /// (sleep, unplug) or no buffers for <see cref="CaptureWatchdog.StallMs"/>. Never raised after <see cref="BeginUserStop"/>.
    /// A handler added after it fired is called right away.
    /// </summary>
    public event Action? Lost
    {
        add
        {
            bool replay;
            lock (_lostGate)
            {
                _lost += value;
                replay = _lostRaised;
            }
            if (replay) value?.Invoke();
        }
        remove
        {
            lock (_lostGate) _lost -= value;
        }
    }

    /// <summary>Completes when the device reported that capture ended, for whatever reason.</summary>
    public Task Stopped => _stopped.Task;

    /// <summary>Peak of the latest buffer, 0..1. Read from the UI thread, hence volatile.</summary>
    public float Level => _level;

    /// <summary>Loudest sample since <see cref="Open"/>, 0..1.</summary>
    public float PeakSoFar => Volatile.Read(ref _peakSoFar) / 32768f;

    /// <summary>Marks the coming stop as wanted, so it is never reported as <see cref="Lost"/>. Call before stopping.</summary>
    public void BeginUserStop()
    {
        Volatile.Write(ref _userStop, 1);
        var watch = Interlocked.Exchange(ref _watch, null);
        watch?.Dispose();
    }

    /// <summary>Asks the device to stop (a wanted stop); <see cref="Stopped"/> completes when it has.</summary>
    public void Stop()
    {
        BeginUserStop();
        try { _waveIn.StopRecording(); } catch { /* already stopped after a device loss */ }
    }

    /// <summary>Stops capture and releases the device. Never reports a loss.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Stop();
        // WaveIn.Dispose may wait for the capture callback, so callers must not hold a lock the callback takes.
        _waveIn.Dispose();
        _level = 0;
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        Volatile.Write(ref _lastBufferMs, Environment.TickCount64);
        var samples = MemoryMarshal.Cast<byte, short>(e.Buffer.AsSpan(0, e.BytesRecorded & ~1));
        var peak = Pcm16.Peak(samples);
        if (peak > Volatile.Read(ref _peakSoFar)) Volatile.Write(ref _peakSoFar, peak);
        _level = peak / 32768f;
        _onData(e.Buffer, e.BytesRecorded);
    }

    private void OnStopped(Exception? error)
    {
        _stopped.TrySetResult();
        if (!CaptureLoss.IsLost(error != null, Volatile.Read(ref _userStop) != 0)) return;
        if (error != null) Log.Error($"Mic: recording stopped by device error ({error.GetType().Name})");
        else Log.Error("Mic: recording stopped unexpectedly (device change or sleep)");
        RaiseLost();
    }

    private void CheckStall()
    {
        if (Volatile.Read(ref _userStop) != 0) return;
        if (!CaptureWatchdog.IsStalled(Volatile.Read(ref _lastBufferMs), Environment.TickCount64)) return;
        Log.Error("Mic: no audio buffers for 3 s (device lost, sleep or driver stop)");
        RaiseLost();
    }

    private void RaiseLost()
    {
        Action? handlers;
        lock (_lostGate)
        {
            if (_lostRaised) return;
            _lostRaised = true;
            handlers = _lost;
        }
        handlers?.Invoke();
    }
}
