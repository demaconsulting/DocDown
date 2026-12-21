using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office;
using DemaConsulting.DocDown.Word.Markdown;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;
using WP = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace DemaConsulting.DocDown.Word.OpenXml;

/// <summary>
///     Reads a Word Open XML document into the backend-neutral <see cref="WordDocumentModel"/>.
/// </summary>
/// <remarks>
///     <para>
///         This unit owns the mapping from Open XML structure to the model: headings from styles,
///         ordered and bulleted lists from the numbering definitions, genuine tables from
///         <c>w:tbl</c>, images from blips and legacy object pictures, tracked changes (shown as
///         markup by default, or as the accepted view on request), comments,
///         footnotes, and — the feature that most distinguishes Word from PDF — the document-control
///         section built from headers and footers once, with page-numbering furniture detected
///         structurally by field instruction rather than by pattern-matching rendered text.
///     </para>
///     <para>
///         It opens the package read-only and never materializes <c>InnerXml</c>, so memory scales
///         with document size. A password-protected document arrives as an OLE compound file rather
///         than a ZIP, which is detected up front and turned into a clear
///         <see cref="WordExtractionException"/> that Core maps to a structured failure. An instance
///         holds per-read state, so a fresh instance is used per document.
///     </para>
/// </remarks>
internal sealed class WordOpenXmlReader
{
    /// <summary>The OLE compound-file signature that fronts a password-protected package.</summary>
    private static readonly byte[] OleCompoundFileSignature =
        [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    /// <summary>The field instructions whose result is page-numbering furniture.</summary>
    private static readonly HashSet<string> FurnitureFieldInstructions =
        [with(StringComparer.OrdinalIgnoreCase), "PAGE", "NUMPAGES", "SECTIONPAGES", "SECTIONPAGESNUM"];

    /// <summary>The numbering map from a numbering id and level to whether the list is ordered.</summary>
    private Dictionary<int, Dictionary<int, bool>> _numbering = [];

    /// <summary>The footnote bodies collected in reference order.</summary>
    private readonly List<IReadOnlyList<WordInline>> _footnoteBodies = [];

    /// <summary>The footnote definitions indexed by id.</summary>
    private Dictionary<int, W.Footnote> _footnotesById = [];

    /// <summary>Whether the caller asked for the accepted view even when the document has tracked changes.</summary>
    private readonly bool _acceptTrackedChanges;

    /// <summary>Whether tracked changes are being rendered as markup in this read.</summary>
    /// <remarks>
    ///     True only when the document carries revisions and the accepted view was not requested.
    ///     Strike and underline are carried only in this mode, so a document without revisions
    ///     renders exactly as before.
    /// </remarks>
    private bool _markup;

    /// <summary>The revision state of the run container the walk is currently inside.</summary>
    private WordInlineRevision _revision = WordInlineRevision.None;

    /// <summary>The inlines of paragraphs whose mark was deleted, waiting to merge into the next paragraph.</summary>
    private readonly List<WordInline> _carryInlines = [];

    /// <summary>The images of paragraphs whose mark was deleted, waiting for the next paragraph.</summary>
    private readonly List<WordImageRef> _carryImages = [];

    /// <summary>Whether a page break was seen in the carried paragraphs.</summary>
    private bool _carryPageBreak;

    /// <summary>
    ///     Initializes a new instance of the <see cref="WordOpenXmlReader"/> class.
    /// </summary>
    /// <param name="acceptTrackedChanges">
    ///     <see langword="true"/> to render the accepted view of tracked changes instead of markup.
    /// </param>
    /// <remarks>The default (<see langword="false"/>) renders markup whenever revisions are present.</remarks>
    public WordOpenXmlReader(bool acceptTrackedChanges = false) => _acceptTrackedChanges = acceptTrackedChanges;

    /// <summary>The number of empty tables skipped.</summary>
    private int _emptyTables;

    /// <summary>The number of comments dropped because their only content was a picture or ink.</summary>
    /// <remarks>
    ///     Counted during <see cref="BuildComments"/> so the emitter can state the shortfall as an
    ///     extraction note. Only a comment that carried something this backend could not render is
    ///     counted; a comment that was simply never typed into is not a shortfall.
    /// </remarks>
    private int _commentsWithUnreadableContent;

    /// <summary>The symbol characters that could not be mapped to Unicode, by element identity.</summary>
    /// <remarks>
    ///     A set rather than a counter because a paragraph can be walked more than once (see
    ///     <see cref="WalkContainer"/>); identity keeps each source symbol counted exactly once.
    /// </remarks>
    private readonly HashSet<W.SymbolChar> _unmappedSymbols = [with(ReferenceEqualityComparer.Instance)];

    /// <summary>The text of the nearest preceding heading in the body walk, for image naming context.</summary>
    /// <remarks>
    ///     Threaded through the body walk so a drawing can offer its section heading as a low-confidence
    ///     naming hint. It is context, not a description, so it never becomes asserted alt text —
    ///     only a filename hint and an honestly-sourced manifest entry.
    /// </remarks>
    private string? _currentHeading;

    /// <summary>The longest anchored-text snippet a comment location hint will quote.</summary>
    /// <remarks>
    ///     A location hint exists to let a reader find the commented passage, not to reproduce it, so
    ///     the snippet is bounded. Sixty characters is long enough to be recognizable in a document
    ///     and short enough that a draft carrying dozens of comments costs a trivial number of tokens.
    /// </remarks>
    private const int SnippetMaxLength = 60;

    /// <summary>The anchor context captured for each comment id seen during the body walk.</summary>
    /// <remarks>
    ///     Keyed by the <c>w:id</c> that <c>w:commentRangeStart</c>, <c>w:commentRangeEnd</c>, and
    ///     <c>w:commentReference</c> share with <c>w:comment</c> in the comments part. Built during the
    ///     walk because only the walk knows which heading preceded the anchor and which text it
    ///     bracketed; <see cref="BuildComments"/> reads it afterwards.
    /// </remarks>
    private readonly Dictionary<string, CommentAnchor> _commentAnchors = [with(StringComparer.Ordinal)];

    /// <summary>The comment ids whose anchored range is currently open in the walk.</summary>
    /// <remarks>
    ///     Ranges may overlap and nest, so the open ids are held as a list rather than a stack and
    ///     every open range receives the text of each run the walk passes through.
    /// </remarks>
    private readonly List<string> _openCommentRanges = [];

    /// <summary>The table-of-contents paragraphs of the document being read, omitted from the body walk.</summary>
    private WordTocInfo _toc = WordTocInfo.None;

    /// <summary>
    ///     Reads a document stream into the model.
    /// </summary>
    /// <param name="docx">A seekable stream over the document. Must not be null.</param>
    /// <returns>The document model.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="docx"/> is <see langword="null"/>.</exception>
    /// <exception cref="WordExtractionException">Thrown when the stream is a password-protected (OLE compound file) document.</exception>
    /// <exception cref="InvalidDataException">
    ///     Thrown, before the Open XML SDK parses anything, when <see cref="OfficePackageGuard"/> refuses
    ///     the package: any XML entry declares a DTD, which DocDown refuses for safety (the message
    ///     then says so); the main document part nests its XML beyond
    ///     <see cref="OfficePackageGuard.MaxElementDepth"/>, which the SDK cannot load without exhausting
    ///     the stack; or the package's XML exceeds the guard's decompressed-size caps.
    /// </exception>
    /// <remarks>
    ///     Read-only. Before the SDK sees the package, <see cref="OfficePackageGuard"/> inspects it: a
    ///     too-deep or oversized secondary part (a header, footer, footnotes, endnotes, comments, styles,
    ///     numbering, or any other part) is read as empty and a relationship to a missing part is
    ///     removed, each reported through <see cref="WordDocumentModel.PackageNotes"/>. Adverse
    ///     documents other than the detected encrypted, DTD, too-deep, and oversized cases are left to
    ///     the SDK, which Core wraps.
    /// </remarks>
    public WordDocumentModel Read(Stream docx)
    {
        ArgumentNullException.ThrowIfNull(docx);
        ThrowIfPasswordProtected(docx);

        return ReadPackage(OfficePackageGuard.ReadAllBytes(docx));
    }

    /// <summary>
    ///     Reads the buffered document bytes into the model.
    /// </summary>
    /// <param name="bytes">The whole document package.</param>
    /// <returns>The document model.</returns>
    /// <exception cref="WordExtractionException">Thrown when the package has no main document part.</exception>
    /// <exception cref="InvalidDataException">Thrown when <see cref="OfficePackageGuard"/> refuses the package.</exception>
    /// <remarks>
    ///     The body of <see cref="Read"/> once the package is buffered. Resets and then fills the
    ///     per-read state of this instance.
    /// </remarks>
    private WordDocumentModel ReadPackage(byte[] bytes)
    {
        // Inspect the package before the SDK parses any of it: a DTD anywhere refuses it, and a part
        // nested too deeply would overflow the stack inside the SDK's recursive loader, which no catch
        // can contain
        var prepared = OfficePackageGuard.Prepare(bytes, "document");
        using var packageStream = prepared.OpenRead();
        using var document = WordprocessingDocument.Open(packageStream, false);
        var mainPart = document.MainDocumentPart
            ?? throw new WordExtractionException("The document has no main document part and cannot be read.");

        _numbering = BuildNumbering(mainPart);
        _footnotesById = BuildFootnoteIndex(mainPart);
        _footnoteBodies.Clear();
        _toc = WordTocDetector.Find(mainPart);
        var revisions = WordRevisionScanner.Scan(mainPart, !_acceptTrackedChanges, _toc);
        _markup = revisions.Count > 0 && !_acceptTrackedChanges;
        _revision = WordInlineRevision.None;
        _carryInlines.Clear();
        _carryImages.Clear();
        _carryPageBreak = false;
        _emptyTables = 0;
        _commentsWithUnreadableContent = 0;
        _unmappedSymbols.Clear();
        _currentHeading = null;
        _commentAnchors.Clear();
        _openCommentRanges.Clear();

        var body = mainPart.Document?.Body;
        var blocks = new List<WordBlock>();
        if (body is not null)
        {
            foreach (var element in body.ChildElements)
            {
                AppendBodyElement(blocks, mainPart, element);
            }

            FlushCarry(blocks);
        }

        var (control, found, emptyParts, furnitureParts, partLabels) = BuildDocumentControl(mainPart, body);
        var comments = BuildComments(mainPart);

        // Re-scan so header and footer locations use the labels content.md shows for them; the
        // first scan only decided the rendering mode, and the count is unchanged
        if (revisions.Count > 0)
        {
            revisions = WordRevisionScanner.Scan(mainPart, !_acceptTrackedChanges, _toc, partLabels);
        }

        return new WordDocumentModel(
            Body: blocks,
            DocumentControl: control,
            Comments: comments,
            Footnotes: _footnoteBodies.ToList(),
            Title: NullIfBlank(document.PackageProperties.Title),
            Author: NullIfBlank(document.PackageProperties.Creator),
            ProducerPageCount: ReadProducerPageCount(document),
            TrackedChangeCount: revisions.Count,
            HeaderFooterPartsFound: found,
            HeaderFooterPartsEmpty: emptyParts,
            HeaderFooterPartsPageFurniture: furnitureParts,
            EmptyTablesSkipped: _emptyTables,
            ChartsFound: CountCharts(mainPart),
            Metadata: OpcMetadataMapper.From(new OpcCoreProperties(
                document.PackageProperties.Creator,
                document.PackageProperties.LastModifiedBy,
                document.PackageProperties.Created,
                document.PackageProperties.Modified,
                document.PackageProperties.Revision,
                document.PackageProperties.Title,
                document.PackageProperties.Subject,
                document.PackageProperties.Keywords,
                document.PackageProperties.Category,
                document.PackageProperties.ContentStatus,
                document.PackageProperties.Description,
                document.PackageProperties.LastPrinted,
                document.PackageProperties.Version,
                document.PackageProperties.Language,
                document.PackageProperties.Identifier)),
            CommentsWithUnreadableContent: _commentsWithUnreadableContent,
            Revisions: revisions,
            RevisionsAccepted: revisions.Count > 0 && _acceptTrackedChanges,
            TocRegionsSkipped: _toc.Regions,
            TocParagraphsSkipped: _toc.Paragraphs.Count,
            UnmappedSymbolCount: _unmappedSymbols.Count,
            PackageNotes: prepared.Notes);
    }

    /// <summary>
    ///     Emits any paragraphs still waiting to merge into a following paragraph that never came.
    /// </summary>
    /// <param name="blocks">The block list to append to.</param>
    /// <remarks>
    ///     A deleted paragraph mark merges a paragraph into the next one. When a table or the end of
    ///     the container intervenes there is no next paragraph, so the carried content stands alone
    ///     rather than being lost. Side effect: appends to <paramref name="blocks"/> and clears the carry.
    /// </remarks>
    private void FlushCarry(List<WordBlock> blocks)
    {
        if (_carryInlines.Count > 0 && HasVisibleText(_carryInlines))
        {
            blocks.Add(new WordBlock(WordBlockKind.Paragraph, _carryInlines.ToList()));
        }

        foreach (var image in _carryImages)
        {
            blocks.Add(new WordBlock(WordBlockKind.Image, Image: image));
        }

        if (_carryPageBreak)
        {
            blocks.Add(new WordBlock(WordBlockKind.PageBreak));
        }

        _carryInlines.Clear();
        _carryImages.Clear();
        _carryPageBreak = false;
    }

    /// <summary>
    ///     Counts the DrawingML chart parts the document embeds, across the body and its headers and footers.
    /// </summary>
    /// <param name="mainPart">The main document part whose related parts are inspected.</param>
    /// <returns>The number of chart parts found; zero for a document that embeds none.</returns>
    /// <remarks>
    ///     A Word chart is the same DrawingML chart part a workbook uses, anchored through a graphic
    ///     frame that carries no image blip, so the image walk sees nothing and the chart would leave no
    ///     trace at all in the output. Counting the parts is what lets the emitter state plainly that
    ///     the document contains charts this backend does not read, instead of dropping them in silence.
    ///     Headers and footers are included because a chart can be anchored in either. Read-only over
    ///     the package.
    /// </remarks>
    private static int CountCharts(MainDocumentPart mainPart)
    {
        var containers = new List<OpenXmlPartContainer> { mainPart };
        containers.AddRange(mainPart.HeaderParts);
        containers.AddRange(mainPart.FooterParts);
        return containers.Sum(container =>
            container.GetPartsOfType<ChartPart>().Count() + container.GetPartsOfType<ExtendedChartPart>().Count());
    }

    /// <summary>
    ///     Appends the blocks produced by one top-level body element.
    /// </summary>
    /// <param name="blocks">The block list to append to.</param>
    /// <param name="mainPart">The main document part, for image resolution.</param>
    /// <param name="element">The body element (paragraph, table, or section properties).</param>
    /// <remarks>
    ///     Section properties are handled separately for document control. A table of contents is
    ///     omitted on purpose (see <see cref="WordTocDetector"/>) and reported by the emitter; any
    ///     other block content control is read through to its content, so a cover page or a
    ///     controlled section is never lost. Side effect: appends.
    /// </remarks>
    private void AppendBodyElement(List<WordBlock> blocks, MainDocumentPart mainPart, OpenXmlElement element)
    {
        switch (element)
        {
            case W.Paragraph paragraph:
                if (!_toc.Paragraphs.Contains(paragraph))
                {
                    AppendParagraph(blocks, mainPart, paragraph, stripFurniture: false);
                }

                break;

            case W.SdtBlock sdt:
                if (!WordTocDetector.IsTocSdt(sdt) && sdt.SdtContentBlock is { } content)
                {
                    foreach (var child in content.ChildElements)
                    {
                        AppendBodyElement(blocks, mainPart, child);
                    }
                }

                break;

            case W.Table table:
                FlushCarry(blocks);
                var model = BuildTable(mainPart, table);
                if (model is null)
                {
                    _emptyTables++;
                }
                else
                {
                    blocks.Add(new WordBlock(WordBlockKind.Table, Table: model));
                }

                break;

            default:
                break;
        }
    }

    /// <summary>
    ///     Appends the blocks produced by one paragraph.
    /// </summary>
    /// <param name="blocks">The block list to append to.</param>
    /// <param name="part">The part the paragraph belongs to, for image and hyperlink resolution.</param>
    /// <param name="paragraph">The paragraph to render.</param>
    /// <param name="stripFurniture">Whether to strip page-numbering field results (used for headers and footers).</param>
    /// <remarks>Side effect: appends heading, list-item, paragraph, image, and page-break blocks in document order.</remarks>
    private void AppendParagraph(List<WordBlock> blocks, OpenXmlPartContainer part, W.Paragraph paragraph, bool stripFurniture)
    {
        var inlines = new List<WordInline>(_carryInlines);
        var images = new List<WordImageRef>(_carryImages);
        var walk = new RunWalk(part, images, stripFurniture) { PageBreak = _carryPageBreak };
        _carryInlines.Clear();
        _carryImages.Clear();
        _carryPageBreak = false;
        WalkContainer(paragraph, inlines, walk);
        var pageBreak = walk.PageBreak;

        // A deleted paragraph mark merges this paragraph into the next one, in both modes: the
        // content waits and is emitted as part of the following paragraph, which decides the kind
        if (HasDeletedParagraphMark(paragraph))
        {
            _carryInlines.AddRange(inlines);
            _carryImages.AddRange(images);
            _carryPageBreak = pageBreak;
            return;
        }

        var level = DetermineHeadingLevel(paragraph);
        if (HasVisibleText(inlines))
        {
            if (level > 0)
            {
                blocks.Add(new WordBlock(WordBlockKind.Heading, inlines, HeadingLevel: level));

                // Remember this heading so a later drawing can offer it as a naming hint; the walk
                // above already collected any image in this paragraph against the previous heading,
                // which is the correct "nearest preceding" context. Deleted text is not part of it
                _currentHeading = string.Concat(inlines
                    .Where(inline => inline.Revision != WordInlineRevision.Deleted)
                    .Select(inline => inline.Text)).Trim();
            }
            else if (TryGetListInfo(paragraph, out var list))
            {
                blocks.Add(new WordBlock(WordBlockKind.ListItem, inlines, List: list));
            }
            else
            {
                blocks.Add(new WordBlock(WordBlockKind.Paragraph, inlines));
            }
        }

        foreach (var image in images)
        {
            blocks.Add(new WordBlock(WordBlockKind.Image, Image: image));
        }

        if (pageBreak)
        {
            blocks.Add(new WordBlock(WordBlockKind.PageBreak));
        }
    }

    /// <summary>
    ///     Determines whether a paragraph's mark was deleted by a tracked change.
    /// </summary>
    /// <param name="paragraph">The paragraph.</param>
    /// <returns><see langword="true"/> when the mark was deleted or moved away; otherwise <see langword="false"/>.</returns>
    /// <remarks>
    ///     Accepting such a change merges the paragraph with the next one, so the reader carries its
    ///     content forward. Pure.
    /// </remarks>
    private static bool HasDeletedParagraphMark(W.Paragraph paragraph)
    {
        var mark = paragraph.ParagraphProperties?.ParagraphMarkRunProperties;
        return mark is not null && (mark.GetFirstChild<W.Deleted>() is not null || mark.GetFirstChild<W.MoveFrom>() is not null);
    }

    /// <summary>
    ///     Walks a run container, appending inline runs and collecting images, honoring the
    ///     tracked-change mode and field furniture stripping.
    /// </summary>
    /// <param name="container">The container to walk (a paragraph, hyperlink, inserted run, or field).</param>
    /// <param name="inlines">The inline list to append to.</param>
    /// <param name="walk">The walk state; its <see cref="RunWalk.PageBreak"/> and <see cref="RunWalk.HadFurnitureField"/> flags are set as they are seen.</param>
    /// <remarks>
    ///     In markup mode inserted runs are tagged inserted and deleted runs are kept and tagged
    ///     deleted (a move is a deletion at its source and an insertion at its destination); in the
    ///     accepted view inserted runs are included untagged and deleted runs dropped. Counting is
    ///     done by <see cref="WordRevisionScanner"/>, not here, because this walk can visit a
    ///     paragraph more than once. Side effect: appends to <paramref name="inlines"/> and the
    ///     walk's image list.
    /// </remarks>
    private void WalkContainer(OpenXmlElement container, List<WordInline> inlines, RunWalk walk)
    {
        foreach (var child in container.ChildElements)
        {
            switch (child)
            {
                case W.Run run:
                    ProcessRun(run, inlines, walk);
                    break;

                case W.InsertedRun or W.MoveToRun:
                    WalkRevision(child, WordInlineRevision.Inserted, inlines, walk);
                    break;

                case W.DeletedRun or W.MoveFromRun:
                    // Accepted view: a deleted run contributes nothing
                    if (_markup)
                    {
                        WalkRevision(child, WordInlineRevision.Deleted, inlines, walk);
                    }

                    break;

                case W.Hyperlink hyperlink:
                    AppendHyperlink(hyperlink, inlines, walk);
                    break;

                case W.SimpleField simpleField:
                    AppendSimpleField(simpleField, inlines, walk);
                    break;

                case W.CommentRangeStart rangeStart:
                    OpenCommentRange(rangeStart.Id?.Value);
                    break;

                case W.CommentRangeEnd rangeEnd:
                    CloseCommentRange(rangeEnd.Id?.Value);
                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>
    ///     Walks the content of a tracked insertion or deletion under its revision state.
    /// </summary>
    /// <param name="element">The revision element.</param>
    /// <param name="revision">The state its runs carry in markup mode.</param>
    /// <param name="inlines">The inline list to append to.</param>
    /// <param name="walk">The walk state; its <see cref="RunWalk.PageBreak"/> and <see cref="RunWalk.HadFurnitureField"/> flags are set as they are seen.</param>
    /// <remarks>
    ///     In the accepted view an insertion is walked untagged. The previous state is restored
    ///     afterwards so nesting is safe. Side effect: appends to <paramref name="inlines"/> and the walk's image list.
    /// </remarks>
    private void WalkRevision(OpenXmlElement element, WordInlineRevision revision, List<WordInline> inlines, RunWalk walk)
    {
        var previous = _revision;
        _revision = _markup ? revision : WordInlineRevision.None;
        try
        {
            WalkContainer(element, inlines, walk);
        }
        finally
        {
            _revision = previous;
        }
    }

    /// <summary>
    ///     Processes a single run, appending its text and collecting any images and footnote markers.
    /// </summary>
    /// <param name="run">The run to process.</param>
    /// <param name="inlines">The inline list to append to.</param>
    /// <param name="walk">The walk state; its <see cref="RunWalk.PageBreak"/> and <see cref="RunWalk.HadFurnitureField"/> flags are set as they are seen.</param>
    /// <remarks>Side effect: appends to <paramref name="inlines"/> and the walk's image list.</remarks>
    private void ProcessRun(W.Run run, List<WordInline> inlines, RunWalk walk)
    {
        var part = walk.Part;
        var fields = walk.Fields;
        var images = walk.Images;
        var stripFurniture = walk.StripFurniture;
        var bold = IsOn(run.RunProperties?.Bold);
        var italic = IsOn(run.RunProperties?.Italic);

        // Manual strike and underline are carried only in redline mode, and not inside a tracked
        // insertion or deletion, where the revision markers already say what happened
        var style = RunStyle.None;
        if (_markup && _revision == WordInlineRevision.None && run.RunProperties is { } properties)
        {
            var underline = properties.Underline?.Val?.Value;
            style = new RunStyle(
                IsOn(properties.Strike),
                IsOn(properties.DoubleStrike),
                underline is not null && underline != W.UnderlineValues.None);
        }

        var text = new StringBuilder();

        foreach (var child in run.ChildElements)
        {
            switch (child)
            {
                case W.FieldChar fieldChar:
                    walk.HadFurnitureField |= UpdateFieldState(fields, fieldChar);
                    break;

                case W.FieldCode or W.DeletedFieldCode:
                    AppendFieldInstruction(fields, child);
                    break;

                case W.Text runText when !SkipText(fields, stripFurniture):
                    text.Append(runText.Text);
                    AppendAnchoredText(runText.Text);
                    break;

                case W.DeletedText deletedText when !SkipText(fields, stripFurniture):
                    text.Append(deletedText.Text);
                    break;

                case W.TabChar when !SkipText(fields, stripFurniture):
                    text.Append(' ');
                    break;

                case W.SymbolChar symbol when !SkipText(fields, stripFurniture):
                    var resolved = WordSymbolMap.Resolve(symbol.Font?.Value, symbol.Char?.Value);
                    text.Append(resolved.Text);
                    AppendAnchoredText(resolved.Text);
                    if (!resolved.Mapped)
                    {
                        _unmappedSymbols.Add(symbol);
                    }

                    break;

                case W.Break brk:
                    if (brk.Type?.Value == W.BreakValues.Page)
                    {
                        walk.PageBreak = true;
                    }
                    else if (!SkipText(fields, stripFurniture))
                    {
                        text.Append('\n');
                    }

                    break;

                case W.Drawing drawing:
                    CollectImage(drawing, part, images);
                    break;

                case W.EmbeddedObject embeddedObject:
                    CollectObjectImages(embeddedObject, part, images);
                    break;

                case W.Picture picture:
                    CollectObjectImages(picture, part, images);
                    break;

                case AlternateContent alternate:
                    CollectAlternateContentImages(alternate, part, images);
                    break;

                case W.FootnoteReference footnoteReference:
                    FlushText(text, bold, italic, style, inlines);
                    AppendFootnote(footnoteReference, part, inlines);
                    break;

                case W.CommentReference commentReference:
                    // A point anchor: it carries no bracketed text, so it contributes the heading
                    // context only, and never overwrites a snippet an open range already captured
                    NoteCommentAnchor(commentReference.Id?.Value);
                    break;

                default:
                    break;
            }
        }

        FlushText(text, bold, italic, style, inlines);
    }

    /// <summary>
    ///     Collects the pictures of a legacy embedded object or picture (<c>w:object</c>, <c>w:pict</c>).
    /// </summary>
    /// <param name="element">The <c>w:object</c> or <c>w:pict</c> element.</param>
    /// <param name="part">The part the relationships are scoped to.</param>
    /// <param name="images">The image list to append to.</param>
    /// <remarks>
    ///     The preview picture of such an object is a VML <c>v:imagedata</c> whose <c>r:id</c> names
    ///     an image part (typically EMF or WMF). Only that preview is extracted; the embedded OLE
    ///     payload itself is not. Side effect: appends to <paramref name="images"/>.
    /// </remarks>
    private void CollectObjectImages(OpenXmlElement element, OpenXmlPartContainer part, List<WordImageRef> images)
    {
        var candidates = new List<ImageTextCandidate> { new(_currentHeading, ImageTextSource.Heading) };
        foreach (var imageData in element.Descendants<DocumentFormat.OpenXml.Vml.ImageData>())
        {
            var image = WordOpenXmlImageReader.Resolve(part, imageData.RelationshipId?.Value, candidates);
            if (image is not null)
            {
                images.Add(image);
            }
        }
    }

    /// <summary>
    ///     Collects the images of an <c>mc:AlternateContent</c> run child, from the branch Word would render.
    /// </summary>
    /// <param name="alternate">The alternate-content element.</param>
    /// <param name="part">The part the relationships are scoped to.</param>
    /// <param name="images">The image list to append to.</param>
    /// <remarks>
    ///     The first choice is used; the fallback only when there is no choice, so an image offered
    ///     in both branches is not collected twice. Side effect: appends to <paramref name="images"/>.
    /// </remarks>
    private void CollectAlternateContentImages(AlternateContent alternate, OpenXmlPartContainer part, List<WordImageRef> images)
    {
        OpenXmlElement? branch = alternate.Elements<AlternateContentChoice>().FirstOrDefault();
        branch ??= alternate.Elements<AlternateContentFallback>().FirstOrDefault();
        if (branch is null)
        {
            return;
        }

        // The content of a branch is not always materialized as typed elements by the SDK, so the
        // branch is read as plain XML and the relationship attributes are resolved from it; DTDs are
        // prohibited and no resolver is set, as on every other XML path, though the SDK's own
        // serialization never writes one
        const string relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        System.Xml.Linq.XElement root;
        using (var branchReader = System.Xml.XmlReader.Create(
            new StringReader(branch.OuterXml),
            new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreWhitespace = true
            }))
        {
            root = System.Xml.Linq.XElement.Load(branchReader);
        }

        foreach (var element in root.Descendants())
        {
            var attribute = element.Name.LocalName switch
            {
                "blip" => element.Attribute(System.Xml.Linq.XName.Get("embed", relationships)),
                "imagedata" => element.Attribute(System.Xml.Linq.XName.Get("id", relationships)),
                _ => null
            };
            if (attribute is null)
            {
                continue;
            }

            var candidates = new List<ImageTextCandidate>();
            var description = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "docPr")?.Attribute("descr")?.Value;
            if (!string.IsNullOrWhiteSpace(description))
            {
                candidates.Add(new ImageTextCandidate(description, ImageTextSource.Description));
            }

            candidates.Add(new ImageTextCandidate(_currentHeading, ImageTextSource.Heading));
            var image = WordOpenXmlImageReader.Resolve(part, attribute.Value, candidates);
            if (image is not null)
            {
                images.Add(image);
            }
        }
    }

    /// <summary>
    ///     Flushes accumulated run text as an inline, if it carries any content.
    /// </summary>
    /// <param name="text">The accumulated text, cleared by this call.</param>
    /// <param name="bold">Whether the run is bold.</param>
    /// <param name="italic">Whether the run is italic.</param>
    /// <param name="style">The redline-mode strike and underline state of the run.</param>
    /// <param name="inlines">The inline list to append to.</param>
    /// <remarks>
    ///     The inline carries the current revision state. Side effect: appends to
    ///     <paramref name="inlines"/> and clears <paramref name="text"/>.
    /// </remarks>
    private void FlushText(StringBuilder text, bool bold, bool italic, RunStyle style, List<WordInline> inlines)
    {
        if (text.Length == 0)
        {
            return;
        }

        inlines.Add(new WordInline(text.ToString(), bold, italic, Revision: _revision,
            Strike: style.Strike, DoubleStrike: style.DoubleStrike, Underline: style.Underline));
        text.Clear();
    }

    /// <summary>
    ///     The state threaded through one inline walk of a paragraph and its nested run containers.
    /// </summary>
    /// <remarks>
    ///     The run, hyperlink, field, and revision handlers all need the same part, complex-field
    ///     stack, image list, and furniture policy, and all report the same two flags back. Grouping
    ///     them keeps those handlers' signatures to what actually varies per call (the element and
    ///     the inline list it appends to). A fresh instance is used per walked paragraph.
    /// </remarks>
    /// <param name="part">The part the walked content belongs to, for image and hyperlink resolution.</param>
    /// <param name="images">The image list the walk appends to.</param>
    /// <param name="stripFurniture">Whether page-numbering field results are stripped (headers and footers).</param>
    private sealed class RunWalk(OpenXmlPartContainer part, List<WordImageRef> images, bool stripFurniture)
    {
        /// <summary>Gets the part the walked content belongs to.</summary>
        public OpenXmlPartContainer Part { get; } = part;

        /// <summary>Gets the active complex-field frames.</summary>
        public Stack<FieldFrame> Fields { get; } = new();

        /// <summary>Gets the image list the walk appends to.</summary>
        public List<WordImageRef> Images { get; } = images;

        /// <summary>Gets a value indicating whether page-numbering field results are stripped.</summary>
        public bool StripFurniture { get; } = stripFurniture;

        /// <summary>Gets or sets a value indicating whether a page break was seen.</summary>
        public bool PageBreak { get; set; }

        /// <summary>Gets or sets a value indicating whether a page-numbering furniture field was seen.</summary>
        public bool HadFurnitureField { get; set; }
    }

    /// <summary>Redline-mode formatting carried by one run.</summary>
    /// <param name="Strike">Whether the run is single-struck.</param>
    /// <param name="DoubleStrike">Whether the run is double-struck.</param>
    /// <param name="Underline">Whether the run is underlined.</param>
    private readonly record struct RunStyle(bool Strike, bool DoubleStrike, bool Underline)
    {
        /// <summary>Gets the style of a run with no redline-mode formatting.</summary>
        public static RunStyle None => default;
    }

    /// <summary>
    ///     Appends a hyperlink's text as a single linked inline.
    /// </summary>
    /// <param name="hyperlink">The hyperlink element.</param>
    /// <param name="inlines">The inline list to append to.</param>
    /// <param name="walk">The walk state; its <see cref="RunWalk.PageBreak"/> and <see cref="RunWalk.HadFurnitureField"/> flags are set as they are seen.</param>
    /// <remarks>
    ///     When the content carries any revision or redline formatting, each inner run keeps its own
    ///     state and link; otherwise the text is flattened into one linked inline as before.
    ///     Side effect: appends to <paramref name="inlines"/>.
    /// </remarks>
    private void AppendHyperlink(W.Hyperlink hyperlink, List<WordInline> inlines, RunWalk walk)
    {
        var inner = new List<WordInline>();
        WalkContainer(hyperlink, inner, walk);

        var href = ResolveHyperlink(hyperlink, walk.Part);
        if (inner.Any(inline => inline.Revision != WordInlineRevision.None || inline.Strike || inline.DoubleStrike || inline.Underline))
        {
            foreach (var inline in inner)
            {
                inlines.Add(inline.Raw || inline.Text.Trim().Length == 0 ? inline : inline with { Href = href });
            }

            return;
        }

        var text = string.Concat(inner.Select(inline => inline.Text)).Trim();
        if (text.Length == 0)
        {
            return;
        }

        inlines.Add(new WordInline(text, Href: href));
    }

    /// <summary>
    ///     Appends the cached result of a simple field, honoring furniture stripping.
    /// </summary>
    /// <param name="field">The simple field element.</param>
    /// <param name="inlines">The inline list to append to.</param>
    /// <param name="walk">The walk state; its <see cref="RunWalk.PageBreak"/> and <see cref="RunWalk.HadFurnitureField"/> flags are set as they are seen.</param>
    /// <remarks>Side effect: appends to <paramref name="inlines"/>.</remarks>
    private void AppendSimpleField(W.SimpleField field, List<WordInline> inlines, RunWalk walk)
    {
        var furniture = IsFurnitureInstruction(field.Instruction?.Value);
        if (furniture)
        {
            walk.HadFurnitureField = true;
            if (walk.StripFurniture)
            {
                return;
            }
        }

        WalkContainer(field, inlines, walk);
    }

    /// <summary>
    ///     Updates the complex-field frame stack for a field character.
    /// </summary>
    /// <param name="fields">The field frame stack.</param>
    /// <param name="fieldChar">The field character.</param>
    /// <returns><see langword="true"/> when this character opens the result of a furniture field; otherwise <see langword="false"/>.</returns>
    /// <remarks>Side effect: mutates <paramref name="fields"/>.</remarks>
    internal static bool UpdateFieldState(Stack<FieldFrame> fields, W.FieldChar fieldChar)
    {
        switch (fieldChar.FieldCharType?.Value)
        {
            case W.FieldCharValues f when f == W.FieldCharValues.Begin:
                fields.Push(new FieldFrame());
                break;

            case W.FieldCharValues f when f == W.FieldCharValues.Separate && fields.Count > 0:
                var frame = fields.Peek();
                frame.InResult = true;
                frame.Furniture = IsFurnitureInstruction(frame.Instruction.ToString());
                return frame.Furniture;

            case W.FieldCharValues f when f == W.FieldCharValues.End && fields.Count > 0:
                fields.Pop();
                break;

            default:
                break;
        }

        return false;
    }

    /// <summary>
    ///     Accumulates field-code text into the innermost open complex field.
    /// </summary>
    /// <param name="fields">The field frame stack.</param>
    /// <param name="code">The field-code element.</param>
    /// <remarks>Side effect: mutates the top frame of <paramref name="fields"/>. Shared with the revision scanner.</remarks>
    internal static void AppendFieldInstruction(Stack<FieldFrame> fields, OpenXmlElement code)
    {
        if (fields.Count > 0)
        {
            fields.Peek().Instruction.Append(code.InnerText);
        }
    }

    /// <summary>
    ///     Determines whether the current field text should be skipped.
    /// </summary>
    /// <param name="fields">The active field frames.</param>
    /// <param name="stripFurniture">Whether furniture fields are being stripped.</param>
    /// <returns><see langword="true"/> when the text is a field definition or stripped furniture; otherwise <see langword="false"/>.</returns>
    /// <remarks>Field-definition text (before the separator) is never content; furniture results are stripped on request. Pure.</remarks>
    internal static bool SkipText(Stack<FieldFrame> fields, bool stripFurniture)
    {
        if (fields.Count == 0)
        {
            return false;
        }

        var frame = fields.Peek();
        return !frame.InResult || (frame.Furniture && stripFurniture);
    }

    /// <summary>
    ///     Collects the images referenced by a drawing, choosing each image's naming and description
    ///     text from the sources the document offers.
    /// </summary>
    /// <param name="drawing">The drawing element.</param>
    /// <param name="part">The part the drawing's relationships are scoped to.</param>
    /// <param name="images">The image list to append to.</param>
    /// <remarks>
    ///     Gathers candidate text in preference order (author description, title, adjacent caption,
    ///     object name, nearest preceding heading) and hands it to <see cref="WordOpenXmlImageReader"/>,
    ///     which appends the media-name fallback and applies the shared policy. Side effect: appends
    ///     to <paramref name="images"/>.
    /// </remarks>
    private void CollectImage(W.Drawing drawing, OpenXmlPartContainer part, List<WordImageRef> images)
    {
        var candidates = GatherImageTextCandidates(drawing, part);
        foreach (var blip in drawing.Descendants<A.Blip>())
        {
            var image = WordOpenXmlImageReader.Resolve(part, blip.Embed?.Value, candidates);
            if (image is not null)
            {
                images.Add(image);
            }
        }
    }

    /// <summary>
    ///     Gathers the document-supplied text candidates for a drawing, in preference order.
    /// </summary>
    /// <param name="drawing">The drawing element.</param>
    /// <param name="part">The part the drawing belongs to, for reading an adjacent caption.</param>
    /// <returns>The candidates: author description, title, caption, object name, and nearest heading.</returns>
    /// <remarks>
    ///     The <c>wp:docPr/@descr</c> and <c>wp:docPr/@title</c> are the author's alt text and title;
    ///     the caption is the adjacent <c>Caption</c>-styled paragraph read through the field-aware
    ///     walker so its <c>SEQ</c> numbering is included structurally; the object name is
    ///     <c>pic:cNvPr/@name</c>; the heading is the nearest preceding body heading. The media part
    ///     name is not gathered here — the image reader appends it as the final fallback. Read-only.
    /// </remarks>
    private List<ImageTextCandidate> GatherImageTextCandidates(W.Drawing drawing, OpenXmlPartContainer part)
    {
        var docProperties = drawing.Descendants<WP.DocProperties>().FirstOrDefault();
        var pictureName = drawing.Descendants<PIC.NonVisualDrawingProperties>().FirstOrDefault()?.Name?.Value;

        return
        [
            new ImageTextCandidate(docProperties?.Description?.Value, ImageTextSource.Description),
            new ImageTextCandidate(docProperties?.Title?.Value, ImageTextSource.Title),
            new ImageTextCandidate(FindAdjacentCaption(drawing, part), ImageTextSource.Caption),
            new ImageTextCandidate(pictureName, ImageTextSource.PictureName),
            new ImageTextCandidate(_currentHeading, ImageTextSource.Heading)
        ];
    }

    /// <summary>
    ///     Reads the text of a <c>Caption</c>-styled paragraph adjacent to a drawing, when present.
    /// </summary>
    /// <param name="drawing">The drawing whose caption is sought.</param>
    /// <param name="part">The part the caption paragraph belongs to, for the field-aware walk.</param>
    /// <returns>The caption text, or <see langword="null"/> when no adjacent caption exists.</returns>
    /// <remarks>
    ///     A caption follows or precedes the image's paragraph. Its text is read through the same
    ///     field-aware walker the body uses, so a <c>SEQ</c> field's rendered number is included as a
    ///     field <em>result</em> rather than by matching digits in text. Read-only.
    /// </remarks>
    private string? FindAdjacentCaption(W.Drawing drawing, OpenXmlPartContainer part)
    {
        var paragraph = drawing.Ancestors<W.Paragraph>().FirstOrDefault();
        if (paragraph is null)
        {
            return null;
        }

        var caption = AdjacentCaptionParagraph(paragraph);
        return caption is null ? null : ReadParagraphText(part, caption);
    }

    /// <summary>
    ///     Finds the caption paragraph adjacent to an image's paragraph, preferring the one after it.
    /// </summary>
    /// <param name="paragraph">The image's paragraph.</param>
    /// <returns>The adjacent <c>Caption</c>-styled paragraph, or <see langword="null"/> when none.</returns>
    /// <remarks>A figure caption conventionally follows the figure, so the following paragraph is preferred. Pure.</remarks>
    private static W.Paragraph? AdjacentCaptionParagraph(W.Paragraph paragraph)
    {
        var following = FirstParagraphSibling(paragraph, forward: true);
        if (following is not null && IsCaptionStyle(following))
        {
            return following;
        }

        var preceding = FirstParagraphSibling(paragraph, forward: false);
        return preceding is not null && IsCaptionStyle(preceding) ? preceding : null;
    }

    /// <summary>
    ///     Finds the first paragraph sibling in a direction, skipping non-paragraph siblings.
    /// </summary>
    /// <param name="element">The element to search out from.</param>
    /// <param name="forward"><see langword="true"/> to search following siblings; otherwise preceding.</param>
    /// <returns>The nearest paragraph sibling, or <see langword="null"/> when none.</returns>
    /// <remarks>Skips intervening bookmarks and properties so an immediately adjacent caption is still found. Pure.</remarks>
    private static W.Paragraph? FirstParagraphSibling(OpenXmlElement element, bool forward)
    {
        var sibling = forward ? element.NextSibling() : element.PreviousSibling();
        while (sibling is not null)
        {
            if (sibling is W.Paragraph paragraph)
            {
                return paragraph;
            }

            sibling = forward ? sibling.NextSibling() : sibling.PreviousSibling();
        }

        return null;
    }

    /// <summary>
    ///     Reports whether a paragraph uses the <c>Caption</c> style.
    /// </summary>
    /// <param name="paragraph">The paragraph to test.</param>
    /// <returns><see langword="true"/> when the paragraph's style resolves to <c>Caption</c>; otherwise <see langword="false"/>.</returns>
    /// <remarks>Structural: identified by style id, matching how headings are classified, not by content. Pure.</remarks>
    private static bool IsCaptionStyle(W.Paragraph paragraph)
    {
        var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
        if (styleId is null)
        {
            return false;
        }

        var normalized = styleId.Replace(" ", string.Empty, StringComparison.Ordinal);
        return string.Equals(normalized, "Caption", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Reads the visible text of a paragraph through the field-aware inline walker.
    /// </summary>
    /// <param name="part">The part the paragraph belongs to.</param>
    /// <param name="paragraph">The paragraph to read.</param>
    /// <returns>The concatenated inline text, which may be empty.</returns>
    /// <remarks>
    ///     Reuses the same walk the body uses so a caption's field results (for example a <c>SEQ</c>
    ///     number) are surfaced structurally; any nested images are discarded here because only the
    ///     caption text is wanted. Read-only.
    /// </remarks>
    private string ReadParagraphText(OpenXmlPartContainer part, W.Paragraph paragraph)
    {
        var inlines = WalkParagraphInlines(part, paragraph, discardedImages: []);
        return string.Concat(inlines.Where(inline => inline.Revision != WordInlineRevision.Deleted)
            .Select(inline => inline.Text)).Trim();
    }

    /// <summary>
    ///     Appends a footnote reference marker and collects the footnote body.
    /// </summary>
    /// <param name="reference">The footnote reference.</param>
    /// <param name="part">The part for footnote image resolution.</param>
    /// <param name="inlines">The inline list to append the marker to.</param>
    /// <remarks>Side effect: appends a raw marker inline and records the footnote body.</remarks>
    private void AppendFootnote(W.FootnoteReference reference, OpenXmlPartContainer part, List<WordInline> inlines)
    {
        var id = reference.Id?.Value;
        if (id is null || !_footnotesById.TryGetValue((int)id.Value, out var footnote))
        {
            return;
        }

        var ordinal = _footnoteBodies.Count + 1;
        inlines.Add(new WordInline($"[^{ordinal.ToString(CultureInfo.InvariantCulture)}]", Raw: true, Revision: _revision));

        var bodyInlines = new List<WordInline>();
        var images = new List<WordImageRef>();

        // Relationships inside a footnote body (for example a picture) belong to the footnotes part
        var footnotePart = (part as MainDocumentPart)?.FootnotesPart ?? part;

        // The footnote body is its own context: the marker's revision state must not leak into it
        var outerRevision = _revision;
        _revision = WordInlineRevision.None;
        try
        {
            foreach (var paragraph in footnote.Elements<W.Paragraph>())
            {
                WalkContainer(paragraph, bodyInlines, new RunWalk(footnotePart, images, stripFurniture: false));
            }
        }
        finally
        {
            _revision = outerRevision;
        }

        _footnoteBodies.Add(bodyInlines);
    }

    /// <summary>
    ///     Builds a table model from a table element, or reports it empty.
    /// </summary>
    /// <param name="part">The part for image resolution.</param>
    /// <param name="table">The table element.</param>
    /// <returns>The table model, or <see langword="null"/> when the table has no cell content.</returns>
    /// <remarks>
    ///     Horizontal merges pad the grid with empty cells, vertical-merge continuations are emptied,
    ///     and nested tables are flattened; each is counted so the caller can report the flattening.
    ///     Read-only.
    /// </remarks>
    private WordTableModel? BuildTable(OpenXmlPartContainer part, W.Table table)
    {
        var rows = new List<IReadOnlyList<WordTableCell>>();
        var merged = 0;
        var nested = 0;
        var firstRowIsHeader = false;
        var rowElements = table.Elements<W.TableRow>().ToList();

        for (var rowIndex = 0; rowIndex < rowElements.Count; rowIndex++)
        {
            var rowElement = rowElements[rowIndex];

            // A tracked row deletion is dropped from the accepted view; in markup mode the row stays
            // and its text carries the deletion (or insertion) marker
            var rowRevision = RevisionOf(rowElement.TableRowProperties?.GetFirstChild<W.Deleted>(),
                rowElement.TableRowProperties?.GetFirstChild<W.Inserted>());
            if (rowRevision == WordInlineRevision.Deleted && !_markup)
            {
                continue;
            }

            if (rows.Count == 0)
            {
                firstRowIsHeader = IsHeaderRow(rowElement);
            }

            var (cells, mergedInRow, nestedInRow) = BuildRowCells(part, rowElement, rowRevision);
            merged += mergedInRow;
            nested += nestedInRow;
            rows.Add(cells);
        }

        var hasContent = rows.Any(row => row.Any(cell =>
            cell.Content.Any(inline => !string.IsNullOrWhiteSpace(inline.Text))));
        return hasContent ? new WordTableModel(rows, firstRowIsHeader, merged, nested) : null;
    }

    /// <summary>
    ///     Builds the grid cells of one table row, padding merges and applying tracked-change state.
    /// </summary>
    /// <param name="part">The part for image resolution.</param>
    /// <param name="rowElement">The row element.</param>
    /// <param name="rowRevision">The row's own tracked-change state, which overrides any cell state.</param>
    /// <returns>The row's cells and the number of merged and nested-table cells it contributed.</returns>
    /// <remarks>
    ///     A horizontal merge pads the grid with empty cells and a vertical-merge continuation is
    ///     emptied, so the row keeps the table's column count. Read-only.
    /// </remarks>
    private (List<WordTableCell> Cells, int Merged, int Nested) BuildRowCells(
        OpenXmlPartContainer part, W.TableRow rowElement, WordInlineRevision rowRevision)
    {
        var cells = new List<WordTableCell>();
        var merged = 0;
        var nested = 0;
        foreach (var cellElement in rowElement.Elements<W.TableCell>())
        {
            var cellRevision = RevisionOf(cellElement.TableCellProperties?.GetFirstChild<W.CellDeletion>(),
                cellElement.TableCellProperties?.GetFirstChild<W.CellInsertion>());
            var effective = rowRevision != WordInlineRevision.None ? rowRevision : cellRevision;
            var (content, nestedInCell) = BuildCellContent(part, cellElement);
            nested += nestedInCell;
            content = ApplyCellRevision(content, effective);

            if (IsVerticalMergeContinuation(cellElement))
            {
                cells.Add(new WordTableCell([]));
                merged++;
            }
            else
            {
                cells.Add(content);
            }

            var span = GridSpanOf(cellElement);
            for (var extra = 1; extra < span; extra++)
            {
                cells.Add(new WordTableCell([]));
                merged++;
            }
        }

        return (cells, merged, nested);
    }

    /// <summary>
    ///     Applies a cell's effective tracked-change state to its content.
    /// </summary>
    /// <param name="content">The cell content as walked.</param>
    /// <param name="effective">The effective revision of the cell (the row's, else the cell's own).</param>
    /// <returns>The content to show for the cell in the current rendering mode.</returns>
    /// <remarks>
    ///     A deleted cell is emptied in the accepted view; in markup mode an inserted or deleted cell
    ///     tags every untagged inline with its state so the change stays visible. Pure.
    /// </remarks>
    private WordTableCell ApplyCellRevision(WordTableCell content, WordInlineRevision effective)
    {
        if (effective == WordInlineRevision.Deleted && !_markup)
        {
            return new WordTableCell([]);
        }

        if (_markup && effective != WordInlineRevision.None)
        {
            return new WordTableCell(content.Content
                .Select(inline => inline.Raw || inline.Revision != WordInlineRevision.None
                    ? inline
                    : inline with { Revision = effective })
                .ToList());
        }

        return content;
    }

    /// <summary>
    ///     Walks one paragraph with a fresh field context and returns its inlines.
    /// </summary>
    /// <param name="part">The part the paragraph belongs to, for image and hyperlink resolution.</param>
    /// <param name="paragraph">The paragraph to walk.</param>
    /// <param name="discardedImages">The list that receives any images found, which the caller does not surface.</param>
    /// <returns>The paragraph's inlines, which may be empty.</returns>
    /// <remarks>
    ///     Used where only a paragraph's text matters (captions, table cells): page breaks and
    ///     furniture fields are irrelevant there, so the walk's flags are ignored. Side effect: appends
    ///     to <paramref name="discardedImages"/>.
    /// </remarks>
    private List<WordInline> WalkParagraphInlines(
        OpenXmlPartContainer part, W.Paragraph paragraph, List<WordImageRef> discardedImages)
    {
        var inlines = new List<WordInline>();
        WalkContainer(paragraph, inlines, new RunWalk(part, discardedImages, stripFurniture: false));
        return inlines;
    }

    /// <summary>
    ///     Appends one line of cell content, separated from earlier content by a hard break.
    /// </summary>
    /// <param name="cellInlines">The cell's accumulated inlines.</param>
    /// <param name="line">The inlines of the line to append; nothing is appended when empty.</param>
    /// <param name="joinWithBreak">Whether a hard break separates the line from earlier content.</param>
    /// <remarks>Side effect: appends to <paramref name="cellInlines"/>.</remarks>
    private static void AppendCellLine(List<WordInline> cellInlines, List<WordInline> line, bool joinWithBreak)
    {
        if (line.Count == 0)
        {
            return;
        }

        if (cellInlines.Count > 0 && joinWithBreak)
        {
            cellInlines.Add(new WordInline("\n", Raw: true));
        }

        cellInlines.AddRange(line);
    }

    /// <summary>
    ///     Builds a cell's inline content, flattening any nested tables.
    /// </summary>
    /// <param name="part">The part for image resolution.</param>
    /// <param name="cell">The cell element.</param>
    /// <returns>The cell content and the number of nested tables flattened into it.</returns>
    /// <remarks>
    ///     Paragraphs are joined by hard breaks; a nested table is rendered as break-joined rows in a
    ///     single raw inline because GFM cannot nest a table. Read-only.
    /// </remarks>
    private (WordTableCell Cell, int Nested) BuildCellContent(OpenXmlPartContainer part, W.TableCell cell)
    {
        var inlines = new List<WordInline>();
        var nested = 0;
        var mergeNext = false;

        foreach (var element in cell.ChildElements)
        {
            switch (element)
            {
                case W.Paragraph paragraph:
                    // Images inside a cell are not surfaced in the table; only its text is
                    var paragraphInlines = WalkParagraphInlines(part, paragraph, discardedImages: []);
                    AppendCellLine(inlines, paragraphInlines, joinWithBreak: !mergeNext);

                    // A deleted paragraph mark merges this paragraph with the next, so no break joins them
                    mergeNext = HasDeletedParagraphMark(paragraph);
                    break;

                case W.Table innerTable:
                    nested++;
                    var flattened = FlattenNestedTable(part, innerTable);
                    if (flattened.Length > 0)
                    {
                        AppendCellLine(inlines, [new WordInline(flattened, Raw: true)], joinWithBreak: true);
                    }

                    break;

                default:
                    break;
            }
        }

        return (new WordTableCell(inlines), nested);
    }

    /// <summary>
    ///     Flattens a nested table into break-joined rows for a parent cell.
    /// </summary>
    /// <param name="part">The part for image resolution.</param>
    /// <param name="table">The nested table.</param>
    /// <returns>The flattened rows as markdown, joined by hard breaks.</returns>
    /// <remarks>Read-only.</remarks>
    private string FlattenNestedTable(OpenXmlPartContainer part, W.Table table)
    {
        var lines = new List<string>();
        foreach (var row in table.Elements<W.TableRow>())
        {
            var cellTexts = new List<string>();
            foreach (var cell in row.Elements<W.TableCell>())
            {
                var (content, _) = BuildCellContent(part, cell);
                var text = WordMarkdownWriter.RenderInlines(content.Content).Replace("  \n", " ", StringComparison.Ordinal)
                    .Replace("\n", " ", StringComparison.Ordinal).Trim();
                if (text.Length > 0)
                {
                    cellTexts.Add(text);
                }
            }

            if (cellTexts.Count > 0)
            {
                // The separator is escaped: a bare pipe would split the enclosing table cell
                lines.Add(string.Join(" \\| ", cellTexts));
            }
        }

        return string.Join("<br>", lines);
    }

    /// <summary>
    ///     Builds the document-control section from headers and footers, once and deduplicated.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="body">The document body, whose section properties reference the parts.</param>
    /// <returns>The surviving subsections, the parts found, the empty parts omitted, and the page-furniture parts omitted.</returns>
    /// <remarks>
    ///     Furniture is detected structurally, by field instruction, never by matching rendered text.
    ///     Identical rendered content across sections collapses to one entry. The two omission counts
    ///     are kept apart so each can be reported with its own matching wording — an empty part and a
    ///     furniture-only part are distinct expected cases, never described by one another's text.
    ///     Read-only.
    /// </remarks>
    private (IReadOnlyList<WordDocumentControlSection> Sections, int Found, int EmptyParts, int FurnitureParts,
        IReadOnlyDictionary<string, string> PartLabels)
        BuildDocumentControl(MainDocumentPart mainPart, W.Body? body)
    {
        var references = CollectHeaderFooterReferences(mainPart, body);
        var headerSurvivors = new List<IReadOnlyList<WordBlock>>();
        var footerSurvivors = new List<IReadOnlyList<WordBlock>>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var empty = new Dictionary<string, string>();
        var partSurvivor = new Dictionary<string, (bool IsHeader, int Index)>(StringComparer.Ordinal);

        var found = 0;
        var emptyParts = 0;
        var furnitureParts = 0;

        foreach (var (isHeader, part) in references)
        {
            found++;
            var blocks = RenderPartBlocks(part, out var hadFurnitureField);
            if (!HasVisibleContent(blocks))
            {
                // Classify the omission by cause so each is reported with its own matching wording:
                // a part that carried only page-numbering fields is furniture; otherwise it was empty.
                if (hadFurnitureField)
                {
                    furnitureParts++;
                }
                else
                {
                    emptyParts++;
                }

                continue;
            }

            var key = (isHeader ? "H|" : "F|") + WordMarkdownWriter.WriteBlocks(blocks, empty) + ImageFingerprint(blocks);
            var survivors = isHeader ? headerSurvivors : footerSurvivors;
            if (!seen.TryGetValue(key, out var survivorIndex))
            {
                survivorIndex = survivors.Count;
                seen[key] = survivorIndex;
                survivors.Add(blocks);
            }

            partSurvivor[part.Uri.OriginalString] = (isHeader, survivorIndex);
        }

        var sections = new List<WordDocumentControlSection>();
        AddLabeledSections(sections, "Header", headerSurvivors);
        AddLabeledSections(sections, "Footer", footerSurvivors);

        // Map each surviving part to the label content.md gives its section, so a revision location
        // can be searched for there
        var partLabels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (uri, (isHeader, index)) in partSurvivor)
        {
            var count = (isHeader ? headerSurvivors : footerSurvivors).Count;
            var kind = isHeader ? "Header" : "Footer";
            partLabels[uri] = count == 1 ? kind : $"{kind} ({(index + 1).ToString(CultureInfo.InvariantCulture)})";
        }

        return (sections, found, emptyParts, furnitureParts, partLabels);
    }

    /// <summary>
    ///     Builds a content fingerprint of the images in a block sequence.
    /// </summary>
    /// <param name="blocks">The blocks to fingerprint.</param>
    /// <returns>A string identifying each image by content hash in order, empty when there are none.</returns>
    /// <remarks>
    ///     The rendered text of a header or footer omits images, so two parts differing only in a logo
    ///     would otherwise collapse to one. Pure.
    /// </remarks>
    private static string ImageFingerprint(IReadOnlyList<WordBlock> blocks)
    {
        var builder = new StringBuilder();
        foreach (var block in blocks)
        {
            if (block is { Kind: WordBlockKind.Image, Image: { } image })
            {
                builder.Append("|IMG:").Append(Convert.ToHexString(SHA256.HashData(image.Bytes)));
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Renders a header or footer part into blocks with furniture stripped.
    /// </summary>
    /// <param name="part">The header or footer part.</param>
    /// <param name="hadFurnitureField">Set to <see langword="true"/> when the part carried a furniture field.</param>
    /// <returns>The rendered blocks.</returns>
    /// <remarks>Read-only.</remarks>
    private List<WordBlock> RenderPartBlocks(OpenXmlPart part, out bool hadFurnitureField)
    {
        hadFurnitureField = false;
        var blocks = new List<WordBlock>();
        var root = (part as HeaderPart)?.Header as OpenXmlElement ?? (part as FooterPart)?.Footer;
        if (root is null)
        {
            return blocks;
        }

        FlushCarry([]);
        foreach (var element in root.ChildElements)
        {
            switch (element)
            {
                case W.Paragraph paragraph:
                    hadFurnitureField |= AppendParagraphTrackingFurniture(blocks, part, paragraph);
                    break;

                case W.Table table:
                    FlushCarry(blocks);
                    var model = BuildTable(part, table);
                    if (model is not null)
                    {
                        blocks.Add(new WordBlock(WordBlockKind.Table, Table: model));
                    }

                    break;

                default:
                    break;
            }
        }

        FlushCarry(blocks);
        return blocks;
    }

    /// <summary>
    ///     Appends a header or footer paragraph, stripping furniture and reporting whether any was seen.
    /// </summary>
    /// <param name="blocks">The block list to append to.</param>
    /// <param name="part">The part for image resolution.</param>
    /// <param name="paragraph">The paragraph to render.</param>
    /// <returns><see langword="true"/> when the paragraph carried a furniture field; otherwise <see langword="false"/>.</returns>
    /// <remarks>Side effect: appends to <paramref name="blocks"/>.</remarks>
    private bool AppendParagraphTrackingFurniture(List<WordBlock> blocks, OpenXmlPartContainer part, W.Paragraph paragraph)
    {
        // Same carry/flush merge as the body: a deleted paragraph mark joins this paragraph to the next
        var inlines = new List<WordInline>(_carryInlines);
        var images = new List<WordImageRef>(_carryImages);
        var walk = new RunWalk(part, images, stripFurniture: true) { PageBreak = _carryPageBreak };
        _carryInlines.Clear();
        _carryImages.Clear();
        _carryPageBreak = false;
        WalkContainer(paragraph, inlines, walk);
        var pageBreak = walk.PageBreak;
        var hadFurnitureField = walk.HadFurnitureField;

        if (HasDeletedParagraphMark(paragraph))
        {
            _carryInlines.AddRange(inlines);
            _carryImages.AddRange(images);
            _carryPageBreak = pageBreak;
            return hadFurnitureField;
        }

        if (HasVisibleText(inlines))
        {
            blocks.Add(new WordBlock(WordBlockKind.Paragraph, inlines));
        }

        foreach (var image in images)
        {
            blocks.Add(new WordBlock(WordBlockKind.Image, Image: image));
        }

        return hadFurnitureField;
    }

    /// <summary>
    ///     Collects the header and footer parts referenced by every section, in document order.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="body">The document body.</param>
    /// <returns>The referenced parts, each tagged as a header or footer.</returns>
    /// <remarks>Read-only.</remarks>
    private static List<(bool IsHeader, OpenXmlPart Part)> CollectHeaderFooterReferences(
        MainDocumentPart mainPart, W.Body? body)
    {
        var result = new List<(bool, OpenXmlPart)>();
        if (body is null)
        {
            return result;
        }

        var sectionProperties = body.Descendants<W.SectionProperties>().ToList();
        foreach (var section in sectionProperties)
        {
            foreach (var reference in section.Elements<W.HeaderReference>())
            {
                if (TryResolvePart(mainPart, reference.Id?.Value) is { } part)
                {
                    result.Add((true, part));
                }
            }

            foreach (var reference in section.Elements<W.FooterReference>())
            {
                if (TryResolvePart(mainPart, reference.Id?.Value) is { } part)
                {
                    result.Add((false, part));
                }
            }
        }

        return result;
    }

    /// <summary>
    ///     Resolves a relationship id to a header or footer part.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="id">The relationship id, or <see langword="null"/>.</param>
    /// <returns>
    ///     The resolved part, or <see langword="null"/> when the main part declares no relationship with
    ///     the id or the part is neither a header nor a footer part.
    /// </returns>
    /// <remarks>
    ///     Read-only. A section that names a relationship the main part does not declare is malformed;
    ///     that header or footer is skipped rather than failing the whole document.
    /// </remarks>
    private static OpenXmlPart? TryResolvePart(MainDocumentPart mainPart, string? id)
    {
        if (string.IsNullOrEmpty(id) || !mainPart.TryGetPartById(id, out var part))
        {
            return null;
        }

        return part is HeaderPart or FooterPart ? part : null;
    }

    /// <summary>
    ///     Adds one labeled subsection per surviving header or footer.
    /// </summary>
    /// <param name="sections">The section list to append to.</param>
    /// <param name="kind">The kind label (<c>Header</c> or <c>Footer</c>).</param>
    /// <param name="survivors">The distinct surviving block sequences.</param>
    /// <remarks>A single survivor is labeled by kind; multiples are numbered. Side effect: appends.</remarks>
    private static void AddLabeledSections(
        List<WordDocumentControlSection> sections, string kind, List<IReadOnlyList<WordBlock>> survivors)
    {
        for (var index = 0; index < survivors.Count; index++)
        {
            var label = survivors.Count == 1
                ? kind
                : $"{kind} ({(index + 1).ToString(CultureInfo.InvariantCulture)})";
            sections.Add(new WordDocumentControlSection(label, survivors[index]));
        }
    }

    /// <summary>
    ///     Builds the comments list from the comments part.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <returns>The comments, author-attributed and location-hinted, in document order.</returns>
    /// <remarks>
    ///     <para>
    ///         A comment with no text is dropped, because it says nothing — the same rule the Excel,
    ///         PowerPoint, and PDF readers apply, so the model-level invariant "no comment without
    ///         text" holds for every format. A schema-valid <c>w:comment</c> carrying no runs arises
    ///         in practice from a reviewer inserting a comment without typing and from a comment
    ///         whose runs are all tracked deletions, and admitting one would produce a review-comment
    ///         entry attributing an empty remark to a named person.
    ///     </para>
    ///     <para>
    ///         A dropped comment whose only content was a picture or ink is counted in
    ///         <see cref="_commentsWithUnreadableContent"/> instead of passing silently: the reviewer
    ///         did leave a remark there, so the emitter states that shortfall as an extraction note.
    ///         A wholly empty comment is not counted, because nothing was lost and a note would
    ///         assert a shortfall that did not occur. Read-only.
    ///     </para>
    /// </remarks>
    private List<WordComment> BuildComments(MainDocumentPart mainPart)
    {
        var comments = new List<WordComment>();
        var part = mainPart.WordprocessingCommentsPart;
        if (part?.Comments is null)
        {
            return comments;
        }

        var elements = part.Comments.Elements<W.Comment>().ToList();

        // Resolve every location hint before walking any comment body: a body is walked through the
        // same container walk the document uses, so resolving first keeps a marker that happens to
        // sit inside one comment from being mistaken for a later comment's body anchor
        var locations = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var id in elements.Select(element => element.Id?.Value).OfType<string>())
        {
            locations[id] = FormatCommentLocation(id);
        }

        foreach (var comment in elements)
        {
            var inlines = new List<WordInline>();
            var images = new List<WordImageRef>();
            foreach (var paragraph in comment.Elements<W.Paragraph>())
            {
                WalkContainer(paragraph, inlines, new RunWalk(mainPart, images, stripFurniture: false));
            }

            var location = comment.Id?.Value is { } commentId && locations.TryGetValue(commentId, out var hint)
                ? hint
                : null;

            // A comment that reduces to nothing says nothing; one whose only content was a picture
            // or ink did carry a remark this backend cannot render, so that loss is counted
            if (string.IsNullOrWhiteSpace(WordMarkdownWriter.RenderPlainText(inlines)))
            {
                if (images.Count > 0)
                {
                    _commentsWithUnreadableContent++;
                }

                continue;
            }

            comments.Add(new WordComment(NullIfBlank(comment.Author?.Value), inlines, location));
        }

        return comments;
    }

    /// <summary>
    ///     Opens an anchored comment range so subsequent run text is captured as its snippet.
    /// </summary>
    /// <param name="id">The comment id from <c>w:commentRangeStart/@w:id</c>, or <see langword="null"/> when absent.</param>
    /// <remarks>
    ///     The anchor records the nearest preceding heading at the moment the range opens, which is
    ///     the section a reader would navigate to. Side effect: records the anchor and marks the
    ///     range open.
    /// </remarks>
    private void OpenCommentRange(string? id)
    {
        if (id is null)
        {
            return;
        }

        NoteCommentAnchor(id);
        if (!_openCommentRanges.Contains(id, StringComparer.Ordinal))
        {
            _openCommentRanges.Add(id);
        }
    }

    /// <summary>
    ///     Closes an anchored comment range so later run text no longer contributes to its snippet.
    /// </summary>
    /// <param name="id">The comment id from <c>w:commentRangeEnd/@w:id</c>, or <see langword="null"/> when absent.</param>
    /// <remarks>
    ///     An unmatched end marker is ignored rather than treated as an error: an edited document can
    ///     carry one, and a location hint is advisory. Side effect: marks the range closed.
    /// </remarks>
    private void CloseCommentRange(string? id)
    {
        if (id is not null)
        {
            _openCommentRanges.Remove(id);
        }
    }

    /// <summary>
    ///     Records that a comment id was anchored here, capturing the nearest preceding heading.
    /// </summary>
    /// <param name="id">The comment id, or <see langword="null"/> when the marker carries none.</param>
    /// <remarks>
    ///     The first anchor seen for an id wins, so a range start followed by its reference marker
    ///     keeps the heading the range opened under. Side effect: records the anchor.
    /// </remarks>
    private void NoteCommentAnchor(string? id)
    {
        if (id is null || _commentAnchors.ContainsKey(id))
        {
            return;
        }

        _commentAnchors[id] = new CommentAnchor(_currentHeading);
    }

    /// <summary>
    ///     Appends run text to every currently open comment range's snippet.
    /// </summary>
    /// <param name="text">The literal run text the walk just consumed.</param>
    /// <remarks>
    ///     Each snippet stops growing once it is long enough to be recognizable, so a comment
    ///     bracketing an entire section still costs only a short hint. Side effect: appends to the
    ///     open anchors.
    /// </remarks>
    private void AppendAnchoredText(string text)
    {
        if (_openCommentRanges.Count == 0 || string.IsNullOrEmpty(text))
        {
            return;
        }

        foreach (var id in _openCommentRanges)
        {
            if (_commentAnchors.TryGetValue(id, out var anchor))
            {
                anchor.AppendText(text);
            }
        }
    }

    /// <summary>
    ///     Formats a comment's location hint from the anchor captured during the body walk.
    /// </summary>
    /// <param name="id">The comment id to resolve.</param>
    /// <returns>
    ///     <c>§{Heading} — "{Snippet}"</c> when both were captured, <c>§{Heading}</c> or
    ///     <c>"{Snippet}"</c> when only one was, or <see langword="null"/> when the document carries
    ///     no usable anchor for the id.
    /// </returns>
    /// <remarks>
    ///     The hint degrades rather than inventing a position: a comment can exist with no anchor
    ///     markers at all in an edited or malformed document, and claiming a location there would be
    ///     a false provenance claim. Pure apart from reading the captured anchors.
    /// </remarks>
    private string? FormatCommentLocation(string id)
    {
        if (!_commentAnchors.TryGetValue(id, out var anchor))
        {
            return null;
        }

        var heading = NullIfBlank(anchor.Heading);
        var snippet = anchor.Snippet();

        return (heading, snippet) switch
        {
            (not null, not null) => $"§{heading} — \"{snippet}\"",
            (not null, null) => $"§{heading}",
            (null, not null) => $"\"{snippet}\"",
            _ => null
        };
    }

    /// <summary>
    ///     The anchor context captured for one comment id during the body walk.
    /// </summary>
    /// <remarks>
    ///     Holds the nearest preceding heading and a bounded accumulation of the bracketed run text.
    ///     Mutable by design: the walk fills it in as it passes the anchored runs.
    /// </remarks>
    private sealed class CommentAnchor
    {
        /// <summary>The accumulated bracketed text, bounded by <see cref="SnippetMaxLength"/> plus a lookahead character.</summary>
        private readonly StringBuilder _text = new();

        /// <summary>
        ///     Initializes a new anchor capturing the heading in force where the anchor was seen.
        /// </summary>
        /// <param name="heading">The nearest preceding heading text, or <see langword="null"/> when the anchor precedes every heading.</param>
        public CommentAnchor(string? heading) => Heading = heading;

        /// <summary>Gets the nearest preceding heading text, or <see langword="null"/> when there was none.</summary>
        public string? Heading { get; }

        /// <summary>
        ///     Appends bracketed run text, truncating to the bound so a single large run or
        ///     overlapping comment ranges cannot grow the accumulator past the stated limit.
        /// </summary>
        /// <param name="text">The literal run text to append.</param>
        /// <remarks>
        ///     One character beyond <see cref="SnippetMaxLength"/> is kept so <see cref="Snippet"/>
        ///     can tell a snippet that fits from one that was truncated; only the characters up to
        ///     that lookahead limit are ever appended, regardless of how long <paramref name="text"/>
        ///     is. Side effect: appends to the accumulated text.
        /// </remarks>
        public void AppendText(string text)
        {
            var capacity = SnippetMaxLength + 1 - _text.Length;
            if (capacity <= 0)
            {
                return;
            }

            _text.Append(text.Length <= capacity ? text : text[..capacity]);
        }

        /// <summary>
        ///     Renders the captured text as a single-line, length-bounded snippet.
        /// </summary>
        /// <returns>The snippet, or <see langword="null"/> when no bracketed text was captured.</returns>
        /// <remarks>
        ///     Internal whitespace — including the line breaks a run can carry — is collapsed to single
        ///     spaces so the hint stays on one line, and an over-long snippet is ellipsized rather than
        ///     cut mid-stream without a signal. Pure.
        /// </remarks>
        public string? Snippet()
        {
            var collapsed = string.Join(' ', _text.ToString()
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (collapsed.Length == 0)
            {
                return null;
            }

            return collapsed.Length <= SnippetMaxLength
                ? collapsed
                : collapsed[..SnippetMaxLength].TrimEnd() + "…";
        }
    }

    /// <summary>
    ///     Builds the numbering map from a numbering id and level to whether the list is ordered.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <returns>The numbering map, empty when the document defines no numbering.</returns>
    /// <remarks>A level's format decides ordering: any format other than bullet is ordered. Read-only.</remarks>
    private static Dictionary<int, Dictionary<int, bool>> BuildNumbering(MainDocumentPart mainPart)
    {
        var result = new Dictionary<int, Dictionary<int, bool>>();
        var numbering = mainPart.NumberingDefinitionsPart?.Numbering;
        if (numbering is null)
        {
            return result;
        }

        var abstractLevels = new Dictionary<int, Dictionary<int, bool>>();
        foreach (var abstractNum in numbering.Elements<W.AbstractNum>())
        {
            var id = abstractNum.AbstractNumberId?.Value;
            if (id is null)
            {
                continue;
            }

            var levels = new Dictionary<int, bool>();
            foreach (var level in abstractNum.Elements<W.Level>())
            {
                var levelIndex = level.LevelIndex?.Value ?? 0;
                var format = level.NumberingFormat?.Val?.Value;
                levels[levelIndex] = format is not null
                    && format != W.NumberFormatValues.Bullet && format != W.NumberFormatValues.None;
            }

            abstractLevels[id.Value] = levels;
        }

        foreach (var instance in numbering.Elements<W.NumberingInstance>())
        {
            var numId = instance.NumberID?.Value;
            var abstractId = instance.GetFirstChild<W.AbstractNumId>()?.Val?.Value;
            if (numId is not null && abstractId is not null && abstractLevels.TryGetValue(abstractId.Value, out var levels))
            {
                result[numId.Value] = levels;
            }
        }

        return result;
    }

    /// <summary>
    ///     Builds the footnote index from the footnotes part.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <returns>The footnote definitions indexed by id, empty when the document has none.</returns>
    /// <remarks>Read-only.</remarks>
    private static Dictionary<int, W.Footnote> BuildFootnoteIndex(MainDocumentPart mainPart)
    {
        var result = new Dictionary<int, W.Footnote>();
        var footnotes = mainPart.FootnotesPart?.Footnotes;
        if (footnotes is null)
        {
            return result;
        }

        foreach (var footnote in footnotes.Elements<W.Footnote>())
        {
            var id = footnote.Id?.Value;

            // The separator and continuation footnotes carry non-positive ids and are not content
            if (id is > 0)
            {
                result[(int)id.Value] = footnote;
            }
        }

        return result;
    }

    /// <summary>
    ///     Reads the producer-cached page count from the extended file properties.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>The page count, or <see langword="null"/> when absent or unparsable.</returns>
    /// <remarks>Open XML has no true page count; this value is producer-reported and never computed. Read-only.</remarks>
    private static int? ReadProducerPageCount(WordprocessingDocument document)
    {
        var pages = document.ExtendedFilePropertiesPart?.Properties?.Pages?.Text;
        return int.TryParse(pages, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ? count : null;
    }

    /// <summary>
    ///     Resolves a hyperlink element to its target URL.
    /// </summary>
    /// <param name="hyperlink">The hyperlink element.</param>
    /// <param name="part">The part carrying the hyperlink relationships.</param>
    /// <returns>The target URL, or <see langword="null"/> when it cannot be resolved.</returns>
    /// <remarks>Read-only.</remarks>
    private static string? ResolveHyperlink(W.Hyperlink hyperlink, OpenXmlPartContainer part)
    {
        var id = hyperlink.Id?.Value;
        if (string.IsNullOrEmpty(id) || part is not OpenXmlPart openXmlPart)
        {
            return null;
        }

        var relationship = openXmlPart.HyperlinkRelationships.FirstOrDefault(rel => rel.Id == id);
        return relationship?.Uri?.ToString();
    }

    /// <summary>
    ///     Maps a deletion and an insertion marker to a revision state.
    /// </summary>
    /// <param name="deletion">The deletion marker, or <see langword="null"/>.</param>
    /// <param name="insertion">The insertion marker, or <see langword="null"/>.</param>
    /// <returns>The state; a deletion wins over an insertion.</returns>
    /// <remarks>Pure.</remarks>
    private static WordInlineRevision RevisionOf(OpenXmlElement? deletion, OpenXmlElement? insertion)
    {
        if (deletion is not null)
        {
            return WordInlineRevision.Deleted;
        }

        return insertion is not null ? WordInlineRevision.Inserted : WordInlineRevision.None;
    }

    /// <summary>
    ///     Determines a paragraph's heading level from its style or outline level.
    /// </summary>
    /// <param name="paragraph">The paragraph.</param>
    /// <returns>The 1-based heading level, or zero when the paragraph is not a heading.</returns>
    /// <remarks>Style is authoritative; the outline level is the fallback. Pure.</remarks>
    internal static int DetermineHeadingLevel(W.Paragraph paragraph)
    {
        var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
        if (styleId is not null)
        {
            var normalized = styleId.Replace(" ", string.Empty, StringComparison.Ordinal);
            if (string.Equals(normalized, "Title", StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }

            if (normalized.StartsWith("Heading", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(normalized["Heading".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level)
                && level is >= 1 and <= 9)
            {
                return level;
            }
        }

        var outline = paragraph.ParagraphProperties?.OutlineLevel?.Val?.Value;
        return outline is >= 0 and <= 8 ? outline.Value + 1 : 0;
    }

    /// <summary>
    ///     Determines whether a paragraph is a list item, and its level and ordering.
    /// </summary>
    /// <param name="paragraph">The paragraph.</param>
    /// <param name="info">The resolved list info when the paragraph is a list item.</param>
    /// <returns><see langword="true"/> when the paragraph is a numbered or bulleted list item; otherwise <see langword="false"/>.</returns>
    /// <remarks>Ordering comes from the numbering definitions; an unknown numbering defaults to bulleted. Pure.</remarks>
    private bool TryGetListInfo(W.Paragraph paragraph, out WordListInfo info)
    {
        info = new WordListInfo(0, false);
        var numbering = paragraph.ParagraphProperties?.NumberingProperties;
        var numId = numbering?.NumberingId?.Val?.Value;
        if (numId is null or 0)
        {
            return false;
        }

        var level = numbering!.NumberingLevelReference?.Val?.Value ?? 0;
        var ordered = _numbering.TryGetValue(numId.Value, out var levels)
            && levels.TryGetValue(level, out var isOrdered) && isOrdered;
        info = new WordListInfo(level, ordered);
        return true;
    }

    /// <summary>
    ///     Reports whether a table row is a header row.
    /// </summary>
    /// <param name="row">The table row.</param>
    /// <returns><see langword="true"/> when the row is marked a repeated header row; otherwise <see langword="false"/>.</returns>
    /// <remarks>Pure.</remarks>
    private static bool IsHeaderRow(W.TableRow row)
    {
        var header = row.TableRowProperties?.GetFirstChild<W.TableHeader>();
        return header is not null && IsOnOffValueTrue(header.Val);
    }

    /// <summary>
    ///     Reports whether an on/off attribute value is "on", tolerating the full ST_OnOff value
    ///     set (<c>on</c>, <c>off</c>, <c>true</c>, <c>false</c>, <c>1</c>, <c>0</c>).
    /// </summary>
    /// <param name="value">The raw simple-type value, or <see langword="null"/>.</param>
    /// <returns>
    ///     <see langword="true"/> when absent or explicitly set to an "on" spelling
    ///     (<c>on</c>, <c>true</c>, or <c>1</c>); <see langword="false"/> for an explicit "off"
    ///     spelling and for any other, unrecognized value.
    /// </returns>
    /// <remarks>
    ///     Reads <see cref="OpenXmlSimpleType.InnerText"/> rather than a strongly typed
    ///     <c>Value</c> accessor: the Open XML SDK types <see cref="W.TableHeader"/>'s <c>Val</c> as
    ///     <c>EnumValue&lt;OnOffOnlyValues&gt;</c>, which recognizes only the "on"/"off" spellings
    ///     and throws <see cref="FormatException"/> on the "true"/"false"/"1"/"0" spellings that
    ///     Word itself writes and the OOXML ST_OnOff schema permits. Matches the "on" spellings
    ///     explicitly, rather than excluding only the "off" spellings, so a value outside the six
    ///     ST_OnOff spellings — a malformed document — is treated as <see langword="false"/> rather
    ///     than silently misreported as an enabled header row. Pure.
    /// </remarks>
    private static bool IsOnOffValueTrue(OpenXmlSimpleType? value) =>
        value is null || value.InnerText is "true" or "1" or "on";

    /// <summary>
    ///     Reports whether a cell is a vertical-merge continuation.
    /// </summary>
    /// <param name="cell">The table cell.</param>
    /// <returns><see langword="true"/> when the cell continues a vertical merge; otherwise <see langword="false"/>.</returns>
    /// <remarks>A merge element with no value (or a continue value) continues; a restart begins a new merge. Pure.</remarks>
    private static bool IsVerticalMergeContinuation(W.TableCell cell)
    {
        var merge = cell.TableCellProperties?.VerticalMerge;
        return merge is not null && (merge.Val is null || merge.Val.Value == W.MergedCellValues.Continue);
    }

    /// <summary>
    ///     Reads the horizontal span of a cell.
    /// </summary>
    /// <param name="cell">The table cell.</param>
    /// <returns>The number of grid columns the cell spans, at least one.</returns>
    /// <remarks>Pure.</remarks>
    private static int GridSpanOf(W.TableCell cell) =>
        Math.Max(1, cell.TableCellProperties?.GridSpan?.Val?.Value ?? 1);

    /// <summary>
    ///     Reports whether a run-property on/off toggle is enabled.
    /// </summary>
    /// <param name="toggle">The on/off property, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the property is present and not turned off.</returns>
    /// <remarks>An on/off element with no value defaults to on. Pure.</remarks>
    private static bool IsOn(W.OnOffType? toggle) =>
        toggle is not null && (toggle.Val is null || toggle.Val.Value);

    /// <summary>
    ///     Reports whether an inline list carries any visible text.
    /// </summary>
    /// <param name="inlines">The inlines to inspect.</param>
    /// <returns><see langword="true"/> when any inline has non-whitespace text.</returns>
    /// <remarks>Pure.</remarks>
    private static bool HasVisibleText(IReadOnlyList<WordInline> inlines) =>
        inlines.Any(inline => !string.IsNullOrWhiteSpace(inline.Text));

    /// <summary>
    ///     Reports whether a block sequence carries any visible content.
    /// </summary>
    /// <param name="blocks">The blocks to inspect.</param>
    /// <returns><see langword="true"/> when any block has visible text, an image, or a table.</returns>
    /// <remarks>Pure.</remarks>
    private static bool HasVisibleContent(IReadOnlyList<WordBlock> blocks) =>
        blocks.Any(block => block.Kind is WordBlockKind.Image or WordBlockKind.Table
            || (block.Inlines is not null && HasVisibleText(block.Inlines)));

    /// <summary>
    ///     Reports whether a field instruction is page-numbering furniture.
    /// </summary>
    /// <param name="instruction">The field instruction text, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the instruction's keyword is a furniture field.</returns>
    /// <remarks>
    ///     Structural: the instruction's first token is matched against the furniture set, so a
    ///     cross-reference such as <c>PAGEREF</c> is not misclassified and a revision string that
    ///     happens to contain digits is never mistaken for page numbering. Pure.
    /// </remarks>
    internal static bool IsFurnitureInstruction(string? instruction)
    {
        if (string.IsNullOrWhiteSpace(instruction))
        {
            return false;
        }

        var token = instruction.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return token is not null && FurnitureFieldInstructions.Contains(token);
    }

    /// <summary>
    ///     Detects a password-protected document by its OLE compound-file signature.
    /// </summary>
    /// <param name="stream">The seekable document stream, rewound to the start on return.</param>
    /// <exception cref="WordExtractionException">Thrown when the stream begins with the OLE compound-file signature.</exception>
    /// <remarks>
    ///     A password-protected <c>.docx</c> is wrapped in an OLE compound file rather than a ZIP;
    ///     detecting the signature lets this backend raise a clear message rather than the SDK's raw
    ///     package error. Read-only.
    /// </remarks>
    private static void ThrowIfPasswordProtected(Stream stream)
    {
        if (!stream.CanSeek)
        {
            return;
        }

        var header = new byte[OleCompoundFileSignature.Length];
        var read = stream.Read(header, 0, header.Length);
        stream.Position = 0;

        if (read == header.Length && header.AsSpan().SequenceEqual(OleCompoundFileSignature))
        {
            throw new WordExtractionException(
                "The document is password-protected; DocDown cannot open encrypted Word documents.");
        }
    }

    /// <summary>
    ///     Normalizes a blank metadata value to <see langword="null"/>.
    /// </summary>
    /// <param name="value">The metadata value, which may be blank.</param>
    /// <returns>The trimmed value, or <see langword="null"/> when it carries no information.</returns>
    /// <remarks>Unknown and empty are different facts, so a blank value is reported as absent. Pure.</remarks>
    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    ///     One frame of the complex-field state stack.
    /// </summary>
    /// <remarks>Tracks a field's accumulated instruction and whether its result is being emitted.</remarks>
    internal sealed class FieldFrame
    {
        /// <summary>Gets the accumulated field instruction text.</summary>
        public StringBuilder Instruction { get; } = new();

        /// <summary>Gets or sets a value indicating whether the field's result portion is active.</summary>
        public bool InResult { get; set; }

        /// <summary>Gets or sets a value indicating whether the field is page-numbering furniture.</summary>
        public bool Furniture { get; set; }
    }
}

/// <summary>
///     The exception the Word backend raises for a document it can recognize as unextractable — most
///     importantly a password-protected document — so Core can convert it into a clear structured
///     failure rather than surfacing a raw parser error.
/// </summary>
/// <remarks>
///     Core catches any exception a backend throws and converts it into a structured
///     <c>ExtractorFailed</c> failure with the full layout still written. This type exists so the
///     message that reaches the caller is the backend's own plain explanation (for example that the
///     document is encrypted) rather than the SDK's low-level XML error. Public because Core and
///     callers may reference the failure it produces.
/// </remarks>
public sealed class WordExtractionException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="WordExtractionException"/> class.
    /// </summary>
    /// <remarks>Provided for completeness; prefer the message-carrying constructors.</remarks>
    public WordExtractionException()
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="WordExtractionException"/> class with a message.
    /// </summary>
    /// <param name="message">The plain explanation of why the document cannot be extracted.</param>
    /// <remarks>The message is surfaced to the caller through the structured failure Core produces.</remarks>
    public WordExtractionException(string message) : base(message)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="WordExtractionException"/> class with a message
    ///     and an inner exception.
    /// </summary>
    /// <param name="message">The plain explanation of why the document cannot be extracted.</param>
    /// <param name="innerException">The underlying cause.</param>
    /// <remarks>Preserves the underlying cause while presenting a clear top-level message.</remarks>
    public WordExtractionException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
