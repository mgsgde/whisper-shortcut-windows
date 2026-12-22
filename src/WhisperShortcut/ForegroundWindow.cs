using System.Runtime.InteropServices;
using static WhisperShortcut.NativeMethods;

namespace WhisperShortcut;

/// <summary>Stateless questions about the window in front and the process behind a window.</summary>
internal static class ForegroundWindow
{
    /// <summary>The top-level window in front right now (the paste target Mac keeps as the front app).</summary>
    public static IntPtr Root()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return IntPtr.Zero;
        var root = GetAncestor(hwnd, GA_ROOT);
        return root != IntPtr.Zero ? root : hwnd;
    }

    /// <summary>The process name (without ".exe") that owns <paramref name="hwnd"/>, or null.</summary>
    public static string? ProcessName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return null;
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>True when the window (or its owner chain root) belongs to this process.</summary>
    public static bool IsOwnProcess(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return Core.ReplyGuards.IsOwnWindow(pid, (uint)Environment.ProcessId);
    }

    /// <summary>The foreground window belongs to this process (settings window or one of its dialogs).</summary>
    public static bool IsOwnWindow() => IsOwnProcess(GetForegroundWindow());

    public static Core.ForegroundKind Classify()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return Core.ForegroundKind.None;
        if (IsOwnProcess(hwnd)) return Core.ForegroundKind.Own;
        var root = GetAncestor(hwnd, GA_ROOT);
        var name = new System.Text.StringBuilder(256);
        GetClassName(root != IntPtr.Zero ? root : hwnd, name, name.Capacity);
        return Core.PasteTargetPolicy.IsShellWindowClass(name.ToString())
            ? Core.ForegroundKind.Shell
            : Core.ForegroundKind.Foreign;
    }

    /// <summary>
    /// True when the foreground process has a higher integrity level than we do (e.g. "Als Administrator
    /// ausführen"). Windows silently drops SendInput into such windows; SendInput even reports success.
    /// </summary>
    public static bool IsElevated()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        int? theirs = IntegrityOf(pid);
        int? ours = IntegrityOf((uint)Environment.ProcessId);
        // Can't read their token although it's our own session: that only happens for elevated processes.
        if (theirs == null) return ours != null;
        return ours != null && theirs > ours;
    }

    private static int? IntegrityOf(uint pid)
    {
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(process, TOKEN_QUERY, out var token)) return null;
            try
            {
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out int length);
                IntPtr buffer = Marshal.AllocHGlobal(length);
                try
                {
                    if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, length, out _)) return null;
                    IntPtr sid = Marshal.ReadIntPtr(buffer); // TOKEN_MANDATORY_LABEL.Label.Sid
                    int count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                    return Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }
}
