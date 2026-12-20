using DemaConsulting.CanvasNet.Canvas;
using DemaConsulting.CanvasNet.Charts.OpenXml;
using DemaConsulting.CanvasNet.Codecs;
using DemaConsulting.CanvasNet.ImageSources;
using DemaConsulting.CanvasNet.Pptx;
using DemaConsulting.DocDown.Rendering.Shared;

namespace DemaConsulting.DocDown.PowerPoint.Rendering;

/// <summary>
///     The single rasterization seam of this package: it rasterizes one PowerPoint slide to a PNG
///     through DemaConsulting.CanvasNet.Pptx, a fully-managed PowerPoint rasterizer.
/// </summary>
/// <remarks>
///     <para>
///         Every CanvasNet.Pptx/CanvasNet call lives here so the rest of the package — and the rest
///         of DocDown — stays decoupled from the exact rasterization API and can be reasoned about
///         without it in view. DocDown's public surface names no CanvasNet type (see
///         <c>PublicApi_AllPublicMembers_ExposeNoCanvasNetTypes</c> in the test suite).
///     </para>
///     <para>
///         <strong>No process-wide lock guards these calls.</strong> CanvasNet.Pptx is a
///         fully-managed library with no shared mutable per-call state: each call opens and
///         disposes its own <see cref="PptxDocument"/> instance. This mirrors
///         <c>DemaConsulting.DocDown.Pdf.Rendering</c>'s own <c>PageRenderer</c>, and the repo's established
///         pattern for a fully-managed backend more generally (see <c>DemaConsulting.DocDown.Pdf</c>'s
///         <c>PdfDocumentExtractor.ProbeAvailability</c>, which is likewise unconditional and
///         lock-free). The one shared mutable state in the dependency graph —
///         <c>SystemFontCatalog</c>'s lazily-built system-font directory scan and its
///         bundled-fallback font cache — is confirmed safe for concurrent use by design: the
///         directory scan is a <see cref="System.Lazy{T}"/> in
///         <see cref="System.Threading.LazyThreadSafetyMode.ExecutionAndPublication"/> mode
///         (concurrent callers block on the single build and share its published result), and the
///         bundled-fallback cache is a dictionary guarded by a dedicated lock around both lookup and
///         population.
///     </para>
/// </remarks>
internal static class SlideRenderer
{
    /// <summary>The number of English Metric Units in one inch.</summary>
    /// <remarks>CanvasNet.Pptx reports the slide size in EMUs, and a DPI is per inch.</remarks>
    private const double EmuPerInch = 914400.0;

    /// <summary>
    ///     Rasterizes one slide of a PowerPoint presentation to PNG bytes at a given DPI.
    /// </summary>
    /// <param name="pptx">The full bytes of the source PowerPoint presentation.</param>
    /// <param name="slideIndexZeroBased">The zero-based index of the slide to render.</param>
    /// <param name="dpi">The dots-per-inch to render at; higher values trade file size for fidelity.</param>
    /// <returns>
    ///     The PNG-encoded bytes of the rendered slide and the DPI it was rendered at: <paramref name="dpi"/>,
    ///     or lower when the slide would otherwise be wider or taller than CanvasNet's image size limit.
    /// </returns>
    /// <exception cref="UnrenderablePageException">
    ///     Thrown when the slide size has zero width or height, or is too large to fit the image size limit at any DPI.
    /// </exception>
    /// <remarks>
    ///     Opens a fresh <see cref="PptxDocument"/> over the supplied bytes, reads the presentation's
    ///     slide size and lowers the DPI for this slide when needed so neither side exceeds
    ///     <c>Surface.MaxDimension</c> (see <see cref="PageRenderingPipeline.FitDpi"/>), then renders the requested
    ///     slide through <c>PptxDocument.Render(int, float, PptxRenderOptions?)</c> (which reads the
    ///     slide's size in EMUs, scales by <paramref name="dpi"/> / 96, and rounds to the nearest
    ///     pixel, preserving the slide's aspect ratio), and encodes the resulting <c>Surface</c> to
    ///     PNG through <c>PngCodec.Save</c>. Any parsing or rasterization fault surfaces here as a
    ///     thrown exception; the caller isolates it per slide and converts it into a plain note
    ///     naming the slide and the reason (see <see cref="DescribeFailure"/>), so
    ///     a single unrenderable slide never aborts a whole extraction and never reaches the
    ///     library's caller as an exception.
    /// </remarks>
    public static RenderedPage Render(byte[] pptx, int slideIndexZeroBased, int dpi)
    {
        ArgumentNullException.ThrowIfNull(pptx);

        using var source = new MemoryStream(pptx, writable: false);
        using var document = PptxDocument.Open(source);

        // Lower the DPI for this slide if its image would exceed the surface limit
        var size = document.SlideSize;
        var fitted = PageRenderingPipeline.FitDpi(
            size.WidthEmu / EmuPerInch, size.HeightEmu / EmuPerInch, dpi, Surface.MaxDimension);

        using var surface = document.Render(slideIndexZeroBased, (float)fitted);
        using var buffer = new MemoryStream();
        PngCodec.Save(surface, buffer);
        return new RenderedPage(buffer.ToArray(), fitted);
    }

