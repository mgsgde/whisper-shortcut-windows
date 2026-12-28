namespace WhisperShortcut.Core;

/// <summary>When Dictate Prompt uses the Silero speech gate (Mac #611, R288).</summary>
public static class PromptSpeechGate
{
    /// <summary>
    /// Mac SpeechService.promptSpeechGateApplies: Dictate Prompt runs the Silero gate only for a spoken
    /// instruction sent to a cloud text model; a template (press-and-stop on a selection is valid), a
    /// quick instruction, the local engine and offline mode keep their behaviour.
    /// </summary>
    public static bool Applies(bool isTemplate, bool isQuickAction, Engine textEngine, bool offlineMode) =>
        !isTemplate && !isQuickAction && textEngine != Engine.Local && !offlineMode;

    /// <summary>
    /// Mac promptPressNeedsSpeechGate (R288): a Dictate Prompt press loads Silero only when audio can
    /// reach the cloud; a local text model still uploads when a cloud engine transcribes the instruction.
    /// Fully local or offline never downloads.
    /// </summary>
    public static bool PressLoadsGate(Engine textEngine, Engine speechEngine, bool offlineMode) =>
        !offlineMode && (textEngine != Engine.Local || speechEngine != Engine.Local);
}
