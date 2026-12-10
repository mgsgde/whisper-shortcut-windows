namespace WhisperShortcut.Core;

/// <summary>
/// The privacy promise (Mac PrivacyCopy.swift): shown at the end of Einstellungen → Datenschutz & Berechtigungen and
/// behind „Details zum Datenschutz“ in the tour's setup step. The Mac's four bullets, each restated for what the
/// Windows app really does: two providers, keys under DPAPI, no statistics and no stored usage data.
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
        // ProblemReportWindow: the user sees and sends the report from their own mail program.
        "Nichts geht an den Entwickler, außer du schickst es selbst mit „Problem melden …“. Du siehst vorher alles, "
            + "was mitgeht.",
    };

    public const string OpenSourceHeadline = "Open Source";
    public const string OpenSourceDetail = "Jede Zeile ist öffentlich auf GitHub – prüf den Code oder bau die App selbst.";
    public const string OpenSourceAccessibleName = "Den Quellcode von WhisperShortcut auf GitHub öffnen";

    /// <summary>The tour's setup step: the line under the two cards and the link that opens the details.</summary>
    public const string TourLine = "Deine Aufnahmen gehen nur dorthin, wo du es hier festlegst, nie an uns. Schlüssel bleiben verschlüsselt auf diesem PC.";
    public const string TourLink = "Details zum Datenschutz";

    public static string RepositoryUrl => "https://github.com/" + AppIdentity.GitHubRepo;
}
