using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>
/// Gemini sometimes writes its reasoning into the visible answer between start_thought and
/// end_thought. Port of LeakedThoughtStripTests (Mac #443).
/// </summary>
public class LeakedThoughtStripTests
{
    [Fact]
    public void TextWithoutMarkersIsUnchangedApartFromTheLeadingWhitespaceTrim()
    {
        Assert.Equal("Hello there", TextCleanup.StripLeakedThought("Hello there"));
        Assert.Equal("Hello\nthere", TextCleanup.StripLeakedThought("Hello\nthere"));
        Assert.Equal("Hello", TextCleanup.StripLeakedThought("  \nHello"));
    }

    [Fact]
    public void AFullBlockAtTheStartIsRemovedAndTheAnswerIsKept()
    {
        var leaked = """
            start_thought
            Context: Work Chat (Teams) with colleague Mark.
            Wait, let's keep it close to dictation.
            end_thought
            Thanks Mark, I'll send the notes.
            """;
        Assert.Equal("Thanks Mark, I'll send the notes.", TextCleanup.StripLeakedThought(leaked));
    }

    [Fact]
    public void ACrLfAfterTheClosingMarkerIsTrimmedToo()
    {
        Assert.Equal(
            "Thanks Mark, I'll send the notes.",
            TextCleanup.StripLeakedThought("start_thought plan end_thought\r\nThanks Mark, I'll send the notes."));
    }

    [Fact]
    public void AnEndThoughtWithNoOpenerDropsThePrefix()
    {
        var leaked = """
            Context: Work Chat with colleague Mark.
            Wait, let's keep it close to dictation.
            end_thought
            Thanks Mark, I'll send the notes.
            """;
        Assert.Equal("Thanks Mark, I'll send the notes.", TextCleanup.StripLeakedThought(leaked));
    }

    [Fact]
    public void AStartThoughtWithNoCloserDropsTheTail()
    {
        var leaked = "Thanks Mark, I'll send the notes.\nstart_thought\nStill checking the spelling.";
        Assert.Equal("Thanks Mark, I'll send the notes.\n", TextCleanup.StripLeakedThought(leaked));
    }

    [Fact]
    public void TwoBlocksAreBothRemoved()
    {
        var leaked = "start_thought first end_thought Hello start_thought second end_thought there";
        Assert.Equal("Hello  there", TextCleanup.StripLeakedThought(leaked));
    }

    [Fact]
    public void AnOrphanEndThoughtBeforeAnUnclosedStartThoughtIsStillRemoved()
    {
        Assert.Equal("B", TextCleanup.StripLeakedThought("A end_thought B start_thought C"));
    }

    [Fact]
    public void NormalizeReplyStripsALeakedBlockBeforeTheWhitespaceCleanup()
    {
        var leaked = "start_thought Check spelling... end_thought\nHallo Mark";
        Assert.Equal("Hallo Mark", TextCleanup.NormalizeReply(leaked));
    }

    // ---- Leaked planning block (Mac #457) ----

    private const string ExampleAPlanning = """
        Notice from the audio:
        "Hi Christina, wir haben ...?"

        User voice style:
        Hi Kristina,
        Work chat register, informal.
        Keep it concise and clear.
        """;

    private const string ExampleAAnswer =
        "Hi Christina, wir haben für die IT mal drei Telekom SIM-Karten bestellt. Kannst du mal schauen, was das im Monat kostet?";

    private const string ExampleBPlanning = """
        The user dictates an email to "Herr Irion".
        Content:
        - Two open mediCAD invoices

        Formatting:
        - E-Mail style

        Details:
        "Hallo Herr Irion, ..."

        Check prompt constraints:
        - No markdown bold/headers.
        - Return ONLY plain text.
        """;

    private const string ExampleBAnswer = """
        Hallo Herr Irion,

        bei mir liegen noch zwei offene Rechnungen.

        Mit freundlichen Grüßen
        """;

