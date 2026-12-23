using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class OfflineDownloadStatusTests
{
    private const long Size = 670_000_000;
    private const string Busy = "Ein anderes Modell wird gerade geladen. Danach geht es hier weiter.";

    private static readonly OfflineRowOptions Tour = OfflineRowOptions.WelcomeTour;
    private static readonly OfflineRowOptions Window = OfflineRowOptions.Settings(isDev: false);
    private static readonly OfflineRowOptions Dev = OfflineRowOptions.Settings(isDev: true);

    public static TheoryData<OfflineRowOptions> AllOptions => new() { Tour, Window, Dev };

    private static OfflineDownloadStatus For(OfflineRowOptions options, bool installed = false, bool mine = false,
        bool other = false, double fraction = 0, string? error = null) =>
        OfflineDownloadStatus.For(installed, mine, other, fraction, Size, error, options);

    [Theory, MemberData(nameof(AllOptions))]
    public void NotLoaded(OfflineRowOptions options)
    {
        var s = For(options);
        Assert.Equal(("Noch nicht geladen, ca. 670 MB", OfflineDownloadTone.Neutral), (s.Text, s.Tone));
        Assert.Equal(("Laden", true, true), (s.ActionText, s.ActionVisible, s.ActionEnabled));
        Assert.False(s.ShowProgress);
        Assert.False(s.RemoveVisible);
    }

    [Theory, MemberData(nameof(AllOptions))]
    public void Downloading(OfflineRowOptions options)
    {
        var s = For(options, mine: true, fraction: 0.424);
        Assert.Equal(("Wird geladen … 42 % von 670 MB", OfflineDownloadTone.Neutral), (s.Text, s.Tone));
        Assert.Equal((true, 0.42f), (s.ShowProgress, s.Progress));
        Assert.Equal(("Abbrechen", true, true), (s.ActionText, s.ActionVisible, s.ActionEnabled));
        Assert.False(s.RemoveVisible);
    }

    [Theory, MemberData(nameof(AllOptions))]
    public void DownloadingAgainWhileInstalled(OfflineRowOptions options)
    {
        var s = For(options, installed: true, mine: true, fraction: 1.2);
        Assert.Equal("Wird geladen … 120 % von 670 MB", s.Text);
        Assert.Equal(1f, s.Progress); // the bar is clamped
        Assert.True(s.ActionVisible);
        Assert.False(s.RemoveVisible);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Installed(bool otherDownloadBusy)
    {
        foreach (var options in new[] { Tour, Window })
        {
            var s = For(options, installed: true, other: otherDownloadBusy, error: "alt");
            Assert.Equal(("✓ Geladen (670 MB auf diesem PC)", OfflineDownloadTone.Done), (s.Text, s.Tone));
            Assert.False(s.ActionVisible);
            Assert.Equal((true, true), (s.RemoveVisible, s.RemoveEnabled));
        }
    }

    [Fact]
    public void Installed_InDevSaysWhyRemovingIsLocked()
    {
        var s = For(Dev, installed: true);
        Assert.Equal("✓ Geladen (670 MB auf diesem PC)\n" + AppIdentity.OfflineDeleteLockedReason, s.Text);
        Assert.Equal((true, false), (s.RemoveVisible, s.RemoveEnabled));
    }

    [Theory, MemberData(nameof(AllOptions))]
    public void Failed(OfflineRowOptions options)
    {
        var s = For(options, error: "Keine Verbindung.");
        Assert.Equal(("Keine Verbindung.", OfflineDownloadTone.Failed), (s.Text, s.Tone));
        Assert.Equal(("Laden", true, true), (s.ActionText, s.ActionVisible, s.ActionEnabled));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Keine Verbindung.")] // an old failure is not shown while a download runs
    public void OtherDownload_OnlyTheTourNamesIt(string? error)
    {
        var tour = For(Tour, other: true, error: error);
        var window = For(Window, other: true, error: error);
        Assert.Equal((Busy, OfflineDownloadTone.Neutral), (tour.Text, tour.Tone));
        Assert.Equal(("Noch nicht geladen, ca. 670 MB", OfflineDownloadTone.Neutral), (window.Text, window.Tone));
        Assert.Equal((true, false), (tour.ActionVisible, tour.ActionEnabled));
        Assert.Equal((true, false), (window.ActionVisible, window.ActionEnabled));
    }

    [Fact]
    public void SameStateGivesAnEqualStatus_SoATickWithoutAChangeRedrawsNothing() =>
        Assert.Equal(For(Window, mine: true, fraction: 0.421), For(Window, mine: true, fraction: 0.424));
}
