using DemaConsulting.CanvasNet.Pptx;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DemaConsulting.DocDown.PowerPoint.Rendering.Tests.TestData;
using DemaConsulting.DocDown.Rendering.Shared;

namespace DemaConsulting.DocDown.PowerPoint.Rendering.Tests;

/// <summary>
///     Unit tests for <see cref="SlideRenderer"/>, the package's rasterization seam: that it
///     rasterizes a slide to a valid PNG, that the slide count matches the source presentation,
///     and that concurrent renders all succeed with no process-wide lock.
/// </summary>
/// <remarks>
///     These tests exercise the real rasterization and PNG encode through CanvasNet.Pptx and
///     CanvasNet, the drawing of vector pictures through CanvasNet.Svg, and the drawing of charts
///     through CanvasNet.Charts, so they are the transitive verification evidence for those OTS
///     items. The graphics tests read the rendered pixels, so they prove what the slide shows rather
///     than merely that a PNG was written. Rendering is always
///     available in every environment, since CanvasNet.Pptx is a fully-managed library with no
///     native stack that could be absent.
/// </remarks>
public class SlideRendererTests
{
    /// <summary>The width, in EMUs, of the banner slide size: 20 inches.</summary>
    private const int BannerWidthEmu = 20 * 914400;

    /// <summary>The height, in EMUs, of the banner slide size: 1 inch.</summary>
    private const int BannerHeightEmu = 914400;

    /// <summary>
    ///     Proves a slide whose group shapes nest thousands of levels deep is refused with an exception
    ///     for that slide alone, rather than exhausting the stack, and the deck's other slides still render.
    /// </summary>
    /// <remarks>
    ///     The nesting sits directly in the shape tree, where CanvasNet.Pptx walks it, so this is the
    ///     evidence that the rasterizer bounds its own recursion over group shapes (the OTS requirement
    ///     <c>DocDown-OTS-CanvasNetPptx-NestedGroupsRefused</c>). A rasterizer without that bound would
    ///     end the test process with a stack overflow rather than fail this test.
    /// </remarks>
    [Fact]
    public void SlideRenderer_Render_DeeplyNestedGroupShapes_ThrowsForThatSlideOnly()
    {
        // Arrange: the probe with a third slide whose group shapes nest 5,000 levels deep
        var pptx = PptxRenderingFixtures.ProbeWithDeeplyNestedGroupSlide(5_000);

        // Act: rasterize the deep slide, then an ordinary slide of the same deck
        var exception = Assert.ThrowsAny<Exception>(() => SlideRenderer.Render(pptx, 2, 96));
        var png = SlideRenderer.Render(pptx, 0, 96).Png;

        // Assert: the deep slide was refused with a catchable exception, and the ordinary slide still rendered
        Assert.IsType<InvalidDataException>(exception);
        Assert.Contains("nested beyond", exception.Message, StringComparison.Ordinal);
        Assert.True(Png.HasSignature(png), "the ordinary slide did not render to a PNG");
    }

    /// <summary>
    ///     Proves a single slide rasterizes to a valid PNG of plausible dimensions.
    /// </summary>
    [Fact]
    public void SlideRenderer_Render_SingleSlide_ReturnsValidPng()
    {
        // Arrange: the embedded two-slide probe presentation
        var pptx = PptxRenderingFixtures.Probe();

        // Act: rasterize slide 0 at 96 DPI
        var png = SlideRenderer.Render(pptx, 0, 96).Png;

        // Assert: the bytes are a valid PNG with positive dimensions
        Assert.True(Png.HasSignature(png), "the rendered bytes do not carry the PNG signature");
        var (width, height) = Png.ReadDimensions(png);
        Assert.True(width > 0 && height > 0, $"implausible dimensions {width}x{height}");
    }

