namespace WhisperShortcut.UiTests;

/// <summary>The mixing step of the meeting recording, without opening a device.</summary>
public sealed class MeetingAudioCaptureTests
{
    /// <summary>
    /// The output device disappears: the loopback is dead, but up to a second it already captured is still queued.
    /// Those are the last words of the other side; they belong into the recording.
    /// </summary>
    [Fact]
    public void Audio_captured_before_the_loopback_died_still_reaches_the_recording()
    {
        var recorded = new List<short>();
        var capture = new MeetingAudioCapture(null, mixSystemAudio: true, samples => recorded.AddRange(samples));
        Assert.False(capture.SystemAudioActive); // no running loopback, as after its death
        capture.QueuedSystemAudio.Push(Enumerable.Repeat(0.5f, 1200).ToArray());

        capture.OnMicData(new byte[1600], 1600); // 800 samples = 50 ms of a silent microphone
        capture.OnMicData(new byte[1600], 1600);
        capture.OnMicData(new byte[1600], 1600);

        Assert.Equal(2400, recorded.Count);
        Assert.All(recorded.Take(1200), s => Assert.InRange(s, (short)16000, (short)16500));
        Assert.All(recorded.Skip(1200), s => Assert.Equal(0, s));
        Assert.Equal(0, capture.QueuedSystemAudio.Count);
    }
}
