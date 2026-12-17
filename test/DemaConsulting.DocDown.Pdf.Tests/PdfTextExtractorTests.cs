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
        Assert.Contains("(pages 1)", note, StringComparison.Ordinal);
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
    ///     Proves an untagged document degrades to plain paragraphs rather than guessed headings.
    /// </summary>
    /// <remarks>
    ///     Untagged PDFs are the overwhelmingly common case. Guessing headings from font size would
    ///     produce a confident structure the document never declared, which is worse for a downstream
    ///     consumer than a flat one — so the fallback is deliberate, and asserted.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_UntaggedDocument_EmitsParagraphsWithoutInventedHeadings()
    {
        // Arrange: an untagged document, confirmed to be laid out from geometry rather than structure
        using var document = PdfFixtures.Open(PdfFixtures.SimpleText());
        var pages = document.Pages;
        var layout = PdfLayoutAnalyzer.Analyze(document, null, Ct);
        Assert.False(layout.IsTagged);
        Assert.Equal(PdfLayoutSource.Geometry, layout.Pages[0].Source);

        // Act: render without a document title, so any heading present must have been inferred
        var result = Render(document, pages, null, [], new RecordingSink());

        // Assert: the text is present but no heading was invented for it
        Assert.Contains("Introduction", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("# Introduction", result.Markdown, StringComparison.Ordinal);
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

        // Assert: the body is written, the artifacts are not, and one note counts them
        Assert.Contains("The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme Confidential Draft", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Printed copies are uncontrolled", result.Markdown, StringComparison.Ordinal);
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal(
            "2 page decoration blocks (running headers, footers, page numbers, and other page furniture) were left out of content.md.",
            note);
    }

    /// <summary>
    ///     Proves running headers and footers recognized as page decorations are left out, with one
    ///     note for the whole document.
    /// </summary>
    /// <remarks>
    ///     Four pages repeat the same header and footer; a note per page would flood the record, so
    ///     the count is stated once, and the decoration text is never quoted.
    /// </remarks>
    [Fact]
    public void PdfTextExtractor_Extract_RunningHeaderAndFooter_OmitsDecorationsWithOneNote()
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

        // Assert: one note counts the decorations without quoting them
        var note = Assert.Single(sink.Notes).Message;
        Assert.StartsWith("8 page decoration blocks", note, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves text drawn in the invisible text rendering mode on an ordinary text page is left
    ///     out, with a page note counting it by reason.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_InvisibleTextOnTextPage_OmitsItWithPageNote()
    {
        // Arrange: a text page with a visible line and a line drawn in text rendering mode 3
        using var document = PdfFixtures.Open(PdfFixtures.WithInvisibleText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the visible line is written and the invisible one is not
        Assert.Contains("The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Recognized", result.Markdown, StringComparison.Ordinal);

        // Assert: one page note counts the characters left out, by reason, without quoting them
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal("Page 1: 33 hidden characters were left out of content.md (drawn invisibly: 33).", note);
    }

    /// <summary>
    ///     Proves a white word inside a visible line and a wholly white line are left out word by
    ///     word, keeping the visible words of the same line.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_WhiteOnWhiteText_OmitsHiddenWordsAndNotesCountByReason()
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

        // Assert: one note counts every hidden character by its reason
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal("Page 1: 42 hidden characters were left out of content.md (same color as the background: 42).", note);
    }

    /// <summary>
    ///     Proves text drawn outside the clipping path is left out with a page note.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_ClippedText_OmitsItWithPageNote()
    {
        // Arrange: a page whose second line is clipped away
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithClippedText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: only the visible line is written, and the note names the reason
        Assert.Contains("The quick brown fox", result.Markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("bonuses", result.Markdown, StringComparison.Ordinal);
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal("Page 1: 48 hidden characters were left out of content.md (clipped out of view: 48).", note);
    }

    /// <summary>
    ///     Proves text in an optional-content layer that is off is left out with a page note.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_HiddenLayerText_OmitsItWithPageNote()
    {
        // Arrange: a page whose second line is in a layer that is off by default
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithHiddenLayerText());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the layer's text is absent and the note names the layer as the reason
        Assert.DoesNotContain("budgets", result.Markdown, StringComparison.Ordinal);
        var note = Assert.Single(sink.Notes).Message;
        Assert.Contains("(in a layer that is turned off: 47)", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the invisible OCR text layer of a scanned page is kept as the page's text, with a
    ///     note saying where it came from.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_OcrLayerPage_KeepsLayerTextWithNote()
    {
        // Arrange: a full-page image with an invisible text layer over it
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithOcrLayer());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: the layer's text is the page's text, and no hidden-text note claims it was left out
        Assert.Contains(PdfFidelityFixtures.OcrLayerLine, result.Markdown, StringComparison.Ordinal);
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal(
            "Page 1: the text in content.md comes from an invisible OCR text layer over a scanned image; its accuracy depends on that OCR.",
            note);
    }

    /// <summary>
    ///     Proves a page that is a scanned image with no text layer gets a note saying so.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_ScannedPageWithoutTextLayer_NotesNoOcr()
    {
        // Arrange: a page that is one large image and no text
        using var document = PdfFixtures.Open(PdfFixtures.NoTextLayer());
        var sink = new RecordingSink();

        // Act: render the page
        var result = Render(document, document.Pages, null, [], sink);

        // Assert: nothing is invented, and one note explains the empty page
        Assert.Equal(0, result.ParagraphCount);
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal(
            "Page 1 appears to be a scanned image with no text layer; DocDown performs no OCR, so content.md has no text for this page.",
            note);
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
    public void PdfTextExtractor_Extract_LineEndHyphensWithHiddenWord_CleansRebuiltText()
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
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal("Page 1: 8 hidden characters were left out of content.md (same color as the background: 8).", note);
    }

    /// <summary>
    ///     Proves a page with private-use characters gets a note counting them.
    /// </summary>
    [Fact]
    public void PdfTextExtractor_Extract_PrivateUseText_NotesCount()
    {
        // Arrange: a line carrying three private-use characters
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithPrivateUseText());
        var sink = new RecordingSink();

        // Act: render the page
        Render(document, document.Pages, null, [], sink);

        // Assert: one note counts them and warns their text may be wrong
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal(
            "Page 1: 3 characters are private-use code points with no standard meaning; their text in content.md may be missing or wrong.",
            note);
    }

    /// <summary>
    ///     Proves a page with glyphs that have no Unicode mapping gets a note counting them.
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
            "Page 1: 2 glyphs have no Unicode mapping; their text in content.md may be missing or wrong.",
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
                global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Analyze(document, document.Pages, Ct), null, [], null!, Ct));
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
        return global::DemaConsulting.DocDown.Pdf.PdfTextExtractor.Extract(layout, title, images, sink, Ct);
    }
}
