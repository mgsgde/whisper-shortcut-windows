using System.Runtime.InteropServices;
using static WhisperShortcut.NativeMethods;

namespace WhisperShortcut;

/// <summary>Key state and synthetic input, shared by the paste, hotkey and live-dictation code.</summary>
internal static class KeyboardInput
{
    /// <summary>Shift, Ctrl, Alt (AltGr is Ctrl+right Alt) and both Win keys, in their generic and left/right forms.</summary>
    private static readonly int[] Modifiers =
        { VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN, VK_LSHIFT, VK_RSHIFT, VK_LCONTROL, VK_RCONTROL, VK_LMENU, VK_RMENU };

    public static bool IsModifier(uint vk) => Array.IndexOf(Modifiers, (int)vk) >= 0;

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static bool AnyModifierDown() => Modifiers.Any(IsDown);

    /// <summary>The modifiers down right now, for the log.</summary>
    public static IEnumerable<int> HeldModifiers() => Modifiers.Where(IsDown);

    /// <summary>A virtual key with its scan code (some apps read the scan code, not the virtual key).</summary>
    public static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = up ? KEYEVENTF_KEYUP : 0 },
        },
    };

    /// <summary>One UTF-16 unit typed as a Unicode key event, whatever the keyboard layout.</summary>
    public static INPUT UnicodeKey(char unit, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = unit, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0) } },
    };

    /// <summary>The unassigned mask key, tagged with <paramref name="signature"/> so our own hook can tell it from real input.</summary>
    public static INPUT MaskKey(bool up, IntPtr signature) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_MENU_MASK, dwFlags = up ? KEYEVENTF_KEYUP : 0, dwExtraInfo = signature } },
    };

    /// <summary>SendInput plus its check: false (and a log line naming <paramref name="what"/>) when Windows took fewer events.</summary>
    public static bool Send(INPUT[] inputs, string what)
    {
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent == inputs.Length) return true;
        Core.Log.Error($"SendInput sent {sent}/{inputs.Length} ({what}; win32 error {Marshal.GetLastWin32Error()})");
        return false;
    }
}
