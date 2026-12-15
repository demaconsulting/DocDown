using System.Globalization;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.PdfKit;
using DemaConsulting.PdfKit.Layout;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     Turns the glyphs of a PDF page into markdown paragraphs in reading order, taking headings
///     from tagged structure and placing the links to the images extracted from the same page.
/// </summary>
/// <remarks>
///     <para>
///         A PDF stores positioned glyphs, not text: the order they appear in the content stream is
///         the order the producer chose to draw them, which for a two-column page is routinely not
///         the order a human reads them. This unit therefore never renders the raw content-order
///         text. It hands the selected pages to PdfKit's layout analysis
///         (<see cref="PdfLayoutAnalyzer"/>), which groups letters into words, lines, and blocks and
///         orders the blocks as a reader would read them — from the document's tagged structure when
///         that structure is usable, and from the page geometry otherwise — so a multi-column page
///         reads as two sequential columns rather than as interleaved lines.
///     </para>
///     <para>
///         Heading inference is deliberately conservative. A tagged PDF marks its headings, and the
///         levels PdfKit derives from those tags are honored; an untagged PDF — the overwhelmingly
///         common case — yields plain paragraphs rather than headings guessed from font size,
///         because a wrong heading is worse for a downstream consumer than no heading at all.
///     </para>
///     <para>
///         The layout options are pinned explicitly (<see cref="LayoutOptions"/>) so the content
///         contract is visible here rather than inherited from a library default: hidden text is
///         included, annotation appearances are not, regions come from tagged structure only, text is
///         not normalized, and content marked as an artifact stays in the body. Headers, footers,
///         and page numbers PdfKit recognizes as decorations are still written to the page, so the
///         page text is complete. Stateless and thread-safe; the markdown builder lives for the
///         duration of a single call.
///     </para>
/// </remarks>
internal static class PdfTextExtractor
{
    /// <summary>The markdown level an unnumbered heading tag (<c>H</c>) is written at.</summary>
    /// <remarks>
    ///     An unnumbered heading has no declared rank, and the document title already owns level
    ///     one, so it is written one level below.
    /// </remarks>
    private const int UnnumberedHeadingLevel = 2;

    /// <summary>The deepest heading level markdown can express.</summary>
    /// <remarks>A deeper tagged level is clamped here rather than dropped.</remarks>
    private const int DeepestHeadingLevel = 6;

    /// <summary>The maximum number of page numbers named in the truncated-pages note.</summary>
    /// <remarks>
    ///     Bounds the note text for a pathological document while still naming enough pages to be
    ///     actionable; the count stated in the note is always exact.
    /// </remarks>
    private const int MaxNamedPages = 20;

    /// <summary>
    ///     The layout options every analysis starts from; the page selection is applied per call.
    /// </summary>
    /// <remarks>
    ///     Stated in full, even where a value equals PdfKit's default, because these values are the
    ///     content contract of this backend: hidden text is laid out like visible text, annotation
    ///     appearance text is not mixed into the body, tables and lists are not detected from
    ///     geometry, text is not normalized, and <c>/Artifact</c> content stays in the body. Images
    ///     are not turned into figures, because the image links are placed per page from the image
    ///     extractor's results. The hidden-text and annotation-appearance choices belong to PdfKit's
    ///     text-extraction options, which the layout analysis applies while it reads each page; every
    ///     other text-extraction option keeps PdfKit's default.
    /// </remarks>
    private static readonly PdfLayoutOptions LayoutOptions = PdfLayoutOptions.Default with
    {
        RegionDetection = PdfLayoutRegionDetection.Tagged,
        HonorArtifacts = false,
        IncludeImages = false,
        Text = new PdfTextExtractionOptions
        {
            HiddenText = PdfHiddenTextHandling.Include,
            AnnotationAppearances = PdfAnnotationAppearanceKinds.None
        }
    };

