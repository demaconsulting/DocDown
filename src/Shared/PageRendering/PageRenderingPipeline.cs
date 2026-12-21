using System.Globalization;
using System.Reflection;
using DemaConsulting.DocDown.Core;

namespace DemaConsulting.DocDown.Rendering.Shared;

/// <summary>
///     The extraction pipeline shared by the page-rendering superset backends: buffer the source,
///     delegate the managed aspects with rendering suppressed, then rasterize the requested pages
///     with per-page fault isolation.
/// </summary>
/// <remarks>
///     <para>
///         The PDF, PowerPoint, and Visio page-rendering backends follow the identical
///         delegate-then-rasterize contract and differ only in the managed backend they compose, the
///         rasterizer they drive, the environment fact they record, and whether a rendered unit is
///         called a "page" or a "slide". This class holds that contract once so the three backends
///         cannot drift apart.
///     </para>
///     <para>
///         The file is compiled into each rendering assembly as an <c>internal</c> type (a linked
///         source file) rather than published from Core, so the rendering packages keep depending on
///         Core's public contract only and no new public API is introduced. Instances hold only the
///         immutable rasterization seam and are safe to reuse across extractions.
///     </para>
/// </remarks>
internal sealed class PageRenderingPipeline
{
    /// <summary>The largest number of page numbers one failure note names before it states how many more.</summary>
    /// <remarks>
    ///     The same bound the PDF backend's notes use, so a deck or document where one cause fails
    ///     every page still produces one short note rather than an unbounded list.
    /// </remarks>
    private const int MaxNamedUnits = 20;

    /// <summary>The largest number of distinct failure reasons reported as notes of their own.</summary>
    /// <remarks>
    ///     Reasons are fixed phrases, so a document fails its pages for only a handful of distinct
    ///     reasons; five already tell a reader the renderer could not handle the document. The pages
    ///     that failed for any further reason are named in one closing note that counts those reasons,
    ///     under the same 20-page bound (<see cref="MaxNamedUnits"/>), so the notes stay a short,
    ///     bounded list.
    /// </remarks>
    private const int MaxDistinctReasons = 5;

    /// <summary>The largest width or height, in pixels, a rendered page image can have.</summary>
    /// <remarks>
    ///     CanvasNet's own surface limit (<see cref="DemaConsulting.CanvasNet.Canvas.Surface.MaxDimension"/>),
    ///     which every renderer also passes to <see cref="FitDpi"/>, named here for the reduced-resolution
    ///     inventory detail. Every assembly this linked file is compiled into references CanvasNet.
    /// </remarks>
    private const int ImageLimitPixels = DemaConsulting.CanvasNet.Canvas.Surface.MaxDimension;

    /// <summary>The per-page rasterization function (source bytes, zero-based index, DPI) to the rendered page.</summary>
    /// <remarks>Injected so a test can substitute a function that faults on a chosen page.</remarks>
    private readonly Func<byte[], int, int, RenderedPage> _render;

    /// <summary>The page-count function the page selection is read from.</summary>
    /// <remarks>Injected for the same reason as <see cref="_render"/>, to exercise the count-failure path.</remarks>
    private readonly Func<byte[], int> _pageCount;

    /// <summary>The lower-case name of one rendered unit ("page" or "slide") used in notes.</summary>
    /// <remarks>Keeps each backend's notes phrased in its document's own vocabulary.</remarks>
    private readonly string _unitName;

    /// <summary>The renderer-specific failure describer, returning a fixed reason or <see langword="null"/>.</summary>
    /// <remarks>
    ///     Supplied by each backend's renderer, the only code that knows its rasterizer's own exception
    ///     types; a <see langword="null"/> result selects the shared reasons for the exception types every
    ///     renderer meets, and then the fixed generic reason (see <see cref="DescribeReason"/>).
    /// </remarks>
    private readonly Func<Exception, string?> _describeFailure;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PageRenderingPipeline"/> class.
    /// </summary>
    /// <param name="render">
    ///     The function that renders one page (source bytes, zero-based page index, requested DPI) to
    ///     its PNG bytes and the DPI it was actually rendered at. Must not be null.
    /// </param>
    /// <param name="pageCount">The function that reports how many pages the source has. Must not be null.</param>
    /// <param name="unitName">The lower-case name of one rendered unit, such as <c>"page"</c> or <c>"slide"</c>.</param>
    /// <param name="describeFailure">
    ///     The function that describes a render fault by a fixed, DocDown-authored reason for the
    ///     renderer's own exception types (see <see cref="DescribeByType"/>), returning
    ///     <see langword="null"/> when it has none. Must not be null.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="render"/>, <paramref name="pageCount"/>, <paramref name="unitName"/>, or
    ///     <paramref name="describeFailure"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>Captures the rasterization seam; performs no I/O.</remarks>
    public PageRenderingPipeline(
        Func<byte[], int, int, RenderedPage> render,
        Func<byte[], int> pageCount,
        string unitName,
        Func<Exception, string?> describeFailure)
    {
        ArgumentNullException.ThrowIfNull(render);
        ArgumentNullException.ThrowIfNull(pageCount);
        ArgumentNullException.ThrowIfNull(unitName);
        ArgumentNullException.ThrowIfNull(describeFailure);
        _render = render;
        _pageCount = pageCount;
        _unitName = unitName;
        _describeFailure = describeFailure;
    }

