using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace WhisperShortcut.Core;

/// <summary>Test microphone for the Dev instance: a WAV dropped into a watched folder replaces the real microphone once.</summary>
public static class TestMicrophone
{
    /// <summary>Environment variable naming the watched folder.</summary>
    public const string EnvVar = "WSW_TEST_MIC_DIR";

    /// <summary>File name that is picked up by the next recording.</summary>
    public const string NextFileName = "next.wav";

    /// <summary>Folder to watch, or null: only for the Dev instance and only when the value is not blank. Full path.</summary>
    public static string? DirectoryFor(AppIdentity identity, string? envValue) =>
        identity.IsDev && !string.IsNullOrWhiteSpace(envValue) ? Path.GetFullPath(envValue.Trim()) : null;

    /// <summary>
    /// If <c>next.wav</c> exists in <paramref name="dir"/>, renames it to <c>used-yyyyMMdd-HHmmss-fff.wav</c>
    /// (suffix -1, -2 … on a clash) and returns the new path; otherwise null. Never throws.
    /// </summary>
    public static string? TakeNext(string dir, DateTime now)
    {
        try
        {
            var next = Path.Combine(dir, NextFileName);
            if (!File.Exists(next)) return null;
            var stem = "used-" + now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var target = Path.Combine(dir, stem + ".wav");
            for (var i = 1; File.Exists(target); i++) target = Path.Combine(dir, $"{stem}-{i}.wav");
            File.Move(next, target);
            return target;
        }
        catch (Exception e)
        {
            Log.Warn($"TEST-MIC: cannot take {NextFileName} ({e.GetType().Name})");
            return null;
        }
    }
}

/// <summary>Hands out a 16 kHz mono source in real-time steps, then digital silence. Pure, so it can be tested without a clock.</summary>
public sealed class PacedPcm
{
    private const int MaxChunk = 160_000; // 10 s: a stalled timer must not allocate huge arrays
    private readonly short[] _source;

    /// <summary>Creates the pacer over 16 kHz mono samples.</summary>
    public PacedPcm(short[] source) => _source = source;

    /// <summary>Samples per second.</summary>
    public int SampleRate => 16000;

    /// <summary>Samples handed out so far.</summary>
    public long Delivered { get; private set; }

    /// <summary>Length of the source in seconds.</summary>
    public double SourceSeconds => _source.Length / 16000.0;

    /// <summary>Returns the samples from <see cref="Delivered"/> up to <paramref name="targetSamples"/> (zeros after the source ends).</summary>
    public short[] AdvanceTo(long targetSamples)
    {
        if (targetSamples <= Delivered) return Array.Empty<short>();
        var count = (int)Math.Min(targetSamples - Delivered, MaxChunk);
        var result = new short[count];
        if (Delivered < _source.Length)
            _source.AsSpan((int)Delivered, (int)Math.Min(count, _source.Length - Delivered)).CopyTo(result);
        Delivered += count;
        return result;
    }

    /// <summary>Decodes a 16-bit PCM WAV to 16 kHz mono samples (linear resampling when needed).</summary>
    public static short[] Load16kMono(byte[] wav)
    {
        if (Wav.TryGetPcm16(wav, out var pcm) && pcm.SampleRate == 16000 && pcm.Channels == 1)
        {
            var n = pcm.DataLength / 2;
            var direct = new short[n];
            for (var i = 0; i < n; i++) direct[i] = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(pcm.DataOffset + i * 2, 2));
            return direct;
        }
        var src = Wav.ReadMonoFloat(wav, out var rate);
        var outLen = (int)(src.Length * 16000L / rate);
        var res = new short[outLen];
        for (var i = 0; i < outLen; i++)
        {
            var pos = i * (double)rate / 16000;
            var i0 = (int)pos;
            var i1 = Math.Min(i0 + 1, src.Length - 1);
            var v = src[i0] + (src[i1] - src[i0]) * (float)(pos - i0);
            res[i] = (short)Math.Clamp((int)MathF.Round(v * 32768f), short.MinValue, short.MaxValue);
        }
        return res;
    }
}