    /// <summary>
    ///     Builds the markdown for a document's selected pages.
    /// </summary>
    /// <param name="document">The open document the pages belong to. Must not be null.</param>
    /// <param name="pages">The pages to render, already restricted to any requested range. Must not be null.</param>
    /// <param name="documentTitle">The document title to head the output with, or <see langword="null"/> when unknown.</param>
    /// <param name="images">The images extracted from the same pages, linked under the page they came from. Must not be null.</param>
    /// <param name="sink">The sink a note about pages whose text was cut short is recorded on. Must not be null.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the layout analysis.</param>
    /// <returns>The rendered markdown together with the heading and paragraph counts it emitted.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="document"/>, <paramref name="pages"/>, <paramref name="images"/>, or <paramref name="sink"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     Emits a <c>&lt;!-- docdown:page N --&gt;</c> marker before each page's content, matching the
    ///     marker convention Core passes through untouched, so a consumer can map any passage back to
    ///     its source page. The selected pages are analyzed in one call, which lets PdfKit recognize
    ///     the headers and footers that repeat across them. PdfKit analyzes at most a bounded number
    ///     of letters per page and flags a page it cut short as truncated; the text found before the
    ///     limit is still written, and the truncated pages are named in a plain note so the missing
    ///     remainder is never silent. Side effect: records that note on the sink; otherwise reads only.
    /// </remarks>
    internal static PdfTextResult Extract(
        PdfDocument document, IReadOnlyList<PdfPage> pages, string? documentTitle,
        IReadOnlyList<PdfExtractedImage> images, IExtractionSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(sink);

        var markdown = new StringBuilder();
        var headingCount = 0;
        var paragraphCount = 0;

        // Head the document with its own title when the PDF declares one, so content.md is self-identifying
        if (!string.IsNullOrWhiteSpace(documentTitle))
        {
            markdown.Append("# ").Append(documentTitle.Trim()).Append("\n\n");
        }

        // No selected page means nothing to analyze; a null page list would mean every page to PdfKit
        if (pages.Count == 0)
        {
            return new PdfTextResult(markdown.ToString(), headingCount, paragraphCount);
        }

        var layout = PdfLayoutAnalyzer.Analyze(
            document,
            LayoutOptions with { PageIndexes = pages.Select(page => page.Index).ToArray() },
            cancellationToken);

        var truncatedPages = new List<int>();
        foreach (var page in layout.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pageNumber = page.PageIndex + 1;
            if (page.IsTruncated)
            {
                truncatedPages.Add(pageNumber);
            }

            // Mark the page boundary before its content so passages remain traceable to a source page
            markdown.Append("<!-- docdown:page ")
                .Append(pageNumber.ToString(CultureInfo.InvariantCulture))
                .Append(" -->\n\n");

            var pageCounts = AppendPageText(markdown, page);
            headingCount += pageCounts.HeadingCount;
            paragraphCount += pageCounts.ParagraphCount;
            AppendPageImages(markdown, pageNumber, images);
        }

        ReportTruncatedPagesNote(sink, truncatedPages, pages.Count);
        return new PdfTextResult(markdown.ToString(), headingCount, paragraphCount);
    }

    /// <summary>
    ///     Reports a plain note naming the pages whose text a limit cut short.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="truncatedPages">The 1-based numbers of the pages PdfKit flagged as truncated, in page order.</param>
    /// <param name="selectedPages">The number of pages the extraction walked.</param>
    /// <remarks>
    ///     A page the layout analysis could not read to the end still contributes the text found
    ///     before the limit, so the output looks complete while missing the rest of the page. An
    ///     attempted step that could not complete is exactly what an <see cref="ExtractionNote"/>
    ///     exists to carry. Nothing is reported when no page was truncated. Side effect: records a
    ///     note on the sink.
    /// </remarks>
    private static void ReportTruncatedPagesNote(IExtractionSink sink, List<int> truncatedPages, int selectedPages)
    {
        if (truncatedPages.Count == 0)
        {
            return;
        }

        var named = string.Join(
            ", ",
            truncatedPages.Take(MaxNamedPages).Select(number => number.ToString(CultureInfo.InvariantCulture)));
        var pageList = truncatedPages.Count > MaxNamedPages ? $"{named}, and others" : named;

        sink.ReportNote(new ExtractionNote(
            $"The text of {truncatedPages.Count.ToString(CultureInfo.InvariantCulture)} of "
            + $"{selectedPages.ToString(CultureInfo.InvariantCulture)} selected pages was cut short by a "
            + $"text-extraction limit (pages {pageList}); only the text found before the limit is included."));
    }

