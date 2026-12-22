namespace WhisperShortcut.Core;

/// <summary>The one capture format every microphone path records in (the transcription pipeline expects it).</summary>
public static class CaptureFormat
{
    /// <summary>Samples per second.</summary>
    public const int SampleRate = 16000;

    /// <summary>Mono.</summary>
    public const int Channels = 1;

    /// <summary>Bits per sample.</summary>
    public const int BitsPerSample = 16;

    /// <summary>PCM bytes per second (16 kHz mono 16-bit).</summary>
    public const int BytesPerSecond = SampleRate * Channels * (BitsPerSample / 8);
}

/// <summary>Pure helpers for 16-bit PCM samples.</summary>
public static class Pcm16
{
    /// <summary>
    /// Largest absolute sample value, 0..32768. Computed in int so <see cref="short.MinValue"/>
    /// does not overflow.
    /// </summary>
    public static int Peak(ReadOnlySpan<short> samples)
    {
        var peak = 0;
        foreach (var s in samples)
        {
            var a = Math.Abs((int)s);
            if (a > peak) peak = a;
        }
        return peak;
    }
}

/// <summary>Decides whether a capture that stopped counts as a lost device.</summary>
public static class CaptureLoss
{
    /// <summary>
    /// A stop with an error is always a loss. Without an error it is a loss only when the user did not
    /// ask for it: sleep, an unplugged device or a driver reset end the capture without any exception.
    /// </summary>
    public static bool IsLost(bool hadError, bool userRequestedStop) => hadError || !userRequestedStop;
}
