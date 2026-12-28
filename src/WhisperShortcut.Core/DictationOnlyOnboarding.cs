namespace WhisperShortcut.Core;

public enum OnboardingModeChoice { DictationOnly, AllFeatures }

public enum OnboardingCommitKind { DictationOnly, AllFeatures, RefusedWhileBusy }

public sealed record OnboardingCommitOutcome(OnboardingCommitKind Kind, DictationOnlyDefaults.Result? Defaults = null);

public static class OnboardingMode
{
    /// <summary>Mac OnboardingModeChoice.prefilled.</summary>
    public static OnboardingModeChoice Prefilled(bool modeOn, bool completedBefore) =>
        modeOn ? OnboardingModeChoice.DictationOnly : completedBefore ? OnboardingModeChoice.AllFeatures : OnboardingModeChoice.DictationOnly;

    /// <summary>Mac OnboardingModeCommit.commit. setMode = DictationOnly.SetEnabled with the current busy state.</summary>
    public static OnboardingCommitOutcome Commit(OnboardingModeChoice choice, bool modeIsOn, Func<bool, bool> setMode,
        Func<DictationOnlyDefaults.Result> applyDefaults, Action restoreDefaults)
    {
        if (choice == OnboardingModeChoice.DictationOnly)
        {
            if (!modeIsOn && !setMode(true)) return new(OnboardingCommitKind.RefusedWhileBusy);
            return new(OnboardingCommitKind.DictationOnly, applyDefaults());
        }
        if (modeIsOn)
        {
            if (!setMode(false)) return new(OnboardingCommitKind.RefusedWhileBusy);
            restoreDefaults();
        }
        return new(OnboardingCommitKind.AllFeatures);
    }
}

/// <summary>Mac DictationOnlyTestSentence (verbatim sentences).</summary>
public static class DictationOnlyTestSentence
{
    public static string Sentence(string twoLetterLanguage) => twoLetterLanguage.ToLowerInvariant() switch
    {
        "de" => "Heute ist ein schöner Tag Komma und ich probiere das Diktieren aus Punkt",
        "fr" => "Aujourd’hui, j’essaie la dictée pour la première fois.",
        "es" => "Hoy pruebo el dictado por primera vez.",
        "it" => "Oggi provo la dettatura per la prima volta.",
        "nl" => "Vandaag probeer ik voor het eerst te dicteren.",
        _ => "Today is a good day to try dictation.",
    };

    public static bool UsesSpokenPunctuation(string twoLetterLanguage) => string.Equals(twoLetterLanguage, "de", StringComparison.OrdinalIgnoreCase);
}
