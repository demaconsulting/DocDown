using DemaConsulting.CanvasNet.Vsdx;
using DemaConsulting.DocDown.Rendering.Shared;
using DemaConsulting.DocDown.Visio.Rendering.Tests.TestData;

namespace DemaConsulting.DocDown.Visio.Rendering.Tests;

/// <summary>
///     Unit tests for <see cref="PageRenderer"/>, the package's rasterization seam: that it
///     rasterizes a page to a valid PNG, that the page count matches the source drawing,
///     and that concurrent renders all succeed with no process-wide lock.
/// </summary>
/// <remarks>
///     These tests exercise the real rasterization and PNG encode through
///     CanvasNet.Vsdx/CanvasNet, so they are the transitive verification evidence for the
///     CanvasNet.Vsdx and CanvasNet OTS items. Rendering is always available in every environment,
///     since CanvasNet.Vsdx is a fully-managed library with no native stack that could be absent.
/// </remarks>
public class PageRendererTests
{
    /// <summary>
    ///     Proves a page whose group shapes nest past the rasterizer's limit, just past it or 10,000 levels
    ///     deep, is refused with an exception for that page, rather than exhausting the stack, while the
    ///     same drawing without the groups still renders.
    /// </summary>
    /// <param name="levels">The number of nested group shapes.</param>
    /// <remarks>
    ///     The groups sit in the page's shape list, where CanvasNet.Vsdx walks them, so this is the
    ///     evidence that the rasterizer bounds its own recursion over group shapes (the OTS requirement
    ///     <c>DocDown-OTS-CanvasNetVsdx-NestedGroupsRefused</c>). A hundred levels pass CanvasNet.Vsdx's
    ///     group nesting limit; 10,000 are refused while the page's XML is still being read. A rasterizer
    ///     without these bounds would end the test process with a stack overflow rather than fail this test.
    /// </remarks>
    [Theory]
    [InlineData(100)]
    [InlineData(10_000)]
    public void PageRenderer_Render_DeeplyNestedGroupShapes_ThrowsForThatPage(int levels)
    {
        // Arrange: the probe with group shapes nested past the limit, and the probe itself
        var deep = VsdxRenderingFixtures.ProbeWithDeeplyNestedGroups(levels);
        var ordinary = VsdxRenderingFixtures.Probe();

        // Act: rasterize the deep page, then the ordinary one
        var exception = Assert.ThrowsAny<Exception>(() => PageRenderer.Render(deep, 0, 96));
        var png = PageRenderer.Render(ordinary, 0, 96).Png;

        // Assert: the deep page was refused with a catchable exception, and the ordinary page still rendered
        Assert.IsType<InvalidDataException>(exception);
        Assert.True(Png.HasSignature(png), "the ordinary page did not render to a PNG");
    }

    /// <summary>
    ///     Proves a single page rasterizes to a valid PNG of plausible dimensions.
    /// </summary>
    [Fact]
    public void PageRenderer_Render_SinglePage_ReturnsValidPng()
    {
        // Arrange: the embedded single-page probe drawing
        var vsdx = VsdxRenderingFixtures.Probe();

        // Act: rasterize page 0 at 96 DPI
        var png = PageRenderer.Render(vsdx, 0, 96).Png;

        // Assert: the bytes are a valid PNG with positive dimensions
        Assert.True(Png.HasSignature(png), "the rendered bytes do not carry the PNG signature");
        var (width, height) = Png.ReadDimensions(png);
        Assert.True(width > 0 && height > 0, $"implausible dimensions {width}x{height}");
    }

    /// <summary>
    ///     Proves a higher DPI produces a larger rendered page.
    /// </summary>
    [Fact]
    public void PageRenderer_Render_HigherDpi_ProducesLargerImage()
    {
        // Arrange: the embedded probe drawing rendered at two DPIs
        var vsdx = VsdxRenderingFixtures.Probe();

        // Act
        var low = Png.ReadDimensions(PageRenderer.Render(vsdx, 0, 96).Png);
        var high = Png.ReadDimensions(PageRenderer.Render(vsdx, 0, 192).Png);

        // Assert: doubling the DPI doubles the pixel dimensions
        Assert.True(high.Width > low.Width, "doubling the DPI should widen the rendered page");
        Assert.True(high.Height > low.Height, "doubling the DPI should heighten the rendered page");
    }

