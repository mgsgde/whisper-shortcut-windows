namespace WhisperShortcut.Core;

/// <summary>
/// What the chain needs besides the text. <paramref name="Engine"/> is who recognized the speech (<see cref="Engine.Local"/>:
/// the text came from Parakeet on this PC and the offline steps apply). <paramref name="TimedMarks"/>: Parakeet's marks were
/// already filtered by token timing ("Only when spoken"). <paramref name="AudioSeconds"/> is the recording length, for the
/// gates. <paramref name="Glossary"/> is read when the chain runs, so a term added during the recognition counts.
/// <paramref name="GlossarySent"/>: the recognizer was handed the glossary; a model that was not (3.5 Transcribe,
/// gpt-transcribe without keywords) cannot have echoed it, so the end strip is off (<see cref="TranscriptionPolicy.ForGlossarySent"/>, Mac R287).
/// <paramref name="GlossaryEchoRemoved"/>: called when that end strip cut something off (the usage log counts it).
/// </summary>
public sealed record TranscriptContext(TranscribePurpose Purpose, Engine Engine, PunctuationMode Punctuation, bool TimedMarks,
    double AudioSeconds, GlossaryIndex Glossary, bool GlossarySent = true, Action? GlossaryEchoRemoved = null)
{
    public bool IsLocal => Engine == Engine.Local;
}

/// <param name="Text">What the purpose ends with.</param>
/// <param name="Raw">The text after the offline finisher and the glossary backstops, before it is shaped and gated:
/// what Dictate logs and keeps as the recognizer's text for the problem report.</param>
public readonly record struct TranscriptResult(string Text, string Raw);

/// <summary>
/// The one chain every recognized text goes through: offline finisher or spoken punctuation (text decoded on this PC),
/// glossary backstops, shaping like typed text, plausibility and refusal gates. Which of them run is the row of
/// <see cref="TranscriptionPolicy"/> for the purpose and engine; the order is fixed.
/// </summary>
public static class TranscriptChain
{
    public static string Finish(string raw, TranscriptContext ctx) => Run(raw, ctx).Text;

    public static TranscriptResult Run(string raw, TranscriptContext ctx)
    {
        var policy = TranscriptionPolicy.For(ctx.Purpose, ctx.Engine).ForGlossarySent(ctx.GlossarySent);
        var text = raw;
        if (ctx.IsLocal)
        {
            text = policy.OfflineFinish
                ? OfflineTranscriptFinisher.Finish(text, ctx.Punctuation, ctx.TimedMarks, policy.KeepsEdgeBreaks)
                : SpokenPunctuationOnly(text, ctx.Punctuation, ctx.TimedMarks);
        }
        if (policy.GlossaryBackstops) text = GlossaryBackstops.Apply(text, ctx.Glossary, policy.EchoStrip, ctx.GlossaryEchoRemoved);
        var kept = text;

        if (policy.Shape != DictationShape.None)
        {
            var period = policy.Shape == DictationShape.PeriodAlways || ctx.Punctuation == PunctuationMode.Automatic;
            text = TextCleanup.ForDictation(text, addTrailingPeriod: period, audioSeconds: ctx.AudioSeconds);
        }
        if (policy.PlausibilityGate) text = TextCleanup.DiscardImplausible(text, ctx.AudioSeconds);
        // A chatbot answer ("please provide the audio") or our own instruction is no transcript.
        if (policy.RefusalGate && TextCleanup.LooksLikeRefusal(text)) text = "";
        return new TranscriptResult(text, kept);
    }

    /// <summary>
    /// Text decoded on this PC for a purpose without the finisher: the spoken layout commands only ("Nur gesprochen" first
    /// drops the model's own marks, which the token timing already filtered).
    /// </summary>
    public static string SpokenPunctuationOnly(string joined, PunctuationMode punctuation, bool timedMarks) =>
        punctuation != PunctuationMode.SpokenOnly
            ? SpokenPunctuation.Apply(joined, punctuation)
            : SpokenPunctuation.Apply(SpokenPunctuation.StripModelPunctuation(joined, timedMarks), punctuation, timedMarks: timedMarks);
}
