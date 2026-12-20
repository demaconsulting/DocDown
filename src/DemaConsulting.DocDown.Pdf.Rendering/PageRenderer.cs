using DemaConsulting.CanvasNet.Canvas;
using DemaConsulting.CanvasNet.Codecs;
using DemaConsulting.CanvasNet.ImageSources;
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
///         <c>SystemFontCatalog</c>'s lazily-built system-font directory scan and its bundled-fallback
///         font cache — is confirmed safe for concurrent use by design: the directory scan is a
///         <see cref="System.Lazy{T}"/> in <see cref="System.Threading.LazyThreadSafetyMode.ExecutionAndPublication"/>
///         mode (concurrent callers block on the single build and share its published result), and
///         the bundled-fallback cache is a dictionary guarded by a dedicated lock around both lookup
///         and population. The concurrent-render test in this package's test suite is the regression
///         guard for this behavior.
///     </para>
/// </remarks>
internal static class PageRenderer
{
    /// <summary>The number of PDF points in one inch.</summary>
    /// <remarks>CanvasNet.Pdf reports page sizes in points, and a DPI is per inch.</remarks>
    private const double PointsPerInch = 72.0;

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
    ///     Thrown when the page has zero width or height, or is too large to fit the image size limit at any DPI.
    /// </exception>
    /// <remarks>
    ///     Opens the bytes with PdfKit, wraps that document for CanvasNet.Pdf, reads the page's displayed
    ///     size through <c>PdfDocument.GetPageInfo</c> and lowers the DPI for this page alone when needed
    ///     so neither side exceeds <c>Surface.MaxDimension</c> (see <see cref="PageRenderingPipeline.FitDpi"/>),
    ///     then renders the requested
    ///     page through <c>PdfDocument.Render(int, float)</c> (which reads the page's
    ///     rotation-adjusted crop-box size in points, scales by <paramref name="dpi"/> / 72, and
    ///     rounds to the nearest pixel — exactly the DPI semantics this method has always
    ///     documented), and encodes the resulting <c>Surface</c> to PNG through
    ///     <c>PngCodec.Save</c>. Any parsing or rasterization fault surfaces here as a thrown
    ///     exception; the caller isolates it per page and converts it into a plain note naming the
    ///     page and the reason (see <see cref="DescribeFailure"/>), so a single
    ///     unrenderable page never aborts a whole extraction and never reaches the library's caller
    ///     as an exception.
    /// </remarks>
    public static RenderedPage Render(byte[] pdf, int pageIndexZeroBased, int dpi)
    {
        ArgumentNullException.ThrowIfNull(pdf);

        using var kit = KitPdfDocument.Open(pdf);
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
    ///     Describes a rasterization fault by the stable token CanvasNet attaches to it, when it has one.
    /// </summary>
    /// <param name="exception">The fault <see cref="Render"/> threw. Must not be null.</param>
    /// <returns>
    ///     <c>{ExceptionTypeName}: {token}</c> for an unsupported image feature
    ///     (<c>UnsupportedImageFeatureException.Feature</c>) or a refused image source
    ///     (<c>ImageSourceRefusedException.Code</c>) anywhere in the exception chain; otherwise
    ///     <see langword="null"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="exception"/> is null.</exception>
    /// <remarks>
    ///     Lives here because this unit is the package's only CanvasNet seam, so it alone knows which
    ///     CanvasNet exception types carry a stable, machine-matchable token. A token names the cause
    ///     exactly and never carries document text, so it is preferred to the message. CanvasNet.Pdf's
    ///     own render-limit and image-size exceptions carry no token (the limit exception type is not
    ///     public), so for them, and for every other fault, this returns <see langword="null"/> and
    ///     the pipeline falls back to the exception type and a sanitized message. Pure and thread-safe.
    /// </remarks>
    public static string? DescribeFailure(Exception exception) =>
        PageRenderingPipeline.DescribeStableToken(exception, static candidate => candidate switch
        {
            UnsupportedImageFeatureException unsupported => unsupported.Feature,
            ImageSourceRefusedException refused => refused.Code,
            _ => null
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
