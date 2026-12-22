using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>
/// The Dictate Prompt output may reorder and normalize the dictation but must not add content.
/// These cases pin what passes (reordering, number and segment normalization, inflection) and what is flagged.
/// </summary>
public class DictationFidelityCheckTests
{
    private const string Transcript =
        "Patient klagt seit fünf Tagen über Schmerzen im Nacken links, morgens schlimmer, kein Schwindel. Befund C5 C6 links eingeschränkt. Levator scapulae links hyperton. Rotation nach links sechzig Grad.";

    private static IReadOnlyList<string> Check(string output, params string?[] sources) =>
        DictationFidelityCheck.UnsupportedWords(output, sources);

    [Fact]
    public void FaithfulReorder_WithHeadingsAndMarker_Passes()
    {
        var output = "Anamnese:\nPatient klagt seit 5 Tagen über Schmerzen im Nacken links, morgens schlimmer, kein Schwindel.\n\nBefund:\nC5/C6 links eingeschränkt. Levator scapulae links hyperton. Rotation nach links 60 Grad.\n\nTherapie:\n(nicht diktiert)";
        Assert.Empty(Check(output, Transcript));
    }

    [Fact]
    public void InventedTherapy_IsFlagged()
    {
        var output = "Therapie:\nMobilisation C5/C6 links, Muskel-Energie-Technik Levator scapulae links, Dehnübung mitgegeben. Nächster Termin in einer Woche.";
        var flagged = Check(output, Transcript);
        foreach (var w in new[] { "Mobilisation", "Muskel", "Energie", "Technik", "Dehnübung", "mitgegeben", "Nächster", "Termin", "Woche" })
            Assert.Contains(w, flagged);
        foreach (var w in new[] { "links", "Levator", "C5" })
            Assert.DoesNotContain(w, flagged);
    }

    [Fact]
    public void InflectedForms_Match()
    {
        Assert.Empty(Check("kraniosakraler Technik", "kraniosakrale Technik"));
        Assert.Empty(Check("Schmerz", "Schmerzen"));
    }

    [Fact]
    public void SegmentNormalization_Passes() =>
        Assert.Empty(Check("L4/L5 und Th12/L1", "L4 L5 und Th12 L1"));

    [Fact]
    public void Markers_AreNotFlagged() =>
        Assert.Empty(Check("Psoas links [?] hyperton [Zuordnung prüfen]", "Psoas links hyperton"));

    [Fact]
    public void CaseDoesNotMatter() => Assert.Empty(Check("Psoas", "psoas"));

    [Fact]
    public void AddedAbbreviation_IsFlagged() =>
        Assert.Equal(new[] { "M" }, Check("M. psoas links hyperton", "Psoas links hyperton"));

    [Fact]
    public void InventedDiagnosis_IsFlaggedAlthoughItsHeadingLineIsSkipped() =>
        Assert.Equal(new[] { "Lumbago" }, Check("Diagnose:\nLumbago", "Patient klagt über Schmerzen im Rücken"));

    [Fact]
    public void SelectionCountsAsSupportedSource() =>
        Assert.Empty(Check("Lumbago links", "links", "Lumbago"));

    [Fact]
    public void DictatedCompoundSplitInTwoWords_MatchesJoinedWord() =>
        Assert.Empty(Check("Lendenwirbelsäule", "Lenden Wirbelsäule"));

    [Fact]
    public void RepeatedInventedWords_ReportedOnceInFirstOccurrenceOrder() =>
        Assert.Equal(new[] { "Zebra", "Apfel", "Birne" }, Check("Zebra Apfel zebra Apfel Birne", "links"));

    [Fact]
    public void WrongNumber_IsFlagged() =>
        Assert.Equal(new[] { "45" }, Check("Rotation 45 Grad", "Rotation sechzig Grad"));

    [Fact]
    public void FieldNameWithValue_StaysChecked() =>
        Assert.Equal(new[] { "rechts" }, Check("Befund: Psoas rechts", "Psoas links"));

