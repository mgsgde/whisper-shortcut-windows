using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class TestMicrophoneTests : IDisposable
{
    private const string Roaming = @"C:\Users\x\AppData\Roaming";
    private const string Local = @"C:\Users\x\AppData\Local";
    private static readonly AppIdentity Normal = new(false, Roaming, Local);
    private static readonly AppIdentity Dev = new(true, Roaming, Local);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wsw-testmic-" + Guid.NewGuid().ToString("N"));

    public TestMicrophoneTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void DirectoryFor_Dev_ReturnsFullPath() =>
        Assert.Equal(Path.GetFullPath(_dir), TestMicrophone.DirectoryFor(Dev, _dir));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void DirectoryFor_Dev_BlankValue_IsNull(string? value) =>
        Assert.Null(TestMicrophone.DirectoryFor(Dev, value));

    [Fact]
    public void DirectoryFor_NormalApp_NeverHonoursTheEnvVar() =>
        Assert.Null(TestMicrophone.DirectoryFor(Normal, _dir));

    [Fact]
    public void TakeNext_WithoutFile_IsNull() =>
        Assert.Null(TestMicrophone.TakeNext(_dir, DateTime.Now));

    [Fact]
    public void TakeNext_RenamesNextWav()
    {
        File.WriteAllBytes(Path.Combine(_dir, "next.wav"), new byte[] { 1 });
        var taken = TestMicrophone.TakeNext(_dir, new DateTime(2026, 12, 10, 8, 9, 10, 11));
        Assert.NotNull(taken);
        Assert.Equal("used-20261210-080910-011.wav", Path.GetFileName(taken));
        Assert.True(File.Exists(taken));
        Assert.False(File.Exists(Path.Combine(_dir, "next.wav")));
    }

    [Fact]
    public void TakeNext_SameMillisecondTwice_DoesNotCollide()
    {
        var now = new DateTime(2026, 12, 10, 8, 9, 10, 11);
        File.WriteAllBytes(Path.Combine(_dir, "next.wav"), new byte[] { 1 });
        var a = TestMicrophone.TakeNext(_dir, now);
        File.WriteAllBytes(Path.Combine(_dir, "next.wav"), new byte[] { 2 });
        var b = TestMicrophone.TakeNext(_dir, now);
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.NotEqual(a, b);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(a!));
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(b!));
    }

    [Fact]
    public void PacedPcm_HandsOutSourceThenZeros()
    {
        var src = Enumerable.Range(1, 1000).Select(i => (short)i).ToArray();
        var pcm = new PacedPcm(src);
        Assert.Equal(src.Take(400), pcm.AdvanceTo(400));
        Assert.Empty(pcm.AdvanceTo(400));
        var rest = pcm.AdvanceTo(1500);
        Assert.Equal(1100, rest.Length);
        Assert.Equal(src.Skip(400), rest.Take(600));
        Assert.All(rest.Skip(600), s => Assert.Equal(0, s));
        Assert.Equal(1500, pcm.Delivered);
        Assert.Equal(1000 / 16000.0, pcm.SourceSeconds);
    }

    [Fact]
    public void PacedPcm_CapsASingleCall()
    {
        var pcm = new PacedPcm(new short[10]);
        Assert.Equal(160_000, pcm.AdvanceTo(10_000_000).Length);
        Assert.Equal(160_000, pcm.Delivered);
    }

    [Fact]
    public void Load16kMono_RoundTrips()
    {
        var src = new short[] { 0, 1, -1, 32767, -32768, 1234 };
        Assert.Equal(src, PacedPcm.Load16kMono(Wav.Encode16(src, 16000)));
    }

    [Fact]
    public void Load16kMono_Resamples8k()
    {
        var src = Enumerable.Repeat((short)1000, 800).ToArray();
        var res = PacedPcm.Load16kMono(Wav.Encode16(src, 8000));
        Assert.InRange(res.Length, 1598, 1602);
        Assert.All(res, s => Assert.InRange((int)s, 995, 1005));
    }

    [Fact]
    public async Task PacedWavAudioSource_PlaysInRealTimeThenSilence()
    {
        var path = Path.Combine(_dir, "tone.wav");
        File.WriteAllBytes(path, Wav.Encode16(Enumerable.Repeat((short)5000, 8000).ToArray(), 16000)); // 0.5 s
        using var source = new PacedWavAudioSource(path, TimeSpan.FromMinutes(1));
        int ticks = 0;
        source.PcmAvailable += (_, _) => Interlocked.Increment(ref ticks);
        source.Start();
        await Task.Delay(800);
        var wav = await source.StopAsync();

        // Real-time pacing: lower bound with slack (800 ms wait + 200 ms tail = ~1 s; "all at once" would give 0.5 s).
        // Upper bound only guards against hangs: slow CI runners may stretch the wait considerably.
        Assert.InRange(Wav.DurationSeconds(wav), 0.7, 30.0);
        Assert.True(Wav.TryGetPcm16(wav, out var info));
        var samples = new short[info.DataLength / 2];
        Buffer.BlockCopy(wav, info.DataOffset, samples, 0, samples.Length * 2);
        Assert.All(samples.Take(8000), s => Assert.NotEqual(0, s));
        Assert.All(samples.Skip(samples.Length - 1000), s => Assert.Equal(0, s));
        Assert.True(ticks >= 3, $"ticks: {ticks}"); // delivered in several steps, not in one go
        Assert.True(source.PeakSoFar > 0.1f);
    }
}
