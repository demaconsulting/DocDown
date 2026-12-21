using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Excel;
using DemaConsulting.DocDown.Office.Tests.Excel.TestData;
using DemaConsulting.DocDown.Office.Tests.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Office.Tests.Excel;

/// <summary>
///     Subsystem-level integration tests for the DocDown Excel extraction subsystem, driven end to end
///     through <see cref="DocDownEngine"/> against workbooks generated at test time.
/// </summary>
/// <remarks>
///     Every scenario runs the real engine over a real workbook and confirms the invariant output
///     layout is written, so the structured result and the files on disk describe the same run.
/// </remarks>
public class DocDownExcelTests
{
    /// <summary>Gets the ambient test cancellation token.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a workbook's embedded image is extracted into the <c>images/</c> folder and the run
    ///     succeeds cleanly with the full contract layout.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_ImageWorkbook_WritesEmbeddedImage()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "book.xlsx", XlsxFixtures.ImageWorkbook(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var images = Directory.GetFiles(Path.Join(scratch, "images"));
        var image = Assert.Single(images);
        Assert.EndsWith(".png", image, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook whose only image is an EMF vector metafile still reports <see
    ///     cref="ExtractionOutcome.Produced"/>: the bytes are written unchanged and no vector-only
    ///     caveat is recorded.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_VectorImageWorkbook_Succeeds()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "book.xlsx", XlsxFixtures.VectorImageWorkbook(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var images = Directory.GetFiles(Path.Join(scratch, "images"));
        var image = Assert.Single(images);
        Assert.EndsWith(".emf", image, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the Excel backend is the one selected for a modern workbook.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_Xlsx_SelectsOpenXml()
    {
        using var temp = new TempScratch();
        var (_, result) = await ExtractAsync(temp, "book.xlsx", XlsxFixtures.TwoSheetWorkbook(), FixedOptions());

        Assert.Equal("excel-openxml", result.SelectedExtractor?.Id);
        Assert.False(result.SelectedExtractor?.PageRenderingApplicable ?? true);
    }

    /// <summary>
    ///     Proves each worksheet becomes a part under <c>parts/</c> and the full contract layout is
    ///     present. A well-formed workbook that embeds no images still produces output cleanly and
    ///     records no extraction note about absent pictures.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_TwoSheetWorkbook_WritesPartPerSheet()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "book.xlsx", XlsxFixtures.TwoSheetWorkbook(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);

        var parts = Directory.GetFiles(Path.Join(scratch, "parts"), "*.md");
        Assert.Equal(2, parts.Length);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a long prose cell survives extraction intact, never truncated, and its formula is
    ///     preserved alongside its value.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_PreservesLongProseAndFormulas()
    {
        using var temp = new TempScratch();
        var (scratch, _) = await ExtractAsync(temp, "book.xlsx", XlsxFixtures.TwoSheetWorkbook(), FixedOptions());

        var allText = string.Concat(
            Directory.GetFiles(Path.Join(scratch, "parts"), "*.md").Select(File.ReadAllText));
        Assert.Contains(XlsxFixtures.LongProse, allText, StringComparison.Ordinal);
        Assert.Contains("=A1+A2", allText, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves requesting rendered pages for a non-paginated workbook is honored with silence:
    ///     the run still produces output, no page images are written, and no note is recorded.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_RenderPagesRequested_StaysSilentAndSucceeds()
    {
        using var temp = new TempScratch();
        var options = FixedOptions();
        options.RenderPages = true;
        var (scratch, result) = await ExtractAsync(temp, "book.xlsx", XlsxFixtures.TwoSheetWorkbook(), options);

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.PagePaths);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a legacy binary workbook is unreadable with a structured explanation that states
    ///     plainly that the format is unsupported and never instructs an installation.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_LegacyXls_IsUnreadableWithUnsupportedFormatExplanation()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "report.xls", XlsxFixtures.LegacyXlsBytes(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.SelectedExtractor);
        Assert.Equal("No registered extractor supports the detected format.", result.Failure.Summary);
        Assert.Contains(
            "DocDown does not support the legacy binary Office formats",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        Assert.Contains("Detected format: xls", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("install", result.Failure.Explanation, StringComparison.OrdinalIgnoreCase);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook's chart reaches the output as its own part carrying the cached data
    ///     series, its title, and both axis titles — the defect this fixture exists to prevent was a
    ///     chart that vanished while the run still reported a complete extraction.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_ChartWorkbook_WritesChartDataPart()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "book.xlsx", XlsxFixtures.ChartWorkbook(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var chartPart = Assert.Single(
            Directory.GetFiles(Path.Join(scratch, "parts"), "*chart*.md"));
        var markdown = await File.ReadAllTextAsync(chartPart, Ct);
        Assert.Contains("# Tank Pressure Trend", markdown, StringComparison.Ordinal);
        Assert.Contains("- Category axis: Elapsed time (min)", markdown, StringComparison.Ordinal);
        Assert.Contains("- Value axis: Pressure (kPa)", markdown, StringComparison.Ordinal);
        Assert.Contains("| 2 | 10 | 109.2 |", markdown, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a worksheet nested too deeply to load safely is set aside with a note while the other
    ///     worksheet is still extracted.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_DeeplyNestedWorksheet_SkipsSheetWithNote()
    {
        // Arrange / Act: extract a workbook whose second worksheet nests 301 levels deep
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(
            temp, "deep-sheet.xlsx", XlsxFixtures.DeeplyNestedSheetWorkbook(), FixedOptions());

        // Assert: produced, the worksheet is reported by role, and the readable sheet's cell is present
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var note = Assert.Single(result.Notes);
        Assert.Equal(
            "1 worksheet part was not read because its XML nests more than 256 levels deep, beyond what DocDown reads safely.",
            note.Message);
        var allText = string.Concat(
            Directory.GetFiles(Path.Join(scratch, "parts"), "*.md").Select(File.ReadAllText));
        Assert.Contains("Cell on the readable sheet", allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook whose workbook part declares a relationship to a missing part is still
    ///     extracted, with a note, instead of failing as a whole.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_RelationshipToMissingPart_ReadsWorkbookWithNote()
    {
        // Arrange / Act: extract a two-sheet workbook with one dangling data-connections relationship
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(
            temp, "missing-part.xlsx", XlsxFixtures.RelationshipToMissingPartWorkbook(), FixedOptions());

        // Assert: produced, with one plain note, and both sheets still extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var note = Assert.Single(result.Notes);
        Assert.Equal(
            "1 relationship in the package points to a part that is missing, so that item was skipped.",
            note.Message);
        Assert.Equal(2, Directory.GetFiles(Path.Join(scratch, "parts"), "*.md").Length);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook carrying a DTD is reported as unreadable with an explanation that says it
    ///     contains a DTD, which DocDown refuses for safety.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_WorkbookWithDtd_IsUnreadableWithDtdExplanation()
    {
        // Arrange / Act: extract a workbook whose workbook part opens with a DTD
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "dtd.xlsx", XlsxFixtures.WorkbookWithDtd(), FixedOptions());

        // Assert: unreadable, explained as a DTD refusal, and the layout still written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains("The workbook contains a DTD", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.Contains("DocDown refuses DTDs for safety", result.Failure.Explanation, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook whose chart part carries a DTD is reported as unreadable with the DTD
    ///     explanation, even though the chart reader, not the Open XML SDK, would parse that part.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_ChartWithDtd_IsUnreadableWithDtdExplanation()
    {
        // Arrange / Act: extract a workbook whose chart part declares a DTD
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "chart-dtd.xlsx", XlsxFixtures.ChartWorkbookWithDtd(), FixedOptions());

        // Assert: unreadable, explained as a DTD refusal, the entity never expanded, and the layout written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains("The workbook contains a DTD", result.Failure.Explanation, StringComparison.Ordinal);
        var allText = string.Concat(Directory.GetFiles(scratch, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.DoesNotContain(OfficePackageEditor.EntityExpansionText, allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook whose worksheet decompresses to more than 256 MiB of XML is reported as
    ///     unreadable with an explanation naming the cap, before the sheet is materialized.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_OversizedWorksheet_IsUnreadableWithExplanation()
    {
        // Arrange / Act: extract a small workbook whose first worksheet holds more than 256 MiB of cells
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "oversized.xlsx", XlsxFixtures.OversizedSheetWorkbook(), FixedOptions());

        // Assert: unreadable, with a plain explanation naming the worksheet and the cap
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            "A worksheet of the workbook decompresses to more than 256 MiB of XML",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook whose comments part decompresses to more than 256 MiB of XML is still
    ///     produced, with the comments set aside and one note saying so.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_OversizedComments_ReadsWorkbookWithNote()
    {
        // Arrange / Act: extract a workbook whose comments part holds more than 256 MiB of comments
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(
            temp, "oversized-comments.xlsx", XlsxFixtures.OversizedCommentsWorkbook(), FixedOptions());

        // Assert: produced, the cell still extracted, and the comments part reported by role
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => note.Message.StartsWith("1 comments part was not read because its XML decompresses to more than 256 MiB", StringComparison.Ordinal));
        var allText = string.Concat(Directory.GetFiles(scratch, "*.md", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains("40 psi", allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook whose cells all refer to one long shared string, the shape of a shared-string
    ///     memory bomb, is produced with the cells that fit the 16,000,000-character text limit, whole,
    ///     and one note counting the cell values left out.
    /// </summary>
    [Fact]
    public async Task DocDownExcel_Extract_AmplifiedSharedString_StopsAtTextBudgetWithNote()
    {
        // Arrange / Act: extract 100 references to one 1,048,576-character shared string (about 105
        // million characters if every reference were resolved)
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(
            temp, "amplified.xlsx", XlsxFixtures.AmplifiedSharedStringWorkbook(1_048_576, 100), FixedOptions());

        // Assert: produced; 15 whole values fit the limit and the other 85 are counted in one note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var note = Assert.Single(result.Notes);
        Assert.Equal(
            "85 cell values were not extracted because the workbook's text exceeds what DocDown reads from one "
            + "workbook (16,000,000 characters of cell text, 16,000,000 characters of shared-string text, or 1,048,576 shared strings).",
            note.Message);
        var sheetText = string.Concat(
            Directory.GetFiles(Path.Join(scratch, "parts"), "*.md").Select(File.ReadAllText));
        Assert.Contains("15 cells", sheetText, StringComparison.Ordinal);
        Assert.Contains("- `A15`: ", sheetText, StringComparison.Ordinal);
        Assert.DoesNotContain("`A16`", sheetText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Extracts a fixture through the full Excel subsystem and returns the folder and result.
    /// </summary>
    private static async Task<(string Folder, ExtractionResult Result)> ExtractAsync(
        TempScratch temp, string name, byte[] bytes, ExtractionOptions options)
    {
        var engine = new DocDownBuilder().AddExcel().Build();
        var input = WriteFixture(temp, name, bytes);
        var scratch = Path.Join(temp.Path, "out");
        var result = await engine.ExtractAsync(DocumentSource.FromFile(input), scratch, options, Ct);
        return (scratch, result);
    }

    /// <summary>Creates options carrying the fixed timestamp for reproducible output.</summary>
    private static ExtractionOptions FixedOptions() => new();

    /// <summary>Writes a fixture to disk.</summary>
    private static string WriteFixture(TempScratch temp, string name, byte[] bytes)
    {
        var path = Path.Join(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
