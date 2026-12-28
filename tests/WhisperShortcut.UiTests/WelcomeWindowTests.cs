using WhisperShortcut.TestSupport;
using System.Diagnostics;
using System.Windows.Forms;

namespace WhisperShortcut.UiTests;

/// <summary>Opens the real welcome tour off screen against a throwaway settings.json.</summary>
public sealed class WelcomeWindowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wsw-uitests-" + Guid.NewGuid().ToString("N"));

    public WelcomeWindowTests()
    {
        Directory.CreateDirectory(_dir);
        Core.Log.Init(Path.Combine(_dir, "test.log"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }


    /// <summary>Page switches and the first Show used to lay out every nested auto-size table one by one.</summary>
    [Fact]
    public void WelcomeTour_OpensQuickly()
    {
        Sta.Run(() =>
        {
            using (OpenTour()) { } // JIT/font warm-up, paid once per app start
            var watch = Stopwatch.StartNew();
            using var form = OpenTour();
            watch.Stop();
            var budget = TimingBudget.Ms(3000);
            Assert.True(watch.ElapsedMilliseconds < budget, $"welcome tour took {watch.ElapsedMilliseconds} ms to open (budget {budget} ms)");
        });
    }

    /// <summary>FitWraps used to relay out all pages on every Resize.</summary>
    [Fact]
    public void Resizing_DoesNotRelayoutEveryPage()
    {
        Sta.Run(() =>
        {
            using var form = OpenTour();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++)
            {
                form.Width += 10;
                Application.DoEvents();
            }
            watch.Stop();
            // A width change rewraps the visible page (about 100 ms each on Magnus's PC, up to 2.3 s for 20 under the
            // load of the full UI test run); the budget catches every page relaying out again, not that.
            var budget = TimingBudget.Ms(4000);
            Assert.True(watch.ElapsedMilliseconds < budget, $"20 resizes took {watch.ElapsedMilliseconds} ms (budget {budget} ms)");
        });
    }

    /// <summary>Mac RealKeyTryItCopy.freeInstruction: the single key first (Fn there, right Ctrl here), then the shortcut.</summary>
    [Fact]
    public void TryInstruction_NamesTheKeyTheUserWillPress()
    {
        Assert.StartsWith("Drück die rechte Strg-Taste, sprich einen Satz", WelcomeForm.TryInstruction(rightCtrl: true, capsLock: true, "Alt+D1"));
        Assert.Contains("gleichzeitig, sprich einen Satz und drück die Tasten dann noch einmal", WelcomeForm.TryInstruction(rightCtrl: false, capsLock: false, "Alt+D1"));
        Assert.Contains("„Diktieren“", WelcomeForm.TryInstruction(rightCtrl: false, capsLock: false, ""));
        Assert.StartsWith("Drück die Feststelltaste, sprich einen Satz", WelcomeForm.TryInstruction(rightCtrl: false, capsLock: true, "Alt+D1"));
    }

    /// <summary>The first screen offers both ways to use the app and starts on "Nur Diktat" (Mac WelcomeModeChoiceStep, prefilled).</summary>
    [Fact]
    public void Intro_ShowsBothCards_NurDiktatSelected()
    {
        Sta.Run(() =>
        {
            using var form = OpenTour(out var settings);
            Assert.Equal(Core.WelcomeStep.Intro, form.StepForTests);
            Assert.True(form.DictationOnlyCardSelectedForTests);
            Assert.False(form.AllFeaturesCardSelectedForTests);
            Assert.False(settings.DictationOnlyMode); // nothing is switched before Weiter
        });
    }

    /// <summary>A recording or meeting runs: Weiter says why it cannot switch, and the mode stays off.</summary>
    [Fact]
    public void Intro_WeiterWhileBusy_ShowsRefusal_ModeStaysOff()
    {
        Sta.Run(() =>
        {
            using var form = OpenTour(out var settings, busy: () => true);
            form.AdvanceForTests();
            Application.DoEvents();
            Assert.Equal(Core.DictationOnly.RefusedMessage, form.ModeNoteForTests);
            Assert.Equal(Core.WelcomeStep.Intro, form.StepForTests);
            Assert.False(settings.DictationOnlyMode);
            Assert.Null(settings.DictationOnlySnapshot);
        });
    }

    /// <summary>Esc or a failed run ends the dictation without a result: „Hört zu …“ and „Diktat beenden“ must go (device test 2026-12-22).</summary>
    [Fact]
    public void TryIt_DictationEndsWithoutResult_ShowsWaitingAgain()
    {
        Sta.Run(() =>
        {
            using var form = OpenTour();
            form.ShowStepForTests(Core.WelcomeStep.TryIt);
            Application.DoEvents();
            form.ShowTryListening();
            Assert.StartsWith("Hört zu", form.TryStatusForTests);
            Assert.Equal("Diktat beenden", form.TryByClickForTests);

            form.EndTryListening();
            Assert.StartsWith("Wartet auf dein Diktat", form.TryStatusForTests);
            Assert.Equal("Lieber per Klick testen", form.TryByClickForTests);
        });
    }

    /// <summary>The idle refresh after a finished dictation must not wipe its result.</summary>
    [Fact]
    public void TryIt_ResultStaysWhenTheAppGoesIdle()
    {
        Sta.Run(() =>
        {
            using var form = OpenTour();
            form.ShowStepForTests(Core.WelcomeStep.TryIt);
            Application.DoEvents();
            form.ShowTryListening();
            form.ShowTryResult("Hallo Welt.");
            form.EndTryListening();
            Assert.StartsWith("✓ Es funktioniert", form.TryStatusForTests);
        });
    }

    private WelcomeForm OpenTour() => OpenTour(out _);

    private WelcomeForm OpenTour(out Core.Settings settings, Func<bool>? busy = null, Action<Core.Settings>? configure = null)
    {
        settings = Core.Settings.Load(Path.Combine(_dir, "settings.json"), new Core.PlainSecretProtector());
        configure?.Invoke(settings);
        var form = new WelcomeForm(settings, new OfflineEngine(settings), new Core.GeminiClient(settings), new Core.OpenAiClient(settings), busy)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new System.Drawing.Point(-3000, -3000), // off screen: the test must not steal the user's focus
        };
        form.Show();
        Application.DoEvents();
        return form;
    }

    // ---- Nutzungsdaten on the last step (Mac UsageDataTourToggle) ----

    private WelcomeForm OpenDone(out Core.Settings settings, Action<Core.Settings>? configure = null) =>
        OpenTour(out settings, configure: s => { configure?.Invoke(s); s.WelcomeStep = (int)Core.WelcomeStep.Done; });

    [Fact]
    public void Done_FreshAllFeatures_TurnsUsageDataOnVisibly()
    {
        Sta.Run(() =>
        {
            using var form = OpenDone(out var settings);
            Assert.Equal(Core.WelcomeStep.Done, form.StepForTests);
            Assert.True(form.UsageCardVisibleForTests);
            Assert.True(form.UsageToggleCheckedForTests);
            Assert.True(form.UsageToggleEnabledForTests);
            Assert.True(settings.SaveUsageData);
            Assert.True(settings.SaveUsageDataTourDefaultApplied);
        });
    }

    [Fact]
    public void Done_TourCompletedBefore_StaysOff()
    {
        Sta.Run(() =>
        {
            using var form = OpenDone(out var settings, s => s.WelcomeCompleted = true);
            Assert.True(form.UsageCardVisibleForTests);
            Assert.False(form.UsageToggleCheckedForTests);
            Assert.False(settings.SaveUsageData);
        });
    }

    [Fact]
    public void Done_Offline_ToggleOffAndDisabled()
    {
        Sta.Run(() =>
        {
            using var form = OpenDone(out var settings, s => s.OfflineMode = true);
            Assert.False(form.UsageToggleCheckedForTests);
            Assert.False(form.UsageToggleEnabledForTests);
            Assert.False(settings.SaveUsageData);
            Assert.False(settings.SaveUsageDataTourDefaultApplied);
        });
    }

    [Fact]
    public void Done_NurDiktat_NoCard()
    {
        Sta.Run(() =>
        {
            using var form = OpenDone(out var settings, s => s.DictationOnlyMode = true);
            Assert.False(form.UsageCardVisibleForTests);
            Assert.False(settings.SaveUsageData);
        });
    }

    [Fact]
    public void Done_TurnedOffThenRevisited_StaysOff()
    {
        Sta.Run(() =>
        {
            using var form = OpenDone(out var settings);
            Assert.True(settings.SaveUsageData);
            form.UsageToggleForTests.Checked = false; // the user turns it off
            Assert.False(settings.SaveUsageData);
            form.ShowStepForTests(Core.WelcomeStep.TryIt);
            form.ShowStepForTests(Core.WelcomeStep.Done);
            Assert.False(form.UsageToggleCheckedForTests);
            Assert.False(settings.SaveUsageData);
        });
    }
}