    /// <summary>
    ///     Appends one page's text as markdown paragraphs and headings.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="page">The analyzed page to render.</param>
    /// <returns>The number of headings and paragraphs appended for this page.</returns>
    /// <remarks>
    ///     Writes the page's header decorations first, then its body blocks in reading order, then
    ///     every other decoration (footers, page numbers, margin text), so text PdfKit sets apart as
    ///     page furniture still reaches the output in the place a reader meets it. A page with no
    ///     text yields no block and contributes zero counts. Side effect: appends to
    ///     <paramref name="markdown"/>.
    /// </remarks>
    private static PageTextCounts AppendPageText(StringBuilder markdown, PdfLayoutPage page)
    {
        // A page with no text has nothing to render; the caller reports the absence
        if (page.Blocks.Count == 0 && page.Decorations.Count == 0)
        {
            return PageTextCounts.Empty;
        }

        var headingCount = 0;
        var paragraphCount = 0;

        paragraphCount += AppendDecorations(
            markdown, page.Decorations.Where(decoration => decoration.Kind == PdfLayoutDecorationKind.Header));

        foreach (var block in page.Blocks)
        {
            var text = Normalize(block.Text);
            if (text.Length == 0)
            {
                continue;
            }

            // Honor a heading the document itself declared; never guess one from appearance
            if (HeadingLevelOf(block) is { } level)
            {
                markdown.Append('#', level).Append(' ').Append(text).Append("\n\n");
                headingCount++;
                continue;
            }

            markdown.Append(text).Append("\n\n");
            paragraphCount++;
        }

        paragraphCount += AppendDecorations(
            markdown, page.Decorations.Where(decoration => decoration.Kind != PdfLayoutDecorationKind.Header));

        return new PageTextCounts(headingCount, paragraphCount);
    }

    /// <summary>
    ///     Appends the text of page decorations as plain paragraphs.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="decorations">The decorations to append, in the order they are to appear.</param>
    /// <returns>The number of paragraphs appended.</returns>
    /// <remarks>
    ///     Decorations are written as ordinary paragraphs, never as headings, because a running header
    ///     repeats on every page and is not a section of the document. Side effect: appends to
    ///     <paramref name="markdown"/>.
    /// </remarks>
    private static int AppendDecorations(StringBuilder markdown, IEnumerable<PdfLayoutDecoration> decorations)
    {
        var count = 0;
        foreach (var text in decorations.Select(decoration => decoration.Text))
        {
            count += AppendParagraph(markdown, text) ? 1 : 0;
        }

        return count;
    }

    /// <summary>
    ///     Reads the markdown heading level a block's tagged structure declares.
    /// </summary>
    /// <param name="block">The block to inspect.</param>
    /// <returns>The markdown level (1 to 6), or <see langword="null"/> when the block is not a declared heading.</returns>
    /// <remarks>
    ///     PdfKit reports the numbered level of a heading tag (<c>H1</c> to <c>H6</c> and deeper) and
    ///     the structure type of every block of a page laid out from its tags. A numbered level is used
    ///     as is, clamped to markdown's six levels; the unnumbered <c>H</c> tag maps to level two and
    ///     the <c>Title</c> tag to level one. A page laid out from geometry carries neither, so it
    ///     never yields a heading. Pure.
    /// </remarks>
    private static int? HeadingLevelOf(PdfLayoutBlock block)
    {
        if (block.HeadingLevel is { } level && level >= 1)
        {
            return Math.Min(level, DeepestHeadingLevel);
        }

        return block.StructureType?.Value switch
        {
            "H" => UnnumberedHeadingLevel,
            "Title" => 1,
            _ => null
        };
    }

