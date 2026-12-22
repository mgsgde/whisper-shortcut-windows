using System.Reflection;
using System.Windows.Forms;

namespace WhisperShortcut.UiTests;

/// <summary>Vorlesen → Sprachmodell: tiles like on Diktieren; a tile sets the stored model and a restored model shows in the tiles.</summary>
public sealed class ReadAloudPickerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wsw-uitests-" + Guid.NewGuid().ToString("N"));

    public ReadAloudPickerTests()
    {
        Directory.CreateDirectory(_dir);
        Core.Log.Init(Path.Combine(_dir, "test.log"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void TileSetsStoredModel_AndStoredModelSelectsTile() => Sta.Run(() =>
    {
        var settings = Core.Settings.Load(Path.Combine(_dir, "settings.json"), new Core.PlainSecretProtector());
        using var form = new SettingsForm(settings, new OfflineEngine(settings), new Core.GeminiClient(settings),
            new Core.OpenAiClient(settings), new UpdateService(settings, () => true, () => { }));
        _ = form.Handle;

        Click(Tile(form, "Windows-Stimme"));
        Assert.Equal(Core.ReadAloud.SystemModel, form.ReadAloudModelForTests);

        form.SetReadAloudModelForTests("gemini-3.8-flash-tts");
        Assert.True(Tile(form, "Gemini 3.8 Flash TTS").Selected);
        Assert.False(Tile(form, "Windows-Stimme").Selected);
    });

    private static ModelTile Tile(SettingsForm form, string name) =>
        form.PickerTilesForTests.OfType<ModelTile>().First(t => t.AccessibleName!.StartsWith(name + ",", StringComparison.Ordinal) || t.AccessibleName == name);

    private static void Click(Control c) =>
        typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(c, new object[] { EventArgs.Empty });
}
