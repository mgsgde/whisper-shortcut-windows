using System.Diagnostics;
using System.Globalization;

namespace WhisperShortcut;

/// <summary>
/// „Nutzungsdaten speichern“: what the app writes to the usage log (Core.UsageLog) and the signals it sees. Every call is a
/// no-op while the switch is off, Offline Mode is on or Nur Diktat is on (Core.UsageLogPolicy).
/// </summary>
internal sealed partial class TrayApp
{
    private readonly Core.UsageLog _usage;

    private static string UsageMode(Take take) =>
        take.Profile.Family == Core.HotkeyFamily.Dictate ? Core.InteractionMode.Transcription : Core.InteractionMode.Prompt;

    private static int? Ms(double seconds) => seconds > 0 ? (int)Math.Round(seconds * 1000) : null;

    private static int ElapsedMs(long started) => started == 0 ? 0 : (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>Process name of the foreground window, null when it is one of ours (Mac: our own windows are no target app).</summary>
    private static string? ForegroundAppName() =>
        ClipboardPaster.ForegroundIsOwnWindow() ? null : FocusedTextContext.ProcessName(ClipboardPaster.ForegroundRoot());

    private Core.InteractionContext UsageContext(Take? take, string? sectionText) => new(
        AppName: take?.TargetApp,
        DurationMs: take == null ? null : Ms(take.RecordedSeconds),
        Language: Core.TranscriptionLanguages.Normalize(_settings.TranscriptionLanguage),
        PromptVersion: Core.InteractionContext.PromptVersionOf(sectionText));

    /// <summary>A finished dictation or Live dictation (Mac logTranscription).</summary>
    private void LogDictationUsage(Take take, string text, bool live)
    {
        if (!_usage.IsEnabled) return;
        string model = live ? "Parakeet (lokal)" : ReportModel(_settings.Dictate, "Parakeet");
        var (engine, id) = _settings.Dictate.Effective(_settings.OfflineMode);
        string transcriptionModel = live || engine == Core.Engine.Local ? Core.OfflineCatalog.Parakeet.Id : id;
        _usage.LogTranscription(text, model, transcriptionModel, ElapsedMs(take.ProcessingStarted), UsageContext(take, _settings.DictateSystemPrompt));
    }

    /// <summary>A Dictate Prompt or template answer (Mac logPrompt). The take is the current one (the pipeline runs inside it).</summary>
    private void LogPromptUsage(string? selection, string instruction, string response, string? template)
    {
        if (!_usage.IsEnabled) return;
        var take = _rec.Current;
        var (engine, _) = _settings.Prompt.Effective(_settings.OfflineMode);
        _usage.LogPrompt(selection, instruction, response,
            ReportModel(_settings.Prompt, _settings.OfflineLlmId), take?.Shot != null, take == null ? null : ElapsedMs(take.ProcessingStarted),
            engine switch { Core.Engine.Gemini => "gemini", Core.Engine.OpenAI => "openai", _ => "local" },
            template, template == null ? HistoryFor(selection)?.Count ?? 0 : 0,
            UsageContext(take, _settings.PromptModeSystemPrompt));
    }

    private void LogPastedUsage(Take take, int chars) =>
        _usage.LogSignal(Core.OutcomeSignal.Pasted, UsageMode(take), new Dictionary<string, string>
        {
            ["chars"] = Num(chars),
            ["targetBundleId"] = take.TargetApp ?? "unknown",
        });

    private void LogCancelledUsage(Take take) =>
        _usage.LogSignal(Core.OutcomeSignal.CancelledWhileProcessing, UsageMode(take), new Dictionary<string, string>
        {
            ["phase"] = UsageMode(take) == Core.InteractionMode.Transcription ? "transcribing" : "prompting",
            ["processingMs"] = Num(ElapsedMs(take.ProcessingStarted)),
        });

    /// <summary>Signals a failed run can carry: a deadline (requestTimedOut) or a silent microphone (noInputSignal).</summary>
    private void LogFailureUsage(Take take, string label, Exception e)
    {
        if (e is Core.CloudException { Kind: Core.CloudErrorKind.Timeout } timeout)
            _usage.LogSignal(Core.OutcomeSignal.RequestTimedOut, UsageMode(take), new Dictionary<string, string>
            {
                ["phase"] = UsageMode(take) == Core.InteractionMode.Transcription ? "transcribing" : "prompting",
                ["processingMs"] = Num(ElapsedMs(take.ProcessingStarted)),
                ["provider"] = timeout.Provider.ToString(),
                ["logPrefix"] = label,
            });
        else if (e is Core.AudioSilentException)
            _usage.LogSignal(Core.OutcomeSignal.NoInputSignal, Core.InteractionMode.Transcription, new Dictionary<string, string>
            {
                ["peakDb"] = "n/a", ["durationMs"] = "n/a", ["logPrefix"] = label,
            });
    }
}