    [Fact]
    public void ExampleAAsTwoPartsDropsThePlanningPart() =>
        Assert.Equal(ExampleAAnswer, TextCleanup.StripLeakedPlanning([ExampleAPlanning, ExampleAAnswer]));

    [Fact]
    public void ExampleBAsTwoPartsDropsThePlanningPart() =>
        Assert.Equal(ExampleBAnswer, TextCleanup.StripLeakedPlanning([ExampleBPlanning, ExampleBAnswer]));

    [Fact]
    public void ExampleBGluedIntoOnePartKeepsTheEmail() =>
        Assert.Equal(ExampleBAnswer, TextCleanup.StripLeakedPlanning([ExampleBPlanning + ExampleBAnswer]));

    [Fact]
    public void ExampleAGluedIntoOnePartKeepsTheMessage() =>
        Assert.Equal(ExampleAAnswer, TextCleanup.StripLeakedPlanning([ExampleAPlanning + ExampleAAnswer]));

    [Fact]
    public void ANormalGermanAnswerIsUnchanged()
    {
        var answer = "Hallo Mark,\n\nkurz: Danke.";
        Assert.Equal(answer, TextCleanup.StripLeakedPlanning([answer]));
        Assert.False(TextCleanup.LooksLikePlanning("Hallo Herr Irion,"));
        Assert.False(TextCleanup.LooksLikePlanning("Betreff: Rechnung"));
    }

    [Fact]
    public void ATwoPartAnswerThatIsNotPlanningIsJoined() =>
        Assert.Equal("Hallo Mark", TextCleanup.StripLeakedPlanning(["Hallo ", "Mark"]));

    [Fact]
    public void AFormattingLabelWithNoGluePointIsUnchanged()
    {
        var text = "Formatting: keep this whole note.";
        Assert.Equal(text, TextCleanup.StripLeakedPlanning([text]));
    }

    [Fact]
    public void APlanningPartIsDroppedEvenWhenTheAnswerIsNotGluedToIt()
    {
        var planning = "Notice from the audio:\n\"Hi?\"";
        var answer = "Hi Christina, danke.";
        Assert.Equal(answer, TextCleanup.StripLeakedPlanning([planning, answer]));
    }

    [Fact]
    public void WhenEveryPartIsPlanningTheJoinedTextIsKept()
    {
        string[] parts = ["Plan: draft the note.", "Formatting: plain text."];
        Assert.Equal(string.Concat(parts), TextCleanup.StripLeakedPlanning(parts));
    }

    [Fact]
    public void AGluePointAcceptsUnicodeUppercaseLetters()
    {
        Assert.Equal("Ähne", TextCleanup.StripLeakedPlanning(["Check constraints: note.Ähne"]));
        Assert.Equal("Öl", TextCleanup.StripLeakedPlanning(["Check constraints: note.Öl"]));
        Assert.Equal("Übung", TextCleanup.StripLeakedPlanning(["Check constraints: note.Übung"]));
    }

    [Fact]
    public void AGluePointAfterAnAbbreviationOrAShortWordNeverCutsARealAnswer()
    {
        const string usOffice = "Task: Ship it to the U.S. office";
        Assert.Equal(usOffice, TextCleanup.StripLeakedPlanning([usOffice]));
        const string doctor = "Details: call Dr.Meyer tomorrow";
        Assert.Equal(doctor, TextCleanup.StripLeakedPlanning([doctor]));
        const string clearOffice = "Selected text: Ship it to the U.S.Office today";
        Assert.Equal(clearOffice, TextCleanup.StripLeakedPlanning([clearOffice]));
        const string clearDoctor = "Check constraints: call Dr.Meyer tomorrow";
        Assert.Equal(clearDoctor, TextCleanup.StripLeakedPlanning([clearDoctor]));
    }

    [Fact]
    public void AGluedLeakAfterALowercaseWordOrADigitStillCuts()
    {
        Assert.Equal("Hello Anna, thanks",
            TextCleanup.StripLeakedPlanning(["Check constraints: rewrite the email politely.Hello Anna, thanks"]));
    }