    /// <summary>
    ///     Appends the markdown image links for one page.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="pageNumber">The 1-based page whose images are linked.</param>
    /// <param name="images">All extracted images, filtered here by page.</param>
    /// <remarks>
    ///     Uses the relative paths the sink returned rather than constructing any path, which is what
    ///     keeps every link resolvable and every artifact contained. Side effect: appends to
    ///     <paramref name="markdown"/>.
    /// </remarks>
    private static void AppendPageImages(StringBuilder markdown, int pageNumber, IReadOnlyList<PdfExtractedImage> images)
    {
        foreach (var image in images)
        {
            if (image.PageNumber != pageNumber)
            {
                continue;
            }

            markdown.Append("![").Append(image.Description).Append("](").Append(image.RelativePath).Append(")\n\n");
        }
    }

    /// <summary>
    ///     Appends one paragraph of text, if it has any content.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="text">The paragraph text.</param>
    /// <returns>
    ///     <see langword="true"/> when a non-empty paragraph was appended; otherwise
    ///     <see langword="false"/>.
    /// </returns>
    /// <remarks>Centralizes the blank-line separation markdown paragraphs require. Side effect: appends.</remarks>
    private static bool AppendParagraph(StringBuilder markdown, string text)
    {
        var normalized = Normalize(text);
        if (normalized.Length == 0)
        {
            return false;
        }

        markdown.Append(normalized).Append("\n\n");
        return true;
    }

    /// <summary>
    ///     Collapses a block's internal whitespace into single spaces and trims it.
    /// </summary>
    /// <param name="text">The text to normalize, which may be <see langword="null"/>.</param>
    /// <returns>The normalized text, which may be empty.</returns>
    /// <remarks>
    ///     A block's line breaks come from the page's physical layout, not from the author's
    ///     paragraphing, so preserving them would encode page geometry into the markdown. Pure.
    /// </remarks>
    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}

/// <summary>
///     The text structures appended for one page.
/// </summary>
/// <param name="HeadingCount">The number of markdown headings appended for the page.</param>
/// <param name="ParagraphCount">The number of markdown paragraphs appended for the page.</param>
/// <remarks>
///     Returned from <see cref="PdfTextExtractor.AppendPageText"/> so the caller can report the
///     document inventory from the same walk that rendered the markdown, rather than re-parsing the
///     output. Immutable and thread-safe.
/// </remarks>
internal readonly record struct PageTextCounts(int HeadingCount, int ParagraphCount)
{
    /// <summary>The zero-count instance used for a page that contributed no text.</summary>
    /// <remarks>Named once so a "no text" result states its intent rather than constructing zeros inline.</remarks>
    public static PageTextCounts Empty { get; } = new(0, 0);
}

/// <summary>
///     The outcome of rendering a document's text.
/// </summary>
/// <param name="Markdown">The rendered markdown, which may contain only page markers.</param>
/// <param name="HeadingCount">The number of markdown headings emitted from tagged PDF structure.</param>
/// <param name="ParagraphCount">The number of markdown paragraphs emitted from page text blocks.</param>
/// <remarks>
///     Returned from the text-rendering pass so the extractor can report the content inventory from
///     the same facts that produced <paramref name="Markdown"/>, rather than scanning markdown after
///     the fact. Immutable and thread-safe.
/// </remarks>
internal sealed record PdfTextResult(string Markdown, int HeadingCount, int ParagraphCount);