    /// <summary>
    ///     Runs a full superset extraction: the managed aspects through <paramref name="managedBackend"/>,
    ///     then the requested rendered pages.
    /// </summary>
    /// <param name="source">The document to extract. Must not be null.</param>
    /// <param name="context">The engine-supplied extraction context. Must not be null.</param>
    /// <param name="managedBackend">The managed backend that produces text, images, and metadata. Must not be null.</param>
    /// <param name="rendererFact">The environment fact naming the rasterizer, recorded once the managed aspects succeed.</param>
    /// <returns>
    ///     <see cref="ExtractionOutcome.Unreadable"/> when the managed backend reports it; otherwise
    ///     <see cref="ExtractionOutcome.Produced"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="source"/>, <paramref name="context"/>, or <paramref name="managedBackend"/> is
    ///     <see langword="null"/>.
    /// </exception>
    /// <remarks>
    ///     The source is buffered once because both the managed backend and the rasterizer read it
    ///     from the start and a stream source is not re-readable. A parser fault in the managed
    ///     backend propagates unchanged so Core converts it into a structured failure that still
    ///     writes the full layout. Page rasterization is skipped when rendering was not requested,
    ///     because selection may hand a rendering backend a non-rendering request when it is the
    ///     sole candidate for the format. Side effects: writes content, images, metadata, pages,
    ///     facts, and notes on the sink.
    /// </remarks>
    public async ValueTask<ExtractionOutcome> ExtractAsync(
        DocumentSource source, IExtractionContext context, IDocumentExtractor managedBackend, EnvironmentFact rendererFact)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(managedBackend);

        var sink = context.Sink;
        var options = context.Options;
        var cancellationToken = context.CancellationToken;

        // Buffer the source once: the managed backend reads it for text/images/metadata and the
        // rasterizer reads it again for rasterization, and a stream source is not re-readable
        var bytes = await ReadSourceAsync(source, cancellationToken).ConfigureAwait(false);

        // Delegate the managed aspects to the base backend, with rendering suppressed so it writes
        // content, images, metadata, and its own notes without attempting page output itself
        var delegatedContext = new DelegatedExtractionContext(context, options.Clone());
        delegatedContext.Options.RenderPages = false;
        using var delegatedStream = new MemoryStream(bytes, writable: false);
        var delegatedSource = DocumentSource.FromStream(delegatedStream, source.FileName);
        var baseOutcome = await managedBackend.ExtractAsync(delegatedSource, delegatedContext).ConfigureAwait(false);
        if (baseOutcome == ExtractionOutcome.Unreadable)
        {
            return baseOutcome;
        }

        // Record the authoritative rendering fact under a distinct key, complementing (not
        // contradicting) the base backend's own page-rendering fact
        sink.ReportEnvironmentFact(rendererFact);

        // Rasterize the requested pages only when rendering was actually requested
        if (options.RenderPages)
        {
            await RenderPagesAsync(bytes, sink, options, cancellationToken).ConfigureAwait(false);
        }