    [Theory]
    [InlineData("Plan: list 2025.Results follow")]
    [InlineData("Plan: MRT der LWS.Kontrolle in zwei Wochen")]
    public void APlanHeadingWithAGluePointStaysWhole(string answer)
    {
        Assert.Equal(answer, TextCleanup.StripLeakedPlanning([answer]));
        Assert.Equal(answer, TextCleanup.NormalizeReply(answer));
    }

    [Fact]
    public void SeparatePartsWithOnlyPlanAndDetailsHeadingsStayWhole()
    {
        var json = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Plan: Kontrolle in zwei Wochen.\\n\\n\"},{\"text\":\"Medikation: Ibuprofen\"}]}}]}";
        var whole = "Plan: Kontrolle in zwei Wochen.\n\nMedikation: Ibuprofen";
        Assert.Equal(whole, GeminiClient.ExtractText(json));
        Assert.Equal(whole, TextCleanup.NormalizeReply(GeminiClient.ExtractText(json)));
    }

    [Fact]
    public void ASeparateTaskPartIsStillDropped() =>
        Assert.Equal("Hallo Mark", TextCleanup.DropLeakedPlanningParts(["Check constraints: greet.", "Hallo Mark"]));

    [Fact]
    public void ExtractTextWithoutThePlanningDropKeepsEveryPart()
    {
        var json = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"The user wants a note.\\n\"},{\"text\":\"Hallo Mark\"}]}}]}";
        Assert.Equal("The user wants a note.\nHallo Mark", GeminiClient.ExtractText(json, dropPlanning: false));
    }

    [Fact]
    public void NormalizeReplyWithoutThePlanningStripStillDropsThoughtBlocks()
    {
        var note = "The user wants a note.\nPlan: x\n\nMedikation: y";
        Assert.Equal(note, TextCleanup.NormalizeReply("start_thought check end_thought\n" + note, stripPlanning: false));
    }

    [Fact]
    public void ExtractTextDropsASeparatePlanningPartAndSkipsThoughtParts()
    {
        var planning = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Notice from the audio:\\n\\\"Hi?\\\"\"},{\"text\":\"Hi Christina, danke.\"}]}}]}";
        Assert.Equal("Hi Christina, danke.", GeminiClient.ExtractText(planning));

        var thought = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"thinking...\",\"thought\":true},{\"text\":\"Hallo Mark\"}]}}]}";
        Assert.Equal("Hallo Mark", GeminiClient.ExtractText(thought));

        var leaked = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"start_thought Check spelling... end_thought\\nHallo Mark\"}]}}]}";
        Assert.Equal("Hallo Mark", TextCleanup.NormalizeReply(GeminiClient.ExtractText(leaked)));
    }

    // ---- One string, every provider (Mac #576 R243) ----

    [Fact]
    public void AgentReplyDropsPlanningBlock()
    {
        var raw = "Plan: write a short greeting.\nThe user asked for a hello.\n\nHallo Mark";
        Assert.Equal("Hallo Mark", TextCleanup.NormalizeReply(raw));
        Assert.Equal("Hallo Mark", TextCleanup.NormalizeReply("The user wants a greeting.\n\nHallo Mark"));
        Assert.Equal("Hallo Mark", TextCleanup.StripLeakedPlanning(["The user wants a greeting.\n\nHallo Mark"]));
    }

    [Fact]
    public void BlankLineBranchKeepsSeveralAnswerParagraphs() =>
        Assert.Equal("Hallo Mark,\n\nbis morgen.",
            TextCleanup.StripLeakedPlanning("Plan: greet.\n\nCheck constraints: short.\n\nHallo Mark,\n\nbis morgen."));

    [Fact]
    public void BlankLineBranchNeverCutsWithoutAnAnswerParagraph()
    {
        Assert.Equal("Plan: a\n\nTask: b", TextCleanup.StripLeakedPlanning("Plan: a\n\nTask: b"));
        Assert.Equal("Hallo Mark,\n\nPlan: morgen", TextCleanup.StripLeakedPlanning("Hallo Mark,\n\nPlan: morgen"));
    }

