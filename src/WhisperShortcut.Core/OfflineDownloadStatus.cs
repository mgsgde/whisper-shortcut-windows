namespace WhisperShortcut.Core;

public enum OfflineDownloadTone { Neutral, Done, Failed }

/// <summary>Where the welcome tour's and the settings window's download rows differ.</summary>
/// <param name="NamesOtherDownload">While another model loads, say so instead of „Noch nicht geladen“.</param>
/// <param name="DeleteLockedReason">Why models cannot be removed here (Dev); shown under a loaded model. Null: they can.</param>
public sealed record OfflineRowOptions(bool NamesOtherDownload, string? DeleteLockedReason)
{
    /// <summary>The tour has one row and no „Entfernen“, so it explains why „Laden“ is greyed out.</summary>
    public static readonly OfflineRowOptions WelcomeTour = new(NamesOtherDownload: true, DeleteLockedReason: null);

    /// <summary>Dev: the normal app uses the same models, so they stay.</summary>
    public static OfflineRowOptions Settings(bool isDev) =>
        new(NamesOtherDownload: false, DeleteLockedReason: isDev ? AppIdentity.OfflineDeleteLockedReason : null);
}

/// <summary>What the row of one offline model shows: status line, progress bar, Laden/Abbrechen, „Entfernen“.</summary>
/// <param name="Progress">0 to 1; only meaningful with <paramref name="ShowProgress"/>.</param>
public sealed record OfflineDownloadStatus(
    string Text, OfflineDownloadTone Tone, bool ShowProgress, float Progress,
    string ActionText, bool ActionVisible, bool ActionEnabled, bool RemoveVisible, bool RemoveEnabled)
{
    /// <param name="mine">The running download is this row's.</param>
    /// <param name="otherDownloadBusy">Another row's download is running (only one runs at a time).</param>
    /// <param name="fraction">Progress of this row's download, 0 to 1.</param>
    /// <param name="error">Why this row's last download failed; not shown while a download runs.</param>
    public static OfflineDownloadStatus For(bool installed, bool mine, bool otherDownloadBusy, double fraction,
        long sizeBytes, string? error, OfflineRowOptions options)
    {
        var size = ByteSize.German(sizeBytes);
        int percent = mine ? (int)Math.Round(fraction * 100) : 0;
        var (text, tone) =
            mine ? ($"Wird geladen … {percent} % von {size}", OfflineDownloadTone.Neutral)
            : installed ? ($"✓ Geladen ({size} auf diesem PC)"
                + (options.DeleteLockedReason is { } locked ? "\n" + locked : ""), OfflineDownloadTone.Done)
            : error != null && !otherDownloadBusy ? (error, OfflineDownloadTone.Failed)
            : otherDownloadBusy && options.NamesOtherDownload
                ? ("Ein anderes Modell wird gerade geladen. Danach geht es hier weiter.", OfflineDownloadTone.Neutral)
            : ($"Noch nicht geladen, ca. {size}", OfflineDownloadTone.Neutral);
        return new(text, tone,
            ShowProgress: mine,
            Progress: Math.Clamp(percent, 0, 100) / 100f,
            ActionText: mine ? "Abbrechen" : "Laden",
            ActionVisible: !installed || mine,
            ActionEnabled: !otherDownloadBusy,
            RemoveVisible: installed && !mine,
            RemoveEnabled: options.DeleteLockedReason == null);
    }
}
