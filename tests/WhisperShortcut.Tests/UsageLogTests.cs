using System.Text.Json;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class UsageLogTests : IDisposable
{
    private readonly List<string> _folders = new();
    private DateTimeOffset _now = new(2026, 12, 10, 15, 0, 0, TimeSpan.FromHours(1));

    private string NewFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "usage-" + Guid.NewGuid().ToString("N"));
        _folders.Add(path);
        return path;
    }

    private UsageLog NewLog(string folder, bool enabled = true) => new(folder, () => enabled, () => _now);

    public void Dispose()
    {
        foreach (var f in _folders)
            try { if (Directory.Exists(f)) Directory.Delete(f, true); } catch (IOException) { }
    }

    private static string[] Lines(string path) => File.ReadAllLines(path).Where(l => l.Length > 0).ToArray();

    private static InteractionContext Ctx(string? app = null) => new(AppName: app, DurationMs: 2500, Language: "de", PromptVersion: "default");

    [Fact]
    public async Task Off_WritesNothing_AndCreatesNoFolder()
    {
        var folder = NewFolder();
        var log = NewLog(folder, enabled: false);
        log.LogTranscription("a", "m", "id", 1, Ctx());
        log.LogPrompt("s", "i", "r", "m", false, 1, "gemini", null, 0, Ctx());
        log.LogChat("u", "r", "m", "default");
        log.LogReadAloud("t", "m", "v", "app");
        log.LogSignal(OutcomeSignal.Pasted, InteractionMode.Transcription);
        log.NoteDictationStart(true);
        await log.FlushAsync();
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Transcription_WritesMacFieldNames_InOrder_NullsOmitted()
    {
        var folder = NewFolder();
        var log = NewLog(folder);
        _now = new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.FromHours(1));
        log.LogTranscription("Hallo Welt", "Gemini · m", "m", 120, Ctx("WINWORD"));
        log.LogTranscription("Grüße", null, null, null, new InteractionContext());
        await log.FlushAsync();
        var lines = Lines(Path.Combine(folder, "interactions-2026-12-10.jsonl"));
        Assert.Equal(
            "{\"ts\":\"2026-12-10T14:00:00.000Z\",\"mode\":\"transcription\",\"model\":\"Gemini · m\",\"result\":\"Hallo Welt\",\"transcriptionModel\":\"m\",\"latencyMs\":120,\"appName\":\"WINWORD\",\"durationMs\":2500,\"language\":\"de\",\"promptVersion\":\"default\"}",
            lines[0]);
        Assert.Contains("\"result\":\"Grüße\"", lines[1]);
    }

    [Fact]
    public async Task FileDay_IsLocal_TsIsUtc()
    {
        var folder = NewFolder();
        var log = NewLog(folder);
        _now = new DateTimeOffset(2026, 12, 11, 0, 30, 0, TimeSpan.FromHours(1));
        log.LogTranscription("x", null, null, null, new InteractionContext());
        await log.FlushAsync();
        var line = Assert.Single(Lines(Path.Combine(folder, "interactions-2026-12-11.jsonl")));
        Assert.Contains("\"ts\":\"2026-12-10T23:30:00.000Z\"", line);
    }

    [Fact]
    public async Task Pasted_ReferencesItsDictation_AndBlocksRestart()
    {
        var folder = NewFolder();
        var log = NewLog(folder);
        log.LogTranscription("eins", null, null, null, new InteractionContext());
        _now = _now.AddMilliseconds(20);
        log.LogTranscription("zwei", null, null, null, new InteractionContext());
        log.LogSignal(OutcomeSignal.Pasted, InteractionMode.Transcription);
        log.NoteDictationStart(true);
        await log.FlushAsync();
        var rows = log.ReadInteractions(2);
        var signals = log.ReadSignals(2);
        var pasted = Assert.Single(signals);
        Assert.Equal("pasted", pasted.Kind);
        Assert.Equal(rows[1].Ts, pasted.RefTs);
        Assert.Equal(0, pasted.GapMs);
    }

    [Fact]
    public async Task UnpastedRestart_Within20s_IsFlagged()
    {
        var folder = NewFolder();
        var log = NewLog(folder);
        log.LogTranscription("eins", null, null, null, new InteractionContext());
        var rowTs = UsageLogFiles.Timestamp(_now);
        _now = _now.AddSeconds(19);
        log.NoteDictationStart(false);
        await log.FlushAsync();
        var s = Assert.Single(log.ReadSignals(2));
        Assert.Equal("dictationRestart", s.Kind);
        Assert.Equal(rowTs, s.RefTs);
        Assert.Equal(19000, s.GapMs);
        Assert.Equal("false", s.Detail!["autoPasteAvailable"]);

        var folder2 = NewFolder();
        _now = new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.FromHours(1));
        var late = NewLog(folder2);
        late.LogTranscription("eins", null, null, null, new InteractionContext());
        _now = _now.AddSeconds(21);
        late.NoteDictationStart(false);
        await late.FlushAsync();
        Assert.Empty(late.ReadSignals(2));
    }

    [Fact]
    public async Task PromptRetry_SameSelectionWithin120s()
    {
        var folder = NewFolder();
        var log = NewLog(folder);
        log.LogPrompt("Text", "kürzer", "A", null, null, null, null, null, null, new InteractionContext());
        var firstTs = UsageLogFiles.Timestamp(_now);
        _now = _now.AddSeconds(30);
        log.LogPrompt(" Text ", "anders", "B", null, null, null, null, null, null, new InteractionContext());
        await log.FlushAsync();
        var s = Assert.Single(log.ReadSignals(2));
        Assert.Equal("promptRetry", s.Kind);
        Assert.Equal(firstTs, s.RefTs);
        Assert.Equal("30", s.Detail!["secondsSincePrevious"]);

        // different selection, too late, or an empty selection in between: no retry
        async Task<int> Count(Action<UsageLog> act)
        {
            var l = NewLog(NewFolder());
            _now = new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.FromHours(1));
            act(l);
            await l.FlushAsync();
            return l.ReadSignals(2).Count(x => x.Kind == "promptRetry");
        }
        void P(UsageLog l, string? sel) => l.LogPrompt(sel, "i", "completely unrelated reply", null, null, null, null, null, null, new InteractionContext());
        Assert.Equal(0, await Count(l => { P(l, "Text"); _now = _now.AddSeconds(30); P(l, "Anderer Text"); }));
        Assert.Equal(0, await Count(l => { P(l, "Text"); _now = _now.AddSeconds(121); P(l, "Text"); }));
        Assert.Equal(0, await Count(l => { P(l, "Text"); _now = _now.AddSeconds(10); P(l, null); _now = _now.AddSeconds(10); P(l, "Text"); }));
    }

    [Fact]
    public async Task PromptFollowUp_SelectingTheLastAnswer()
    {
        const string answer = "Sehr geehrte Frau Muster, vielen Dank für Ihre Nachricht";
        async Task<List<SignalLogEntry>> Run(string instruction, int seconds)
        {
            var log = NewLog(NewFolder());
            _now = new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.FromHours(1));
            log.LogPrompt(null, "schreib eine Antwort", answer, null, null, null, null, null, null, new InteractionContext());
            _now = _now.AddSeconds(seconds);
            log.LogPrompt(answer, instruction, "Neue Fassung", null, null, null, null, null, null, new InteractionContext());
            await log.FlushAsync();
            return log.ReadSignals(2).Where(s => s.Kind == "promptFollowUp").ToList();
        }
        var style = Assert.Single(await Run("etwas lockerer", 60));
        Assert.Equal("style", style.Detail!["kind"]);
        Assert.Equal("60", style.Detail["secondsSincePrevious"]);
        Assert.Equal("transform", Assert.Single(await Run("ins Englische übersetzen", 60)).Detail!["kind"]);
        Assert.Empty(await Run("etwas lockerer", 301));
    }

    [Fact]
    public void PromptFollowUpRules()
    {
        Assert.Equal(PromptFollowUp.Kind.Transform, PromptFollowUp.Classify("übersetz das kürzer"));
        Assert.Equal(PromptFollowUp.Kind.Other, PromptFollowUp.Classify("Tonne leeren"));
        Assert.Equal(PromptFollowUp.Kind.Style, PromptFollowUp.Classify("em-dash weg"));
        Assert.Equal(PromptFollowUp.Kind.Other, PromptFollowUp.Classify("Dashboard"));
        Assert.Equal(new[] { "hallo", "welt" }.OrderBy(x => x), PromptFollowUp.Words("Hallo, Welt! hallo").OrderBy(x => x));
        var a = new HashSet<int> { 1, 2, 3 };
        var b = new HashSet<int> { 1, 2, 3, 4, 5 }; // 3 / 5 = 0.6 exactly
        Assert.Equal(0.6, PromptFollowUp.Jaccard(a, b), 10);
        Assert.False(PromptFollowUp.IsFollowUp(a, b, TimeSpan.FromSeconds(10)));
        Assert.True(PromptFollowUp.IsFollowUp(new HashSet<int> { 1, 2, 3, 4 }, b, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task ReadAloud_CapsTextAt2000()
    {
        var log = NewLog(NewFolder());
        log.LogReadAloud(new string('a', 2500), "m", "v", "chrome");
        await log.FlushAsync();
        var row = Assert.Single(log.ReadInteractions(2));
        Assert.Equal(2001, row.Text!.Length);
        Assert.EndsWith("…", row.Text);
        Assert.Equal("readAloud", row.Mode);
    }

    [Fact]
    public void PromptVersion()
    {
        Assert.Equal("default", InteractionContext.PromptVersionOf("  "));
        Assert.Equal("ba7816bf", InteractionContext.PromptVersionOf(" abc "));
    }

    [Fact]
    public async Task Rotation_DeletesOnlyOldStreamFiles()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(Path.Combine(folder, "commands"));
        string Name(UsageLogFiles.Stream s, int daysAgo) => UsageLogFiles.FileName(s, _now.AddDays(-daysAgo));
        var old1 = Name(UsageLogFiles.Stream.Interactions, 91);
        var new1 = Name(UsageLogFiles.Stream.Interactions, 89);
        var old2 = Name(UsageLogFiles.Stream.Signals, 181);
        var new2 = Name(UsageLogFiles.Stream.Signals, 179);
        foreach (var n in new[] { old1, new1, old2, new2, "notes.txt", Path.Combine("commands", "x.md") })
            File.WriteAllText(Path.Combine(folder, n), "{}\n");
        var log = NewLog(folder, enabled: false); // rotation runs regardless of the gate
        await log.FlushAsync();
        Assert.False(File.Exists(Path.Combine(folder, old1)));
        Assert.False(File.Exists(Path.Combine(folder, old2)));
        Assert.True(File.Exists(Path.Combine(folder, new1)));
        Assert.True(File.Exists(Path.Combine(folder, new2)));
        Assert.True(File.Exists(Path.Combine(folder, "notes.txt")));
        Assert.True(File.Exists(Path.Combine(folder, "commands", "x.md")));
    }

    [Fact]
    public async Task DeleteAll_RemovesOnlyStreamFiles_AndForgetsMarkers()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(Path.Combine(folder, "commands"));
        File.WriteAllText(Path.Combine(folder, "commands", "x.md"), "x");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "x");
        var log = NewLog(folder);
        log.LogTranscription("eins", null, null, null, new InteractionContext());
        await log.FlushAsync();
        Assert.Equal(1, log.DeleteAll());
        Assert.True(File.Exists(Path.Combine(folder, "commands", "x.md")));
        Assert.True(File.Exists(Path.Combine(folder, "notes.txt")));
        Assert.Empty(Directory.GetFiles(folder, "interactions-*"));
        log.LogSignal(OutcomeSignal.Pasted, InteractionMode.Transcription);
        await log.FlushAsync();
        var s = Assert.Single(log.ReadSignals(2));
        Assert.Null(s.RefTs);
    }

    [Fact]
    public void Readers_SkipBlankAndMalformed_KeepUnknownMode()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "interactions-2026-12-10.jsonl");
        File.WriteAllLines(path, new[]
        {
            "{\"ts\":\"2026-12-10T10:00:00.000Z\",\"mode\":\"transcription\",\"result\":\"a\"}",
            "{\"ts\":\"2026-12-10T10:01:00.000Z\",\"mode\":\"prompt\",\"audioRef\":\"x\"}",
            "{\"ts\":\"2026-12-10T10:02:00.000Z\",\"mode\":\"geminiChat\"}",
            "{\"ts\":\"2026-12-10T10:03:00.000Z\",\"mode\":\"notAMode\"}",
            "",
            "   ",
            "{not json",
        });
        var log = NewLog(folder);
        var rows = log.ReadInteractions(2);
        Assert.Equal(4, rows.Count);
        Assert.Contains(rows, r => r.Mode == "notAMode");
        Assert.Equal("prompt", Assert.Single(log.ReadInteractions(2, "prompt")).Mode);
    }

    [Fact]
    public void Files_LastDays_MatchesTheMac()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(folder);
        foreach (var d in new[] { "2026-12-08", "2026-12-09", "2026-12-10" })
            File.WriteAllText(Path.Combine(folder, $"interactions-{d}.jsonl"), "");
        var files = UsageLogFiles.Files(UsageLogFiles.Stream.Interactions, folder, 2, _now).Select(Path.GetFileName).ToList();
        Assert.Equal(new[] { "interactions-2026-12-09.jsonl", "interactions-2026-12-10.jsonl" }, files);
    }

    [Fact]
    public void ParseTimestamp_BothForms()
    {
        Assert.Equal(new DateTimeOffset(2026, 10, 19, 5, 28, 33, 481, TimeSpan.Zero), UsageLogFiles.ParseTimestamp("2026-10-19T05:28:33.481Z"));
        Assert.Equal(new DateTimeOffset(2026, 10, 19, 5, 28, 0, TimeSpan.Zero), UsageLogFiles.ParseTimestamp("2026-10-19T05:28:00Z"));
        Assert.Equal(new DateTimeOffset(2026, 10, 19, 5, 28, 0, TimeSpan.Zero), UsageLogFiles.ParseTimestamp("2026-10-19T05:28:00+00:00"));
        Assert.Null(UsageLogFiles.ParseTimestamp("not-a-date"));
        var at = new DateTimeOffset(2026, 12, 10, 14, 3, 7, 481, TimeSpan.Zero);
        Assert.True(Math.Abs((UsageLogFiles.ParseTimestamp(UsageLogFiles.Timestamp(at))!.Value - at).TotalMilliseconds) < 1);
    }

    [Fact]
    public async Task ConcurrentWrites_StayWholeLines()
    {
        var log = NewLog(NewFolder());
        Parallel.For(0, 200, i => log.LogSignal(OutcomeSignal.NoSpeechDetected, null));
        await log.FlushAsync();
        Assert.Equal(200, log.ReadSignals(2).Count);
    }

    [Fact]
    public async Task SignalDetail_IsWrittenAsAnObjectOfStrings()
    {
        var folder = NewFolder();
        var log = NewLog(folder);
        log.LogSignal(OutcomeSignal.Pasted, null, new Dictionary<string, string> { ["chars"] = "12", ["targetBundleId"] = "chrome" });
        await log.FlushAsync();
        var line = Assert.Single(Lines(Path.Combine(folder, "signals-2026-12-10.jsonl")));
        using var doc = JsonDocument.Parse(line);
        var detail = doc.RootElement.GetProperty("detail");
        Assert.Equal(JsonValueKind.Object, detail.ValueKind);
        Assert.All(detail.EnumerateObject(), p => Assert.Equal(JsonValueKind.String, p.Value.ValueKind));
        Assert.Equal("12", detail.GetProperty("chars").GetString());
    }

    [Fact]
    public void DefaultDirectory_IsUsageDataUnderTheLocalFolder()
    {
        Assert.Equal(Path.Combine(AppData.LocalFolder, "UsageData"), UsageLog.DefaultDirectory);
    }
}
