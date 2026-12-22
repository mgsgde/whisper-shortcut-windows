using System.Buffers.Binary;
using System.Security.Cryptography;
using Xunit;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>Fixed inputs for the WAV writers; the hashes in <see cref="WavWriterTests"/> were taken from the writers before they shared <c>Wav.WriteHeader</c>.</summary>
internal static class WavGolden
{
    public static short[] Samples(int count) =>
        Enumerable.Range(0, count).Select(i => (short)((i * 977 % 60000) - 30000)).ToArray();

    public static byte[] Pcm(int frames, int channels)
    {
        var s = Samples(frames * channels);
        var b = new byte[s.Length * 2];
        for (var i = 0; i < s.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(i * 2), s[i]);
        return b;
    }

    /// <summary>A WAV in the old layout, assembled byte by byte so it does not depend on the code under test.</summary>
    public static byte[] Wav(byte[] pcm, int rate, int channels)
    {
        var w = new byte[44 + pcm.Length];
        void I32(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(w.AsSpan(at), v);
        void I16(int at, int v) => BinaryPrimitives.WriteInt16LittleEndian(w.AsSpan(at), (short)v);
        "RIFF"u8.CopyTo(w); I32(4, 36 + pcm.Length); "WAVEfmt "u8.CopyTo(w.AsSpan(8));
        I32(16, 16); I16(20, 1); I16(22, channels); I32(24, rate); I32(28, rate * channels * 2); I16(32, channels * 2); I16(34, 16);
        "data"u8.CopyTo(w.AsSpan(36)); I32(40, pcm.Length);
        pcm.CopyTo(w, 44);
        return w;
    }

    public static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    public static string Checkpoint()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wsw-golden-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var cp = RecordingCheckpoint.TryBegin(dir, "Dictate", 24000, 2)!)
            {
                cp.TryAppend(Pcm(100, 2));
                cp.TryAppend(Pcm(7, 2));
            }
            return Hash(File.ReadAllBytes(Path.Combine(dir, RecordingCheckpoint.FileName)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    public static string Repair() =>
        Hash(RecordingCheckpoint.Repair(Wav(Pcm(50, 1).Concat(new byte[] { 9 }).ToArray(), 16000, 1).ToArray())!);
}

public class WavWriterTests
{
    // Hashes of the bytes each writer produced before they shared Wav.WriteHeader.
    [Fact]
    public void Encode16_KeepsBytes() =>
        Assert.Equal("3884471F3F27F60E8B2B824A3189F5D5599CDFDFB45F3D2548E2BDC18795383D",
            WavGolden.Hash(Wav.Encode16(WavGolden.Samples(333), 16000)));

    [Fact]
    public void Chunker_KeepsBytes()
    {
        var big = WavGolden.Wav(WavGolden.Pcm(16000 * 400, 2), 16000, 2);
        var parts = WavChunker.Split(big, TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(120));
        Assert.Equal(new[]
        {
            "788BF86668453C389BF7535EF768420CB134233468078FB9155BCF744C141E7C",
            "F9A16161C9E8E6626F51339B90DFB2931DBA6B1A08512FAD3A226D57DA29FA9E",
            "9402BDB9DE3030D1D7A23E044BF29200640029E708405E2C21F05D3B584EDBA2",
            "112D7FD610FE952D231655CE1AEF046112FBC41D2B26B56BA27BB2F7C472BA1D",
            "FF50979DE93AF082A90BACFB136CEFDBC9C88FC8DBC6C60D670521A3EC7D4E0E",
        }, parts.Select(WavGolden.Hash));
    }

    [Fact]
    public void TrimWav_KeepsBytes() =>
        Assert.Equal("767C97648F861BFA84BB26E6AEEC0CA3FD0FFB82E5AE9A4F722D5FE8B0F1D23A",
            WavGolden.Hash(SpeechActivity.TrimWav(WavGolden.Wav(WavGolden.Pcm(48000, 2), 24000, 2), 0.25, 1.5)));

    [Fact]
    public void Checkpoint_KeepsBytes() =>
        Assert.Equal("DA8336E2FFB9DE1CAC54B9E4B8B9CFEE9B0FE4DC03A00F3CE44D06EE8C119D9F", WavGolden.Checkpoint());

    [Fact]
    public void Repair_KeepsBytes() =>
        Assert.Equal("580E23D9F9E4555BCD91256370DC2C86C9D99B02227442DA878962A38EFC3DE9", WavGolden.Repair());

    [Fact]
    public void Create_MatchesReferenceLayout()
    {
        var pcm = WavGolden.Pcm(10, 2);
        Assert.Equal(WavGolden.Wav(pcm, 44100, 2), Wav.Create(pcm, 44100, 2));
    }

    [Fact]
    public void Repair_RejectsOtherHeaders()
    {
        var wav = WavGolden.Wav(WavGolden.Pcm(10, 1), 16000, 1);
        wav[36] = (byte)'x'; // no "data" chunk where the writer puts it
        Assert.Null(RecordingCheckpoint.Repair(wav));
        var notWav = WavGolden.Wav(WavGolden.Pcm(10, 1), 16000, 1);
        notWav[0] = (byte)'X';
        Assert.Null(RecordingCheckpoint.Repair(notWav));
    }
}
