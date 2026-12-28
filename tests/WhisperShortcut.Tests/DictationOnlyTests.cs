using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>"Nur Diktat" (Mac DictationOnlyModeTests.swift): the flag, what it hides, and the tour card's defaults.</summary>
public class DictationOnlyTests
{
    private static Settings Fresh() =>
        Settings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json"), new PlainSecretProtector());

    private static readonly SettingsNavPage[] AllPages = Enum.GetValues<SettingsNavPage>();

    [Fact]
    public void OffByDefault()
    {
        var s = Fresh();
        Assert.False(s.DictationOnlyMode);
        Assert.Null(s.DictationOnlySnapshot);
    }

    [Fact]
    public void SetEnabled_WritesFlag()
    {
        var s = Fresh();
        Assert.True(DictationOnly.SetEnabled(s, true, busy: false));
        Assert.True(s.DictationOnlyMode);
        Assert.True(DictationOnly.SetEnabled(s, false, busy: false));
        Assert.False(s.DictationOnlyMode);
    }

    [Fact]
    public void SetEnabled_RefusedWhileBusy()
    {
        var s = Fresh();
        Assert.False(DictationOnly.SetEnabled(s, true, busy: true));
        Assert.False(s.DictationOnlyMode);
        s.DictationOnlyMode = true;
        Assert.False(DictationOnly.SetEnabled(s, false, busy: true));
        Assert.True(s.DictationOnlyMode);
    }

    [Fact]
    public void OnThenOff_LeavesOtherSettingsUntouched()
    {
        var s = Fresh();
        s.Glossary = new() { "Alpha" };
        s.SetKey(HotkeyAction.Prompt, "Alt+9");
        s.OfflineMode = true;
        var original = s.Fingerprint();
        DictationOnlySettingsSwitch.Change(s, true, busy: false);
        Assert.NotEqual(original, s.Fingerprint());      // the flag itself is saved
        Assert.Equal(original, Masked(s, on: false));    // nothing else moved
        DictationOnlySettingsSwitch.Change(s, false, busy: false);
        Assert.Equal(original, s.Fingerprint());
    }

    // The fingerprint with the mode flag forced to a value, so two fingerprints differ in nothing else.
    private static string Masked(Settings s, bool on)
    {
        bool before = s.DictationOnlyMode;
        s.DictationOnlyMode = on;
        var fp = s.Fingerprint();
        s.DictationOnlyMode = before;
        return fp;
    }

    [Fact]
    public void Pages_AllWhenOff_FourWhenOn()
    {
        Assert.Equal(AllPages, DictationOnly.VisiblePages(AllPages, enabled: false, speechIsCloud: true));
        Assert.Equal(new[] { SettingsNavPage.General, SettingsNavPage.Privacy, SettingsNavPage.Dictate, SettingsNavPage.Info },
            DictationOnly.VisiblePages(AllPages, enabled: true, speechIsCloud: false));
    }

    [Fact]
    public void Pages_AccountsFollowsCloudSpeech()
    {
        Assert.Contains(SettingsNavPage.Accounts, DictationOnly.VisiblePages(AllPages, true, speechIsCloud: true));
        Assert.DoesNotContain(SettingsNavPage.Accounts, DictationOnly.VisiblePages(AllPages, true, speechIsCloud: false));
    }

    [Fact]
    public void ReachablePage()
    {
        Assert.Equal(SettingsNavPage.Dictate, DictationOnly.ReachablePage(SettingsNavPage.Accounts, true, speechIsCloud: false));
        Assert.Equal(SettingsNavPage.Accounts, DictationOnly.ReachablePage(SettingsNavPage.Accounts, true, speechIsCloud: true));
        Assert.Equal(SettingsNavPage.General, DictationOnly.ReachablePage(SettingsNavPage.Chat, true, speechIsCloud: false));
        Assert.Equal(SettingsNavPage.Dictate, DictationOnly.ReachablePage(SettingsNavPage.Dictate, true, speechIsCloud: false));
        Assert.Equal(SettingsNavPage.Chat, DictationOnly.ReachablePage(SettingsNavPage.Chat, false, speechIsCloud: false));
    }

