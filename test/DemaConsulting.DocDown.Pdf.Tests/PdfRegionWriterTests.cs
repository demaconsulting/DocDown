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
    ///     Proves a lettered list keeps its meaningful labels behind unordered markers, a nested
    ///     bulleted list is indented under its item without its bullet glyphs, and a decimal list
    ///     uses markdown's own numbers.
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

        // Assert: the lettered list keeps "a)" and "b)" behind unordered markers, so no item is
        // marked twice, and nests the bullets under item b
        Assert.Equal(
            "- a) Prepare the lettered agenda\n"
            + "- b) Review the lettered minutes\n"
            + "  - Nested bullet about attendance\n"
            + "  - Nested bullet about actions\n",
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
    ///     Proves a table whose header row is not its first row is written with that header row
    ///     first and every other row after it, in order.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteTable_HeaderRowNotFirst_WritesHeaderRowFirst()
    {
        // Arrange: a tagged table whose second row is its header row
        var table = Assert.IsType<PdfLayoutTable>(Assert.Single(RegionsOf(PdfContainmentFixtures.WithHeaderRowNotFirst())));

        // Act: write it
        var result = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteTable(table, TextOf);

        // Assert: the header row heads the table, and the rows around it keep their order
        Assert.Equal(
            "| Region | Q1 | Q2 |\n"
            + "| --- | --- | --- |\n"
            + "| Preliminary | figures | only |\n"
            + "| North | 10 | 12 |\n",
            result.Markdown);
        Assert.Equal(0, result.FlattenedCells);
    }

    /// <summary>
    ///     Proves a list nested in a table cell is written as plain text in that cell and counted
    ///     as flattened.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteTable_ListNestedInCell_FlattensItIntoTheCellAndCountsIt()
    {
        // Arrange: a tagged table whose second cell holds a bulleted list
        var table = Assert.IsType<PdfLayoutTable>(Assert.Single(RegionsOf(PdfContainmentFixtures.WithListNestedInCell())));

        // Act: write it
        var result = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteTable(table, TextOf);

        // Assert: the list's text is the cell's text, on the cell's one line, and it is counted
        Assert.Equal(
            "| Kit | Contents |\n"
            + "| --- | --- |\n"
            + "| Travel | \u2022 Cable \u2022 Charger |\n",
            result.Markdown);
        Assert.Equal(1, result.FlattenedCells);
    }

    /// <summary>
    ///     Proves a list whose first item holds only a nested list still nests that list, under a
    ///     bare marker.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteList_FirstItemHoldsOnlyNestedList_NestsItUnderBareMarker()
    {
        // Arrange: a tagged list whose first item is nothing but a nested list
        var list = Assert.IsType<PdfLayoutList>(Assert.Single(RegionsOf(PdfContainmentFixtures.WithFirstItemHoldingOnlyNestedList())));

        // Act: write it
        var result = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteList(list, TextOf);

        // Assert: the nested items are indented under a bare first marker; the bare marker is not an item
        Assert.Equal(
            "-\n"
            + "  - Nested first point\n"
            + "  - Nested second point\n"
            + "- Outer second item\n",
            result.Markdown);
        Assert.Equal(3, result.ItemCount);
    }

    /// <summary>
    ///     Proves a table nested in a list item is written as an indented line of plain text under
    ///     the item and counted as flattened.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteList_TableNestedInItem_WritesItAsTextAndCountsIt()
    {
        // Arrange: a tagged numbered list whose first item holds a small table
        var list = Assert.IsType<PdfLayoutList>(Assert.Single(RegionsOf(PdfContainmentFixtures.WithTableNestedInListItem())));

        // Act: write it
        var result = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteList(list, TextOf);

        // Assert: the table's text is one line under its item, and it is counted as flattened
        Assert.Equal(
            "1. Compare the two offices\n"
            + "   Berlin 42 Madrid 17\n"
            + "2. Report the result\n",
            result.Markdown);
        Assert.Equal(2, result.ItemCount);
        Assert.Equal(1, result.FlattenedRegions);
    }

    /// <summary>
    ///     Proves a table PdfKit detected from aligned columns of text, with no ruling lines, is
    ///     written as a markdown table.
    /// </summary>
    [Fact]
    public void PdfRegionWriter_WriteTable_WhitespaceTable_WritesMarkdownTable()
    {
        // Arrange: the table PdfKit detected from whitespace alone
        var table = Assert.IsType<PdfLayoutTable>(Assert.Single(RegionsOf(PdfContainmentFixtures.WithWhitespaceTable())));

        // Act: write it
        var result = global::DemaConsulting.DocDown.Pdf.PdfRegionWriter.WriteTable(table, TextOf);

        // Assert: the aligned columns are the table's columns, the first row its header
        Assert.Equal(
            "| Office | Staff | Opened |\n"
            + "| --- | --- | --- |\n"
            + "| Berlin | 42 | 1998 |\n"
            + "| Madrid | 17 | 2004 |\n"
            + "| Oslo | 9 | 2011 |\n"
            + "| Vienna | 23 | 2015 |\n",
            result.Markdown);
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
    /// <remarks>Asks for tagged and geometric regions, ruled, whitespace, and list alike, as the text extractor does.</remarks>
    private static IReadOnlyList<PdfLayoutRegion> RegionsOf(byte[] bytes)
    {
        using var document = PdfFixtures.Open(bytes);
        var layout = PdfLayoutAnalyzer.Analyze(
            document,
            PdfLayoutOptions.Default with
            {
                RegionDetection = PdfLayoutRegionDetection.TaggedThenGeometric,
                GeometricRegions = PdfGeometricRegionOptions.Default with
                {
                    DetectRuledTables = true,
                    DetectWhitespaceTables = true,
                    DetectLists = true
                }
            },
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