    [Fact]
    public void MarkdownHeadingLines_AreNotFlagged() =>
        Assert.Empty(Check("## Befund\nPsoas links\n**Therapie:**\n(nicht diktiert)", "Psoas links"));

    [Fact]
    public void NullAndBlankSources_AreIgnored() =>
        Assert.Empty(Check("Psoas", null, "  ", "psoas"));

    [Fact]
    public void AddedNegation_IsFlagged() =>
        Assert.Equal(new[] { "keinen" }, Check("Patient hat keinen Schwindel", "Patient hat Schwindel"));

    [Fact]
    public void NegationFromTheSource_IsNotFlagged() =>
        Assert.Empty(Check("kein Fieber", "Patient hat kein Fieber"));

    [Fact]
    public void RewordedNegation_IsNotFlagged() =>
        Assert.Empty(Check("nicht Fieber", "Patient hat kein Fieber"));

    [Fact]
    public void InventedFindingDressedAsHeading_IsFlagged() =>
        Assert.Equal(new[] { "Verdacht", "Bandscheibenvorfall" },
            Check("Verdacht auf Bandscheibenvorfall:\nPsoas links", "Psoas links"));

    [Fact]
    public void KnownHeadingWithColon_IsNotFlagged() =>
        Assert.Empty(Check("Anamnese:\nPsoas links", "Psoas links"));

    [Fact]
    public void TemplateLabel_IsAllowed_ButExampleDrugInTemplateIsStillFlagged()
    {
        const string template = "Procedere:\nIbuprofen 600 bei Bedarf.\n# Nachsorge\nDosis: Ibuprofen";
        const string output = "Procedere: Ibuprofen. Nachsorge bleibt.";
        var flagged = DictationFidelityCheck.UnsupportedWords(output, new[] { "bleibt" }, template);
        Assert.DoesNotContain("Procedere", flagged);
        Assert.DoesNotContain("Nachsorge", flagged);
        Assert.Contains("Ibuprofen", flagged);
        // Without the template the custom label is an ordinary word.
        var without = Check(output, "bleibt");
        Assert.Contains("Procedere", without);
        Assert.Contains("Ibuprofen", without);
    }

    [Fact]
    public void ExampleContentInTemplate_IsNotASource()
    {
        const string template = "Anamnese:\nTherapie: Ibuprofen 400 mg";
        var flagged = DictationFidelityCheck.UnsupportedWords("Anamnese: Kopfschmerz\nTherapie: Ibuprofen 400 mg",
            new[] { "Kopfschmerz" }, template);
        Assert.Contains("Ibuprofen", flagged);
        Assert.Contains("400", flagged);
    }

    [Fact]
    public void LabelWords_TakeOnlyWordsBeforeTheColon()
    {
        var words = DictationFidelityCheck.LabelWords("Anamnese:\nBefund: Psoas rechts\n## Weitere Hinweise\nkein Label hier\n  \n");
        Assert.Contains("anamnese", words);
        Assert.Contains("befund", words);
        Assert.Contains("weitere", words);
        Assert.Contains("hinweise", words);
        Assert.DoesNotContain("psoas", words);
        Assert.DoesNotContain("label", words);
    }

    [Fact]
    public void GermanNumberCompound_AndItsDigits_AreTheSameNumber()
    {
        Assert.Empty(Check("Patient ist 21 Jahre alt.", "Patient ist einundzwanzig Jahre alt."));
        Assert.Empty(Check("Patient ist einundzwanzig Jahre alt.", "Patient ist 21 Jahre alt."));
        Assert.Empty(Check("Dosis 12 mg", "Dosis zwoelf mg"));
        Assert.Empty(Check("Dosis zwölf mg", "Dosis 12 mg"));
        Assert.Empty(Check("Rotation 140 Grad", "Rotation hundertvierzig Grad"));
        // English words keep their own table.
        Assert.Empty(Check("Pain 5 days", "Pain five days"));
        // A different number is still flagged.
        Assert.Contains("22", Check("Patient ist 22 Jahre alt.", "Patient ist einundzwanzig Jahre alt."));
    }
}
