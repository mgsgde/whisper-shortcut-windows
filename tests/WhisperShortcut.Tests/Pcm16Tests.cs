using WhisperShortcut.Core;
using Xunit;

namespace WhisperShortcut.Tests;

public class Pcm16Tests
{
    [Fact]
    public void Peak_of_empty_is_zero() => Assert.Equal(0, Pcm16.Peak(ReadOnlySpan<short>.Empty));

    [Fact]
    public void Peak_uses_absolute_value() => Assert.Equal(700, Pcm16.Peak(new short[] { 10, -700, 300 }));

    [Fact]
    public void Peak_of_min_value_does_not_overflow() => Assert.Equal(32768, Pcm16.Peak(new short[] { short.MinValue, 5 }));

    [Fact]
    public void CaptureFormat_matches_16k_mono_16bit()
    {
        Assert.Equal(16000, CaptureFormat.SampleRate);
        Assert.Equal(1, CaptureFormat.Channels);
        Assert.Equal(32000, CaptureFormat.BytesPerSecond);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    public void Stop_is_lost_unless_the_user_asked_without_error(bool error, bool user, bool lost) =>
        Assert.Equal(lost, CaptureLoss.IsLost(error, user));
}
