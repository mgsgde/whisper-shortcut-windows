using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>The first tour screen and the Nur-Diktat path (Mac DictationOnlyOnboardingTests.swift).</summary>
public class DictationOnlyOnboardingTests
{
    [Fact]
    public void Path_FullWhenOff()
    {
        Assert.Equal(WelcomeTour.FullPath, WelcomeTour.Path(false, speechInstalled: false));
        Assert.Equal(WelcomeTour.FullPath, WelcomeTour.Path(false, speechInstalled: true));
    }

    [Fact]
    public void Path_DictationOnlyWithDownload_WhenMissing() =>
        Assert.Equal(new[] { WelcomeStep.Intro, WelcomeStep.Permissions, WelcomeStep.Download, WelcomeStep.TryIt, WelcomeStep.Done },
            WelcomeTour.Path(true, speechInstalled: false));

    [Fact]
    public void Path_DictationOnlyWithoutDownload_WhenInstalled() =>
        Assert.Equal(new[] { WelcomeStep.Intro, WelcomeStep.Permissions, WelcomeStep.TryIt, WelcomeStep.Done },
            WelcomeTour.Path(true, speechInstalled: true));

    [Fact]
    public void Download_IsFive_SoStoredValuesKeepTheirMeaning()
    {
        Assert.Equal(5, (int)WelcomeStep.Download);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, WelcomeTour.FullPath.Select(s => (int)s).ToArray());
    }

    [Fact]
    public void Resume_OldValuesWithModeOff_AsBefore()
    {
        Assert.Equal(WelcomeStep.Setup, WelcomeTour.Resume(1, false, WelcomeTour.FullPath));
        Assert.Equal(WelcomeStep.Done, WelcomeTour.Resume(4, false, WelcomeTour.FullPath));
        Assert.Equal(WelcomeStep.Intro, WelcomeTour.Resume(9, false, WelcomeTour.FullPath));
    }

    [Fact]
    public void Resume_StoredDownload_WithModeOn()
    {
        Assert.Equal(WelcomeStep.Download, WelcomeTour.Resume(5, true, WelcomeTour.Path(true, speechInstalled: false)));
        Assert.Equal(WelcomeStep.TryIt, WelcomeTour.Resume(5, true, WelcomeTour.Path(true, speechInstalled: true)));
    }

    [Fact]
    public void Resume_StoredDownload_WithModeOff_GoesToIntro() =>
        Assert.Equal(WelcomeStep.Intro, WelcomeTour.Resume(5, false, WelcomeTour.FullPath));

    [Fact]
    public void Resume_ModeOn_ZeroIsIntro_SetupGoesToPermissions()
    {
        var path = WelcomeTour.Path(true, speechInstalled: false);
        Assert.Equal(WelcomeStep.Intro, WelcomeTour.Resume(0, true, path));
        Assert.Equal(WelcomeStep.Permissions, WelcomeTour.Resume(1, true, path));
    }

    [Fact]
    public void Prefilled()
    {
        Assert.Equal(OnboardingModeChoice.DictationOnly, OnboardingMode.Prefilled(modeOn: false, completedBefore: false));
        Assert.Equal(OnboardingModeChoice.AllFeatures, OnboardingMode.Prefilled(modeOn: false, completedBefore: true));
        Assert.Equal(OnboardingModeChoice.DictationOnly, OnboardingMode.Prefilled(modeOn: true, completedBefore: true));
    }

    // ---- Commit: counts what was called ----

    private sealed class Calls
    {
        public List<bool> SetMode = new();
        public int Apply, Restore;
        public bool Busy;

        public OnboardingCommitOutcome Run(OnboardingModeChoice choice, bool modeIsOn) => OnboardingMode.Commit(choice, modeIsOn,
            on => { SetMode.Add(on); return !Busy; },
            () => { Apply++; return new DictationOnlyDefaults.Result(false, DictateMode.Live, PunctuationMode.SpokenOnly); },
            () => Restore++);
    }

    [Fact]
    public void Commit_AllFeatures_ModeOff_TouchesNothing()
    {
        var c = new Calls();
        var outcome = c.Run(OnboardingModeChoice.AllFeatures, modeIsOn: false);
        Assert.Equal(OnboardingCommitKind.AllFeatures, outcome.Kind);
        Assert.Empty(c.SetMode);
        Assert.Equal(0, c.Apply);
        Assert.Equal(0, c.Restore);
    }

    [Fact]
    public void Commit_AllFeatures_ModeOn_TurnsOffAndRestores()
    {
        var c = new Calls();
        var outcome = c.Run(OnboardingModeChoice.AllFeatures, modeIsOn: true);
        Assert.Equal(OnboardingCommitKind.AllFeatures, outcome.Kind);
        Assert.Equal(new[] { false }, c.SetMode);
        Assert.Equal(1, c.Restore);
        Assert.Equal(0, c.Apply);
    }

    [Fact]
    public void Commit_DictationOnly_TurnsOnAndApplies()
    {
        var c = new Calls();
        var outcome = c.Run(OnboardingModeChoice.DictationOnly, modeIsOn: false);
        Assert.Equal(OnboardingCommitKind.DictationOnly, outcome.Kind);
        Assert.Equal(new[] { true }, c.SetMode);
        Assert.Equal(1, c.Apply);
        Assert.NotNull(outcome.Defaults);
    }

    [Fact]
    public void Commit_DictationOnly_ModeAlreadyOn_SkipsSetModeAndStillApplies()
    {
        var c = new Calls();
        var outcome = c.Run(OnboardingModeChoice.DictationOnly, modeIsOn: true);
        Assert.Equal(OnboardingCommitKind.DictationOnly, outcome.Kind);
        Assert.Empty(c.SetMode);
        Assert.Equal(1, c.Apply);
    }

    [Theory]
    [InlineData(OnboardingModeChoice.DictationOnly, false)]
    [InlineData(OnboardingModeChoice.AllFeatures, true)]
    public void Commit_RefusedWhileBusy_CallsNeitherApplyNorRestore(OnboardingModeChoice choice, bool modeIsOn)
    {
        var c = new Calls { Busy = true };
        var outcome = c.Run(choice, modeIsOn);
        Assert.Equal(OnboardingCommitKind.RefusedWhileBusy, outcome.Kind);
        Assert.Equal(0, c.Apply);
        Assert.Equal(0, c.Restore);
    }

    [Fact]
    public void TestSentence()
    {
        Assert.Equal("Heute ist ein schöner Tag Komma und ich probiere das Diktieren aus Punkt", DictationOnlyTestSentence.Sentence("de"));
        Assert.Equal("Aujourd’hui, j’essaie la dictée pour la première fois.", DictationOnlyTestSentence.Sentence("fr"));
        Assert.Equal("Today is a good day to try dictation.", DictationOnlyTestSentence.Sentence("pl"));
        Assert.True(DictationOnlyTestSentence.UsesSpokenPunctuation("de"));
        Assert.False(DictationOnlyTestSentence.UsesSpokenPunctuation("fr"));
        Assert.False(DictationOnlyTestSentence.UsesSpokenPunctuation("en"));
    }

    [Fact]
    public void IndexLabel_FollowsPath()
    {
        var path = WelcomeTour.Path(true, speechInstalled: true);
        Assert.Equal("2 von 4", WelcomeTour.IndexLabel(WelcomeStep.Permissions, path));
        Assert.Equal("1 von 4", WelcomeTour.IndexLabel(WelcomeStep.Intro, path));
        Assert.Equal("2 von 5", WelcomeTour.IndexLabel(WelcomeStep.Setup));
    }
}
