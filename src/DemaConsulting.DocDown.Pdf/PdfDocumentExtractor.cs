using System.Globalization;
using DemaConsulting.DocDown.Core;
using DemaConsulting.PdfKit;
using DemaConsulting.PdfKit.CJK;
using DemaConsulting.PdfKit.Layout;
using DemaConsulting.PdfKit.Objects;
using PdfKitTextExtractor = DemaConsulting.PdfKit.PdfTextExtractor;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     The PDF backend: extracts text, embedded images, and document metadata from a PDF into the
///     DocDown output contract.
/// </summary>
/// <remarks>
///     <para>
///         This extractor is 100% managed and carries no native assets, which is both its strength
///         and the precise boundary of what it can promise. It reads the structure a PDF already
///         contains — glyphs, embedded images, annotations, and the document information dictionary
///         — through PdfKit, decodes individual embedded images through CanvasNet.Pdf's single-image
///         decoder, and does not rasterize pages, because page rendering belongs to the separate
///         Pdf.Rendering package. Extraction therefore focuses on the document content this managed
///         stack can honestly produce: markdown text, embedded-image files, reviewer comments, and
///         the PDF's own document metadata.
///     </para>
///     <para>
///         Because nothing about this backend is environment-dependent — no native binary to locate,
///         no external application to launch — <see cref="ProbeAvailability"/> is unconditional and
///         performs no I/O at all. That is what makes the probe's obligations (well under 50 ms,
///         side-effect free, never opens the document, never throws) trivially satisfied rather than
///         carefully maintained.
///     </para>
///     <para>
///         Adverse documents are not translated into results here. Core catches any exception a
///         backend throws and converts it into an
///         <see cref="ExtractionOutcome.Unreadable"/> result carrying the parser's explanation, so
///         a PDF that needs a password, uses a security handler PdfKit does not support, or is
///         malformed or otherwise unsupported surfaces as extraction data rather than as an
///         exception reaching the caller; an encrypted PDF that opens with the empty user password
///         is extracted like any other. PdfKit repairs damaged files where it can; the one outcome
///         that opens but is not a readable document — a file whose page tree declared or listed
///         pages, or could not be read at all, and from which PdfKit recovered no page — is turned
///         into the same kind of failure here (see <see cref="OpenDocument"/>). A repaired document that
///         did yield pages is extracted as far as it was recovered, and a plain note says it was
///         repaired, so a partial extraction never looks complete; a repaired document that
///         declares no pages is extracted with zero counts and a note saying it was repaired and
///         declares no pages. A damaged document information
///         dictionary costs only the metadata, never the extraction. Instances hold no
///         per-extraction state and are safe to register once and reuse.
///     </para>
/// </remarks>
public sealed class PdfDocumentExtractor : IDocumentExtractor, ISelfValidating
{
    /// <summary>The embedded PDF the self-test reads.</summary>
    /// <remarks>A real PDF exported from Microsoft Word, carrying headings, a paragraph, a bulleted list and a table.</remarks>
    private const string ProbeResourceName = "DemaConsulting.DocDown.Pdf.Resources.probe.pdf";

    /// <summary>The maximum number of parser issue codes described in a damaged-document message or note.</summary>
    /// <remarks>
    ///     A badly damaged file can record issues of many kinds; describing every one would bury the
    ///     message. The number of further codes is always stated.
    /// </remarks>
    private const int MaxDescribedIssueCodes = 5;

    /// <summary>The prefix of every PdfKit error code in the encryption family.</summary>
    /// <remarks>
    ///     PdfKit's codes are dot-separated, family first, and its documentation directs a consumer to
    ///     match the family for codes it does not know. The family covers the unsupported security
    ///     handler, algorithm version, and crypt filter method codes PdfKit throws today
    ///     (<see cref="PdfErrorCodes.EncryptionUnsupportedHandler"/>,
    ///     <see cref="PdfErrorCodes.EncryptionUnsupportedVersion"/>, and
    ///     <see cref="PdfErrorCodes.EncryptionUnsupportedMethod"/>) and any finer encryption code a
    ///     later version adds, while no code outside it can be mistaken for encryption.
    /// </remarks>
    private const string EncryptionCodeFamily = "encryption.";

    /// <summary>
    ///     Creates a PDF extractor ready to register with a <see cref="DocDownBuilder"/>.
    /// </summary>
    /// <remarks>
    ///     Construction is deliberately trivial: the extractor holds no per-extraction state, opens
    ///     no file, and probes no environment here, so a single instance can be registered once and
    ///     reused across concurrent extractions. Most callers never call this directly and instead
    ///     use <c>AddPdf</c>, which registers a factory with the builder.
    /// </remarks>
    public PdfDocumentExtractor()
    {
    }

    /// <inheritdoc />
    public string Id => "pdf";

    /// <inheritdoc />
    public string DisplayName => "PDF (PdfKit)";

    /// <inheritdoc />
    public IReadOnlyCollection<DocumentFormat> SupportedFormats => [DocumentFormat.Pdf];

    /// <inheritdoc />
    public int Priority => 0;

    /// <inheritdoc />
    /// <remarks>
    ///     Always available. There is nothing to probe: the parser is a managed assembly that ships
    ///     inside this package, so if this type could be constructed the extractor can run. Performs
    ///     no I/O and cannot throw.
    /// </remarks>
    public ExtractorAvailability ProbeAvailability() => ExtractorAvailability.Available();

