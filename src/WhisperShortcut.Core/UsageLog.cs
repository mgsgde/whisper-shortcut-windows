using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WhisperShortcut.Core;

/// <summary>The stored <c>mode</c> of an interaction row: the Mac's JSONL spellings (Mac InteractionMode).</summary>
public static class InteractionMode
{
    public const string Transcription = "transcription";
    public const string Prompt = "prompt";
    /// <summary>Every chat provider (the Mac's raw value predates the others).</summary>
    public const string Chat = "geminiChat";
    public const string ReadAloud = "readAloud";
}

/// <summary>What the user did after an interaction, when that is a verdict on it (Mac OutcomeSignal). Content-free.</summary>
public enum OutcomeSignal
{
    Pasted, DictationRestart, CancelledWhileProcessing, ChatStopped, ChatRetry, ChatAbandoned, PromptRetry,
    PromptFollowUp, PromptNoSelection, RequestTimedOut, NoSpeechDetected, NoInputSignal, GlossaryEchoRemoved,
    ReadAloudStopped,
}

public static class OutcomeSignals
{
    /// <summary>The JSONL <c>kind</c>: the Mac raw value (camelCase of the name).</summary>
    public static string Token(OutcomeSignal s) => s switch
    {
        OutcomeSignal.Pasted => "pasted",
        OutcomeSignal.DictationRestart => "dictationRestart",
        OutcomeSignal.CancelledWhileProcessing => "cancelledWhileProcessing",
        OutcomeSignal.ChatStopped => "chatStopped",
        OutcomeSignal.ChatRetry => "chatRetry",
        OutcomeSignal.ChatAbandoned => "chatAbandoned",
        OutcomeSignal.PromptRetry => "promptRetry",
        OutcomeSignal.PromptFollowUp => "promptFollowUp",
        OutcomeSignal.PromptNoSelection => "promptNoSelection",
        OutcomeSignal.RequestTimedOut => "requestTimedOut",
        OutcomeSignal.NoSpeechDetected => "noSpeechDetected",
        OutcomeSignal.NoInputSignal => "noInputSignal",
        OutcomeSignal.GlossaryEchoRemoved => "glossaryEchoRemoved",
        OutcomeSignal.ReadAloudStopped => "readAloudStopped",
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };
}

/// <summary>One tool a chat turn called: name and outcome, never arguments or results (Mac InteractionToolCall).</summary>
public sealed class InteractionToolCall
{
    public const int MaxErrorCharacters = 200;
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("ok")] public bool Ok { get; init; }
    [JsonPropertyName("error")] public string? Error { get; init; }

    public static InteractionToolCall Of(string name, bool ok, string? error = null)
    {
        var t = error?.Trim();
        return new() { Name = name, Ok = ok, Error = ok || string.IsNullOrEmpty(t) ? null : t.Length > MaxErrorCharacters ? t[..MaxErrorCharacters] : t };
    }
}

/// <summary>One interaction row (Mac InteractionLogEntry). Property declaration order is the JSON key order.</summary>
public sealed class InteractionLogEntry
{
    [JsonPropertyName("ts")] public string Ts { get; init; } = "";
    [JsonPropertyName("mode")] public string Mode { get; init; } = "";
    [JsonPropertyName("model")] public string? Model { get; init; }
    [JsonPropertyName("result")] public string? Result { get; init; }
    [JsonPropertyName("selectedText")] public string? SelectedText { get; init; }
    [JsonPropertyName("userInstruction")] public string? UserInstruction { get; init; }
    [JsonPropertyName("modelResponse")] public string? ModelResponse { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("voice")] public string? Voice { get; init; }
    [JsonPropertyName("transcriptionModel")] public string? TranscriptionModel { get; init; }
    [JsonPropertyName("hadScreenshot")] public bool? HadScreenshot { get; init; }
    [JsonPropertyName("fieldContextChars")] public int? FieldContextChars { get; init; }
    [JsonPropertyName("historyTurns")] public int? HistoryTurns { get; init; }
    [JsonPropertyName("latencyMs")] public int? LatencyMs { get; init; }
    [JsonPropertyName("provider")] public string? Provider { get; init; }
    [JsonPropertyName("loadMs")] public int? LoadMs { get; init; }
    [JsonPropertyName("template")] public string? Template { get; init; }
    [JsonPropertyName("appBundleId")] public string? AppBundleId { get; init; }
    [JsonPropertyName("appName")] public string? AppName { get; init; }
    [JsonPropertyName("durationMs")] public int? DurationMs { get; init; }
    [JsonPropertyName("language")] public string? Language { get; init; }
    [JsonPropertyName("promptVersion")] public string? PromptVersion { get; init; }
    [JsonPropertyName("toolCalls")] public List<InteractionToolCall>? ToolCalls { get; init; }
}

