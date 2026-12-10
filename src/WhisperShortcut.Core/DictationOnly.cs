namespace WhisperShortcut.Core;

/// <summary>A tray-menu row the "Nur Diktat" mode decides about (Mac StatusMenuRow). Rows not listed are never touched.</summary>
public enum TrayRow { Dictate, Prompt, Screenshot, ReadAloud, Glossary, Live, Chat, Meeting, Proposals, Settings, CheckUpdates, InstallUpdate, Quit }

/// <summary>The settings window's pages in navigation order (SettingsForm.Pages).</summary>
public enum SettingsNavPage { General, Accounts, Privacy, Dictate, DictatePrompt, Templates, ReadAloud, Chat, Meetings, Screenshot, AiApps, Info }

public enum DictationOnlySwitchOutcome { Changed, RefusedWhileBusy }

/// <summary>"Nur Diktat" (Mac DictationOnlyMode.swift): the same app showing only dictation. Pure functions over the flag.</summary>
public static class DictationOnly
{
    public const string Label = "Nur Diktat";
    public const string RefusedMessage = "Gerade nicht möglich, weil eine Aufnahme oder ein Meeting läuft. Versuch es danach noch einmal.";
    /// <summary>Mac LiveDictation.Unavailable.popupTitle(dictationOnly: true) = "Dictation" → "Diktat".</summary>
    public const string DownloadPendingTitle = "Diktat";

    private static readonly HashSet<TrayRow> KeptRows = new()
        { TrayRow.Dictate, TrayRow.Glossary, TrayRow.Live, TrayRow.Settings, TrayRow.CheckUpdates, TrayRow.InstallUpdate, TrayRow.Quit };

    private static readonly HashSet<SettingsNavPage> KeptPages = new()
        { SettingsNavPage.General, SettingsNavPage.Privacy, SettingsNavPage.Dictate, SettingsNavPage.Info };

    /// <summary>Rows that decide their own visibility: the mode only ever hides them (Mac ownsVisibility).</summary>
    public static bool OwnsVisibility(TrayRow row) => row is TrayRow.Proposals or TrayRow.InstallUpdate or TrayRow.CheckUpdates;

    public static bool ShowsRow(TrayRow row, bool enabled) => !enabled || KeptRows.Contains(row);

    /// <summary>Mac registersShortcut: Diktieren, Live diktieren, Ins Glossar, Einstellungen öffnen. Right Ctrl / Caps Lock are not slots and always register.</summary>
    public static bool RegistersShortcut(HotkeyAction action, bool enabled) =>
        !enabled || action is HotkeyAction.Dictate or HotkeyAction.LiveDictate or HotkeyAction.Glossary or HotkeyAction.OpenSettings;

    /// <summary>Mac visibleTabs: Konten stays while dictation runs in the cloud (that page holds its key).</summary>
    public static IReadOnlyList<SettingsNavPage> VisiblePages(IEnumerable<SettingsNavPage> all, bool enabled, bool speechIsCloud) =>
        enabled ? all.Where(p => KeptPages.Contains(p) || (speechIsCloud && p == SettingsNavPage.Accounts)).ToList() : all.ToList();

    /// <summary>Mac reachableTab: a hidden page is never opened. Konten → Diktieren, anything else hidden → Allgemein.</summary>
    public static SettingsNavPage ReachablePage(SettingsNavPage page, bool enabled, bool speechIsCloud) =>
        VisiblePages(new[] { page }, enabled, speechIsCloud).Count > 0 ? page
            : page == SettingsNavPage.Accounts ? SettingsNavPage.Dictate : SettingsNavPage.General;

    /// <summary>Backstop for entry points the mode hides but something can still reach. True (and logged) = return early.</summary>
    public static bool Blocks(Settings s, string feature)
    {
        if (!s.DictationOnlyMode) return false;
        Log.Info($"DICTATION-ONLY: {feature} ignored, mode is on");
        return true;
    }

    /// <summary>Mac setEnabled: refuses (changes nothing) while a recording or a meeting runs. Returns whether the flag was written. Does not save.</summary>
    public static bool SetEnabled(Settings s, bool enabled, bool busy)
    {
        if (busy)
        {
            Log.Info("DICTATION-ONLY: switch refused (recording or meeting running)");
            return false;
        }
        s.DictationOnlyMode = enabled;
        Log.Info($"DICTATION-ONLY: {(enabled ? "on" : "off")}");
        return true;
    }

    /// <summary>Mac downloadPendingMessage, du-form.</summary>
    public static string DownloadPendingMessage(bool downloadRunning) => downloadRunning
        ? "Der Download läuft noch. Sobald er fertig ist, kannst du diktieren."
        : "Zum Diktieren ist zuerst ein einmaliger Download nötig. Starte ihn unter Einstellungen → Diktieren.";
}

/// <summary>Mac DictationOnlySettingsSwitch: the Settings → Allgemein switch only hides and shows; switching off restores what the tour card changed.</summary>
public static class DictationOnlySettingsSwitch
{
    public static DictationOnlySwitchOutcome Change(Settings s, bool enabled, bool busy)
    {
        if (!DictationOnly.SetEnabled(s, enabled, busy)) return DictationOnlySwitchOutcome.RefusedWhileBusy;
        if (!enabled) DictationOnlyDefaults.Restore(s);
        return DictationOnlySwitchOutcome.Changed;
    }
}