    /// <inheritdoc />
    public async ValueTask<ExtractionOutcome> ExtractAsync(DocumentSource source, IExtractionContext context)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(context);

        var sink = context.Sink;
        var options = context.Options;
        var cancellationToken = context.CancellationToken;

        // Make the predefined CJK CMaps available before any page is read (see RegisterCjkCMaps)
        RegisterCjkCMaps();

        // Record what parsed this document, and state plainly that page rendering is not on offer
        // here, so the environment block explains the absence rather than omitting it
        sink.ReportEnvironmentFact(new EnvironmentFact("DemaConsulting.DocDown.Pdf", "pdf.parser", "PdfKit (managed)", Available: true));
        sink.ReportEnvironmentFact(new EnvironmentFact(
            "DemaConsulting.DocDown.Pdf", "pdf.pageRendering", "not provided by this extractor", Available: false));

        // Buffer the source: a stream source is not guaranteed seekable, and the parser needs to seek
        var bytes = await ReadSourceAsync(source, cancellationToken).ConfigureAwait(false);

        // Any parser fault from here on — a password or security handler the parser cannot satisfy,
        // an unsupported feature, a malformed or truncated file — propagates to
        // Core, which converts it into a structured failure that still writes the full layout
        using var document = OpenDocument(bytes);

        var pages = SelectPages(document, options.Pages);
        var information = ReadInfo(document, sink);
        ReportDocumentInfo(sink, information, document.PageCount, pages.Count);
        sink.ReportDocumentMetadata(BuildDocumentMetadata(information));

        // Layout first, so each image can be described by the caption of the figure that draws it;
        // then images, so the text renderer places the links the sink allocates for them
        var layout = PdfTextExtractor.Analyze(document, pages, cancellationToken);
        var figureText = PdfTextExtractor.CollectFigureText(layout);
        var imageResult = await PdfImageExtractor
            .ExtractAsync(document, pages, figureText, sink, options, cancellationToken).ConfigureAwait(false);

        var textResult = PdfTextExtractor.Extract(
            document, layout, pages, information?.Title, imageResult.Images, sink, cancellationToken);
        await sink.WriteContentAsync(textResult.Markdown, cancellationToken).ConfigureAwait(false);

        // Reviewer commentary travels separately from the content: it describes the document rather
        // than belonging to it. The annotations are read once, here, so the inventory below and the
        // review comments reported after it describe the same walk rather than two of them.
        var annotations = PdfAnnotationExtractor.Extract(document, pages, sink, cancellationToken);

        // Report the content inventory from the same facts used to render the output, so an empty
        // or text-free PDF is described by counts rather than by judgment-oriented machinery
        ReportContentFeatures(sink, options, pages, textResult, imageResult, annotations);

        ReportReviewComments(sink, annotations);

        // The problems PdfKit recorded while reading, aggregated into plain notes; reported after
        // the content was read, because reading is what records them
        ReportIssueNotes(sink, document, layout, textResult, metadataNoteRecorded: information is null);

        // Checked last: PdfKit can discover a damaged object while the content is being read, so
        // only now does the repair flag describe everything this extraction touched
        ReportRepairNote(sink, document);
        return ExtractionOutcome.Produced;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     The cases describe this backend's own behavior in the environment it is installed in: that
    ///     it can parse the document embedded here as a probe, and that page rendering is genuinely
    ///     unavailable
    ///     rather than merely untested. The rendering case reports as skipped with a reason, because
    ///     a feature this package does not offer must not be reported as a failure.
    /// </remarks>
    public IEnumerable<SelfTestCase> GetSelfTestCases() =>
    [
        new SelfTestCase("pdf.parseRoundTrip", Id, RunParseRoundTrip),
        new SelfTestCase("pdf.pageRendering", Id, static _ => SelfTestResult.Skipped(
            "This extractor does not render pages; page rendering needs the Pdf.Rendering package."))
    ];

    /// <summary>
    ///     Registers PdfKit.CJK's predefined CJK CMaps with PdfKit.
    /// </summary>
    /// <remarks>
    ///     A CID-keyed font that names a predefined CJK CMap (such as <c>UniJIS-UCS2-H</c>) or
    ///     belongs to an Adobe CJK character collection, but carries no ToUnicode map, can only be
    ///     read as text through those CMaps. PdfKit.Core would try to discover the PdfKit.CJK
    ///     assembly by reflection the first time it needs one, but a trimmed, single-file, or
    ///     ahead-of-time compiled host can lose an assembly nothing references statically, so the
    ///     registration is made explicit here. PdfKit documents a repeated registration as
    ///     harmless, so calling it at the start of every extraction costs nothing and needs no
    ///     once-only guard. Side effect: registers a process-wide CMap provider with PdfKit.
    /// </remarks>
    private static void RegisterCjkCMaps() => PdfKitCjk.Register();