    [Fact]
    public void TrayRows_AllWhenOff_KeptSetWhenOn()
    {
        var rows = Enum.GetValues<TrayRow>();
        Assert.All(rows, r => Assert.True(DictationOnly.ShowsRow(r, enabled: false)));
        var kept = rows.Where(r => DictationOnly.ShowsRow(r, enabled: true)).OrderBy(r => r).ToArray();
        Assert.Equal(new[] { TrayRow.Dictate, TrayRow.Glossary, TrayRow.Live, TrayRow.Settings, TrayRow.CheckUpdates, TrayRow.InstallUpdate, TrayRow.Quit }
            .OrderBy(r => r).ToArray(), kept);
        Assert.Equal(new[] { TrayRow.Proposals, TrayRow.CheckUpdates, TrayRow.InstallUpdate }.OrderBy(r => r).ToArray(),
            rows.Where(DictationOnly.OwnsVisibility).OrderBy(r => r).ToArray());
    }

    [Theory]
    [InlineData(HotkeyAction.Dictate, true)]
    [InlineData(HotkeyAction.LiveDictate, true)]
    [InlineData(HotkeyAction.Glossary, true)]
    [InlineData(HotkeyAction.OpenSettings, true)]
    [InlineData(HotkeyAction.Prompt, false)]
    [InlineData(HotkeyAction.Screenshot, false)]
    [InlineData(HotkeyAction.ReadAloud, false)]
    [InlineData(HotkeyAction.Chat, false)]
    [InlineData(HotkeyAction.Meeting, false)]
    [InlineData(HotkeyAction.TemplatePicker, false)]
    [InlineData(HotkeyAction.Template, false)]
    public void Shortcuts_AllRegisterWhenOff_OnlyDictationAndSettingsWhenOn(HotkeyAction action, bool registersWhenOn)
    {
        Assert.True(DictationOnly.RegistersShortcut(action, enabled: false));
        Assert.Equal(registersWhenOn, DictationOnly.RegistersShortcut(action, enabled: true));
    }

    [Fact]
    public void Shortcuts_TheoryCoversEveryAction()
    {
        // Guards the theory above: a new HotkeyAction must be decided here.
        var decided = typeof(DictationOnlyTests).GetMethod(nameof(Shortcuts_AllRegisterWhenOff_OnlyDictationAndSettingsWhenOn))!
            .GetCustomAttributes(typeof(InlineDataAttribute), false).Cast<InlineDataAttribute>().Select(a => (HotkeyAction)a.GetData(null!).First()[0]).ToHashSet();
        Assert.Equal(Enum.GetValues<HotkeyAction>().ToHashSet(), decided);
    }

    [Fact]
    public void Blocks_OnlyWhenOn()
    {
        var s = Fresh();
        Assert.False(DictationOnly.Blocks(s, "Chat"));
        s.DictationOnlyMode = true;
        Assert.True(DictationOnly.Blocks(s, "Chat"));
    }

    [Fact]
    public void DownloadPendingMessage_TwoTexts()
    {
        var running = DictationOnly.DownloadPendingMessage(true);
        var idle = DictationOnly.DownloadPendingMessage(false);
        Assert.NotEqual(running, idle);
        Assert.Contains("läuft", running);
        Assert.Contains("Einstellungen → Diktieren", idle);
    }

    // ---- defaults ----

    [Theory]
    [InlineData("de", PunctuationMode.SpokenOnly)]
    [InlineData("en", PunctuationMode.Automatic)]
    public void Apply_SetsOfflineLiveAndGermanPunctuation(string lang, PunctuationMode expected)
    {
        var s = Fresh();
        var result = DictationOnlyDefaults.Apply(s, lang);
        Assert.False(result.AlreadyApplied);
        Assert.True(s.OfflineMode);
        Assert.Equal(DictateMode.Live, s.DictateMode);
        Assert.Equal(expected, s.PunctuationMode);
        Assert.NotNull(s.DictationOnlySnapshot);
    }

    [Fact]
    public void Apply_Twice_ChangesNothing()
    {
        var s = Fresh();
        DictationOnlyDefaults.Apply(s, "de");
        s.DictateMode = DictateMode.Dictate; // the user changed a value since
        var before = s.Fingerprint();
        var second = DictationOnlyDefaults.Apply(s, "en");
        Assert.True(second.AlreadyApplied);
        Assert.Equal(before, s.Fingerprint());
    }

