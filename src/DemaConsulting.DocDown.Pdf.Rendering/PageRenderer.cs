using DemaConsulting.CanvasNet.Canvas;
using DemaConsulting.CanvasNet.Codecs;
using DemaConsulting.DocDown.Pdf.Shared;
using DemaConsulting.DocDown.Rendering.Shared;
using CanvasPdfDocument = DemaConsulting.CanvasNet.Pdf.PdfDocument;
using KitPdfDocument = DemaConsulting.PdfKit.PdfDocument;

namespace DemaConsulting.DocDown.Pdf.Rendering;

/// <summary>
///     The single rasterization seam of this package: it rasterizes one PDF page to a PNG through
///     DemaConsulting.CanvasNet.Pdf, a fully-managed PDF rasterizer, over a document opened with
///     DemaConsulting.PdfKit.
/// </summary>
/// <remarks>
///     <para>
///         Every CanvasNet.Pdf/CanvasNet/PdfKit call of this package lives here so the rest of the
///         package — and the rest of DocDown — stays decoupled from the exact rasterization API and
///         can be reasoned about without it in view. DocDown's public surface names no CanvasNet or
///         PdfKit type (see <c>PublicApi_AllPublicMembers_ExposeNoCanvasNetTypes</c> in the test
///         suite).
///     </para>
///     <para>
///         Each call opens the PDF with PdfKit — the same parser the base PDF backend reads it with
///         — and hands that document to CanvasNet.Pdf through its non-owning
///         <c>PdfDocument.Open(PdfKit.PdfDocument)</c> wrapper, so the page count and the pages
///         rendered are read by the same parser, though each call parses the file afresh.
///         CanvasNet.Pdf sizes a page by its crop box clipped to its media box, parses damaged
///         files leniently, and fails closed (throws) for a document it cannot open, a wrong or
///         missing password, an exhausted resource limit, or a document with no usable page.
///     </para>
///     <para>
///         <strong>No process-wide lock guards these calls.</strong> CanvasNet.Pdf and PdfKit are
///         fully-managed libraries with no shared mutable per-call state: each call opens and
///         disposes its own document instances. This mirrors the repo's established pattern for a
///         fully-managed backend (see
///         <c>DemaConsulting.DocDown.Pdf</c>'s <c>PdfDocumentExtractor.ProbeAvailability</c>, which is likewise
///         unconditional and lock-free). The one shared mutable state in the dependency graph —
///         CanvasNet's process-wide face cache, which holds the parsed bundled fonts that the
///         DemaConsulting.Fonts packages supply — is confirmed safe for concurrent use by design: it is
///         a bounded, thread-safe, least-recently-used cache whose entries each parse their font once
///         through a <see cref="System.Lazy{T}"/> in
///         <see cref="System.Threading.LazyThreadSafetyMode.ExecutionAndPublication"/> mode
///         (concurrent callers block on the single parse and share its published result), and a lock
///         guards only the dictionary and the recency list. The concurrent-render test in this
///         package's test suite is the regression guard for this behavior.
///     </para>
/// </remarks>
internal static class PageRenderer
{
    /// <summary>The number of PDF points in one inch.</summary>
    /// <remarks>CanvasNet.Pdf reports page sizes in points, and a DPI is per inch.</remarks>
    private const double PointsPerInch = 72.0;

    /// <summary>The reason, as a predicate after "the page", for a page refused because a color space refers to itself.</summary>
    /// <remarks>Fixed DocDown wording; the note reads "the page has a color space that refers to itself".</remarks>
    internal const string CyclicColorSpacePredicate = "has a color space that refers to itself";

    /// <summary>The reason, as a predicate after "the page", for a page refused because its color spaces nest too deeply.</summary>
    /// <remarks>Fixed DocDown wording built from <see cref="PdfColorSpaceGuard.MaxColorSpaceNesting"/>.</remarks>
    internal static readonly string DeepColorSpacePredicate = string.Format(
        System.Globalization.CultureInfo.InvariantCulture,
        "has color spaces nested more than {0} levels deep",
        PdfColorSpaceGuard.MaxColorSpaceNesting);

