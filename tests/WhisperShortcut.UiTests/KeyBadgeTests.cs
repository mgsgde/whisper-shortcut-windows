namespace WhisperShortcut.UiTests;

/// <summary>Konten: the status capsule next to each key heading (Mac APIKeyStatusChip).</summary>
public sealed class KeyBadgeTests
{
    [Theory]
    [InlineData(Core.KeyCheck.Ok, "Verbunden", "Good")]
    [InlineData(Core.KeyCheck.Invalid, "Ungültiger Schlüssel", "Bad")]
    [InlineData(Core.KeyCheck.Forbidden, "Ungültiger Schlüssel", "Bad")]
    [InlineData(Core.KeyCheck.NoConnection, "Nicht geprüft", "Caution")]
    [InlineData(Core.KeyCheck.Other, "Nicht geprüft", "Caution")]
    public void BadgeFor_FollowsTheMacStates(Core.KeyCheck result, string text, string tone)
    {
        var (badgeText, badgeTone, _) = SettingsForm.KeyField.BadgeFor(result);
        Assert.Equal(text, badgeText);
        Assert.Equal(tone, badgeTone.ToString());
    }

    [Fact]
    public void Badge_SaysNotSetForAnEmptyField_AndNotCheckedForAStoredKey() => Sta.Run(() =>
    {
        using var empty = new SettingsForm.KeyField("", (_, _) => Task.FromResult(Core.KeyCheck.Ok), _ => ("", Tone.Secondary), _ => false);
        Assert.Equal("Nicht festgelegt", empty.Badge.Text);
        using var stored = new SettingsForm.KeyField("AIzaSyExampleExampleExample", (_, _) => Task.FromResult(Core.KeyCheck.Ok), _ => ("", Tone.Secondary), _ => false);
        Assert.Equal("Nicht geprüft", stored.Badge.Text);
        empty.Box.Text = "x";
        Assert.Equal("Nicht geprüft", empty.Badge.Text);
    });
}
