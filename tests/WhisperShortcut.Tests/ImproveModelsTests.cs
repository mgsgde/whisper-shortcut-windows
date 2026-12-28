using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class ImproveModelsTests
{
    private static readonly ChatModelRef Neon = new(Engine.Gemini, "gemini-4-neon");
    private static readonly ChatModelRef Sol = new(Engine.OpenAI, "gpt-6-sol");
    private static readonly ChatModelRef Flash = new(Engine.Gemini, "gemini-3.8-flash");
    private static readonly ChatModelRef Luna = new(Engine.OpenAI, "gpt-6-luna");

    private static Settings Make(string? apiKey = null, string? openAiKey = null, bool offlineMode = false)
    {
        var path = Path.Combine(Path.GetTempPath(), "wsw-improve-models-" + Guid.NewGuid().ToString("N"), "settings.json");
        var s = Settings.Load(path, new PlainSecretProtector());
        if (apiKey != null) s.ApiKey = apiKey;
        if (openAiKey != null) s.OpenAiKey = openAiKey;
        s.OfflineMode = offlineMode;
        return s;
    }

    private static Func<Engine, bool> Has(params Engine[] engines) => e => engines.Contains(e);

    [Fact]
    public void Decide_CurrentCapableWithKey_Keeps() =>
        Assert.Equal(ImproveModels.ChoiceKind.Keep, ImproveModels.Decide(Neon, Sol, Has(Engine.Gemini)).Kind);

    [Fact]
    public void Decide_RememberedIsCurrent_Keeps() =>
        Assert.Equal(ImproveModels.ChoiceKind.Keep, ImproveModels.Decide(Flash, Flash, Has(Engine.Gemini)).Kind);

    [Fact]
    public void Decide_RememberedCapableWithKey_UsesIt()
    {
        var c = ImproveModels.Decide(Flash, Sol, Has(Engine.Gemini, Engine.OpenAI));
        Assert.Equal(ImproveModels.ChoiceKind.Use, c.Kind);
        Assert.Equal(Sol, c.Model);
    }

    [Fact]
    public void Decide_FirstPreferredWithKey_IsUsed()
    {
        var c = ImproveModels.Decide(Luna, null, Has(Engine.OpenAI));
        Assert.Equal(ImproveModels.ChoiceKind.Use, c.Kind);
        Assert.Equal(Sol, c.Model);
        // A remembered model without key falls through to the preferred list.
        var d = ImproveModels.Decide(Flash, Sol, Has(Engine.Gemini));
        Assert.Equal(Neon, d.Model);
    }

    [Fact]
    public void Decide_NoKey_NoneAvailable() =>
        Assert.Equal(ImproveModels.ChoiceKind.NoneAvailable, ImproveModels.Decide(Flash, null, Has()).Kind);

    [Fact]
    public void Effective_UsesTheOverride_WhenItsKeyIsThere()
    {
        var s = Make(apiKey: "g", openAiKey: "o");
        Assert.Equal(Sol, ImproveModels.Effective(s, Sol));
    }

    [Fact]
    public void Effective_OverrideWithoutKey_FallsBackToTheGlobalChat()
    {
        var s = Make(apiKey: "g");
        var (engine, model) = s.EffectiveChat;
        Assert.Equal(new ChatModelRef(engine, model), ImproveModels.Effective(s, Sol));
    }

    [Fact]
    public void Effective_OfflineAndUnknownModels_UseTheGlobalChat()
    {
        var s = Make(apiKey: "g", openAiKey: "o", offlineMode: true);
        var (engine, model) = s.EffectiveChat;
        Assert.Equal(Engine.Local, engine);
        Assert.Equal(new ChatModelRef(engine, model), ImproveModels.Effective(s, Sol));
        s.OfflineMode = false;
        var global = s.EffectiveChat;
        Assert.Equal(new ChatModelRef(global.Engine, global.Model), ImproveModels.Effective(s, new ChatModelRef(Engine.Gemini, "gemini-9-unknown")));
        Assert.Equal(new ChatModelRef(global.Engine, global.Model), ImproveModels.Effective(s, null));
    }

    [Fact]
    public void Names_AndPreferredNames()
    {
        Assert.Equal("Gemini 4 Neon", ImproveModels.Name(Neon));
        Assert.Equal("GPT-6 Sol", ImproveModels.Name(Sol));
        Assert.Equal("seltsam", ImproveModels.Name(new ChatModelRef(Engine.Gemini, "seltsam")));
        Assert.Equal("Sprachmodell auf diesem PC", ImproveModels.Name(new ChatModelRef(Engine.Local, "local")));
        Assert.Equal("Gemini 4 Neon oder GPT-6 Sol", ImproveModels.PreferredNames());
    }

    [Fact]
    public void ActionFor_OfflineBeatsLocal()
    {
        Assert.Equal(ImproveModels.Action.Offline, ImproveModels.ActionFor(true, Engine.Local));
        Assert.Equal(ImproveModels.Action.Offline, ImproveModels.ActionFor(true, Engine.Gemini));
        Assert.Equal(ImproveModels.Action.LocalModel, ImproveModels.ActionFor(false, Engine.Local));
        Assert.Equal(ImproveModels.Action.Ask, ImproveModels.ActionFor(false, Engine.OpenAI));
    }

    [Fact]
    public void Credential_NeverForTheLocalEngine()
    {
        var s = Make(apiKey: "g");
        Assert.True(ImproveModels.HasCredential(s, Engine.Gemini));
        Assert.False(ImproveModels.HasCredential(s, Engine.OpenAI));
        Assert.False(ImproveModels.HasCredential(s, Engine.Local));
    }

    [Fact]
    public void Messages_AreTheGermanDuTexts()
    {
        Assert.Contains("Dein Chat-Modell (GPT-6 Luna) bleibt unverändert.", ImproveModels.RunningFirstTime("Gemini 4 Neon", "GPT-6 Luna"));
        Assert.Equal("Verbessern läuft mit Gemini 4 Neon.", ImproveModels.Running("Gemini 4 Neon"));
        Assert.Contains("Gemini 4 Neon oder GPT-6 Sol", ImproveModels.NoneAvailable());
        Assert.Equal("Verbessern beendet. Weiter mit GPT-6 Luna.", ImproveModels.Finished("GPT-6 Luna"));
    }
}
