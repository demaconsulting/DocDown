using DemaConsulting.DocDown.Pdf.Tests.TestData;
using DemaConsulting.PdfKit.Layout;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     Unit tests for the PDF region writer, proving how tables and lists found by PdfKit's layout
///     analysis are written as GitHub-flavored markdown tables and markdown lists.
/// </summary>
/// <remarks>
///     The regions come from PdfKit's layout analysis — the unit's documented input — of PDFs
///     generated at test time; the block text is read by a plain stand-in for the text extractor's
///     visible-text reader, so these tests depend on nothing but the unit and PdfKit.Layout.
/// </remarks>
public class PdfRegionWriterTests
{
    /// <summary>Gets the ambient test cancellation token so the analysis stays responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a tagged table is written with its header row first, its merged cells' text in the
    ///     first cell they cover, the covered cells empty and counted, and a pipe escaped.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteTable_TaggedTableWithMergedCells_FlattensSpansAndEscapesPipe()
    {
        // Arrange: the tagged table of three columns with a row span and a column span
        var table = Assert.IsType<PdfLayoutTable>(Assert.Single(RegionsOf(PdfFidelityFixtures.WithTaggedTableWithMergedCells())));

        // Act: write it
        var result = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteTable(table, TextOf);

        // Assert: the exact table, with its caption on its own line before it
        Assert.Equal(
            PdfFidelityFixtures.TaggedTableCaption + "\n\n"
            + "| Region | Q1 | Q2 |\n"
            + "| --- | --- | --- |\n"
            + "| North | 10 | 12\\|14 |\n"
            + "|  | Pending review |  |\n",
            result.Markdown);
        Assert.Equal(2, result.FlattenedCells);
    }

    /// <summary>
    ///     Proves a table with no declared header row is written with its first row as the header.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteTable_RuledTableWithoutHeaderRow_UsesFirstRowAsHeader()
    {
        // Arrange: the table PdfKit detected from a ruled grid, which declares no header
        var table = Assert.IsType<PdfLayoutTable>(Assert.Single(RegionsOf(PdfFidelityFixtures.WithRuledTable())));
        Assert.DoesNotContain(table.Rows, row => row.IsHeader);

        // Act: write it
        var result = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteTable(table, TextOf);

        // Assert: the first row heads the table and nothing was flattened
        Assert.Equal(
            "| Office | Staff | Code |\n"
            + "| --- | --- | --- |\n"
            + "| Berlin | 42 | a\\|b |\n"
            + "| Madrid | 17 | c |\n",
            result.Markdown);
        Assert.Equal(0, result.FlattenedCells);
    }

    /// <summary>
    ///     Proves a table whose cells carry no text writes nothing, so no empty table shell is emitted.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteTable_NoVisibleCellText_WritesNothing()
    {
        // Arrange: a real table, read through a text function that sees nothing
        var table = Assert.IsType<PdfLayoutTable>(Assert.Single(RegionsOf(PdfFidelityFixtures.WithRuledTable())));

        // Act: write it with every block invisible
        var result = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteTable(table, _ => string.Empty);

        // Assert: nothing is written
        Assert.Equal(string.Empty, result.Markdown);
    }

    /// <summary>
    ///     Proves a lettered list keeps its meaningful labels, a nested bulleted list is indented
    ///     under its item without its bullet glyphs, and a decimal list uses markdown's own numbers.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteList_TaggedLists_KeepsMeaningfulLabelsAndNests()
    {
        // Arrange: the tagged lettered list (with a nested bulleted list) and the decimal list
        var regions = RegionsOf(PdfFidelityFixtures.WithTaggedLists());
        Assert.Equal(2, regions.Count);
        var lettered = Assert.IsType<PdfLayoutList>(regions[0]);
        var numbered = Assert.IsType<PdfLayoutList>(regions[1]);

        // Act: write both
        var letteredResult = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteList(lettered, TextOf);
        var numberedResult = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteList(numbered, TextOf);

        // Assert: the lettered list is ordered, keeps "a)" and "b)", and nests the bullets under item b
        Assert.Equal(
            "1. a) Prepare the lettered agenda\n"
            + "2. b) Review the lettered minutes\n"
            + "   - Nested bullet about attendance\n"
            + "   - Nested bullet about actions\n",
            letteredResult.Markdown);
        Assert.Equal(4, letteredResult.ItemCount);

        // Assert: the decimal labels became markdown's numbers rather than being repeated
        Assert.Equal("1. First numbered step\n2. Second numbered step\n", numberedResult.Markdown);
        Assert.Equal(2, numberedResult.ItemCount);
    }

    /// <summary>
    ///     Proves lists detected from geometry are written as an ordered and an unordered list.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteList_UntaggedLists_WritesOrderedAndUnorderedLists()
    {
        // Arrange: the numbered and bulleted lists PdfKit detected from their labels
        var regions = RegionsOf(PdfFidelityFixtures.WithUntaggedLists());
        Assert.Equal(2, regions.Count);

        // Act: write both
        var numbered = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteList(Assert.IsType<PdfLayoutList>(regions[0]), TextOf);
        var bulleted = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteList(Assert.IsType<PdfLayoutList>(regions[1]), TextOf);

        // Assert: numbers for the first, dashes (without the bullet glyphs) for the second
        Assert.Equal("1. Open the cover\n2. Remove the old filter\n3. Insert the new filter\n", numbered.Markdown);
        Assert.Equal("- Wear gloves\n- Keep the manual\n- Recycle the old filter\n", bulleted.Markdown);
        Assert.Equal(3, bulleted.ItemCount);
    }

    /// <summary>
    ///     Proves a null region is rejected as a caller error.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteTable_NullTable_ThrowsArgumentNullException()
    {
        // Act + Assert: the table is the unit's input and is mandatory
        Assert.Throws<ArgumentNullException>(
            () => global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteTable(null!, TextOf));
    }

    /// <summary>
    ///     Analyzes a generated document and returns the regions of its first page.
    /// </summary>
    /// <param name="bytes">The generated document bytes.</param>
    /// <returns>The outermost regions of the first page, in reading order.</returns>
    /// <remarks>Asks for tagged and geometric regions, as the text extractor does.</remarks>
    private static IReadOnlyList<PdfLayoutRegion> RegionsOf(byte[] bytes)
    {
        using var document = PdfFixtures.Open(bytes);
        var layout = PdfLayoutAnalyzer.Analyze(
            document,
            PdfLayoutOptions.Default with { RegionDetection = PdfLayoutRegionDetection.TaggedThenGeometric },
            Ct);
        return layout.Pages[0].Regions;
    }

    /// <summary>
    ///     Reads blocks as one line of text, standing in for the text extractor's visible-text reader.
    /// </summary>
    /// <param name="blocks">The blocks to read.</param>
    /// <returns>Their texts joined with spaces.</returns>
    /// <remarks>Pure.</remarks>
    private static string TextOf(IReadOnlyList<PdfLayoutBlock> blocks) =>
        string.Join(" ", blocks.Select(block => block.Text.Trim()).Where(text => text.Length > 0));
}
