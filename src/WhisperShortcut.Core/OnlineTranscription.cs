namespace WhisperShortcut.Core;

/// <summary>The cloud speech path: cut, gate, transcribe and, where the model could echo the glossary, retry once without it.</summary>
public static class OnlineTranscription
{
    /// <summary>
    /// Gemini or OpenAI. Gemini is cut above 2.5 min, OpenAI above 11 min (25 MB upload limit).
    /// Pieces are cut in pauses, four at a time: one request would hit Gemini's inline size limit
    /// and take as long as all of it. A piece that comes back as nothing but glossary words (the
    /// model filled a quiet stretch with vocabulary) is asked again once without the glossary, like the Mac.
    /// With <see cref="TranscriptionPolicy.SpeechGate"/> every piece also passes the Silero VAD gate: no speech skips the
    /// request, a long quiet head or tail is cut off (the energy gate above stays first).
    /// </summary>
    public static Task<string> TranscribeAsync(ISpeechProvider speech, byte[] wav, IReadOnlyList<string> glossary,
        TranscriptionPolicy policy, CancellationToken ct, GlossaryIndex? glossaryIndex = null)
    {
        // Mac R287: a model that was not handed the glossary cannot echo it; its glossary-only answer is real speech.
        var echoCheck = speech.SendsGlossary(policy.SendKeywords);
        // One index for the whole take: what the model is given and what the echo gate compares with.
        glossaryIndex ??= new GlossaryIndex(glossary.ToList());
        return ChunkedTranscription.TranscribeAsync(
            speech.SplitForUpload(wav),
            async (piece, c) =>
            {
                // Nothing but room noise: Gemini would answer with the glossary. Also saves the request.
                if (!DictationPipeline.HasSpeech(piece)) return "";
                var chunk = piece;
                if (policy.SpeechGate)
                {
                    // Silero decides next: null = no speech, a copy = quiet ends cut off, same array = unchanged
                    // (also while the model is not loaded yet, or when anything about it fails).
                    var gated = SpeechActivityGate.Apply(piece);
                    if (gated == null) return "";
                    chunk = gated;
                }
                // Live-meeting chunks carry loud system audio that gpt-transcribe answers with the keywords themselves.
                var text = await speech.TranscribeAsync(chunk, glossary, policy.SendKeywords, c);
                if (!echoCheck
                    || text.Trim().Length == 0
                    || TextCleanup.DiscardGlossaryEcho(text, Wav.DurationSeconds(chunk), glossaryIndex).Length > 0)
                    return text;
                Log.Info("Dictate: glossary echo discarded, asking again without the glossary");
                return await speech.TranscribeAsync(chunk, Array.Empty<string>(), c);
            }, maxParallel: 4, ct);
    }
}