/// <summary>Plays a WAV in real time as if it were the microphone, then silence until stopped. Test use only.</summary>
public sealed class PacedWavAudioSource : IAudioSource, IDisposable
{
    private readonly PacedPcm _pcm;
    private readonly TimeSpan _maxDuration;
    private readonly object _gate = new();
    private readonly List<short> _all = new();
    private readonly Stopwatch _clock = new();
    private System.Threading.Timer? _timer;
    private volatile float _level;
    private int _peak;
    private bool _limitHit;
    private bool _done;

    /// <summary>Reads <paramref name="wavPath"/>; throws when it is not a readable 16-bit PCM WAV.</summary>
    public PacedWavAudioSource(string wavPath, TimeSpan maxDuration)
    {
        _pcm = new PacedPcm(PacedPcm.Load16kMono(File.ReadAllBytes(wavPath)));
        SourceSeconds = _pcm.SourceSeconds;
        _maxDuration = maxDuration;
    }

    /// <summary>Length of the played file in seconds.</summary>
    public double SourceSeconds { get; }

    /// <summary>Raised (on a background thread) once when the recording hits the maximum duration.</summary>
    public event Action? MaxDurationReached;

    /// <summary>Raised on the timer thread with (little-endian 16-bit bytes, byte count) per tick.</summary>
    public event Action<byte[], int>? PcmAvailable;

    /// <summary>Peak of the last tick, 0..1.</summary>
    public float Level => _level;

    /// <summary>Loudest sample so far, 0..1.</summary>
    public float PeakSoFar => Volatile.Read(ref _peak) / 32768f;

    /// <inheritdoc />
    public void Start()
    {
        _clock.Restart();
        _timer = new System.Threading.Timer(_ => Tick(), null, 20, 20);
    }

    private void Tick()
    {
        short[] chunk;
        bool limit = false;
        lock (_gate)
        {
            if (_done) return;
            var ms = (long)Math.Min(_clock.Elapsed.TotalMilliseconds, _maxDuration.TotalMilliseconds);
            chunk = _pcm.AdvanceTo(ms * 16);
            _all.AddRange(chunk);
            if (!_limitHit && _clock.Elapsed >= _maxDuration) _limitHit = limit = true;
        }
        if (chunk.Length > 0)
        {
            var peak = 0;
            foreach (var s in chunk) peak = Math.Max(peak, Math.Abs((int)s));
            if (peak > _peak) Volatile.Write(ref _peak, peak);
            _level = peak / 32768f;
            PcmAvailable?.Invoke(MemoryMarshal.AsBytes(chunk.AsSpan()).ToArray(), chunk.Length * 2);
        }
        if (limit) MaxDurationReached?.Invoke();
    }

    private void StopTimer()
    {
        lock (_gate) _done = true;
        using var finished = new ManualResetEvent(false);
        if (_timer?.Dispose(finished) == true) finished.WaitOne(1000);
        _timer = null;
    }

    /// <inheritdoc />
    public async Task<byte[]> StopAsync()
    {
        if (!_limitHit) await Task.Delay(TimeSpan.FromMilliseconds(200)); // same tail as the real microphone
        Tick();
        StopTimer();
        _level = 0;
        short[] samples;
        lock (_gate) samples = _all.ToArray();
        var bytes = Wav.Encode16(samples, 16000);
        Log.Info($"TEST-MIC: {bytes.Length} bytes, peak {Volatile.Read(ref _peak) * 100 / 32768} %");
        return bytes;
    }

    /// <summary>Stops without returning audio. Safe to call repeatedly.</summary>
    public void Cancel()
    {
        StopTimer();
        lock (_gate) _all.Clear();
        _level = 0;
    }

    /// <inheritdoc />
    public void Dispose() => Cancel();
}