        return ExtractionOutcome.Produced;
    }

    /// <summary>
    ///     Runs a rendering backend's round-trip self-test against its embedded probe document.
    /// </summary>
    /// <param name="assembly">The rendering assembly carrying the probe resource. Must not be null.</param>
    /// <param name="probeResourceName">The manifest resource name of the probe document.</param>
    /// <param name="render">The production rasterization function to exercise. Must not be null.</param>
    /// <param name="unitName">The lower-case name of one rendered unit, used in failure messages.</param>
    /// <returns>A passed result when the first page renders to a valid PNG; otherwise a failed result.</returns>
    /// <remarks>
    ///     Proves the rasterizer is genuinely functional in this deployment, not merely referenceable.
    ///     A self-test is an isolation boundary: every fault is reported as data rather than thrown at
    ///     the caller, so one broken backend cannot abort the whole validation run.
    /// </remarks>
    public static SelfTestResult RunRenderRoundTrip(
        Assembly assembly, string probeResourceName, Func<byte[], int, int, RenderedPage> render, string unitName)
    {
        var started = DateTimeOffset.UtcNow;
        try
        {
            var bytes = SelfTestProbe.Load(assembly, probeResourceName);
            var png = render(bytes, 0, 96).Png;
            return IsValidPng(png)
                ? SelfTestResult.Passed(DateTimeOffset.UtcNow - started)
                : SelfTestResult.Failed(
                    $"The {unitName} renderer produced output that is not a valid PNG for the embedded document.",
                    DateTimeOffset.UtcNow - started);
        }
#pragma warning disable CA1031 // A self-test reports every fault as data rather than throwing at its caller
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return SelfTestResult.Failed(
                $"The {unitName} renderer could not complete a round trip in this environment: {exception.Message}",
                DateTimeOffset.UtcNow - started);
        }
    }

    /// <summary>
    ///     Reads the source document fully into memory.
    /// </summary>
    /// <param name="source">The source to read.</param>
    /// <param name="cancellationToken">A token to observe for cancellation.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     A stream-backed source is read-once and possibly non-seekable, so buffering once makes
    ///     both reads identical rather than making a stream source fail late. Read-only I/O.
    /// </remarks>
    private static async ValueTask<byte[]> ReadSourceAsync(DocumentSource source, CancellationToken cancellationToken)
    {
        using var stream = source.OpenRead();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>
    ///     Rasterizes the requested pages to the sink, isolating each page's faults.
    /// </summary>
    /// <param name="bytes">The buffered source document bytes.</param>
    /// <param name="sink">The sink to write rendered pages and notes through.</param>
    /// <param name="options">The effective options carrying the page range and render DPI.</param>
    /// <param name="cancellationToken">A token to observe for cancellation.</param>
    /// <remarks>
    ///     Renders each selected page independently so one unrenderable page records a note rather
    ///     than aborting the whole extraction. Cancellation propagates; every other fault is caught
    ///     per page and grouped by its reason, and after the loop one note per reason names the pages
    ///     that failed for it, so a deck where one unsupported feature fails every slide yields one
    ///     note rather than one per slide. A page the renderer drew with some elements left out (see
    ///     <see cref="RenderedPage.Omissions"/>) is written, and the omissions are grouped by reason into
    ///     notes the same way, so an incomplete image is never presented as complete. A page the
    ///     renderer had to render below the requested DPI
    ///     to fit the image size limit is a deliberate reduction, not a failure, so it is counted in
    ///     the inventory rather than noted. When no page was selected to render,
    ///     the outcome is recorded here rather than inferred by Core, because Core cannot tell this
    ///     note apart from an unrelated one the delegated base backend may have already recorded.
    ///     Side effect: writes pages, notes, and an inventory count on the sink.
    /// </remarks>
    private async ValueTask RenderPagesAsync(
        byte[] bytes, IExtractionSink sink, ExtractionOptions options, CancellationToken cancellationToken)
    {
        List<int> pageNumbers;
        try
        {
            pageNumbers = SelectPageNumbers(bytes, options.Pages);
        }
        catch (OperationCanceledException)
        {
            // Cancellation is a caller decision, not a count fault; let it propagate
            throw;
        }
#pragma warning disable CA1031 // A count fault costs the pages, not the extraction: the delegated content is already written
        catch (Exception)
#pragma warning restore CA1031
        {
            // The managed delegate already read this document, so its text, images and metadata
            // stand. Only the rendered pages are lost, and that is reported as a plain note rather
            // than collapsing an otherwise good extraction into an unreadable one.
            sink.ReportNote(new ExtractionNote(
                $"{Capitalize(_unitName)}s could not be counted, so no {_unitName} images were rendered."));
            return;
        }

        if (pageNumbers.Count == 0)
        {
            // No page was selected to render (an empty document, or a page range matching
            // nothing): state that plainly, since Core cannot distinguish this from a note the
            // delegated base backend already recorded for an unrelated reason
            sink.ReportNote(new ExtractionNote(
                "Page rendering was requested and a renderer was available, but no pages were produced."));
            return;
        }

        // The pages that failed, grouped by the reason each failed for
        var failures = new Dictionary<string, SortedSet<int>>(StringComparer.Ordinal);

        // The elements the renderer left out of pages it still rendered, grouped by reason
        var omissions = new Dictionary<string, OmittedElements>(StringComparer.Ordinal);

        // The pages rendered below the requested DPI, and the lowest DPI any of them was rendered at
        var reduced = new SortedSet<int>();
        var lowestDpi = options.PageRenderDpi;
        foreach (var pageNumber in pageNumbers)
        {
            cancellationToken.ThrowIfCancellationRequested();

            RenderedPage rendered;
            try
            {
                rendered = _render(bytes, pageNumber - 1, options.PageRenderDpi);
            }
            catch (OperationCanceledException)
            {
                // Cancellation is a caller decision, not a render fault; let it propagate
                throw;
            }
#pragma warning disable CA1031 // Per-page fault isolation: any render fault becomes a note, never an exception to the caller
            catch (Exception exception)
#pragma warning restore CA1031
            {
                var reason = DescribeReason(exception);
                if (!failures.TryGetValue(reason, out var pages))
                {
                    pages = [];
                    failures.Add(reason, pages);
                }

                pages.Add(pageNumber);
                continue;
            }

            if (rendered.Dpi < options.PageRenderDpi)
            {
                reduced.Add(pageNumber);
                lowestDpi = Math.Min(lowestDpi, rendered.Dpi);
            }

            // Group the elements the renderer left out of this page by their reason
            foreach (var reason in rendered.Omissions ?? [])
            {
                if (!omissions.TryGetValue(reason, out var omitted))
                {
                    omitted = new OmittedElements();
                    omissions.Add(reason, omitted);
                }

                omitted.Pages.Add(pageNumber);
                omitted.Count++;
            }

            using var pageStream = new MemoryStream(rendered.Png, writable: false);
            await sink.AddPageAsync(pageNumber, pageStream, cancellationToken).ConfigureAwait(false);
        }

        ReportPageFailures(sink, failures);
        ReportOmissions(sink, omissions);
        ReportReducedResolution(sink, reduced, options.PageRenderDpi, lowestDpi);
    }

    /// <summary>
    ///     Chooses the DPI to render a page at so its image fits within the pixel limit.
    /// </summary>
    /// <param name="widthInches">The page's displayed width, in inches.</param>
    /// <param name="heightInches">The page's displayed height, in inches.</param>
    /// <param name="requestedDpi">The DPI the caller asked for; must be at least 1.</param>
    /// <param name="maxPixels">The largest width or height, in pixels, the renderer can produce; must be at least 1.</param>
    /// <returns>
    ///     <paramref name="requestedDpi"/> when the page fits at it; otherwise the largest whole DPI at which
    ///     the page's longer side stays within <paramref name="maxPixels"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="requestedDpi"/> or <paramref name="maxPixels"/> is less than 1.
    /// </exception>
    /// <exception cref="UnrenderablePageException">
    ///     Thrown when either size is zero, negative, or not finite (the page has no area to draw), or when
    ///     the page is so large that even 1 DPI would exceed <paramref name="maxPixels"/>.
    /// </exception>
    /// <remarks>
    ///     <para>
    ///         The renderers cannot create an image wider or taller than their surface limit, so a large
    ///         page (a poster, a wide drawing) or an ordinary page at a high requested DPI would otherwise
    ///         fail outright. Lowering the DPI for that page alone keeps a readable image instead of none,
    ///         and the caller records the reduction in the inventory.
    ///     </para>
    ///     <para>
    ///         The renderers size the image as <c>round(inches × dpi)</c>. Because
    ///         <c>inches × floor(maxPixels / inches) ≤ maxPixels</c>, the rounded size never exceeds the
    ///         limit, so the result is safe without a second check. Pure and thread-safe; called by each
    ///         renderer inside its single document open, so no page is parsed twice.
    ///     </para>
    /// </remarks>
    internal static int FitDpi(double widthInches, double heightInches, int requestedDpi, int maxPixels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(requestedDpi, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPixels, 1);

        // A page with no area cannot be drawn at any resolution
        if (!double.IsFinite(widthInches) || !double.IsFinite(heightInches) || widthInches <= 0 || heightInches <= 0)
        {
            throw new UnrenderablePageException("has zero width or height");
        }

        // The largest whole DPI at which the longer side still fits
        var fit = Math.Floor(maxPixels / Math.Max(widthInches, heightInches));
        if (fit < 1)
        {
            throw new UnrenderablePageException(string.Format(
                CultureInfo.InvariantCulture, "is too large to render within the {0:N0}-pixel limit", maxPixels));
        }

        return fit < requestedDpi ? (int)fit : requestedDpi;
    }

    /// <summary>
    ///     Selects the 1-based page numbers to render, honoring a requested page range.
    /// </summary>
    /// <param name="bytes">The buffered source document bytes.</param>
    /// <param name="range">The requested inclusive page range, or <see langword="null"/> for the whole document.</param>
    /// <returns>The selected page numbers in document order; empty when the document has no pages.</returns>
    /// <remarks>
    ///     Reads the page count through the same rasterization seam that renders the pages, so the
    ///     selection cannot disagree with what the renderer can actually reach. Pages outside the
    ///     document are silently absent from the selection rather than an error, matching the
    ///     managed backends' page-range behavior. Read-only over the buffered bytes.
    /// </remarks>
    private List<int> SelectPageNumbers(byte[] bytes, PageRange? range)
    {
        var pageCount = _pageCount(bytes);
        var numbers = new List<int>(pageCount);
        for (var number = 1; number <= pageCount; number++)
        {
            if (range is not { } selected || selected.Contains(number))
            {
                numbers.Add(number);
            }
        }

        return numbers;
    }

    /// <summary>
    ///     Describes a render fault by a fixed reason for its exception type, for a renderer's failure
    ///     describer and for the reasons every renderer shares.
    /// </summary>
    /// <param name="exception">The fault to describe. Must not be null.</param>
    /// <param name="phraseOf">
    ///     Returns the fixed, DocDown-authored phrase for one exception, chosen by its type alone, or
    ///     <see langword="null"/> when that type has none. Must not be null, and must never build a phrase
    ///     from anything the exception carries.
    /// </param>
    /// <returns>
    ///     <c>{phrase} ({ExceptionTypeName})</c> for the outermost exception in the chain that has a
    ///     phrase, such as <c>the renderer does not support an element on the slide
    ///     (PptxUnsupportedFeatureException)</c>; otherwise <see langword="null"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="exception"/> or <paramref name="phraseOf"/> is null.</exception>
    /// <remarks>
    ///     <para>
    ///         Notes reach a consuming model through summary.txt, so a reason must never carry text the
    ///         document controls. Renderer messages, feature tokens, and codes can all repeat document
    ///         values (a preset name, an arrowhead number, a resource name), so none of them is used:
    ///         the reason is a phrase DocDown wrote for the exception's type, and the type's name, which
    ///         is fixed by the renderer's code. Nothing a document chose can change either.
    ///     </para>
    ///     <para>
    ///         Walks the chain from the outside in, because the outermost exception is the one the
    ///         renderer chose to throw. Holding the walk once keeps the three renderers and the shared
    ///         reasons from disagreeing on what is described. Pure and thread-safe.
    ///     </para>
    /// </remarks>
    internal static string? DescribeByType(Exception exception, Func<Exception, string?> phraseOf)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(phraseOf);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (phraseOf(current) is { } phrase)
            {
                return $"{phrase} ({current.GetType().Name})";
            }
        }

        return null;
    }

    /// <summary>
    ///     Composes the short reason a page failed for, as it appears after the colon in the note.
    /// </summary>
    /// <param name="exception">The fault the renderer threw.</param>
    /// <returns>A short, single-line reason built only from fixed phrases and an exception type name.</returns>
    /// <remarks>
    ///     The reason is chosen in order: a page DocDown itself found unrenderable (no area, or too large
    ///     for any DPI) states that fixed reason; otherwise the renderer's own describer names its
    ///     rasterizer's exception types; otherwise the reasons every renderer shares
    ///     (<see cref="SharedPhraseOf"/>) apply; otherwise the fixed generic reason <c>the renderer
    ///     failed ({ExceptionTypeName})</c>. No exception message, token, or code is ever included (see
    ///     <see cref="DescribeByType"/>). Pure apart from invoking the injected describer.
    /// </remarks>
    private string DescribeReason(Exception exception)
    {
        // A page DocDown itself found unrenderable carries a fixed reason phrased in this backend's unit
        if (exception is UnrenderablePageException unrenderable)
        {
            return $"the {_unitName} {unrenderable.Predicate}";
        }

        // The renderer's own exception types, then those every renderer meets, then the generic reason
        var described = _describeFailure(exception);
        if (!string.IsNullOrWhiteSpace(described))
        {
            return described;
        }

        return DescribeByType(exception, SharedPhraseOf)
            ?? $"the renderer failed ({exception.GetType().Name})";
    }

    /// <summary>
    ///     Chooses the fixed phrase for an exception type every renderer can meet.
    /// </summary>
    /// <param name="exception">One exception of the fault's chain.</param>
    /// <returns>The phrase for its type, or <see langword="null"/> when the type has none.</returns>
    /// <remarks>
    ///     Covers CanvasNet's shared image and packaging exceptions, which every rendering assembly this
    ///     file is compiled into references, and the framework's exceptions for exhausted resources,
    ///     unsupported content, and unreadable data. More specific types come first. Pure.
    /// </remarks>
    private string? SharedPhraseOf(Exception exception) => exception switch
    {
        DemaConsulting.CanvasNet.Codecs.UnsupportedImageFeatureException =>
            $"the renderer does not support an image on the {_unitName}",
        DemaConsulting.CanvasNet.ImageSources.ImageSourceRefusedException =>
            $"the renderer refused an image source on the {_unitName}",
        DemaConsulting.CanvasNet.ImageSources.ImageSourceBudgetException
            or OutOfMemoryException
            or InsufficientExecutionStackException => "the renderer ran out of its resource budget",
        DemaConsulting.CanvasNet.Packaging.OpcFormatException => "the renderer could not read the document's package",
        NotSupportedException => $"the renderer does not support an element on the {_unitName}",
        InvalidDataException or FormatException or EndOfStreamException or System.Xml.XmlException =>
            $"the renderer could not read the {_unitName}'s data",
        _ => null
    };

    /// <summary>
    ///     Reports the page failures as plain notes, one per reason, for at most <see cref="MaxDistinctReasons"/> reasons.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="failures">The failed page numbers grouped by reason; may be empty.</param>
    /// <remarks>
    ///     Each note states the extraction fact that these pages could not be rasterized and the
    ///     renderer's reason, without assigning a code, severity, remedy, or impact. Notes are ordered
    ///     by the first page each names, so repeated runs report identically. The pages that failed
    ///     for a reason beyond the first <see cref="MaxDistinctReasons"/> are named in one closing note
    ///     that counts those further reasons, such as <c>Pages 7 and 9 could not be rasterized for 2
    ///     more reasons.</c> Side effect: records on the sink.
    /// </remarks>
    private void ReportPageFailures(IExtractionSink sink, Dictionary<string, SortedSet<int>> failures)
    {
        var ordered = failures.OrderBy(failure => failure.Value.Min).ToList();
        foreach (var (reason, pages) in ordered.Take(MaxDistinctReasons))
        {
            sink.ReportNote(new ExtractionNote($"{DescribeUnits(pages, sentenceStart: true)} could not be rasterized: {reason}."));
        }

        // The pages of every further reason share one note that counts those reasons
        var more = ordered.Count - MaxDistinctReasons;
        if (more > 0)
        {
            var pages = new SortedSet<int>(ordered.Skip(MaxDistinctReasons).SelectMany(failure => failure.Value));
            var reasons = more == 1 ? "1 more reason" : string.Format(CultureInfo.InvariantCulture, "{0} more reasons", more);
            sink.ReportNote(new ExtractionNote($"{DescribeUnits(pages, sentenceStart: true)} could not be rasterized for {reasons}."));
        }
    }

    /// <summary>
    ///     Reports the elements the renderer left out of rendered pages as plain notes, one per reason,
    ///     for at most <see cref="MaxDistinctReasons"/> reasons.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="omissions">The omitted elements grouped by reason; may be empty.</param>
    /// <remarks>
    ///     Each note states the extraction fact that these pages were rasterized with some elements left
    ///     out, how many, and the renderer's fixed reason, such as <c>Slides 1, 4, and 5 were rasterized
    ///     with 3 elements left out: the renderer does not support an element on the slide
    ///     (PptxUnsupportedFeatureException).</c> The page images are written, so the note is what tells a
    ///     reader an image is incomplete. Notes follow the same order and bounds as the failure notes
    ///     (<see cref="ReportPageFailures"/>): ordered by the first page each names, at most
    ///     <see cref="MaxDistinctReasons"/> reasons, and the pages of every further reason named in one
    ///     closing note that counts those reasons and their elements. Side effect: records on the sink.
    /// </remarks>
    private void ReportOmissions(IExtractionSink sink, Dictionary<string, OmittedElements> omissions)
    {
        var ordered = omissions.OrderBy(omission => omission.Value.Pages.Min).ToList();
        foreach (var (reason, omitted) in ordered.Take(MaxDistinctReasons))
        {
            sink.ReportNote(new ExtractionNote(
                $"{DescribeOmittedUnits(omitted.Pages)} with {DescribeElements(omitted.Count)} left out: {reason}."));
        }

        // The pages of every further reason share one note that counts those reasons and their elements
        var more = ordered.Count - MaxDistinctReasons;
        if (more > 0)
        {
            var further = ordered.Skip(MaxDistinctReasons).ToList();
            var pages = new SortedSet<int>(further.SelectMany(omission => omission.Value.Pages));
            var count = further.Sum(omission => omission.Value.Count);
            var reasons = more == 1 ? "1 more reason" : string.Format(CultureInfo.InvariantCulture, "{0} more reasons", more);
            sink.ReportNote(new ExtractionNote(
                $"{DescribeOmittedUnits(pages)} with {DescribeElements(count)} left out for {reasons}."));
        }
    }

    /// <summary>
    ///     States the pages that were rasterized with elements left out, with the verb agreeing in number.
    /// </summary>
    /// <param name="pages">The 1-based page numbers in ascending order; must not be empty.</param>
    /// <returns>A phrase such as <c>Slide 3 was rasterized</c> or <c>Slides 1 and 2 were rasterized</c>.</returns>
    /// <remarks>Uses the bounded page list of <see cref="DescribeUnits"/>. Pure.</remarks>
    private string DescribeOmittedUnits(SortedSet<int> pages) =>
        $"{DescribeUnits(pages, sentenceStart: true)} {(pages.Count == 1 ? "was" : "were")} rasterized";

    /// <summary>
    ///     States a count of elements with the noun agreeing in number.
    /// </summary>
    /// <param name="count">The number of elements; at least 1.</param>
    /// <returns><c>1 element</c> or, for example, <c>21 elements</c>.</returns>
    /// <remarks>Uses the invariant culture so notes do not vary by machine locale. Pure.</remarks>
    private static string DescribeElements(int count) =>
        count == 1 ? "1 element" : string.Format(CultureInfo.InvariantCulture, "{0} elements", count);

    /// <summary>
    ///     Reports the pages rendered below the requested DPI as one inventory count.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="reduced">The page numbers rendered at reduced resolution; may be empty.</param>
    /// <param name="requestedDpi">The DPI the caller requested.</param>
    /// <param name="lowestDpi">The lowest DPI any of those pages was rendered at.</param>
    /// <remarks>
    ///     A reduced resolution is a deliberate choice DocDown made so the page could be rendered at
    ///     all, not something it failed to do, so it is an inventory count with a detail naming the
    ///     pages and the DPI range rather than a note. Nothing is reported when no page was reduced.
    ///     Side effect: records on the sink.
    /// </remarks>
    private void ReportReducedResolution(IExtractionSink sink, SortedSet<int> reduced, int requestedDpi, int lowestDpi)
    {
        if (reduced.Count == 0)
        {
            return;
        }

        var detail = string.Format(
            CultureInfo.InvariantCulture,
            "{0}; lowered from {1} dpi to fit the {2:N0}-pixel image limit, down to {3} dpi",
            DescribeUnits(reduced, sentenceStart: false),
            requestedDpi,
            ImageLimitPixels,
            lowestDpi);
        sink.ReportContentFeature(new ContentFeature(
            $"{_unitName}s rendered at reduced resolution", reduced.Count, $"{_unitName} rendered at reduced resolution")
        {
            Detail = detail
        });
    }

    /// <summary>
    ///     States a set of page numbers as a bounded, plain-language list.
    /// </summary>
    /// <param name="numbers">The 1-based page numbers in ascending order; must not be empty.</param>
    /// <param name="sentenceStart">
    ///     <see langword="true"/> to capitalize the unit name, for a phrase that starts a note; <see langword="false"/>
    ///     for a phrase inside an inventory detail.
    /// </param>
    /// <returns>
    ///     A phrase such as <c>Slide 3</c>, <c>Pages 1 and 2</c>, <c>Pages 1, 2, and 4</c>, or, past
    ///     twenty pages, <c>Pages 1, 2, …, 20, and 7 more pages</c>.
    /// </returns>
    /// <remarks>
    ///     Follows the same wording rule as the PDF backend's page lists, so every note DocDown writes
    ///     about pages reads the same way; that rule is internal to another assembly, so it is
    ///     restated here with this backend's unit name. Pure.
    /// </remarks>
    private string DescribeUnits(SortedSet<int> numbers, bool sentenceStart)
    {
        var unit = sentenceStart ? Capitalize(_unitName) : _unitName;
        var named = numbers.Take(MaxNamedUnits).Select(number => number.ToString(CultureInfo.InvariantCulture)).ToList();
        var remaining = numbers.Count - named.Count;
        if (remaining > 0)
        {
            var more = remaining == 1
                ? $"1 more {_unitName}"
                : string.Format(CultureInfo.InvariantCulture, "{0} more {1}s", remaining, _unitName);
            return $"{unit}s {string.Join(", ", named)}, and {more}";
        }

        return named.Count switch
        {
            1 => $"{unit} {named[0]}",
            2 => $"{unit}s {named[0]} and {named[1]}",
            _ => $"{unit}s {string.Join(", ", named.Take(named.Count - 1))}, and {named[^1]}"
        };
    }

    /// <summary>
    ///     Upper-cases the first character of a unit name for use at the start of a sentence.
    /// </summary>
    /// <param name="unitName">The lower-case unit name; must be non-empty.</param>
    /// <returns>The unit name with its first character upper-cased.</returns>
    /// <remarks>Pure; uses the invariant culture so notes do not vary by machine locale.</remarks>
    private static string Capitalize(string unitName) =>
        string.Concat(char.ToUpperInvariant(unitName[0]).ToString(), unitName[1..]);

    /// <summary>
    ///     Tests whether a byte buffer begins with the PNG signature.
    /// </summary>
    /// <param name="bytes">The bytes to inspect.</param>
    /// <returns><see langword="true"/> when the buffer starts with the eight-byte PNG signature; otherwise <see langword="false"/>.</returns>
    /// <remarks>
    ///     A structural check the self-test can make without decoding the image: enough to prove the
    ///     encoder produced a PNG, not the pixels it contains. Pure.
    /// </remarks>
    private static bool IsValidPng(byte[] bytes) =>
        bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
        && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;

    /// <summary>
    ///     The elements left out for one reason: the pages they were on and how many there were.
    /// </summary>
    /// <remarks>
    ///     A page can leave out several elements for one reason, so the count is kept apart from the
    ///     page set. Mutable, and used only within one <see cref="RenderPagesAsync"/> call.
    /// </remarks>
    private sealed class OmittedElements
    {
        /// <summary>Gets the 1-based numbers of the pages the elements were left out of.</summary>
        public SortedSet<int> Pages { get; } = [];

        /// <summary>Gets or sets the number of elements left out.</summary>
        public int Count { get; set; }
    }
}