/// <summary>One outcome-signal row (Mac SignalLogEntry). Never holds user text.</summary>
public sealed class SignalLogEntry
{
    [JsonPropertyName("ts")] public string Ts { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    [JsonPropertyName("refTs")] public string? RefTs { get; init; }
    [JsonPropertyName("mode")] public string? Mode { get; init; }
    [JsonPropertyName("gapMs")] public int? GapMs { get; init; }
    [JsonPropertyName("detail")] public Dictionary<string, string>? Detail { get; init; }
}

/// <summary>The circumstances of a row that are not its text (Mac InteractionContext). All optional.</summary>
public sealed record InteractionContext(string? AppBundleId = null, string? AppName = null, int? DurationMs = null,
    string? Language = null, string? PromptVersion = null)
{
    /// <summary>First 8 hex characters of SHA-256 of the trimmed text; "default" when blank (Mac promptVersion(of:)).</summary>
    public static string PromptVersionOf(string? sectionText)
    {
        var t = (sectionText ?? "").Trim();
        if (t.Length == 0) return "default";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(t));
        return Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
    }
}

/// <summary>File naming, timestamps and reading of the usage log (Mac UserContextLog): pure helpers.</summary>
public static class UsageLogFiles
{
    public enum Stream { Interactions, Signals }

    public static string Prefix(Stream s) => s == Stream.Interactions ? "interactions-" : "signals-";

    /// <summary>"interactions-2026-12-10.jsonl" for the local calendar day of <paramref name="localNow"/> (always Gregorian).</summary>
    public static string FileName(Stream s, DateTimeOffset localNow) =>
        Prefix(s) + localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl";

