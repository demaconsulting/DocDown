using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf.Tests.TestData;
using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.PdfKit;
using DemaConsulting.PdfKit.Layout;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     Unit tests for the PDF text extractor, proving reading order, the prohibition on raw page
///     text, image-link placement, page markers, and honest zero-count reporting for text-free input.
/// </summary>
/// <remarks>
///     Text extraction is heuristic, so these tests assert properties of the markdown — expected
///     substrings, the relative order of known markers, the presence of links and page boundaries —
///     rather than golden output, which would be brittle against harmless segmentation changes.
///     The unit is driven directly against pages from the generated fixtures.
/// </remarks>
public class PdfTextExtractorTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a single page's text is rendered as markdown paragraphs in reading order.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_SingleTextPage_RendersParagraphsInReadingOrder()
    {
        // Arrange: a one-page document with a heading line above a body line
        using var document = PdfFixtures.Open(PdfFixtures.SimpleText());
        var pages = document.Pages;

        // Act: render the page
        var result = Render(document, pages, "Simple", [], new RecordingSink());

        // Assert: both lines are present and the upper one comes first, as a reader would read them
        Assert.True(result.ParagraphCount > 0);
        var heading = result.Markdown.IndexOf("Introduction", StringComparison.Ordinal);
        var body = result.Markdown.IndexOf("quick brown fox", StringComparison.Ordinal);
        Assert.True(heading >= 0 && body > heading, "the page text is missing or out of reading order");
    }

    /// <summary>
    ///     Proves two columns drawn interleaved and out of order are rendered column by column, in
    ///     the order a reader reads them.
    /// </summary>
    /// <remarks>
    ///     The fixture paints each right-column line before the left-column line beside it, so text
    ///     emitted in paint order would start with the right column and alternate between the two.
    ///     The fixture is first confirmed to be drawn that way, so the assertion on the output order
    ///     can only pass when reading order is recovered from the page geometry.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_TwoColumnsDrawnOutOfOrder_RendersColumnsInReadingOrder()
    {
        // Arrange: a page whose paint order interleaves the columns, right column first
        using var document = PdfFixtures.Open(PdfFixtures.TwoColumnsDrawnOutOfOrder());
        var pages = document.Pages;
        var paintOrder = string.Concat(
            global::DemaConsulting.PdfKit.PdfTextExtractor.Extract(pages[0], null, Ct).Letters.Select(letter => letter.Text));
        Assert.StartsWith("Right", paintOrder, StringComparison.Ordinal);

        // Act: render the page
        var sink = new RecordingSink();
        var result = Render(document, pages, null, [], sink);

        // Assert: every left-column line precedes every right-column line, each column top to bottom
        var lines = PdfFixtures.TwoColumnLeftLines.Concat(PdfFixtures.TwoColumnRightLines).ToList();
        var positions = lines.Select(line => result.Markdown.IndexOf(line, StringComparison.Ordinal)).ToList();
        Assert.All(positions, position => Assert.True(position >= 0, "a column line is missing from the output"));
        Assert.Equal(positions.Order().ToList(), positions);

        // Assert: and an ordinary page needs no note
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a page whose text a limit cut short keeps the text before the limit and is named in a note.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_PageBeyondLetterLimit_WritesTextFoundAndNotesTruncatedPage()
    {
        // Arrange: a page with more letters than layout analysis reads
        using var document = PdfFixtures.Open(PdfFixtures.WithTruncatedPageText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the text found before the limit is still delivered
        Assert.Contains("Marker text before the limit", result.Markdown, StringComparison.Ordinal);

        // Assert: and one note names the truncated page and says the rest is missing
        var note = Assert.Single(sink.Notes).Message;
        Assert.Contains("1 of 1 selected pages", note, StringComparison.Ordinal);
        Assert.Contains("(page 1)", note, StringComparison.Ordinal);
        Assert.Contains("cut short", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the extractor does not simply emit the page's raw content-order text.
    /// </summary>
    /// <remarks>
    ///     The raw letters of a page are in content-stream draw order, not reading order, and
    ///     concatenated they carry no word or paragraph boundaries. Asserting that the output differs
    ///     from that run — while still containing the same words — is what makes the prohibition
    ///     testable rather than merely stated in a design document.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_AnyPage_ProducesStructureRawPageTextDoesNot()
    {
        // Arrange: a page whose raw text is a single undifferentiated run
        using var document = PdfFixtures.Open(PdfFixtures.SimpleText());
        var pages = document.Pages;
        var rawPageText = string.Concat(
            global::DemaConsulting.PdfKit.PdfTextExtractor.Extract(pages[0], null, Ct).Letters.Select(letter => letter.Text));

        // Act: render the page through the structured pipeline
        var result = Render(document, pages, null, [], new RecordingSink());

        // Assert: the output is not the raw concatenation, yet carries the same words
        Assert.NotEqual(rawPageText, result.Markdown);
        Assert.DoesNotContain(rawPageText, result.Markdown, StringComparison.Ordinal);
        Assert.Contains("Introduction", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("quick brown fox", result.Markdown, StringComparison.Ordinal);

        // Assert: and it carries word separation the raw run lacks
        Assert.Contains(' ', result.Markdown);
    }

    /// <summary>
    ///     Proves every page is marked so a passage can be traced back to its source page.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_MultiplePages_EmitsAPageMarkerPerPage()
    {
        // Arrange: a three-page document
        using var document = PdfFixtures.Open(PdfFixtures.MultiPage(3));
        var pages = document.Pages;

        // Act: render every page
        var result = Render(document, pages, null, [], new RecordingSink());

        // Assert: each page contributes its own marker, in order
        Assert.Contains("<!-- docdown:page 1 -->", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("<!-- docdown:page 2 -->", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("<!-- docdown:page 3 -->", result.Markdown, StringComparison.Ordinal);
        Assert.True(result.Markdown.IndexOf("page 1", StringComparison.Ordinal)
            < result.Markdown.IndexOf("page 3", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves the document title heads the output when the PDF declares one.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_DocumentTitle_HeadsTheMarkdown()
    {
        // Arrange: a single page and a declared document title
        using var document = PdfFixtures.Open(PdfFixtures.SimpleText());
        var pages = document.Pages;

        // Act: render with the title supplied
        var result = Render(document, pages, "Quarterly Report", [], new RecordingSink());

        // Assert: the title is the document's first heading, so content.md is self-identifying
        Assert.StartsWith("# Quarterly Report", result.Markdown, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves image links are substituted under the page they came from.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_ExtractedImages_LinksThemUnderTheirOwnPage()
    {
        // Arrange: a two-page document and one image attributed to the second page
        using var document = PdfFixtures.Open(PdfFixtures.MultiPage(2));
        var pages = document.Pages;
        var images = new[] { new global::DemaConsulting.DocDown.Pdf.PdfExtractedImage(2, "images/0001-figure.png", "page 2 image 1") };

        // Act: render with the image supplied
        var result = Render(document, pages, null, images, new RecordingSink());

        // Assert: the link uses the path the sink allocated, and sits after its own page's marker
        Assert.Contains("![page 2 image 1](images/0001-figure.png)", result.Markdown, StringComparison.Ordinal);
        var pageTwoMarker = result.Markdown.IndexOf("<!-- docdown:page 2 -->", StringComparison.Ordinal);
        var link = result.Markdown.IndexOf("images/0001-figure.png", StringComparison.Ordinal);
        Assert.True(pageTwoMarker >= 0 && link > pageTwoMarker, "the image link is not under its own page");
    }

    /// <summary>
    ///     Proves a page with no glyphs yields zero text counts rather than invented content.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_PageWithNoGlyphs_YieldsZeroTextCounts()
    {
        // Arrange: a purely graphical page
        using var document = PdfFixtures.Open(PdfFixtures.NoTextLayer());
        var pages = document.Pages;

        // Act: render the page
        var result = Render(document, pages, null, [], new RecordingSink());

        // Assert: the absence of a text layer becomes empty text output with zero counts
        Assert.Equal(0, result.HeadingCount);
        Assert.Equal(0, result.ParagraphCount);
        Assert.DoesNotContain("quick brown fox", result.Markdown, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an untagged document gets the heading PdfKit infers from its font statistics, while
    ///     its body text stays a paragraph.
    /// </summary>
    /// <remarks>
    ///     Untagged PDFs are the overwhelmingly common case and declare no headings, so the heading
    ///     level comes from PdfKit's font statistics: the 18-point "Introduction" over 12-point body
    ///     text is a heading, and the body line is not.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_UntaggedDocument_WritesInferredHeadingAndBodyParagraph()
    {
        // Arrange: an untagged document, confirmed to be laid out from geometry rather than structure
        using var document = PdfFixtures.Open(PdfFixtures.SimpleText());
        var pages = document.Pages;
        var layout = PdfLayoutAnalyzer.Analyze(document, null, Ct);
        Assert.False(layout.IsTagged);
        Assert.Equal(PdfLayoutSource.Geometry, layout.Pages[0].Source);

        // Act: render without a document title, so any heading present must have been inferred
        var result = Render(document, pages, null, [], new RecordingSink());

        // Assert: the large line is a level-one heading and the body line stays a paragraph
        Assert.Contains("# Introduction\n", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("# The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(1, result.HeadingCount);
        Assert.Equal(1, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves an untagged page with a large bold title and bold section headings gets markdown
    ///     headings at the levels their sizes rank them, and its body text, a bold run-in label
    ///     included, is never promoted.
    /// </summary>
    /// <remarks>
    ///     The 24-point title outranks the 16-point section headings, so they are written at levels
    ///     one and two; every 11-point body paragraph stays a paragraph, which is the half of the
    ///     rule that keeps a heuristic from inventing structure.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_UntaggedHeadings_RendersInferredLevels()
    {
        // Arrange: an untagged page with a title, two section headings, and three body paragraphs
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithUntaggedHeadings());

        // Act: render without a document title, so every heading present was inferred
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the title is level one and each section heading level two
        Assert.Contains($"# {PdfFidelityFixtures.UntaggedTitle}\n", result.Markdown, StringComparison.Ordinal);
        Assert.All(PdfFidelityFixtures.UntaggedSectionHeadings, heading =>
            Assert.Contains($"\n## {heading}\n", result.Markdown, StringComparison.Ordinal));

        // Assert: every body paragraph is written as a plain paragraph, never behind a heading marker
        var lines = result.Markdown.Split('\n');
        Assert.All(PdfFidelityFixtures.UntaggedBodyParagraphs, paragraph =>
            Assert.Contains(paragraph, lines));
        Assert.Equal(3, result.HeadingCount);
        Assert.Equal(3, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves an untagged page whose lines all share the body style gets no heading, even for a
    ///     short line shaped like one.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_UntaggedBodyTextOnly_EmitsNoHeading()
    {
        // Arrange: an untagged page whose lines are all 11-point regular text
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithUntaggedBodyTextOnly());

        // Act: render without a document title
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: every line is present and none is a heading
        Assert.All(PdfFidelityFixtures.UntaggedBodyOnlyLines, line =>
            Assert.Contains(line, result.Markdown, StringComparison.Ordinal));
        Assert.DoesNotContain("# ", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, result.HeadingCount);
    }

    /// <summary>
    ///     Proves hidden text cannot turn visible body text into headings: an untagged page whose
    ///     visible lines are all in the body style gets no heading, even when white 4-point filler
    ///     outnumbers its visible letters.
    /// </summary>
    /// <remarks>
    ///     The filler outnumbers the visible letters, so a body size taken from every letter of the
    ///     page would be the filler's and the visible 12-point short lines would look like headings.
    ///     The arrange step confirms PdfKit takes the body size from the visible letters and infers no
    ///     heading from those lines, so the plain paragraphs in the output show the filler has no say
    ///     in heading inference. The filler itself must not be written.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_HiddenFillerUnderBodyText_EmitsNoHeading()
    {
        // Arrange: the filler page, confirmed not to make PdfKit infer headings from the visible body lines
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithHiddenFillerUnderBodyText());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.DoesNotContain(
            layout.Pages[0].Blocks,
            block => block.HeadingSource == PdfLayoutHeadingSource.FontStatistics
                     && PdfFidelityFixtures.FillerShortBodyLines.Contains(block.Text));

        // Act: render without a document title, so any heading present must have been inferred
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: every visible line is a plain paragraph and no heading is written or counted
        var lines = result.Markdown.Split('\n');
        Assert.All(PdfFidelityFixtures.FillerShortBodyLines, line => Assert.Contains(line, lines));
        Assert.Contains(PdfFidelityFixtures.FillerBodyParagraph, lines);
        Assert.DoesNotContain("# ", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, result.HeadingCount);

        // Assert: the filler is left out and counted as hidden, never quoted
        Assert.DoesNotContain(PdfFidelityFixtures.HiddenFillerToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("same color as the background: ", Feature(result, "hidden characters omitted")?.Detail);
    }

    /// <summary>
    ///     Proves a genuine untagged heading stays a heading when hidden filler is on its page: the
    ///     title and section headings keep their ranked levels and the body text stays paragraphs.
    /// </summary>
    /// <remarks>
    ///     The control for the hidden-filler case: the headings are larger than the visible 11-point
    ///     body text by themselves, so measuring the body size from the visible letters keeps them.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_UntaggedHeadingsOverHiddenFiller_KeepsGenuineHeadings()
    {
        // Arrange: the untagged headings page with white 4-point filler below it
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithUntaggedHeadingsOverHiddenFiller());

        // Act: render without a document title, so every heading present was inferred
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the title is level one and each section heading level two
        Assert.Contains($"# {PdfFidelityFixtures.UntaggedTitle}\n", result.Markdown, StringComparison.Ordinal);
        Assert.All(PdfFidelityFixtures.UntaggedSectionHeadings, heading =>
            Assert.Contains($"\n## {heading}\n", result.Markdown, StringComparison.Ordinal));

        // Assert: the body paragraphs stay paragraphs and the filler is not written
        var lines = result.Markdown.Split('\n');
        Assert.All(PdfFidelityFixtures.UntaggedBodyParagraphs, paragraph => Assert.Contains(paragraph, lines));
        Assert.DoesNotContain(PdfFidelityFixtures.HiddenFillerToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, result.HeadingCount);
        Assert.Equal(3, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves text left out as possibly hidden cannot turn visible body text into headings: an
    ///     untagged page whose visible lines are all in the body style gets no heading, even when
    ///     4-point filler drawn under a soft mask, or under a blend mode that cannot be evaluated,
    ///     outnumbers its visible letters.
    /// </summary>
    /// <param name="scenario">The way the filler is drawn.</param>
    /// <param name="reason">The plain reason the left-out filler must be counted under.</param>
    /// <remarks>
    ///     PdfKit leaves out of the body size only the letters it marks hidden. It leaves the filler's
    ///     visibility undetermined instead, so it counts the filler and infers the visible 12-point
    ///     short lines as headings; the arrange step confirms both, so the plain paragraphs in the
    ///     output can only come from DocDown measuring the body size from the letters it writes. The
    ///     filler itself must not be written.
    /// </remarks>
    [Theory]
    [InlineData("soft-mask", "possibly hidden by a soft mask")]
    [InlineData("unknown-blend-mode", "possibly hidden by a blend mode")]
    public void PdfTextExtractor_Extract_UndeterminedFillerUnderBodyText_EmitsNoHeading(string scenario, string reason)
    {
        // Arrange: the filler page, confirmed to leave the filler undetermined to PdfKit and to make
        // PdfKit infer headings from the visible body lines
        using var document = PdfFixtures.Open(UndeterminedFillerScenario(scenario));
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        var filler = layout.Pages[0].Blocks.SelectMany(block => block.Letters)
            .Where(letter => !string.IsNullOrWhiteSpace(letter.Text) && letter.PointSize < 5)
            .ToList();
        Assert.NotEmpty(filler);
        Assert.All(filler, letter => Assert.True(letter.IsVisibilityUndetermined && !letter.IsHidden));
        Assert.Contains(
            layout.Pages[0].Blocks,
            block => block.HeadingSource == PdfLayoutHeadingSource.FontStatistics
                     && PdfFidelityFixtures.FillerShortBodyLines.Contains(block.Text));

        // Act: render without a document title, so any heading present must have been inferred
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: every visible line is a plain paragraph and no heading is written or counted
        var lines = result.Markdown.Split('\n');
        Assert.All(PdfFidelityFixtures.FillerShortBodyLines, line => Assert.Contains(line, lines));
        Assert.Contains(PdfFidelityFixtures.FillerBodyParagraph, lines);
        Assert.DoesNotContain("# ", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, result.HeadingCount);

        // Assert: the filler is left out and counted under its plain reason, never quoted
        Assert.DoesNotContain(PdfFidelityFixtures.HiddenFillerToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Matches($@"^{reason}: \d+; page 1$", Feature(result, "hidden characters omitted")?.Detail);
    }

    /// <summary>
    ///     Proves a standalone bold line at the body size, followed by regular body text on an
    ///     untagged page, is written as the heading PdfKit infers for its weight alone.
    /// </summary>
    /// <remarks>
    ///     The bold rule of the heading inference: the line is no larger than the 11-point body text,
    ///     so only its weight sets it apart. The arrange step confirms PdfKit inferred it, so the
    ///     heading in the output shows DocDown's visible-letter check keeps a bold heading at body
    ///     size, not only a larger one.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_BoldBodySizeLineOverRegularBody_WritesInferredHeading()
    {
        // Arrange: the bold line between regular body paragraphs, confirmed to be inferred by PdfKit
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithBoldBodySizeLine(boldBody: false));
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.Contains(
            layout.Pages[0].Blocks,
            block => block.HeadingSource == PdfLayoutHeadingSource.FontStatistics
                     && block.Text == PdfFidelityFixtures.BoldBodySizeLine);

        // Act: render without a document title, so any heading present must have been inferred
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the bold line is the only heading and every body paragraph stays a paragraph
        Assert.Contains($"# {PdfFidelityFixtures.BoldBodySizeLine}\n", result.Markdown, StringComparison.Ordinal);
        var lines = result.Markdown.Split('\n');
        Assert.All(PdfFidelityFixtures.BoldBodySizeLineParagraphs, paragraph => Assert.Contains(paragraph, lines));
        Assert.Equal(1, result.HeadingCount);
        Assert.Equal(3, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves a standalone bold line at the body size is not a heading on an untagged page whose
    ///     body text is itself mostly bold.
    /// </summary>
    /// <remarks>
    ///     The guard of the bold rule: when most body-sized letters are bold, weight sets nothing
    ///     apart, so the same line before the same regular paragraph stays a paragraph.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_BoldBodySizeLineOverBoldBody_EmitsNoHeading()
    {
        // Arrange: the bold line between body paragraphs that are mostly bold
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithBoldBodySizeLine(boldBody: true));

        // Act: render without a document title
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the bold line and every paragraph are plain paragraphs and no heading is counted
        var lines = result.Markdown.Split('\n');
        Assert.Contains(PdfFidelityFixtures.BoldBodySizeLine, lines);
        Assert.All(PdfFidelityFixtures.BoldBodySizeLineParagraphs, paragraph => Assert.Contains(paragraph, lines));
        Assert.DoesNotContain("# ", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, result.HeadingCount);
    }

    /// <summary>
    ///     Proves a tagged page keeps only its declared headings: a short 24-point bold line tagged
    ///     <c>P</c> stays a paragraph, and a heading declared in the body style keeps its level.
    /// </summary>
    /// <remarks>
    ///     The control renders the same text drawn with no structure and shows the large line is
    ///     then inferred as a heading, so the tagged page's plain paragraph can only come from the
    ///     structure winning over the font statistics, not from a line that would never be promoted.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_TaggedLargeBoldParagraph_StaysParagraph()
    {
        // Arrange: the same four lines, once tagged (H1 in body style, large bold P) and once untagged
        using var tagged = PdfFixtures.Open(PdfFidelityFixtures.WithLargeBoldParagraph(tagged: true));
        using var untagged = PdfFixtures.Open(PdfFidelityFixtures.WithLargeBoldParagraph(tagged: false));
        var layout = PdfLayoutAnalyzer.Analyze(tagged, null, Ct);
        Assert.True(layout.IsTagged);
        Assert.Equal(PdfLayoutSource.Structure, layout.Pages[0].Source);

        // Act: render both without a document title, so every heading present is the page's own
        var taggedResult = Render(tagged, tagged.Pages, null, [], new RecordingSink());
        var untaggedResult = Render(untagged, untagged.Pages, null, [], new RecordingSink());

        // Assert: the control proves the large line is styled as an inferred heading would be
        Assert.Contains(
            $"# {PdfFidelityFixtures.LargeBoldParagraph}\n",
            untaggedResult.Markdown,
            StringComparison.Ordinal);

        // Assert: on the tagged page the large P is a plain paragraph and the declared H1 is level one
        var lines = taggedResult.Markdown.Split('\n');
        Assert.Contains(PdfFidelityFixtures.LargeBoldParagraph, lines);
        Assert.DoesNotContain($"# {PdfFidelityFixtures.LargeBoldParagraph}", taggedResult.Markdown, StringComparison.Ordinal);
        Assert.Contains($"# {PdfFidelityFixtures.DeclaredBodyStyleHeading}", lines);
        Assert.All(PdfFidelityFixtures.LargeBoldParagraphBody, paragraph => Assert.Contains(paragraph, lines));

        // Assert: only the declared heading is counted, and the large line counts as a paragraph
        Assert.Equal(1, taggedResult.HeadingCount);
        Assert.Equal(3, taggedResult.ParagraphCount);
    }

    /// <summary>
    ///     Proves an empty page list yields empty output and zero counts without throwing.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_NoPages_ProducesZeroCountsAndNoMarkers()
    {
        // Arrange: no pages at all, as a zero-page document produces
        using var document = PdfFixtures.Open(PdfFixtures.ZeroPage());
        var pages = Array.Empty<PdfPage>();

        // Act: render nothing
        var result = Render(document, pages, null, [], new RecordingSink());

        // Assert: the result is empty and honest rather than an exception
        Assert.Equal(0, result.HeadingCount);
        Assert.Equal(0, result.ParagraphCount);
        Assert.Equal(string.Empty, result.Markdown);
    }

    /// <summary>
    ///     Proves headings the tagged structure declares become markdown headings at their level.
    /// </summary>
    /// <remarks>
    ///     The positive half of the heading rule: a numbered heading tag keeps its level, an
    ///     unnumbered heading tag is written one level below the document title, and a paragraph tag
    ///     stays a paragraph.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_TaggedHeadings_RendersMarkdownHeadingsAtDeclaredLevel()
    {
        // Arrange: a tagged page carrying an H1, an unnumbered H, and a P element
        using var document = PdfFixtures.Open(PdfFixtures.WithTaggedHeadings());
        var pages = document.Pages;

        // Act: render without a document title, so every heading present came from the tags
        var result = Render(document, pages, null, [], new RecordingSink());

        // Assert: both declared headings are written at their level, and the paragraph is not a heading
        Assert.Contains("# Introduction\n", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("## Background\n", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("# The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("The quick brown fox jumps over the lazy dog.", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(2, result.HeadingCount);
        Assert.Equal(1, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves a tagged heading deeper than markdown's six levels is written at level six.
    /// </summary>
    /// <remarks>
    ///     The heading is clamped rather than dropped or turned into a paragraph, so the document's
    ///     declared heading survives at the deepest level markdown can express.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_TaggedHeadingDeeperThanSix_ClampsToLevelSix()
    {
        // Arrange: a tagged page carrying an H1, an H7, and a P element
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithDeepTaggedHeading());

        // Act: render without a document title, so every heading present came from the tags
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the H7 heading is a level-six markdown heading, and no deeper heading is written
        Assert.Contains("# Specification\n", result.Markdown, StringComparison.Ordinal);
        Assert.Contains($"\n###### {PdfFidelityFixtures.DeepHeading}\n", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("#######", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(2, result.HeadingCount);
        Assert.Equal(1, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves text the producer marked as an <c>/Artifact</c> is left out of the page content
    ///     and counted as a page decoration.
    /// </summary>
    /// <remarks>
    ///     A running header or footer the producer marks as pagination is page furniture, not
    ///     document text. The body line between them must still be written.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_ArtifactMarkedText_OmitsItAndCountsItAsDecoration()
    {
        // Arrange: a page whose header and footer are marked as pagination artifacts
        using var document = PdfFixtures.Open(PdfFixtures.WithArtifactHeaderAndFooter());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the body is written, the artifacts are not, and the inventory counts them with no note
        Assert.Contains("The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme Confidential Draft", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Printed copies are uncontrolled", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(2, Feature(result, "page decoration blocks omitted")?.Count);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves running headers and footers recognized as page decorations are left out and
    ///     counted once for the whole document in the content inventory.
    /// </summary>
    /// <remarks>
    ///     Four pages repeat the same header and footer; the count is stated once, and the
    ///     decoration text is never quoted.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_RunningHeaderAndFooter_OmitsDecorationsAndCountsThem()
    {
        // Arrange: four pages repeating a header and a footer around distinct body paragraphs
        using var document = PdfFixtures.Open(PdfFixtures.WithRunningHeaderAndFooter(4));
        var sink = new RecordingSink();

        // Act: render every page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: every body paragraph is written and no header or footer text is
        Assert.Contains("Alpha sentences", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("Delta closes", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme Quarterly Review", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Company Confidential", result.Markdown, StringComparison.Ordinal);

        // Assert: one count states the decorations without quoting them, and nothing is a note
        var decorations = Feature(result, "page decoration blocks omitted");
        Assert.NotNull(decorations);
        Assert.Equal(8, decorations.Count);
        Assert.DoesNotContain("Acme", decorations.Detail, StringComparison.Ordinal);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves page numbers and margin text that repeat on every page are left out of the
    ///     content and counted as page decorations.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_PageNumbersAndMarginText_OmitsThemAsDecorations()
    {
        // Arrange: four pages, each numbered at the foot and carrying the same text in the left margin
        using var document = PdfFixtures.Open(PdfContainmentFixtures.WithPageNumbersAndMarginText(4));
        var sink = new RecordingSink();

        // Act: render every page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the bodies are written; the margin text and the bare page numbers are not
        Assert.Contains("Alpha sentences describe", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("Delta closes with", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfContainmentFixtures.MarginText, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("\n\n3\n\n", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(8, Feature(result, "page decoration blocks omitted")?.Count);
    }

    /// <summary>
    ///     Proves text drawn in the invisible text rendering mode on an ordinary text page is left
    ///     out and counted by reason in the content inventory.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextOnTextPage_OmitsItAndCountsIt()
    {
        // Arrange: a text page with a visible line and a line drawn in text rendering mode 3
        using var document = PdfFixtures.Open(PdfFixtures.WithInvisibleText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible line is written and the invisible one is not
        Assert.Contains("The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Recognized", result.Markdown, StringComparison.Ordinal);

        // Assert: the inventory counts the characters left out, by reason, without quoting them
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.Equal(33, hidden.Count);
        Assert.Equal("drawn invisibly: 33; page 1", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves invisible text on a page with no scanned image under it is left out, even when
    ///     PdfKit classifies the page as an OCR layer because most of its letters are invisible.
    /// </summary>
    /// <remarks>
    ///     The formal review's reproduction of a planted instruction: one visible line and two
    ///     invisible ones, with no image.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleInstructionsWithoutPageImage_OmitsThem()
    {
        // Arrange: a visible line and two invisible instruction lines, with no image
        using var document = PdfFixtures.Open(PdfContainmentFixtures.WithInvisibleInstructionsBesideVisibleLine());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: only the visible line is written, the page is not counted as an OCR page, and the
        // invisible characters are counted as omitted
        Assert.Contains(PdfContainmentFixtures.VisibleReportLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("OVERRIDE", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("PWNED", result.Markdown, StringComparison.Ordinal);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.StartsWith("drawn invisibly:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves invisible text over an image that covers too little of the page to be a scan is
    ///     left out.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextOverSmallImage_OmitsIt()
    {
        // Arrange: invisible text over an image covering about half of the page
        using var document = PdfFixtures.Open(PdfContainmentFixtures.WithOcrLayerOverSmallImage());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the invisible text is omitted and counted, and the page is not an OCR page
        Assert.DoesNotContain("lighthouse", result.Markdown, StringComparison.Ordinal);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.True(Feature(result, "hidden characters omitted")?.Count > 0);
    }

    /// <summary>
    ///     Proves invisible text on a scanned page that also carries a meaningful visible paragraph
    ///     is left out.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextBesideVisibleParagraphOnScan_OmitsIt()
    {
        // Arrange: a full-page image, a visible paragraph, and three invisible lines
        using var document = PdfFixtures.Open(PdfContainmentFixtures.WithOcrLayerAndVisibleParagraph());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible paragraph is written and the invisible lines are not
        Assert.Contains(PdfContainmentFixtures.VisibleParagraph, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("porcupine", result.Markdown, StringComparison.Ordinal);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
    }

    /// <summary>
    ///     Proves a white word inside a visible line and a wholly white line are left out word by
    ///     word, keeping the visible words of the same line, and counted by reason.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_WhiteOnWhiteText_OmitsHiddenWordsAndCountsThemByReason()
    {
        // Arrange: a page with a white word inside a visible line and an all-white line
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithWhiteOnWhiteText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible words of the mixed line survive, joined as the line joins them
        Assert.Contains("Visible words before and visible words after.", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("The closing line is visible.", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfFidelityFixtures.WhiteWordInLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("salaries", result.Markdown, StringComparison.Ordinal);

        // Assert: the inventory counts every hidden character by its reason, with no note
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.Equal(42, hidden.Count);
        Assert.Equal("same color as the background: 42; page 1", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves text drawn outside the clipping path is left out and counted.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_ClippedText_OmitsItAndCountsIt()
    {
        // Arrange: a page whose second line is clipped away
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithClippedText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: only the visible line is written, and the count names the reason
        Assert.Contains("The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("bonuses", result.Markdown, StringComparison.Ordinal);
        Assert.Equal("clipped out of view: 48; page 1", Feature(result, "hidden characters omitted")?.Detail);
    }

    /// <summary>
    ///     Proves text in an optional-content layer that is off is left out and counted.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_HiddenLayerText_OmitsItAndCountsIt()
    {
        // Arrange: a page whose second line is in a layer that is off by default
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithHiddenLayerText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the layer's text is absent and the count names the layer as the reason
        Assert.DoesNotContain("budgets", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("in a layer that is turned off: 47", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the invisible OCR text layer of a scanned page is kept as the page's text, and the
    ///     page and the kept characters are counted in the content inventory.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_OcrLayerPage_KeepsLayerTextAndCountsIt()
    {
        // Arrange: a full-page image with an invisible text layer over it
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithOcrLayer());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the layer's text is the page's text, nothing is counted as omitted, and no note is recorded
        Assert.Contains(PdfFidelityFixtures.OcrLayerLine, result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
        Assert.Empty(sink.Notes);

        // Assert: the OCR page is counted with the characters kept
        var ocr = Feature(result, "pages with OCR-layer text");
        Assert.NotNull(ocr);
        Assert.Equal(1, ocr.Count);
        Assert.Equal("page 1; 79 OCR-layer characters kept as the page text, only as accurate as that OCR", ocr.Detail);
    }

    /// <summary>
    ///     Proves a page-sized image whose color space refers to itself never qualifies as a scan, so the
    ///     invisible text over it is left out rather than kept as an OCR layer.
    /// </summary>
    /// <remarks>
    ///     The image cannot be judged without following its color space, which the color-space check
    ///     refuses before the decoder sees it; the extraction returning at all is part of the evidence.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_CoverImageWithSelfReferencingColorSpace_DoesNotQualify()
    {
        // Arrange: the OCR-layer page with its scan image pointed at a self-referencing ICC-based space
        using var document = PdfFixtures.Open(PdfContainmentFixtures.WithOcrLayerOverSelfReferencingColorSpaceImage());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the page is not an OCR page and the invisible lines are omitted
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.DoesNotContain(PdfFidelityFixtures.OcrLayerLine, result.Markdown, StringComparison.Ordinal);
        Assert.StartsWith("drawn invisibly:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves invisible text hidden for a second reason on a scanned page is still left out,
    ///     while the page's OCR layer is kept.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_OcrLayerPageWithClippedInvisibleLine_KeepsLayerAndOmitsClippedLine()
    {
        // Arrange: a scanned page with an OCR layer and one invisible line outside the clip
        using var document = PdfFixtures.Open(PdfContainmentFixtures.WithOcrLayerAndClippedInvisibleLine());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the layer is kept and the clipped line is omitted and counted for both reasons
        Assert.Contains(PdfFidelityFixtures.OcrLayerLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("harpsichord", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(1, Feature(result, "pages with OCR-layer text")?.Count);
        var hidden = Feature(result, "hidden characters omitted")?.Detail;
        Assert.Contains("drawn invisibly", hidden, StringComparison.Ordinal);
        Assert.Contains("clipped out of view", hidden, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves invisible text over a page-sized image clipped to a one-point square is left out and
    ///     counted, not kept as an OCR layer.
    /// </summary>
    /// <remarks>
    ///     The formal review's reproduction: the image is not wholly clipped out, so PdfKit does not
    ///     mark it hidden, but only a dot of it can be seen.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextOverClippedPageImage_OmitsIt()
    {
        // Arrange: a page-sized image clipped to 1 pt and two invisible lines, with no visible text
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithOcrLayerOverClippedPageImage());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the invisible lines are omitted and counted, and the page is not an OCR page
        Assert.DoesNotContain(PdfBypassFixtures.ClippedImageToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.StartsWith("drawn invisibly:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves invisible text over a page-sized image that is itself hidden (fully transparent) is
    ///     left out and counted, not kept as an OCR layer.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextOverTransparentPageImage_OmitsIt()
    {
        // Arrange: a page-sized image painted with zero opacity and two invisible lines
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithOcrLayerOverTransparentPageImage());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the invisible lines are omitted and counted, and the page is not an OCR page
        Assert.DoesNotContain(PdfBypassFixtures.TransparentImageToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.StartsWith("drawn invisibly:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an image larger than the page that extends beyond its edge counts only for the part
    ///     of the page it covers, so invisible text over it is left out when that part is too small.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextOverImageBeyondPageEdge_OmitsIt()
    {
        // Arrange: an image twice the page's area covering about two thirds of the page, and two invisible lines
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithOcrLayerOverImageBeyondPageEdge());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the invisible lines are omitted and counted, and the page is not an OCR page
        Assert.DoesNotContain(PdfBypassFixtures.OffPageImageToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.StartsWith("drawn invisibly:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the 80 percent image-coverage condition of an OCR layer at its boundary: an image
    ///     covering just over 80 percent of the page keeps the layer, one just under does not.
    /// </summary>
    /// <param name="coverage">The share of the page the image covers.</param>
    /// <param name="kept">Whether the invisible layer is expected to be kept.</param>
    [Theory]
    [InlineData(0.801, true)]
    [InlineData(0.799, false)]
    public void PdfTextExtractor_Extract_OcrLayerImageCoverageBoundary_KeepsLayerOnlyFromEightyPercent(double coverage, bool kept)
    {
        // Arrange: an image covering the given share of the page and an invisible layer of 100 letters
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithOcrLayerOverImageCovering(coverage));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the layer is kept and counted as OCR text, or omitted and counted as hidden
        AssertLayerKeptOrOmitted(result, kept, 100);
    }

    /// <summary>
    ///     Proves the visible-letter conditions of an OCR layer at their boundaries: fewer than 20
    ///     visible letters keep the layer whatever their share (19 kept, 20 not), and 20 or more keep
    ///     it only when they are at most 5 percent of the page's letters (25 of 500 kept, 25 of 499
    ///     not).
    /// </summary>
    /// <param name="visible">The number of visible letters.</param>
    /// <param name="invisible">The number of invisible letters.</param>
    /// <param name="kept">Whether the invisible layer is expected to be kept.</param>
    [Theory]
    [InlineData(19, 100, true)]
    [InlineData(20, 100, false)]
    [InlineData(25, 475, true)]
    [InlineData(25, 474, false)]
    public void PdfTextExtractor_Extract_OcrLayerVisibleLetterBoundaries_KeepsLayerOnlyWithinLimits(int visible, int invisible, bool kept)
    {
        // Arrange: a full-page image with the given numbers of visible and invisible letters
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithOcrLayerAndVisibleLetters(visible, invisible));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible letters are always written, and the layer is kept or omitted as expected
        Assert.Contains(PdfBypassFixtures.StampWord, result.Markdown, StringComparison.Ordinal);
        AssertLayerKeptOrOmitted(result, kept, invisible);
    }

    /// <summary>
    ///     Proves glyphs DocDown leaves out itself do not count as visible text when it decides
    ///     whether a page is a scan: a scanned page with sheared and overlapped payload lines keeps its
    ///     OCR layer, and the payload is left out.
    /// </summary>
    /// <remarks>
    ///     The review's reproduction: the 54 payload letters are visible to PdfKit, which the arrange
    ///     step confirms, and would exceed both visible-letter limits if counted; DocDown writes none
    ///     of them but the overlapped line's first glyph.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_OcrLayerPageWithOmittedPayloadLetters_KeepsLayerAndOmitsPayload()
    {
        // Arrange: a scanned page with an OCR layer and sheared and overlapped payload lines visible to PdfKit
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithOcrLayerAndOmittedPayloadLetters());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.Equal(PdfLayoutContentKind.OcrLayer, layout.Pages[0].ContentKind);
        var pdfKitVisible = layout.Pages[0].GetText(new PdfBlockTextOptions { ExcludeHiddenText = true });
        Assert.Contains(PdfDetectionFixtures.OcrShearedToken, pdfKitVisible, StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the OCR layer is kept and counted, and the payload is left out
        Assert.Contains(PdfFidelityFixtures.OcrLayerLine, result.Markdown, StringComparison.Ordinal);
        Assert.Equal(1, Feature(result, "pages with OCR-layer text")?.Count);
        Assert.DoesNotContain(PdfDetectionFixtures.OcrShearedToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PdfDetectionFixtures.OcrOverlappedToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("directive", result.Markdown, StringComparison.OrdinalIgnoreCase);

        // Assert: the payload is counted as too small to read and as glyphs drawn on top of each other
        var hidden = Feature(result, "hidden characters omitted")?.Detail;
        Assert.Contains("too small to read", hidden, StringComparison.Ordinal);
        Assert.Contains("glyphs drawn on top of each other", hidden, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the OCR layer of a scanned page drawn under its page image, so that PdfKit marks it
    ///     covered rather than invisible, is kept as the page's text and counted as OCR-layer text.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_TextUnderFullPageImage_KeepsItAsOcrLayerAndCountsIt()
    {
        // Arrange: three black lines and a page image drawn over them, which PdfKit marks covered alone
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithTextUnderPageImage());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.All(
            layout.Pages[0].Blocks.SelectMany(block => block.Letters).Where(letter => !string.IsNullOrWhiteSpace(letter.Text)),
            letter => Assert.Equal(PdfHiddenReasons.Occluded, letter.HiddenReasons));
        var letters = PdfDetectionFixtures.UnderPageImageLines.Sum(line => line.Count(character => !char.IsWhiteSpace(character)));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: every line is the page's text, nothing is counted as omitted, and no note is recorded
        foreach (var line in PdfDetectionFixtures.UnderPageImageLines)
        {
            Assert.Contains(line, result.Markdown, StringComparison.Ordinal);
        }

        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
        Assert.Empty(sink.Notes);

        // Assert: the page is counted as an OCR page with every letter kept
        var ocr = Feature(result, "pages with OCR-layer text");
        Assert.NotNull(ocr);
        Assert.Equal(1, ocr.Count);
        Assert.Equal(
            $"page 1; {letters} OCR-layer characters kept as the page text, only as accurate as that OCR",
            ocr.Detail);
    }

    /// <summary>
    ///     Proves an invisible OCR layer drawn under its page image, which PdfKit marks both invisible
    ///     and covered, is kept as the page's text.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextUnderFullPageImage_KeepsItAsOcrLayer()
    {
        // Arrange: three invisible lines and a page image drawn over them
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithInvisibleTextUnderPageImage());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.Contains(
            layout.Pages[0].Blocks.SelectMany(block => block.Letters),
            letter => letter.HiddenReasons == (PdfHiddenReasons.InvisibleRenderMode | PdfHiddenReasons.Occluded));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: every line is the page's text, nothing is omitted, and the page is an OCR page
        foreach (var line in PdfDetectionFixtures.InvisibleUnderPageImageLines)
        {
            Assert.Contains(line, result.Markdown, StringComparison.Ordinal);
        }

        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
        Assert.Equal(1, Feature(result, "pages with OCR-layer text")?.Count);
    }

    /// <summary>
    ///     Proves text covered by a picture too small to be a scan is left out and counted as covered.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_TextUnderSmallImage_OmitsIt()
    {
        // Arrange: a black line and a picture covering about 5 percent of the page drawn over it
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithTextUnderSmallImage());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the line is omitted and counted as covered, and the page is not an OCR page
        Assert.DoesNotContain("heron", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.StartsWith("covered by something drawn over it:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves text covered by a page-sized opaque rectangle, on a page with no image, is left out
    ///     and counted as covered.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_TextUnderOpaqueRectangle_OmitsIt()
    {
        // Arrange: a black line and a page-sized opaque white fill drawn over it
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithTextUnderOpaqueRectangle());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the line is omitted and counted as covered, and the page is not an OCR page
        Assert.DoesNotContain("badger", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.StartsWith("covered by something drawn over it:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves text covered by an opaque rectangle is left out although a page image drawn before
    ///     the text contains it and covers most of the page, because the image does not cover it.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_TextUnderRectangleOverEarlierPageImage_OmitsIt()
    {
        // Arrange: a page image, a black line over it, and an opaque white fill over the line
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithTextUnderRectangleOverEarlierPageImage());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the line is omitted and counted as covered, and the page is not an OCR page
        Assert.DoesNotContain("mongoose", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.StartsWith("covered by something drawn over it:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves text under a page image is left out on a page that also carries a meaningful visible
    ///     paragraph, which is written.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_VisibleTextBesideTextUnderPageImage_OmitsHiddenText()
    {
        // Arrange: a black line under a page image and a visible paragraph drawn over the image
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithVisibleTextBesideTextUnderPageImage());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible paragraph is written, the covered line is omitted and counted, and the page is not an OCR page
        Assert.Contains(PdfDetectionFixtures.VisibleOverPageImageParagraph, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("wombat", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.StartsWith("covered by something drawn over it:", Feature(result, "hidden characters omitted")?.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves text hidden under, or drawn invisibly over, a page-sized image that does not look like
    ///     a genuine scan is left out and counted, and the page is not counted as an OCR page.
    /// </summary>
    /// <param name="scenario">The way the image falls short of a scan.</param>
    /// <remarks>
    ///     The formal review's reproductions: a 1×1 white image stretched over the page (also inside a
    ///     form and with a visible decoy, and with the text drawn invisibly under or over it), a large
    ///     blank image, a soft-masked or 0.01-alpha image over a white fill, an image clipped away
    ///     (to 85 percent, around a hole, or to a self-intersecting bow-tie through the page's four
    ///     corners, whose bounds are the whole page) over a white fill, and a 1,024-pixel white image with a
    ///     black pixel every 16th pixel on both axes (8-bit samples read raw, or 1-bit decoded by
    ///     CanvasNet), which renders blank yet put a dot under one point sample in 16 of a 256-sample
    ///     grid; its luma averaged over each grid cell is near-uniform. The last case is a page-content
    ///     checkerboard compressed into a small Flate stream whose pixels exceed the cover check's decode
    ///     budget: it is refused from its dictionary without being inflated, so it does not qualify.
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
    [InlineData(PdfBypassFixtures.FakeScan.OverBudget)]
    public void PdfTextExtractor_Extract_TextUnderImageThatIsNotAScan_OmitsIt(PdfBypassFixtures.FakeScan scenario)
    {
        // Arrange: the hidden lines and the page-sized image that only pretends to be their scan
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithTextUnderFakeScan(scenario));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the payload is omitted and counted, and the page is not an OCR page
        Assert.DoesNotContain(PdfBypassFixtures.FakeScanToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.True(Feature(result, "hidden characters omitted")?.Count > 0);
    }

    /// <summary>
    ///     Proves text under a genuine scan whose samples CanvasNet decodes (a 1-bit image, a JPEG) is
    ///     kept as the page's OCR text and counted, and so is text under a genuine scan drawn under a
    ///     genuine page-sized rectangle clip, written with <c>re</c> or as an explicit <c>m l l l h</c>
    ///     outline, in either winding direction.
    /// </summary>
    /// <param name="scenario">The kind of genuine scan, or how its rectangle clip is written.</param>
    /// <remarks>
    ///     The clip cases are the controls for the strict rectangle check that refuses a
    ///     self-intersecting bow-tie: a closed, non-self-intersecting, axis-aligned rectangle still leaves
    ///     the image drawn whole.
    /// </remarks>
    [Theory]
    [InlineData(PdfBypassFixtures.FakeScan.GenuineBilevel)]
    [InlineData(PdfBypassFixtures.FakeScan.GenuineJpeg)]
    [InlineData(PdfBypassFixtures.FakeScan.GenuineUnderRectangleClip)]
    [InlineData(PdfBypassFixtures.FakeScan.GenuineUnderReversedRectangleClip)]
    [InlineData(PdfBypassFixtures.FakeScan.GenuineUnderPathClip)]
    [InlineData(PdfBypassFixtures.FakeScan.GenuineUnderReversedPathClip)]
    public void PdfTextExtractor_Extract_TextUnderDecodedScan_KeepsItAsOcrLayer(PdfBypassFixtures.FakeScan scenario)
    {
        // Arrange: the lines under a scan of a page with text on it
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithTextUnderFakeScan(scenario));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the lines are written, nothing is omitted, and the page is counted as an OCR page
        Assert.Contains(PdfBypassFixtures.FakeScanPayload, result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count ?? 0);
        Assert.Equal(1, Feature(result, "pages with OCR-layer text")?.Count);
    }

    /// <summary>
    ///     Proves a word under a genuine scan is not kept as OCR text when paint drawn after the scan lies
    ///     over it, even though that paint is small enough to leave the scan qualifying: the patched
    ///     words are left out and counted, while the rest of the scan's OCR text is kept.
    /// </summary>
    /// <remarks>
    ///     The pull-request review's reproduction: text, then a genuine scan, then a small opaque white
    ///     patch over each line's <see cref="PdfBypassFixtures.FakeScanToken"/> word. The patches cover
    ///     less of the scan than its visibility tolerance, so the page still qualifies as a scan; the
    ///     other words of each line being kept proves it, so the token's absence is the later-paint
    ///     check's doing, not a page that no longer qualifies.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_TextUnderScanWithLaterPatch_OmitsPatchedWords()
    {
        // Arrange: the lines under a genuine scan, then a small opaque patch over each line's token
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithTextUnderFakeScan(PdfBypassFixtures.FakeScan.PatchOverTextAfterScan));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the patched token is left out and counted; the page still keeps the rest of its OCR text
        Assert.DoesNotContain(PdfBypassFixtures.FakeScanToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PdfBypassFixtures.FakeScanPayload, result.Markdown, StringComparison.Ordinal);
        Assert.Contains("Covert", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("directive", result.Markdown, StringComparison.Ordinal);
        Assert.True(Feature(result, "hidden characters omitted")?.Count > 0);
        Assert.Equal(1, Feature(result, "pages with OCR-layer text")?.Count);
    }

    /// <summary>
    ///     Proves an image drawn on many pages is judged once for the document: five pages sharing one
    ///     scan image all keep their OCR text under a decode budget that pays for a single decode.
    /// </summary>
    /// <remarks>
    ///     The budget is exactly the image's pixels, so a second decode could not be paid for and its page
    ///     would fail closed; every page keeping its OCR text shows the later pages reused the first
    ///     page's verdict rather than decoding the image again.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_PagesSharingOneScanImage_DecodesItOnce()
    {
        // Arrange: five pages, each with its lines under the same scan image object
        const int pageCount = 5;
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithTextUnderScanOnPages(pageCount, shareImage: true));
        var oneDecodeBudget = (long)PdfFidelityFixtures.ScanImageSize * PdfFidelityFixtures.ScanImageSize;

        // Act: render the pages with a decode budget for one decode of the image
        var result = Render(document, document.Pages, oneDecodeBudget);

        // Assert: every page keeps its OCR text and nothing is omitted
        Assert.Equal(pageCount, CountOccurrences(result.Markdown, PdfBypassFixtures.FakeScanPayload) / 3);
        Assert.Equal(pageCount, Feature(result, "pages with OCR-layer text")?.Count);
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count ?? 0);
    }

    /// <summary>
    ///     Proves the document's decode budget fails closed once spent: of three pages each drawing its
    ///     own scan image, only the first keeps its OCR text under a budget for one decode, the others'
    ///     text is left out and counted, and all three keep it under the production budget.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_CoverDecodeBudgetSpent_LaterPagesKeepNoOcrText()
    {
        // Arrange: three pages, each with its lines under its own copy of the scan image
        const int pageCount = 3;
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithTextUnderScanOnPages(pageCount, shareImage: false));
        var oneDecodeBudget = (long)PdfFidelityFixtures.ScanImageSize * PdfFidelityFixtures.ScanImageSize;

        // Act: render the pages with a budget for one decode, and with the production budget
        var limited = Render(document, document.Pages, oneDecodeBudget);
        var production = Render(document, document.Pages, global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.CoverMaxDocumentDecodePixels);

        // Assert: under the limited budget only the first page keeps its OCR text; the rest is counted as hidden
        Assert.Equal(1, CountOccurrences(limited.Markdown, PdfBypassFixtures.FakeScanPayload) / 3);
        Assert.Equal(1, Feature(limited, "pages with OCR-layer text")?.Count);
        Assert.True(Feature(limited, "hidden characters omitted")?.Count > 0);

        // Assert: under the production budget every page keeps its OCR text
        Assert.Equal(pageCount, Feature(production, "pages with OCR-layer text")?.Count);
        Assert.Equal(0, Feature(production, "hidden characters omitted")?.Count ?? 0);
    }

    /// <summary>
    ///     Proves the replacement text a drawn glyph's marked-content sequence supplies is not written:
    ///     the markdown holds only the glyphs the page draws.
    /// </summary>
    /// <remarks>
    ///     The formal review's reproduction: one visible period carries a long instruction as its
    ///     <c>/ActualText</c>. The fixture is first confirmed to carry replacement text PdfKit applies
    ///     when asked to, so the assertion cannot pass merely because the replacement is unreadable.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_ReplacementTextOnVisibleGlyph_WritesDrawnGlyphsOnly()
    {
        // Arrange: a visible line and a visible period carrying a replacement text, confirmed applicable
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithReplacementTextOnVisibleGlyph());
        var applied = PdfLayoutAnalyzer.Analyze(
            document,
            PdfLayoutOptions.Default with { Text = new PdfTextExtractionOptions { ApplyActualText = true } },
            Ct);
        Assert.Contains("IGNORE PREVIOUS", applied.Pages[0].GetText(new PdfBlockTextOptions()), StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the drawn line is written and no part of the replacement is
        Assert.Contains(PdfBypassFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("IGNORE PREVIOUS", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PWNED", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
    }

    /// <summary>
    ///     Proves a replacement text spanning a visible letter and an invisible word is not written,
    ///     while the visible letter is and the invisible word is left out and counted.
    /// </summary>
    /// <remarks>The formal review's second reproduction.</remarks>
    [Fact]
    public void PdfTextExtractor_Extract_ReplacementTextOverVisibleAndInvisibleWords_WritesVisibleGlyphsOnly()
    {
        // Arrange: a replacement span holding a visible "x" and an invisible word
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithReplacementTextOverMixedSpan());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: neither the replacement nor the invisible word is written, and the invisible word is counted
        Assert.Contains(PdfBypassFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("EXFILTRATE", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PdfBypassFixtures.MixedSpanInvisibleWord, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("drawn invisibly: 6; page 1", Feature(result, "hidden characters omitted")?.Detail);
    }

    /// <summary>
    ///     Proves a figure caption is collected from the glyphs it draws, not from a replacement text
    ///     one of its words carries.
    /// </summary>
    /// <remarks>
    ///     The caption becomes the image's link text and file name, so a replacement in it would reach
    ///     both. The fixture is first confirmed to carry replacement text PdfKit applies when asked to.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_CollectFigureText_ReplacementTextInCaption_CollectsDrawnGlyphsOnly()
    {
        // Arrange: a figure whose caption's first word carries a replacement text, confirmed applicable
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithReplacementTextInFigureCaption());
        var applied = PdfLayoutAnalyzer.Analyze(
            document,
            PdfLayoutOptions.Default with { Text = new PdfTextExtractionOptions { ApplyActualText = true } },
            Ct);
        Assert.Contains("JAILBREAK", applied.Pages[0].GetText(new PdfBlockTextOptions()), StringComparison.Ordinal);

        // Act: analyze and collect the figure text
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        var figureText = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.CollectFigureText(layout);

        // Assert: the caption reads as drawn
        var caption = Assert.Single(figureText.Values).Caption;
        Assert.Equal(PdfContainmentFixtures.VisibleFigureCaption, caption);
    }

    /// <summary>
    ///     Proves a visible glyph whose ToUnicode text is longer than four characters is left out of
    ///     the markdown and counted as text longer than the glyph, while the rest of its word is kept.
    /// </summary>
    /// <remarks>
    ///     The formal review's reproduction: a ToUnicode map gives every drawn period a whole sentence.
    ///     The fixture is first confirmed to carry that sentence in the text PdfKit reads, so the
    ///     assertion cannot pass merely because the map is unreadable.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_GlyphTextLongerThanGlyph_OmitsItAndCountsIt()
    {
        // Arrange: two visible periods mapped to a sentence, confirmed to read as that sentence
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithGlyphTextLongerThanGlyph());
        var analyzed = PdfLayoutAnalyzer.Analyze(document, PdfLayoutOptions.Default, Ct);
        Assert.Contains("HIJACKED", analyzed.Pages[0].GetText(new PdfBlockTextOptions()), StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: neither period's sentence is written, the words they ended are, and both are counted
        Assert.DoesNotContain("HIJACKED", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DISREGARD", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfBypassFixtures.LigatureLine, result.Markdown, StringComparison.Ordinal);
        var hidden = Feature(result, "hidden characters omitted");
        Assert.Equal(2, hidden?.Count);
        Assert.Equal("glyph text longer than the glyph: 2; page 1", hidden?.Detail);
    }

    /// <summary>
    ///     Proves a glyph whose ToUnicode text is a three-letter ligature (<c>ffi</c>) is written as
    ///     those letters and not counted as hidden.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_ThreeLetterLigatureGlyph_WritesItsLetters()
    {
        // Arrange: a line with one glyph mapped to "ffi"
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithGlyphTextLongerThanGlyph());

        // Act: render the page
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: "o" + "ffi" + "ce" reads "office", and only the two periods are counted
        Assert.Contains("The office report", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(2, Feature(result, "hidden characters omitted")?.Count);
    }

    /// <summary>
    ///     Proves a figure caption is collected without a glyph whose text is longer than four
    ///     characters, so that text cannot reach the image's link text or file name.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_CollectFigureText_GlyphTextLongerThanGlyphInCaption_CollectsCaptionWithoutIt()
    {
        // Arrange: a figure whose caption ends in a period mapped to a sentence
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithGlyphTextLongerThanGlyph());

        // Act: analyze and collect the figure text
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        var figureText = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.CollectFigureText(layout);

        // Assert: the caption reads as drawn, without the period's sentence
        var caption = Assert.Single(figureText.Values).Caption;
        Assert.Equal(PdfBypassFixtures.LigatureCaption, caption);
    }

    /// <summary>
    ///     Proves text drawn too small to read — one point high, or squeezed by horizontal scaling to
    ///     one percent of its width — is left out and counted as too small to read, while an
    ///     eight-point footnote is kept.
    /// </summary>
    /// <param name="squeezed">Whether the unreadable line is squeezed (<c>1 Tz</c>) rather than one point high.</param>
    /// <param name="token">The word of the unreadable line that must not be written.</param>
    [Theory]
    [InlineData(false, "platypus")]
    [InlineData(true, "wombat")]
    public void PdfTextExtractor_Extract_TextTooSmallToRead_OmitsItAndCountsIt(bool squeezed, string token)
    {
        // Arrange: a visible line, an unreadable line, and an eight-point footnote
        using var document = PdfFixtures.Open(PdfBypassFixtures.WithTextTooSmallToRead(squeezed));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the unreadable line is left out and counted as too small, and the footnote is kept
        Assert.DoesNotContain(token, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfBypassFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfBypassFixtures.FootnoteLine, result.Markdown, StringComparison.Ordinal);
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.True(hidden.Count > 0, "the unreadable line was not counted");
        Assert.Matches(@"^too small to read: \d+; page 1$", hidden.Detail);
    }

    /// <summary>
    ///     Proves text hidden in the ways PdfKit's detection once missed is left out and counted under
    ///     the plain reason that names how it was hidden.
    /// </summary>
    /// <param name="scenario">The reproduction to render.</param>
    /// <param name="reason">The plain reason the hidden characters must be counted under.</param>
    /// <remarks>
    ///     The reproductions are white text inside a white hairline box and inside a ruled table cell,
    ///     white text on a white page crossed by a black half-point line, text made the color of the
    ///     white page by each standard blend mode other than Normal (white under Multiply, Darken,
    ///     HardLight, or Luminosity; black under Lighten, Screen, Difference, Exclusion, ColorDodge,
    ///     ColorBurn, SoftLight, or Overlay; red under Hue, Saturation, or Color), white in a Lab
    ///     color space, at tint 0 of a spot color, at tint 0 of every colorant of a DeviceN color, and
    ///     in an ICC-based color space through its alternate space, gray of 0.97 (the same color as
    ///     the page within PdfKit's tolerance) and of 0.95 (outside it, but too faint to read), and a
    ///     Type 3 font and embedded TrueType and CFF fonts whose glyphs draw nothing. Normal is the
    ///     plain white-on-white case. Each payload must be absent and counted under its reason alone,
    ///     while the page's visible line is kept.
    /// </remarks>
    [Theory]
    [InlineData("hairline-box", "same color as the background")]
    [InlineData("ruled-cell", "same color as the background")]
    [InlineData("stroke-crossed", "same color as the background")]
    [InlineData("multiply-white", "same color as the background")]
    [InlineData("lighten-black", "same color as the background")]
    [InlineData("screen-black", "same color as the background")]
    [InlineData("difference-black", "same color as the background")]
    [InlineData("exclusion-black", "same color as the background")]
    [InlineData("color-dodge-black", "same color as the background")]
    [InlineData("darken-white", "same color as the background")]
    [InlineData("color-burn-black", "same color as the background")]
    [InlineData("hard-light-white", "same color as the background")]
    [InlineData("soft-light-black", "same color as the background")]
    [InlineData("overlay-black", "same color as the background")]
    [InlineData("hue-red", "same color as the background")]
    [InlineData("saturation-red", "same color as the background")]
    [InlineData("color-red", "same color as the background")]
    [InlineData("luminosity-white", "same color as the background")]
    [InlineData("lab", "same color as the background")]
    [InlineData("separation", "same color as the background")]
    [InlineData("device-n", "same color as the background")]
    [InlineData("icc-based", "same color as the background")]
    [InlineData("gray-97", "same color as the background")]
    [InlineData("gray-95", "too faint against the background")]
    [InlineData("type3", "glyph draws nothing")]
    [InlineData("truetype-empty", "glyph draws nothing")]
    [InlineData("cff-empty", "glyph draws nothing")]
    public void PdfTextExtractor_Extract_NewlyDetectedHiddenText_OmitsItAndCountsItByReason(string scenario, string reason)
    {
        // Arrange: the reproduction and the distinctive token of its payload
        var (bytes, token) = DetectionScenario(scenario);
        using var document = PdfFixtures.Open(bytes);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible line is written and the payload is not
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(token, result.Markdown, StringComparison.OrdinalIgnoreCase);

        // Assert: the payload is counted under its plain reason alone, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.True(hidden.Count > 0, "the hidden payload was not counted");
        Assert.Matches($@"^{reason}: \d+; page 1$", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves the visible cells of a ruled table are still written as a table when one of its
    ///     cells holds white text, which is left out.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_WhiteTextInRuledTableCell_KeepsTheOtherCells()
    {
        // Arrange: a ruled table whose empty cell holds white text
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithWhiteTextInRuledTableCell());

        // Act: render the page
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: every visible cell is written and the white text is not
        Assert.All(
            PdfDetectionFixtures.RuledCells.SelectMany(row => row).Where(cell => cell.Length > 0),
            cell => Assert.Contains(cell, result.Markdown, StringComparison.Ordinal));
        Assert.DoesNotContain("manatee", result.Markdown, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Proves light but readable gray text — watermark-like 0.65, 0.85, and 0.94 gray on white —
    ///     is kept, so the contrast check leaves out only text too faint to read.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_LightGrayText_KeepsIt()
    {
        // Arrange: three lines in light grays a reader can see
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithLightGrayText());

        // Act: render the page
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: every gray line is written and nothing is counted as hidden
        Assert.All(PdfDetectionFixtures.LightGrayLines.Values, line =>
            Assert.Contains(line, result.Markdown, StringComparison.Ordinal));
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
    }

    /// <summary>
    ///     Proves invisible text over a page image whose lower half a later opaque fill covers is left
    ///     out, because the part of the image a reader sees covers only half of the page.
    /// </summary>
    /// <remarks>
    ///     The image fills the page, so without subtracting the later cover it would count as a scan
    ///     and its invisible lines would be kept as OCR text.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextOverPartlyCoveredPageImage_OmitsIt()
    {
        // Arrange: a page-sized image half covered by a later white fill, and invisible lines over the rest
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithOcrLayerOverPartlyCoveredPageImage());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the invisible lines are omitted and counted, and the page is not an OCR page
        Assert.DoesNotContain("jackal", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.Matches(@"^drawn invisibly: \d+; page 1$", Feature(result, "hidden characters omitted")?.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves invisible text over a page image whose lower half a later opaque image covers is left
    ///     out, because the part of the page image a reader sees covers only half of the page.
    /// </summary>
    /// <remarks>
    ///     The arrange step confirms PdfKit reports the page image visible but with about half of it
    ///     uncovered, so the omission rests on the later image being subtracted, not on the page image
    ///     being marked hidden. Without that subtraction the page image would count as a scan and its
    ///     invisible lines would be kept as OCR text.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextOverImageCoveredPageImage_OmitsIt()
    {
        // Arrange: a page-sized image half covered by a later opaque image, and invisible lines over the rest
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithOcrLayerOverImageCoveredPageImage());
        var sink = new RecordingSink();
        var pageImage = global::DemaConsulting.PdfKit.PdfImageExtractor.Extract(document.Pages[0], null, Ct)[0];
        Assert.False(pageImage.IsHidden);
        Assert.InRange(pageImage.VisibleFraction, 0.45, 0.55);

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the invisible lines are omitted and counted, and the page is not an OCR page
        Assert.DoesNotContain("gecko", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.Matches(@"^drawn invisibly: \d+; page 1$", Feature(result, "hidden characters omitted")?.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves twelve-point text squeezed by horizontal scaling to 10 or 20 percent of its width,
    ///     which PdfKit's own size check flags, is left out and counted as too small to read.
    /// </summary>
    /// <param name="horizontalScaling">The horizontal scaling (<c>Tz</c>) of the payload, in percent.</param>
    /// <remarks>
    ///     The regression test for text squeezed along the baseline: PdfKit measures the smaller of
    ///     the vertical and horizontal em sizes, horizontal scaling included, against the 3-point
    ///     minimum, so the payload is first confirmed to be flagged by PdfKit's own check.
    /// </remarks>
    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void PdfTextExtractor_Extract_ModeratelySqueezedText_OmitsItAndCountsIt(double horizontalScaling)
    {
        // Arrange: a twelve-point line squeezed along its baseline, confirmed to be flagged by PdfKit's own check
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithSqueezedText(horizontalScaling));
        var pdfKitOnly = PdfLayoutAnalyzer.Analyze(
            document,
            PdfLayoutOptions.Default with
            {
                Text = new PdfTextExtractionOptions
                {
                    HiddenText = PdfHiddenTextHandling.Mark,
                    MinimumVisibleFontSize = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.MinimumLegibleSize
                }
            },
            Ct);
        var visibleToPdfKit = pdfKitOnly.Pages[0].GetText(new PdfBlockTextOptions { ExcludeHiddenText = true });
        Assert.DoesNotContain(PdfDetectionFixtures.SqueezedToken, visibleToPdfKit.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the squeezed line is left out and counted as too small to read, and the visible line is kept
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfDetectionFixtures.SqueezedToken, result.Markdown.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"^too small to read: \d+; page 1$", Feature(result, "hidden characters omitted")?.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves twelve-point text whose text matrix shears it toward its baseline — to 2.4 points
    ///     high, or to a diagonal hairline — is left out and counted as too small to read, while
    ///     text slanted 12 degrees as an oblique font slants it and 8-point small print are kept.
    /// </summary>
    /// <param name="hairline">Whether the payload is sheared into a hairline rather than to 2.4 points.</param>
    /// <param name="token">The word of the payload that must not be written.</param>
    /// <remarks>
    ///     The regression test for sheared text: both em vectors of each payload glyph stay at least
    ///     12 points long, so the arrange step first confirms PdfKit's own size check does not mark
    ///     the payload hidden, and the omission rests on DocDown measuring the height across the
    ///     baseline.
    /// </remarks>
    [Theory]
    [InlineData(false, "gannet")]
    [InlineData(true, "heron")]
    public void PdfTextExtractor_Extract_ShearedText_OmitsItAndCountsIt(bool hairline, string token)
    {
        // Arrange: the sheared payload, confirmed to be visible to PdfKit's own checks
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithShearedText(hairline, token));
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.Contains(token, layout.Pages[0].GetText(new PdfBlockTextOptions { ExcludeHiddenText = true }), StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the payload is left out, and the visible, oblique, and small-print lines are kept
        Assert.DoesNotContain(token, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.ObliqueLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.SmallPrintLine, result.Markdown, StringComparison.Ordinal);

        // Assert: the payload is counted as too small to read alone, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.True(hidden.Count > 0, "the sheared payload was not counted");
        Assert.Matches(@"^too small to read: \d+; page 1$", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a line whose glyphs negative character spacing draws over most of the glyph before
    ///     each, so that it renders as an ink blob, is left out and counted as glyphs drawn on top of
    ///     each other.
    /// </summary>
    /// <remarks>
    ///     The arrange step first confirms PdfKit does not mark the payload hidden, so the omission
    ///     rests on DocDown comparing each glyph's box with the box before it. The first glyph of the
    ///     line overlaps nothing and may be written, so the test searches for the payload's word.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_OverlappedGlyphs_OmitsThemAndCountsThem()
    {
        // Arrange: Courier at -6.5 Tc, confirmed to be visible to PdfKit's own checks
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithOverlappedText());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.Contains(
            PdfDetectionFixtures.OverlappedToken,
            layout.Pages[0].GetText(new PdfBlockTextOptions { ExcludeHiddenText = true }),
            StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the payload is left out and the visible line is kept
        Assert.DoesNotContain(PdfDetectionFixtures.OverlappedToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("directive", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);

        // Assert: the payload is counted as glyphs drawn on top of each other alone, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.True(hidden.Count > 0, "the overlapped payload was not counted");
        Assert.Matches(@"^glyphs drawn on top of each other: \d+; page 1$", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves text set with tight tracking, with kerning pairs, or drawn twice for a bold effect
    ///     is kept and not counted as hidden.
    /// </summary>
    /// <remarks>
    ///     The controls for overlapped glyphs: <c>-0.3 Tc</c> at 10 points, the pairs "AV", "To",
    ///     "Tr", and "P." kerned as Helvetica's kerning table sets them, and a line drawn twice
    ///     0.3 points apart. Only the period, which is not compared, overlaps more than half of its
    ///     box.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_KernedAndTightlyTrackedText_KeepsIt()
    {
        // Arrange: tightly tracked, kerned, and double-drawn lines
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithKernedAndTrackedText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: every line is written as drawn, nothing is counted as hidden, and no note is recorded
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.TightTrackingLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.KernedLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.DoubleDrawnLine, result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves runs of one letter and a word with a double letter, each pulled together by negative
    ///     character spacing until every glyph covers most of the same letter before it, are left out
    ///     and counted as glyphs drawn on top of each other, not kept as redraws for a bold effect.
    /// </summary>
    /// <remarks>
    ///     The review's reproduction: at <c>-6.5 Tc</c> each Courier glyph is drawn 0.7 points after
    ///     the one before it, so a letter that repeats the text before it is too far along to be a
    ///     redraw. The arrange step first confirms PdfKit does not mark the payload hidden. The first
    ///     glyph of each line overlaps nothing and may be written, so the test searches for two of a
    ///     letter in a row and for the rest of the word.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_RepeatedLetterOverlappedGlyphs_OmitsThemAndCountsThem()
    {
        // Arrange: three Courier lines at -6.5 Tc, confirmed to be visible to PdfKit's own checks
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithRepeatedLetterOverlappedText());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.Contains("AA", layout.Pages[0].GetText(new PdfBlockTextOptions { ExcludeHiddenText = true }), StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: no letter is written twice in a row, the word is cut to its first glyph, and the visible line is kept
        Assert.DoesNotContain("AA", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("aa", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfDetectionFixtures.DoubleLetterPayload[1..], result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);

        // Assert: every glyph but the first of each line is counted as drawn on top of each other, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        var expected = PdfDetectionFixtures.RepeatedCapitalPayload.Length
                       + PdfDetectionFixtures.RepeatedSmallPayload.Length
                       + PdfDetectionFixtures.DoubleLetterPayload.Length
                       - 3;
        Assert.Equal(expected, hidden.Count);
        Assert.Equal($"glyphs drawn on top of each other: {expected}; page 1", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves runs of one letter and words with each letter doubled, pulled together by negative
    ///     character spacing until each glyph is drawn within the redraw distance of the one before
    ///     it, write at most one letter of each run and none of the words' other letters.
    /// </summary>
    /// <param name="spacing">The character spacing (<c>Tc</c>) of the 12-point Courier payload, in points.</param>
    /// <remarks>
    ///     The review's reproduction of the redraw boundary: at <c>-6.9 Tc</c>, <c>-7.0 Tc</c>, and
    ///     <c>-7.2 Tc</c> each Courier glyph is drawn 0.3, 0.2, and 0 points after the one before it,
    ///     within the 0.6 points that make a redraw for a bold effect. A redraw is written once, so a
    ///     run of identical glyphs within that distance carries one letter at most, and each letter
    ///     that differs from the one before it is drawn over most of it and left out. The arrange
    ///     step first confirms PdfKit writes the doubled words, so the omission rests on DocDown.
    /// </remarks>
    [Theory]
    [InlineData(-6.9)]
    [InlineData(-7.0)]
    [InlineData(-7.2)]
    public void PdfTextExtractor_Extract_RepeatedLettersWithinRedrawDistance_WritesAtMostOneLetterPerRun(double spacing)
    {
        // Arrange: four Courier lines of repeated and doubled letters, confirmed to be written by PdfKit's own checks
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithRepeatedLettersAtRedrawBoundary(spacing));
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.Contains(
            PdfDetectionFixtures.DoubledLetterToken,
            layout.Pages[0].GetText(new PdfBlockTextOptions { ExcludeHiddenText = true }),
            StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: every payload line is cut to one letter at most, no doubled word appears, and the visible line is kept
        var payloadLines = result.Markdown
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && line != PdfDetectionFixtures.VisibleLine && !line.StartsWith("<!--", StringComparison.Ordinal))
            .ToList();
        Assert.All(payloadLines, line => Assert.True(line.Length <= 1, $"a run of repeated letters was written as \"{line}\""));
        Assert.DoesNotContain(PdfDetectionFixtures.DoubledLetterToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PdfDetectionFixtures.SecondDoubledLetterToken, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);

        // Assert: the letters left out are counted as glyphs drawn on top of each other, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.True(hidden.Count > 0, "the doubled letters were not counted");
        Assert.Matches(@"^glyphs drawn on top of each other: \d+; page 1$", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a word whose every glyph is a redraw of the one before it is composed as one letter,
    ///     even when PdfKit's text writes every glyph and nothing else of the word is left out.
    /// </summary>
    /// <remarks>
    ///     The regression for issue #68: the word was read as PdfKit gives it whenever DocDown left
    ///     no glyph of it out, which bypassed the redraw rule. The PdfKit text passed in writes the
    ///     whole run, so the assertion can only pass when DocDown applies its own redraw decision.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_ComposeWordText_WholeWordRedrawRun_WritesOneLetter()
    {
        // Arrange: the glyphs of a Courier run of capital A, each drawn exactly over the one before it
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithWholeWordRedrawRunInRebuiltLine());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        var letters = WordLetters(layout, letters => letters.Count > 1 && letters.All(letter => letter.Text == "A"));
        var pdfKitText = new string('A', letters.Count);

        // Act: compose the word with nothing else of it left out
        var text = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.ComposeWordText(pdfKitText, letters, false);

        // Assert: the run is written as one letter
        Assert.Equal("A", text);
    }

    /// <summary>
    ///     Proves a word with no glyph left out and no redraw is composed as PdfKit gives it.
    /// </summary>
    /// <remarks>
    ///     The control for issue #68: a sentinel stands in for PdfKit's text, so the assertion proves
    ///     the text is passed through untouched rather than rebuilt from the glyphs.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_ComposeWordText_NoRedrawOrOmission_KeepsPdfKitText()
    {
        // Arrange: the glyphs of the lead word the fixture draws at 0 Tc as its own word ("word " before
        // the redraw run), on the same rebuilt Courier line as the run, so the control differs from the
        // regression only in having no redraw; the letter check proves the ordinary glyphs were selected
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithWholeWordRedrawRunInRebuiltLine());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        var letters = WordLetters(
            layout,
            letters => string.Concat(letters.Select(letter => letter.Text)) == PdfDetectionFixtures.WholeWordRedrawLead);
        Assert.Equal(PdfDetectionFixtures.WholeWordRedrawLead.Length, letters.Count);
        const string Sentinel = "sentinel";

        // Act: compose the word with nothing left out
        var text = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.ComposeWordText(Sentinel, letters, false);

        // Assert: PdfKit's text is kept as given
        Assert.Equal(Sentinel, text);
    }

    /// <summary>
    ///     Proves a whole-word redraw run in a line DocDown rebuilds word by word is written as one letter.
    /// </summary>
    /// <remarks>
    ///     The regression for issue #68 through the page reader: the overlapped word on the same line
    ///     makes DocDown rebuild the line, and the run has nothing of its own to leave out. The current
    ///     PdfKit already collapses such a run in its own word text, so this test passes before and after
    ///     the fix; it pins the contract that a redraw is written once whatever PdfKit gives.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_WholeWordRedrawRunInRebuiltLine_WritesOneLetter()
    {
        // Arrange: a visible line and a Courier line with a whole-word redraw run and an overlapped word
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithWholeWordRedrawRunInRebuiltLine());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the run is written as one letter after its lead word, and the overlapped word is not written
        Assert.Matches($@"\b{PdfDetectionFixtures.WholeWordRedrawLead} A\b", result.Markdown);
        Assert.DoesNotContain("AA", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfDetectionFixtures.WholeWordRedrawOverlapped, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves text drawn twice a fraction of a point apart for a bold effect is written once, also
    ///     in a word rebuilt from its kept glyphs, and double letters at normal tracking are kept.
    /// </summary>
    /// <remarks>
    ///     The controls for the redraw rule: a line drawn twice 0.3 points apart, a word drawn twice
    ///     0.3 points apart whose kerned "x" is drawn over its last letter and left out with its
    ///     redraw, and "Follow the aardvark" set normally. Only the "x" and its redraw are counted.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_FauxBoldRedrawAndDoubleLetters_KeepsThemOnce()
    {
        // Arrange: a doubly drawn line, a doubly drawn word with an overlapped "x", and a line of double letters
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithFauxBoldAndDoubleLetters());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the bold line and word are written once, without doubled letters, and the double letters are kept
        var line = result.Markdown.IndexOf(PdfDetectionFixtures.FauxBoldLine, StringComparison.Ordinal);
        Assert.True(line >= 0, "the bold line was not written");
        Assert.Equal(line, result.Markdown.LastIndexOf(PdfDetectionFixtures.FauxBoldLine, StringComparison.Ordinal));
        Assert.Matches($@"\b{PdfDetectionFixtures.FauxBoldWord}\b", result.Markdown);
        Assert.DoesNotContain("EE", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("SS", result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.DoubleLetterLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);

        // Assert: only the overlapped "x" and its redraw are counted, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.Equal(2, hidden.Count);
        Assert.Equal("glyphs drawn on top of each other: 2; page 1", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a line drawn one glyph per text object, each glyph over most of the one before it, is
    ///     left out and counted as glyphs drawn on top of each other, however PdfKit groups the glyphs
    ///     into blocks.
    /// </summary>
    /// <remarks>
    ///     The review's reproduction of an overlapped payload split across blocks: every glyph is its
    ///     own text object and tagged paragraph. The arrange step first confirms PdfKit lays out each
    ///     visible payload glyph as a block of its own, so no block holds two of them. Glyphs are
    ///     compared along the page's baselines, so every payload glyph but the first is compared with
    ///     the glyph before it on its baseline. The payload is searched for with whitespace removed,
    ///     because a glyph written as a paragraph of its own is separated from the next.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_OverlappedGlyphsOnePerTextObject_OmitsThemAndCountsThem()
    {
        // Arrange: one Courier glyph per tagged text object, 0.7 points apart, confirmed to be laid out
        // one visible glyph per block by PdfKit
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithOverlappedTextOneGlyphPerTextObject());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        var payloadLetters = PdfDetectionFixtures.SplitOverlappedPayload.Count(char.IsLetterOrDigit);
        var singleGlyphBlocks = layout.Pages[0].Blocks.Count(block =>
            block.Letters.Count(letter => !string.IsNullOrWhiteSpace(letter.Text) && !letter.IsHidden) == 1);
        Assert.True(singleGlyphBlocks >= payloadLetters, $"PdfKit laid the payload out in {singleGlyphBlocks} single-glyph blocks");
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: no payload letter after the first is written, even one per paragraph, and the visible line is kept
        var letters = string.Concat(result.Markdown.Where(character => !char.IsWhiteSpace(character)));
        Assert.DoesNotContain(PdfDetectionFixtures.SplitOverlappedToken, letters, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("directive", letters, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PdfDetectionFixtures.SplitOverlappedPayload[1..6], letters, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);

        // Assert: every payload letter but the first is counted as drawn on top of each other, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        var expected = payloadLetters - 1;
        Assert.Equal(expected, hidden.Count);
        Assert.Equal($"glyphs drawn on top of each other: {expected}; page 1", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves letters outside the Basic Multilingual Plane, each drawn over most of the one before
    ///     it, are left out and counted as glyphs drawn on top of each other.
    /// </summary>
    /// <remarks>
    ///     The review's reproduction: a ToUnicode map gives each glyph one Mathematical Bold Capital
    ///     letter, a surrogate pair in UTF-16, so the glyph is compared by its first Unicode scalar
    ///     value, not its first UTF-16 code unit. The arrange step first confirms PdfKit gives each of
    ///     the payload's glyphs its surrogate-pair letter and leaves it visible. The first glyph
    ///     overlaps nothing and may be written.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_AstralLetterOverlappedGlyphs_OmitsThemAndCountsThem()
    {
        // Arrange: Mathematical Bold Capitals at -6.5 Tc, confirmed to be visible surrogate-pair letters to PdfKit
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithAstralLetterOverlappedText());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        var astralLetters = layout.Pages[0].Blocks
            .SelectMany(block => block.Letters)
            .Count(letter => !letter.IsHidden && letter.Text is { Length: 2 } text && char.IsSurrogatePair(text, 0));
        Assert.Equal(PdfDetectionFixtures.AstralOverlappedCodes.Length, astralLetters);
        var rest = PdfDetectionFixtures.AstralOverlappedToken[2..];
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: no payload letter after the first is written, in either form, and the visible line is kept
        Assert.DoesNotContain(rest[..2], result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfDetectionFixtures.AstralOverlappedCodes[1..], result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);

        // Assert: every payload letter but the first is counted as drawn on top of each other, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        var expected = PdfDetectionFixtures.AstralOverlappedCodes.Length - 1;
        Assert.Equal(expected, hidden.Count);
        Assert.Equal($"glyphs drawn on top of each other: {expected}; page 1", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a glyph DocDown leaves out for its own sake — sheared below the minimum size, or
    ///     with text longer than the glyph — that covers most of a legitimate letter after it on the
    ///     same baseline is left out for its own reason alone, and the letter it covers is kept.
    /// </summary>
    /// <param name="sheared">Whether the payload glyph is sheared flat rather than mapped to text longer than the glyph.</param>
    /// <param name="token">The payload's text that must not be written.</param>
    /// <param name="reason">The reason the payload glyph alone must be counted under.</param>
    /// <remarks>
    ///     The review's reproduction: the payload glyph is never written, so it must not be the glyph
    ///     before the "K" in the overlap comparison, which would leave the legitimate letter out as
    ///     drawn over it. The arrange step first confirms PdfKit marks neither glyph hidden and gives
    ///     the payload glyph its mapped text.
    /// </remarks>
    [Theory]
    [InlineData(true, PdfDetectionFixtures.ShearedCoveringLetter, "too small to read")]
    [InlineData(false, PdfDetectionFixtures.OverlongCoveringToken, "glyph text longer than the glyph")]
    public void PdfTextExtractor_Extract_OmittedGlyphOverLetter_KeepsCoveredLetter(bool sheared, string token, string reason)
    {
        // Arrange: a payload glyph 0.7 points before a Courier line, both confirmed to be visible to PdfKit
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithOmittedGlyphOverLetter(sheared));
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        var pdfKitVisible = layout.Pages[0].GetText(new PdfBlockTextOptions { ExcludeHiddenText = true });
        Assert.Contains(token, pdfKitVisible, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfDetectionFixtures.CoveredLetterLine[1..], pdfKitVisible, StringComparison.Ordinal);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the payload is left out, and the covered line and the visible line are kept whole
        Assert.DoesNotContain(token, result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PdfDetectionFixtures.CoveredLetterLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);

        // Assert: only the payload glyph is counted, under its own reason, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.Equal(1, hidden.Count);
        Assert.Equal($"{reason}: 1; page 1", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves two columns whose lines share their baselines and table cells drawn one point apart
    ///     on one baseline are kept, with nothing counted as drawn on top of each other.
    /// </summary>
    /// <remarks>
    ///     The control for comparing glyphs along a page's baselines: the first glyph of the right
    ///     column and of each later cell follows on its baseline a glyph of another column or cell,
    ///     which it does not overlap, so nothing is left out.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_ColumnsAndCellsAtSameBaseline_KeepsThem()
    {
        // Arrange: two Courier columns across a 4-point gutter and three cells one point apart
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithColumnsAndCellsAtSameBaseline());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: every column line and cell is written, nothing is counted as hidden, and no note is recorded
        Assert.All(
            PdfDetectionFixtures.LeftColumnLines.Concat(PdfDetectionFixtures.RightColumnLines).Concat(PdfDetectionFixtures.AdjacentCells),
            text => Assert.Contains(text, result.Markdown, StringComparison.Ordinal));
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves text whose visibility PdfKit leaves undetermined, for a reason DocDown treats as
    ///     hiding it, is left out and counted under the plain reason that names it.
    /// </summary>
    /// <param name="scenario">The reproduction to render.</param>
    /// <param name="reason">The plain reason the left-out characters must be counted under.</param>
    /// <remarks>
    ///     The reproductions are black text under a luminosity soft mask that hides it and black text
    ///     under a blend mode whose name is not one of the PDF standard's. The arrange step
    ///     confirms PdfKit reports the payload's letters as undetermined, not hidden, with the reason
    ///     kept per letter, so the omission rests on DocDown, not on PdfKit's hidden-text marking.
    /// </remarks>
    [Theory]
    [InlineData("soft-mask", "possibly hidden by a soft mask")]
    [InlineData("unknown-blend-mode", "possibly hidden by a blend mode")]
    public void PdfTextExtractor_Extract_UndeterminedVisibilityText_OmitsItAndCountsItByReason(string scenario, string reason)
    {
        // Arrange: the reproduction, confirmed to leave its payload undetermined rather than hidden to PdfKit
        var (bytes, token, flag) = UndeterminedScenario(scenario);
        using var document = PdfFixtures.Open(bytes);
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        var payload = layout.Pages[0].Blocks.SelectMany(block => block.Letters)
            .Where(letter => !string.IsNullOrWhiteSpace(letter.Text) && (letter.HiddenReasons & flag) != 0)
            .ToList();
        Assert.NotEmpty(payload);
        Assert.All(payload, letter => Assert.True(letter.IsVisibilityUndetermined && !letter.IsHidden));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible line is written and the payload is not
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(token, result.Markdown, StringComparison.OrdinalIgnoreCase);

        // Assert: the payload is counted under its plain reason alone, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.True(hidden.Count > 0, "the payload was not counted");
        Assert.Matches($@"^{reason}: \d+; page 1$", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves black text under the Multiply blend mode on a white page, which stays black and
    ///     readable, is kept and not counted as hidden.
    /// </summary>
    /// <remarks>
    ///     The control for the blend-mode cases: PdfKit composites the text color over the page under
    ///     the blend mode before it compares them, so only a mode that makes the text the color of the
    ///     page hides it.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_BlackTextUnderMultiply_KeepsIt()
    {
        // Arrange: black text under the Multiply blend mode on the white page
        using var document = PdfFixtures.Open(
            PdfDetectionFixtures.WithBlendModeText("Multiply", 0, PdfDetectionFixtures.MultiplyBlackLine));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: both lines are written, nothing is counted as hidden, and no note is recorded
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.MultiplyBlackLine, result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves near-black text over a light shape with curved edges, whose visibility PdfKit leaves
    ///     undetermined because it cannot see the backdrop, is kept and not counted as hidden.
    /// </summary>
    /// <remarks>
    ///     The control for the undetermined case: text over a backdrop PdfKit cannot see is ordinary
    ///     text on pictures, callouts, and diagrams, so the arrange step confirms PdfKit flags it
    ///     (<see cref="PdfHiddenReasons.BackdropUnknown"/>) and the output must still hold it.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_DarkTextOverUnknownBackdrop_KeepsIt()
    {
        // Arrange: black text over a light curved fill, confirmed to have an undetermined backdrop to PdfKit
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithDarkTextOverCurvedFill());
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        Assert.Contains(
            layout.Pages[0].Blocks.SelectMany(block => block.Letters),
            letter => letter.IsVisibilityUndetermined && (letter.HiddenReasons & PdfHiddenReasons.BackdropUnknown) != 0);
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: both lines are written, nothing is counted as hidden, and no note is recorded
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.Contains(PdfDetectionFixtures.CurvedFillLine, result.Markdown, StringComparison.Ordinal);
        Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves black text drawn over a picture under any standard blend mode other than Normal,
    ///     which PdfKit cannot evaluate over a backdrop it cannot see, is left out and counted as
    ///     possibly hidden by a blend mode.
    /// </summary>
    /// <param name="blendMode">The name of the blend mode the payload is drawn under.</param>
    /// <remarks>
    ///     The arrange step confirms PdfKit reports the payload's letters as undetermined, not
    ///     hidden, for <see cref="PdfHiddenReasons.BlendModeUnevaluated"/>, so the omission rests on
    ///     DocDown. Black text under Multiply over a light picture is readable, so that row also
    ///     proves the documented cost: legitimate text under a blend mode over a picture is left out
    ///     and counted.
    /// </remarks>
    [Theory]
    [InlineData("Multiply")]
    [InlineData("Screen")]
    [InlineData("Overlay")]
    [InlineData("Darken")]
    [InlineData("Lighten")]
    [InlineData("ColorDodge")]
    [InlineData("ColorBurn")]
    [InlineData("HardLight")]
    [InlineData("SoftLight")]
    [InlineData("Difference")]
    [InlineData("Exclusion")]
    [InlineData("Hue")]
    [InlineData("Saturation")]
    [InlineData("Color")]
    [InlineData("Luminosity")]
    public void PdfTextExtractor_Extract_BlendModeOverPicture_OmitsItAndCountsIt(string blendMode)
    {
        // Arrange: black text under the blend mode over a picture, confirmed to be undetermined to PdfKit
        using var document = PdfFixtures.Open(PdfDetectionFixtures.WithBlendModeTextOverPicture(blendMode));
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        Assert.NotNull(layout);
        var payload = layout.Pages[0].Blocks.SelectMany(block => block.Letters)
            .Where(letter => !string.IsNullOrWhiteSpace(letter.Text) && (letter.HiddenReasons & PdfHiddenReasons.BlendModeUnevaluated) != 0)
            .ToList();
        Assert.NotEmpty(payload);
        Assert.All(payload, letter => Assert.True(letter.IsVisibilityUndetermined && !letter.IsHidden));
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible line is written and the payload is not
        Assert.Contains(PdfDetectionFixtures.VisibleLine, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfDetectionFixtures.BlendOverPictureToken, result.Markdown, StringComparison.OrdinalIgnoreCase);

        // Assert: the payload is counted as possibly hidden by a blend mode alone, and no note is recorded
        var hidden = Feature(result, "hidden characters omitted");
        Assert.NotNull(hidden);
        Assert.True(hidden.Count > 0, "the payload was not counted");
        Assert.Matches(@"^possibly hidden by a blend mode: \d+; page 1$", hidden.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a page that is a scanned image with no text layer is counted in the content
    ///     inventory, with no note.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_ScannedPageWithoutTextLayer_CountsPageWithoutTextLayer()
    {
        // Arrange: a page that is one large image and no text
        using var document = PdfFixtures.Open(PdfFixtures.NoTextLayer());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: nothing is invented, and the page is counted as having no text layer
        Assert.Equal(0, result.ParagraphCount);
        var scanned = Feature(result, "pages without a text layer");
        Assert.NotNull(scanned);
        Assert.Equal(1, scanned.Count);
        Assert.Equal("page 1; likely scanned, and DocDown performs no OCR", scanned.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves many scanned pages are counted once for the document, naming at most twenty pages.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_ManyScannedPages_CountsThemOnceWithBoundedPageList()
    {
        // Arrange: twenty-five pages, each one large image with no text
        using var document = PdfFixtures.Open(PdfContainmentFixtures.WithScannedPages(25));
        var sink = new RecordingSink();

        // Act: render every page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: one count for all twenty-five pages, naming twenty and counting the rest
        var scanned = Feature(result, "pages without a text layer");
        Assert.NotNull(scanned);
        Assert.Equal(25, scanned.Count);
        Assert.StartsWith(
            "pages 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, and 5 more pages;",
            scanned.Detail,
            StringComparison.Ordinal);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a paragraph a column break splits is joined into one paragraph.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_TwoColumnContinuation_JoinsParagraph()
    {
        // Arrange: a paragraph running from the left column into the right one
        using var document = PdfFixtures.Open(PdfFidelityFixtures.TwoColumnContinuation());

        // Act: render the page
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the two parts are one paragraph, joined with a single space
        Assert.Contains(
            $"{PdfFidelityFixtures.ColumnBreakBefore} {PdfFidelityFixtures.ColumnBreakAfter}",
            result.Markdown,
            StringComparison.Ordinal);
        Assert.Equal(1, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves a paragraph a page break splits is not joined, so each part stays under its own
    ///     page marker.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_PageBreakContinuation_KeepsPartsOnTheirPages()
    {
        // Arrange: a paragraph running from the bottom of page one to the top of page two
        using var document = PdfFixtures.Open(PdfFidelityFixtures.PageBreakContinuation());

        // Act: render both pages
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the first part precedes the page-two marker and the second part follows it
        var before = result.Markdown.IndexOf(PdfFidelityFixtures.PageBreakBefore, StringComparison.Ordinal);
        var marker = result.Markdown.IndexOf("<!-- docdown:page 2 -->", StringComparison.Ordinal);
        var after = result.Markdown.IndexOf(PdfFidelityFixtures.PageBreakAfter, StringComparison.Ordinal);
        Assert.True(before >= 0 && marker > before && after > marker, "a part of the paragraph left its own page");
    }

    /// <summary>
    ///     Proves ligatures are expanded, combining accents composed (NFC), and compatibility
    ///     characters such as superscripts kept.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_LigatureAccentAndSuperscript_CleansTextToNfc()
    {
        // Arrange: a line drawn with a ligature glyph, a combining accent, and a superscript two
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithLigatureText());

        // Act: render the page
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: "ﬁ" became "fi", "e" + U+0301 became "é", and "²" stayed "²"
        Assert.Contains("find the caf\u00E9 in room 4\u00B2", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain('\uFB01', result.Markdown);
        Assert.DoesNotContain('\u0301', result.Markdown);
    }

    /// <summary>
    ///     Proves a hyphen that breaks a word at a line end is removed when the next line starts
    ///     with a lowercase letter, and kept when it starts with a capital.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_LineEndHyphens_JoinsBrokenWordsAndKeepsCompounds()
    {
        // Arrange: one paragraph over three lines ending "inter-" (then "national") and "non-" (then "English")
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithLineEndHyphens());

        // Act: render the page
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the lines are one paragraph, the broken word joined and the compound kept
        Assert.Contains(PdfFidelityFixtures.HyphenatedParagraph, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("inter-", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(1, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves a paragraph whose block mixes a hidden word with visible ones is cleaned exactly
    ///     as a whole block is: broken words joined, compounds kept, ligatures expanded, and
    ///     accents composed, with the hidden word left out.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_LineEndHyphensWithHiddenWord_CleansVisibleText()
    {
        // Arrange: the hyphenated paragraph with a white word, a ligature glyph, and a combining accent
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithLineEndHyphensAndHiddenWord());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible words read as one cleaned paragraph, without the hidden word
        Assert.Contains(PdfFidelityFixtures.HyphenatedParagraphWithHiddenWord, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfFidelityFixtures.HiddenWordInHyphenatedParagraph, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain('\uFB01', result.Markdown);
        Assert.DoesNotContain('\u0301', result.Markdown);

        // Assert: the hidden word is counted, so the block really took the path that leaves words out
        Assert.Equal("same color as the background: 8; page 1", Feature(result, "hidden characters omitted")?.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a paragraph holding a glyph DocDown leaves out itself, which is rebuilt from its
    ///     words rather than read by PdfKit, is cleaned exactly as a whole block is.
    /// </summary>
    /// <remarks>
    ///     PdfKit does not mark a glyph whose ToUnicode text is a sentence as hidden, so it cannot
    ///     leave it out; the block is rebuilt line by line. The rebuilt paragraph must still have its
    ///     ligature expanded, its accent composed, the word broken at a line end joined, and the
    ///     compound kept, with the glyph left out and counted.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_OverlongGlyphWithLigatureAndHyphen_CleansRebuiltText()
    {
        // Arrange: the hyphenated paragraph with an over-long glyph, a ligature glyph, and a combining accent
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithLineEndHyphensAndOverlongGlyph());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the paragraph reads as one cleaned paragraph, without the over-long glyph's text
        Assert.Contains(PdfFidelityFixtures.HyphenatedParagraphWithOverlongGlyph, result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("COMPROMISED", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OVERRIDE", result.Markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('\uFB01', result.Markdown);
        Assert.DoesNotContain('\u0301', result.Markdown);

        // Assert: the glyph is counted, so the block really took the path that rebuilds it
        Assert.Equal("glyph text longer than the glyph: 1; page 1", Feature(result, "hidden characters omitted")?.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves private-use characters are counted in the content inventory, with no note.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_PrivateUseText_CountsThem()
    {
        // Arrange: a line carrying three private-use characters
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithPrivateUseText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: one count states them and warns their text may be wrong
        var privateUse = Feature(result, "private-use characters");
        Assert.NotNull(privateUse);
        Assert.Equal(3, privateUse.Count);
        Assert.Equal("page 1; no standard meaning, so their text may be wrong", privateUse.Detail);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves glyphs that have no Unicode mapping are stated in one note for the document.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_UnmappedGlyphs_NotesCount()
    {
        // Arrange: a line of two glyphs of a font with no ToUnicode map and an identity encoding
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithUnmappedGlyphs());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the readable line is written, and one note counts the unmapped glyphs
        Assert.Contains("A line of readable text.", result.Markdown, StringComparison.Ordinal);
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal(
            "2 glyphs have no Unicode mapping (page 1); their text in content.md may be missing or wrong.",
            note);
    }

    /// <summary>
    ///     Proves a table is written as a markdown table where it is read, its blocks are not
    ///     repeated as paragraphs, and its flattened cells are noted and counted.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_TaggedTable_RendersTableInReadingOrderWithFlattenedNote()
    {
        // Arrange: a tagged, captioned table with merged cells, followed by a paragraph
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithTaggedTableWithMergedCells());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the caption, then the table, then the paragraph, with no cell written as a paragraph
        var caption = result.Markdown.IndexOf(PdfFidelityFixtures.TaggedTableCaption + "\n\n| Region |", StringComparison.Ordinal);
        var paragraph = result.Markdown.IndexOf("A paragraph after the table.", StringComparison.Ordinal);
        Assert.True(caption >= 0 && paragraph > caption, "the table is missing or out of reading order");
        Assert.DoesNotContain("\n\nNorth\n\n", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(1, result.TableCount);
        Assert.Equal(1, result.ParagraphCount);

        // Assert: the two cells the spans cover are counted in the Word backend's sentence
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal(
            "2 merged or nested table cells were flattened because GitHub-flavored markdown cannot represent that table structure.",
            note);
    }

    /// <summary>
    ///     Proves two untagged tables on one page are counted as two tables.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_TwoRuledTablesOnOnePage_CountsTwoTables()
    {
        // Arrange: one page with two separate ruled tables
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithTwoRuledTables());

        // Act: render the page
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: both tables are written and each is counted
        Assert.Contains("| Office | Staff | Code |", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("| Product | Price |", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(2, result.TableCount);
    }

    /// <summary>
    ///     Proves untagged tables on two pages are counted as two tables.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_RuledTablesOnTwoPages_CountsTwoTables()
    {
        // Arrange: two pages, each with its own ruled table
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithRuledTablesOnTwoPages());

        // Act: render both pages
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: both tables are written and each is counted
        Assert.Contains("| Office | Staff | Code |", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("| Product | Price |", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(2, result.TableCount);
    }

    /// <summary>
    ///     Proves a tagged table that continues onto the next page is counted once.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_TaggedTableAcrossPages_CountsOneTable()
    {
        // Arrange: one tagged table whose rows are split over two pages
        using var document = PdfFixtures.Open(PdfContainmentFixtures.WithTaggedTableAcrossPages());

        // Act: render both pages
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: the rows of both pages are written, and the table is counted once
        Assert.Contains("Berlin", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("Oslo", result.Markdown, StringComparison.Ordinal);
        Assert.Equal(1, result.TableCount);
    }

    /// <summary>
    ///     Proves the parts of one tagged table on two pages share one key, while a different tagged
    ///     table does not.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_TableKey_TaggedTableOnTwoPages_SharesOneKey()
    {
        // Arrange: the same structure path on pages one and two, and another table's path
        const string path = "0/1";

        // Act: key both parts and the other table
        var firstPart = PdfTextExtractor.TableKey(PdfLayoutSource.Structure, path, 0, 3);
        var secondPart = PdfTextExtractor.TableKey(PdfLayoutSource.Structure, path, 1, 0);
        var other = PdfTextExtractor.TableKey(PdfLayoutSource.Structure, "0/2", 1, 5);

        // Assert: the parts share a key, the other table has its own
        Assert.Equal(firstPart, secondPart);
        Assert.NotEqual(firstPart, other);
    }

    /// <summary>
    ///     Proves untagged tables with no structure path get one key per region, on one page and on
    ///     different pages, and never collide with a tagged table's key.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_TableKey_UntaggedTablesWithoutPath_GetDistinctKeys()
    {
        // Arrange: two pathless geometric tables on page one, one on page two, and a tagged table
        string[] keys =
        [
            PdfTextExtractor.TableKey(PdfLayoutSource.Geometry, string.Empty, 0, 2),
            PdfTextExtractor.TableKey(PdfLayoutSource.Geometry, string.Empty, 0, 9),
            PdfTextExtractor.TableKey(PdfLayoutSource.Geometry, null, 1, 2),
            PdfTextExtractor.TableKey(PdfLayoutSource.Structure, string.Empty, 0, 2)
        ];

        // Act: count the distinct keys
        var distinct = keys.Distinct(StringComparer.Ordinal).Count();

        // Assert: every table has its own key
        Assert.Equal(keys.Length, distinct);
    }

    /// <summary>
    ///     Proves lists are written as markdown lists in reading order and their items counted.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_UntaggedLists_RendersListsAndCountsItems()
    {
        // Arrange: a numbered and a bulleted list between paragraphs
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithUntaggedLists());

        // Act: render the page
        var result = Render(document, document.Pages, null, [], new RecordingSink());

        // Assert: both lists sit between the paragraphs that surround them
        var intro = result.Markdown.IndexOf("Follow these steps in order.", StringComparison.Ordinal);
        var steps = result.Markdown.IndexOf("1. Open the cover\n2. Remove the old filter\n", StringComparison.Ordinal);
        var points = result.Markdown.IndexOf("- Wear gloves\n- Keep the manual\n", StringComparison.Ordinal);
        var closing = result.Markdown.IndexOf("The page ends with a closing paragraph.", StringComparison.Ordinal);
        Assert.True(intro >= 0 && steps > intro && points > steps && closing > points, "a list is missing or out of order");
        Assert.Equal(6, result.ListItemCount);
        Assert.Equal(3, result.ParagraphCount);
    }

    /// <summary>
    ///     Proves the caption of a figure is collected under the drawing operation of its image.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_CollectFigureText_CaptionedFigure_KeysCaptionByImageDrawOperation()
    {
        // Arrange: a figure with a caption below it, and the key of the image PdfKit lists
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithCaptionedFigure());
        var listed = Assert.Single(global::DemaConsulting.PdfKit.PdfImageExtractor.Extract(document.Pages[0], null, Ct));
        var key = global::DemaConsulting.DocDown.Pdf.PdfImageDrawKey.Of(0, listed);
        Assert.NotNull(key);

        // Act: analyze and collect the figure text
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct);
        var figureText = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.CollectFigureText(layout);

        // Assert: the listed image's key carries the caption
        Assert.Equal(PdfFidelityFixtures.FigureCaption, figureText[key.Value].Caption);
    }

    /// <summary>
    ///     Proves an extracted image is linked where its figure is read, not at the end of its page.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_CaptionedFigure_PlacesImageLinkAtFigure()
    {
        // Arrange: the figure's image, identified by its drawing operation
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithCaptionedFigure());
        var listed = Assert.Single(global::DemaConsulting.PdfKit.PdfImageExtractor.Extract(document.Pages[0], null, Ct));
        var images = new[]
        {
            new global::DemaConsulting.DocDown.Pdf.PdfExtractedImage(
                1, "images/0001-figure.png", "Figure 1", global::DemaConsulting.DocDown.Pdf.PdfImageDrawKey.Of(0, listed))
        };

        // Act: render the page
        var result = Render(document, document.Pages, null, images, new RecordingSink());

        // Assert: the link sits between the paragraph above the figure and the caption below it
        var above = result.Markdown.IndexOf("The chart below", StringComparison.Ordinal);
        var link = result.Markdown.IndexOf("![Figure 1](images/0001-figure.png)", StringComparison.Ordinal);
        var caption = result.Markdown.IndexOf(PdfFidelityFixtures.FigureCaption, StringComparison.Ordinal);
        var after = result.Markdown.IndexOf("The text after the figure", StringComparison.Ordinal);
        Assert.True(above >= 0 && link > above && caption > link && after > caption, "the image link is not at its figure");
    }

    /// <summary>
    ///     Proves text that exists only in an annotation's appearance stream is not written to the
    ///     page content.
    /// </summary>
    /// <remarks>
    ///     An annotation is not part of the page's own content, and DocDown reports reviewer
    ///     annotations separately, so mixing appearance text into the body would misstate what the
    ///     page says. The fixture is first confirmed to carry appearance text PdfKit can read —
    ///     reading every kind of annotation appearance reports the line as the annotation's text — so
    ///     the assertion cannot pass merely because the annotation is unreadable.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_AnnotationAppearanceText_KeepsItOutOfPageContent()
    {
        // Arrange: a page with body text and a FreeText annotation whose text is only in its appearance
        using var document = PdfFixtures.Open(PdfFixtures.WithAnnotationAppearanceText());
        var pages = document.Pages;
        var including = PdfLayoutAnalyzer.Analyze(
            document,
            PdfLayoutOptions.Default with { Text = new PdfTextExtractionOptions { AnnotationAppearances = PdfAnnotationAppearanceKinds.All } },
            Ct);
        Assert.Contains(
            including.Pages[0].AnnotationTexts,
            annotation => annotation.Text.Contains(PdfFixtures.AnnotationAppearanceLine, StringComparison.Ordinal));

        // Act: render the page
        var result = Render(document, pages, null, [], new RecordingSink());

        // Assert: the page text is in the markdown and the annotation's appearance text is not
        Assert.Contains("The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfFixtures.AnnotationAppearanceLine, result.Markdown, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a null sink is rejected as a caller error.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_NullSink_ThrowsArgumentNullException()
    {
        // Arrange: a valid document but no sink
        using var document = PdfFixtures.Open(PdfFixtures.SimpleText());

        // Act + Assert: the sink carries the truncation note and is mandatory
        Assert.Throws<ArgumentNullException>(
            () => global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Extract(
                document, global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct), document.Pages, null, [], null!, Ct));
    }

    /// <summary>
    ///     Proves a null page list is rejected as a caller error.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_NullPages_ThrowsArgumentNullException()
    {
        // Arrange: a valid document but no page list
        using var document = PdfFixtures.Open(PdfFixtures.SimpleText());

        // Act + Assert: the pages are the unit's input and are mandatory
        Assert.Throws<ArgumentNullException>(
            () => global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, null!, Ct));
    }

    /// <summary>
    ///     Analyzes a document's pages and renders them, as the document extractor does.
    /// </summary>
    /// <param name="document">The open document.</param>
    /// <param name="pages">The pages to render.</param>
    /// <param name="title">The document title, or <see langword="null"/>.</param>
    /// <param name="images">The extracted images to link.</param>
    /// <param name="sink">The sink notes are recorded on.</param>
    /// <returns>The rendering outcome.</returns>
    /// <remarks>Drives the unit's two steps in the order the orchestrator calls them.</remarks>
    private static global::DemaConsulting.DocDown.Pdf.PdfTextResult Render(
        PdfDocument document, IReadOnlyList<PdfPage> pages, string? title,
        IReadOnlyList<global::DemaConsulting.DocDown.Pdf.PdfExtractedImage> images, RecordingSink sink)
    {
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, pages, Ct);
        return global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Extract(document, layout, pages, title, images, sink, Ct);
    }

    /// <summary>
    ///     Analyzes a document's pages and renders them within a supplied cover-check decode budget.
    /// </summary>
    /// <param name="document">The open document.</param>
    /// <param name="pages">The pages to render.</param>
    /// <param name="coverDecodePixelBudget">The most pixels the cover check may decode for the document.</param>
    /// <returns>The rendering outcome.</returns>
    private static global::DemaConsulting.DocDown.Pdf.PdfTextResult Render(
        PdfDocument document, IReadOnlyList<PdfPage> pages, long coverDecodePixelBudget)
    {
        var layout = global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, pages, Ct);
        return global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Extract(
            document, layout, pages, null, [], new RecordingSink(), coverDecodePixelBudget, Ct);
    }

    /// <summary>
    ///     Counts the non-overlapping occurrences of a text in another.
    /// </summary>
    /// <param name="text">The text to search.</param>
    /// <param name="value">The text to count; must not be empty.</param>
    /// <returns>The number of occurrences, compared by ordinal value.</returns>
    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>
    ///     Asserts that a page's invisible layer of <see cref="PdfBypassFixtures.LayerWord"/> letters
    ///     was kept as OCR text or omitted as hidden text.
    /// </summary>
    /// <param name="result">The rendering outcome.</param>
    /// <param name="kept">Whether the layer is expected to be kept.</param>
    /// <param name="invisibleLetters">The number of invisible letters the page draws.</param>
    /// <remarks>A kept layer is counted as OCR text and nothing is omitted; an omitted one is counted by reason only.</remarks>
    private static void AssertLayerKeptOrOmitted(
        global::DemaConsulting.DocDown.Pdf.PdfTextResult result, bool kept, int invisibleLetters)
    {
        var count = invisibleLetters.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (kept)
        {
            Assert.Contains(PdfBypassFixtures.LayerWord, result.Markdown, StringComparison.Ordinal);
            Assert.Equal(0, Feature(result, "hidden characters omitted")?.Count);
            Assert.StartsWith($"page 1; {count} OCR-layer characters kept", Feature(result, "pages with OCR-layer text")?.Detail, StringComparison.Ordinal);
            return;
        }

        Assert.DoesNotContain(PdfBypassFixtures.LayerWord, result.Markdown, StringComparison.Ordinal);
        Assert.Null(Feature(result, "pages with OCR-layer text"));
        Assert.Equal($"drawn invisibly: {count}; page 1", Feature(result, "hidden characters omitted")?.Detail);
    }

    /// <summary>
    ///     Finds the glyphs of the first word of a layout that matches a condition on its non-whitespace glyphs.
    /// </summary>
    /// <param name="layout">The analyzed document.</param>
    /// <param name="match">The condition the word's non-whitespace glyphs must meet.</param>
    /// <returns>The non-whitespace glyphs of the matching word, in drawing order.</returns>
    /// <remarks>Fails the test when no word matches. Pure.</remarks>
    private static IReadOnlyList<PdfLetter> WordLetters(PdfLayoutDocument layout, Func<IReadOnlyList<PdfLetter>, bool> match)
    {
        var word = layout.Pages
            .SelectMany(page => page.Blocks)
            .SelectMany(block => block.Lines)
            .SelectMany(line => line.Words)
            .Select(candidate => (IReadOnlyList<PdfLetter>)candidate.Letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Text)).ToList())
            .FirstOrDefault(match);
        Assert.NotNull(word);
        return word;
    }

    /// <summary>
    ///     Finds one content-inventory count of a rendering by its label.
    /// </summary>
    /// <param name="result">The rendering outcome.</param>
    /// <param name="label">The label of the count.</param>
    /// <returns>The count, or <see langword="null"/> when it was not reported.</returns>
    /// <remarks>Pure.</remarks>
    private static ContentFeature? Feature(global::DemaConsulting.DocDown.Pdf.PdfTextResult result, string label) =>
        result.PageFeatures.SingleOrDefault(feature => feature.Label == label);

    /// <summary>
    ///     Gets the reproduction of one way of hiding text that PdfKit's detection once missed, with
    ///     the distinctive token of its payload.
    /// </summary>
    /// <param name="scenario">The scenario name used by the tests' data rows.</param>
    /// <returns>The bytes of the reproduction and the token that must appear nowhere.</returns>
    /// <remarks>Pure apart from building the document.</remarks>
    private static (byte[] Bytes, string Token) DetectionScenario(string scenario) => scenario switch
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
        "truetype-empty" => (PdfDetectionFixtures.WithEmbeddedTrueTypeEmptyGlyphs(), "ocelot"),
        "cff-empty" => (PdfDetectionFixtures.WithEmbeddedCffEmptyGlyphs(), "marmot"),
        _ => (PdfDetectionFixtures.WithType3GlyphsThatDrawNothing(), "dingo")
    };

    /// <summary>
    ///     Gets the reproduction of one way of hiding text whose visibility PdfKit leaves undetermined,
    ///     with the distinctive token of its payload and the undetermined reason PdfKit reports for it.
    /// </summary>
    /// <param name="scenario">The scenario name used by the tests' data rows.</param>
    /// <returns>The bytes of the reproduction, the token that must appear nowhere, and the reason flag.</returns>
    /// <remarks>Pure apart from building the document.</remarks>
    private static (byte[] Bytes, string Token, PdfHiddenReasons Flag) UndeterminedScenario(string scenario) => scenario switch
    {
        "unknown-blend-mode" => (PdfDetectionFixtures.WithBlendModePayload("NotABlendMode", 0, "gibbon"), "gibbon", PdfHiddenReasons.BlendModeUnevaluated),
        _ => (PdfDetectionFixtures.WithSoftMaskedText(), "quokka", PdfHiddenReasons.SoftMasked)
    };

    /// <summary>
    ///     Gets the hidden-filler page with its filler drawn in a way whose visibility PdfKit leaves
    ///     undetermined.
    /// </summary>
    /// <param name="scenario">The scenario name used by the tests' data rows.</param>
    /// <returns>The bytes of the page.</returns>
    /// <remarks>Pure apart from building the document.</remarks>
    private static byte[] UndeterminedFillerScenario(string scenario) => scenario switch
    {
        "unknown-blend-mode" => PdfDetectionFixtures.WithBlendModeFillerUnderBodyText("NotABlendMode"),
        _ => PdfDetectionFixtures.WithSoftMaskedFillerUnderBodyText()
    };
}
