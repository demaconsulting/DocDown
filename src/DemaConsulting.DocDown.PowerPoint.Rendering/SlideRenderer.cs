using DemaConsulting.CanvasNet.Canvas;
using DemaConsulting.CanvasNet.Charts.OpenXml;
using DemaConsulting.CanvasNet.Codecs;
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
///         CanvasNet's process-wide face cache, which holds the parsed bundled fonts that the
///         DemaConsulting.Fonts packages supply — is confirmed safe for concurrent use by design: it is
///         a bounded, thread-safe, least-recently-used cache whose entries each parse their font once
///         through a <see cref="System.Lazy{T}"/> in
///         <see cref="System.Threading.LazyThreadSafetyMode.ExecutionAndPublication"/> mode
///         (concurrent callers block on the single parse and share its published result), and a lock
///         guards only the dictionary and the recency list.
///     </para>
/// </remarks>
internal static class SlideRenderer
{
    /// <summary>The number of English Metric Units in one inch.</summary>
    /// <remarks>CanvasNet.Pptx reports the slide size in EMUs, and a DPI is per inch.</remarks>
    private const double EmuPerInch = 914400.0;

    /// <summary>The feature code of CanvasNet.Pptx's report that a picture was drawn from its raster fallback.</summary>
    /// <remarks>
    ///     CanvasNet.Pptx delivers this report through the same callback as a skipped element, but the
    ///     picture is still drawn (from the image the file carries beside its SVG), so nothing was left out
    ///     and it is not an omission.
    /// </remarks>
    private const string SvgPictureFallbackFeature = "pptx-svg-picture-fallback";

    /// <summary>
    ///     Rasterizes one slide of a PowerPoint presentation to PNG bytes at a given DPI.
    /// </summary>
    /// <param name="pptx">The full bytes of the source PowerPoint presentation.</param>
    /// <param name="slideIndexZeroBased">The zero-based index of the slide to render.</param>
    /// <param name="dpi">The dots-per-inch to render at; higher values trade file size for fidelity.</param>
    /// <returns>
    ///     The PNG-encoded bytes of the rendered slide, the DPI it was rendered at (<paramref name="dpi"/>,
    ///     or lower when the slide would otherwise be wider or taller than CanvasNet's image size limit),
    ///     and one fixed reason per element of the slide the rasterizer left out (empty when every element
    ///     was drawn).
    /// </returns>
    /// <exception cref="UnrenderablePageException">
    ///     Thrown when the slide size has zero width or height, or is too large to fit the image size limit at any DPI.
    /// </exception>
    /// <remarks>
    ///     <para>
    ///         Opens a fresh <see cref="PptxDocument"/> over the supplied bytes, reads the presentation's
    ///         slide size and lowers the DPI for this slide when needed so neither side exceeds
    ///         <c>Surface.MaxDimension</c> (see <see cref="PageRenderingPipeline.FitDpi"/>), then renders the
    ///         requested slide through <c>PptxDocument.Render(int, float, PptxRenderOptions?)</c> (which reads
    ///         the slide's size in EMUs, scales by <paramref name="dpi"/> / 96, and rounds to the nearest
    ///         pixel, preserving the slide's aspect ratio), and encodes the resulting <c>Surface</c> to PNG
    ///         through <c>PngCodec.Save</c>.
    ///     </para>
    ///     <para>
    ///         CanvasNet.Pptx leaves out a single element it cannot draw (an unsupported feature or
    ///         malformed data) and still renders the rest of the slide, reporting each one through
    ///         <c>PptxRenderOptions.OnElementSkipped</c>. Each report becomes one fixed reason chosen by its
    ///         exception's type (see <see cref="DescribeOmission"/>), so the caller can say a slide image is
    ///         incomplete without quoting anything the document chose. The picture-fallback report is not an
    ///         omission and is ignored.
    ///     </para>
    ///     <para>
    ///         A fault that costs the whole slide (a slide-level parsing fault, an exhausted resource
    ///         budget) surfaces here as a thrown exception; the caller isolates it per slide and converts it
    ///         into a plain note naming the slide and the reason (see <see cref="DescribeFailure"/>), so a
    ///         single unrenderable slide never aborts a whole extraction and never reaches the library's
    ///         caller as an exception. Each call owns its own omission list, so concurrent calls are safe.
    ///     </para>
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

