using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>
/// TranscriptChain runs exactly the steps the row of TranscriptionPolicy lists, in a fixed order. Each step is observed on
/// an input only that step changes, for every purpose and engine.
/// </summary>
public class TranscriptChainTests
{
    private static readonly string[] GlossaryLines = { "goedde", "Joschka", "SumUp" };

    private static TranscriptContext Ctx(TranscribePurpose purpose, Engine engine, PunctuationMode mode = PunctuationMode.Automatic,
        double seconds = 3, bool timedMarks = false, IReadOnlyList<string>? glossary = null) =>
        new(purpose, engine, mode, timedMarks, seconds, new GlossaryIndex(glossary ?? GlossaryLines));

    public static TheoryData<TranscribePurpose, Engine> Rows
    {
        get
        {
            var rows = new TheoryData<TranscribePurpose, Engine>();
            foreach (var purpose in Enum.GetValues<TranscribePurpose>())
                foreach (var engine in Enum.GetValues<Engine>())
                    rows.Add(purpose, engine);
            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void OfflineFinish_RunsOnlyForTextDecodedOnThisPcWhenTheRowSaysSo(TranscribePurpose purpose, Engine engine)
    {
        var row = TranscriptionPolicy.For(purpose, engine);
        // Only the finisher writes a quantity number word as a digit.
        var text = TranscriptChain.Finish("Blutdruck 140 zu neunzig", Ctx(purpose, engine));
        Assert.Equal(engine == Engine.Local && row.OfflineFinish, text.Contains("90"));
        Assert.Equal(engine != Engine.Local || !row.OfflineFinish, text.Contains("neunzig"));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void SpokenPunctuation_RunsForEveryTextDecodedOnThisPc_AndNeverForCloudText(TranscribePurpose purpose, Engine engine)
    {
        var text = TranscriptChain.Finish("Anamnese Doppelpunkt Patient klagt", Ctx(purpose, engine));
        Assert.Equal(engine == Engine.Local, text.Contains("Anamnese:"));
        Assert.Equal(engine != Engine.Local, text.Contains("Doppelpunkt"));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void KeepsEdgeBreaks_OnlyWhereTheRowKeepsThem(TranscribePurpose purpose, Engine engine)
    {
        var row = TranscriptionPolicy.For(purpose, engine);
        var text = TranscriptChain.Finish("Befund neuer Absatz", Ctx(purpose, engine));
        Assert.Equal(engine == Engine.Local && row.OfflineFinish && row.KeepsEdgeBreaks, text.EndsWith("\n\n"));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void GlossaryBackstops_RespellNamesOnlyWhereTheRowRunsThem(TranscribePurpose purpose, Engine engine)
    {
        var row = TranscriptionPolicy.For(purpose, engine);
        var text = TranscriptChain.Finish("Herr Gödde war da", Ctx(purpose, engine));
        Assert.Equal(row.GlossaryBackstops, text.Contains("Goedde"));
        Assert.Equal(!row.GlossaryBackstops, text.Contains("Gödde"));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void EchoStrip_CutsATrailingGlossaryListOnlyWhereTheRowStripsIt(TranscribePurpose purpose, Engine engine)
    {
        var row = TranscriptionPolicy.For(purpose, engine);
        var text = TranscriptChain.Finish("Wir reden heute über den Plan und mehr. Joschka SumUp", Ctx(purpose, engine));
        Assert.Equal(!(row.GlossaryBackstops && row.EchoStrip), text.Contains("Joschka"));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Shape_CapitalAndPeriodAsTheRowSays(TranscribePurpose purpose, Engine engine)
    {
        var row = TranscriptionPolicy.For(purpose, engine);
        foreach (var mode in new[] { PunctuationMode.Automatic, PunctuationMode.SpokenOnly })
        {
            var text = TranscriptChain.Finish("das passt gut", Ctx(purpose, engine, mode));
            var shaped = row.Shape != DictationShape.None;
            var period = row.Shape == DictationShape.PeriodAlways || (row.Shape == DictationShape.PeriodInAutomatic && mode == PunctuationMode.Automatic);
            // Local text in "Only when spoken" mode gets no period from the finisher either (spoken marks only).
            var expected = (shaped ? "Das passt gut" : "das passt gut") + (period ? "." : "");
            Assert.Equal(expected, text);
        }
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void PlausibilityGate_DropsTextFarLongerThanTheRecording(TranscribePurpose purpose, Engine engine)
    {
        var row = TranscriptionPolicy.For(purpose, engine);
        var text = TranscriptChain.Finish(string.Join(' ', Enumerable.Repeat("wort", 100)), Ctx(purpose, engine, seconds: 1));
        Assert.Equal(row.PlausibilityGate, text.Length == 0);
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void RefusalGate_DropsAChatbotAnswerOnlyWhereTheRowChecks(TranscribePurpose purpose, Engine engine)
    {
        var row = TranscriptionPolicy.For(purpose, engine);
        var text = TranscriptChain.Finish("Please provide the audio file.", Ctx(purpose, engine));
        Assert.Equal(row.RefusalGate, text.Length == 0);
    }

    [Fact]
    public void Run_RawIsTheTextBeforeShapeAndGates()
    {
        var result = TranscriptChain.Run("herr gödde kommt", Ctx(TranscribePurpose.Dictation, Engine.Gemini));
        Assert.Equal("herr goedde kommt", result.Raw);
        Assert.Equal("Herr goedde kommt.", result.Text);
    }

    [Fact]
    public void LivePiece_IsFinishedKeepingEdgeBreaksThenBackstopped_NotShaped()
    {
        var ctx = Ctx(TranscribePurpose.LivePiece, Engine.Local, PunctuationMode.Automatic);
        Assert.Equal("Befund\n\n", TranscriptChain.Finish("Befund neuer Absatz", ctx));
        Assert.Equal("herr goedde", TranscriptChain.Finish("herr gödde", ctx));
        Assert.Equal(LiveDictation.FinishPiece("Hmm, was ist das", PunctuationMode.Automatic),
            TranscriptChain.Finish("Hmm, was ist das", ctx with { Glossary = GlossaryIndex.Empty }));
    }

    [Fact]
    public void LivePiece_TimedMarksStayWhenTheDecodeFilteredThem()
    {
        var ctx = Ctx(TranscribePurpose.LivePiece, Engine.Local, PunctuationMode.SpokenOnly, timedMarks: true, glossary: Array.Empty<string>());
        Assert.Equal(LiveDictation.FinishPiece("Passt das? Ja!", PunctuationMode.SpokenOnly, timedMarks: true),
            TranscriptChain.Finish("Passt das? Ja!", ctx));
    }

    [Fact]
    public void LiveFallback_IsSpokenPunctuationBackstopsAndShape_WithoutFinisherOrGates()
    {
        var ctx = Ctx(TranscribePurpose.LiveFallback, Engine.Local, seconds: 1);
        // No finisher: a filler word that is not shaped away by the number words stays a filler for ForDictation only.
        Assert.Equal("Blutdruck 140 zu neunzig.", TranscriptChain.Finish("Blutdruck 140 zu neunzig", ctx));
        // No refusal and no plausibility gate.
        Assert.Equal("Please provide the audio file.", TranscriptChain.Finish("Please provide the audio file.", ctx));
        Assert.True(TranscriptChain.Finish(string.Join(' ', Enumerable.Repeat("wort", 100)), ctx).Length > 0);
    }

    [Fact]
    public void MeetingChunk_HasAPeriodWhateverThePunctuationMode_AndBothGates()
    {
        foreach (var mode in new[] { PunctuationMode.Automatic, PunctuationMode.SpokenOnly })
            Assert.Equal("Das passt gut.", TranscriptChain.Finish("das passt gut", Ctx(TranscribePurpose.MeetingChunk, Engine.Gemini, mode)));
    }

    [Fact]
    public void QuickAction_SkipsTheRefusalCheckATemplateBodyHas()
    {
        Assert.Equal("Please provide the audio file.",
            TranscriptChain.Finish("Please provide the audio file.", Ctx(TranscribePurpose.QuickActionTranscript, Engine.Gemini)));
        Assert.Equal("", TranscriptChain.Finish("Please provide the audio file.", Ctx(TranscribePurpose.TemplateBody, Engine.Gemini)));
    }

    [Fact]
    public void Instruction_IsTheRawTranscript()
    {
        Assert.Equal("herr gödde äh", TranscriptChain.Finish("herr gödde äh", Ctx(TranscribePurpose.Instruction, Engine.Gemini)));
    }

    [Fact]
    public void ParakeetText_SkipsTheEchoStripForTemplatesButNotForMeetings()
    {
        const string text = "Wir reden heute über den Plan und mehr. Joschka SumUp";
        Assert.Contains("Joschka", TranscriptChain.Finish(text, Ctx(TranscribePurpose.TemplateBody, Engine.Local)));
        Assert.DoesNotContain("Joschka", TranscriptChain.Finish(text, Ctx(TranscribePurpose.MeetingChunk, Engine.Local)));
    }

    [Fact]
    public void EndStrip_IsOffInTheChainWhenTheModelWasNotHandedTheGlossary()
    {
        // Mac R287: a glossary word at the end is the speaker's, not an echo, when the model never saw the glossary.
        var glossary = new[] { "Joschka" };
        const string raw = "Das ist ein 14 Zoll Notebook. Joschka.";
        var sent = new TranscriptContext(TranscribePurpose.Dictation, Engine.Gemini, PunctuationMode.Automatic, false, 3, new GlossaryIndex(glossary));
        Assert.Equal("Das ist ein 14 Zoll Notebook.", TranscriptChain.Finish(raw, sent));
        Assert.Equal(raw, TranscriptChain.Finish(raw, sent with { GlossarySent = false }));
    }

    [Fact]
    public void EchoRemoved_IsReportedOnlyWhenTheEndStripCutSomething()
    {
        var calls = 0;
        var ctx = new TranscriptContext(TranscribePurpose.Dictation, Engine.Gemini, PunctuationMode.Automatic, false, 3,
            new GlossaryIndex(new[] { "Joschka" }), GlossaryEchoRemoved: () => calls++);
        TranscriptChain.Finish("Das ist ein 14 Zoll Notebook.", ctx);
        Assert.Equal(0, calls);
        TranscriptChain.Finish("Das ist ein 14 Zoll Notebook. Joschka.", ctx);
        Assert.Equal(1, calls);
        TranscriptChain.Finish("Das ist ein 14 Zoll Notebook. Joschka.", ctx with { GlossarySent = false });
        Assert.Equal(1, calls);
    }
}
