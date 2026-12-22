using Microsoft.Win32;

namespace WhisperShortcut;

/// <summary>Names of the display adapters Windows has a driver for.</summary>
internal static class DisplayAdapters
{
    /// <summary>The device class "Display adapters".</summary>
    private const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>
    /// Read from the driver registry, not from EnumDisplayDevices: that leaves out the NVIDIA/AMD GPU of a hybrid laptop
    /// while no screen hangs on it. A removed card can still be listed; it then only keeps llama.cpp's own choice.
    /// Empty when the names cannot be read.
    /// </summary>
    public static IReadOnlyList<string> Names()
    {
        var names = new List<string>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(ClassKey, writable: false);
            foreach (var sub in root?.GetSubKeyNames() ?? [])
            {
                // 0000, 0001 … are the adapters; "Properties" next to them is not readable for users.
                if (!int.TryParse(sub, out _)) continue;
                using var adapter = root!.OpenSubKey(sub, writable: false);
                if (adapter?.GetValue("DriverDesc") is string name) names.Add(name);
            }
        }
        catch (Exception e)
        {
            // A half-read list could hide the fast GPU.
            Core.Log.Error("Display adapters could not be read", e);
            return [];
        }
        return names;
    }
}
