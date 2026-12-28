namespace WhisperShortcut;

internal sealed partial class TrayApp
{
    /// <summary>What <see cref="Core.DictationPipeline"/> takes from the app: the engines, the settings values, the prompt memory.</summary>
    private sealed class PipelineHost(TrayApp app) : Core.IPipelineHost
    {
        public bool FakeGemini => app._fakeGemini;
        public string PromptModeSystemPrompt => app._settings.PromptModeSystemPrompt;
        public string DictatePromptTemplate => app._settings.DictatePromptTemplate;
        public Core.Engine TextEngine => app._settings.EffectiveTextEngine;
        public bool OfflineMode => app._settings.OfflineMode;
        public Task<bool> HearsNoSpeechAsync(byte[] wav, CancellationToken ct) =>
            Core.SpeechActivityGate.HearsNoSpeechAsync(wav, Core.SpeechActivityGate.PromptWait, ct);
        public IReadOnlyList<string> QuickActions => app._settings.QuickActions;
        public double PromptInlineLimitSeconds => MicAudioSource.PromptLimit.TotalSeconds;

        public Core.TranscriptContext ContextFor(Core.TranscribePurpose purpose, double audioSeconds) => app.ContextFor(purpose, audioSeconds);
        public Core.GlossaryIndex CurrentGlossary => app.CurrentGlossary();

        public Task<string> RecognizeAsync(Core.TranscribePurpose purpose, byte[] wav, Core.TranscriptContext ctx, CancellationToken ct) =>
            app.RecognizeAsync(purpose, wav, ctx, ct);

        /// <summary>Says "loading" while the local model is not up yet.</summary>
        public Core.ITextProvider PromptProvider(IProgress<string> progress)
        {
            if (app._settings.EffectiveTextEngine == Core.Engine.Local && !app._offline.LlmReady)
                progress.Report(Core.UserCopy.LoadingLlm);
            return app._engines.Text(EngineStep.Prompt)!;
        }

        public Task<string> PromptWithAudioAsync(byte[] wav, string? selection, string systemPrompt, Core.ScreenshotImage? image,
            IReadOnlyList<Core.PromptTurn>? history, CancellationToken ct) =>
            app._gemini.PromptAsync(wav, selection, systemPrompt, ct, history, image);

        public IReadOnlyList<Core.PromptTurn>? HistoryFor(string? selection) => app.HistoryFor(selection);

        public void RememberPrompt(string? selection, string instruction, string response, string? reportInstruction = null) =>
            app.RememberPrompt(selection, instruction, response, reportInstruction);

        public void RememberTemplate(string templateName, string? selection, string transcript, string response) =>
            app.RememberTemplate(templateName, selection, transcript, response);

        public void UsageSignal(Core.OutcomeSignal kind, string mode, IReadOnlyDictionary<string, string>? detail = null) =>
            app._usage.LogSignal(kind, mode, detail);

        public bool DictationCleanupEnabled => app._settings.EffectiveDictateCleanup;
        public Core.Engine DictationSpeechEngine => app.SpeechEngineFor(Core.TranscribePurpose.Dictation);

        /// <summary>The cleanup clients answer with a fixed model at the lowest thinking level; same key as the speech engine.</summary>
        public Core.ITextProvider? CleanupProvider(Core.Engine engine, string model)
        {
            if (app._settings.MissingKeyProvider(engine) != null) return null;
            return engine switch
            {
                Core.Engine.Gemini => _geminiCleanup ??= new Core.GeminiClient(() => app._settings.ApiKey, () => app._settings.Dictate.Gemini,
                    () => Core.DictationCleanup.GeminiModel) { TextThinkingLevel = "minimal" },
                Core.Engine.OpenAI => _openAiCleanup ??= new Core.OpenAiClient(() => app._settings.OpenAiKey, () => app._settings.Dictate.OpenAi,
                    () => Core.DictationCleanup.OpenAiModel) { TextReasoningEffort = "none" },
                _ => null,
            };
        }

        private Core.GeminiClient? _geminiCleanup;
        private Core.OpenAiClient? _openAiCleanup;
    }
}