    /// <summary>
    ///     Proves a higher DPI produces a larger rendered slide.
    /// </summary>
    [Fact]
    public void SlideRenderer_Render_HigherDpi_ProducesLargerImage()
    {
        // Arrange: the embedded probe presentation rendered at two DPIs
        var pptx = PptxRenderingFixtures.Probe();

        // Act
        var low = Png.ReadDimensions(SlideRenderer.Render(pptx, 0, 96).Png);
        var high = Png.ReadDimensions(SlideRenderer.Render(pptx, 0, 192).Png);

        // Assert: doubling the DPI doubles the pixel dimensions
        Assert.True(high.Width > low.Width, "doubling the DPI should widen the rendered slide");
        Assert.True(high.Height > low.Height, "doubling the DPI should heighten the rendered slide");
    }

    /// <summary>
    ///     Proves concurrent renders all succeed with no process-wide lock.
    /// </summary>
    /// <remarks>
    ///     CanvasNet.Pptx is a fully-managed library with no shared mutable per-call state: each
    ///     call opens and disposes its own document instance. Driving several renders in parallel
    ///     and asserting each returns a valid PNG is the observable evidence that independent calls
    ///     do not interfere with one another.
    /// </remarks>
    [Fact]
    public void SlideRenderer_Render_ConcurrentCalls_AllProduceValidPng()
    {
        // Arrange: one presentation rendered from several threads at once
        var pptx = PptxRenderingFixtures.Probe();

        // Act: render in parallel
        var results = new byte[8][];
        Parallel.For(0, results.Length, index => results[index] = SlideRenderer.Render(pptx, 0, 96).Png);

        // Assert: every parallel render produced a valid PNG
        Assert.All(results, png => Assert.True(Png.HasSignature(png)));
    }