/// <summary>
///     One rendered page: its PNG bytes, the DPI it was actually rendered at, and the elements the
///     renderer left out of it.
/// </summary>
/// <param name="Png">The PNG-encoded page image.</param>
/// <param name="Dpi">
///     The DPI the page was rendered at: the requested DPI, or a lower one when the page would
///     otherwise exceed the renderer's image size limit.
/// </param>
/// <param name="Omissions">
///     One fixed, DocDown-authored reason per element the renderer could not draw and left out while
///     still rendering the rest of the page, or <see langword="null"/> (or empty) when nothing was left
///     out. Reasons must never carry text the document controls.
/// </param>
/// <remarks>
///     A renderer returns the DPI with the image because only it knows the page's size and so whether
///     it had to lower the DPI; the pipeline compares the two to count reduced-resolution pages. It
///     returns the omissions for the same reason: only the renderer sees the elements it skipped, and
///     the pipeline turns them into notes so an incomplete image is never presented as complete.
///     Immutable; the byte array and list are owned by the caller once returned.
/// </remarks>
internal readonly record struct RenderedPage(byte[] Png, int Dpi, IReadOnlyList<string>? Omissions = null);

/// <summary>
///     Signals that DocDown itself found a page unrenderable before asking the rasterizer, with a
///     fixed reason that quotes nothing from the document.
/// </summary>
/// <remarks>
///     Thrown by <see cref="PageRenderingPipeline.FitDpi"/> for a page with no area or a page too large
///     for any DPI. The pipeline recognizes this type and phrases the note's reason from
///     <see cref="Predicate"/> with its own unit name ("the page has zero width or height"), so the
///     reason reads naturally for pages and slides alike. Never escapes the pipeline's per-page fault
///     isolation.
/// </remarks>
#pragma warning disable S3871 // Internal by design: it never escapes the pipeline's per-page fault isolation, and public would add API to three packages
internal sealed class UnrenderablePageException : Exception
#pragma warning restore S3871
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="UnrenderablePageException"/> class.
    /// </summary>
    /// <param name="predicate">
    ///     The reason as a predicate that follows "the page" or "the slide", such as
    ///     <c>has zero width or height</c>. Must not be null or blank.
    /// </param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="predicate"/> is null or blank.</exception>
    /// <remarks>The exception message reads "The page {predicate}." for diagnostics.</remarks>
    public UnrenderablePageException(string predicate)
        : base($"The page {predicate}.")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(predicate);
        Predicate = predicate;
    }

    /// <summary>Gets the reason as a predicate that follows the unit name, such as <c>has zero width or height</c>.</summary>
    /// <remarks>Fixed DocDown wording, safe to place in a note without sanitizing.</remarks>
    public string Predicate { get; }
}

