namespace WhisperShortcut.Core;

/// <summary>Why a recording is being transcribed; decides which backstops run on the text (see <see cref="TranscriptionPolicy"/>).</summary>
public enum TranscribePurpose
{
    /// <summary>Dictate: the transcript is what gets pasted.</summary>
    Dictation,
    /// <summary>Dictate Prompt with a text model that cannot hear, or the bare-command check: the transcript is an instruction, not text.</summary>
    Instruction,
    /// <summary>A dictation template: the transcript is the body the template formats.</summary>
    TemplateBody,
    /// <summary>A quick instruction (Ctrl+1–9): whatever was said is the text or addition.</summary>
    QuickActionTranscript,
    /// <summary>One live-meeting chunk: the transcript goes to the meeting log.</summary>
    MeetingChunk,
    /// <summary>One piece of Live diktieren, always decoded on this PC.</summary>
    LivePiece,
    /// <summary>The whole recording of a live dictation, decoded on this PC when some pieces failed.</summary>
    LiveFallback,
}

/// <summary>How a finished transcript is shaped like typed text (<see cref="TextCleanup.ForDictation"/>).</summary>
public enum DictationShape
{
    /// <summary>Left as the backstops produced it.</summary>
    None,
    /// <summary>Capital first letter and a final period, the period only when the punctuation mode is automatic (Dictate).</summary>
    PeriodInAutomatic,
    /// <summary>Capital first letter and a final period whatever the punctuation mode (meeting chunks, the live whole-file fallback).</summary>
    PeriodAlways,
}

