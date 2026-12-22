namespace WhisperShortcut;

/// <summary>
/// The engine that runs on this PC (Parakeet for speech, the local language model for text) behind the same two
/// interfaces as the cloud clients, so a caller picks a provider by <see cref="Core.Engine"/> and calls it.
/// Needs no key, no connection and ignores a screenshot or earlier turns (the local model gets neither).
/// </summary>
internal sealed class LocalEngines(OfflineEngine offline) : Core.ISpeechProvider, Core.ITextProvider
{
    public OfflineEngine Offline { get; } = offline;

    public Task PrewarmConnection() => Task.CompletedTask;

    /// <summary>Parakeet's pieces: 30 s, because its cost grows faster than the length.</summary>
    public IReadOnlyList<byte[]> SplitForUpload(byte[] wav) => Core.WavChunker.SplitForLocal(wav);

    // Parakeet's hotwords bias decoding but are no text it could echo (Mac canEchoGlossary). The local path never asks.
    public bool SendsGlossary(bool sendKeywords) => false;

    // Parakeet gets the glossary as hotwords from the settings, not per call.
    public Task<string> TranscribeAsync(byte[] wav, IReadOnlyList<string> glossary, CancellationToken ct = default) =>
        TranscribeAsync(wav, Core.PunctuationMode.Automatic, ct);

    public Task<string> TranscribeAsync(byte[] wav, IReadOnlyList<string> glossary, bool sendKeywords, CancellationToken ct = default) =>
        TranscribeAsync(wav, Core.PunctuationMode.Automatic, ct);

    /// <summary>
    /// Parakeet, in 30-second pieces above 40 s, one at a time (the recognizer is serialized anyway).
    /// Spoken "Doppelpunkt" / "neuer Absatz" become punctuation; Gemini does that itself.
    /// </summary>
    public async Task<string> TranscribeAsync(byte[] wav, Core.PunctuationMode punctuation, CancellationToken ct)
    {
        var (joined, timed) = await DecodeJoinedAsync(wav, punctuation, ct);
        return Core.TranscriptChain.SpokenPunctuationOnly(joined, punctuation, timed);
    }

    /// <summary>
    /// The recording decoded in 30-second pieces, one at a time, and joined: no finishing. "Nur gesprochen" (Mac #339/#347/#393):
    /// each piece keeps Parakeet's marks only where the token timings show speech time behind them. A piece whose marks
    /// cannot be matched keeps the model's commas, "?" and "!" and drops only semicolons. The joined text is Parakeet's, so a
    /// comma before a spoken break stays. What happens to it next is <see cref="Core.TranscriptChain"/>'s.
    /// </summary>
    public async Task<(string Text, bool TimedMarks)> DecodeJoinedAsync(byte[] wav, Core.PunctuationMode punctuation, CancellationToken ct)
    {
        var joined = await Core.ChunkedTranscription.TranscribeAsync(Core.WavChunker.SplitForLocal(wav),
            async (chunk, c) => (await Offline.DecodeAsync(chunk, punctuation, c)).Text, maxParallel: 1, ct);
        return (joined, punctuation == Core.PunctuationMode.SpokenOnly);
    }

    public Task<string> PromptTextAsync(string? selection, string instruction, string? customSystemPrompt,
        CancellationToken ct = default, IReadOnlyList<Core.PromptTurn>? history = null) =>
        Offline.PromptAsync(selection, instruction, customSystemPrompt, ct);

    public Task<string> PromptTextAsync(string? selection, string instruction, string? customSystemPrompt,
        CancellationToken ct, IReadOnlyList<Core.PromptTurn>? history, Core.ScreenshotImage? image) =>
        Offline.PromptAsync(selection, instruction, customSystemPrompt, ct);

    public Task<string> CompleteTextAsync(string systemPrompt, string userText, Core.ScreenshotImage? image, CancellationToken ct = default) =>
        Offline.CompleteAsync(systemPrompt, userText, Core.LocalLlmClient.TemplateMaxTokens, ct);
}
