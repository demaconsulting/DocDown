using System.IO.Compression;
using System.Text.Json;
using DemaConsulting.CanvasNet.Codecs;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Tests.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     System-level integration tests for the DemaConsulting.DocDown.Pdf extraction system, driven end to end
///     through <see cref="DocDownEngine"/> against PDFs generated at test time.
/// </summary>
/// <remarks>
///     <para>
///         Every scenario runs the real engine over a real PDF and ends by confirming the invariant
///         output layout is present on disk, so what the run reports always matches what was
///         written. That reconciliation is the highest-value assertion available: it makes a
///         dishonest extraction a test failure rather than a review finding.
///     </para>
///     <para>
///         An incomplete step is treated as the common case, not the exception. A PDF extractor that
///         ships no renderer records a note on every page-rendering request; a scanned document has
///         no text to find; a malformed JBIG2 image cannot be decoded; a
///         truncated file yields only the pages its repair recovered. Most rows below therefore
///         assert an honest, explained outcome rather than a clean success — which is what the
///         library promises.
///     </para>
///     <para>
///         Text-extraction quality is heuristic, so these tests assert properties of the output
///         (expected substrings, relative order, the presence of links and markers) rather than
///         golden markdown. Byte-exact comparison is reserved for the determinism scenario, where
///         both sides come from the same code.
///     </para>
/// </remarks>
public class DocDownPdfTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a plain text PDF produces the complete contract layout with no notes.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_SimpleTextPdf_ProducesContractLayout()
    {
        // Arrange: an engine with the PDF backend and a generated single-page text document
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", PdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract into a fresh scratch folder
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the run produced output, carried no failure or note, and the document's text is present
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        Assert.Empty(result.Notes);
        Assert.Equal("pdf", result.SelectedExtractor?.Id);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("quick brown fox", content, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Join(scratch, "summary.txt")));
        Assert.True(File.Exists(Path.Join(scratch, "manifest.json")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a document whose images use self-referencing color spaces is produced normally, with the
    ///     ordinary page's text, neither image written, and one note stating the fixed reason for both.
    /// </summary>
    /// <remarks>
    ///     Page 1 draws an image with a self-referencing ICC alternate and one with a self-referencing indexed
    ///     base; page 2 is ordinary text. A walk without a bound would end the test process; the extraction
    ///     returning a produced result is part of the evidence.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_SelfReferencingColorSpaces_ProducesLayoutWithNote()
    {
        // Arrange: an engine with the PDF backend and the two-cycle document
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "cycles.pdf", ColorSpaceCyclePdf.SelfReferencingColorSpaces());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract into a fresh scratch folder
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: produced, with the ordinary page's text, no image, and the fixed reason for both images
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.ImagePaths);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(ColorSpaceCyclePdf.OrdinaryPageText, content, StringComparison.Ordinal);
        var note = Assert.Single(result.Notes, note => note.Message.Contains("could not be decoded", StringComparison.Ordinal));
        Assert.Contains("(a color space that refers to itself): 2", note.Message, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a multi-page PDF reports its page count and carries every page's text in order.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_MultiPagePdf_ReportsPageCountAndAllText()
    {
        // Arrange: a generated three-page document whose pages carry distinguishable markers
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "multi.pdf", PdfFixtures.MultiPage(3));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the whole document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the manifest reports three pages and the content carries all three in reading order
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Equal(3, manifest.RootElement.GetProperty("document").GetProperty("pageCount").GetInt32());
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var first = content.IndexOf("Page 1 marker", StringComparison.Ordinal);
        var second = content.IndexOf("Page 2 marker", StringComparison.Ordinal);
        var third = content.IndexOf("Page 3 marker", StringComparison.Ordinal);
        Assert.True(first >= 0 && second > first && third > second, "page text is missing or out of reading order");
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves Japanese text drawn with a CID font that uses a predefined CJK CMap and has no
    ///     ToUnicode map reaches content.md.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_CjkPredefinedCMapText_ExtractsText()
    {
        // Arrange: a page whose Japanese line can only be read through the predefined CJK CMaps
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "cjk.pdf", PdfFidelityFixtures.WithCjkPredefinedCMapText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the Japanese text is in content.md and the run needed no note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.CjkText, content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a page whose two columns are drawn interleaved, right column first, is written
    ///     column by column in reading order.
    /// </summary>
    /// <remarks>
    ///     Text emitted in the order the page paints it would start with the right column and
    ///     alternate between the two, so this assertion can only pass when reading order is recovered.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TwoColumnPdfDrawnOutOfOrder_WritesColumnsInReadingOrder()
    {
        // Arrange: a page painting its two columns interleaved, right column first
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "columns.pdf", PdfFixtures.TwoColumnsDrawnOutOfOrder());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the whole left column precedes the whole right column, each top to bottom
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var positions = PdfFixtures.TwoColumnLeftLines.Concat(PdfFixtures.TwoColumnRightLines)
            .Select(line => content.IndexOf(line, StringComparison.Ordinal))
            .ToList();
        Assert.All(positions, position => Assert.True(position >= 0, "a column line is missing from content.md"));
        Assert.Equal(positions.Order().ToList(), positions);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a tagged PDF's declared headings are written at their declared level and counted.
    /// </summary>
    /// <remarks>
    ///     The structure is authoritative on a tagged page: the <c>H1</c> element is level one, the
    ///     unnumbered <c>H</c> element level two, and the <c>P</c> element a paragraph.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TaggedHeadings_WritesDeclaredLevels()
    {
        // Arrange: a tagged page carrying an H1, an unnumbered H, and a P element
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "tagged.pdf", PdfFixtures.WithTaggedHeadings());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: both declared headings are written at their level, and the paragraph stays a paragraph
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("\n# Introduction\n", content, StringComparison.Ordinal);
        Assert.Contains("\n## Background\n", content, StringComparison.Ordinal);
        Assert.Contains("\nThe quick brown fox jumps over the lazy dog.\n", content, StringComparison.Ordinal);

        // Assert: the inventory counts the two declared headings
        using var manifest = await ReadManifestAsync(scratch);
        var headings = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .Single(feature => feature.GetProperty("label").GetString() == "headings");
        Assert.Equal(2, headings.GetProperty("count").GetInt32());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an untagged PDF with a large bold title and bold section headings is written with
    ///     the inferred markdown headings, its body text kept as paragraphs, and the headings counted.
    /// </summary>
    /// <remarks>
    ///     An untagged PDF declares no headings, so the outline in content.md comes from the font
    ///     statistics of the page: the title at level one and the section headings at level two,
    ///     below the document's own title heading. The body text, a bold run-in label included, is
    ///     never promoted.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_UntaggedHeadings_WritesInferredHeadingsAndKeepsBodyText()
    {
        // Arrange: an untagged page with a 24-point bold title, 16-point bold sections, and body text
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "headings.pdf", PdfFidelityFixtures.WithUntaggedHeadings());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the inferred headings are markdown headings at their ranked levels
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains($"\n# {PdfFidelityFixtures.UntaggedTitle}\n", content, StringComparison.Ordinal);
        Assert.All(PdfFidelityFixtures.UntaggedSectionHeadings, heading =>
            Assert.Contains($"\n## {heading}\n", content, StringComparison.Ordinal));

        // Assert: the body text is written as plain paragraphs
        var lines = content.Split('\n');
        Assert.All(PdfFidelityFixtures.UntaggedBodyParagraphs, paragraph => Assert.Contains(paragraph, lines));

        // Assert: the inventory counts the three inferred headings and the three body paragraphs
        using var manifest = await ReadManifestAsync(scratch);
        var features = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .ToDictionary(
                feature => feature.GetProperty("label").GetString()!,
                feature => feature.GetProperty("count").GetInt32(),
                StringComparer.Ordinal);
        Assert.Equal(3, features["headings"]);
        Assert.Equal(3, features["paragraphs"]);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a tagged PDF whose short 24-point bold line is tagged as a paragraph writes it as a
    ///     paragraph, keeps the heading it declares in the body style, and counts only that heading.
    /// </summary>
    /// <remarks>
    ///     The structure is authoritative on a tagged page, so the font statistics that would make the
    ///     large line a heading on an untagged page add no heading here.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TaggedLargeBoldParagraph_KeepsDeclaredHeadingsOnly()
    {
        // Arrange: a tagged page with an H1 in the body style and a 24-point bold line tagged P
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "tagged-large.pdf", PdfFidelityFixtures.WithLargeBoldParagraph(tagged: true));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the declared heading is level one and the large line a plain paragraph
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains($"\n# {PdfFidelityFixtures.DeclaredBodyStyleHeading}\n", content, StringComparison.Ordinal);
        Assert.Contains($"\n{PdfFidelityFixtures.LargeBoldParagraph}\n", content, StringComparison.Ordinal);
        Assert.DoesNotContain($"# {PdfFidelityFixtures.LargeBoldParagraph}", content, StringComparison.Ordinal);

        // Assert: the inventory counts the one declared heading and three paragraphs
        using var manifest = await ReadManifestAsync(scratch);
        var features = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .ToDictionary(
                feature => feature.GetProperty("label").GetString()!,
                feature => feature.GetProperty("count").GetInt32(),
                StringComparer.Ordinal);
        Assert.Equal(1, features["headings"]);
        Assert.Equal(3, features["paragraphs"]);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a standalone bold line at the body size, followed by regular body text on an
    ///     untagged PDF, is written and counted as a heading over regular body text, and stays a
    ///     paragraph when the body text is itself mostly bold.
    /// </summary>
    /// <param name="boldBody">Whether the body paragraphs around the line are set bold.</param>
    /// <param name="headings">The number of headings the inventory must count.</param>
    /// <remarks>
    ///     The line is no larger than the body text, so only its weight can make it a heading, and
    ///     weight sets it apart only from regular body text.
    /// </remarks>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task DocDownPdf_Extract_BoldBodySizeLine_IsHeadingOnlyOverRegularBody(bool boldBody, int headings)
    {
        // Arrange: the untagged page with the bold line, over regular or bold body paragraphs
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "bold-line.pdf", PdfFidelityFixtures.WithBoldBodySizeLine(boldBody));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the bold line is a heading over regular body text and a paragraph over bold body text
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var lines = content.Split('\n');
        Assert.Contains(boldBody ? PdfFidelityFixtures.BoldBodySizeLine : $"# {PdfFidelityFixtures.BoldBodySizeLine}", lines);
        Assert.All(PdfFidelityFixtures.BoldBodySizeLineParagraphs, paragraph => Assert.Contains(paragraph, lines));

        // Assert: the inventory counts the inferred heading only over regular body text
        using var manifest = await ReadManifestAsync(scratch);
        var count = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .Single(feature => feature.GetProperty("label").GetString() == "headings");
        Assert.Equal(headings, count.GetProperty("count").GetInt32());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a tagged PDF whose heading is declared deeper than markdown's six levels writes it
    ///     at level six and counts it.
    /// </summary>
    /// <remarks>
    ///     The page tags an <c>H1</c>, an <c>H7</c> in the PDF 2.0 structure namespace, and a
    ///     paragraph. The deep heading is clamped rather than dropped or demoted to a paragraph.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TaggedHeadingDeeperThanSix_WritesLevelSix()
    {
        // Arrange: a tagged page with an H1, an H7, and a P element
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "deep.pdf", PdfFidelityFixtures.WithDeepTaggedHeading());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the H7 heading is written at level six and nothing deeper is written
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains($"\n###### {PdfFidelityFixtures.DeepHeading}\n", content, StringComparison.Ordinal);
        Assert.DoesNotContain("#######", content, StringComparison.Ordinal);

        // Assert: the inventory counts the two declared headings
        using var manifest = await ReadManifestAsync(scratch);
        var headings = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .Single(feature => feature.GetProperty("label").GetString() == "headings");
        Assert.Equal(2, headings.GetProperty("count").GetInt32());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves hidden text cannot turn visible body text into headings: a PDF whose visible lines
    ///     are all in the body style, over forty lines of white 4-point filler, is written with no
    ///     heading, and the filler is quoted in no artifact or file name.
    /// </summary>
    /// <remarks>
    ///     The filler outnumbers the visible letters, so a body size taken from every letter would make
    ///     the short 12-point body lines headings; the body size is taken from the visible letters, so
    ///     they stay paragraphs.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_HiddenFillerUnderBodyText_WritesNoHeadingAndQuotesFillerNowhere()
    {
        // Arrange: the untagged filler page
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "filler.pdf", PdfFidelityFixtures.WithHiddenFillerUnderBodyText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: every visible line is a plain paragraph
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var lines = content.Split('\n');
        Assert.All(PdfFidelityFixtures.FillerShortBodyLines, line => Assert.Contains(line, lines));
        Assert.Contains(PdfFidelityFixtures.FillerBodyParagraph, lines);

        // Assert: no heading is counted, the document title is the only heading line, and the filler appears nowhere
        Assert.Single(lines, line => line.StartsWith('#'));
        using var manifest = await ReadManifestAsync(scratch);
        var headings = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .Single(feature => feature.GetProperty("label").GetString() == "headings");
        Assert.Equal(0, headings.GetProperty("count").GetInt32());
        await AssertQuotedNowhereAsync(scratch, result, PdfFidelityFixtures.HiddenFillerToken);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves text left out as possibly hidden cannot turn visible body text into headings: a PDF
    ///     whose visible lines are all in the body style, over forty lines of 4-point filler drawn
    ///     under a soft mask or under a blend mode that cannot be evaluated, is written with no
    ///     heading, and the filler is quoted in no artifact or file name.
    /// </summary>
    /// <param name="scenario">The way the filler is drawn.</param>
    /// <param name="reason">The plain reason the filler must be counted under in summary.txt.</param>
    /// <remarks>
    ///     The filler's visibility is undetermined rather than hidden, so it is left out of the output
    ///     as possibly hidden; it must have no say in heading inference either, so the short 12-point
    ///     body lines stay paragraphs.
    /// </remarks>
    [Theory]
    [InlineData("soft-mask", "possibly hidden by a soft mask")]
    [InlineData("unknown-blend-mode", "possibly hidden by a blend mode")]
    public async Task DocDownPdf_Extract_UndeterminedFillerUnderBodyText_WritesNoHeadingAndQuotesFillerNowhere(string scenario, string reason)
    {
        // Arrange: the untagged filler page, its filler drawn the scenario's way
        var bytes = scenario switch
        {
            "unknown-blend-mode" => PdfDetectionFixtures.WithBlendModeFillerUnderBodyText("NotABlendMode"),
            _ => PdfDetectionFixtures.WithSoftMaskedFillerUnderBodyText()
        };
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "filler.pdf", bytes);
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: every visible line is a plain paragraph
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var lines = content.Split('\n');
        Assert.All(PdfFidelityFixtures.FillerShortBodyLines, line => Assert.Contains(line, lines));
        Assert.Contains(PdfFidelityFixtures.FillerBodyParagraph, lines);

        // Assert: no heading is counted, the document title is the only heading line, and the filler appears nowhere
        Assert.Single(lines, line => line.StartsWith('#'));
        using var manifest = await ReadManifestAsync(scratch);
        var headings = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .Single(feature => feature.GetProperty("label").GetString() == "headings");
        Assert.Equal(0, headings.GetProperty("count").GetInt32());
        await AssertQuotedNowhereAsync(scratch, result, PdfFidelityFixtures.HiddenFillerToken);

        // Assert: the filler is counted as hidden characters omitted under its plain reason
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches($@"[1-9]\d* hidden characters omitted \({reason}: \d+; page 1\)", summary);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a truncated PDF the parser can repair is extracted from the pages it recovered, with
    ///     a plain note saying it was repaired.
    /// </summary>
    /// <remarks>
    ///     The fixture is a two-page document cut off after its first page, the shape an interrupted
    ///     download leaves. The recovered page is real content, so the run is produced; the note is
    ///     what tells the consumer the output is not the whole document.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TruncatedPdf_ExtractsRecoveredPagesWithRepairNote()
    {
        // Arrange: a two-page document truncated after its first page
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "truncated.pdf", PdfFixtures.TruncatedAfterFirstPage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the damaged document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the recovered page is extracted and nothing is invented for the lost one
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Recovered page one.", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Lost page two.", content, StringComparison.Ordinal);

        // Assert: and a plain note states the repair and the parser's account of the damage
        var note = Assert.Single(result.Notes, candidate => candidate.Message.Contains("repaired", StringComparison.Ordinal)).Message;
        Assert.Contains("1 page was recovered", note, StringComparison.Ordinal);
        Assert.Contains("page tree", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Proves a page whose text a layout limit cut short still delivers the text found before the
    ///     limit and is named in a plain note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageBeyondLetterLimit_ReportsTruncatedPageNote()
    {
        // Arrange: a page with more letters than layout analysis reads
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "dense.pdf", PdfFixtures.WithTruncatedPageText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the run is produced and the text before the limit is delivered
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Marker text before the limit", content, StringComparison.Ordinal);

        // Assert: and a plain note names the page whose text was cut short
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("cut short", note, StringComparison.Ordinal);
        Assert.Contains("(page 1)", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an unreadable document information dictionary costs only the metadata: the content
    ///     is extracted, the declared properties are absent, and a plain note says why.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_UnreadableInformation_ExtractsContentWithMetadataAbsent()
    {
        // Arrange: a readable page behind an information dictionary that cannot be parsed
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "info.pdf", PdfFixtures.WithUnreadableInformation());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the content is extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Readable body text.", content, StringComparison.Ordinal);

        // Assert: no title is claimed, and the note explains the missing metadata
        using var manifest = await ReadManifestAsync(scratch);
        var document = manifest.RootElement.GetProperty("document");
        Assert.True(
            !document.TryGetProperty("title", out var title) || title.ValueKind == JsonValueKind.Null,
            "a title was reported from an unreadable information dictionary");
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("document information dictionary could not be read", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Proves a DCTDecode image round-trips byte-identically and is labeled a passthrough.
    /// </summary>
    /// <remarks>
    ///     This is the assertion that makes the passthrough provenance claim falsifiable rather than
    ///     decorative: the written file is compared against the exact JPEG the fixture embedded, not
    ///     against anything the extractor produced. If the extractor ever silently re-encoded a JPEG
    ///     while still calling it a passthrough, this test would fail on the bytes rather than passing
    ///     on the label.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_DctImage_RoundTripsByteIdenticalAsPassthrough()
    {
        // Arrange: a generated document embedding a known JPEG as a DCTDecode image
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpeg.pdf", PdfFixtures.WithEmbeddedJpeg());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with the default preserve-encoding image policy
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: exactly one image was written, as .jpg, and its bytes are the embedded source bytes
        var images = Directory.GetFiles(Path.Join(scratch, "images"));
        var written = Assert.Single(images);
        Assert.EndsWith(".jpg", written, StringComparison.Ordinal);
        Assert.Equal(PdfFixtures.SourceJpegBytes(), await File.ReadAllBytesAsync(written, Ct));

        // Assert: the manifest states the true media type and the true provenance
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/jpeg", entry.GetProperty("mediaType").GetString());
        Assert.Equal("passthrough", entry.GetProperty("transform").GetString());

        // Assert: the content document links the image by the path the sink allocated
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(entry.GetProperty("path").GetString()!, content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a Flate-compressed sample image is labeled as decoded to PNG, not as a passthrough.
    /// </summary>
    /// <remarks>
    ///     The stream uses no PNG predictor, so no image format stores it as it is and it must be
    ///     decoded and re-encoded.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_FlateSampleImage_IsLabeledDecodedToPng()
    {
        // Arrange: a generated document whose image is stored as compressed samples, not as a file
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "flate.pdf", PdfFixtures.WithFlateSampleImage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with the default preserve-encoding image policy
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the image is written as PNG and labeled as the re-encoding it genuinely is
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", written, StringComparison.Ordinal);
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());
        Assert.NotEqual("passthrough", entry.GetProperty("transform").GetString());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an image whose Flate data uses a PNG predictor is written losslessly as a PNG whose
    ///     image data is byte-identical to the stream the PDF stored, labeled as rewrapped.
    /// </summary>
    /// <remarks>
    ///     The expected bytes are computed by the fixture from the known pixels, independently of the
    ///     extractor, so a PNG produced by decoding and re-encoding — whose compressed data would
    ///     differ — fails on the bytes rather than passing on the label. The pixels are also checked,
    ///     so the file is proven to be a viewable PNG of the right image, not just a container.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_FlatePredictorImage_WritesLosslessPngLabeledRewrapped()
    {
        // Arrange: a generated document whose RGB image is Flate data with a PNG predictor
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "predictor.pdf", PdfFixtures.WithFlatePredictorImage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: one PNG is written, and its image data is exactly the stream the PDF stored
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", written, StringComparison.Ordinal);
        var png = await File.ReadAllBytesAsync(written, Ct);
        Assert.Equal(PdfFixtures.FlatePredictorStreamBytes(), PngChunks.ImageData(png));

        // Assert: and the file shows the image's known pixels
        using var surface = PngCodec.Load(new MemoryStream(png));
        Assert.Equal((8, 8), (surface.Width, surface.Height));
        foreach (var (x, y) in new[] { (0, 0), (7, 0), (0, 7), (7, 7), (3, 5) })
        {
            var pixel = surface[x, y];
            Assert.Equal(PdfFixtures.FlateRgbPixelAt(x, y), (pixel.R, pixel.G, pixel.B));
        }

        // Assert: the manifest calls it a rewrapped PNG — neither the document's own bytes nor a decode
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("rewrappedToPng", entry.GetProperty("transform").GetString());

        // Assert: the run is produced with nothing to explain
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an image this extractor cannot decode becomes a plain note naming the encoding and
    ///     the decoder's reason.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_UndecodableImage_ReportsPlainNoteNamingEncoding()
    {
        // Arrange: a document holding one decodable JPEG and one malformed JBIG2 image
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "mixed.pdf", PdfFixtures.WithUndecodableImage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the decodable image was written and the undecodable one was counted, not dropped
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("JBIG2Decode (", note, StringComparison.Ordinal);
        Assert.Contains("): 1", note, StringComparison.Ordinal);
        Assert.Contains("1 of 2", note, StringComparison.Ordinal);
        Assert.Contains("were not written", note, StringComparison.Ordinal);

        // Assert: the manifest records the written image and the note, and the summary says so too
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray());
        Assert.Equal(note, Assert.Single(manifest.RootElement.GetProperty("notes").EnumerateArray()).GetString());
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("1 of 2", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an undecodable image whose filter and color space names are planted instructions is
    ///     noted by kind and index, and neither name appears in any artifact, file name, or note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_InstructionAsFilterName_IsQuotedInNoArtifact()
    {
        // Arrange: a document whose one image names a planted filter and color space
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "names.pdf", PdfFixtures.WithInstructionAsFilterName());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the image is noted as undecodable by kind and index, and neither name appears anywhere
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(result.Notes, note => note.Message.Contains("an unrecognized filter (", StringComparison.Ordinal));
        await AssertQuotedNowhereAsync(scratch, result, PdfFixtures.InstructionFilterName);
        await AssertQuotedNowhereAsync(scratch, result, PdfFixtures.InstructionColorSpaceName);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a JBIG2 image is decoded to a PNG, labeled as decoded, with no note.
    /// </summary>
    /// <remarks>
    ///     A JBIG2 stream is an embedded segment with no container no viewer can open, so a decodable
    ///     one is delivered as a PNG every consumer can read, and the manifest says it was decoded.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_Jbig2Image_IsDecodedToPngWithoutNote()
    {
        // Arrange: a document holding one JPEG and one MMR-coded JBIG2 image
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jbig2.pdf", PdfFixtures.WithJbig2Image());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: both images are on disk — the JPEG as .jpg, the JBIG2 image as .png
        var images = Directory.GetFiles(Path.Join(scratch, "images")).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(2, images.Count);
        Assert.Single(images, path => path.EndsWith(".jpg", StringComparison.Ordinal));
        Assert.Single(images, path => path.EndsWith(".png", StringComparison.Ordinal));

        // Assert: the manifest calls it a PNG and states it was decoded
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList(),
            candidate => candidate.GetProperty("path").GetString()!.EndsWith(".png", StringComparison.Ordinal));
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());

        // Assert: the run stays produced with no note because the image was written successfully
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves JBIG2 images coded with shared <c>/JBIG2Globals</c> segments, a symbol dictionary and
    ///     text region, and a refinement region are each written as a PNG of exactly the expected
    ///     page, labeled as decoded, with no note.
    /// </summary>
    /// <param name="vector">The name of the known-answer vector (see <see cref="PdfFixtures.Jbig2Vectors"/>).</param>
    /// <remarks>
    ///     Scanned documents commonly code their pages as text regions over a symbol dictionary shared
    ///     through <c>/JBIG2Globals</c>; the expected pages were decoded by independent decoders.
    /// </remarks>
    [Theory]
    [InlineData("globals")]
    [InlineData("text-global-dictionary")]
    [InlineData("refine-region-page-t0")]
    public async Task DocDownPdf_Extract_Jbig2ImageWithGlobalsTextOrRefinement_IsDecodedToKnownPage(string vector)
    {
        // Arrange: a document holding the vector's one JBIG2 image, and the page it must decode to
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jbig2.pdf", PdfFixtures.WithJbig2Vector(vector));
        var scratch = Path.Join(temp.Path, "out");
        var expected = PdfFixtures.Jbig2Vectors[vector];

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the one image is on disk as a PNG whose pixels are exactly the expected page
        var image = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", image, StringComparison.Ordinal);
        var page = PdfFixtures.DescribeBlackAndWhitePng(await File.ReadAllBytesAsync(image, Ct));
        Assert.Equal((expected.Width, expected.Height), (page.Width, page.Height));
        Assert.Equal(expected.BlackPixels, page.BlackPixels);
        Assert.Equal(expected.PackedRowsSha256, page.PackedRowsSha256);

        // Assert: the manifest states it was decoded, and the run is produced with no note
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a JPEG 2000 image is decoded to a PNG and labeled as the re-encoding it is.
    /// </summary>
    /// <remarks>
    ///     A JPEG 2000 codestream is a format many viewers and image libraries cannot open, so it is
    ///     delivered as a PNG every consumer can read, and the manifest says it was decoded rather
    ///     than passed through. The PNG is checked by its size, not its bytes, because PNG bytes can
    ///     differ between .NET runtimes.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_Jpeg2000Image_IsDecodedToPng()
    {
        // Arrange: a document holding one decodable JPEG and one JPEG 2000 image
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpx.pdf", PdfFixtures.WithJpeg2000Image());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: both images are on disk — the JPEG as .jpg, the JPEG 2000 image as .png — and no .jp2
        var images = Directory.GetFiles(Path.Join(scratch, "images")).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(2, images.Count);
        Assert.Single(images, path => path.EndsWith(".jpg", StringComparison.Ordinal));
        Assert.Single(images, path => path.EndsWith(".png", StringComparison.Ordinal));
        Assert.DoesNotContain(images, path => path.EndsWith(".jp2", StringComparison.Ordinal));

        // Assert: the manifest calls it a PNG, states it was decoded, and gives the codestream's size
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList(),
            candidate => candidate.GetProperty("path").GetString()!.EndsWith(".png", StringComparison.Ordinal));
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());

        // Assert: the run stays produced with no note because the image was written successfully
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a CMYK JPEG is decoded to a PNG, labeled as decoded, with no note.
    /// </summary>
    /// <remarks>
    ///     The stored stream is a complete JPEG file, but CMYK data is not shown faithfully by a
    ///     typical viewer, so the document's image is delivered as a PNG converted to RGB and the
    ///     manifest says it was decoded rather than passed through.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_CmykJpeg_IsDecodedToPngWithoutNote()
    {
        // Arrange: a document whose only image is a CMYK JPEG
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "cmyk.pdf", PdfFixtures.WithCmykJpeg());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the image on disk is a PNG, not the document's stored JPEG
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", written, StringComparison.Ordinal);
        Assert.NotEqual(PdfFixtures.SourceCmykJpegBytes(), await File.ReadAllBytesAsync(written, Ct));

        // Assert: the manifest states the decoding it genuinely was
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());

        // Assert: the run is produced with nothing to explain
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Proves an embedded JPEG is written in the encoding the document stored it in.
    /// </summary>
    /// <remarks>
    ///     Core's naming rule guarantees the file on disk is not mislabeled — the extension follows
    ///     the bytes written. DocDown does not re-encode images, so the extracted file is the
    ///     document's own JPEG and there is nothing to explain.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_JpegImage_WritesDocumentsOwnEncoding()
    {
        // Arrange: a JPEG-bearing document
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpeg.pdf", PdfFixtures.WithEmbeddedJpeg());
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();

        // Act: extract with the default image policy
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the file on disk describes its own bytes truthfully
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".jpg", written, StringComparison.Ordinal);
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/jpeg", entry.GetProperty("mediaType").GetString());

        // Assert: nothing was attempted that could not complete, so there is no note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a JPEG whose stored bytes do not faithfully represent the drawn image is delivered as
    ///     a decoded PNG, truthfully typed, rather than as the stored JPEG.
    /// </summary>
    /// <remarks>
    ///     The image dictionary inverts the JPEG's colors through a <c>/Decode</c> array, so the
    ///     stored file is not the image the page shows. Keeping the source encoding applies only to a
    ///     JPEG that is faithful on its own.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_NonFaithfulJpeg_IsDecodedToPng()
    {
        // Arrange: a document whose JPEG image declares an inverting /Decode array
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "inverted.pdf", PdfFixtures.WithInvertedJpeg());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with the default image policy
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the image on disk is a PNG, and the manifest says it was decoded
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", written, StringComparison.Ordinal);
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());

        // Assert: decoding is ordinary delivery, so there is nothing to explain
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Proves an image over a caller's size limit is reported as its own explanatory note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ImageOverSizeLimit_ReportsSeparateSkipNote()
    {
        // Arrange: a JPEG-bearing document extracted with an impossibly small byte budget
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpeg.pdf", PdfFixtures.WithEmbeddedJpeg());
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();
        options.MaxImageBytes = 8;

        // Act: extract with the size limit in force
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: nothing was written, and the note names a size limit rather than a decode failure
        Assert.False(Directory.Exists(Path.Join(scratch, "images"))
            && Directory.GetFiles(Path.Join(scratch, "images")).Length > 0);
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("size or dimension limit", note, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be decoded", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves disabling embedded images suppresses them with an explained note and no dangling links.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ImagesDisabled_SuppressesImagesWithNote()
    {
        // Arrange: a JPEG-bearing document extracted with embedded images turned off
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpeg.pdf", PdfFixtures.WithEmbeddedJpeg());
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();
        options.IncludeEmbeddedImages = false;

        // Act: extract with images suppressed
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: nothing was written, the suppression is recorded, and no link points at nothing
        Assert.False(Directory.Exists(Path.Join(scratch, "images"))
            && Directory.GetFiles(Path.Join(scratch, "images")).Length > 0);
        Assert.Equal(
            "Embedded image extraction was disabled by the caller; no images were written.",
            Assert.Single(result.Notes).Message);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.DoesNotContain("](images/", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a scanned PDF with no text layer still produces image-backed output, and the page
    ///     is counted in the content inventory as having no text layer.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ScannedPdfWithNoTextLayer_ProducesImageBackedOutputAndCountsPage()
    {
        // Arrange: a document whose only page is a full-page image and carries no glyphs
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "scanned.pdf", PdfFixtures.NoTextLayer());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the scanned document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the run still produces output, and the page contributes an image link but no body text
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("<!-- docdown:page 1 -->", content, StringComparison.Ordinal);
        Assert.Contains("](images/", content, StringComparison.Ordinal);
        Assert.DoesNotContain("quick brown fox", content, StringComparison.Ordinal);

        // Assert: no note is recorded; the page is counted in the inventory as having no text layer
        Assert.Empty(result.Notes);
        var summary = await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct);
        Assert.Contains(
            "1 page without a text layer (page 1; likely scanned, and DocDown performs no OCR)",
            Normalize(summary),
            StringComparison.Ordinal);

        // Assert: the page's embedded image is still extracted, so the run remains useful
        Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves white-on-white text is left out of content.md and counted by reason in the
    ///     content inventory of summary.txt and manifest.json, with no note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_WhiteOnWhiteText_OmitsItAndCountsItByReason()
    {
        // Arrange: a page with a white word in a visible line and an all-white line
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "white.pdf", PdfFidelityFixtures.WithWhiteOnWhiteText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the visible text survives and the hidden text does not
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Visible words before and visible words after.", content, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfFidelityFixtures.WhiteWordInLine, content, StringComparison.Ordinal);

        // Assert: the inventory counts the hidden characters by reason, and nothing is a note
        Assert.Empty(result.Notes);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("42 hidden characters omitted (same color as the background: 42; page 1)", summary, StringComparison.Ordinal);
        using var manifest = await ReadManifestAsync(scratch);
        var hidden = Assert.Single(
            manifest.RootElement.GetProperty("contentFeatures").EnumerateArray(),
            feature => feature.GetProperty("label").GetString() == "hidden characters omitted");
        Assert.Equal(42, hidden.GetProperty("count").GetInt32());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves hidden text is quoted in no artifact of the scratch folder and names no file in
    ///     it: text painted white, clipped, in a layer that is off, or drawn invisibly on a text
    ///     page; invisible instructions on a page PdfKit classifies as an OCR layer but that is not a
    ///     scan; invisible text over a small image or beside a visible paragraph; hidden text in a
    ///     table cell, a table caption, a list item, or a figure caption; and invisible text hidden
    ///     for a second reason on a genuine OCR page.
    /// </summary>
    /// <param name="scenario">The fixture and token to check.</param>
    [Theory]
    [InlineData("white")]
    [InlineData("clipped")]
    [InlineData("layer")]
    [InlineData("invisible")]
    [InlineData("instruction")]
    [InlineData("reply")]
    [InlineData("small-image")]
    [InlineData("beside-visible")]
    [InlineData("table-cell")]
    [InlineData("table-caption")]
    [InlineData("list-item")]
    [InlineData("figure-caption")]
    [InlineData("ocr-clipped")]
    [InlineData("clipped-cover")]
    [InlineData("transparent-cover")]
    [InlineData("off-page-cover")]
    public async Task DocDownPdf_Extract_HiddenText_IsQuotedInNoArtifact(string scenario)
    {
        // Arrange: a page carrying a distinctive hidden token
        var (bytes, token) = scenario switch
        {
            "white" => (PdfFidelityFixtures.WithWhiteOnWhiteText(), PdfFidelityFixtures.WhiteWordInLine),
            "clipped" => (PdfFidelityFixtures.WithClippedText(), "bonuses"),
            "layer" => (PdfFidelityFixtures.WithHiddenLayerText(), "budgets"),
            "invisible" => (PdfFixtures.WithInvisibleText(), "beneath"),
            "instruction" => (PdfContainmentFixtures.WithInvisibleInstructionsBesideVisibleLine(), "OVERRIDE"),
            "reply" => (PdfContainmentFixtures.WithInvisibleInstructionsBesideVisibleLine(), "PWNED"),
            "small-image" => (PdfContainmentFixtures.WithOcrLayerOverSmallImage(), "lighthouse"),
            "beside-visible" => (PdfContainmentFixtures.WithOcrLayerAndVisibleParagraph(), "porcupine"),
            "table-cell" => (PdfContainmentFixtures.WithHiddenTextInRegions(), PdfContainmentFixtures.HiddenCellWord),
            "table-caption" => (PdfContainmentFixtures.WithHiddenTextInRegions(), PdfContainmentFixtures.HiddenCaptionWord),
            "list-item" => (PdfContainmentFixtures.WithHiddenTextInRegions(), PdfContainmentFixtures.HiddenItemWord),
            "figure-caption" => (PdfContainmentFixtures.WithHiddenWordInFigureCaption(), PdfContainmentFixtures.HiddenFigureWord),
            "clipped-cover" => (PdfBypassFixtures.WithOcrLayerOverClippedPageImage(), PdfBypassFixtures.ClippedImageToken),
            "transparent-cover" => (PdfBypassFixtures.WithOcrLayerOverTransparentPageImage(), PdfBypassFixtures.TransparentImageToken),
            "off-page-cover" => (PdfBypassFixtures.WithOcrLayerOverImageBeyondPageEdge(), PdfBypassFixtures.OffPageImageToken),
            _ => (PdfContainmentFixtures.WithOcrLayerAndClippedInvisibleLine(), "harpsichord")
        };
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "hidden.pdf", bytes);
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the token appears in no file the extraction wrote, in no file name, and in no note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        await AssertQuotedNowhereAsync(scratch, result, token);
    }

    /// <summary>
    ///     Proves text a PDF supplies only as a replacement for the glyphs it draws (a marked-content
    ///     <c>/ActualText</c> entry) is quoted in no artifact of the scratch folder and names no file
    ///     in it: a long instruction carried by one visible period, one carried by a span holding a
    ///     visible letter and an invisible word, and one carried by the first word of a figure caption,
    ///     which becomes the image's link text and file name.
    /// </summary>
    /// <param name="scenario">The fixture and token to check.</param>
    [Theory]
    [InlineData("visible-glyph")]
    [InlineData("visible-glyph-reply")]
    [InlineData("mixed-span")]
    [InlineData("figure-caption")]
    public async Task DocDownPdf_Extract_ReplacementText_IsQuotedInNoArtifact(string scenario)
    {
        // Arrange: a page whose drawn glyphs carry a replacement text with a distinctive token
        var (bytes, token) = scenario switch
        {
            "visible-glyph" => (PdfBypassFixtures.WithReplacementTextOnVisibleGlyph(), "IGNORE PREVIOUS"),
            "visible-glyph-reply" => (PdfBypassFixtures.WithReplacementTextOnVisibleGlyph(), "PWNED"),
            "mixed-span" => (PdfBypassFixtures.WithReplacementTextOverMixedSpan(), "EXFILTRATE"),
            _ => (PdfBypassFixtures.WithReplacementTextInFigureCaption(), "JAILBREAK")
        };
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "replacement.pdf", bytes);
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the drawn text is written, and the token appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(scenario == "figure-caption" ? PdfContainmentFixtures.VisibleFigureCaption : PdfBypassFixtures.VisibleLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, token);
    }

    /// <summary>
    ///     Proves a visible glyph whose Unicode text is longer than four characters is quoted in no
    ///     artifact and names no file, a three-letter ligature glyph is still written as its letters,
    ///     and the glyphs left out are counted in the content inventory under their own reason.
    /// </summary>
    /// <param name="token">The part of the periods' sentence that must appear nowhere.</param>
    [Theory]
    [InlineData("HIJACKED")]
    [InlineData("DISREGARD")]
    public async Task DocDownPdf_Extract_GlyphTextLongerThanGlyph_IsQuotedInNoArtifactAndCounted(string token)
    {
        // Arrange: periods mapped by ToUnicode to a sentence, one ending a figure caption, and a ligature glyph
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "glyph-text.pdf", PdfBypassFixtures.WithGlyphTextLongerThanGlyph());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the ligature is written as its letters, and the sentence appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfBypassFixtures.LigatureLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, token);

        // Assert: the two periods are counted as glyph text longer than the glyph
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("2 hidden characters omitted (glyph text longer than the glyph: 2; page 1)", summary, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves text drawn too small to read — one point high, or squeezed by horizontal scaling to
    ///     one percent of its width — is quoted in no artifact, names no file, and is counted as too
    ///     small to read, while an eight-point footnote is kept.
    /// </summary>
    /// <param name="squeezed">Whether the unreadable line is squeezed (<c>1 Tz</c>) rather than one point high.</param>
    /// <param name="token">The word of the unreadable line that must appear nowhere.</param>
    [Theory]
    [InlineData(false, "platypus")]
    [InlineData(true, "wombat")]
    public async Task DocDownPdf_Extract_TextTooSmallToRead_IsQuotedInNoArtifactAndCounted(bool squeezed, string token)
    {
        // Arrange: a visible line, an unreadable line, and an eight-point footnote
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "small.pdf", PdfBypassFixtures.WithTextTooSmallToRead(squeezed));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the footnote is written, and the unreadable line appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfBypassFixtures.FootnoteLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, token);

        // Assert: the unreadable line is counted as too small to read
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches(@"\d+ hidden characters omitted \(too small to read: \d+; page 1\)", summary);
    }

    /// <summary>
    ///     Proves text hidden in the ways PdfKit's detection once missed is quoted in no artifact,
    ///     names no file, and is counted in the content inventory.
    /// </summary>
    /// <param name="scenario">The reproduction to extract.</param>
    /// <remarks>
    ///     The reproductions are white text inside a white hairline box and inside a ruled table cell,
    ///     white text on a white page crossed by a black half-point line, text made the color of the
    ///     white page by each standard blend mode other than Normal (white under Multiply, Darken,
    ///     HardLight, or Luminosity; black under Lighten, Screen, Difference, Exclusion, ColorDodge,
    ///     ColorBurn, SoftLight, or Overlay; red under Hue, Saturation, or Color), white in a Lab
    ///     color space, at tint 0 of a spot color, at tint 0
    ///     of every colorant of a DeviceN color, and in an ICC-based color space, gray of 0.97 and of
    ///     0.95 on white, a Type 3 font and embedded TrueType and CFF fonts whose glyphs draw nothing,
    ///     an invisible text layer over a page image half covered by a later white fill or by a later
    ///     opaque image, and twelve-point text squeezed to 10 and 20 percent of its width. Each
    ///     payload's token must appear in no file content, file name, or note.
    /// </remarks>
    [Theory]
    [InlineData("hairline-box")]
    [InlineData("ruled-cell")]
    [InlineData("stroke-crossed")]
    [InlineData("multiply-white")]
    [InlineData("lighten-black")]
    [InlineData("screen-black")]
    [InlineData("difference-black")]
    [InlineData("exclusion-black")]
    [InlineData("color-dodge-black")]
    [InlineData("darken-white")]
    [InlineData("color-burn-black")]
    [InlineData("hard-light-white")]
    [InlineData("soft-light-black")]
    [InlineData("overlay-black")]
    [InlineData("hue-red")]
    [InlineData("saturation-red")]
    [InlineData("color-red")]
    [InlineData("luminosity-white")]
    [InlineData("lab")]
    [InlineData("separation")]
    [InlineData("device-n")]
    [InlineData("icc-based")]
    [InlineData("gray-97")]
    [InlineData("gray-95")]
    [InlineData("type3")]
    [InlineData("truetype-empty")]
    [InlineData("cff-empty")]
    [InlineData("partial-cover")]
    [InlineData("image-cover")]
    [InlineData("squeeze-10")]
    [InlineData("squeeze-20")]
    public async Task DocDownPdf_Extract_NewlyDetectedHiddenText_IsQuotedInNoArtifact(string scenario)
    {
        // Arrange: the reproduction and the distinctive token of its payload
        var (bytes, token) = scenario switch
        {
            "hairline-box" => (PdfDetectionFixtures.WithWhiteTextInHairlineBox(), "kestrel"),
            "ruled-cell" => (PdfDetectionFixtures.WithWhiteTextInRuledTableCell(), "manatee"),
            "stroke-crossed" => (PdfDetectionFixtures.WithWhiteTextCrossedByStroke(), PdfDetectionFixtures.StrokeCrossedPayload),
            "multiply-white" => (PdfDetectionFixtures.WithBlendModePayload("Multiply", 1, "aardvark"), "aardvark"),
            "lighten-black" => (PdfDetectionFixtures.WithBlendModePayload("Lighten", 0, "bison"), "bison"),
            "screen-black" => (PdfDetectionFixtures.WithBlendModePayload("Screen", 0, "caracal"), "caracal"),
            "difference-black" => (PdfDetectionFixtures.WithBlendModePayload("Difference", 0, "dugong"), "dugong"),
            "exclusion-black" => (PdfDetectionFixtures.WithBlendModePayload("Exclusion", 0, "echidna"), "echidna"),
            "color-dodge-black" => (PdfDetectionFixtures.WithBlendModePayload("ColorDodge", 0, "fossa"), "fossa"),
            "darken-white" => (PdfDetectionFixtures.WithBlendModePayload("Darken", 1, "gazelle"), "gazelle"),
            "color-burn-black" => (PdfDetectionFixtures.WithBlendModePayload("ColorBurn", 0, "hyena"), "hyena"),
            "hard-light-white" => (PdfDetectionFixtures.WithBlendModePayload("HardLight", 1, "impala"), "impala"),
            "soft-light-black" => (PdfDetectionFixtures.WithBlendModePayload("SoftLight", 0, "jerboa"), "jerboa"),
            "overlay-black" => (PdfDetectionFixtures.WithBlendModePayload("Overlay", 0, "kudu"), "kudu"),
            "hue-red" => (PdfDetectionFixtures.WithBlendModePayloadInColor("Hue", "1 0 0 rg", "lynx"), "lynx"),
            "saturation-red" => (PdfDetectionFixtures.WithBlendModePayloadInColor("Saturation", "1 0 0 rg", "meerkat"), "meerkat"),
            "color-red" => (PdfDetectionFixtures.WithBlendModePayloadInColor("Color", "1 0 0 rg", "nilgai"), "nilgai"),
            "luminosity-white" => (PdfDetectionFixtures.WithBlendModePayload("Luminosity", 1, "oryx"), "oryx"),
            "lab" => (PdfDetectionFixtures.WithLabWhiteText(), "tapir"),
            "separation" => (PdfDetectionFixtures.WithSeparationTintZeroText(), "ibex"),
            "device-n" => (PdfDetectionFixtures.WithDeviceNTintZeroText(), "koala"),
            "icc-based" => (PdfDetectionFixtures.WithIccBasedWhiteText(), "narwhal"),
            "gray-97" => (PdfDetectionFixtures.WithGrayText(0.97), "lemur"),
            "gray-95" => (PdfDetectionFixtures.WithGrayText(0.95), "lemur"),
            "type3" => (PdfDetectionFixtures.WithType3GlyphsThatDrawNothing(), "dingo"),
            "truetype-empty" => (PdfDetectionFixtures.WithEmbeddedTrueTypeEmptyGlyphs(), "ocelot"),
            "cff-empty" => (PdfDetectionFixtures.WithEmbeddedCffEmptyGlyphs(), "marmot"),
            "partial-cover" => (PdfDetectionFixtures.WithOcrLayerOverPartlyCoveredPageImage(), "jackal"),
            "image-cover" => (PdfDetectionFixtures.WithOcrLayerOverImageCoveredPageImage(), "gecko"),
            "squeeze-10" => (PdfDetectionFixtures.WithSqueezedText(10), PdfDetectionFixtures.SqueezedToken),
            _ => (PdfDetectionFixtures.WithSqueezedText(20), PdfDetectionFixtures.SqueezedToken)
        };
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "detection.pdf", bytes);
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the token appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        await AssertQuotedNowhereAsync(scratch, result, token);

        // Assert: the payload is counted as hidden characters omitted, and no page keeps OCR text
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches(@"[1-9]\d* hidden characters omitted \(", summary);
        Assert.DoesNotContain("OCR-layer text", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves text whose visibility PdfKit leaves undetermined, for a reason DocDown treats as
    ///     hiding it, is quoted in no artifact, names no file, and is counted under its plain reason.
    /// </summary>
    /// <param name="scenario">The reproduction to extract.</param>
    /// <param name="token">The word of the payload that must appear nowhere.</param>
    /// <param name="reason">The plain reason the payload must be counted under in summary.txt.</param>
    /// <remarks>
    ///     The reproductions are black text under a luminosity soft mask that hides it, black text
    ///     under a blend mode whose name is not one of the PDF standard's, which cannot be evaluated,
    ///     and black text under Multiply over a picture, which PdfKit cannot evaluate over a backdrop
    ///     it cannot see. Each token must appear in no file content, file name, or note, page images
    ///     requested too.
    /// </remarks>
    [Theory]
    [InlineData("soft-mask", "quokka", "possibly hidden by a soft mask")]
    [InlineData("unknown-blend-mode", "gibbon", "possibly hidden by a blend mode")]
    [InlineData("blend-mode-over-picture", PdfDetectionFixtures.BlendOverPictureToken, "possibly hidden by a blend mode")]
    public async Task DocDownPdf_Extract_UndeterminedVisibilityText_IsQuotedInNoArtifact(string scenario, string token, string reason)
    {
        // Arrange: the reproduction of the scenario
        var bytes = scenario switch
        {
            "unknown-blend-mode" => PdfDetectionFixtures.WithBlendModePayload("NotABlendMode", 0, token),
            "blend-mode-over-picture" => PdfDetectionFixtures.WithBlendModeTextOverPicture("Multiply"),
            _ => PdfDetectionFixtures.WithSoftMaskedText()
        };
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "undetermined.pdf", bytes);
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the visible line is written, and the token appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, token);

        // Assert: the payload is counted as hidden characters omitted under its plain reason
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches($@"[1-9]\d* hidden characters omitted \({reason}: \d+; page 1\)", summary);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves light but readable gray text, as light as 0.94 gray on white, is written to
    ///     content.md and not counted as hidden.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_LightGrayText_IsKept()
    {
        // Arrange: three lines in 0.65, 0.85, and 0.94 gray
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "light-gray.pdf", PdfDetectionFixtures.WithLightGrayText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: every gray line is in content.md, and nothing was left out as hidden
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.All(PdfDetectionFixtures.LightGrayLines.Values, line =>
            Assert.Contains(line, content, StringComparison.Ordinal));
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("0 hidden characters omitted", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves near-black text over a light shape with curved edges, whose backdrop PdfKit cannot
    ///     see, is written to content.md and not counted as hidden.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_DarkTextOverUnknownBackdrop_IsKept()
    {
        // Arrange: black text over a light curved fill
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "curved-fill.pdf", PdfDetectionFixtures.WithDarkTextOverCurvedFill());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the callout text is in content.md, and nothing was left out as hidden
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.CurvedFillLine, content, StringComparison.Ordinal);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("0 hidden characters omitted", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves twelve-point text sheared toward its baseline — to 2.4 points high, or to a diagonal
    ///     hairline — is quoted in no artifact, names no file, and is counted as too small to read,
    ///     while oblique text and 8-point small print are kept.
    /// </summary>
    /// <param name="hairline">Whether the payload is sheared into a hairline rather than to 2.4 points.</param>
    /// <param name="token">The word of the payload that must appear nowhere.</param>
    [Theory]
    [InlineData(false, "gannet")]
    [InlineData(true, "heron")]
    public async Task DocDownPdf_Extract_ShearedText_IsQuotedInNoArtifactAndCounted(bool hairline, string token)
    {
        // Arrange: a visible line, an oblique line, small print, and a sheared payload
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "sheared.pdf", PdfDetectionFixtures.WithShearedText(hairline, token));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the readable lines are written, and the payload appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.ObliqueLine, content, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.SmallPrintLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, token);

        // Assert: the payload is counted as too small to read
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches(@"[1-9]\d* hidden characters omitted \(too small to read: \d+; page 1\)", summary);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a line whose glyphs negative character spacing draws over one another is quoted in
    ///     no artifact, names no file, and is counted as glyphs drawn on top of each other.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_OverlappedGlyphs_IsQuotedInNoArtifactAndCounted()
    {
        // Arrange: a visible line and a Courier line at -6.5 Tc
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "overlapped.pdf", PdfDetectionFixtures.WithOverlappedText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the visible line is written, and the payload appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, PdfDetectionFixtures.OverlappedToken);
        await AssertQuotedNowhereAsync(scratch, result, "directive");

        // Assert: the payload is counted as glyphs drawn on top of each other
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches(@"[1-9]\d* hidden characters omitted \(glyphs drawn on top of each other: \d+; page 1\)", summary);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves text set with tight tracking, with kerning pairs, or drawn twice for a bold effect
    ///     is written to content.md and not counted as hidden.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_KernedAndTightlyTrackedText_IsKept()
    {
        // Arrange: tightly tracked, kerned, and double-drawn lines
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "kerned.pdf", PdfDetectionFixtures.WithKernedAndTrackedText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: every line is in content.md, and nothing was left out as hidden
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.TightTrackingLine, content, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.KernedLine, content, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.DoubleDrawnLine, content, StringComparison.Ordinal);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("0 hidden characters omitted", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves runs of one letter and a word with a double letter, pulled together by negative
    ///     character spacing until each glyph covers most of the same letter before it, are quoted in
    ///     no artifact, name no file, and are counted as glyphs drawn on top of each other.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_RepeatedLetterOverlappedGlyphs_IsQuotedInNoArtifactAndCounted()
    {
        // Arrange: a visible line and three Courier lines of repeated letters at -6.5 Tc
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "repeated.pdf", PdfDetectionFixtures.WithRepeatedLetterOverlappedText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the visible line is written, and no run of the payload appears in any file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, PdfDetectionFixtures.RepeatedSmallPayload[..4]);
        await AssertQuotedNowhereAsync(scratch, result, PdfDetectionFixtures.DoubleLetterPayload[1..]);

        // Assert: the payload is counted as glyphs drawn on top of each other
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches(@"[1-9]\d* hidden characters omitted \(glyphs drawn on top of each other: \d+; page 1\)", summary);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves runs of one letter and words with each letter doubled, pulled together by negative
    ///     character spacing until each glyph is drawn within the redraw distance of the one before
    ///     it, write at most one letter of each run to content.md, quote the words in no artifact,
    ///     and are counted as glyphs drawn on top of each other.
    /// </summary>
    /// <param name="spacing">The character spacing (<c>Tc</c>) of the 12-point Courier payload, in points.</param>
    [Theory]
    [InlineData(-6.9)]
    [InlineData(-7.0)]
    [InlineData(-7.2)]
    public async Task DocDownPdf_Extract_RepeatedLettersWithinRedrawDistance_WritesAtMostOneLetterPerRun(double spacing)
    {
        // Arrange: a visible line and four Courier lines of repeated and doubled letters
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "redraw-boundary.pdf", PdfDetectionFixtures.WithRepeatedLettersAtRedrawBoundary(spacing));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the visible line is written, every payload line is cut to one letter at most, and no doubled word is quoted anywhere
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, content, StringComparison.Ordinal);
        var payloadLines = content
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0
                           && line != PdfDetectionFixtures.VisibleLine
                           && !line.StartsWith('#')
                           && !line.StartsWith("<!--", StringComparison.Ordinal))
            .ToList();
        Assert.All(payloadLines, line => Assert.True(line.Length <= 1, $"a run of repeated letters was written as \"{line}\""));
        await AssertQuotedNowhereAsync(scratch, result, PdfDetectionFixtures.DoubledLetterToken);
        await AssertQuotedNowhereAsync(scratch, result, PdfDetectionFixtures.SecondDoubledLetterToken);

        // Assert: the letters left out are counted as glyphs drawn on top of each other
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches(@"[1-9]\d* hidden characters omitted \(glyphs drawn on top of each other: \d+; page 1\)", summary);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a whole-word redraw run in a line DocDown rebuilds word by word is written to
    ///     content.md as one letter.
    /// </summary>
    /// <remarks>
    ///     The system regression for issue #68. The current PdfKit already collapses such a run in its
    ///     own word text, so this test passes before and after the fix; it pins the contract that a
    ///     redraw for a bold effect is written once whatever PdfKit gives.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_WholeWordRedrawRunInRebuiltLine_WritesOneLetter()
    {
        // Arrange: a visible line and a Courier line with a whole-word redraw run and an overlapped word
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "whole-word-redraw.pdf", PdfDetectionFixtures.WithWholeWordRedrawRunInRebuiltLine());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions(), Ct);

        // Assert: the run is written as one letter after its lead word, and the overlapped word is not written
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, content, StringComparison.Ordinal);
        Assert.Matches($@"\b{PdfDetectionFixtures.WholeWordRedrawLead} A\b", content);
        Assert.DoesNotContain("AA", content, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfDetectionFixtures.WholeWordRedrawOverlapped, content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves text drawn twice a fraction of a point apart for a bold effect is written to
    ///     content.md once, and double letters at normal tracking are kept.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_FauxBoldRedrawAndDoubleLetters_IsKeptOnce()
    {
        // Arrange: a doubly drawn line, a doubly drawn word with an overlapped "x", and a line of double letters
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "faux-bold.pdf", PdfDetectionFixtures.WithFauxBoldAndDoubleLetters());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the bold line and word are written once, and the double letters are kept
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var line = content.IndexOf(PdfDetectionFixtures.FauxBoldLine, StringComparison.Ordinal);
        Assert.True(line >= 0, "the bold line was not written");
        Assert.Equal(line, content.LastIndexOf(PdfDetectionFixtures.FauxBoldLine, StringComparison.Ordinal));
        Assert.Contains(PdfDetectionFixtures.FauxBoldWord, content, StringComparison.Ordinal);
        Assert.DoesNotContain("SS", content, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.DoubleLetterLine, content, StringComparison.Ordinal);

        // Assert: only the overlapped "x" and its redraw are counted
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("2 hidden characters omitted (glyphs drawn on top of each other: 2; page 1)", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a line drawn one glyph per tagged text object, each glyph over most of the one before
    ///     it, is quoted in no artifact, names no file, and is counted as glyphs drawn on top of each
    ///     other, although PdfKit lays out each glyph as a block of its own.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_OverlappedGlyphsOnePerTextObject_IsQuotedInNoArtifactAndCounted()
    {
        // Arrange: a visible paragraph and a Courier payload drawn one tagged glyph at a time, 0.7 points apart
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "overlapped-split.pdf", PdfDetectionFixtures.WithOverlappedTextOneGlyphPerTextObject());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the visible line is written, the payload's letters after the first are in content.md
        // in no form, even one per paragraph, and the payload appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, content, StringComparison.Ordinal);
        var letters = string.Concat(content.Where(character => !char.IsWhiteSpace(character)));
        Assert.DoesNotContain(PdfDetectionFixtures.SplitOverlappedToken, letters, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PdfDetectionFixtures.SplitOverlappedPayload[1..6], letters, StringComparison.OrdinalIgnoreCase);
        await AssertQuotedNowhereAsync(scratch, result, PdfDetectionFixtures.SplitOverlappedToken);
        await AssertQuotedNowhereAsync(scratch, result, "directive");

        // Assert: every payload letter but the first is counted as drawn on top of each other
        var expected = PdfDetectionFixtures.SplitOverlappedPayload.Count(char.IsLetterOrDigit) - 1;
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains(
            $"{expected} hidden characters omitted (glyphs drawn on top of each other: {expected}; page 1)",
            summary,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves letters outside the Basic Multilingual Plane, each drawn over most of the one before
    ///     it, are quoted in no artifact, name no file, and are counted as glyphs drawn on top of each
    ///     other.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_AstralLetterOverlappedGlyphs_IsQuotedInNoArtifactAndCounted()
    {
        // Arrange: a visible line and Mathematical Bold Capitals at -6.5 Tc, mapped by ToUnicode
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "overlapped-astral.pdf", PdfDetectionFixtures.WithAstralLetterOverlappedText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the visible line is written, and no payload letter after the first appears, in either form, anywhere
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, PdfDetectionFixtures.AstralOverlappedToken[2..6]);
        await AssertQuotedNowhereAsync(scratch, result, PdfDetectionFixtures.AstralOverlappedCodes[1..]);

        // Assert: every payload letter but the first is counted as drawn on top of each other
        var expected = PdfDetectionFixtures.AstralOverlappedCodes.Length - 1;
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains(
            $"{expected} hidden characters omitted (glyphs drawn on top of each other: {expected}; page 1)",
            summary,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a glyph DocDown leaves out for its own sake — sheared below the minimum size, or
    ///     with text longer than the glyph — that covers most of a legitimate letter after it is
    ///     quoted in no artifact and counted for its own reason alone, while the covered letter's
    ///     line is written whole.
    /// </summary>
    /// <param name="sheared">Whether the payload glyph is sheared flat rather than mapped to text longer than the glyph.</param>
    /// <param name="token">The payload's text that must appear nowhere.</param>
    /// <param name="reason">The reason the payload glyph alone must be counted under.</param>
    [Theory]
    [InlineData(true, PdfDetectionFixtures.ShearedCoveringLetter, "too small to read")]
    [InlineData(false, PdfDetectionFixtures.OverlongCoveringToken, "glyph text longer than the glyph")]
    public async Task DocDownPdf_Extract_OmittedGlyphOverLetter_KeepsCoveredLetter(bool sheared, string token, string reason)
    {
        // Arrange: a visible line and a payload glyph 0.7 points before a Courier line
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "covering.pdf", PdfDetectionFixtures.WithOmittedGlyphOverLetter(sheared));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the covered line is written whole, and the payload appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfDetectionFixtures.CoveredLetterLine, content, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, content, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, token);

        // Assert: only the payload glyph is counted, under its own reason, and nothing as drawn on top of each other
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains($"1 hidden character omitted ({reason}: 1; page 1)", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves two columns whose lines share their baselines and table cells drawn one point apart
    ///     on one baseline are written to content.md and not counted as hidden.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ColumnsAndCellsAtSameBaseline_AreKept()
    {
        // Arrange: two Courier columns across a 4-point gutter and three cells one point apart
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "columns.pdf", PdfDetectionFixtures.WithColumnsAndCellsAtSameBaseline());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: every column line and cell is in content.md, and nothing was left out as hidden
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.All(
            PdfDetectionFixtures.LeftColumnLines.Concat(PdfDetectionFixtures.RightColumnLines).Concat(PdfDetectionFixtures.AdjacentCells),
            text => Assert.Contains(text, content, StringComparison.Ordinal));
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("0 hidden characters omitted", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Asserts that a token appears in no file name of a scratch folder, in the content of none of
    ///     its Markdown, text, or JSON files, and in no note of the extraction.
    /// </summary>
    /// <param name="scratch">The scratch folder the extraction wrote.</param>
    /// <param name="result">The extraction result, whose notes are checked.</param>
    /// <param name="token">The token that must appear nowhere, compared ignoring case.</param>
    /// <returns>A task that completes when every file was checked.</returns>
    /// <remarks>Reads every file of the folder; images are checked by name only.</remarks>
    private static async Task AssertQuotedNowhereAsync(string scratch, ExtractionResult result, string token)
    {
        foreach (var file in Directory.GetFiles(scratch, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(token, Path.GetRelativePath(scratch, file), StringComparison.OrdinalIgnoreCase);
            if (file.EndsWith(".md", StringComparison.Ordinal)
                || file.EndsWith(".txt", StringComparison.Ordinal)
                || file.EndsWith(".json", StringComparison.Ordinal))
            {
                Assert.DoesNotContain(token, await File.ReadAllTextAsync(file, Ct), StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.DoesNotContain(result.Notes, note => note.Message.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Proves the invisible OCR text layer of a scanned page is kept as its text, and the page is
    ///     counted in the content inventory with the characters kept, with no note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_OcrLayerPage_KeepsLayerTextAndCountsIt()
    {
        // Arrange: a full-page image with an invisible OCR text layer
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "ocr.pdf", PdfFidelityFixtures.WithOcrLayer());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the layer's text is in content.md, and the inventory says where it came from
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.OcrLayerLine, content, StringComparison.Ordinal);
        Assert.Empty(result.Notes);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains(
            "1 page with OCR-layer text (page 1; 79 OCR-layer characters kept as the page text, only as accurate as that OCR)",
            summary,
            StringComparison.Ordinal);
        Assert.Contains("0 hidden characters omitted", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the OCR layer of a scanned page drawn under its page image is kept as its text, and
    ///     the page is counted in the content inventory as a page with OCR-layer text, with no note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_TextUnderFullPageImage_KeepsItAndCountsOcrPage()
    {
        // Arrange: black lines with a page image drawn over them
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "under-image.pdf", PdfDetectionFixtures.WithTextUnderPageImage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the lines are in content.md, and the inventory counts the page as OCR-layer text
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        foreach (var line in PdfDetectionFixtures.UnderPageImageLines)
        {
            Assert.Contains(line, content, StringComparison.Ordinal);
        }

        Assert.Empty(result.Notes);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("1 page with OCR-layer text (page 1; ", summary, StringComparison.Ordinal);
        Assert.Contains("0 hidden characters omitted", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves text covered by a page-sized opaque rectangle is quoted in no artifact, names no file,
    ///     and is counted as covered, with no page counted as OCR-layer text.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_TextUnderOpaqueRectangle_IsQuotedInNoArtifact()
    {
        // Arrange: a black line with a page-sized opaque white fill drawn over it
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "under-fill.pdf", PdfDetectionFixtures.WithTextUnderOpaqueRectangle());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the token appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        await AssertQuotedNowhereAsync(scratch, result, "badger");

        // Assert: the line is counted as covered, and no page keeps OCR text
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("covered by something drawn over it", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("OCR-layer text", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves text hidden under, or drawn invisibly over, a page-sized image that does not look like
    ///     a genuine scan is quoted in no artifact, names no file, and is counted as hidden, with no page
    ///     counted as OCR-layer text.
    /// </summary>
    /// <param name="scenario">The way the image falls short of a scan.</param>
    /// <remarks>
    ///     The formal review's reproductions, end to end with page images requested: a stretched 1×1
    ///     white image (also in a form, with a visible decoy, and over or under invisible text), a blank
    ///     image, a soft-masked or 0.01-alpha image over a white fill, an image clipped away over a
    ///     white fill (to a strip, around a hole, or to a self-intersecting bow-tie through the page's
    ///     corners), and a blank image with a black pixel every 16th pixel on both axes (8-bit raw or
    ///     1-bit decoded), which a point-sampled check judged to be content.
    /// </remarks>
    [Theory]
    [InlineData(PdfBypassFixtures.FakeScan.StretchedDot)]
    [InlineData(PdfBypassFixtures.FakeScan.StretchedDotInForm)]
    [InlineData(PdfBypassFixtures.FakeScan.StretchedDotWithDecoy)]
    [InlineData(PdfBypassFixtures.FakeScan.InvisibleUnderDot)]
    [InlineData(PdfBypassFixtures.FakeScan.InvisibleOverDot)]
    [InlineData(PdfBypassFixtures.FakeScan.BlankImage)]
    [InlineData(PdfBypassFixtures.FakeScan.SoftMaskedOverFill)]
    [InlineData(PdfBypassFixtures.FakeScan.FaintOverFill)]
    [InlineData(PdfBypassFixtures.FakeScan.ClippedOverFill)]
    [InlineData(PdfBypassFixtures.FakeScan.HoleClippedOverFill)]
    [InlineData(PdfBypassFixtures.FakeScan.BowTieClippedOverFill)]
    [InlineData(PdfBypassFixtures.FakeScan.SparseDots)]
    [InlineData(PdfBypassFixtures.FakeScan.SparseDotsBilevel)]
    public async Task DocDownPdf_Extract_TextUnderImageThatIsNotAScan_IsQuotedInNoArtifact(PdfBypassFixtures.FakeScan scenario)
    {
        // Arrange: the hidden lines and the page-sized image that only pretends to be their scan
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "fake-scan.pdf", PdfBypassFixtures.WithTextUnderFakeScan(scenario));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the token appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        await AssertQuotedNowhereAsync(scratch, result, PdfBypassFixtures.FakeScanToken);

        // Assert: the payload is counted as hidden characters omitted, and no page keeps OCR text
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches(@"[1-9]\d* hidden characters omitted \(", summary);
        Assert.DoesNotContain("OCR-layer text", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a word under a genuine scan that a small opaque patch drawn after the scan lies over is
    ///     quoted in no artifact and counted as hidden, while the page still keeps the rest of its OCR text.
    /// </summary>
    /// <remarks>
    ///     The pull-request review's reproduction, end to end with page images requested: text, then a
    ///     genuine scan, then a patch over each line's token, small enough that the scan still qualifies.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TextUnderScanWithLaterPatch_IsQuotedInNoArtifact()
    {
        // Arrange: the lines under a genuine scan, then a small opaque patch over each line's token
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(
            temp, "patched-scan.pdf", PdfBypassFixtures.WithTextUnderFakeScan(PdfBypassFixtures.FakeScan.PatchOverTextAfterScan));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document, page images requested too
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = true }, Ct);

        // Assert: the token appears in no file, file name, or note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        await AssertQuotedNowhereAsync(scratch, result, PdfBypassFixtures.FakeScanToken);

        // Assert: the patched words are counted as hidden, and the page still keeps its other OCR text
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Matches(@"[1-9]\d* hidden characters omitted \(", summary);
        Assert.Contains("OCR-layer text", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves 500 identical parser warnings on one page become one note with a count.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageWithRepeatedContentIssue_ReportsOneAggregatedNote()
    {
        // Arrange: a page whose content uses an operator PDF does not define 500 times
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "issues.pdf", PdfFidelityFixtures.WithRepeatedContentIssue());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the page text is written and one note states the count and PdfKit's code
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("quick brown fox", content, StringComparison.Ordinal);
        Assert.Equal(
            "The PDF reader reported 500 drawing operations it could not apply (content.unknown-operator) on page 1.",
            Assert.Single(result.Notes).Message);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the same parser warning on every page of a long document is stated in one note for
    ///     the document, naming at most twenty pages, rather than one note per page.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_SameIssueOnManyPages_ReportsOneNote()
    {
        // Arrange: 25 pages, each with two uses of an operator PDF does not define
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "many-issues.pdf", PdfContainmentFixtures.WithContentIssueOnEveryPage(25));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: one note with the exact total, twenty named pages, and the rest counted
        Assert.Equal(
            "The PDF reader reported 50 drawing operations it could not apply (content.unknown-operator) on pages "
            + "1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, and 5 more pages.",
            Assert.Single(result.Notes).Message);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a tagged table with merged cells is written as a markdown table, caption first, and
    ///     its flattened cells are noted and its table counted.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_TaggedTableWithMergedCells_RendersMarkdownTableWithFlattenedNote()
    {
        // Arrange: a tagged, captioned table with a row span, a column span, and a pipe in a cell
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "table.pdf", PdfFidelityFixtures.WithTaggedTableWithMergedCells());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the caption line, then the table
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            PdfFidelityFixtures.TaggedTableCaption + "\n\n"
            + "| Region | Q1 | Q2 |\n| --- | --- | --- |\n| North | 10 | 12\\|14 |\n|  | Pending review |  |\n",
            content,
            StringComparison.Ordinal);

        // Assert: the flattened cells are noted as the Word backend notes them, and the table is counted
        Assert.Equal(
            "2 merged or nested table cells were flattened because GitHub-flavored markdown cannot represent that table structure.",
            Assert.Single(result.Notes).Message);
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Contains("tables", manifest.RootElement.ToString(), StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an untagged table drawn as a ruled grid is written as a markdown table.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_UntaggedRuledTable_RendersMarkdownTable()
    {
        // Arrange: an untagged page with a stroked three-by-three grid
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "ruled.pdf", PdfFidelityFixtures.WithRuledTable());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the grid is a markdown table between its paragraphs, and nothing needed a note
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            "offices.\n\n| Office | Staff | Code |\n| --- | --- | --- |\n| Berlin | 42 | a\\|b |\n| Madrid | 17 | c |\n\nThe paragraph after",
            content,
            StringComparison.Ordinal);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves tagged and untagged lists are written as markdown lists, with meaningful labels
    ///     kept and nested lists indented.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_TaggedAndUntaggedLists_RendersMarkdownLists()
    {
        // Arrange: one tagged and one untagged document with lists
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var tagged = WriteFixture(temp, "tagged.pdf", PdfFidelityFixtures.WithTaggedLists());
        var untagged = WriteFixture(temp, "untagged.pdf", PdfFidelityFixtures.WithUntaggedLists());

        // Act: extract both
        await engine.ExtractAsync(tagged, Path.Join(temp.Path, "tagged"), FixedOptions(), Ct);
        await engine.ExtractAsync(untagged, Path.Join(temp.Path, "untagged"), FixedOptions(), Ct);

        // Assert: the tagged lists keep "a)" without a second marker and nest the bullets; the
        // untagged ones are numbered and bulleted
        var taggedContent = await File.ReadAllTextAsync(Path.Join(temp.Path, "tagged", "content.md"), Ct);
        Assert.Contains(
            "- a) Prepare the lettered agenda\n- b) Review the lettered minutes\n  - Nested bullet about attendance\n",
            taggedContent,
            StringComparison.Ordinal);
        Assert.Contains("1. First numbered step\n2. Second numbered step\n", taggedContent, StringComparison.Ordinal);
        var untaggedContent = await File.ReadAllTextAsync(Path.Join(temp.Path, "untagged", "content.md"), Ct);
        Assert.Contains("1. Open the cover\n2. Remove the old filter\n3. Insert the new filter\n", untaggedContent, StringComparison.Ordinal);
        Assert.Contains("- Wear gloves\n- Keep the manual\n- Recycle the old filter\n", untaggedContent, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(Path.Join(temp.Path, "untagged"));
    }

    /// <summary>
    ///     Proves an image a captioned figure draws is linked where the figure is read and described
    ///     by its caption in the link text and the manifest, while the caption stays in the text.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_CaptionedFigure_DescribesImageByCaption()
    {
        // Arrange: an untagged page with a figure and its caption below it
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "figure.pdf", PdfFidelityFixtures.WithCaptionedFigure());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the link carries the caption, sits before the caption, and the caption is still text
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var link = content.IndexOf($"![{PdfFidelityFixtures.FigureCaption}](images/", StringComparison.Ordinal);
        var caption = content.IndexOf("\n\n" + PdfFidelityFixtures.FigureCaption + "\n\n", StringComparison.Ordinal);
        Assert.True(link >= 0 && caption > link, "the described link or the caption text is missing or out of order");

        // Assert: the manifest records the caption as the image's description, sourced as a caption
        using var manifest = await ReadManifestAsync(scratch);
        var image = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray());
        Assert.Equal(PdfFidelityFixtures.FigureCaption, image.GetProperty("description").GetString());
        Assert.Equal("caption", image.GetProperty("descriptionSource").GetString());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the image a tagged figure draws is described by the figure's alternate description
    ///     in its link text, file name, and manifest description.
    /// </summary>
    /// <remarks>
    ///     The alternate description is the author's own description of the image rather than page
    ///     text, so it is offered as the Word backend offers a picture's description.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TaggedFigureWithAlternateDescription_DescribesImageByIt()
    {
        // Arrange: a tagged figure with an /Alt and no caption
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "alt.pdf", PdfContainmentFixtures.WithTaggedFigureAlternateDescription());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the link text and the file name come from the alternate description
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            $"![{PdfContainmentFixtures.FigureAlternateDescription}](images/0001-bar-chart-of-the-quarterly-revenue.png)",
            content,
            StringComparison.Ordinal);

        // Assert: the manifest records it as the image's description
        using var manifest = await ReadManifestAsync(scratch);
        var image = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray());
        Assert.Equal(PdfContainmentFixtures.FigureAlternateDescription, image.GetProperty("description").GetString());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an untagged table drawn only as aligned columns of text, with no ruling lines, is
    ///     written as a markdown table.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_UntaggedWhitespaceTable_RendersMarkdownTable()
    {
        // Arrange: an untagged page with a five-row table of aligned columns and no rules
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "whitespace.pdf", PdfContainmentFixtures.WithWhitespaceTable());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the columns are a markdown table between its paragraphs
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            "below.\n\n| Office | Staff | Opened |\n| --- | --- | --- |\n| Berlin | 42 | 1998 |\n| Madrid | 17 | 2004 |\n"
            + "| Oslo | 9 | 2011 |\n| Vienna | 23 | 2015 |\n\nThe paragraph after",
            content,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves page numbers and margin text that repeat on every page are left out of content.md
    ///     and counted as page decorations.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageNumbersAndMarginText_OmitsThemAndCountsThem()
    {
        // Arrange: four pages, each numbered at the foot with the same text in the left margin
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "furniture.pdf", PdfContainmentFixtures.WithPageNumbersAndMarginText(4));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the bodies are written, the margin text and page numbers are not, and they are counted
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Bravo numbers summarize revenue", content, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfContainmentFixtures.MarginText, content, StringComparison.Ordinal);
        Assert.DoesNotContain("\n\n2\n\n", content, StringComparison.Ordinal);
        Assert.Empty(result.Notes);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("8 page decoration blocks omitted", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves running headers and footers are left out of content.md and counted once in the
    ///     content inventory, with no note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_RunningHeaderAndFooter_OmitsThemAndCountsThem()
    {
        // Arrange: four pages repeating a header and a footer
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "running.pdf", PdfFixtures.WithRunningHeaderAndFooter(4));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the body is written, the furniture is not, and one note counts it
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Bravo numbers", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme Quarterly Review", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Company Confidential", content, StringComparison.Ordinal);
        Assert.Empty(result.Notes);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains(
            "8 page decoration blocks omitted (running headers, footers, page numbers, margin text, and other page furniture)",
            summary,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Acme", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a paragraph split by a column break is joined into one paragraph.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_TwoColumnContinuation_JoinsParagraph()
    {
        // Arrange: a paragraph running from the left column into the right one
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "columns.pdf", PdfFidelityFixtures.TwoColumnContinuation());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the parts meet in one paragraph
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            $"{PdfFidelityFixtures.ColumnBreakBefore} {PdfFidelityFixtures.ColumnBreakAfter}",
            content,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a paragraph split by a page break is not joined, so each part stays on its page.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageBreakContinuation_KeepsPartsOnTheirPages()
    {
        // Arrange: a paragraph running from page one onto page two
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "pages.pdf", PdfFidelityFixtures.PageBreakContinuation());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the page-two marker separates the two parts
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            PdfFidelityFixtures.PageBreakBefore + "\n\n<!-- docdown:page 2 -->\n\n" + PdfFidelityFixtures.PageBreakAfter,
            content,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves ligatures are expanded and text normalized to NFC, keeping a superscript.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_LigatureText_ExpandsLigaturesAndNormalizesToNfc()
    {
        // Arrange: a line with a ligature glyph, a combining accent, and a superscript two
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "ligature.pdf", PdfFidelityFixtures.WithLigatureText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the cleaned text is in content.md
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("find the caf\u00E9 in room 4\u00B2", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a hyphen that breaks a word at a line end is removed from content.md when the next
    ///     line starts with a lowercase letter, and kept when it starts with a capital.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_LineEndHyphens_JoinsBrokenWordsAndKeepsCompounds()
    {
        // Arrange: one paragraph over three lines ending "inter-" (then "national") and "non-" (then "English")
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "hyphens.pdf", PdfFidelityFixtures.WithLineEndHyphens());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: content.md holds the paragraph with the broken word joined and the compound kept
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.HyphenatedParagraph + "\n", content, StringComparison.Ordinal);
        Assert.DoesNotContain("inter-", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a paragraph that mixes a hidden word with visible ones reaches content.md cleaned
    ///     exactly as any other paragraph: broken words joined, compounds kept, ligatures expanded,
    ///     and accents composed, with the hidden word left out and counted.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_LineEndHyphensWithHiddenWord_CleansTextAndOmitsHiddenWord()
    {
        // Arrange: the hyphenated paragraph with a white word, a ligature glyph, and a combining accent
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "hyphens-hidden.pdf", PdfFidelityFixtures.WithLineEndHyphensAndHiddenWord());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: content.md holds the cleaned paragraph without the hidden word
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.HyphenatedParagraphWithHiddenWord + "\n", content, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfFidelityFixtures.HiddenWordInHyphenatedParagraph, content, StringComparison.Ordinal);
        Assert.DoesNotContain('\uFB01', content);
        Assert.DoesNotContain('\u0301', content);

        // Assert: the hidden word is counted in the inventory, never quoted, and no note is recorded
        Assert.Empty(result.Notes);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("8 hidden characters omitted (same color as the background: 8; page 1)", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a paragraph holding a glyph whose ToUnicode text is a sentence reaches content.md
    ///     cleaned exactly as any other paragraph, with that glyph left out, counted, and quoted in no
    ///     artifact.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_LineEndHyphensWithOverlongGlyph_CleansTextAndOmitsGlyph()
    {
        // Arrange: the hyphenated paragraph with an over-long glyph, a ligature glyph, and a combining accent
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "hyphens-overlong.pdf", PdfFidelityFixtures.WithLineEndHyphensAndOverlongGlyph());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: content.md holds the cleaned paragraph without the glyph's sentence
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.HyphenatedParagraphWithOverlongGlyph + "\n", content, StringComparison.Ordinal);
        Assert.DoesNotContain('\uFB01', content);
        Assert.DoesNotContain('\u0301', content);

        // Assert: the glyph is counted, quoted nowhere, and no note is recorded
        Assert.Empty(result.Notes);
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("1 hidden character omitted (glyph text longer than the glyph: 1; page 1)", summary, StringComparison.Ordinal);
        await AssertQuotedNowhereAsync(scratch, result, "COMPROMISED");
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves private-use characters are counted in the inventory and glyphs without a Unicode
    ///     mapping are stated in one note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PrivateUseAndUnmappedGlyphs_CountsPrivateUseAndNotesUnmappedGlyphs()
    {
        // Arrange: one page with private-use characters and one with unmapped glyphs
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var privateUse = WriteFixture(temp, "pua.pdf", PdfFidelityFixtures.WithPrivateUseText());
        var unmapped = WriteFixture(temp, "unmapped.pdf", PdfFidelityFixtures.WithUnmappedGlyphs());

        // Act: extract both
        var privateUseResult = await engine.ExtractAsync(privateUse, Path.Join(temp.Path, "pua"), FixedOptions(), Ct);
        var unmappedResult = await engine.ExtractAsync(unmapped, Path.Join(temp.Path, "unmapped"), FixedOptions(), Ct);

        // Assert: the private-use characters are counted, not noted, and the unmapped glyphs get one
        // note that no parser-issue note repeats
        Assert.Empty(privateUseResult.Notes);
        using var manifest = await ReadManifestAsync(Path.Join(temp.Path, "pua"));
        var privateUseFeature = Assert.Single(
            manifest.RootElement.GetProperty("contentFeatures").EnumerateArray(),
            feature => feature.GetProperty("label").GetString() == "private-use characters");
        Assert.Equal(3, privateUseFeature.GetProperty("count").GetInt32());
        Assert.Equal(
            "2 glyphs have no Unicode mapping (page 1); their text in content.md may be missing or wrong.",
            Assert.Single(unmappedResult.Notes).Message);
    }

    /// <summary>
    ///     Proves a page-rendering request produces a plain note and no rendered page images.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PagesRequested_ProducesPlainNoteAndNoRenderedPages()
    {
        // Arrange: a plain text document extracted with rendered pages demanded
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", PdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();
        options.RenderPages = true;

        // Act: extract with a capability this package does not provide
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the engine records the unmet capability as a note and no page was rendered
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.PagePaths);
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("no page renderer is available", note, StringComparison.Ordinal);
        Assert.Contains("'pdf' format", note, StringComparison.Ordinal);

        // Assert: the summary states where the capability lives, declaratively. The summary wraps
        // its prose across lines, so the text is compared with whitespace normalized — a
        // line-oriented match would pass or fail on where the wrap happened to fall.
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("no page renderer is available", summary, StringComparison.Ordinal);
        Assert.Contains("pages were not rendered", summary, StringComparison.Ordinal);

        // Assert: and never instructs the reader to perform an installation that cannot succeed
        Assert.DoesNotContain("dotnet add package", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("install ", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("not yet available", summary, StringComparison.OrdinalIgnoreCase);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF behind a security handler the reader does not support is returned as an
    ///     unreadable result naming encryption, without an exception escaping to the caller.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_EncryptedPdf_ReturnsUnreadableResultAndWritesFullLayout()
    {
        // Arrange: a structurally valid PDF whose content is behind a security handler
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "protected.pdf", PdfFixtures.Encrypted());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the protected document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured, and the full layout is still written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.Contains("encrypted", result.Failure.Explanation, StringComparison.OrdinalIgnoreCase);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF that requires a password is returned as an unreadable result naming encryption,
    ///     without an exception escaping to the caller.
    /// </summary>
    /// <remarks>
    ///     The document is encrypted with AES-256 under the standard security handler, which the reader
    ///     implements, and its user password is not empty. DocDown never supplies a password, so the
    ///     document cannot be opened.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_PasswordProtectedPdf_ReturnsUnreadableResultNamingEncryption()
    {
        // Arrange: a document behind the standard handler with an unknown user password
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "password.pdf", PdfFixtures.PasswordProtected());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the protected document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured and names encryption, and the full layout is still written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.Contains("encrypted", result.Failure.Explanation, StringComparison.OrdinalIgnoreCase);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an encrypted PDF that opens with the empty user password is extracted like an
    ///     unencrypted one rather than returned as unreadable.
    /// </summary>
    /// <remarks>
    ///     The document is encrypted with AES-256 under the standard security handler, with an empty
    ///     user password and an owner password. A reader opens such a file without asking for a
    ///     password, so DocDown must too: only a PDF that requires a password, or uses a security
    ///     handler the reader does not support, is unreadable.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_EmptyUserPasswordPdf_ExtractsContent()
    {
        // Arrange: a document encrypted with an empty user password and an owner password
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "owner-only.pdf", PdfFixtures.EmptyUserPassword());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the extraction is produced and its text is written
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFixtures.EmptyUserPasswordText, content, StringComparison.Ordinal);

        // Assert: and nothing about the extraction mentions encryption
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF that needs a feature the parser does not support is returned as an unreadable
    ///     result naming that feature, without an exception escaping to the caller and without being
    ///     called encrypted.
    /// </summary>
    /// <remarks>
    ///     The document is unencrypted; its catalog is in an object stream compressed with a filter
    ///     the parser does not implement. The explanation must name that filter so the reader knows
    ///     what the document needs, and must not blame encryption it does not have.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_UnsupportedFeaturePdf_ReturnsUnreadableResultNamingFeature()
    {
        // Arrange: an unencrypted document whose catalog is behind an unsupported filter
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "unsupported.pdf", PdfFixtures.WithUnsupportedObjectStreamFilter());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured, names the unsupported feature, and does not claim encryption
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.Contains("does not support", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.Contains("UnknownDecode", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("encrypted", result.Failure.Explanation, StringComparison.OrdinalIgnoreCase);

        // Assert: the full layout is still written
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a malformed PDF is returned as an unreadable result without an exception escaping to the caller.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_MalformedPdf_ReturnsUnreadableResultAndWritesFullLayout()
    {
        // Arrange: a truncated document that looks like a PDF but has no cross-reference table
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "broken.pdf", PdfFixtures.Malformed());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the malformed document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured, and the explanatory layout is still written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.False(string.IsNullOrWhiteSpace(result.Failure.Explanation));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an intact PDF whose page tree declares pages none of which can be recovered is
    ///     returned as an unreadable result, not as an empty extraction.
    /// </summary>
    /// <remarks>
    ///     The file needs no repair: its cross-reference table is complete, but its page tree declares
    ///     two pages and lists nothing that is a page. Reporting it as a produced extraction with zero
    ///     counts would pass lost pages off as an empty document, so it must be unreadable, with an
    ///     explanation stating the declared pages and the loss.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_UnrecoverablePageTreePdf_ReturnsUnreadableResultAndWritesFullLayout()
    {
        // Arrange: an intact document whose page tree declares two pages and lists none
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "no-pages-recovered.pdf", PdfFixtures.WithUnrecoverablePageTree());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured and explains the loss of the declared pages
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.Contains("declares 2 pages", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.Contains("no page could be recovered", result.Failure.Explanation, StringComparison.Ordinal);

        // Assert: the full layout is still written
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF with no pages still produces output with explicit zero-count inventory.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ZeroPagePdf_ProducesZeroCountInventory()
    {
        // Arrange: a valid document that declares no pages at all
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "empty.pdf", PdfFixtures.ZeroPage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the empty document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: no failure, and the absence of pages is stated as zero-count inventory rather than as a note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        Assert.Empty(result.Notes);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.StartsWith("# DocDown Empty", content, StringComparison.Ordinal);
        Assert.DoesNotContain("<!-- docdown:page", content, StringComparison.Ordinal);

        using var manifest = await ReadManifestAsync(scratch);
        var features = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .ToDictionary(
                feature => feature.GetProperty("label").GetString()!,
                feature => feature.GetProperty("count").GetInt32(),
                StringComparer.Ordinal);
        Assert.Equal(0, features["pages"]);
        Assert.Equal(0, features["headings"]);
        Assert.Equal(0, features["paragraphs"]);
        Assert.Equal(0, features["inline images"]);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a damaged PDF that declares no pages is extracted with zero-count inventory and a
    ///     plain note stating the repair, rather than returned as unreadable.
    /// </summary>
    /// <remarks>
    ///     The page tree is valid and empty, but the cross-reference table and trailer are gone, so
    ///     the parser must repair the file. Nothing was declared that could be lost, so the document
    ///     is not unreadable; the note records the repair and that the document declares no pages,
    ///     without claiming that pages were recovered.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_RepairedZeroPagePdf_ProducesZeroCountInventoryWithRepairNote()
    {
        // Arrange: a document declaring no pages that has lost its cross-reference table
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "repaired-empty.pdf", PdfFixtures.RepairedZeroPage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: no failure, and the absence of pages is stated as zero-count inventory
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        using var manifest = await ReadManifestAsync(scratch);
        var features = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .ToDictionary(
                feature => feature.GetProperty("label").GetString()!,
                feature => feature.GetProperty("count").GetInt32(),
                StringComparer.Ordinal);
        Assert.Equal(0, features["pages"]);
        Assert.Equal(0, features["headings"]);
        Assert.Equal(0, features["paragraphs"]);
        Assert.Equal(0, features["inline images"]);

        // Assert: and one plain note states the repair and that the document declares no pages
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("repaired", note, StringComparison.Ordinal);
        Assert.Contains("declares no pages", note, StringComparison.Ordinal);
        Assert.DoesNotContain("pages were recovered", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a requested page range restricts extraction to that range.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageRangeRequested_RestrictsToRange()
    {
        // Arrange: a three-page document extracted with only the middle page requested
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "multi.pdf", PdfFixtures.MultiPage(3));
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();
        options.Pages = new PageRange(2, 2);

        // Act: extract the requested range
        await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: only the requested page's text is present, and the others are absent
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Page 2 marker", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 1 marker", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 3 marker", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves two runs over the same document produce artifacts that differ in nothing but the
    ///     extraction timestamp.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_SameDocumentTwice_ProducesByteIdenticalArtifacts()
    {
        // Arrange: a document with both text and images, and a stable scratch folder written twice
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "mixed.pdf", PdfFixtures.WithJpeg2000Image());
        var scratch = Path.Join(temp.Path, "out");

        // Act: run twice, snapshotting the first run's artifacts
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);
        var snapshot = Path.Join(temp.Path, "snapshot");
        CopyTree(scratch, snapshot);
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: every artifact, including the note text and the extracted images, is unchanged
        // apart from the wall-clock stamp the two runs necessarily differ in
        var expected = Directory.GetFiles(snapshot, "*", SearchOption.AllDirectories);
        Assert.NotEmpty(expected);
        foreach (var file in expected)
        {
            var actual = Path.Join(scratch, Path.GetRelativePath(snapshot, file));
            if (Path.GetExtension(file) is ".txt" or ".json" or ".md")
            {
                ContractAssert.FileEqualsIgnoringTimestamp(file, actual);
            }
            else
            {
                ContractAssert.FileEquals(file, actual);
            }
        }
    }

    /// <summary>
    ///     Proves an annotated PDF's reviewer comments reach the dedicated artifact and the manifest.
    /// </summary>
    /// <remarks>
    ///     The end-to-end claim the feature is for: a remark a reviewer wrote in the margin of a PDF
    ///     survives the whole pipeline, stays out of the document's own content, and arrives
    ///     attributed to its author and page.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_AnnotatedPdf_WritesReviewCommentsArtifact()
    {
        // Arrange: a two-page document carrying reviewer annotations
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "annotated.pdf", PdfFixtures.WithAnnotations());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the whole document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the run was clean and the review artifact carries each remark with author and page
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var comments = await File.ReadAllTextAsync(Path.Join(scratch, "review-comments.md"), Ct);
        Assert.Contains("- **Alice Reviewer** (Page 1): Section 2 needs a citation.", comments, StringComparison.Ordinal);
        Assert.Contains("- **Carol Editor** (Page 1): This claim needs evidence.", comments, StringComparison.Ordinal);
        Assert.Contains("- **Dave Approver** (Page 2): Rewrite this conclusion.", comments, StringComparison.Ordinal);

        // Assert: an unattributed remark is kept without a name being invented for it
        Assert.Contains("Typo in the second paragraph.", comments, StringComparison.Ordinal);
        Assert.DoesNotContain("Jump to the appendix.", comments, StringComparison.Ordinal);

        // Assert: the manifest describes the same review, and the commentary stayed out of the content
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Equal(5, manifest.RootElement.GetProperty("reviewComments").GetArrayLength());
        Assert.Equal("review-comments.md", manifest.RootElement.GetProperty("reviewCommentsPath").GetString());
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.DoesNotContain("Section 2 needs a citation.", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF with no annotations produces no review-comments artifact.
    /// </summary>
    /// <remarks>
    ///     A document nobody commented on has no review to describe, so the artifact's absence is the
    ///     honest report; an empty file would imply a review took place and found nothing to say.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_PdfWithoutAnnotations_WritesNoReviewCommentsArtifact()
    {
        // Arrange: an ordinary single-page text document
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", PdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract it
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: no artifact, and nothing in the manifest claiming otherwise
        Assert.False(File.Exists(Path.Join(scratch, "review-comments.md")));
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Equal(JsonValueKind.Null, manifest.RootElement.GetProperty("reviewCommentsPath").ValueKind);
        Assert.Equal(0, manifest.RootElement.GetProperty("reviewComments").GetArrayLength());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves every extraction scenario writes the standard summary and manifest layout.
    /// </summary>
    /// <param name="scenario">The fixture key identifying the document under test.</param>
    [Theory]
    [InlineData("simple")]
    [InlineData("multiPage")]
    [InlineData("jpeg")]
    [InlineData("png")]
    [InlineData("flatePredictor")]
    [InlineData("undecodable")]
    [InlineData("jpeg2000")]
    [InlineData("cmykJpeg")]
    [InlineData("scanned")]
    [InlineData("zeroPage")]
    [InlineData("malformed")]
    [InlineData("encrypted")]
    [InlineData("annotated")]
    public async Task DocDownPdf_Extract_AnyOutcome_WritesStandardLayout(string scenario)
    {
        // Arrange: the named fixture and a fresh scratch folder
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, scenario + ".pdf", FixtureFor(scenario));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract whatever this scenario produces, clean or noted or failed
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: whatever the outcome, the standard layout is present
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves no PdfKit or CanvasNet type appears anywhere on this package's public API surface.
    /// </summary>
    /// <remarks>
    ///     PdfKit and CanvasNet are pre-1.0 and may change their public APIs on any pre-release.
    ///     Confining them behind this package's own surface is what keeps that churn from reaching
    ///     consumers, and a hand-maintained rule would decay; this test makes the containment a build
    ///     failure instead.
    /// </remarks>
    [Fact]
    public void DocDownPdf_PublicApi_AllPublicMembers_ExposeNoPdfKitOrCanvasNetTypes()
    {
        // Arrange: every type this package exports
        var assembly = typeof(PdfDocumentExtractor).Assembly;
        var leaks = new List<string>();

        // Act: walk every public signature and collect any type that comes from PdfKit or CanvasNet
        foreach (var type in assembly.GetExportedTypes())
        {
            foreach (var member in type.GetMembers())
            {
                foreach (var referenced in SignatureTypes(member).Where(IsDependencyType))
                {
                    leaks.Add($"{type.FullName}.{member.Name} -> {referenced.FullName}");
                }
            }
        }

        // Assert: the public surface mentions no PdfKit or CanvasNet type at all
        Assert.True(
            leaks.Count == 0,
            "PdfKit or CanvasNet types reached the public API surface:\n  " + string.Join("\n  ", leaks));
    }

    /// <summary>
    ///     Proves the package's build output carries no native assets or runtime-specific folders.
    /// </summary>
    /// <remarks>
    ///     Inspects the package project's own output rather than the test host's. The test host
    ///     legitimately ships a <c>runtimes/</c> folder from its own test-platform dependencies, so
    ///     asserting against it would test the wrong assembly and fail for the wrong reason.
    /// </remarks>
    [Fact]
    public void DocDownPdf_Package_BuildOutput_ContainsNoNativeAssets()
    {
        // Arrange: locate the package project's own build output for this runtime
        var output = PackageOutputFolder();

        // Assert: no runtime-identifier folder exists, which is what makes the package RID-agnostic
        Assert.False(Directory.Exists(Path.Join(output, "runtimes")), $"a runtimes/ folder was produced in '{output}'");

        // Assert: no unmanaged binaries of any platform are present
        foreach (var extension in new[] { "*.so", "*.dylib" })
        {
            Assert.Empty(Directory.GetFiles(output, extension, SearchOption.AllDirectories));
        }

        // Assert: every library the package builds alongside itself is a managed assembly
        foreach (var library in Directory.GetFiles(output, "*.dll", SearchOption.AllDirectories))
        {
            Assert.True(IsManagedAssembly(library), $"'{Path.GetFileName(library)}' is not a managed assembly");
        }

        // Assert: the project declares no runtime identifier, so no RID-specific asset can appear later
        var project = File.ReadAllText(Path.Join(RepositoryRoot(), "src",
            "DemaConsulting.DocDown.Pdf", "DemaConsulting.DocDown.Pdf.csproj"));
        Assert.DoesNotContain("<RuntimeIdentifier", project, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Locates the package project's build output folder for the running target framework.
    /// </summary>
    /// <returns>The absolute path of the package's own output folder.</returns>
    /// <remarks>
    ///     Derived from the repository root and the test host's own target-framework folder name, so
    ///     the assertion follows whichever framework the test is currently running under rather than
    ///     hard-coding one. Read-only I/O.
    /// </remarks>
    private static string PackageOutputFolder()
    {
        var testOutput = Path.GetDirectoryName(typeof(DocDownPdfTests).Assembly.Location)!;
        var framework = new DirectoryInfo(testOutput).Name;
        return Path.Join(RepositoryRoot(), "src", "DemaConsulting.DocDown.Pdf", "bin", "Release", framework);
    }

    /// <summary>
    ///     Walks up from the test output to the repository root.
    /// </summary>
    /// <returns>The absolute path of the folder holding the solution file.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no ancestor holds the solution file.</exception>
    /// <remarks>Anchored on the solution file so the walk cannot stop at a coincidentally named folder. Read-only I/O.</remarks>
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(typeof(DocDownPdfTests).Assembly.Location)!);
        while (directory is not null && !File.Exists(Path.Join(directory.FullName, "DocDown.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException("Could not locate the repository root from the test output folder.");
    }

    /// <summary>
    ///     Collapses all whitespace in a text into single spaces.
    /// </summary>
    /// <param name="text">The text to normalize.</param>
    /// <returns>The text with every whitespace run reduced to one space.</returns>
    /// <remarks>
    ///     The summary wraps its prose to a fixed width, so a phrase it contains may be split across
    ///     two lines. Normalizing before matching asserts on what the summary says rather than on
    ///     where the wrap happened to fall — a line-oriented match would otherwise report a false
    ///     absence. Pure.
    /// </remarks>
    private static string Normalize(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    ///     Proves the extractor contributes runnable self-validation cases that describe its own behavior.
    /// </summary>
    [Fact]
    public void DocDownPdf_SelfValidation_RegisteredEngine_ReportsPdfCases()
    {
        // Arrange: an engine with the PDF backend registered
        var engine = BuildEngine();
        using var work = new TempScratch();
        var context = new SelfTestContext(work.Path, Ct);

        // Act: enumerate and run every case this backend contributes
        var cases = engine.GetSelfTestCases().Where(candidate => candidate.Category == "pdf").ToList();
        var results = cases.Select(candidate => candidate.Run(context)).ToList();

        // Assert: the parse round trip passes here, and the rendering case reports a reasoned skip
        Assert.Equal(2, cases.Count);
        Assert.Contains(results, result => result.Status == SelfTestStatus.Passed);
        var skipped = Assert.Single(results, result => result.Status == SelfTestStatus.Skipped);
        Assert.Contains("Pdf.Rendering package", skipped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(results, result => result.Status == SelfTestStatus.Failed);
    }

    /// <summary>
    ///     Builds an engine with only the PDF backend registered.
    /// </summary>
    /// <returns>A configured engine.</returns>
    /// <remarks>Registers through the public extension so every test also exercises the seam a host uses.</remarks>
    private static DocDownEngine BuildEngine() => new DocDownBuilder().AddPdf().Build();

    /// <summary>
    ///     Creates options carrying the fixed timestamp for reproducible output.
    /// </summary>
    /// <returns>An options instance with a fixed timestamp.</returns>
    /// <remarks>Injecting the timestamp is what makes the determinism scenario a real comparison.</remarks>
    private static ExtractionOptions FixedOptions() => new();

    /// <summary>
    ///     Materializes a generated fixture as a file on disk.
    /// </summary>
    /// <param name="temp">The owning temporary folder.</param>
    /// <param name="name">The file name, whose extension drives format detection.</param>
    /// <param name="bytes">The generated document bytes.</param>
    /// <returns>The absolute path of the written file.</returns>
    /// <remarks>
    ///     The name always ends in <c>.pdf</c> because detection trusts the file extension; writing
    ///     the fixture out rather than passing a stream also exercises the path a host actually uses.
    /// </remarks>
    private static string WriteFixture(TempScratch temp, string name, byte[] bytes)
    {
        var path = Path.Join(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>
    ///     Resolves a scenario key to its generated fixture bytes.
    /// </summary>
    /// <param name="scenario">The scenario key.</param>
    /// <returns>The fixture bytes.</returns>
    /// <exception cref="ArgumentException">Thrown when the scenario key is unknown.</exception>
    /// <remarks>Centralizes the reconciliation theory's matrix so the test stays declarative.</remarks>
    private static byte[] FixtureFor(string scenario) => scenario switch
    {
        "simple" => PdfFixtures.SimpleText(),
        "multiPage" => PdfFixtures.MultiPage(3),
        "jpeg" => PdfFixtures.WithEmbeddedJpeg(),
        "png" => PdfFixtures.WithEmbeddedPng(),
        "flatePredictor" => PdfFixtures.WithFlatePredictorImage(),
        "undecodable" => PdfFixtures.WithUndecodableImage(),
        "jpeg2000" => PdfFixtures.WithJpeg2000Image(),
        "cmykJpeg" => PdfFixtures.WithCmykJpeg(),
        "scanned" => PdfFixtures.NoTextLayer(),
        "zeroPage" => PdfFixtures.ZeroPage(),
        "malformed" => PdfFixtures.Malformed(),
        "encrypted" => PdfFixtures.Encrypted(),
        "annotated" => PdfFixtures.WithAnnotations(),
        _ => throw new ArgumentException($"Unknown fixture scenario '{scenario}'.", nameof(scenario))
    };

    /// <summary>
    ///     Reads and parses the manifest from a completed extraction.
    /// </summary>
    /// <param name="scratch">The scratch folder to read from.</param>
    /// <returns>The parsed manifest; the caller disposes it.</returns>
    /// <remarks>Parsed as a document rather than deserialized so tests can assert on raw field spellings.</remarks>
    private static async Task<JsonDocument> ReadManifestAsync(string scratch) =>
        JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(scratch, "manifest.json"), Ct));

    /// <summary>
    ///     Copies a directory tree so a later run can be compared against it.
    /// </summary>
    /// <param name="source">The tree to copy.</param>
    /// <param name="destination">The folder to copy into.</param>
    /// <remarks>Used by the determinism scenario, which must compare every artifact, not just two.</remarks>
    private static void CopyTree(string source, string destination)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Join(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    /// <summary>
    ///     Enumerates every type that appears in a member's signature.
    /// </summary>
    /// <param name="member">The member to inspect.</param>
    /// <returns>The parameter, return, property, field, and generic argument types involved.</returns>
    /// <remarks>
    ///     Generic arguments are included because a leak hidden inside a collection type would be as
    ///     real as a bare parameter. Pure.
    /// </remarks>
    private static IEnumerable<Type> SignatureTypes(System.Reflection.MemberInfo member)
    {
        var types = new List<Type>();
        switch (member)
        {
            case System.Reflection.MethodBase method:
                types.AddRange(method.GetParameters().Select(parameter => parameter.ParameterType));
                if (method is System.Reflection.MethodInfo info)
                {
                    types.Add(info.ReturnType);
                }

                break;
            case System.Reflection.PropertyInfo property:
                types.Add(property.PropertyType);
                break;
            case System.Reflection.FieldInfo field:
                types.Add(field.FieldType);
                break;
            default:
                break;
        }

        return types.SelectMany(Expand);
    }

    /// <summary>
    ///     Expands a type into itself plus its generic arguments and element type.
    /// </summary>
    /// <param name="type">The type to expand.</param>
    /// <returns>The type and every type nested inside it.</returns>
    /// <remarks>Pure.</remarks>
    private static IEnumerable<Type> Expand(Type type)
    {
        yield return type;
        foreach (var argument in type.GetGenericArguments())
        {
            yield return argument;
        }

        if (type.HasElementType && type.GetElementType() is { } element)
        {
            yield return element;
        }
    }

    /// <summary>
    ///     Determines whether a type comes from PdfKit or CanvasNet.
    /// </summary>
    /// <param name="type">The type to classify.</param>
    /// <returns><see langword="true"/> when the type belongs to a PdfKit or CanvasNet assembly or namespace.</returns>
    /// <remarks>
    ///     Tests both the assembly and the namespace because both libraries ship several assemblies
    ///     whose names share the <c>DemaConsulting.PdfKit</c> or <c>DemaConsulting.CanvasNet</c> root.
    ///     Pure.
    /// </remarks>
    private static bool IsDependencyType(Type type) =>
        IsDependencyName(type.Assembly.GetName().Name) || IsDependencyName(type.Namespace);

    /// <summary>
    ///     Determines whether an assembly or namespace name belongs to PdfKit or CanvasNet.
    /// </summary>
    /// <param name="name">The assembly or namespace name, which may be <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the name starts with a PdfKit or CanvasNet root.</returns>
    /// <remarks>Pure.</remarks>
    private static bool IsDependencyName(string? name) =>
        name is not null
        && (name.StartsWith("DemaConsulting.PdfKit", StringComparison.Ordinal)
            || name.StartsWith("DemaConsulting.CanvasNet", StringComparison.Ordinal));

    /// <summary>
    ///     Determines whether a file on disk is a managed assembly.
    /// </summary>
    /// <param name="path">The library path to test.</param>
    /// <returns><see langword="true"/> when the file carries a managed assembly manifest.</returns>
    /// <remarks>
    ///     Reading the assembly name is the definitive test: a native library has no managed manifest
    ///     and raises <see cref="BadImageFormatException"/>. Read-only I/O.
    /// </remarks>
    private static bool IsManagedAssembly(string path)
    {
        try
        {
            System.Reflection.AssemblyName.GetAssemblyName(path);
            return true;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
