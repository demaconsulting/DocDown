using DemaConsulting.CanvasNet.Canvas;
using DemaConsulting.CanvasNet.Codecs;
using DemaConsulting.CanvasNet.ImageSources;
using DemaConsulting.CanvasNet.Vsdx;
using DemaConsulting.DocDown.Rendering.Shared;

namespace DemaConsulting.DocDown.Visio.Rendering;

/// <summary>
///     The single rasterization seam of this package: it rasterizes one Visio page to a PNG
///     through DemaConsulting.CanvasNet.Vsdx, a fully-managed Visio rasterizer.
/// </summary>
/// <remarks>
///     <para>
///         Every CanvasNet.Vsdx/CanvasNet call lives here so the rest of the package — and the rest
///         of DocDown — stays decoupled from the exact rasterization API and can be reasoned about
///         without it in view. DocDown's public surface names no CanvasNet type (see
///         <c>PublicApi_AllPublicMembers_ExposeNoCanvasNetTypes</c> in the test suite).
///     </para>
///     <para>
///         <strong>No process-wide lock guards these calls.</strong> CanvasNet.Vsdx is a
///         fully-managed library with no shared mutable per-call state: each call opens and
///         disposes its own <see cref="VsdxDocument"/> instance. This mirrors
///         <c>DemaConsulting.DocDown.PowerPoint.Rendering</c>'s own <c>SlideRenderer</c> and
///         <c>DemaConsulting.DocDown.Pdf.Rendering</c>'s own <c>PageRenderer</c>, and the repo's
///         established pattern for a fully-managed backend more generally (see
///         <c>DemaConsulting.DocDown.Pdf</c>'s <c>PdfDocumentExtractor.ProbeAvailability</c>, which
///         is likewise unconditional and lock-free).
///     </para>
/// </remarks>
internal static class PageRenderer
{
    /// <summary>The number of English Metric Units in one inch.</summary>
    /// <remarks>CanvasNet.Vsdx reports page sizes in EMUs, and a DPI is per inch.</remarks>
    private const double EmuPerInch = 914400.0;

    /// <summary>
    ///     Rasterizes one page of a Visio drawing to PNG bytes at a given DPI.
    /// </summary>
    /// <param name="vsdx">The full bytes of the source Visio drawing.</param>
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
    ///     Opens a fresh <see cref="VsdxDocument"/> over the supplied bytes, reads the page's declared
    ///     size through <c>VsdxDocument.GetPageSize</c> and lowers the DPI for this page when needed so
    ///     neither side exceeds <c>Surface.MaxDimension</c> (see <see cref="PageRenderingPipeline.FitDpi"/>),
    ///     then renders the requested
    ///     page through <c>VsdxDocument.Render(int, int, VsdxRenderOptions?)</c> (which reads the
    ///     page's size in EMUs, scales by <paramref name="dpi"/> / 96, and rounds to the nearest
    ///     pixel, preserving the page's aspect ratio), and encodes the resulting <c>Surface</c> to
    ///     PNG through <c>PngCodec.Save</c>. The DPI overload deliberately accepts <paramref name="dpi"/>
    ///     as an <see cref="int"/>, not a <see cref="float"/>, unlike
    ///     <c>DemaConsulting.CanvasNet.Pptx.PptxDocument</c>'s own float-DPI overload — this is a
    ///     documented API deviation in CanvasNet.Vsdx, passed through unchanged here rather than cast.
    ///     Any parsing or rasterization fault surfaces here as a thrown exception; the caller
    ///     isolates it per page and converts it into a plain note naming the page and the reason
    ///     (see <see cref="DescribeFailure"/>), so a single unrenderable page
    ///     never aborts a whole extraction and never reaches the library's caller as an exception.
    /// </remarks>
    public static RenderedPage Render(byte[] vsdx, int pageIndexZeroBased, int dpi)
    {
        ArgumentNullException.ThrowIfNull(vsdx);

        using var source = new MemoryStream(vsdx, writable: false);
        using var document = VsdxDocument.Open(source);

        // Lower the DPI for this page alone if its image would exceed the surface limit
        var size = document.GetPageSize(pageIndexZeroBased);
        var fitted = PageRenderingPipeline.FitDpi(
            size.WidthEmu / EmuPerInch, size.HeightEmu / EmuPerInch, dpi, Surface.MaxDimension);

        using var surface = document.Render(pageIndexZeroBased, fitted);
        using var buffer = new MemoryStream();
        PngCodec.Save(surface, buffer);
        return new RenderedPage(buffer.ToArray(), fitted);
    }

    /// <summary>
    ///     Describes a rasterization fault by the stable token CanvasNet attaches to it, when it has one.
    /// </summary>
    /// <param name="exception">The fault <see cref="Render"/> threw. Must not be null.</param>
    /// <returns>
    ///     <c>{ExceptionTypeName}: {token}</c> for an unsupported drawing feature
    ///     (<c>VsdxUnsupportedFeatureException.Feature</c>), an unsupported image feature
    ///     (<c>UnsupportedImageFeatureException.Feature</c>), or a refused image source
    ///     (<c>ImageSourceRefusedException.Code</c>) anywhere in the exception chain; otherwise
    ///     <see langword="null"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="exception"/> is null.</exception>
    /// <remarks>
    ///     Lives here because this unit is the package's only CanvasNet seam, so it alone knows which
    ///     CanvasNet exception types carry a stable, machine-matchable token. A token names the cause
    ///     exactly and never carries document text. For every other fault this returns
    ///     <see langword="null"/> and the pipeline falls back to the exception type and a sanitized
    ///     message. Pure and thread-safe.
    /// </remarks>
    public static string? DescribeFailure(Exception exception) =>
        PageRenderingPipeline.DescribeStableToken(exception, static candidate => candidate switch
        {
            VsdxUnsupportedFeatureException drawing => drawing.Feature,
            UnsupportedImageFeatureException image => image.Feature,
            ImageSourceRefusedException refused => refused.Code,
            _ => null
        });

    /// <summary>
    ///     Reads the number of pages in a Visio drawing.
    /// </summary>
    /// <param name="vsdx">The full bytes of the source Visio drawing.</param>
    /// <returns>The page count reported by the rasterizer.</returns>
    /// <remarks>
    ///     Kept here rather than in the caller so this type stays the package's single
    ///     rasterization seam: the count comes from the same component that will rasterize the
    ///     pages. Any parsing fault surfaces here as a thrown exception; the caller isolates it and
    ///     reports a note rather than failing the extraction.
    /// </remarks>
    public static int GetPageCount(byte[] vsdx)
    {
        ArgumentNullException.ThrowIfNull(vsdx);

        using var source = new MemoryStream(vsdx, writable: false);
        using var document = VsdxDocument.Open(source);
        return document.PageCount;
    }
}