/// <summary>
/// What runs around one transcription, per purpose and engine, and what <see cref="TranscriptChain"/> does to the text
/// afterwards. This table is how the callers behaved when it was written down (R3, W34), including the places where
/// they disagree; it is deliberately NOT tidied: one row per purpose, every step spelled out, no defaults.
/// Kept deliberately pending owner decision (refactor ledger W34): the live whole-file fallback skips the offline finisher
/// and the plausibility and refusal gates; meeting chunks skip the offline finisher on this PC (only spoken punctuation
/// runs); a quick instruction skips the refusal check that a template body has; meeting chunks and the fallback always end
/// in a period while Dictate adds one only in automatic mode.
/// </summary>
/// <param name="GlossaryBackstops">Rejected spellings are corrected and glossary names set to their spelling.</param>
/// <param name="EchoStrip">A glossary list tacked onto the end is cut off (only meaningful with <paramref name="GlossaryBackstops"/>). Off for a model that was not handed the glossary (<see cref="ForGlossarySent"/>).</param>
/// <param name="SendKeywords">The glossary goes to gpt-transcribe as keywords (Gemini ignores it; nothing is sent on this PC).</param>
/// <param name="SpeechGate">Silero VAD in front of the cloud upload (Mac: dictation only; this PC never uses it).</param>
/// <param name="PunctuationFromSettings">The Settings punctuation mode applies (then <see cref="PunctuationModes.Effective"/> keeps it on this PC only); else the model's own.</param>
/// <param name="OfflineFinish">Text decoded on this PC goes through <see cref="OfflineTranscriptFinisher"/>; without it only the spoken punctuation is applied.</param>
/// <param name="KeepsEdgeBreaks">The finisher keeps a leading or trailing paragraph break (live pieces; <see cref="LiveChunkJoiner"/> needs it).</param>
/// <param name="Shape">Whether and how the text is shaped like typed text.</param>
/// <param name="PlausibilityGate">Text implausibly long for the recording is dropped (<see cref="TextCleanup.DiscardImplausible"/>).</param>
/// <param name="RefusalGate">A chatbot answer or our own instruction in the transcript is dropped (<see cref="TextCleanup.LooksLikeRefusal"/>).</param>
public readonly record struct TranscriptionPolicy(bool GlossaryBackstops, bool EchoStrip, bool SendKeywords, bool SpeechGate, bool PunctuationFromSettings,
    bool OfflineFinish, bool KeepsEdgeBreaks, DictationShape Shape, bool PlausibilityGate, bool RefusalGate)
{
    /// <summary>The policy for <paramref name="purpose"/> with <paramref name="engine"/> doing the speech recognition.</summary>
    public static TranscriptionPolicy For(TranscribePurpose purpose, Engine engine)
    {
        bool local = engine == Engine.Local;
        return purpose switch
        {
            TranscribePurpose.Dictation => new(true, true, !local, !local, true,
                OfflineFinish: true, KeepsEdgeBreaks: false, DictationShape.PeriodInAutomatic, PlausibilityGate: true, RefusalGate: true),
            // Prompt from transcript and the bare-command check use the raw transcript: no backstops at all.
            TranscribePurpose.Instruction => new(false, false, !local, false, false,
                OfflineFinish: false, KeepsEdgeBreaks: false, DictationShape.None, PlausibilityGate: false, RefusalGate: false),
            // Parakeet gets the glossary as hotwords but no prompt to echo, so its text skips the strip (spelling fixes still apply).
            TranscribePurpose.TemplateBody => new(true, !local, !local, false, false,
                OfflineFinish: false, KeepsEdgeBreaks: false, DictationShape.None, PlausibilityGate: false, RefusalGate: true),
            // Whatever was said is the text or addition: no refusal check (a template body has one).
            TranscribePurpose.QuickActionTranscript => new(true, !local, !local, false, false,
                OfflineFinish: false, KeepsEdgeBreaks: false, DictationShape.None, PlausibilityGate: false, RefusalGate: false),
            // Live-meeting chunks carry loud system audio that gpt-transcribe answers with the keywords themselves.
            TranscribePurpose.MeetingChunk => new(true, true, false, false, false,
                OfflineFinish: false, KeepsEdgeBreaks: false, DictationShape.PeriodAlways, PlausibilityGate: true, RefusalGate: true),
            // Live diktieren decodes on this PC whatever the engine setting says.
            TranscribePurpose.LivePiece => new(true, true, false, false, true,
                OfflineFinish: true, KeepsEdgeBreaks: true, DictationShape.None, PlausibilityGate: false, RefusalGate: false),
            // The whole recording decoded again when pieces failed: automatic punctuation, no finisher, no gates.
            TranscribePurpose.LiveFallback => new(true, true, false, false, false,
                OfflineFinish: false, KeepsEdgeBreaks: false, DictationShape.PeriodAlways, PlausibilityGate: false, RefusalGate: false),
            _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
        };
    }

    /// <summary>
    /// This policy for a request whose model was (or was not) handed the glossary. A model that never saw it
    /// (3.5 Transcribe, gpt-transcribe without keywords) cannot echo it, so the end strip is off; spelling fixes stay (Mac R287).
    /// </summary>
    public TranscriptionPolicy ForGlossarySent(bool glossarySent) => glossarySent ? this : this with { EchoStrip = false };

    /// <summary>
    /// The glossary backstops this policy asks for: with <see cref="EchoStrip"/> a glossary list tacked onto the end is cut off,
    /// then a spelling the user rejected (<c>Claude CLI (not "Cloud CLI")</c>) is corrected and a name written the common way
    /// is set to the glossary spelling. Without <see cref="GlossaryBackstops"/> the text is returned as is.
    /// </summary>
    public string ApplyBackstops(string raw, GlossaryIndex glossary, Action? echoRemoved = null) =>
        GlossaryBackstops ? Core.GlossaryBackstops.Apply(raw, glossary, EchoStrip, echoRemoved) : raw;

    /// <inheritdoc cref="ApplyBackstops(string, GlossaryIndex, Action?)"/>
    public string ApplyBackstops(string raw, IReadOnlyList<string> glossary, Action? echoRemoved = null) =>
        GlossaryBackstops ? ApplyBackstops(raw, new GlossaryIndex(glossary.ToList()), echoRemoved) : raw;

    /// <summary>The punctuation mode to transcribe with: the stored one where the policy takes it and <paramref name="engine"/> is on this PC, else automatic.</summary>
    public PunctuationMode Punctuation(PunctuationMode stored, Engine engine) =>
        PunctuationFromSettings ? PunctuationModes.Effective(stored, isOffline: engine == Engine.Local, duringMeeting: false) : PunctuationMode.Automatic;
}
