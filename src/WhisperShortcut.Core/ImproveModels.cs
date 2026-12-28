namespace WhisperShortcut.Core;

/// <summary>
/// Which model /improve reviews with (Mac improveModelChoice, effectiveModel and the info messages of the chat), restricted to
/// what Windows has: Gemini and OpenAI, no Claude.
/// </summary>
public static class ImproveModels
{
    /// <summary>Mac improvePreferred, restricted to Windows (no Claude, no Gemini 3.1 Pro).</summary>
    public static IReadOnlyList<ChatModelRef> Preferred { get; } = [new(Engine.Gemini, "gemini-4-neon"), new(Engine.OpenAI, "gpt-6-sol")];

    /// <summary>Mac improveCapable, restricted to Windows.</summary>
    public static IReadOnlyList<ChatModelRef> Capable { get; } = [new(Engine.Gemini, "gemini-4-neon"), new(Engine.Gemini, "gemini-4-hydrogen"),
        new(Engine.OpenAI, "gpt-6-sol"), new(Engine.OpenAI, "gpt-6.1-terra")];

    /// <summary>True when <paramref name="m"/> is strong enough for the review.</summary>
    public static bool IsCapable(ChatModelRef m) => Capable.Contains(m);

    /// <summary>True when the engine can run: a cloud engine needs its key, the local one never counts here.</summary>
    public static bool HasCredential(Settings s, Engine e) => e != Engine.Local && s.MissingKeyProvider(e) == null;

    /// <summary>What <see cref="Decide"/> chose.</summary>
    public enum ChoiceKind
    {
        /// <summary>Stay on the current chat model.</summary>
        Keep,
        /// <summary>Switch the chat to <see cref="Choice.Model"/>.</summary>
        Use,
        /// <summary>No capable model has a key.</summary>
        NoneAvailable,
    }

    /// <summary>The decision of <see cref="Decide"/>; <paramref name="Model"/> is set for <see cref="ChoiceKind.Use"/>.</summary>
    public sealed record Choice(ChoiceKind Kind, ChatModelRef? Model = null);

    /// <summary>
    /// Mac improveModelChoice, in this order: current capable with credential → Keep; remembered == current → Keep;
    /// remembered capable with credential → Use(remembered); first Preferred with credential → Use; else NoneAvailable.
    /// </summary>
    public static Choice Decide(ChatModelRef current, ChatModelRef? remembered, Func<Engine, bool> hasCredential)
    {
        if (IsCapable(current) && hasCredential(current.Engine)) return new Choice(ChoiceKind.Keep);
        if (remembered != null && remembered == current) return new Choice(ChoiceKind.Keep);
        if (remembered != null && IsCapable(remembered) && hasCredential(remembered.Engine)) return new Choice(ChoiceKind.Use, remembered);
        var preferred = Preferred.FirstOrDefault(m => hasCredential(m.Engine));
        return preferred != null ? new Choice(ChoiceKind.Use, preferred) : new Choice(ChoiceKind.NoneAvailable);
    }

    /// <summary>
    /// Mac effectiveModel(override:global:): the override when it is set, not offline, a known chat model
    /// (<see cref="ModelPickers.Prompt"/> list contains it, engine Gemini/OpenAI) and its key is there; else the global
    /// <see cref="Settings.EffectiveChat"/>.
    /// </summary>
    public static ChatModelRef Effective(Settings s, ChatModelRef? overrideModel)
    {
        if (overrideModel != null && !s.OfflineMode && overrideModel.Engine != Engine.Local
            && HasCredential(s, overrideModel.Engine)
            && ModelPickers.Prompt("").Any(m => m.Engine == overrideModel.Engine && m.Id == overrideModel.Model))
            return overrideModel;
        var (engine, model) = s.EffectiveChat;
        return new ChatModelRef(engine, model);
    }

    /// <summary>Display name ("Gemini 4 Neon") from the model lists; the id when unknown; <see cref="Engine.Local"/> → <paramref name="localName"/>.</summary>
    public static string Name(ChatModelRef m, string localName = "Sprachmodell auf diesem PC")
    {
        if (m.Engine == Engine.Local) return localName;
        var list = m.Engine == Engine.Gemini ? GeminiModels.Prompt : OpenAiModels.Prompt;
        return list.FirstOrDefault(x => x.Id == m.Model)?.Name ?? m.Model;
    }

    /// <summary>Mac improvePreferredNames: names joined with ", ", the last pair with " oder ". One name → itself.</summary>
    public static string PreferredNames()
    {
        var names = Preferred.Select(m => Name(m)).ToList();
        return names.Count <= 1 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " oder " + names[^1];
    }

    /// <summary>What /improve does (Mac ImproveAction).</summary>
    public enum Action
    {
        /// <summary>Ask the model for the review.</summary>
        Ask,
        /// <summary>Offline mode: no model call, only the offline message.</summary>
        Offline,
        /// <summary>The chat model runs on this PC: no tools, only the offline message.</summary>
        LocalModel,
    }

    /// <summary>Offline mode → Offline; engine Local → LocalModel; else Ask.</summary>
    public static Action ActionFor(bool offlineMode, Engine engine) =>
        offlineMode ? Action.Offline : engine == Engine.Local ? Action.LocalModel : Action.Ask;

    /// <summary>The user message /improve sends.</summary>
    public const string Request = "Prüf meine Einstellungen und wie ich die App nutze, und schlag mir die besten Verbesserungen vor.";

    /// <summary>Note when /improve switches the chat to a review model for the first time.</summary>
    public static string RunningFirstTime(string review, string chat) =>
        $"Verbessern läuft mit {review}: Die Prüfung braucht ein starkes Modell und kostet ein paar Cent. Dein Chat-Modell ({chat}) bleibt unverändert. Über den Chip neben der Modellauswahl kannst du wechseln oder die Prüfung beenden.";

    /// <summary>Note when /improve runs on a review model again.</summary>
    public static string Running(string review) => $"Verbessern läuft mit {review}.";

    /// <summary>Note when no capable model has a key.</summary>
    public static string NoneAvailable() =>
        $"Verbessern funktioniert am besten mit {PreferredNames()}. Hinterlege in den Einstellungen einen API-Schlüssel für eines davon, um eine zuverlässigere Prüfung zu bekommen.";

    /// <summary>Note when the review ended.</summary>
    public static string Finished(string chat) => $"Verbessern beendet. Weiter mit {chat}.";
}