    /// <summary>
    ///     Reads the source document fully into memory.
    /// </summary>
    /// <param name="source">The source to read.</param>
    /// <param name="cancellationToken">A token to observe for cancellation.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     A stream-backed <see cref="DocumentSource"/> is not guaranteed seekable, and a PDF parser
    ///     must seek to the cross-reference table at the end of the file before it can read anything.
    ///     Buffering makes both source kinds behave identically rather than making stream sources a
    ///     special case that fails late. Performs read-only I/O.
    /// </remarks>
    private static async ValueTask<byte[]> ReadSourceAsync(DocumentSource source, CancellationToken cancellationToken)
    {
        using var stream = source.OpenRead();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>
    ///     Opens the buffered document with PdfKit, mapping the outcomes that mean "this PDF cannot be
    ///     read" onto exceptions Core turns into an unreadable result.
    /// </summary>
    /// <param name="bytes">The full document bytes.</param>
    /// <returns>The opened document; the caller disposes it.</returns>
    /// <exception cref="InvalidDataException">
    ///     Thrown when the document is encrypted with a password or handler PdfKit cannot satisfy;
    ///     when it uses another feature PdfKit does not support, with a message naming that feature;
    ///     or when PdfKit reports, as an error of its own, that no page could be recovered from the
    ///     document's page tree, whether or not it had to rebuild the file's structure.
    /// </exception>
    /// <exception cref="PdfFormatException">Thrown when the bytes cannot be read as a PDF at all.</exception>
    /// <remarks>
    ///     <para>
    ///         PdfKit tries the empty password itself, so a document protected only by an owner
    ///         password opens as it always has. Its password exception, and an unsupported-feature
    ///         exception whose code is in PdfKit's <c>encryption</c> family (an unsupported security
    ///         handler, algorithm version, or crypt filter method), are wrapped so the explanation
    ///         Core records always names encryption, whatever wording the parser uses for the specific
    ///         handler. Any other unsupported-feature exception — a stream filter PdfKit cannot decode,
    ///         for example — has nothing to do with encryption, so it is wrapped with an explanation
    ///         naming the unsupported feature and PdfKit's code instead; calling it encryption would
    ///         send the reader looking for a password that does not exist.
    ///     </para>
    ///     <para>
    ///         PdfKit repairs a damaged cross-reference table by scanning the file, which can rescue a
    ///         truncated download. A document from which no page could be recovered, however, is not
    ///         a readable document: reporting it as a produced extraction with nothing in it would
    ///         hide the damage. PdfKit itself tells that case apart from a document that genuinely
    ///         declares no pages, by recording an error-severity issue (see <see cref="IsPageLoss"/>)
    ///         whenever no page could be recovered from a document that is not empty on purpose,
    ///         whether the page tree declared or listed pages or could not be read at all, so that
    ///         signal is used rather than an inference from the repair flag. A valid document that
    ///         declares no pages carries no such issue and is extracted with zero counts, and so is a
    ///         repaired one, whose repair note then says it declares no pages. A document that
    ///         recovered at least one page is extracted as far as it goes, and a repair records a
    ///         note saying so (see <see cref="ReportRepairNote"/>). Pure apart from parsing.
    ///     </para>
    /// </remarks>
    internal static PdfDocument OpenDocument(byte[] bytes)
    {
        PdfDocument document;
        try
        {
            document = PdfDocument.Open(bytes);
        }
        catch (PdfPasswordException exception)
        {
            throw EncryptionFault(exception);
        }
        catch (PdfUnsupportedFeatureException exception) when (IsEncryptionFeature(exception))
        {
            throw EncryptionFault(exception);
        }
        catch (PdfUnsupportedFeatureException exception)
        {
            throw UnsupportedFeatureFault(exception);
        }

        // PdfKit reports, as an error of its own, a document from which no page could be recovered,
        // whether its page tree declared or listed pages or could not be read at all
        if (document.PageCount == 0 && document.Issues.Any(IsPageLoss))
        {
            var message = DescribePageLoss(document);
            document.Dispose();
            throw new InvalidDataException(message);
        }

        return document;
    }

    /// <summary>
    ///     Decides whether an issue PdfKit recorded is its report that no page could be recovered.
    /// </summary>
    /// <param name="issue">An issue from the opened document.</param>
    /// <returns>
    ///     <see langword="true"/> for an error-severity issue coded
    ///     <see cref="PdfErrorCodes.PagesNoneRecoverable"/>.
    /// </returns>
    /// <remarks>
    ///     PdfKit records this one code whenever no page could be recovered from a document that is
    ///     not empty on purpose: when the page tree declared or listed pages none of which could be
    ///     recovered, and when no page tree could be read at all — a file cut off before its page
    ///     tree object, for example — in which case it records
    ///     <see cref="PdfErrorCodes.PageAccessFailure"/> alongside it. A readable empty page tree
    ///     carries no such issue. The stable code, not the message prose, identifies the issue. Pure.
    /// </remarks>
    private static bool IsPageLoss(PdfIssue issue) =>
        issue.Severity == PdfIssueSeverity.Error
        && string.Equals(issue.Code, PdfErrorCodes.PagesNoneRecoverable, StringComparison.Ordinal);

    /// <summary>
    ///     Builds the explanation for a document from which no page could be recovered.
    /// </summary>
    /// <param name="document">The opened document, read before it is disposed.</param>
    /// <returns>
    ///     One sentence saying the PDF is damaged, how many pages its page tree declares when it
    ///     declares any, whether the file had to be rebuilt, and the kinds of issue PdfKit recorded,
    ///     by code.
    /// </returns>
    /// <remarks>
    ///     The declared count is what tells the reader pages existed and were lost, rather than that
    ///     the document was empty, so it is stated whenever the page tree declares one. Pure apart
    ///     from reading the document.
    /// </remarks>
    private static string DescribePageLoss(PdfDocument document)
    {
        var declared = string.Empty;
        if (document.DeclaredPageCount is int count and > 0)
        {
            var noun = count == 1 ? "page" : "pages";
            declared = string.Format(CultureInfo.InvariantCulture, "its page tree declares {0} {1}, but ", count, noun);
        }

        var rebuilt = document.IsRepaired ? ", even after its cross-reference data was rebuilt" : string.Empty;
        return $"The PDF is damaged: {declared}no page could be recovered from it{rebuilt}{DescribeIssues(document)}.";
    }

    /// <summary>
    ///     Decides whether an unsupported-feature exception is PdfKit refusing the document's encryption.
    /// </summary>
    /// <param name="exception">The exception PdfKit threw while opening the document.</param>
    /// <returns><see langword="true"/> when its code is in PdfKit's encryption family.</returns>
    /// <remarks>
    ///     The exception type alone says only that a feature is unsupported; its stable code says
    ///     which kind, whereas its message is prose that may change between releases. Pure.
    /// </remarks>
    private static bool IsEncryptionFeature(PdfUnsupportedFeatureException exception) =>
        exception.Code.StartsWith(EncryptionCodeFamily, StringComparison.Ordinal);

    /// <summary>
    ///     Wraps a PdfKit encryption refusal in the fault Core records as an unreadable result.
    /// </summary>
    /// <param name="exception">The password or unsupported-encryption exception PdfKit threw.</param>
    /// <returns>A fault whose message names encryption, with PdfKit's exception as its cause.</returns>
    /// <remarks>
    ///     The fixed opening words are what let a reader recognize encryption whatever handler-specific
    ///     wording PdfKit uses; PdfKit's own message follows so the specific handler is not lost. Pure.
    /// </remarks>
    private static InvalidDataException EncryptionFault(PdfException exception) =>
        new($"The PDF is encrypted and could not be opened: {exception.Message}", exception);

    /// <summary>
    ///     Wraps a PdfKit refusal of a feature other than encryption in the fault Core records as an
    ///     unreadable result.
    /// </summary>
    /// <param name="exception">The unsupported-feature exception PdfKit threw.</param>
    /// <returns>
    ///     A fault whose message names the unsupported feature and PdfKit's code, with PdfKit's
    ///     exception as its cause.
    /// </returns>
    /// <remarks>
    ///     The feature (for example a stream filter name) comes from the file and is named first,
    ///     with PdfKit's stable code beside it, so the explanation says exactly what the reader lacks
    ///     even if PdfKit's prose changes; PdfKit's message follows. When PdfKit does not know the
    ///     feature's name, the code alone identifies it. Pure.
    /// </remarks>
    private static InvalidDataException UnsupportedFeatureFault(PdfUnsupportedFeatureException exception)
    {
        var feature = string.IsNullOrWhiteSpace(exception.Feature)
            ? exception.Code
            : $"{exception.Feature.Trim()}, {exception.Code}";
        return new InvalidDataException(
            $"The PDF uses a feature the PDF reader does not support ({feature}) and could not be opened: "
            + exception.Message,
            exception);
    }

    /// <summary>
    ///     Reports a plain note when the document had to be repaired to be read.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="document">The document after extraction; only its repair state and issues are read.</param>
    /// <remarks>
    ///     A truncated or damaged file that PdfKit repairs yields only the pages and objects the
    ///     repair could find, so the output can be a fraction of the document while looking complete.
    ///     The note states the repair, the number of pages recovered, and the kinds of damage PdfKit
    ///     recorded, by code and in DocDown's own words (see <see cref="DescribeIssues"/>), which is
    ///     the factual record an <see cref="ExtractionNote"/> exists to carry; the
    ///     extraction itself stays produced, because the recovered content is real. A repaired
    ///     document that opened with no page and no page-loss issue declares no pages (see
    ///     <see cref="OpenDocument"/>), so nothing was lost from it and nothing was recovered: its
    ///     note says it declares no pages rather than counting zero recovered pages, which would
    ///     suggest pages had been lost. Nothing is reported for a document that needed no repair.
    ///     Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportRepairNote(IExtractionSink sink, PdfDocument document)
    {
        if (!document.IsRepaired)
        {
            return;
        }

        // OpenDocument has already rejected a document that lost every page, so a page count of
        // zero here means the repaired document declares none
        var outcome = document.PageCount switch
        {
            0 => "it declares no pages, so there was no page content to recover",
            1 => "1 page was recovered, and content the repair could not recover is not included",
            var count => string.Format(
                CultureInfo.InvariantCulture,
                "{0} pages were recovered, and content the repair could not recover is not included",
                count)
        };

        sink.ReportNote(new ExtractionNote(
            $"The PDF is damaged and had to be repaired to be read; {outcome}{DescribeIssues(document)}."));
    }

    /// <summary>
    ///     Reports the problems PdfKit recorded while reading the document and its pages as plain notes.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="document">The document after its content was read.</param>
    /// <param name="layout">The layout analysis of the selected pages, or <see langword="null"/> when none was selected.</param>
    /// <param name="text">The text-rendering outcome, naming the pages a text limit cut short.</param>
    /// <param name="metadataNoteRecorded">Whether the unreadable-information note was recorded.</param>
    /// <remarks>
    ///     The layout analysis carries the issues of every analyzed page and of the document's
    ///     structure; the document carries the issues found while opening it. Those are left to the
    ///     repair note when the document was repaired, because that note already describes them. An
    ///     issue both sources report is reported once. <see cref="PdfIssueNotes"/> aggregates the
    ///     rest into one note per code for the whole document and skips what another note states.
    ///     Side effect: records notes on the sink.
    /// </remarks>
    private static void ReportIssueNotes(
        IExtractionSink sink, PdfDocument document, PdfLayoutDocument? layout, PdfTextResult text,
        bool metadataNoteRecorded)
    {
        IReadOnlyList<PdfIssue> layoutIssues = layout?.Issues ?? [];
        IReadOnlyList<PdfIssue> documentIssues = document.IsRepaired ? [] : document.Issues;
        var issues = documentIssues.Where(issue => !layoutIssues.Contains(issue)).Concat(layoutIssues);
        PdfIssueNotes.Report(sink, issues, new PdfIssueNoteContext(text.TruncatedPageIndexes, metadataNoteRecorded));
    }

    /// <summary>
    ///     Describes the issues PdfKit recorded while reading a damaged document, for a message or note.
    /// </summary>
    /// <param name="document">The document whose issues are described.</param>
    /// <returns>
    ///     A parenthesized, space-prefixed list such as <c> (1 defect in the file's structure
    ///     (xref.rebuilt))</c>, naming at most <see cref="MaxDescribedIssueCodes"/> codes with the
    ///     number of further codes stated, or an empty string when PdfKit recorded none.
    /// </returns>
    /// <remarks>
    ///     Each issue is described by PdfKit's stable code and a phrase DocDown fixes for its kind
    ///     (see <see cref="PdfIssueNotes.DescribeByCode"/>), never by PdfKit's message, because a
    ///     message can echo bytes of the damaged document. Pure apart from reading the document.
    /// </remarks>
    private static string DescribeIssues(PdfDocument document)
    {
        var described = PdfIssueNotes.DescribeByCode(document.Issues, MaxDescribedIssueCodes);
        return described.Length == 0 ? string.Empty : $" ({described})";
    }

    /// <summary>
    ///     Selects the pages to extract, honoring a requested page range.
    /// </summary>
    /// <param name="document">The opened document.</param>
    /// <param name="range">The requested inclusive page range, or <see langword="null"/> for the whole document.</param>
    /// <returns>The selected pages in document order; empty when the document has no pages.</returns>
    /// <remarks>
    ///     Pages outside the document are silently absent from the selection rather than an error,
    ///     because an over-wide range is a reasonable caller request that should yield the pages that
    ///     do exist. Pure apart from reading the document.
    /// </remarks>
    private static List<PdfPage> SelectPages(PdfDocument document, PageRange? range)
    {
        var pages = new List<PdfPage>(document.PageCount);
        foreach (var page in document.Pages)
        {
            if (range is { } selected && !selected.Contains(page.Index + 1))
            {
                continue;
            }

            pages.Add(page);
        }

        return pages;
    }

    /// <summary>
    ///     Reads the document-information fields this backend reports.
    /// </summary>
    /// <param name="document">The opened document.</param>
    /// <param name="sink">The sink a note is recorded on when the information dictionary cannot be read.</param>
    /// <returns>
    ///     The fields, free of any PdfKit type, where a field the document does not carry is
    ///     <see langword="null"/>; or <see langword="null"/> when the information dictionary cannot be read.
    /// </returns>
    /// <remarks>
    ///     The dates are read as the raw PDF date strings rather than PdfKit's parsed values, so
    ///     <see cref="TryParsePdfDate"/> keeps deciding exactly which dates are well-formed enough to
    ///     report. PdfKit supplies an empty information dictionary when the document has none, so
    ///     every field is simply absent then. A dictionary that exists but cannot be parsed is a
    ///     defect in the document's account of itself, not in its content, so it costs the metadata
    ///     and is named in a plain note rather than turning a readable document into an unreadable
    ///     one. Side effect: records that note; otherwise reads only.
    /// </remarks>
    private static PdfInfoFields? ReadInfo(PdfDocument document, IExtractionSink sink)
    {
        try
        {
            var info = document.Info;
            return new PdfInfoFields(
                info.Title,
                info.Author,
                info.Subject,
                info.Keywords,
                info.Creator,
                info.Producer,
                info.Dictionary.Get<PdfString>("CreationDate", document)?.ToText(),
                info.Dictionary.Get<PdfString>("ModDate", document)?.ToText());
        }
        catch (PdfFormatException exception)
        {
            sink.ReportNote(new ExtractionNote(
                "The PDF's document information dictionary could not be read "
                + $"({exception.Message.Trim().TrimEnd('.').Trim()}); its title, author, and other declared "
                + "properties are reported as absent."));
            return null;
        }
    }

    /// <summary>
    ///     Reports the document-level metadata this backend can read.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="information">The document-information fields read from the document, or <see langword="null"/> when they could not be read.</param>
    /// <param name="pageCount">The number of pages the document has.</param>
    /// <param name="selectedPages">The number of pages actually selected for extraction.</param>
    /// <remarks>
    ///     Reports the document's own page count rather than the selected count, because the metadata
    ///     describes the document and not this run's slice of it; the selected count is reported as
    ///     the part count so a page-range run is still self-describing. Blank metadata values are
    ///     reported as absent rather than as empty strings, because unknown and empty are different
    ///     facts. Side effect: records on the sink.
    /// </remarks>
    private static void ReportDocumentInfo(
        IExtractionSink sink, PdfInfoFields? information, int pageCount, int selectedPages)
    {
        sink.ReportDocumentInfo(new DocumentInfo(
            Title: NullIfBlank(information?.Title),
            Author: NullIfBlank(information?.Author),
            PageCount: pageCount,
            PartCount: selectedPages));
    }

    /// <summary>
    ///     Reports the content inventory this backend can derive exactly from the extraction walk.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="options">The effective options, consulted for whether embedded images were requested.</param>
    /// <param name="pages">The selected pages.</param>
    /// <param name="text">The text-extraction outcome.</param>
    /// <param name="images">The image-extraction outcome.</param>
    /// <param name="annotations">The reviewer comments read from the same pages, counted here and reported separately.</param>
    /// <remarks>
    ///     Counts are reported from the real PDF structures the extractor walked rather than from a
    ///     regex over the rendered markdown. Zero counts are kept only where the backend genuinely
    ///     looked and found none, which is how an empty or scanned PDF is conveyed without treating
    ///     ordinary document absences as failures. When embedded images were found but none were
    ///     written, the extraction notes explain why and the image inventory stays silent rather than
    ///     falsely claiming the document had no images. Side effect: records on the sink.
    /// </remarks>
    private static void ReportContentFeatures(
        IExtractionSink sink, ExtractionOptions options, List<PdfPage> pages,
        PdfTextResult text, PdfImageResult images, IReadOnlyList<PdfReviewAnnotation> annotations)
    {
        sink.ReportContentFeature(new ContentFeature("pages", pages.Count, "page", LookedFor: true));
        sink.ReportContentFeature(new ContentFeature("headings", text.HeadingCount, LookedFor: true));
        sink.ReportContentFeature(new ContentFeature("paragraphs", text.ParagraphCount, "paragraph", LookedFor: true));

        // Tables and list items use the Word backend's vocabulary, so the same structure is counted
        // under the same label whatever the source format
        sink.ReportContentFeature(new ContentFeature("tables", text.TableCount));
        sink.ReportContentFeature(new ContentFeature("list items", text.ListItemCount));

        // What the pages left out on purpose and how they were read are counts, not notes: each is
        // something DocDown did deliberately or a fact about a page, not a step it could not complete
        foreach (var feature in text.PageFeatures)
        {
            sink.ReportContentFeature(feature);
        }

        if (options.IncludeEmbeddedImages && (images.Written > 0 || images.Found == 0))
        {
            sink.ReportContentFeature(new ContentFeature(
                "inline images", images.Written, "inline image", LookedFor: images.Found == 0));
        }

        // Reviewer commentary lands in its own artifact, so the inventory is the only place the
        // summary says a PDF carries any; the counts use the same vocabulary as the other backends
        sink.ReportContentFeature(new ContentFeature("comments", annotations.Count, LookedFor: true));
        sink.ReportContentFeature(new ContentFeature(
            "distinct comment authors",
            annotations.Select(annotation => annotation.Author)
                .Where(author => author is not null)
                .Distinct(StringComparer.Ordinal)
                .Count(),
            "distinct comment author",
            LookedFor: true));
    }

    /// <summary>
    ///     Reports the reviewer commentary the selected pages carry as annotations.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="annotations">The annotations already read from the selected pages, in document order.</param>
    /// <remarks>
    ///     The same page selection drives comments and content, so a requested page range narrows both
    ///     together and a comment can never arrive from a page the output does not contain. The
    ///     location hint is worded here rather than in the extractor because how a comment's position
    ///     is phrased is a presentation decision; for a PDF the honest unit of position is the page,
    ///     since an annotation's rectangle locates it on the sheet rather than within the prose.
    ///     Side effect: records review comments on the sink.
    /// </remarks>
    private static void ReportReviewComments(
        IExtractionSink sink, IReadOnlyList<PdfReviewAnnotation> annotations)
    {
        foreach (var annotation in annotations)
        {
            sink.ReportReviewComment(new DocumentComment(
                annotation.Author,
                annotation.Body,
                $"Page {annotation.PageNumber.ToString(CultureInfo.InvariantCulture)}"));
        }
    }

    /// <summary>
    ///     Runs the parse round-trip self-test case.
    /// </summary>
    /// <param name="context">The self-test context supplying cancellation.</param>
    /// <returns>The result of the case.</returns>
    /// <remarks>
    ///     Reads the glyphs of the first page of the embedded PDF exported from Microsoft Word through
    ///     PdfKit, which proves the parser is genuinely functional in this deployment rather than
    ///     merely present. Uses no filesystem location of its own because the whole round trip fits in
    ///     memory.
    /// </remarks>
    private static SelfTestResult RunParseRoundTrip(SelfTestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var started = DateTimeOffset.UtcNow;

        try
        {
            RegisterCjkCMaps();
            var bytes = SelfTestProbe.Load(typeof(PdfDocumentExtractor).Assembly, ProbeResourceName);
            using var document = PdfDocument.Open(bytes);
            var letters = document.PageCount > 0
                ? PdfKitTextExtractor.Extract(document.Pages[0], null, context.CancellationToken).Letters.Count
                : 0;
            return letters > 0
                ? SelfTestResult.Passed(DateTimeOffset.UtcNow - started)
                : SelfTestResult.Failed(
                    "The PDF parser read the embedded document but found no glyphs on its first page.",
                    DateTimeOffset.UtcNow - started);
        }
#pragma warning disable CA1031 // A self-test reports every fault as data rather than throwing at its caller
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return SelfTestResult.Failed(
                $"The PDF parser could not complete a round trip in this environment: {exception.Message}",
                DateTimeOffset.UtcNow - started);
        }
    }