    /// <summary>The reason, as a predicate after "the page", for a page refused because its color spaces are too many to check.</summary>
    /// <remarks>
    ///     Fixed DocDown wording for <see cref="ColorSpaceFinding.TooComplex"/>: the check would visit more than
    ///     <see cref="PdfColorSpaceGuard.MaxNodesVisited"/> nodes, so it fails closed.
    /// </remarks>
    internal const string ComplexColorSpacePredicate = "has more color-space resources than DocDown checks safely";

    /// <summary>
    ///     Rasterizes one page of a PDF to PNG bytes at a given DPI.
    /// </summary>
    /// <param name="pdf">The full bytes of the source PDF.</param>
    /// <param name="pageIndexZeroBased">The zero-based index of the page to render.</param>
    /// <param name="dpi">The dots-per-inch to render at; higher values trade file size for fidelity.</param>
    /// <returns>
    ///     The PNG-encoded bytes of the rendered page and the DPI it was rendered at: <paramref name="dpi"/>,
    ///     or lower when the page would otherwise be wider or taller than CanvasNet's image size limit.
    /// </returns>
    /// <exception cref="UnrenderablePageException">
    ///     Thrown when a color space the page's content can resolve refers to itself or nests more than
    ///     <see cref="PdfColorSpaceGuard.MaxColorSpaceNesting"/> steps deep, or when checking that would visit
    ///     more than <see cref="PdfColorSpaceGuard.MaxNodesVisited"/> nodes (checked with
    ///     <see cref="PdfColorSpaceGuard"/> before the page reaches CanvasNet.Pdf, as DocDown's own defense in
    ///     depth against a walk that could exhaust the stack), or when the page is too large to fit the image
    ///     size limit at any DPI. (The zero-size refusal of
    ///     <see cref="PageRenderingPipeline.FitDpi"/> is a defensive backstop only: CanvasNet.Pdf sizes a page
    ///     whose media box is missing, invalid, or empty as US Letter, and a page whose crop box is empty or
    ///     does not overlap its media box by its media box, so a PDF page always reports an area.)
    /// </exception>
    /// <remarks>
    ///     <para>
    ///         Opens the bytes with PdfKit, wraps that document for CanvasNet.Pdf, reads the page's displayed
    ///         size through <c>PdfDocument.GetPageInfo</c> and lowers the DPI for this page alone when needed
    ///         so neither side exceeds <c>Surface.MaxDimension</c> (see <see cref="PageRenderingPipeline.FitDpi"/>),
    ///         then renders the requested
    ///         page through <c>PdfDocument.Render(int, float)</c> (which reads the page's
    ///         rotation-adjusted crop-box size in points, scales by <paramref name="dpi"/> / 72, and
    ///         rounds to the nearest pixel — exactly the DPI semantics this method has always
    ///         documented), and encodes the resulting <c>Surface</c> to PNG through
    ///         <c>PngCodec.Save</c>. Any parsing or rasterization fault surfaces here as a thrown
    ///         exception; the caller isolates it per page and converts it into a plain note naming the
    ///         page and the reason (see <see cref="DescribeFailure"/>), so a single
    ///         unrenderable page never aborts a whole extraction and never reaches the library's caller
    ///         as an exception.
    ///     </para>
    ///     <para>
    ///         CanvasNet.Pdf's <c>Render(int, float)</c> also fits a page over its surface limit by itself;
    ///         the DPI is still fitted here first so the page is rendered at a whole DPI that the caller
    ///         compares with the requested one to count pages rendered at reduced resolution, with
    ///         CanvasNet.Pdf's own fit left as a backstop.
    ///     </para>
    /// </remarks>
    public static RenderedPage Render(byte[] pdf, int pageIndexZeroBased, int dpi)
    {
        ArgumentNullException.ThrowIfNull(pdf);

        using var kit = KitPdfDocument.Open(pdf);

        // A page whose color spaces refer to themselves, nest too deeply, or are too many to check is never handed to the rasterizer
        switch (PdfColorSpaceGuard.Inspect(kit.Pages[pageIndexZeroBased], kit))
        {
            case ColorSpaceFinding.Cycle:
                throw new UnrenderablePageException(CyclicColorSpacePredicate);
            case ColorSpaceFinding.TooDeep:
                throw new UnrenderablePageException(DeepColorSpacePredicate);
            case ColorSpaceFinding.TooComplex:
                throw new UnrenderablePageException(ComplexColorSpacePredicate);
        }

        using var document = CanvasPdfDocument.Open(kit);

        // Lower the DPI for this page alone if its image would exceed the surface limit
        var info = document.GetPageInfo(pageIndexZeroBased);
        var fitted = PageRenderingPipeline.FitDpi(
            info.Width / PointsPerInch, info.Height / PointsPerInch, dpi, Surface.MaxDimension);

        using var surface = document.Render(pageIndexZeroBased, (float)fitted);
        using var buffer = new MemoryStream();
        PngCodec.Save(surface, buffer);
        return new RenderedPage(buffer.ToArray(), fitted);
    }

