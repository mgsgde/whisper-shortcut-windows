using WhisperShortcut.Core;
using Xunit;

namespace WhisperShortcut.Tests;

public class PromptSpeechGateTests
{
    [Theory]
    [InlineData(Engine.Gemini, false, false, false, true)]
    [InlineData(Engine.OpenAI, false, false, false, true)]
    [InlineData(Engine.Gemini, true, false, false, false)]
    [InlineData(Engine.Gemini, false, true, false, false)]
    [InlineData(Engine.Local, false, false, false, false)]
    [InlineData(Engine.Gemini, false, false, true, false)]
    public void Applies(Engine text, bool template, bool quick, bool offline, bool expected) =>
        Assert.Equal(expected, PromptSpeechGate.Applies(template, quick, text, offline));

    [Theory]
    [InlineData(Engine.Local, Engine.Local, false, false)]
    [InlineData(Engine.Gemini, Engine.Gemini, true, false)]
    [InlineData(Engine.OpenAI, Engine.OpenAI, true, false)]
    [InlineData(Engine.Gemini, Engine.Local, false, true)]
    [InlineData(Engine.Local, Engine.Gemini, false, true)]
    [InlineData(Engine.Gemini, Engine.Gemini, false, true)]
    public void PressLoadsGate(Engine text, Engine speech, bool offline, bool expected) =>
        Assert.Equal(expected, PromptSpeechGate.PressLoadsGate(text, speech, offline));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    public void ShouldPrepare(bool enabled, bool offline, bool expected) =>
        Assert.Equal(expected, SpeechActivityGate.ShouldPrepare(enabled, offline));

    [Theory]
    [InlineData(Engine.Gemini, false, true)]
    [InlineData(Engine.OpenAI, false, true)]
    [InlineData(Engine.Gemini, true, false)]
    [InlineData(Engine.Local, false, false)]
    [InlineData(Engine.Local, true, false)]
    public void DictationPressLoads(Engine speech, bool offline, bool expected) =>
        Assert.Equal(expected, SpeechActivityGate.DictationPressLoads(speech, offline));
}
