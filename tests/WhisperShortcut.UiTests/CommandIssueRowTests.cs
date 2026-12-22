using System.Windows.Forms;

namespace WhisperShortcut.UiTests;

/// <summary>Chat → Befehle: a file that could not be loaded gets a row like the Mac's issueRow.</summary>
public sealed class CommandIssueRowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wsw-uitests-" + Guid.NewGuid().ToString("N"));

    public CommandIssueRowTests()
    {
        Directory.CreateDirectory(_dir);
        Core.Log.Init(Path.Combine(_dir, "test.log"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Theory]
    [InlineData(true, "Unbekannter Bereich „x“ – trotzdem geladen.")]
    [InlineData(false, "Unbekannter Bereich „x“ – nicht geladen.")]
    public void IssueRow_SaysWhetherTheFileWasLoaded_AndHasNoButtonsWithoutAFile(bool warning, string expected) => Sta.Run(() =>
    {
        var settings = Core.Settings.Load(Path.Combine(_dir, "settings.json"), new Core.PlainSecretProtector());
        using var form = new SettingsForm(settings, new OfflineEngine(settings), new Core.GeminiClient(settings),
            new Core.OpenAiClient(settings), new UpdateService(settings, () => true, () => { }));
        using var row = form.IssueRowForTests(new Core.UserCommandIssue("gibt-es-nicht-" + Guid.NewGuid().ToString("N") + ".md", "Unbekannter Bereich „x“.", warning));
        var texts = All(row).OfType<Label>().Select(l => l.Text).ToList();
        Assert.Contains(expected, texts);
        Assert.Empty(All(row).OfType<Button>());
    });

    private static IEnumerable<Control> All(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));
}
