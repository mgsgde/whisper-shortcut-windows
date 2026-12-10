namespace WhisperShortcut.Core;

/// <summary>What the tour card changed (before) and what it left (applied). Null on Settings = not applied.</summary>
public sealed record DictationOnlySnapshot(bool OfflineMode, DictateMode DictateMode, PunctuationMode PunctuationMode,
    bool AppliedOfflineMode, DictateMode AppliedDictateMode, PunctuationMode AppliedPunctuationMode);

/// <summary>Mac DictationOnlyDefaults: applied once by the tour card, never at launch, never by the Settings switch.</summary>
public static class DictationOnlyDefaults
{
    public sealed record Result(bool AlreadyApplied, DictateMode? DictateMode, PunctuationMode? Punctuation);

    /// <summary>Mac punctuation(for:): spoken marks are recognised in German only.</summary>
    public static PunctuationMode PunctuationFor(string twoLetterLanguage) =>
        string.Equals(twoLetterLanguage, "de", StringComparison.OrdinalIgnoreCase) ? PunctuationMode.SpokenOnly : PunctuationMode.Automatic;

    /// <summary>Offline mode on, Diktieren → Modus Live, punctuation from the Windows display language. Second call: nothing.</summary>
    public static Result Apply(Settings s, string uiLanguage)
    {
        if (s.DictationOnlySnapshot != null) return new Result(true, null, null);
        bool offline = s.OfflineMode; var mode = s.DictateMode; var punctuation = s.PunctuationMode;
        s.OfflineMode = true;
        s.DictateMode = DictateMode.Live;
        s.PunctuationMode = PunctuationFor(uiLanguage);
        s.DictationOnlySnapshot = new DictationOnlySnapshot(offline, mode, punctuation, s.OfflineMode, s.DictateMode, s.PunctuationMode);
        Log.Info($"DICTATION-ONLY: defaults applied (mode={s.DictateMode}, punctuation={s.PunctuationMode})");
        return new Result(false, s.DictateMode, s.PunctuationMode);
    }

    /// <summary>Puts back each value only while it still holds what Apply left; a value the user changed since stays. Clears the snapshot. False without one.</summary>
    public static bool Restore(Settings s)
    {
        if (s.DictationOnlySnapshot is not { } snap) return false;
        var kept = new List<string>();
        if (s.DictateMode == snap.AppliedDictateMode) s.DictateMode = snap.DictateMode; else kept.Add("dictateMode");
        if (s.PunctuationMode == snap.AppliedPunctuationMode) s.PunctuationMode = snap.PunctuationMode; else kept.Add("punctuationMode");
        if (s.OfflineMode == snap.AppliedOfflineMode) s.OfflineMode = snap.OfflineMode; else kept.Add("offlineMode"); // last, as on the Mac
        s.DictationOnlySnapshot = null;
        if (kept.Count > 0) Log.Info($"DICTATION-ONLY: kept user changes ({string.Join(", ", kept)})");
        Log.Info("DICTATION-ONLY: restored previous settings");
        return true;
    }
}