    /// <summary>The day in a stream file name (local midnight), or null when the name is not that stream.</summary>
    public static DateTime? Day(string fileName, Stream s)
    {
        var prefix = Prefix(s);
        if (!fileName.StartsWith(prefix, StringComparison.Ordinal) || !fileName.EndsWith(".jsonl", StringComparison.Ordinal)) return null;
        var middle = fileName[prefix.Length..^".jsonl".Length];
        return DateTime.TryParseExact(middle, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>Stream files whose day is on or after <c>now − lastDays</c> (Mac files(stream:in:lastDays:now:)), oldest first.</summary>
    public static IReadOnlyList<string> Files(Stream s, string directory, int lastDays, DateTimeOffset localNow)
    {
        var cutoff = localNow.LocalDateTime.AddDays(-lastDays);
        try
        {
            if (!System.IO.Directory.Exists(directory)) return Array.Empty<string>();
            return System.IO.Directory.GetFiles(directory, Prefix(s) + "*.jsonl")
                .Where(p => Day(Path.GetFileName(p), s) is { } d && d >= cutoff)
                .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"USAGE-LOG: listing failed ({e.GetType().Name})");
            return Array.Empty<string>();
        }
    }

    /// <summary>JSON for rows: nulls omitted, umlauts unescaped, one line.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    /// <summary>"2026-12-10T14:03:07.481Z": UTC, milliseconds (Mac nowString).</summary>
    public static string Timestamp(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>ISO-8601 with or without fractional seconds and with Z or an offset; null when unreadable (Mac timestamp(_:)).</summary>
    public static DateTimeOffset? ParseTimestamp(string? s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : null;

    /// <summary>Every non-blank line of <paramref name="files"/> that decodes as T; blank and malformed lines are skipped.</summary>
    public static List<T> DecodeLines<T>(IEnumerable<string> files)
    {
        var rows = new List<T>();
        foreach (var path in files)
        {
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var line in lines)
            {
                var t = line.Trim();
                if (t.Length == 0) continue;
                try { if (JsonSerializer.Deserialize<T>(t, Json) is { } row) rows.Add(row); }
                catch (JsonException) { }
            }
        }
        return rows;
    }
}

/// <summary>
/// The opt-in usage log („Nutzungsdaten speichern“, Mac ContextLogger): daily JSONL files of interactions and of
/// content-free outcome signals in <see cref="DefaultDirectory"/>. Every public method checks the gate first and does
/// nothing when it is off. Writes run one after another on a background task; nothing here ever throws.
/// </summary>
public sealed class UsageLog
{
    public const int ContentRetentionDays = 90;
    public const int SignalRetentionDays = 180;
    public const int ReadAloudTextCap = 2_000;
    public static readonly TimeSpan RestartWindow = TimeSpan.FromSeconds(20);       // Mac outcomeSignalRestartWindow
    public static readonly TimeSpan PromptRetryWindow = TimeSpan.FromSeconds(120);  // Mac promptRetryWindow

    /// <summary>%LOCALAPPDATA%\WhisperShortcut[ Dev]\UsageData: local to this PC, never roamed.</summary>
    public static string DefaultDirectory => Path.Combine(AppData.LocalFolder, "UsageData");

    private readonly Func<bool> _enabled;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _gate = new();      // markers
    private readonly object _queueGate = new(); // write chain
    private Task _tail = Task.CompletedTask;

    private sealed class Marker { public string Ts = ""; public DateTimeOffset At; public bool Pasted; }
    private readonly Dictionary<string, Marker> _last = new();
    private int? _lastSelectionHash;
    private DateTimeOffset? _lastPromptAt;
    private HashSet<int>? _lastResponseWordHashes;
    private DateTimeOffset? _lastResponseAt;

    public UsageLog(string directory, Func<bool> enabled, Func<DateTimeOffset>? now = null)
    {
        Folder = directory;
        _enabled = enabled;
        _now = now ?? (() => DateTimeOffset.Now);
        Enqueue(Rotate); // Mac: rotation once at start, on the write queue
    }

    public string Folder { get; }
    public bool IsEnabled => _enabled();

    // ---- interactions ----

    public void LogTranscription(string result, string? model, string? transcriptionModel, int? latencyMs, InteractionContext context)
    {
        if (!IsEnabled) return;
        var now = _now();
        WriteEntry(new InteractionLogEntry
        {
            Ts = UsageLogFiles.Timestamp(now), Mode = InteractionMode.Transcription, Model = model, Result = result,
            TranscriptionModel = transcriptionModel, LatencyMs = latencyMs,
            AppBundleId = context.AppBundleId, AppName = context.AppName, DurationMs = context.DurationMs,
            Language = context.Language, PromptVersion = context.PromptVersion,
        }, now);
    }

    public void LogPrompt(string? selectedText, string userInstruction, string modelResponse, string? model, bool? hadScreenshot,
        int? latencyMs, string? provider, string? template, int? historyTurns, InteractionContext context)
    {
        if (!IsEnabled) return;
        var now = _now();
        DateTimeOffset? previousResponseAt;
        lock (_gate) previousResponseAt = _lastResponseAt;
        NoteSelectionForRetry(selectedText, now);
        NoteFollowUp(selectedText, userInstruction, previousResponseAt, now);
        lock (_gate)
        {
            _lastResponseWordHashes = PromptFollowUp.Words(modelResponse).Select(w => w.GetHashCode()).ToHashSet();
            _lastResponseAt = now;
        }
        WriteEntry(new InteractionLogEntry
        {
            Ts = UsageLogFiles.Timestamp(now), Mode = InteractionMode.Prompt, Model = model, SelectedText = selectedText,
            UserInstruction = userInstruction, ModelResponse = modelResponse, HadScreenshot = hadScreenshot,
            LatencyMs = latencyMs, Provider = provider, Template = template, HistoryTurns = historyTurns,
            AppBundleId = context.AppBundleId, AppName = context.AppName, DurationMs = context.DurationMs,
            Language = context.Language, PromptVersion = context.PromptVersion,
        }, now);
    }

    private void NoteSelectionForRetry(string? selectedText, DateTimeOffset now)
    {
        var trimmed = selectedText?.Trim();
        bool retry = false;
        int gap = 0;
        lock (_gate)
        {
            if (string.IsNullOrEmpty(trimmed))
            {
                _lastSelectionHash = null;
                _lastPromptAt = null;
                return;
            }
            int hash = trimmed.GetHashCode();
            retry = _lastSelectionHash == hash && _lastPromptAt is { } at && now - at < PromptRetryWindow;
            if (_lastPromptAt is { } previous) gap = (int)(now - previous).TotalSeconds;
            _lastSelectionHash = hash;
            _lastPromptAt = now;
        }
        // Before the row, so refTs names the attempt being retried.
        if (retry)
            LogSignal(OutcomeSignal.PromptRetry, InteractionMode.Prompt,
                new Dictionary<string, string> { ["secondsSincePrevious"] = gap.ToString(CultureInfo.InvariantCulture) });
    }

    private void NoteFollowUp(string? selectedText, string instruction, DateTimeOffset? previousResponseAt, DateTimeOffset now)
    {
        var trimmed = selectedText?.Trim();
        if (string.IsNullOrEmpty(trimmed) || previousResponseAt == null) return;
        HashSet<int>? previous;
        lock (_gate) previous = _lastResponseWordHashes;
        if (previous == null) return;
        var gap = now - previousResponseAt.Value;
        var selection = PromptFollowUp.Words(trimmed).Select(w => w.GetHashCode()).ToHashSet();
        if (!PromptFollowUp.IsFollowUp(selection, previous, gap)) return;
        LogSignal(OutcomeSignal.PromptFollowUp, InteractionMode.Prompt, new Dictionary<string, string>
        {
            ["kind"] = PromptFollowUp.Token(PromptFollowUp.Classify(instruction)),
            ["secondsSincePrevious"] = ((int)gap.TotalSeconds).ToString(CultureInfo.InvariantCulture),
        });
    }

    public void LogChat(string userMessage, string modelResponse, string? model, string? promptVersion)
    {
        if (!IsEnabled) return;
        var now = _now();
        WriteEntry(new InteractionLogEntry
        {
            Ts = UsageLogFiles.Timestamp(now), Mode = InteractionMode.Chat, Model = model,
            UserInstruction = userMessage, ModelResponse = modelResponse, PromptVersion = promptVersion,
        }, now);
    }

    public void LogReadAloud(string text, string? model, string? voice, string? appName)
    {
        if (!IsEnabled) return;
        var now = _now();
        var capped = text.Length > ReadAloudTextCap ? text[..ReadAloudTextCap] + "…" : text;
        WriteEntry(new InteractionLogEntry
        {
            Ts = UsageLogFiles.Timestamp(now), Mode = InteractionMode.ReadAloud, Model = model, Text = capped,
            Voice = voice, AppName = appName,
        }, now);
    }

    // ---- signals ----

    public void LogSignal(OutcomeSignal kind, string? mode, IReadOnlyDictionary<string, string>? detail = null)
    {
        if (!IsEnabled) return;
        var now = _now();
        string? refTs = null;
        int? gapMs = null;
        if (mode != null)
        {
            lock (_gate)
            {
                if (_last.TryGetValue(mode, out var marker))
                {
                    refTs = marker.Ts;
                    gapMs = (int)(now - marker.At).TotalMilliseconds;
                    if (kind == OutcomeSignal.Pasted) marker.Pasted = true;
                }
            }
        }
        var row = new SignalLogEntry
        {
            Ts = UsageLogFiles.Timestamp(now), Kind = OutcomeSignals.Token(kind), RefTs = refTs, Mode = mode, GapMs = gapMs,
            Detail = detail == null ? null : new Dictionary<string, string>(detail),
        };
        Enqueue(() => Append(UsageLogFiles.Stream.Signals, row));
    }

    /// <summary>A new dictation starts: if the last transcript was not pasted and came seconds ago, that transcript was wrong.</summary>
    public void NoteDictationStart(bool autoPasteAvailable)
    {
        if (!IsEnabled) return;
        var now = _now();
        lock (_gate)
        {
            if (!_last.TryGetValue(InteractionMode.Transcription, out var marker) || marker.Pasted) return;
            var gap = now - marker.At;
            if (gap < TimeSpan.Zero || gap > RestartWindow) return;
        }
        LogSignal(OutcomeSignal.DictationRestart, InteractionMode.Transcription,
            new Dictionary<string, string> { ["autoPasteAvailable"] = autoPasteAvailable ? "true" : "false" });
    }

    // ---- writing ----

    private void WriteEntry(InteractionLogEntry e, DateTimeOffset now)
    {
        // Synchronously, before the queue: a "pasted" logged right after finds the marker.
        lock (_gate) _last[e.Mode] = new Marker { Ts = e.Ts, At = now, Pasted = false };
        Enqueue(() => Append(UsageLogFiles.Stream.Interactions, e));
    }

    private void Enqueue(Action work)
    {
        lock (_queueGate)
            _tail = _tail.ContinueWith(_ => Safe(work), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private static void Safe(Action work)
    {
        try { work(); }
        catch (Exception e) { Log.Warn($"USAGE-LOG: {e.GetType().Name}"); }
    }

    private void Append(UsageLogFiles.Stream s, object row)
    {
        if (AppData.ResetDone) return;
        System.IO.Directory.CreateDirectory(Folder);
        File.AppendAllText(Path.Combine(Folder, UsageLogFiles.FileName(s, _now())),
            JsonSerializer.Serialize(row, row.GetType(), UsageLogFiles.Json) + "\n", new UTF8Encoding(false));
    }

    private void Rotate()
    {
        if (!System.IO.Directory.Exists(Folder)) return;
        var now = _now();
        int deleted = 0;
        foreach (var path in System.IO.Directory.GetFiles(Folder))
        {
            var name = Path.GetFileName(path);
            foreach (var stream in new[] { UsageLogFiles.Stream.Interactions, UsageLogFiles.Stream.Signals })
            {
                if (UsageLogFiles.Day(name, stream) is not { } day) continue;
                var cutoff = now.LocalDateTime.AddDays(-(stream == UsageLogFiles.Stream.Interactions ? ContentRetentionDays : SignalRetentionDays));
                if (day < cutoff)
                {
                    File.Delete(path);
                    deleted++;
                }
                break;
            }
        }
        if (deleted > 0) Log.Info($"USAGE-LOG: rotated {deleted} old file(s)");
    }

    /// <summary>Completes when every write queued so far is done (tests; the app never awaits it).</summary>
    public Task FlushAsync()
    {
        lock (_queueGate) return _tail;
    }

    // ---- delete ----

    /// <summary>Forgets the in-memory markers and deletes every stream file in the folder. Throws <see cref="IOException"/> naming files that stay.</summary>
    public int DeleteAll()
    {
        lock (_gate)
        {
            _last.Clear();
            _lastSelectionHash = null;
            _lastPromptAt = null;
            _lastResponseWordHashes = null;
            _lastResponseAt = null;
        }
        try { FlushAsync().Wait(2000); } catch (Exception) { /* a failed write is not a reason to keep the files */ }
        return DeleteFiles(Folder);
    }

    /// <summary>
    /// Deletes every <c>interactions-*.jsonl</c> and <c>signals-*.jsonl</c> directly in <paramref name="folder"/>; other files and
    /// sub-folders stay. Returns the number deleted; throws <see cref="IOException"/> listing the files that could not be.
    /// </summary>
    public static int DeleteFiles(string folder)
    {
        if (!System.IO.Directory.Exists(folder)) return 0;
        int deleted = 0;
        var failed = new List<string>();
        var files = System.IO.Directory.GetFiles(folder, "interactions-*.jsonl")
            .Concat(System.IO.Directory.GetFiles(folder, "signals-*.jsonl"));
        foreach (var path in files)
        {
            try { File.Delete(path); deleted++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add(Path.GetFileName(path)); }
        }
        Log.Info($"USAGE-LOG: deleted {deleted} file(s)");
        if (failed.Count > 0) throw new IOException("Nicht gelöscht: " + string.Join(", ", failed));
        return deleted;
    }

    // ---- readers (slices 3-5; no gate) ----

    public IReadOnlyList<InteractionLogEntry> ReadInteractions(int lastDays, string? mode = null)
    {
        var rows = UsageLogFiles.DecodeLines<InteractionLogEntry>(UsageLogFiles.Files(UsageLogFiles.Stream.Interactions, Folder, lastDays, _now()));
        return mode == null ? rows : rows.Where(r => r.Mode == mode).ToList();
    }

    public IReadOnlyList<SignalLogEntry> ReadSignals(int lastDays) =>
        UsageLogFiles.DecodeLines<SignalLogEntry>(UsageLogFiles.Files(UsageLogFiles.Stream.Signals, Folder, lastDays, _now()));
}