    [Fact]
    public void Apply_ThenRestore_GivesEveryValueBack()
    {
        var s = Fresh();
        s.PunctuationMode = PunctuationMode.Automatic;
        var before = s.Fingerprint();
        DictationOnlyDefaults.Apply(s, "de");
        Assert.NotEqual(before, s.Fingerprint());
        Assert.True(DictationOnlyDefaults.Restore(s));
        Assert.Equal(before, s.Fingerprint());
        Assert.Null(s.DictationOnlySnapshot);
    }

    [Fact]
    public void Restore_WithoutSnapshot_ChangesNothing()
    {
        var s = Fresh();
        s.OfflineMode = true;
        var before = s.Fingerprint();
        Assert.False(DictationOnlyDefaults.Restore(s));
        Assert.Equal(before, s.Fingerprint());
    }

    [Fact]
    public void Restore_KeepsValueUserChanged()
    {
        var s = Fresh();
        DictationOnlyDefaults.Apply(s, "de");
        s.DictateMode = DictateMode.Dictate; // by hand, back to the old value... which differs from the applied Live
        s.PunctuationMode = PunctuationMode.Automatic;
        DictationOnlyDefaults.Restore(s);
        Assert.Equal(DictateMode.Dictate, s.DictateMode);
        Assert.Equal(PunctuationMode.Automatic, s.PunctuationMode);
        Assert.False(s.OfflineMode); // untouched by the user: restored
    }

    [Fact]
    public void Restore_KeepsOfflineUserTurnedOff()
    {
        var s = Fresh();
        DictationOnlyDefaults.Apply(s, "en");
        s.OfflineMode = false; // the user turned it off since
        DictationOnlyDefaults.Restore(s);
        Assert.False(s.OfflineMode);
    }

    [Fact]
    public void Restore_OfflineAlreadyOnBefore_StaysOn()
    {
        var s = Fresh();
        s.OfflineMode = true;
        DictationOnlyDefaults.Apply(s, "en");
        DictationOnlyDefaults.Restore(s);
        Assert.True(s.OfflineMode);
    }

    [Fact]
    public void ApplyAgainAfterRestore()
    {
        var s = Fresh();
        DictationOnlyDefaults.Apply(s, "en");
        DictationOnlyDefaults.Restore(s);
        var again = DictationOnlyDefaults.Apply(s, "de");
        Assert.False(again.AlreadyApplied);
        Assert.Equal(DictateMode.Live, s.DictateMode);
        Assert.Equal(PunctuationMode.SpokenOnly, s.PunctuationMode);
    }

    [Fact]
    public void SettingsSwitch_OffRestores_OnNeverApplies()
    {
        var s = Fresh();
        DictationOnlySettingsSwitch.Change(s, true, busy: false);
        Assert.True(s.DictationOnlyMode);
        Assert.False(s.OfflineMode); // on never applies the defaults
        Assert.Null(s.DictationOnlySnapshot);

        DictationOnlyDefaults.Apply(s, "de"); // as the tour card does
        Assert.True(s.OfflineMode);
        Assert.Equal(DictationOnlySwitchOutcome.Changed, DictationOnlySettingsSwitch.Change(s, false, busy: false));
        Assert.False(s.DictationOnlyMode);
        Assert.False(s.OfflineMode);
        Assert.Equal(DictateMode.Dictate, s.DictateMode);
        Assert.Null(s.DictationOnlySnapshot);
    }

    [Fact]
    public void SettingsSwitch_Refused_WritesNothing()
    {
        var s = Fresh();
        var before = s.Fingerprint();
        Assert.Equal(DictationOnlySwitchOutcome.RefusedWhileBusy, DictationOnlySettingsSwitch.Change(s, true, busy: true));
        Assert.Equal(before, s.Fingerprint());
        s.DictationOnlyMode = true;
        DictationOnlyDefaults.Apply(s, "de");
        before = s.Fingerprint();
        Assert.Equal(DictationOnlySwitchOutcome.RefusedWhileBusy, DictationOnlySettingsSwitch.Change(s, false, busy: true));
        Assert.Equal(before, s.Fingerprint());
    }

    [Fact]
    public void Snapshot_SurvivesSaveAndLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        s.DictationOnlyMode = true;
        DictationOnlyDefaults.Apply(s, "de");
        s.Save();
        var t = Settings.Load(path, new PlainSecretProtector());
        Assert.True(t.DictationOnlyMode);
        Assert.Equal(s.DictationOnlySnapshot, t.DictationOnlySnapshot);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
