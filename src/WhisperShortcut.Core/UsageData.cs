namespace WhisperShortcut.Core;

/// <summary>When the usage log may write (Mac ContextLoggingPreference, plus Nur Diktat on Windows).</summary>
public static class UsageLogPolicy
{
    /// <summary>
    /// The stored switch, unless Offline Mode pauses it (the transcript is the regulated content there) or Nur Diktat hides it
    /// (Mac only hides the switch; Windows also stops writing so a hidden switch never keeps logging).
    /// </summary>
    public static bool IsEnabled(bool saveUsageData, bool offlineMode, bool dictationOnly) => saveUsageData && !offlineMode && !dictationOnly;

    public static bool IsEnabled(Settings s) => IsEnabled(s.SaveUsageData, s.OfflineMode, s.DictationOnlyMode);
}

/// <summary>"Nutzungsdaten speichern" is on for a new install that finishes the tour with Alle Funktionen (Mac UsageDataTourDefault).</summary>
public static class UsageDataTourDefault
{
    public static bool ShouldTurnOn(bool alreadyApplied, bool tourCompleted, bool dictationOnly, bool offlineMode) =>
        !alreadyApplied && !tourCompleted && !dictationOnly && !offlineMode;

    /// <summary>Called when the tour's last step shows. Writes the switch and the one-shot marker together; true when it did.</summary>
    public static bool ApplyIfNeeded(Settings s)
    {
        if (!ShouldTurnOn(s.SaveUsageDataTourDefaultApplied, s.WelcomeCompleted, s.DictationOnlyMode, s.OfflineMode)) return false;
        s.SaveUsageData = true;
        s.SaveUsageDataTourDefaultApplied = true;
        return true;
    }

    /// <summary>
    /// "Nur Diktat" chosen in the tour: the switch goes off, even if the tour's last step already turned it on (Alle
    /// Funktionen, then back to the first screen). Before the tour is finished the one-shot marker is cleared too, so
    /// choosing Alle Funktionen again turns it on again where the user sees it. True when the switch was on.
    /// </summary>
    public static bool TurnOffForDictationOnly(Settings s)
    {
        bool wasOn = s.SaveUsageData;
        s.SaveUsageData = false;
        if (!s.WelcomeCompleted) s.SaveUsageDataTourDefaultApplied = false;
        return wasOn;
    }
}

/// <summary>The German texts of the switch, its folder row and the tour card (Mac SettingTexts.saveUsageData, UsageDataSection, UsageDataTourToggle; du-form).</summary>
public static class UsageDataCopy
{
    public const string Section = "Nutzungsdaten";
    public const string Title = "Nutzungsdaten speichern";
    public const string SettingsCaption = "Bewahrt deine Diktate, Prompts und Chats 90 Tage lang auf diesem PC auf. Sie verlassen den PC nicht, und von selbst liest niemand mit.";
    public const string PausedOffline = "Pausiert, solange der Offline-Modus an ist. Es wird nichts gespeichert.";
    public const string FolderTitle = "Kontextdaten";
    public const string FolderCaption = "Diktate, Prompts, Chats und vorgelesene Texte 90 Tage, Signale (nur Zeiten und Zahlen) 180 Tage. Löschen entfernt nur diese Daten.";
    public const string OpenButton = "Kontextdaten öffnen";
    public const string OpenAccessible = "Kontextdaten im Explorer öffnen";
    public const string DeleteButton = "Kontextdaten löschen …";
    public const string DeleteAccessible = "Kontextdaten löschen";
    public const string DeleteHeading = "Kontextdaten löschen?";
    public const string DeleteText = "Alle gespeicherten Nutzungsdaten werden gelöscht: Diktate, Prompts, Chats, vorgelesene Texte und Signale. Deine Chats in der Chat-Liste, deine Anweisungen, eigenen Befehle und Einstellungen bleiben erhalten. Das lässt sich nicht rückgängig machen.";
    public const string DeleteConfirm = "Löschen";
    public const string Cancel = "Abbrechen";
    public const string Deleted = "✓ Kontextdaten gelöscht.";
    public const string TourText = "Bewahrt deine Diktate, Prompts und Chats 90 Tage lang auf diesem PC auf. Nichts davon verlässt diesen PC.";
    public const string TourPatientHint = "Diktierst du Patienten- oder Mandantendaten? Schalte es hier aus oder später unter Einstellungen → Datenschutz & Berechtigungen.";
}
