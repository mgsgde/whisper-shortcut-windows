using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>
/// The table of what runs around a transcription, as the callers in TrayApp did it when it moved into Core (R3).
/// A row changing here is a behaviour change: say so in the commit. Inconsistencies between rows are known and
/// deliberately kept (see the report of R3); do not "fix" them while editing this file.
/// </summary>
public class TranscriptionPolicyTests
{
    // Columns of TranscriptionPolicy: glossary backstops, echo strip, keywords, speech gate, punctuation from settings,
    // offline finish, keeps edge breaks, shape, plausibility gate, refusal gate
    public static TheoryData<TranscribePurpose, Engine, TranscriptionPolicy> Table => new()
    {
        { TranscribePurpose.Dictation, Engine.Local, new TranscriptionPolicy(true, true, false, false, true, true, false, DictationShape.PeriodInAutomatic, true, true) },
        { TranscribePurpose.Dictation, Engine.Gemini, new TranscriptionPolicy(true, true, true, true, true, true, false, DictationShape.PeriodInAutomatic, true, true) },
        { TranscribePurpose.Dictation, Engine.OpenAI, new TranscriptionPolicy(true, true, true, true, true, true, false, DictationShape.PeriodInAutomatic, true, true) },

        { TranscribePurpose.Instruction, Engine.Local, new TranscriptionPolicy(false, false, false, false, false, false, false, DictationShape.None, false, false) },
        { TranscribePurpose.Instruction, Engine.Gemini, new TranscriptionPolicy(false, false, true, false, false, false, false, DictationShape.None, false, false) },
        { TranscribePurpose.Instruction, Engine.OpenAI, new TranscriptionPolicy(false, false, true, false, false, false, false, DictationShape.None, false, false) },

        { TranscribePurpose.TemplateBody, Engine.Local, new TranscriptionPolicy(true, false, false, false, false, false, false, DictationShape.None, false, true) },
        { TranscribePurpose.TemplateBody, Engine.Gemini, new TranscriptionPolicy(true, true, true, false, false, false, false, DictationShape.None, false, true) },
        { TranscribePurpose.TemplateBody, Engine.OpenAI, new TranscriptionPolicy(true, true, true, false, false, false, false, DictationShape.None, false, true) },

        { TranscribePurpose.QuickActionTranscript, Engine.Local, new TranscriptionPolicy(true, false, false, false, false, false, false, DictationShape.None, false, false) },
        { TranscribePurpose.QuickActionTranscript, Engine.Gemini, new TranscriptionPolicy(true, true, true, false, false, false, false, DictationShape.None, false, false) },
        { TranscribePurpose.QuickActionTranscript, Engine.OpenAI, new TranscriptionPolicy(true, true, true, false, false, false, false, DictationShape.None, false, false) },

        { TranscribePurpose.MeetingChunk, Engine.Local, new TranscriptionPolicy(true, true, false, false, false, false, false, DictationShape.PeriodAlways, true, true) },
        { TranscribePurpose.MeetingChunk, Engine.Gemini, new TranscriptionPolicy(true, true, false, false, false, false, false, DictationShape.PeriodAlways, true, true) },
        { TranscribePurpose.MeetingChunk, Engine.OpenAI, new TranscriptionPolicy(true, true, false, false, false, false, false, DictationShape.PeriodAlways, true, true) },

        // Live diktieren decodes on this PC only; the engine argument does not matter.
        { TranscribePurpose.LivePiece, Engine.Local, new TranscriptionPolicy(true, true, false, false, true, true, true, DictationShape.None, false, false) },
        { TranscribePurpose.LivePiece, Engine.Gemini, new TranscriptionPolicy(true, true, false, false, true, true, true, DictationShape.None, false, false) },
        { TranscribePurpose.LivePiece, Engine.OpenAI, new TranscriptionPolicy(true, true, false, false, true, true, true, DictationShape.None, false, false) },

        // The whole-file decode after failed pieces: this PC only, automatic punctuation, no finisher, no gates.
        { TranscribePurpose.LiveFallback, Engine.Local, new TranscriptionPolicy(true, true, false, false, false, false, false, DictationShape.PeriodAlways, false, false) },
        { TranscribePurpose.LiveFallback, Engine.Gemini, new TranscriptionPolicy(true, true, false, false, false, false, false, DictationShape.PeriodAlways, false, false) },
        { TranscribePurpose.LiveFallback, Engine.OpenAI, new TranscriptionPolicy(true, true, false, false, false, false, false, DictationShape.PeriodAlways, false, false) },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void For_IsTodaysBehaviour(TranscribePurpose purpose, Engine engine, TranscriptionPolicy expected) =>
        Assert.Equal(expected, TranscriptionPolicy.For(purpose, engine));

    [Fact]
    public void Table_CoversEveryPurposeAndEngine()
    {
        var rows = Table.Select(r => ((TranscribePurpose)r[0], (Engine)r[1])).ToHashSet();
        foreach (var purpose in Enum.GetValues<TranscribePurpose>())
            foreach (var engine in Enum.GetValues<Engine>())
                Assert.Contains((purpose, engine), rows);
    }

    [Fact]
    public void Punctuation_StoredModeOnlyOnThisPc()
    {
        var dictation = TranscriptionPolicy.For(TranscribePurpose.Dictation, Engine.Local);
        Assert.Equal(PunctuationMode.SpokenOnly, dictation.Punctuation(PunctuationMode.SpokenOnly, Engine.Local));
        Assert.Equal(PunctuationMode.Automatic, TranscriptionPolicy.For(TranscribePurpose.Dictation, Engine.Gemini).Punctuation(PunctuationMode.SpokenOnly, Engine.Gemini));
        Assert.Equal(PunctuationMode.SpokenOnly, TranscriptionPolicy.For(TranscribePurpose.LivePiece, Engine.Local).Punctuation(PunctuationMode.SpokenOnly, Engine.Local));
        foreach (var purpose in new[] { TranscribePurpose.Instruction, TranscribePurpose.TemplateBody, TranscribePurpose.QuickActionTranscript, TranscribePurpose.MeetingChunk, TranscribePurpose.LiveFallback })
            Assert.Equal(PunctuationMode.Automatic, TranscriptionPolicy.For(purpose, Engine.Local).Punctuation(PunctuationMode.SpokenOnly, Engine.Local));
    }

    private static Settings NewSettings() =>
        Settings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json"), new PlainSecretProtector());

    [Fact]
    public void MissingKeyProvider_NamesTheProviderWithoutKey()
    {
        var s = NewSettings();
        s.ApiKey = "";
        s.OpenAiKey = "  ";
        Assert.Equal("Gemini", s.MissingKeyProvider(Engine.Gemini));
        Assert.Equal("OpenAI", s.MissingKeyProvider(Engine.OpenAI));
        Assert.Null(s.MissingKeyProvider(Engine.Local));

        s.ApiKey = "AIza-test";
        Assert.Null(s.MissingKeyProvider(Engine.Gemini));
        Assert.Equal("OpenAI", s.MissingKeyProvider(Engine.OpenAI));

        s.OpenAiKey = "sk-test";
        Assert.Null(s.MissingKeyProvider(Engine.OpenAI));
    }
}
