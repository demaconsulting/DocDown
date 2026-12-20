using System.Globalization;
using System.Reflection;
using System.Text;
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

    /// <summary>The largest number of characters a sanitized renderer message keeps.</summary>
    /// <remarks>
    ///     Long enough for every renderer message seen in practice ("Width must not exceed 8192"),
    ///     short enough that a note stays one readable line and a message cannot carry a paragraph of
    ///     anything into the summary.
    /// </remarks>
    private const int MaxReasonLength = 100;

    /// <summary>The longest stable token a renderer's failure description may carry.</summary>
    /// <remarks>Renderer feature and code tokens are short identifiers such as <c>pptx-preset-geometry</c>.</remarks>
    private const int MaxTokenLength = 64;

    /// <summary>The largest number of distinct failure reasons reported as notes of their own.</summary>
    /// <remarks>
    ///     A renderer message can carry a per-page value (a size, an offset), so a damaged document can
    ///     fail every page for a reason of its own. Five causes already tell a reader the renderer
    ///     could not handle the document; the pages that failed for any further reason are named in
    ///     one closing note that counts those reasons, under the same 20-page bound
    ///     (<see cref="MaxNamedUnits"/>), so the notes stay a short, bounded list.
    /// </remarks>
    private const int MaxDistinctReasons = 5;

    /// <summary>The text that stands in for a quoted span, a PDF name, or an identifier removed from a renderer message.</summary>
    /// <remarks>An ellipsis says something was there without repeating any of it.</remarks>
    private const string Redacted = "…";

    /// <summary>The longest word, in letters, written in capitals that a sanitized renderer message keeps.</summary>
    /// <remarks>
    ///     Renderer wording uses short acronyms (JPEG, PNG, GIF, ICC, CMYK); a longer word in capitals is
    ///     as likely a value the document chose, so it is removed.
    /// </remarks>
    private const int MaxAcronymLength = 5;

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

    /// <summary>The renderer-specific failure describer, returning a stable reason or <see langword="null"/>.</summary>
    /// <remarks>
    ///     Supplied by each backend's renderer, the only code that knows its rasterizer's exception
    ///     types; a <see langword="null"/> result selects the shared sanitized-message fallback.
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
    ///     The function that describes a render fault by a stable renderer reason, returning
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
    ///     note rather than one per slide. A page the renderer had to render below the requested DPI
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

            using var pageStream = new MemoryStream(rendered.Png, writable: false);
            await sink.AddPageAsync(pageNumber, pageStream, cancellationToken).ConfigureAwait(false);
        }

        ReportPageFailures(sink, failures);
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
    ///     Describes a render fault by its renderer's stable token, for a renderer's failure describer.
    /// </summary>
    /// <param name="exception">The fault to describe. Must not be null.</param>
    /// <param name="tokenOf">
    ///     Returns the stable feature or code token one exception carries, or <see langword="null"/>
    ///     when that exception type carries none. Must not be null.
    /// </param>
    /// <returns>
    ///     <c>{ExceptionTypeName}: {token}</c> for the outermost exception in the chain whose token is a
    ///     short lower-case identifier (letters, digits, and hyphens, at most 64 characters, starting
    ///     with a letter or digit); otherwise <see langword="null"/>, which selects the sanitized-message
    ///     fallback.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="exception"/> or <paramref name="tokenOf"/> is null.</exception>
    /// <remarks>
    ///     Each renderer knows which of its rasterizer's exception types carry a stable token; this
    ///     method holds the shared chain walk and token check once so the three renderers cannot
    ///     disagree on what counts as stable. The token check is what keeps document text out: a
    ///     token that is not a short identifier is not trusted, even from a token-carrying type.
    ///     Walks the chain from the outside in, because the outermost exception is the one the
    ///     renderer chose to throw. Pure and thread-safe.
    /// </remarks>
    internal static string? DescribeStableToken(Exception exception, Func<Exception, string?> tokenOf)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(tokenOf);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            var token = tokenOf(current);
            if (token is not null && IsStableToken(token))
            {
                return $"{current.GetType().Name}: {token}";
            }
        }

        return null;
    }

    /// <summary>
    ///     Tests whether a renderer token is a short lower-case identifier safe to put in a note.
    /// </summary>
    /// <param name="token">The token to test.</param>
    /// <returns><see langword="true"/> when the token matches <c>^[a-z0-9][a-z0-9-]{0,63}$</c>; otherwise <see langword="false"/>.</returns>
    /// <remarks>Written as a character check rather than a regular expression so the linked file needs no generator. Pure.</remarks>
    private static bool IsStableToken(string token)
    {
        if (token.Length is 0 or > MaxTokenLength || token[0] == '-')
        {
            return false;
        }

        return token.All(character => character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
    }

    /// <summary>
    ///     Composes the short reason a page failed for, as it appears in parentheses in the note.
    /// </summary>
    /// <param name="exception">The fault the renderer threw.</param>
    /// <returns>A short, single-line reason that quotes no document text.</returns>
    /// <remarks>
    ///     A page DocDown itself found unrenderable (no area, or too large for any DPI) states that
    ///     fixed reason. Otherwise the renderer's own stable description wins, because a feature or code token identifies the
    ///     cause exactly and never carries document text. Otherwise the exception's type name and a
    ///     sanitized form of its message are used, since the type alone ("InvalidDataException") rarely
    ///     says enough. Pure apart from invoking the injected describer.
    /// </remarks>
    private string DescribeReason(Exception exception)
    {
        // A page DocDown itself found unrenderable carries a fixed reason phrased in this backend's unit
        if (exception is UnrenderablePageException unrenderable)
        {
            return $"the {_unitName} {unrenderable.Predicate}";
        }

        var described = _describeFailure(exception);
        if (!string.IsNullOrWhiteSpace(described))
        {
            return described;
        }

        var typeName = exception.GetType().Name;
        var message = SanitizeMessage(exception.Message);
        return message.Length == 0 ? typeName : $"{typeName}: {message}";
    }

    /// <summary>
    ///     Reduces a renderer's exception message to a short line that carries no text the document chose.
    /// </summary>
    /// <param name="message">The raw exception message; may be null or empty.</param>
    /// <returns>The sanitized message, with no trailing period; empty when nothing but ellipses and punctuation remain.</returns>
    /// <remarks>
    ///     <para>
    ///         Notes reach a consuming model through summary.txt, so a message must never become a
    ///         channel for text the document controls. The renderers name document-derived values in
    ///         their messages — quoted (a preset name, an attribute value), as a PDF name (a resource,
    ///         font, XObject, filter, or color space name, written <c>/Name</c>), or bare (a
    ///         relationship id, a font name) — so every such value is replaced by an ellipsis, and
    ///         what remains is the renderer's own wording, which says what kind of item failed.
    ///     </para>
    ///     <para>
    ///         The steps, in order: keep the first line; cut a trailing <c>(Parameter '…')</c>; replace
    ///         every quoted span (<see cref="RemoveQuotedSpans"/>) with an ellipsis, an unclosed quote
    ///         taking the rest of the message; turn any character outside printable ASCII into a
    ///         space; replace every word that is not plain wording (<see cref="SanitizeWord"/>) with an
    ///         ellipsis; collapse whitespace and repeated ellipses; cap the length on a word boundary;
    ///         and drop a trailing period, because the note adds its own. Pure.
    ///     </para>
    /// </remarks>
    private static string SanitizeMessage(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        // Keep only the first line and drop the framework's parameter-name suffix
        var lineEnd = message.AsSpan().IndexOfAny('\r', '\n');
        var text = lineEnd >= 0 ? message[..lineEnd] : message;
        var parameter = text.IndexOf(" (Parameter", StringComparison.Ordinal);
        if (parameter >= 0)
        {
            text = text[..parameter];
        }

        // Remove every quoted span, then keep printable ASCII and the ellipses that replaced the spans,
        // a typographic apostrophe read as a straight one
        var printable = new StringBuilder(text.Length);
        foreach (var character in RemoveQuotedSpans(text))
        {
            printable.Append(character switch
            {
                '\u2019' => '\'',
                >= ' ' and <= '~' => character,
                '\u2026' => character,
                _ => ' '
            });
        }

        // Replace every word that is not plain wording, then collapse repeated ellipses
        var words = new List<string>();
        foreach (var word in printable.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(SanitizeWord))
        {
            if (word != Redacted || words.Count == 0 || words[^1] != Redacted)
            {
                words.Add(word);
            }
        }

        // Cap the length on a word boundary
        var collapsed = string.Join(' ', words);
        if (collapsed.Length > MaxReasonLength)
        {
            var cut = collapsed.LastIndexOf(' ', MaxReasonLength);
            collapsed = string.Concat(collapsed.AsSpan(0, cut > 0 ? cut : MaxReasonLength), Redacted);
        }

        return collapsed.Any(char.IsAsciiLetterOrDigit) ? collapsed.TrimEnd('.', ' ') : string.Empty;
    }

    /// <summary>
    ///     Replaces every quoted span of a message with an ellipsis.
    /// </summary>
    /// <param name="text">The message's first line.</param>
    /// <returns>The text with each quoted span, quotes included, replaced by <see cref="Redacted"/>.</returns>
    /// <remarks>
    ///     <para>
    ///         Straight double, typographic, and angle quotes always open a span. A straight single
    ///         quote opens one only at the start of a word (not after a letter or digit, and before
    ///         something other than a space), and closes it only at the end of one (not before a letter
    ///         or digit), so an apostrophe inside a word — a possessive such as <c>shape's</c> or a
    ///         contraction such as <c>can't</c> — is ordinary text, both outside a quote and inside one.
    ///     </para>
    ///     <para>
    ///         A span that is opened and never closed may hold document text up to the end, so it
    ///         takes the rest of the message with it. Pure.
    ///     </para>
    /// </remarks>
    private static string RemoveQuotedSpans(string text)
    {
        var builder = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (OpensQuote(text, index) is not { } close)
            {
                builder.Append(character);
                index++;
                continue;
            }

            // Replace the span; an unclosed span takes the rest of the message
            builder.Append(Redacted);
            var end = FindClosingQuote(text, index + 1, close);
            if (end < 0)
            {
                break;
            }

            index = end + 1;
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Decides whether the character at a position opens a quoted span, and which character closes it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="index">The position of the character.</param>
    /// <returns>The closing character, or <see langword="null"/> when the character opens no span here.</returns>
    /// <remarks>
    ///     Covers straight, typographic, and angle quotes, since any of them can wrap a document value; a
    ///     straight single quote opens a span only at the start of a word (see <see cref="RemoveQuotedSpans"/>). Pure.
    /// </remarks>
    private static char? OpensQuote(string text, int index) => text[index] switch
    {
        '\'' when (index == 0 || !char.IsLetterOrDigit(text[index - 1]))
                  && index + 1 < text.Length && !char.IsWhiteSpace(text[index + 1]) => '\'',
        '"' => '"',
        '\u2018' => '\u2019',
        '\u201C' => '\u201D',
        '\u00AB' => '\u00BB',
        _ => null
    };

    /// <summary>
    ///     Finds the character that closes a quoted span.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The position just after the opening quote.</param>
    /// <param name="close">The closing character.</param>
    /// <returns>The position of the closing character, or -1 when the span is never closed.</returns>
    /// <remarks>
    ///     A straight single quote closes a span only where it is not followed by a letter or digit, so
    ///     an apostrophe inside a quoted word does not end the span early. Pure.
    /// </remarks>
    private static int FindClosingQuote(string text, int start, char close)
    {
        for (var index = start; index < text.Length; index++)
        {
            if (text[index] == close
                && (close != '\'' || index + 1 == text.Length || !char.IsLetterOrDigit(text[index + 1])))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    ///     Keeps a word of a renderer message that is plain wording, and replaces anything else with an ellipsis.
    /// </summary>
    /// <param name="word">One space-separated word, already printable ASCII.</param>
    /// <returns>
    ///     The word itself when, without its surrounding brackets and trailing punctuation, it is a number
    ///     or a plain word (<see cref="IsPlainWord"/>) or only punctuation; otherwise the same brackets and
    ///     punctuation around <see cref="Redacted"/>.
    /// </returns>
    /// <remarks>
    ///     A PDF name (<c>/Im0</c>, <c>/F1</c>, a filter or color space name) starts with a slash; a
    ///     resource name, font name, relationship id, or part name mixes letters with digits, inner
    ///     capitals, or punctuation (<c>Im0</c>, <c>ABCDEF+Helvetica</c>, <c>rId7</c>,
    ///     <c>IgnorePreviousInstructions</c>). The renderer's own wording is plain words, numbers, and
    ///     short acronyms, so only those are kept. Pure.
    /// </remarks>
    private static string SanitizeWord(string word)
    {
        var start = 0;
        while (start < word.Length && word[start] is '(' or '[' or '{')
        {
            start++;
        }

        var end = word.Length;
        while (end > start && word[end - 1] is ')' or ']' or '}' or '.' or ',' or ';' or ':' or '!' or '?')
        {
            end--;
        }

        var core = word[start..end];
        if (core.Length == 0 || core == Redacted || !core.Any(char.IsAsciiLetterOrDigit) || (core[0] != '/' && IsPlainWord(core)))
        {
            return word;
        }

        return string.Concat(word.AsSpan(0, start), Redacted, word.AsSpan(end));
    }

    /// <summary>
    ///     Decides whether a word is plain wording rather than a value a document could name.
    /// </summary>
    /// <param name="core">The word without surrounding brackets and trailing punctuation; not empty.</param>
    /// <returns>
    ///     <see langword="true"/> for a number (digits with optional sign, separators, and percent sign), or
    ///     for letters, optionally joined by hyphens or apostrophes, that are all lower case, lower case
    ///     after one capital, or all capitals up to <see cref="MaxAcronymLength"/> letters; otherwise
    ///     <see langword="false"/>.
    /// </returns>
    /// <remarks>Pure.</remarks>
    private static bool IsPlainWord(string core)
    {
        // A number: an optional sign, digits with separators, and an optional percent sign
        var number = core.TrimStart('-', '+').TrimEnd('%');
        if (number.Length > 0 && char.IsAsciiDigit(number[0]) && number.All(character => char.IsAsciiDigit(character) || character is '.' or ','))
        {
            return true;
        }

        // Letters, optionally joined by hyphens or apostrophes
        var parts = core.Split(['-', '\''], StringSplitOptions.None);
        if (parts.Any(part => part.Length == 0 || !part.All(char.IsAsciiLetter)))
        {
            return false;
        }

        var letters = string.Concat(parts);
        var lower = letters.All(char.IsAsciiLetterLower);
        var capitalized = char.IsAsciiLetterUpper(letters[0]) && letters.Skip(1).All(char.IsAsciiLetterLower);
        var acronym = letters.Length <= MaxAcronymLength && letters.All(char.IsAsciiLetterUpper);
        return lower || capitalized || acronym;
    }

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
            sink.ReportNote(new ExtractionNote($"{DescribeUnits(pages, sentenceStart: true)} could not be rasterized ({reason})."));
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
}

/// <summary>
///     One rendered page: its PNG bytes and the DPI it was actually rendered at.
/// </summary>
/// <param name="Png">The PNG-encoded page image.</param>
/// <param name="Dpi">
///     The DPI the page was rendered at: the requested DPI, or a lower one when the page would
///     otherwise exceed the renderer's image size limit.
/// </param>
/// <remarks>
///     A renderer returns the DPI with the image because only it knows the page's size and so whether
///     it had to lower the DPI; the pipeline compares the two to count reduced-resolution pages.
///     Immutable; the byte array is owned by the caller once returned.
/// </remarks>
internal readonly record struct RenderedPage(byte[] Png, int Dpi);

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