    /// <summary>
    ///     Describes a rasterization fault by the stable token CanvasNet attaches to it, when it has one.
    /// </summary>
    /// <param name="exception">The fault <see cref="Render"/> threw. Must not be null.</param>
    /// <returns>
    ///     <c>{ExceptionTypeName}: {token}</c> for an unsupported slide feature
    ///     (<c>PptxUnsupportedFeatureException.Feature</c>, for example <c>pptx-preset-geometry</c>),
    ///     an unsupported chart (<c>ChartUnsupportedFeatureException.Feature</c>), an unsupported image
    ///     feature (<c>UnsupportedImageFeatureException.Feature</c>), or a refused image source
    ///     (<c>ImageSourceRefusedException.Code</c>) anywhere in the exception chain; otherwise
    ///     <see langword="null"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="exception"/> is null.</exception>
    /// <remarks>
    ///     Lives here because this unit is the package's only CanvasNet seam, so it alone knows which
    ///     CanvasNet exception types carry a stable, machine-matchable token. A token names the cause
    ///     exactly and never carries document text, whereas CanvasNet.Pptx's messages quote document
    ///     values such as a preset name. For every other fault this returns <see langword="null"/> and
    ///     the pipeline falls back to the exception type and a sanitized message. Pure and thread-safe.
    /// </remarks>
    public static string? DescribeFailure(Exception exception) =>
        PageRenderingPipeline.DescribeStableToken(exception, static candidate => candidate switch
        {
            PptxUnsupportedFeatureException slide => slide.Feature,
            ChartUnsupportedFeatureException chart => chart.Feature,
            UnsupportedImageFeatureException image => image.Feature,
            ImageSourceRefusedException refused => refused.Code,
            _ => null
        });

    /// <summary>
    ///     Reads the number of slides in a PowerPoint presentation.
    /// </summary>
    /// <param name="pptx">The full bytes of the source PowerPoint presentation.</param>
    /// <returns>The slide count reported by the rasterizer.</returns>
    /// <remarks>
    ///     Kept here rather than in the caller so this type stays the package's single
    ///     rasterization seam: the count comes from the same component that will rasterize the
    ///     slides. Any parsing fault surfaces here as a thrown exception; the caller isolates it and
    ///     reports a note rather than failing the extraction.
    /// </remarks>
    public static int GetSlideCount(byte[] pptx)
    {
        ArgumentNullException.ThrowIfNull(pptx);

        using var source = new MemoryStream(pptx, writable: false);
        using var document = PptxDocument.Open(source);
        return document.SlideCount;
    }
}
