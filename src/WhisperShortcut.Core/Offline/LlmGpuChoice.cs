namespace WhisperShortcut.Core;

/// <summary>
/// Decides from the display adapter names whether the local language model is better off on the CPU.
/// WHY: llama.cpp offloads to any Vulkan device, also to integrated Intel graphics, which shares the PC's slow RAM.
/// Measured on Magnus's mini PC (2026-12-22, Qwen3 4B): first token after 144 s on the Intel graphics and 39 s on the
/// CPU; a two-minute instruction gave nothing within 180 s on the graphics and its first token after 78 s on the CPU.
/// </summary>
public static class LlmGpuChoice
{
    /// <summary>
    /// True when the PC has integrated Intel graphics and no GPU that may be faster. Any NVIDIA, AMD, Qualcomm or Intel
    /// Arc adapter leaves the choice to llama.cpp. Virtual adapters (remote desktop, Hyper-V) say nothing either way.
    /// An empty list (names unreadable) changes nothing.
    /// </summary>
    public static bool PrefersCpu(IEnumerable<string> adapterNames)
    {
        var slow = false;
        foreach (var name in adapterNames)
        {
            if (FasterGpus.Any(g => name.Contains(g, StringComparison.OrdinalIgnoreCase))) return false;
            if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase)) slow = true;
        }
        return slow;
    }

    private static readonly string[] FasterGpus = ["NVIDIA", "GeForce", "Radeon", "AMD", "Adreno", "Qualcomm", "Arc(TM)", "Intel Arc"];
}
