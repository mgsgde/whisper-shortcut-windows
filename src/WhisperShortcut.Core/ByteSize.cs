using System.Globalization;

namespace WhisperShortcut.Core;

/// <summary>Byte counts as the German UI shows them.</summary>
public static class ByteSize
{
    /// <summary>"670 MB", "5,7 GB" (German decimal comma). <paramref name="binary"/> for RAM (16 GB, not 17,2).</summary>
    public static string German(long bytes, bool binary = false)
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        double unit = binary ? 1024.0 * 1024 * 1024 : 1e9;
        if (bytes >= unit) return (bytes / unit).ToString(binary ? "0" : "0.0", de) + " GB";
        return (bytes / (binary ? 1024.0 * 1024 : 1e6)).ToString("0", de) + " MB";
    }
}
