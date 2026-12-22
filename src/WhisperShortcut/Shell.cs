namespace WhisperShortcut;

/// <summary>Hands URLs and Settings pages to Windows. One place, so the HTTPS-only browser rule cannot drift per window.</summary>
internal static class Shell
{
    /// <summary>Opens an https:// URL in the default browser. False when refused by <see cref="Core.NetworkPolicy"/> or Windows found no handler.</summary>
    public static bool OpenBrowser(string url)
    {
        if (!Core.NetworkPolicy.IsAllowedBrowserUrl(url))
        {
            Core.Log.Error("Opening URL refused: not HTTPS");
            return false;
        }
        return Start(url, "the browser");
    }

    /// <summary>Opens a <c>ms-settings:</c> page; anything else is refused.</summary>
    public static bool OpenSystemSettings(string uri)
    {
        if (!uri.StartsWith("ms-settings:", StringComparison.Ordinal))
        {
            Core.Log.Error("Opening settings page refused: not ms-settings");
            return false;
        }
        return Start(uri, "Windows Settings");
    }

    private static bool Start(string target, string what)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e)
        {
            Core.Log.Error($"Opening {what} failed: {e.GetType().Name}");
            return false;
        }
    }
}
