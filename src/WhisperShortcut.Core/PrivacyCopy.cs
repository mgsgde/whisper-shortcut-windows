namespace WhisperShortcut.Core;

/// <summary>
/// The privacy promise (Mac PrivacyCopy.swift): shown at the end of Einstellungen → Datenschutz & Berechtigungen and
/// behind „Details zum Datenschutz“ in the tour's setup step. The Mac's four bullets, each restated for what the
/// Windows app really does: two providers, keys under DPAPI, no statistics, usage data only on this PC.
/// </summary>
public static class PrivacyCopy
{
    public const string SectionTitle = "Datenschutz";
    public const string SectionSubtitle = "Was diese App mit deinen Daten macht und was nicht.";
    public const string PromiseTitle = "Datenschutzversprechen";

    /// <summary>Every bullet is a fact the code keeps; change a bullet when the behaviour changes.</summary>
    public static readonly IReadOnlyList<string> PromiseBullets = new[]
    {
        // Offline mode: OfflineMode routes every step to the local engines (Parakeet, llama.cpp, SAPI).
        "Im Offline-Modus verlässt das Audio nie diesen PC. Mit einem Cloud-Modell geht es nur an den Anbieter, "
            + "den du gewählt hast (Google Gemini oder OpenAI).",
        // DpapiProtector: DataProtectionScope.CurrentUser.
        "API-Schlüssel liegen von Windows verschlüsselt unter deinem Benutzerkonto auf diesem PC. Sie verlassen ihn nur "
            + "in angemeldeten Anfragen an den Anbieter, den du eingerichtet hast.",
        // No telemetry: the only other hosts are api.github.com (updates) and the model downloads.
        "Kein Tracking und keine Nutzungsstatistik. Sonst fragt die App nur GitHub nach Updates, ohne Aufnahmen, Texte "
            + "oder Einstellungen, und lädt Offline-Modelle, wenn du es willst.",
        // Mac bullet 4 (usage data): UsageLog writes only under %LOCALAPPDATA% and sends nothing. ProblemReportWindow: the user
        // sees and sends the report from their own mail program.
        "Nutzungsdaten sind freiwillig und bleiben auf diesem PC. Nichts geht an den Entwickler, außer du schickst es selbst "
            + "mit „Problem melden …“. Du siehst vorher alles, was mitgeht.",
    };

    /// <summary>
    /// Datenschutz → Offline-Modus, shown while the mode is on (Mac OfflineModeSection's ✓ lines): what still works and
    /// what still goes out. Restated for Windows: Parakeet and llama.cpp, Windows voices, the paused KI-Apps connection.
    /// </summary>
    public static readonly IReadOnlyList<string> OfflineBullets = new[]
    {
        // OfflineMode: Engine.Local for speech (Parakeet) and text (llama.cpp).
        "Diktieren und Dictate Prompt bleiben auf diesem PC: Parakeet erkennt die Sprache, das Sprachmodell bearbeitet die Texte.",
        // Settings.EffectiveChat / EffectiveMeeting*: local; ReadAloud.Effective: the system voice; McpService pauses.
        "Chat und Meetings laufen mit denselben Modellen auf diesem PC, Vorlesen mit den Windows-Stimmen. "
            + "Die Verbindung zu Claude & KI-Apps pausiert.",
        // OfflineCatalog: Hugging Face and GitHub downloads carry no content.
        "Modelle laden geht weiter (Hugging Face, GitHub). Dabei geht nichts von deinen Inhalten mit.",
        // UpdateService: a GET for the release list, independent of OfflineMode.
        "Die Update-Prüfung fragt weiter github.com nach neuen Versionen, ohne deine Inhalte. Ausschalten unter Allgemein → Updates.",
    };

    public const string OpenSourceHeadline = "Open Source";
    public const string OpenSourceDetail = "Jede Zeile ist öffentlich auf GitHub – prüf den Code oder bau die App selbst.";
    public const string OpenSourceAccessibleName = "Den Quellcode von WhisperShortcut auf GitHub öffnen";

    /// <summary>The tour's setup step: the line under the two cards and the link that opens the details.</summary>
    public const string TourLine = "Deine Aufnahmen gehen nur dorthin, wo du es hier festlegst, nie an uns. Schlüssel bleiben verschlüsselt auf diesem PC.";
    public const string TourLink = "Details zum Datenschutz";

    public static string RepositoryUrl => "https://github.com/" + AppIdentity.GitHubRepo;
}