    /// <summary>
    ///     Proves concurrent renders all succeed with no process-wide lock.
    /// </summary>
    /// <remarks>
    ///     CanvasNet.Vsdx is a fully-managed library with no shared mutable per-call state: each
    ///     call opens and disposes its own document instance. Driving several renders in parallel
    ///     and asserting each returns a valid PNG is the observable evidence that independent calls
    ///     do not interfere with one another.
    /// </remarks>
    [Fact]
    public void PageRenderer_Render_ConcurrentCalls_AllProduceValidPng()
    {
        // Arrange: one drawing rendered from several threads at once
        var vsdx = VsdxRenderingFixtures.Probe();

        // Act: render in parallel
        var results = new byte[8][];
        Parallel.For(0, results.Length, index => results[index] = PageRenderer.Render(vsdx, 0, 96).Png);

        // Assert: every parallel render produced a valid PNG
        Assert.All(results, png => Assert.True(Png.HasSignature(png)));
    }

    /// <summary>
    ///     Proves the renderer rejects a null drawing.
    /// </summary>
    [Fact]
    public void PageRenderer_Render_NullVsdx_Throws()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => PageRenderer.Render(null!, 0, 96));
    }

    /// <summary>
    ///     Proves the page-count reader rejects a null drawing.
    /// </summary>
    [Fact]
    public void PageRenderer_GetPageCount_NullVsdx_Throws()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => PageRenderer.GetPageCount(null!));
    }

    /// <summary>
    ///     Proves the page count matches the number of pages in the source drawing.
    /// </summary>
    [Fact]
    public void PageRenderer_GetPageCount_ProbeDrawing_ReturnsPageCount()
    {
        // Arrange: the embedded single-page probe drawing
        var vsdx = VsdxRenderingFixtures.Probe();

        // Act
        var count = PageRenderer.GetPageCount(vsdx);

        // Assert
        Assert.Equal(1, count);
    }

    /// <summary>
    ///     Proves an unsupported drawing feature is described by the fixed phrase for its exception
    ///     type, never by its message or feature token.
    /// </summary>
    [Fact]
    public void PageRenderer_DescribeFailure_UnsupportedFeature_UsesFixedPhrase()
    {
        // Arrange: CanvasNet.Vsdx's unsupported-feature exception, whose message quotes a document value
        var exception = new VsdxUnsupportedFeatureException("vsdx-group-recursion", "Group 'Sheet.7' nests too deeply.");

        // Act
        var description = PageRenderer.DescribeFailure(exception);

        // Assert: the fixed phrase and the exception type, and neither the message nor the token
        Assert.Equal("the renderer does not support an element on the page (VsdxUnsupportedFeatureException)", description);
    }

    /// <summary>
    ///     Proves a fault of a type this renderer does not own is left to the pipeline's shared and generic reasons.
    /// </summary>
    [Fact]
    public void PageRenderer_DescribeFailure_ExceptionOfOtherType_ReturnsNull()
    {
        // Arrange: an ordinary fault with a message
        var exception = new InvalidDataException("Unexpected end of stream.");

        // Act
        var description = PageRenderer.DescribeFailure(exception);

        // Assert: no description, so the pipeline chooses the reason
        Assert.Null(description);
    }

    /// <summary>
    ///     Proves a page too wide for the image size limit at the maximum DPI is rendered at the
    ///     largest DPI that fits, and reports that DPI.
    /// </summary>
    /// <remarks>
    ///     A 20-by-1-inch page would be 24,000 pixels wide at 1200 DPI; 8,192 / 20 is 409.6, so 409
    ///     DPI is the largest that fits, giving 8,180 by 409 pixels.
    /// </remarks>
    [Fact]
    public void PageRenderer_Render_AtMaximumDpi_RendersWithinSurfaceLimit()
    {
        // Arrange: the probe with a 20-by-1-inch page
        var vsdx = VsdxRenderingFixtures.ProbeWithPageSize(20, 1);

        // Act: request the maximum DPI
        var rendered = PageRenderer.Render(vsdx, 0, 1200);

        // Assert: rendered at 409 DPI, within the limit
        Assert.Equal(409, rendered.Dpi);
        var (width, height) = Png.ReadDimensions(rendered.Png);
        Assert.Equal(8180, width);
        Assert.Equal(409, height);
    }

}