/// <summary>
///     An <see cref="IExtractionContext"/> that reuses an outer context but substitutes a modified
///     options object for the delegated managed extraction.
/// </summary>
/// <remarks>
///     Core keeps its own <see cref="IExtractionContext"/> implementation internal, so the rendering
///     backends supply their own to run the managed backend against the same sink, format,
///     environment, and cancellation token while overriding the options — specifically to force
///     <see cref="ExtractionOptions.RenderPages"/> off so the delegate leaves page output to the
///     rendering backend. Immutable after construction and safe to read from the extraction thread.
/// </remarks>
internal sealed class DelegatedExtractionContext : IExtractionContext
{
    /// <summary>The outer context whose sink, format, environment, and token are reused.</summary>
    /// <remarks>Everything except the options passes straight through to the delegated backend.</remarks>
    private readonly IExtractionContext _inner;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DelegatedExtractionContext"/> class.
    /// </summary>
    /// <param name="inner">The outer context to reuse. Must not be null.</param>
    /// <param name="options">The already-cloned options for the delegated extraction. Must not be null.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="inner"/> or <paramref name="options"/> is null.</exception>
    /// <remarks>Captures the substitute options so the caller can adjust them before delegating.</remarks>
    public DelegatedExtractionContext(IExtractionContext inner, ExtractionOptions options)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(options);
        _inner = inner;
        Options = options;
    }

    /// <inheritdoc />
    public ExtractionOptions Options { get; }

    /// <inheritdoc />
    public IExtractionSink Sink => _inner.Sink;

    /// <inheritdoc />
    public FormatDetection DetectedFormat => _inner.DetectedFormat;

    /// <inheritdoc />
    public ExtractorDescriptor SelectedExtractor => _inner.SelectedExtractor;

    /// <inheritdoc />
    public ExtractionEnvironment Environment => _inner.Environment;

    /// <inheritdoc />
    public CancellationToken CancellationToken => _inner.CancellationToken;
}