    [Theory]
    [InlineData("Plan: MRT der LWS, Kontrolle in zwei Wochen.\n\nMit freundlichen Grüßen")]
    [InlineData("Plan:\n- Ibuprofen 600\n- Physiotherapie\n\nWiedervorstellung bei Bedarf.")]
    [InlineData("Details: siehe Anhang.\n\nViele Grüße")]
    public void ASingleLabelIsARealAnswerAndStaysWhole(string answer) =>
        Assert.Equal(answer, TextCleanup.NormalizeReply(answer));

    [Theory]
    [InlineData("Plan: Kontrolle in zwei Wochen.\n\nTermin:Montag 10 Uhr")] // the glue point sits in the answer
    [InlineData("Plan: Kontrolle in zwei Wochen.\nTermin:Montag 10 Uhr")]
    [InlineData("Plan: MRT der LWS.\nDetails: siehe Befund.\n\nMit freundlichen Grüßen")] // both are German headings too
    [InlineData("Details: siehe Befund.\n\nPlan: MRT der LWS.\n\nTermin:Montag 10 Uhr")]
    public void GermanPlanAndDetailsHeadingsNeverCostText(string answer) =>
        Assert.Equal(answer, TextCleanup.NormalizeReply(answer));

    [Theory]
    [InlineData("The user cannot log in since the last update.\n\nSteps to reproduce: open the app and press login.")]
    [InlineData("The user interface is slow.\n\nPlease check the settings page first.")]
    [InlineData("Task: Fix the login on Safari.\nDetails: It fails since Monday.\n\nPlease reply by Friday.")]
    [InlineData("Content: Quarterly report\nFormatting: A4\n\nPlease print it twice.")]
    [InlineData("Draft: Vertrag Nord.\nTask: prüfen.\n\nBitte bis Freitag.")]
    public void RealAnswersStayWhole(string answer) =>
        Assert.Equal(answer, TextCleanup.NormalizeReply(answer));

    [Fact]
    public void AUserPlanningVerbStillDropsTheNotes() =>
        Assert.Equal("Hallo Anna,\n\nTermin:Montag 10 Uhr",
            TextCleanup.NormalizeReply("The user wants a note.\n\nHallo Anna,\n\nTermin:Montag 10 Uhr"));

    [Fact]
    public void ALeakIsCutBeforeTheAnswerNotInsideIt()
    {
        Assert.Equal("Termin:Montag 10 Uhr",
            TextCleanup.NormalizeReply("Plan: greet.\nCheck constraints: short.\n\nTermin:Montag 10 Uhr"));
        Assert.Equal("Befund unauffällig.\n\nPlan: MRT\n\nViele Grüße",
            TextCleanup.NormalizeReply("Check constraints: rewrite the note.Befund unauffällig.\n\nPlan: MRT\n\nViele Grüße"));
    }

    [Fact]
    public void ExampleBSeparatedByBlankLineKeepsTheEmail() =>
        Assert.Equal(ExampleBAnswer.Replace("\r\n", "\n"),
            TextCleanup.NormalizeReply(ExampleBPlanning + "\n\n" + ExampleBAnswer));

    [Fact]
    public void GeminiSinglePartWithBlankLineIsCutByNormalizeReply()
    {
        var json = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Plan: greet.\\nCheck constraints: short.\\n\\nHallo Mark\"}]}}]}";
        Assert.Equal("Plan: greet.\nCheck constraints: short.\n\nHallo Mark", GeminiClient.ExtractText(json));
        Assert.Equal("Hallo Mark", TextCleanup.NormalizeReply(GeminiClient.ExtractText(json)));
    }

    [Fact]
    public void DropLeakedPlanningPartsOnlyHandlesSeparateParts()
    {
        Assert.Equal(ExampleAAnswer, TextCleanup.DropLeakedPlanningParts([ExampleAPlanning, ExampleAAnswer]));
        Assert.Equal("Task: note.Hello", TextCleanup.DropLeakedPlanningParts(["Task: note.Hello"]));
    }
}
