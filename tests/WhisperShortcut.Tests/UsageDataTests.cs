using System.Reflection;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class UsageDataTests
{
    private static string NewPath() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void Policy_TruthTable()
    {
        foreach (var save in new[] { false, true })
            foreach (var offline in new[] { false, true })
                foreach (var nurDiktat in new[] { false, true })
                    Assert.Equal(save && !offline && !nurDiktat, UsageLogPolicy.IsEnabled(save, offline, nurDiktat));
        Assert.True(UsageLogPolicy.IsEnabled(true, false, false));
    }

    [Fact]
    public void TourDefault_ShouldTurnOn_OnlyWhenAllFalse()
    {
        foreach (var a in new[] { false, true })
            foreach (var b in new[] { false, true })
                foreach (var c in new[] { false, true })
                    foreach (var d in new[] { false, true })
                        Assert.Equal(!a && !b && !c && !d, UsageDataTourDefault.ShouldTurnOn(a, b, c, d));
    }

    [Fact]
    public void TourDefault_FreshInstall_SetsSwitchAndMarker()
    {
        var s = Settings.Load(NewPath(), new PlainSecretProtector());
        Assert.False(s.SaveUsageData);
        Assert.True(UsageDataTourDefault.ApplyIfNeeded(s));
        Assert.True(s.SaveUsageData);
        Assert.True(s.SaveUsageDataTourDefaultApplied);
    }

    [Fact]
    public void TourDefault_TurnedOffStaysOff()
    {
        var s = Settings.Load(NewPath(), new PlainSecretProtector());
        UsageDataTourDefault.ApplyIfNeeded(s);
        s.SaveUsageData = false;
        Assert.False(UsageDataTourDefault.ApplyIfNeeded(s));
        Assert.False(s.SaveUsageData);
    }

    [Fact]
    public void TourDefault_AllFeaturesThenNurDiktat_TurnsSwitchOff_AndAllFeaturesAgainTurnsItOn()
    {
        // Device test #134: Alle Funktionen → last step (switch on) → back → Nur Diktat must leave it off.
        var s = Settings.Load(NewPath(), new PlainSecretProtector());
        Assert.True(UsageDataTourDefault.ApplyIfNeeded(s));
        s.DictationOnlyMode = true;
        Assert.True(UsageDataTourDefault.TurnOffForDictationOnly(s));
        Assert.False(s.SaveUsageData);
        Assert.False(s.SaveUsageDataTourDefaultApplied);
        Assert.False(UsageLogPolicy.IsEnabled(s));
        // Back to Alle Funktionen before finishing: the last step turns it on again, visibly.
        s.DictationOnlyMode = false;
        Assert.True(UsageDataTourDefault.ApplyIfNeeded(s));
        Assert.True(s.SaveUsageData);
    }

    [Fact]
    public void TurnOffForDictationOnly_AfterTourCompleted_KeepsMarker()
    {
        var s = Settings.Load(NewPath(), new PlainSecretProtector());
        s.SaveUsageData = true;
        s.SaveUsageDataTourDefaultApplied = true;
        s.WelcomeCompleted = true;
        Assert.True(UsageDataTourDefault.TurnOffForDictationOnly(s));
        Assert.False(s.SaveUsageData);
        Assert.True(s.SaveUsageDataTourDefaultApplied);
    }

    [Fact]
    public void Gate_NurDiktatViaSettings_StopsWriting()
    {
        // The Allgemein switch only hides (Mac); the gate alone keeps the log from writing.
        var s = Settings.Load(NewPath(), new PlainSecretProtector());
        s.SaveUsageData = true;
        Assert.True(UsageLogPolicy.IsEnabled(s));
        Assert.Equal(DictationOnlySwitchOutcome.Changed, DictationOnlySettingsSwitch.Change(s, true, busy: false));
        Assert.False(UsageLogPolicy.IsEnabled(s));
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("nurDiktat")]
    [InlineData("offline")]
    public void TourDefault_Excluded_WritesNothing(string which)
    {
        var s = Settings.Load(NewPath(), new PlainSecretProtector());
        if (which == "completed") s.WelcomeCompleted = true;
        if (which == "nurDiktat") s.DictationOnlyMode = true;
        if (which == "offline") s.OfflineMode = true;
        Assert.False(UsageDataTourDefault.ApplyIfNeeded(s));
        Assert.False(s.SaveUsageData);
        Assert.False(s.SaveUsageDataTourDefaultApplied);
    }

    [Fact]
    public void ExistingFile_StaysOff()
    {
        var path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"apiKeyProtected\":\"AIzaKEY\"}");
        var s = Settings.Load(path, new PlainSecretProtector());
        Assert.True(s.WelcomeCompleted); // an install from before the tour counts as finished
        Assert.False(s.SaveUsageData);
        Assert.False(UsageDataTourDefault.ApplyIfNeeded(s));
        Assert.False(s.SaveUsageData);
    }

    [Fact]
    public void Copy_IsDuForm()
    {
        var texts = typeof(UsageDataCopy).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.NotEmpty(texts);
        foreach (var t in texts)
        {
            // "Sie verlassen den PC nicht" is the third person (Diktate, Prompts, Chats); only the formal address is wrong.
            Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"\bIhr(e|en|er|em|es)?\b|\bIhnen\b|\bSie (können|müssen|haben|sind|werden|möchten|wollen|diktieren)\b"), t);
            Assert.DoesNotContain("Mac", t);
        }
    }
}