    /// <summary>
    ///     Normalizes a blank metadata value to <see langword="null"/>.
    /// </summary>
    /// <param name="value">The metadata value read from the document, which may be blank.</param>
    /// <returns>The trimmed value, or <see langword="null"/> when it carries no information.</returns>
    /// <remarks>
    ///     A PDF routinely stores an empty title rather than omitting the key. Reporting that as an
    ///     empty string would claim the document declares a blank title, when the honest statement is
    ///     that it declares nothing. Pure.
    /// </remarks>
    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    ///     The interesting document-information fields recorded as absent when blank, in report order.
    /// </summary>
    /// <remarks>
    ///     A PDF commonly leaves these blank; naming them in <c>metadata.json</c> turns silence into
    ///     an explicit "the document supplied no value" rather than an omission a reader cannot
    ///     distinguish from a field the format does not carry.
    /// </remarks>
    private static readonly string[] InterestingPdfFields = ["title", "author", "subject", "keywords"];

    /// <summary>
    ///     Maps a PDF's document-information dictionary to a <see cref="DocumentMetadata"/> for
    ///     <c>metadata.json</c>, with provenance <see cref="MetadataProvenance.PdfDocumentInformation"/>.
    /// </summary>
    /// <param name="information">The document-information fields, or <see langword="null"/> when the PDF carries none.</param>
    /// <returns>
    ///     The self-reported metadata: only populated fields (verbatim, dates normalized to ISO-8601
    ///     UTC) and the interesting fields that were blank. A date that cannot be parsed is omitted,
    ///     never guessed.
    /// </returns>
    /// <remarks>
    ///     PDF has its own mapper because its property bag and date encoding differ from the OPC core
    ///     properties: dates arrive as PDF <c>D:</c> date strings that must be parsed carefully,
    ///     and a value that cannot be parsed is dropped rather than surfaced as a wrong or blank date.
    ///     Pure and side-effect free. Exposed as <see langword="internal"/> so the mapping is unit-tested directly.
    /// </remarks>
    internal static DocumentMetadata BuildDocumentMetadata(PdfInfoFields? information)
    {
        var fields = new List<DocumentMetadataField>();

        AddText(fields, "title", information?.Title);
        AddText(fields, "author", information?.Author);
        AddText(fields, "subject", information?.Subject);
        AddText(fields, "keywords", information?.Keywords);
        AddText(fields, "creator", information?.Creator);
        AddText(fields, "producer", information?.Producer);
        AddDate(fields, "created", information?.CreationDateRaw);
        AddDate(fields, "modified", information?.ModifiedDateRaw);

        // An interesting field is absent only when it produced no populated field above
        var present = new HashSet<string>(fields.Select(field => field.Name), StringComparer.Ordinal);
        var absent = InterestingPdfFields.Where(name => !present.Contains(name)).ToList();
        return new DocumentMetadata(fields, absent);
    }