    /// <summary>
    ///     Describes a rasterization fault by a fixed reason for the PDF renderer's own exception types.
    /// </summary>
    /// <param name="exception">The fault <see cref="Render"/> threw. Must not be null.</param>
    /// <returns>
    ///     <c>{phrase} ({ExceptionTypeName})</c> for a PdfKit unsupported-feature or format fault, or
    ///     CanvasNet.Pdf's render-limit or image-size fault, anywhere in the exception chain; otherwise
    ///     <see langword="null"/>, which selects the pipeline's shared reasons and then its generic one.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="exception"/> is null.</exception>
    /// <remarks>
    ///     Lives here because this unit is the package's only PdfKit and CanvasNet.Pdf seam, so it alone
    ///     knows their exception types. Each phrase is fixed DocDown wording chosen by the exception's
    ///     type (see <see cref="PageRenderingPipeline.DescribeByType"/>); no message is ever used, because
    ///     PDF messages name resources, fonts, and filters the document chose. CanvasNet.Pdf's
    ///     render-limit exception is public and is matched by its type; CanvasNet.Pdf converts it to an
    ///     <see cref="InvalidDataException"/> at its public boundary and keeps it as the inner exception,
    ///     which the chain walk reaches. CanvasNet.Pdf's image-size exception type is not public, so it is
    ///     recognized by its type name, which is fixed by CanvasNet's code. CanvasNet's shared image
    ///     exceptions are described by the pipeline. Pure and thread-safe.
    /// </remarks>
    public static string? DescribeFailure(Exception exception) =>
        PageRenderingPipeline.DescribeByType(exception, static candidate => candidate switch
        {
            DemaConsulting.PdfKit.PdfUnsupportedFeatureException => "the renderer does not support an element on the page",
            DemaConsulting.PdfKit.PdfFormatException => "the renderer could not read the page's data",
            DemaConsulting.CanvasNet.Pdf.PdfRenderLimitException => "the page exceeds the renderer's resource budget",
            _ => candidate.GetType().Name switch
            {
                "PdfImageTooLargeException" => "an image on the page exceeds the renderer's size limit",
                _ => null
            }
        });

    /// <summary>
    ///     Reads the number of pages in a PDF.
    /// </summary>
    /// <param name="pdf">The full bytes of the source PDF.</param>
    /// <returns>The page count of the document the renderer opens.</returns>
    /// <remarks>
    ///     Kept here rather than in the caller so this type stays the package's single rasterization
    ///     seam: the count is read by the same parser, PdfKit, that <see cref="Render"/> opens the
    ///     document with, though each call opens and parses the document on its own.
    ///     The count is read from PdfKit rather than from CanvasNet.Pdf because CanvasNet.Pdf
    ///     refuses a document with no page (its stable <c>pdf-no-pages</c> error code), whereas a
    ///     valid zero-page document is an ordinary input whose honest page count is zero. Any
    ///     parsing fault surfaces here as a thrown exception; the caller isolates it and reports a
    ///     note rather than failing the extraction.
    /// </remarks>
    public static int GetPageCount(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);

        using var document = KitPdfDocument.Open(pdf);
        return document.PageCount;
    }
}