        // Collect one fixed reason per element the rasterizer leaves out; a picture drawn from its
        // raster fallback is still drawn, so its report is not an omission
        var omissions = new List<string>();
        var options = new PptxRenderOptions
        {
            OnElementSkipped = skipped =>
            {
                if (!string.Equals(skipped.Feature, SvgPictureFallbackFeature, StringComparison.Ordinal))
                {
                    omissions.Add(DescribeOmission(skipped.Exception));
                }
            }
        };

        using var surface = document.Render(slideIndexZeroBased, (float)fitted, options);
        using var buffer = new MemoryStream();
        PngCodec.Save(surface, buffer);
        return new RenderedPage(buffer.ToArray(), fitted, omissions);
    }

    /// <summary>
    ///     Describes an element the rasterizer left out of a slide by a fixed reason for its exception's type.
    /// </summary>
    /// <param name="exception">The exception CanvasNet.Pptx reported for the element. Must not be null.</param>
    /// <returns>
    ///     <c>{phrase} ({ExceptionTypeName})</c>: an unsupported element, chart, or image is described as
    ///     such (for example <c>the renderer does not support an element on the slide
    ///     (PptxUnsupportedFeatureException)</c>); malformed data as <c>the renderer could not read an
    ///     element's data</c>; any other type as <c>the renderer could not draw an element</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="exception"/> is null.</exception>
    /// <remarks>
    ///     Lives here for the same reason as <see cref="DescribeFailure"/>: this unit alone knows
    ///     CanvasNet.Pptx's exception types. The reason is fixed DocDown wording and the type's name; the
    ///     element's name, its feature code, and the exception's message are never used, because each can
    ///     repeat a value the document chose (see <see cref="PageRenderingPipeline.DescribeByType"/>).
    ///     Never returns null, so every omission is counted. Pure and thread-safe.
    /// </remarks>
    internal static string DescribeOmission(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return PageRenderingPipeline.DescribeByType(exception, static candidate => candidate switch
            {
                PptxUnsupportedFeatureException => "the renderer does not support an element on the slide",
                ChartUnsupportedFeatureException => "the renderer does not support a chart on the slide",
                UnsupportedImageFeatureException => "the renderer does not support an image on the slide",
                InvalidDataException or FormatException or EndOfStreamException or System.Xml.XmlException =>
                    "the renderer could not read an element's data",
                _ => null
            })
            ?? $"the renderer could not draw an element ({exception.GetType().Name})";
    }

    /// <summary>
    ///     Describes a rasterization fault that cost the whole slide by a fixed reason for the slide
    ///     renderer's own exception types.
    /// </summary>
    /// <param name="exception">The fault <see cref="Render"/> threw. Must not be null.</param>
    /// <returns>
    ///     <c>{phrase} ({ExceptionTypeName})</c> for an unsupported slide feature
    ///     (<c>PptxUnsupportedFeatureException</c>), such as <c>the renderer does not support an element
    ///     on the slide (PptxUnsupportedFeatureException)</c>, or an unsupported chart
    ///     (<c>ChartUnsupportedFeatureException</c>) anywhere in the exception chain; otherwise
    ///     <see langword="null"/>, which selects the pipeline's shared reasons and then its generic one.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="exception"/> is null.</exception>
    /// <remarks>
    ///     Lives here because this unit is the package's only CanvasNet.Pptx seam, so it alone knows its
    ///     exception types. Each phrase is fixed DocDown wording chosen by the exception's type (see
    ///     <see cref="PageRenderingPipeline.DescribeByType"/>); neither the message nor the feature token
    ///     is used, because CanvasNet.Pptx's messages quote document values such as a preset name, and a
    ///     token may embed one too. CanvasNet's shared image exceptions are described by the pipeline.
    ///     Pure and thread-safe.
    /// </remarks>
    public static string? DescribeFailure(Exception exception) =>
        PageRenderingPipeline.DescribeByType(exception, static candidate => candidate switch
        {
            PptxUnsupportedFeatureException => "the renderer does not support an element on the slide",
            ChartUnsupportedFeatureException => "the renderer does not support a chart on the slide",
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