    /// <summary>
    ///     Adds a text field when its value carries information, dropping blanks.
    /// </summary>
    /// <param name="fields">The field list to append to.</param>
    /// <param name="name">The field's stable camelCase name.</param>
    /// <param name="value">The raw property value, which may be null or blank.</param>
    /// <remarks>A blank value is an absence, not a field, so it is never emitted. Side effect: appends.</remarks>
    private static void AddText(List<DocumentMetadataField> fields, string name, string? value)
    {
        if (NullIfBlank(value) is { } trimmed)
        {
            fields.Add(new DocumentMetadataField(name, trimmed, MetadataProvenance.PdfDocumentInformation));
        }
    }

    /// <summary>
    ///     Adds a date field, normalized to ISO-8601 UTC, when the raw value parses as a PDF date.
    /// </summary>
    /// <param name="fields">The field list to append to.</param>
    /// <param name="name">The field's stable camelCase name.</param>
    /// <param name="raw">The raw PDF date string (for example <c>D:20260707120000Z</c>).</param>
    /// <remarks>
    ///     A value that cannot be parsed is omitted, never guessed, honoring the never-invent rule.
    ///     Side effect: appends only on a successful parse.
    /// </remarks>
    private static void AddDate(List<DocumentMetadataField> fields, string name, string? raw)
    {
        if (TryParsePdfDate(raw, out var iso))
        {
            fields.Add(new DocumentMetadataField(name, iso, MetadataProvenance.PdfDocumentInformation));
        }
    }

