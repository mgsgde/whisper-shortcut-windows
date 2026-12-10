using System.Reflection;
using System.Windows.Forms;

namespace WhisperShortcut.UiTests;

/// <summary>Dictate Prompt → Schnellanweisungen: a list with up / remove / add like the Mac's QuickPromptsSection.</summary>
public sealed class QuickInstructionListTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wsw-uitests-" + Guid.NewGuid().ToString("N"));

    public QuickInstructionListTests()
    {
        Directory.CreateDirectory(_dir);
        Core.Log.Init(Path.Combine(_dir, "test.log"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void UpRemoveAdd_ChangeTheRows_AndAddStopsAtTheMaximum() => Sta.Run(() =>
    {
        var settings = Core.Settings.Load(Path.Combine(_dir, "settings.json"), new Core.PlainSecretProtector());
        settings.QuickActions = new List<string> { "A", "B", "C" };
        using var form = new SettingsForm(settings, new OfflineEngine(settings), new Core.GeminiClient(settings),
            new Core.OpenAiClient(settings), new UpdateService(settings, () => true, () => { }));
        _ = form.Handle;
        Assert.Equal(new[] { "A", "B", "C" }, form.QuickTextsForTests);
        Assert.False(Find(form, "Schnellanweisung 1 nach oben").Enabled);

        Click(Find(form, "Schnellanweisung 3 nach oben"));
        Assert.Equal(new[] { "A", "C", "B" }, form.QuickTextsForTests);

        Click(Find(form, "Schnellanweisung 1 entfernen"));
        Assert.Equal(new[] { "C", "B" }, form.QuickTextsForTests);

        var add = Find(form, "+ Anweisung hinzufügen");
        for (int i = 0; i < 20 && add.Enabled; i++) Click(add);
        Assert.Equal(Core.QuickActionList.Max, form.QuickTextsForTests.Count);
        Assert.Equal("", form.QuickTextsForTests[^1]);
    });

    private static Control Find(Control root, string name) =>
        All(root).First(c => c.AccessibleName == name || (c.AccessibleName == null && c.Text == name));

    private static IEnumerable<Control> All(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));

    private static void Click(Control c) =>
        typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(c, new object[] { EventArgs.Empty });
}
