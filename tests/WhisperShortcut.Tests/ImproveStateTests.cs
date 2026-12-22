using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class ImproveStateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wsw-improve-" + Guid.NewGuid().ToString("N"));
    private string PathOf => Path.Combine(_dir, "improve.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void Suppression_IsRemembered_PerValue()
    {
        var s = new ImproveState(null);
        Assert.False(s.IsSuppressed("a", "Off"));
        s.Suppress("a", "Off");
        Assert.True(s.IsSuppressed("a", "Off"));
        Assert.False(s.IsSuppressed("a", "off"));
        Assert.False(s.IsSuppressed("a", "On"));
        Assert.Equal("Off", s.StoredLabel("a"));
        s.Clear("a");
        Assert.Null(s.StoredLabel("a"));
        Assert.False(s.IsSuppressed("a", "Off"));
    }

    [Fact]
    public void RoundTrip_ThroughAFile_KeepsSuppressionsAndReviewModel()
    {
        var s = new ImproveState(PathOf);
        s.Suppress("clipboard.auto_paste", "Off");
        s.ReviewModel = new ChatModelRef(Engine.OpenAI, "gpt-6-sol");

        var again = new ImproveState(PathOf);
        Assert.True(again.IsSuppressed("clipboard.auto_paste", "Off"));
        Assert.Equal(new ChatModelRef(Engine.OpenAI, "gpt-6-sol"), again.ReviewModel);
        var text = File.ReadAllText(PathOf);
        Assert.Contains("\"suppressions\"", text);
        Assert.Contains("\"reviewModel\"", text);
        Assert.Contains("\"openAI\"", text);
        Assert.False(File.Exists(PathOf + ".tmp"));

        again.ReviewModel = null;
        Assert.Null(new ImproveState(PathOf).ReviewModel);
    }

    [Fact]
    public void MissingFile_IsEmpty()
    {
        var s = new ImproveState(PathOf);
        Assert.Null(s.ReviewModel);
        Assert.False(s.IsSuppressed("x", "y"));
    }

    [Fact]
    public void CorruptFile_IsEmpty_AndTheNextWriteHeals()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathOf, "{ this is not json");
        var s = new ImproveState(PathOf);
        Assert.Null(s.ReviewModel);
        Assert.Null(s.StoredLabel("x"));
        s.Suppress("x", "y");
        Assert.True(new ImproveState(PathOf).IsSuppressed("x", "y"));
    }

    [Fact]
    public void NullPath_WritesNothing()
    {
        var s = new ImproveState(null);
        s.Suppress("a", "b");
        s.ReviewModel = new ChatModelRef(Engine.Gemini, "gemini-4-neon");
        Assert.True(s.IsSuppressed("a", "b"));
        Assert.False(Directory.Exists(_dir));
    }

    [Fact]
    public void DefaultPath_IsNextToTheSettings() =>
        Assert.Equal(Path.Combine(AppData.SettingsFolder, "improve.json"), ImproveState.DefaultPath);
}