    /// <summary>
    ///     Parses a PDF <c>D:</c> date string (year, month, day, hour, minute, second, then an
    ///     optional UTC offset) to an ISO-8601 UTC string.
    /// </summary>
    /// <param name="raw">The raw date string, with or without the <c>D:</c> prefix.</param>
    /// <param name="iso">The parsed <c>yyyy-MM-ddTHH:mm:ssZ</c> string when the parse succeeds.</param>
    /// <returns><see langword="true"/> when the value parses to a real instant; otherwise <see langword="false"/>.</returns>
    /// <remarks>
    ///     The PDF date grammar makes every field after the year optional and each defaults (month and
    ///     day to 1, the rest to 0), with an optional trailing <c>Z</c>, <c>+</c>, or <c>-</c> UTC
    ///     offset. A field region that is present but non-numeric, a dangling half field, an offset
    ///     out of range, or an impossible date all fail the parse so the caller omits the value rather
    ///     than guessing one. Pure. Exposed as <see langword="internal"/> so the parse is unit-tested directly.
    /// </remarks>
    internal static bool TryParsePdfDate(string? raw, out string iso)
    {
        iso = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var text = raw.Trim();
        if (text.StartsWith("D:", StringComparison.Ordinal))
        {
            text = text[2..];
        }

        // A year is mandatory; every later field is optional and defaults
        if (text.Length < 4 || !int.TryParse(text.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return false;
        }

        if (!TryReadPart(text, 4, 1, out var month) || !TryReadPart(text, 6, 1, out var day)
            || !TryReadPart(text, 8, 0, out var hour) || !TryReadPart(text, 10, 0, out var minute)
            || !TryReadPart(text, 12, 0, out var second) || !TryReadOffset(text, out var offset))
        {
            return false;
        }

        try
        {
            var instant = new DateTimeOffset(year, month, day, hour, minute, second, offset);
            iso = instant.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            // An impossible date (month 13, day 32, offset beyond +/-14h) is a malformed value, not a guessable one
            return false;
        }
    }

    /// <summary>
    ///     Reads a two-digit PDF date field at a fixed offset, defaulting when the field is absent.
    /// </summary>
    /// <param name="text">The date text (already stripped of the <c>D:</c> prefix).</param>
    /// <param name="start">The 0-based start of the two-digit field.</param>
    /// <param name="fallback">The value to use when the field is absent (the grammar's default).</param>
    /// <param name="value">The parsed or defaulted value.</param>
    /// <returns><see langword="true"/> when the field is absent or a valid pair of digits; <see langword="false"/> when malformed.</returns>
    /// <remarks>An absent field defaults per the grammar; a present but non-numeric or half field is malformed and fails. Pure.</remarks>
    private static bool TryReadPart(string text, int start, int fallback, out int value)
    {
        value = fallback;
        if (start >= text.Length)
        {
            return true;
        }

        if (start + 2 > text.Length)
        {
            return false;
        }

        return int.TryParse(text.AsSpan(start, 2), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    ///     Reads the optional trailing UTC offset of a PDF date.
    /// </summary>
    /// <param name="text">The date text (already stripped of the <c>D:</c> prefix).</param>
    /// <param name="offset">The parsed offset, or <see cref="TimeSpan.Zero"/> when none is present.</param>
    /// <returns><see langword="true"/> when the offset is absent, <c>Z</c>, or a well-formed signed offset; otherwise <see langword="false"/>.</returns>
    /// <remarks>
    ///     Accepts <c>Z</c> (UTC), or a <c>+</c>/<c>-</c> sign followed by two-digit hours and optional
    ///     two-digit minutes with the apostrophe separators the grammar allows. An unexpected leading
    ///     character fails the parse. Pure.
    /// </remarks>
    private static bool TryReadOffset(string text, out TimeSpan offset)
    {
        offset = TimeSpan.Zero;
        if (text.Length <= 14)
        {
            return true;
        }

        var sign = text[14];
        if (sign is 'Z' or 'z')
        {
            return true;
        }

        if (sign is not ('+' or '-'))
        {
            return false;
        }

        // Drop the apostrophe separators so hours and optional minutes read as plain digit pairs
        var rest = text[15..].Replace("'", string.Empty, StringComparison.Ordinal);
        var hours = 0;
        var minutes = 0;
        if (rest.Length >= 2 && !int.TryParse(rest.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out hours))
        {
            return false;
        }

        if (rest.Length >= 4 && !int.TryParse(rest.AsSpan(2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out minutes))
        {
            return false;
        }

        var magnitude = new TimeSpan(hours, minutes, 0);
        offset = sign == '-' ? -magnitude : magnitude;
        return true;
    }
}

/// <summary>
///     The document-information fields a PDF declares about itself, as read from its information
///     dictionary.
/// </summary>
/// <param name="Title">The declared title, or <see langword="null"/>.</param>
/// <param name="Author">The declared author, or <see langword="null"/>.</param>
/// <param name="Subject">The declared subject, or <see langword="null"/>.</param>
/// <param name="Keywords">The declared keywords, or <see langword="null"/>.</param>
/// <param name="Creator">The application that created the original document, or <see langword="null"/>.</param>
/// <param name="Producer">The application that produced the PDF, or <see langword="null"/>.</param>
/// <param name="CreationDateRaw">The raw PDF <c>D:</c> creation date string, or <see langword="null"/>.</param>
/// <param name="ModifiedDateRaw">The raw PDF <c>D:</c> modification date string, or <see langword="null"/>.</param>
/// <remarks>
///     A plain record rather than a parser type, so the metadata mapping is testable without a parsed
///     document and no PdfKit type travels beyond the extractor that opened the file. Immutable and
///     thread-safe.
/// </remarks>
internal sealed record PdfInfoFields(
    string? Title,
    string? Author,
    string? Subject,
    string? Keywords,
    string? Creator,
    string? Producer,
    string? CreationDateRaw,
    string? ModifiedDateRaw);
