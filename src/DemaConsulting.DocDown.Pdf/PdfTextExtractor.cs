using System.Globalization;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.PdfKit;
using DemaConsulting.PdfKit.Layout;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     Turns PdfKit's layout analysis of the selected pages into markdown in reading order —
///     headings, paragraphs, tables, lists, and the links to the images extracted from each page —
///     and records plain notes for every piece of page content it left out or could not read
///     faithfully.
/// </summary>
/// <remarks>
///     <para>
///         A PDF stores positioned glyphs, not text: the order they appear in the content stream is
///         the order the producer chose to draw them, which for a two-column page is routinely not
///         the order a human reads them. This unit therefore never renders the raw content-order
///         text. It hands the selected pages to PdfKit's layout analysis
///         (<see cref="PdfLayoutAnalyzer"/>), which groups letters into words, lines, and blocks,
///         finds the tables, lists, figures, and page decorations, and orders the body as a reader
///         would read it — from the document's tagged structure when that structure is usable, and
///         from the page geometry otherwise.
///     </para>
///     <para>
///         The markdown is the text a reader of the page sees. Text PdfKit marks as hidden (white
///         on white, clipped away, in a layer that is off, and so on) is left out word by word and
///         counted, by reason, in one note per page, without ever quoting it; the one exception is
///         the invisible OCR text layer of a scanned page, which is that page's only text and is
///         kept with a note saying where it came from. Running headers, footers, page numbers, and
///         <c>/Artifact</c> content are page furniture rather than document text, so they are left
///         out and counted in one note for the document. Tables and lists are written as markdown
///         tables and lists (see <see cref="PdfRegionWriter"/>), a figure's image link is placed
///         where the figure is read, a paragraph a column break splits is joined again (a page
///         break is not crossed, so every passage stays under its own page marker), and the text is
///         cleaned of ligatures and line-end hyphenation and normalized to NFC.
///     </para>
///     <para>
///         Heading inference is deliberately conservative. A tagged PDF marks its headings, and the
///         levels PdfKit derives from those tags are honored; PdfKit offers no heading level for an
///         untagged page, and a heading guessed from font size would assert a structure the document
///         never declared, so an untagged page yields paragraphs only.
///     </para>
///     <para>
///         The layout and text options are stated in full (<see cref="LayoutOptions"/> and
///         <see cref="BlockTextOptions"/>) so the content contract is visible here rather than
///         inherited from a library default. Stateless and thread-safe; the per-page state lives for
///         the duration of a single call.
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

    /// <summary>The hidden reasons of the text layer OCR puts over or under a scanned image.</summary>
    /// <remarks>
    ///     Such a layer is drawn invisibly, and the scanned image is often painted over it; text
    ///     hidden only for these reasons on a page PdfKit classifies as an OCR layer is that page's
    ///     text and is kept. Text hidden for any other reason is omitted on that page as on any other.
    /// </remarks>
    private const PdfHiddenReasons OcrLayerReasons = PdfHiddenReasons.InvisibleRenderMode | PdfHiddenReasons.Occluded;

    /// <summary>
    ///     The layout options every analysis starts from; the page selection is applied per call.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Stated in full, even where a value equals PdfKit's default, because these values are
    ///         the content contract of this backend. Tagged structure is used where it is usable
    ///         (<see cref="PdfLayoutMode.Automatic"/>, with PdfKit's default structure-coverage
    ///         threshold, which is what a null <see cref="PdfLayoutOptions.Reading"/> selects).
    ///         Tables and lists come from the tags of a tagged page and from ruling lines, aligned
    ///         whitespace, and list labels on an untagged one. <c>/Artifact</c> content is set apart
    ///         as decorations, and images become figures, so an image's link can be placed where the
    ///         figure is read and its caption offered as its description. Every grouping, reading
    ///         order, and header-and-footer option keeps PdfKit's stated default.
    ///     </para>
    ///     <para>
    ///         The text-extraction options mark hidden text rather than drop it, so this unit can
    ///         leave it out word by word, count it, and keep the OCR layer of a scanned page;
    ///         invisible text is therefore extracted. Annotation appearance text is not mixed into
    ///         the body. The ligature and normalization options are set to the same choices
    ///         <see cref="BlockTextOptions"/> applies, though only the page text PdfKit builds
    ///         directly honors them; the remaining limits and replacements are PdfKit's defaults,
    ///         stated here.
    ///     </para>
    /// </remarks>
    private static readonly PdfLayoutOptions LayoutOptions = PdfLayoutOptions.Default with
    {
        Mode = PdfLayoutMode.Automatic,
        Reading = null,
        RegionDetection = PdfLayoutRegionDetection.TaggedThenGeometric,
        StructuredRegions = true,
        GeometricRegions = PdfGeometricRegionOptions.Default with
        {
            DetectRuledTables = true,
            DetectWhitespaceTables = true,
            DetectLists = true
        },
        HonorArtifacts = true,
        IncludeImages = true,
        MaxLettersPerPage = 250_000,
        Words = PdfWordOptions.Default,
        Lines = PdfLineOptions.Default,
        Blocks = PdfBlockOptions.Default,
        Figures = PdfFigureOptions.Default,
        ReadingOrder = PdfReadingOrderOptions.Default,
        HeadersFooters = PdfHeaderFooterOptions.Default,
        Text = new PdfTextExtractionOptions
        {
            HiddenText = PdfHiddenTextHandling.Mark,
            IncludeInvisibleText = true,
            AnnotationAppearances = PdfAnnotationAppearanceKinds.None,
            ApplyActualText = true,
            ExpandLigatures = true,
            UnicodeNormalization = PdfUnicodeNormalization.NFC,
            MinimumVisibleFontSize = 1,
            UnmappedCharacter = "\uFFFD",
            OptionalContent = null,
            MaxIssues = 1000,
            MaxTextLength = 16_000_000
        }
    };

    /// <summary>The options a block's text is read with.</summary>
    /// <remarks>
    ///     A block's lines are joined into one paragraph, because its line breaks come from the
    ///     page's physical layout rather than the author's paragraphing; a hyphen that breaks a word
    ///     at a line end is removed; ligature characters (U+FB00 to U+FB06) are expanded into their
    ///     letters; and the text is normalized to NFC, which composes a letter and its combining
    ///     accent while keeping compatibility characters such as superscripts (NFKC would turn
    ///     "x²" into "x2").
    /// </remarks>
    private static readonly PdfBlockTextOptions BlockTextOptions = new()
    {
        LineBreaks = false,
        Dehyphenate = true,
        ExpandLigatures = true,
        UnicodeNormalization = PdfUnicodeNormalization.NFC
    };

    /// <summary>
    ///     Runs PdfKit's layout analysis over the selected pages.
    /// </summary>
    /// <param name="document">The open document the pages belong to. Must not be null.</param>
    /// <param name="pages">The pages to analyze, already restricted to any requested range. Must not be null.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the analysis.</param>
    /// <returns>The analyzed pages in document order, or <see langword="null"/> when no page is selected.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="document"/> or <paramref name="pages"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     The selected pages are analyzed in one call, which lets PdfKit recognize the headers and
    ///     footers that repeat across them and join a table that continues onto the next page. An
    ///     empty selection is not analyzed, because a null page list would mean every page to
    ///     PdfKit. Pure apart from reading the document.
    /// </remarks>
    internal static PdfLayoutDocument? Analyze(
        PdfDocument document, IReadOnlyList<PdfPage> pages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pages);

        if (pages.Count == 0)
        {
            return null;
        }

        return PdfLayoutAnalyzer.Analyze(
            document,
            LayoutOptions with { PageIndexes = pages.Select(page => page.Index).ToArray() },
            cancellationToken);
    }

    /// <summary>
    ///     Collects the caption and alternate description of every figure that draws an image.
    /// </summary>
    /// <param name="layout">The analyzed pages, or <see langword="null"/> when none were analyzed.</param>
    /// <returns>The figure text, keyed by the page and drawing operation of the figure's image.</returns>
    /// <remarks>
    ///     The key identifies the very drawing operation the image extractor lists, so a caption is
    ///     offered for the image it belongs to rather than for one guessed from its position. A
    ///     caption is read as visible, cleaned text, exactly as it is written to the page. Pure.
    /// </remarks>
    internal static IReadOnlyDictionary<PdfImageDrawKey, PdfFigureText> CollectFigureText(PdfLayoutDocument? layout)
    {
        var figureText = new Dictionary<PdfImageDrawKey, PdfFigureText>();
        if (layout is null)
        {
            return figureText;
        }

        foreach (var page in layout.Pages)
        {
            var reader = new PageTextReader(page);
            foreach (var figure in page.Figures)
            {
                if (figure.Image is not { } image || PdfImageDrawKey.Of(page.PageIndex, image) is not { } key)
                {
                    continue;
                }

                var caption = reader.VisibleText(figure.CaptionBlocks);
                figureText.TryAdd(key, new PdfFigureText(
                    caption.Length > 0 ? caption : null,
                    string.IsNullOrWhiteSpace(figure.AlternateDescription) ? null : figure.AlternateDescription));
            }
        }

        return figureText;
    }

    /// <summary>
    ///     Builds the markdown for the analyzed pages and records the notes about what it left out.
    /// </summary>
    /// <param name="layout">The analyzed pages, or <see langword="null"/> when no page was selected.</param>
    /// <param name="documentTitle">The document title to head the output with, or <see langword="null"/> when unknown.</param>
    /// <param name="images">The images extracted from the same pages, linked under the page they came from. Must not be null.</param>
    /// <param name="sink">The sink the notes are recorded on. Must not be null.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is checked between pages.</param>
    /// <returns>The rendered markdown together with the counts it emitted.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="images"/> or <paramref name="sink"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     <para>
    ///         Emits a <c>&lt;!-- docdown:page N --&gt;</c> marker before each page's content, so a
    ///         consumer can map any passage back to its source page, then the page's body in reading
    ///         order: a table or list where it is read, a figure's image link where the figure is
    ///         read, and every other block as a heading or paragraph. An image that no figure placed
    ///         is linked at the end of its page.
    ///     </para>
    ///     <para>
    ///         Records, per page, a note counting the hidden characters left out by reason, a note
    ///         when the page's text is an OCR layer, a note when the page is a scanned image with no
    ///         text, and a note counting private-use characters and glyphs without Unicode text; and,
    ///         for the document, a note naming the pages a text limit cut short, a note counting the
    ///         page decorations left out, and a note counting the table cells markdown flattened.
    ///         Side effect: records those notes on the sink; otherwise reads only.
    ///     </para>
    /// </remarks>
    internal static PdfTextResult Extract(
        PdfLayoutDocument? layout, string? documentTitle, IReadOnlyList<PdfExtractedImage> images,
        IExtractionSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(sink);

        var markdown = new StringBuilder();

        // Head the document with its own title when the PDF declares one, so content.md is self-identifying
        if (!string.IsNullOrWhiteSpace(documentTitle))
        {
            markdown.Append("# ").Append(documentTitle.Trim()).Append("\n\n");
        }

        var tally = new DocumentTally();
        if (layout is null)
        {
            return tally.ToResult(markdown.ToString());
        }

        foreach (var page in layout.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pageNumber = page.PageIndex + 1;
            if (page.IsTruncated)
            {
                tally.TruncatedPageIndexes.Add(page.PageIndex);
            }

            // Mark the page boundary before its content so passages remain traceable to a source page
            markdown.Append("<!-- docdown:page ")
                .Append(pageNumber.ToString(CultureInfo.InvariantCulture))
                .Append(" -->\n\n");

            var reader = new PageTextReader(page);
            AppendPage(markdown, page, reader, images, tally);
            ReportPageNotes(sink, page, reader);
        }

        ReportTruncatedPagesNote(sink, tally.TruncatedPageIndexes, layout.Pages.Count);
        ReportDecorationsNote(sink, tally.DecorationCount);
        ReportFlattenedTableCellsNote(sink, tally.FlattenedCellCount);
        return tally.ToResult(markdown.ToString());
    }

    /// <summary>
    ///     Appends one page's body in reading order.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="page">The analyzed page to render.</param>
    /// <param name="reader">The page's visible-text reader, which tallies the hidden text it leaves out.</param>
    /// <param name="images">All extracted images, filtered here by page.</param>
    /// <param name="tally">The running document counts.</param>
    /// <remarks>
    ///     Every block a region holds, every caption block of a table, and every later part of a
    ///     paragraph already joined is consumed, so no text is written twice. A region is written
    ///     where its first item (or its caption, when the caption comes first) is read. Decorations
    ///     are never written; they are only counted. Side effect: appends to
    ///     <paramref name="markdown"/> and updates <paramref name="tally"/>.
    /// </remarks>
    private static void AppendPage(
        StringBuilder markdown, PdfLayoutPage page, PageTextReader reader, IReadOnlyList<PdfExtractedImage> images,
        DocumentTally tally)
    {
        tally.DecorationCount += page.Decorations.Count;

        var consumed = new HashSet<PdfLayoutItem>(ReferenceEqualityComparer.Instance);
        var regionsByStart = MapRegionsByStart(page, consumed);
        var pageImages = images.Where(image => image.PageNumber == page.PageIndex + 1).ToList();
        var placed = new HashSet<PdfExtractedImage>(ReferenceEqualityComparer.Instance);

        foreach (var item in page.Items)
        {
            if (regionsByStart.Remove(item.ReadingIndex, out var regions))
            {
                AppendRegions(markdown, regions, reader, tally);
            }

            if (consumed.Contains(item))
            {
                continue;
            }

            switch (item)
            {
                case PdfLayoutFigure figure:
                    AppendFigureImages(markdown, page, figure, pageImages, placed);
                    break;

                case PdfLayoutBlock block:
                    AppendBlock(markdown, page, block, reader, consumed, tally);
                    break;

                default:
                    break;
            }
        }

        // A region whose start the walk did not meet is still written rather than lost
        foreach (var regions in regionsByStart.OrderBy(entry => entry.Key).Select(entry => entry.Value))
        {
            AppendRegions(markdown, regions, reader, tally);
        }

        // An image no figure placed (a scanned page's background, an image inside a table) closes its page
        foreach (var image in pageImages.Where(image => !placed.Contains(image)))
        {
            AppendImageLink(markdown, image);
        }
    }

    /// <summary>
    ///     Maps each region of a page to the reading index it is written at, and consumes its items.
    /// </summary>
    /// <param name="page">The page whose regions are mapped.</param>
    /// <param name="consumed">The set of items that must not be written again, filled here.</param>
    /// <returns>The regions, keyed by the reading index of their first item or caption block.</returns>
    /// <remarks>
    ///     A table's caption found from geometry is a body block of its own and may be read before
    ///     the table, so the table is written there, caption first. Side effect: fills
    ///     <paramref name="consumed"/>.
    /// </remarks>
    private static Dictionary<int, List<PdfLayoutRegion>> MapRegionsByStart(
        PdfLayoutPage page, HashSet<PdfLayoutItem> consumed)
    {
        var regionsByStart = new Dictionary<int, List<PdfLayoutRegion>>();
        foreach (var region in page.Regions)
        {
            var start = region.FirstItemIndex;
            consumed.UnionWith(region.ContentItems);
            if (region is PdfLayoutTable table)
            {
                consumed.UnionWith(table.CaptionBlocks);
                start = table.CaptionBlocks
                    .Select(block => block.ReadingIndex)
                    .Where(index => index >= 0)
                    .Append(start)
                    .Min();
            }

            if (!regionsByStart.TryGetValue(start, out var regions))
            {
                regions = [];
                regionsByStart[start] = regions;
            }

            regions.Add(region);
        }

        return regionsByStart;
    }

    /// <summary>
    ///     Appends tables and lists as markdown.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="regions">The regions to append, in reading order.</param>
    /// <param name="reader">The page's visible-text reader.</param>
    /// <param name="tally">The running document counts.</param>
    /// <remarks>
    ///     A table is counted once however many pages it spans, by its structure path; a region with
    ///     no visible text writes nothing. Side effect: appends to <paramref name="markdown"/> and
    ///     updates <paramref name="tally"/>.
    /// </remarks>
    private static void AppendRegions(
        StringBuilder markdown, List<PdfLayoutRegion> regions, PageTextReader reader, DocumentTally tally)
    {
        foreach (var region in regions)
        {
            switch (region)
            {
                case PdfLayoutTable table:
                    var rendered = PdfRegionWriter.WriteTable(table, reader.VisibleText);
                    tally.FlattenedCellCount += rendered.FlattenedCells;
                    if (rendered.Markdown.Length > 0)
                    {
                        markdown.Append(rendered.Markdown).Append('\n');
                        tally.TablePaths.Add(table.StructurePath);
                    }

                    break;

                case PdfLayoutList list:
                    var items = PdfRegionWriter.WriteList(list, reader.VisibleText);
                    if (items.Markdown.Length > 0)
                    {
                        markdown.Append(items.Markdown).Append('\n');
                        tally.ListItemCount += items.ItemCount;
                    }

                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>
    ///     Appends one block as a heading or paragraph, joined with the parts of the same paragraph
    ///     that a column break split from it on this page.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="page">The page the block is on.</param>
    /// <param name="block">The block to append.</param>
    /// <param name="reader">The page's visible-text reader.</param>
    /// <param name="consumed">The items already written, to which joined parts are added.</param>
    /// <param name="tally">The running document counts.</param>
    /// <remarks>
    ///     A later part is joined only when it is on the same page and read after this block, so a
    ///     paragraph broken by a page break stays split across the two page markers. Side effect:
    ///     appends to <paramref name="markdown"/>, updates <paramref name="consumed"/> and
    ///     <paramref name="tally"/>.
    /// </remarks>
    private static void AppendBlock(
        StringBuilder markdown, PdfLayoutPage page, PdfLayoutBlock block, PageTextReader reader,
        HashSet<PdfLayoutItem> consumed, DocumentTally tally)
    {
        var text = reader.VisibleText([block]);
        var current = block;
        while (current.NextPart is { } next
               && next.PageIndex == page.PageIndex
               && next.ReadingIndex > current.ReadingIndex
               && !consumed.Contains(next))
        {
            text = TextJoiner.JoinParts(text, reader.VisibleText([next]));
            consumed.Add(next);
            current = next;
        }

        if (text.Length == 0)
        {
            return;
        }

        // Honor a heading the document itself declared; never guess one from appearance
        if (HeadingLevelOf(block) is { } level)
        {
            markdown.Append('#', level).Append(' ').Append(text).Append("\n\n");
            tally.HeadingCount++;
            return;
        }

        markdown.Append(text).Append("\n\n");
        tally.ParagraphCount++;
    }

    /// <summary>
    ///     Appends the link of the extracted image a figure draws.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="page">The page the figure is on.</param>
    /// <param name="figure">The figure whose image is linked.</param>
    /// <param name="pageImages">The images extracted from this page.</param>
    /// <param name="placed">The images already linked, to which this one is added.</param>
    /// <remarks>
    ///     The image is found by the drawing operation that painted it, never by position. A figure
    ///     whose image was not written (disabled, skipped, or undecodable) links nothing. Side
    ///     effect: appends to <paramref name="markdown"/> and updates <paramref name="placed"/>.
    /// </remarks>
    private static void AppendFigureImages(
        StringBuilder markdown, PdfLayoutPage page, PdfLayoutFigure figure, List<PdfExtractedImage> pageImages,
        HashSet<PdfExtractedImage> placed)
    {
        if (figure.Image is not { } image || PdfImageDrawKey.Of(page.PageIndex, image) is not { } key)
        {
            return;
        }

        foreach (var extracted in pageImages.Where(extracted => extracted.DrawKey == key && placed.Add(extracted)))
        {
            AppendImageLink(markdown, extracted);
        }
    }

    /// <summary>
    ///     Appends one image link.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="image">The extracted image.</param>
    /// <remarks>
    ///     Uses the relative path the sink returned rather than constructing any path, which is what
    ///     keeps every link resolvable and every artifact contained. Side effect: appends.
    /// </remarks>
    private static void AppendImageLink(StringBuilder markdown, PdfExtractedImage image) =>
        markdown.Append("![").Append(image.AltText).Append("](").Append(image.RelativePath).Append(")\n\n");

    /// <summary>
    ///     Reads the markdown heading level a block's tagged structure declares.
    /// </summary>
    /// <param name="block">The block to inspect.</param>
    /// <returns>The markdown level (1 to 6), or <see langword="null"/> when the block is not a declared heading.</returns>
    /// <remarks>
    ///     PdfKit reports the numbered level of a heading tag (<c>H1</c> to <c>H6</c> and deeper) and
    ///     the structure type of every block of a page laid out from its tags. A numbered level is used
    ///     as is, clamped to markdown's six levels; the unnumbered <c>H</c> tag maps to level two and
    ///     the <c>Title</c> tag to level one. A page laid out from geometry carries neither, and PdfKit
    ///     exposes no heading level of its own for such a page, so it never yields a heading. Pure.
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
    ///     Reports the notes about one page: hidden text left out, an OCR layer, a scanned image with
    ///     no text, and characters that may be read wrongly.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="page">The analyzed page.</param>
    /// <param name="reader">The page's visible-text reader, holding the hidden text it left out.</param>
    /// <remarks>
    ///     Each note is one sentence naming the page; none quotes the page's text. Nothing is
    ///     reported for an ordinary page. Side effect: records notes on the sink.
    /// </remarks>
    private static void ReportPageNotes(IExtractionSink sink, PdfLayoutPage page, PageTextReader reader)
    {
        var pageNumber = (page.PageIndex + 1).ToString(CultureInfo.InvariantCulture);

        if (reader.HiddenCharacterCount > 0)
        {
            var reasons = string.Join(
                "; ",
                reader.HiddenCharactersByReason.Select(entry => string.Format(
                    CultureInfo.InvariantCulture, "{0}: {1}", DescribeHiddenReason(entry.Key), entry.Value)));
            var counted = reader.HiddenCharacterCount == 1
                ? "1 hidden character was"
                : string.Format(CultureInfo.InvariantCulture, "{0} hidden characters were", reader.HiddenCharacterCount);
            sink.ReportNote(new ExtractionNote($"Page {pageNumber}: {counted} left out of content.md ({reasons})."));
        }

        switch (page.ContentKind)
        {
            case PdfLayoutContentKind.OcrLayer:
                sink.ReportNote(new ExtractionNote(
                    $"Page {pageNumber}: the text in content.md comes from an invisible OCR text layer over a "
                    + "scanned image; its accuracy depends on that OCR."));
                break;

            case PdfLayoutContentKind.ImageOnly:
                sink.ReportNote(new ExtractionNote(
                    $"Page {pageNumber} appears to be a scanned image with no text layer; DocDown performs no OCR, "
                    + "so content.md has no text for this page."));
                break;

            default:
                break;
        }

        ReportUnreadableGlyphsNote(sink, pageNumber, page.Statistics);
    }

    /// <summary>
    ///     Reports a note for a page whose characters may be read wrongly.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="pageNumber">The 1-based page number, already formatted.</param>
    /// <param name="statistics">PdfKit's counts of the page's private-use characters and unmapped glyphs.</param>
    /// <remarks>
    ///     A private-use character has no standard meaning, and a glyph without a Unicode mapping has
    ///     no text at all, so the text of either in content.md may be missing or wrong. Side effect:
    ///     records a note on the sink.
    /// </remarks>
    private static void ReportUnreadableGlyphsNote(IExtractionSink sink, string pageNumber, PdfTextStatistics statistics)
    {
        var clauses = new List<string>();
        if (statistics.PrivateUseCount > 0)
        {
            clauses.Add(statistics.PrivateUseCount == 1
                ? "1 character is a private-use code point with no standard meaning"
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} characters are private-use code points with no standard meaning",
                    statistics.PrivateUseCount));
        }

        if (statistics.UnmappedGlyphCount > 0)
        {
            clauses.Add(statistics.UnmappedGlyphCount == 1
                ? "1 glyph has no Unicode mapping"
                : string.Format(
                    CultureInfo.InvariantCulture, "{0} glyphs have no Unicode mapping", statistics.UnmappedGlyphCount));
        }

        if (clauses.Count == 0)
        {
            return;
        }

        sink.ReportNote(new ExtractionNote(
            $"Page {pageNumber}: {string.Join(" and ", clauses)}; their text in content.md may be missing or wrong."));
    }

    /// <summary>
    ///     States a hidden-text reason in plain words.
    /// </summary>
    /// <param name="reason">A single hidden-text reason.</param>
    /// <returns>A short phrase such as <c>clipped out of view</c>.</returns>
    /// <remarks>A reason PdfKit adds later gets a generic phrase. Pure.</remarks>
    private static string DescribeHiddenReason(PdfHiddenReasons reason) => reason switch
    {
        PdfHiddenReasons.InvisibleRenderMode => "drawn invisibly",
        PdfHiddenReasons.ClippedOut => "clipped out of view",
        PdfHiddenReasons.OutsideCropBox => "outside the visible page area",
        PdfHiddenReasons.OptionalContentHidden => "in a layer that is turned off",
        PdfHiddenReasons.Transparent => "fully transparent",
        PdfHiddenReasons.ZeroSize => "of zero size",
        PdfHiddenReasons.BelowMinimumSize => "too small to read",
        PdfHiddenReasons.SameColorAsBackground => "same color as the background",
        PdfHiddenReasons.Occluded => "covered by something drawn over it",
        PdfHiddenReasons.SoftMasked => "possibly hidden by a soft mask",
        _ => "hidden for another reason"
    };

    /// <summary>
    ///     Reports a plain note naming the pages whose text a limit cut short.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="truncatedPageIndexes">The zero-based indexes of the pages PdfKit flagged as truncated.</param>
    /// <param name="selectedPages">The number of pages the extraction walked.</param>
    /// <remarks>
    ///     A page the layout analysis could not read to the end still contributes the text found
    ///     before the limit, so the output looks complete while missing the rest of the page.
    ///     Nothing is reported when no page was truncated. Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportTruncatedPagesNote(IExtractionSink sink, SortedSet<int> truncatedPageIndexes, int selectedPages)
    {
        if (truncatedPageIndexes.Count == 0)
        {
            return;
        }

        var named = string.Join(
            ", ",
            truncatedPageIndexes.Take(MaxNamedPages).Select(index => (index + 1).ToString(CultureInfo.InvariantCulture)));
        var pageList = truncatedPageIndexes.Count > MaxNamedPages ? $"{named}, and others" : named;

        sink.ReportNote(new ExtractionNote(
            $"The text of {truncatedPageIndexes.Count.ToString(CultureInfo.InvariantCulture)} of "
            + $"{selectedPages.ToString(CultureInfo.InvariantCulture)} selected pages was cut short by a "
            + $"text-extraction limit (pages {pageList}); only the text found before the limit is included."));
    }

    /// <summary>
    ///     Reports one note counting the page decorations left out of the content.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="decorationCount">The number of decoration blocks on the selected pages.</param>
    /// <remarks>
    ///     Running headers, footers, page numbers, and artifacts repeat on page after page and are
    ///     not document text, so they are left out; one note for the document says how many, without
    ///     quoting them, so the omission is never silent and never floods the record. Side effect:
    ///     records a note on the sink.
    /// </remarks>
    private static void ReportDecorationsNote(IExtractionSink sink, int decorationCount)
    {
        if (decorationCount == 0)
        {
            return;
        }

        var counted = decorationCount == 1
            ? "1 page decoration block (a running header, footer, page number, or other page furniture) was"
            : string.Format(
                CultureInfo.InvariantCulture,
                "{0} page decoration blocks (running headers, footers, page numbers, and other page furniture) were",
                decorationCount);
        sink.ReportNote(new ExtractionNote($"{counted} left out of content.md."));
    }

    /// <summary>
    ///     Reports when markdown table rendering could not preserve merged or nested table structure.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="flattenedCellCount">The number of cells flattened across all tables.</param>
    /// <remarks>
    ///     Worded exactly as the Word backend words the same fact, so a reader meets one sentence for
    ///     one condition whatever the source format. Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportFlattenedTableCellsNote(IExtractionSink sink, int flattenedCellCount)
    {
        if (flattenedCellCount == 0)
        {
            return;
        }

        var flattenedText = flattenedCellCount.ToString(CultureInfo.InvariantCulture);
        sink.ReportNote(new ExtractionNote(
            $"{flattenedText} merged or nested table cells were flattened because GitHub-flavored markdown cannot represent that table structure."));
    }

    /// <summary>
    ///     Reads the visible text of a page's blocks and tallies the hidden text it leaves out.
    /// </summary>
    /// <remarks>
    ///     One instance per page, because whether invisible text is kept depends on the page (an OCR
    ///     layer) and the tally feeds that page's note. Under PdfKit's hidden-text marking a word is
    ///     either wholly hidden or wholly visible, so hidden text is left out word by word, which
    ///     also keeps the visible words of a block that mixes both. Not thread-safe.
    /// </remarks>
    private sealed class PageTextReader
    {
        /// <summary>Whether the page's text is an OCR layer whose invisible text is kept.</summary>
        private readonly bool _isOcrLayer;

        /// <summary>The hidden characters left out, by single reason, in reason order.</summary>
        private readonly SortedDictionary<PdfHiddenReasons, int> _hiddenByReason = [];

        /// <summary>
        ///     Initializes a new instance of the <see cref="PageTextReader"/> class.
        /// </summary>
        /// <param name="page">The page whose blocks are read.</param>
        /// <remarks>Reads only the page's content kind.</remarks>
        public PageTextReader(PdfLayoutPage page) =>
            _isOcrLayer = page.ContentKind == PdfLayoutContentKind.OcrLayer;

        /// <summary>Gets the number of hidden characters left out so far.</summary>
        /// <remarks>A character hidden for several reasons is counted once here and once per reason in the breakdown.</remarks>
        public int HiddenCharacterCount { get; private set; }

        /// <summary>Gets the hidden characters left out so far, by single reason, in reason order.</summary>
        public IReadOnlyDictionary<PdfHiddenReasons, int> HiddenCharactersByReason => _hiddenByReason;

        /// <summary>
        ///     Reads blocks as one line of visible, cleaned text.
        /// </summary>
        /// <param name="blocks">The blocks to read, in reading order.</param>
        /// <returns>Their visible text joined with spaces, whitespace collapsed; empty when none is visible.</returns>
        /// <remarks>Side effect: tallies the hidden characters left out.</remarks>
        public string VisibleText(IReadOnlyList<PdfLayoutBlock> blocks) =>
            TextJoiner.Collapse(string.Join(" ", blocks.Select(BlockText)));

        /// <summary>
        ///     Reads one block's visible text.
        /// </summary>
        /// <param name="block">The block to read.</param>
        /// <returns>The block's visible text, its lines joined into one paragraph.</returns>
        /// <remarks>
        ///     A block with nothing left out is read by PdfKit with <see cref="BlockTextOptions"/>; a
        ///     block with a hidden word is rebuilt from its visible words with the same joining,
        ///     de-hyphenation, ligature, and normalization rules. Side effect: tallies.
        /// </remarks>
        private string BlockText(PdfLayoutBlock block)
        {
            if (!block.IsHidden || IsKept(block.HiddenReasons))
            {
                return block.GetText(BlockTextOptions);
            }

            var lines = block.Lines.Select(LineText).Where(text => text.Length > 0).ToList();
            return PdfTextNormalizer.Normalize(TextJoiner.JoinLines(lines), true, PdfUnicodeNormalization.NFC);
        }

        /// <summary>
        ///     Rebuilds one line from its visible words.
        /// </summary>
        /// <param name="line">The line to read.</param>
        /// <returns>The visible words, separated as the line separates them.</returns>
        /// <remarks>
        ///     The separator before each word is taken from the line's own text — one space, or none
        ///     for words that touch — so a line without hidden words reads exactly as PdfKit joins it.
        ///     Side effect: tallies the words left out.
        /// </remarks>
        private string LineText(PdfLayoutLine line)
        {
            var source = line.Text;
            var builder = new StringBuilder(source.Length);
            var position = 0;
            foreach (var word in line.Words)
            {
                var start = word.Text.Length > 0 ? source.IndexOf(word.Text, position, StringComparison.Ordinal) : -1;
                var separator = start >= position ? source[position..start] : " ";
                if (start >= 0)
                {
                    position = start + word.Text.Length;
                }

                if (word.IsHidden && !IsKept(word.HiddenReasons))
                {
                    Tally(word);
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append(separator.Length == 0 ? string.Empty : " ");
                }

                builder.Append(word.Text);
            }

            return builder.ToString();
        }

        /// <summary>
        ///     Decides whether text hidden for the given reasons is kept.
        /// </summary>
        /// <param name="reasons">The reasons the text is hidden.</param>
        /// <returns><see langword="true"/> only on an OCR-layer page for text hidden for the OCR layer's own reasons.</returns>
        /// <remarks>Pure.</remarks>
        private bool IsKept(PdfHiddenReasons reasons) =>
            _isOcrLayer && reasons != PdfHiddenReasons.None && (reasons & ~OcrLayerReasons) == PdfHiddenReasons.None;

        /// <summary>
        ///     Counts the hidden characters of a word left out.
        /// </summary>
        /// <param name="word">The word left out.</param>
        /// <remarks>Explicit spaces are not counted. Side effect: updates the tally.</remarks>
        private void Tally(PdfLayoutWord word)
        {
            foreach (var letter in word.Letters)
            {
                if (!letter.IsHidden || (letter.Text is { } text && string.IsNullOrWhiteSpace(text)))
                {
                    continue;
                }

                HiddenCharacterCount++;
                foreach (var reason in SingleReasons(letter.HiddenReasons))
                {
                    _hiddenByReason[reason] = _hiddenByReason.GetValueOrDefault(reason) + 1;
                }
            }
        }

        /// <summary>
        ///     Splits a combination of hidden reasons into its single flags.
        /// </summary>
        /// <param name="reasons">The combination.</param>
        /// <returns>Each single flag set in <paramref name="reasons"/>, lowest first.</returns>
        /// <remarks>Pure.</remarks>
        private static IEnumerable<PdfHiddenReasons> SingleReasons(PdfHiddenReasons reasons)
        {
            var remaining = (long)reasons;
            while (remaining != 0)
            {
                var lowest = remaining & -remaining;
                yield return (PdfHiddenReasons)lowest;
                remaining &= ~lowest;
            }
        }
    }

    /// <summary>
    ///     The counts gathered while the document's pages are rendered.
    /// </summary>
    /// <remarks>Not thread-safe; lives for one call of <see cref="Extract"/>.</remarks>
    private sealed class DocumentTally
    {
        /// <summary>Gets or sets the number of headings written.</summary>
        public int HeadingCount { get; set; }

        /// <summary>Gets or sets the number of paragraphs written.</summary>
        public int ParagraphCount { get; set; }

        /// <summary>Gets or sets the number of list items written.</summary>
        public int ListItemCount { get; set; }

        /// <summary>Gets or sets the number of table cells flattened.</summary>
        public int FlattenedCellCount { get; set; }

        /// <summary>Gets or sets the number of page decoration blocks left out.</summary>
        public int DecorationCount { get; set; }

        /// <summary>Gets the structure paths of the tables written, so a table spanning pages counts once.</summary>
        public HashSet<string> TablePaths { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the zero-based indexes of the pages a text limit cut short, in page order.</summary>
        public SortedSet<int> TruncatedPageIndexes { get; } = [];

        /// <summary>
        ///     Builds the result of the rendering.
        /// </summary>
        /// <param name="markdown">The rendered markdown.</param>
        /// <returns>The result.</returns>
        /// <remarks>Pure.</remarks>
        public PdfTextResult ToResult(string markdown) => new(
            markdown, HeadingCount, ParagraphCount, TablePaths.Count, ListItemCount, TruncatedPageIndexes.ToHashSet());
    }

    /// <summary>
    ///     Joins pieces of PDF text the way PdfKit joins the lines of a block.
    /// </summary>
    /// <remarks>
    ///     Used to rebuild a block whose hidden words were left out and to join the parts of a
    ///     paragraph a column break split, so both read exactly as a block PdfKit joined itself.
    ///     Stateless and thread-safe.
    /// </remarks>
    private static class TextJoiner
    {
        /// <summary>
        ///     Joins the lines of one block into one paragraph.
        /// </summary>
        /// <param name="lines">The lines, top to bottom.</param>
        /// <returns>The paragraph.</returns>
        /// <remarks>See <see cref="JoinParts"/> for the rule applied at each line end. Pure.</remarks>
        internal static string JoinLines(IEnumerable<string> lines) =>
            lines.Aggregate(string.Empty, JoinParts);

        /// <summary>
        ///     Joins two consecutive pieces of one paragraph.
        /// </summary>
        /// <param name="first">The earlier piece.</param>
        /// <param name="second">The later piece.</param>
        /// <returns>The joined text.</returns>
        /// <remarks>
        ///     A soft hyphen at the end of the earlier piece is removed and the pieces touch; a hyphen
        ///     after a letter is removed when the later piece starts with a lowercase letter (a word
        ///     broken at the line end) and kept, touching, before any other letter (a compound word);
        ///     anything else is joined with one space. Pure.
        /// </remarks>
        internal static string JoinParts(string first, string second)
        {
            first = first.TrimEnd();
            second = second.TrimStart();
            if (first.Length == 0 || second.Length == 0)
            {
                return first + second;
            }

            var last = first[^1];
            if (last == '\u00AD')
            {
                return first[..^1] + second;
            }

            if ((last == '-' || last == '\u2010') && first.Length >= 2 && char.IsLetter(first[^2]) && char.IsLetter(second[0]))
            {
                return char.IsLower(second[0]) ? first[..^1] + second : first + second;
            }

            return first + " " + second;
        }

        /// <summary>
        ///     Collapses whitespace into single spaces and trims the text.
        /// </summary>
        /// <param name="text">The text to collapse, which may be <see langword="null"/>.</param>
        /// <returns>The collapsed text, which may be empty.</returns>
        /// <remarks>
        ///     A block's line breaks come from the page's physical layout, not from the author's
        ///     paragraphing, so preserving them would encode page geometry into the markdown. Pure.
        /// </remarks>
        internal static string Collapse(string? text)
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
}

/// <summary>
///     The outcome of rendering a document's text.
/// </summary>
/// <param name="Markdown">The rendered markdown, which may contain only page markers.</param>
/// <param name="HeadingCount">The number of markdown headings emitted from tagged PDF structure.</param>
/// <param name="ParagraphCount">The number of markdown paragraphs emitted from page text blocks.</param>
/// <param name="TableCount">The number of tables written, a table spanning pages counted once.</param>
/// <param name="ListItemCount">The number of list items written, nested ones included.</param>
/// <param name="TruncatedPageIndexes">The zero-based indexes of the pages a text-extraction limit cut short.</param>
/// <remarks>
///     Returned from the text-rendering pass so the extractor can report the content inventory, and
///     skip the issues the truncation note already covers, from the same facts that produced
///     <paramref name="Markdown"/>, rather than scanning markdown after the fact. Immutable and
///     thread-safe.
/// </remarks>
internal sealed record PdfTextResult(
    string Markdown, int HeadingCount, int ParagraphCount, int TableCount, int ListItemCount,
    IReadOnlySet<int> TruncatedPageIndexes);