    /// <summary>
    ///     Proves the renderer rejects a null presentation.
    /// </summary>
    [Fact]
    public void SlideRenderer_Render_NullPptx_Throws()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => SlideRenderer.Render(null!, 0, 96));
    }

    /// <summary>
    ///     Proves the slide-count reader rejects a null presentation.
    /// </summary>
    [Fact]
    public void SlideRenderer_GetSlideCount_NullPptx_Throws()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => SlideRenderer.GetSlideCount(null!));
    }

    /// <summary>
    ///     Proves the slide count matches the number of slides in the source presentation.
    /// </summary>
    [Fact]
    public void SlideRenderer_GetSlideCount_ProbePresentation_ReturnsSlideCount()
    {
        // Arrange: the embedded two-slide probe presentation
        var pptx = PptxRenderingFixtures.Probe();

        // Act
        var count = SlideRenderer.GetSlideCount(pptx);

        // Assert
        Assert.Equal(2, count);
    }

    /// <summary>
    ///     Proves an unsupported-feature fault that costs a whole slide is described by the fixed
    ///     phrase for its exception type, never by its message.
    /// </summary>
    /// <remarks>
    ///     CanvasNet.Pptx leaves out a single unsupported element and still renders the slide, so this
    ///     exception reaches the describer only when it costs the whole slide; the message quotes a preset
    ///     name, as CanvasNet.Pptx's messages do, which the description must not repeat.
    /// </remarks>
    [Fact]
    public void SlideRenderer_DescribeFailure_UnsupportedFeature_UsesFixedPhrase()
    {
        // Arrange: an unsupported-feature fault whose message quotes a document value
        var exception = new PptxUnsupportedFeatureException("Preset geometry 'sun' is not supported.");

        // Act
        var description = SlideRenderer.DescribeFailure(exception);

        // Assert: the fixed phrase and the exception type, and not the quoted preset name
        Assert.Equal("the renderer does not support an element on the slide (PptxUnsupportedFeatureException)", description);
    }

    /// <summary>
    ///     Proves a slide carrying an element the rasterizer does not support is still rendered, and the
    ///     left-out element is reported by the fixed reason for its exception type.
    /// </summary>
    /// <remarks>
    ///     Renders a real slide carrying a preset geometry CanvasNet.Pptx does not draw, so the reported
    ///     omission is the one the rasterizer actually makes; the preset name its message quotes must not
    ///     appear in the reason.
    /// </remarks>
    [Fact]
    public void SlideRenderer_Render_UnsupportedPresetGeometry_RendersSlideAndReportsOmission()
    {
        // Arrange: the probe with a third slide carrying an unsupported preset geometry
        var pptx = PptxRenderingFixtures.ProbeWithUnsupportedPresetGeometry();

        // Act: rasterize that slide
        var rendered = SlideRenderer.Render(pptx, PptxRenderingFixtures.UnsupportedShapeSlideIndex, 96);

        // Assert: a valid PNG, with exactly one omission stated by its fixed reason
        Assert.True(Png.HasSignature(rendered.Png), "the slide with an unsupported element did not render to a PNG");
        var omission = Assert.Single(rendered.Omissions ?? []);
        Assert.Equal("the renderer does not support an element on the slide (PptxUnsupportedFeatureException)", omission);
    }

    /// <summary>
    ///     Proves a slide whose every element is drawn reports no omission.
    /// </summary>
    [Fact]
    public void SlideRenderer_Render_FullyDrawnSlide_ReportsNoOmission()
    {
        // Arrange: the embedded probe presentation, which carries only supported elements
        var pptx = PptxRenderingFixtures.Probe();

        // Act
        var rendered = SlideRenderer.Render(pptx, 0, 96);

        // Assert: nothing was left out
        Assert.Empty(rendered.Omissions ?? []);
    }

    /// <summary>
    ///     Proves an element left out for malformed data is described by a fixed reason, never by its message.
    /// </summary>
    [Fact]
    public void SlideRenderer_DescribeOmission_InvalidData_UsesFixedPhrase()
    {
        // Arrange: a malformed-data fault whose message names a part the document chose
        var exception = new InvalidDataException("The image /media/SecretName.png is truncated.");

        // Act
        var description = SlideRenderer.DescribeOmission(exception);

        // Assert: the fixed phrase and the exception type only
        Assert.Equal("the renderer could not read an element's data (InvalidDataException)", description);
    }

    /// <summary>
    ///     Proves an element left out for an exception type without a phrase still gets a fixed reason.
    /// </summary>
    [Fact]
    public void SlideRenderer_DescribeOmission_OtherType_UsesGenericPhrase()
    {
        // Arrange: a fault of a type the renderer has no phrase for
        var exception = new KeyNotFoundException("Theme color 'accentSecret' was not found.");

        // Act
        var description = SlideRenderer.DescribeOmission(exception);

        // Assert: the generic phrase and the exception type only
        Assert.Equal("the renderer could not draw an element (KeyNotFoundException)", description);
    }

    /// <summary>
    ///     Proves a fault of a type this renderer does not own is left to the pipeline's shared and generic reasons.
    /// </summary>
    [Fact]
    public void SlideRenderer_DescribeFailure_ExceptionOfOtherType_ReturnsNull()
    {
        // Arrange: an ordinary fault with a message
        var exception = new InvalidDataException("Unexpected trailing data after the GIF trailer.");

        // Act
        var description = SlideRenderer.DescribeFailure(exception);

        // Assert: no description, so the pipeline chooses the reason
        Assert.Null(description);
    }

    /// <summary>
    ///     Proves a slide too wide for the image size limit at the maximum DPI is rendered at the
    ///     largest DPI that fits, and reports that DPI.
    /// </summary>
    /// <remarks>
    ///     A 20-by-1-inch slide would be 24,000 pixels wide at 1200 DPI; 8,192 / 20 is 409.6, so 409
    ///     DPI is the largest that fits, giving 8,180 by 409 pixels.
    /// </remarks>
    [Fact]
    public void SlideRenderer_Render_AtMaximumDpi_RendersWithinSurfaceLimit()
    {
        // Arrange: the probe with a 20-by-1-inch slide size
        var pptx = PptxRenderingFixtures.ProbeWithSlideSize(BannerWidthEmu, BannerHeightEmu);

        // Act: request the maximum DPI
        var rendered = SlideRenderer.Render(pptx, 0, 1200);

        // Assert: rendered at 409 DPI, within the limit
        Assert.Equal(409, rendered.Dpi);
        var (width, height) = Png.ReadDimensions(rendered.Png);
        Assert.Equal(8180, width);
        Assert.Equal(409, height);
    }


    /// <summary>
    ///     Proves a picture that carries only an SVG is drawn from that SVG.
    /// </summary>
    /// <remarks>
    ///     The picture names no raster image, so the blue square on the rendered slide can only have
    ///     come from drawing the SVG.
    /// </remarks>
    [Fact]
    public void SlideRenderer_Render_SvgOnlyPicture_DrawsTheSvgGraphic()
    {
        // Arrange: the probe with the graphics slides appended
        var pptx = PptxRenderingFixtures.ProbeWithGraphicsSlides();

        // Act: rasterize the slide whose picture is SVG-only at 96 DPI
        var png = SlideRenderer.Render(pptx, PptxRenderingFixtures.SvgOnlySlideIndex, 96).Png;

        // Assert: the four-inch picture area is filled with the SVG's blue
        var blue = RenderedImage.CountPixels(png, RenderedImage.IsBlue);
        Assert.True(blue > 300 * 300, $"expected the SVG's blue square on the slide, found {blue} blue pixels");
    }

    /// <summary>
    ///     Proves a picture shaped as PowerPoint writes an inserted SVG is drawn from its SVG, not
    ///     from its raster fallback.
    /// </summary>
    /// <remarks>
    ///     PowerPoint stores an inserted SVG with a PNG fallback beside it. The fixture's SVG is a
    ///     blue square and its fallback a deliberately different red one, so a blue picture area with
    ///     no red pixel at all can only have come from drawing the SVG; drawing the fallback, or both,
    ///     would leave red on the slide.
    /// </remarks>
    [Fact]
    public void SlideRenderer_Render_SvgPictureWithRasterFallback_DrawsTheSvgNotTheFallback()
    {
        // Arrange: the probe with the graphics slides appended
        var pptx = PptxRenderingFixtures.ProbeWithGraphicsSlides();

        // Act: rasterize the slide whose picture carries an SVG and a PNG fallback
        var png = SlideRenderer.Render(pptx, PptxRenderingFixtures.SvgWithFallbackSlideIndex, 96).Png;

        // Assert: the picture area is filled with the SVG's blue
        var blue = RenderedImage.CountPixels(png, RenderedImage.IsBlue);
        Assert.True(blue > 300 * 300, $"expected the SVG's blue square on the slide, found {blue} blue pixels");

        // Assert: and none of the fallback's red is drawn
        Assert.Equal(0, RenderedImage.CountPixels(png, RenderedImage.IsRed));
    }

    /// <summary>
    ///     Proves a native chart is drawn from the values cached in its chart part.
    /// </summary>
    /// <remarks>
    ///     The chart's one series caches the increasing values 4, 7, and 9. The only colored shapes
    ///     on the slide are its columns, so three colored bars rising left to right show the chart was
    ///     drawn from that data.
    /// </remarks>
    [Fact]
    public void SlideRenderer_Render_ChartSlide_DrawsColumnsFromCachedData()
    {
        // Arrange: the probe with the graphics slides appended
        var pptx = PptxRenderingFixtures.ProbeWithGraphicsSlides();

        // Act: rasterize the chart slide at 96 DPI
        var png = SlideRenderer.Render(pptx, PptxRenderingFixtures.ChartSlideIndex, 96).Png;

        // Assert: one column per cached value, each taller than the one before
        var bars = RenderedImage.MeasureColoredBars(png);
        Assert.Equal(PptxRenderingFixtures.ChartValues.Count, bars.Count);
        Assert.True(bars[0] < bars[1] && bars[1] < bars[2], $"expected rising columns, measured {string.Join(", ", bars)}");
    }
}
