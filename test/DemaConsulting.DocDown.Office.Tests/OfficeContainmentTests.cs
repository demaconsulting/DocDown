using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office.Tests.Excel.TestData;
using DemaConsulting.DocDown.Office.Tests.PowerPoint.TestData;
using DemaConsulting.DocDown.Office.Tests.Word.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Office.Tests;

/// <summary>
///     System-level tests proving that a package the Open XML SDK cannot read safely is contained by
///     every SDK-based Office backend: refused with an explanation, or read with a note, never a crash.
/// </summary>
/// <remarks>
///     Each case runs the real engine with every Office backend registered over a document generated
///     at test time, so what is asserted is the outcome a user sees: the result and the files on disk.
///     The fixtures nest a few hundred levels, past the guard's limit but well short of the depth that
///     would exhaust the test thread's stack, so a regression fails an assertion instead of ending the
///     test process.
/// </remarks>
public class OfficeContainmentTests
{
    /// <summary>Gets the ambient test cancellation token.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a document, workbook, or presentation whose main part nests too deeply is reported as
    ///     unreadable with an explanation naming the nesting, and the output layout is still written.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    [Theory]
    [InlineData("nested.docx")]
    [InlineData("nested.xlsx")]
    [InlineData("nested.pptx")]
    public async Task OfficeContainment_DeeplyNestedMainPart_IsUnreadableWithExplanation(string name)
    {
        // Arrange / Act: extract a package whose main part nests past the limit
        using var temp = new TempScratch();
        var bytes = Path.GetExtension(name) switch
        {
            ".docx" => DocxFixtures.DocumentWithNestedTables(100),
            ".xlsx" => XlsxFixtures.DeeplyNestedWorkbookPart(),
            _ => PptxFixtures.DeeplyNestedPresentationPart()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: unreadable, with a plain explanation of why, and the layout still on disk
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            "main part nests its XML more than 256 levels deep, beyond what DocDown reads safely",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a header, worksheet, or slide that nests too deeply is set aside with a note naming
    ///     its role, while the rest of the document is still produced.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    /// <param name="role">The role the note names the set-aside part by.</param>
    /// <param name="keptText">Text from a part that is not set aside, which must still be extracted.</param>
    [Theory]
    [InlineData("deep-header.docx", "header", "Body text survives the header")]
    [InlineData("deep-sheet.xlsx", "worksheet", "Cell on the readable sheet")]
    [InlineData("deep-slide.pptx", "slide", "Body on the readable slide")]
    public async Task OfficeContainment_DeeplyNestedSecondaryPart_IsProducedWithNote(
        string name, string role, string keptText)
    {
        // Arrange / Act: extract a package with one secondary part nested past the limit
        using var temp = new TempScratch();
        var bytes = Path.GetExtension(name) switch
        {
            ".docx" => DocxFixtures.DocumentWithDeeplyNestedHeader(),
            ".xlsx" => XlsxFixtures.DeeplyNestedSheetWorkbook(),
            _ => PptxFixtures.DeckWithDeeplyNestedSlide()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: produced, with one note naming the part by role and the limit
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => note.Message == $"1 {role} part was not read because its XML nests more than 256 levels deep, "
                + "beyond what DocDown reads safely.");

        // Assert: the readable parts still reached the output
        var allText = string.Concat(
            Directory.GetFiles(scratch, "*.md", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains(keptText, allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a document, workbook, or presentation that declares a relationship to a missing part is
    ///     produced with one note, rather than failing as a whole.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    /// <param name="keptText">Text that must still be extracted.</param>
    [Theory]
    [InlineData("missing-part.docx", "quick brown fox")]
    [InlineData("missing-part.xlsx", "Coolant Pressure Requirement")]
    [InlineData("missing-part.pptx", "First bullet")]
    public async Task OfficeContainment_RelationshipToMissingPart_IsProducedWithNote(string name, string keptText)
    {
        // Arrange / Act: extract a package whose main part declares a relationship to a missing part
        using var temp = new TempScratch();
        var bytes = Path.GetExtension(name) switch
        {
            ".docx" => DocxFixtures.DocumentWithRelationshipToMissingPart(),
            ".xlsx" => XlsxFixtures.RelationshipToMissingPartWorkbook(),
            _ => PptxFixtures.DeckWithRelationshipToMissingPart()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: produced, with one plain note, and the content still extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => note.Message == "1 relationship in the package points to a part that is missing, so that item was skipped.");
        var allText = string.Concat(
            Directory.GetFiles(scratch, "*.md", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains(keptText, allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a document, workbook, or presentation carrying a document type declaration is reported
    ///     as unreadable with an explanation that says it contains a DTD, which DocDown refuses for
    ///     safety, rather than the parser's advice on how to enable DTDs.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    /// <param name="noun">The noun the explanation uses for the document.</param>
    [Theory]
    [InlineData("dtd.docx", "document")]
    [InlineData("dtd.xlsx", "workbook")]
    [InlineData("dtd.pptx", "presentation")]
    public async Task OfficeContainment_DocumentWithDtd_IsUnreadableWithDtdExplanation(string name, string noun)
    {
        // Arrange / Act: extract a package whose main part opens with a DTD
        using var temp = new TempScratch();
        var bytes = Path.GetExtension(name) switch
        {
            ".docx" => DocxFixtures.DocumentWithDtd(),
            ".xlsx" => XlsxFixtures.WorkbookWithDtd(),
            _ => PptxFixtures.DeckWithDtd()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: unreadable, explained as a DTD refusal, never as a setting to change
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            $"The {noun} contains a DTD (a document type declaration). DocDown refuses DTDs for safety",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        Assert.DoesNotContain("DtdProcessing", result.Failure.Explanation, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Extracts a fixture through an engine carrying every Office backend.
    /// </summary>
    /// <param name="temp">The temporary folder that holds the input and the output.</param>
    /// <param name="name">The input file name.</param>
    /// <param name="bytes">The input bytes.</param>
    /// <returns>The output folder and the extraction result.</returns>
    private static async Task<(string Folder, ExtractionResult Result)> ExtractAsync(
        TempScratch temp, string name, byte[] bytes)
    {
        var engine = new DocDownBuilder().AddOffice().Build();
        var input = Path.Join(temp.Path, name);
        await File.WriteAllBytesAsync(input, bytes, Ct);
        var scratch = Path.Join(temp.Path, "out");
        var result = await engine.ExtractAsync(DocumentSource.FromFile(input), scratch, new ExtractionOptions(), Ct);
        return (scratch, result);
    }
}
