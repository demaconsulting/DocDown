using System.Text.RegularExpressions;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DemaConsulting.DocDown.PowerPoint.Rendering.Tests.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.PowerPoint.Rendering.Tests;

/// <summary>
///     System-level integration tests for the DemaConsulting.DocDown.PowerPoint.Rendering system, driven end to
///     end through <see cref="DocDownEngine"/> against the embedded probe presentation and
///     rasterized by the real CanvasNet.Pptx-backed renderer.
/// </summary>
/// <remarks>
///     <para>
///         The highest-value scenario produces genuine rendered slides and asserts each is a valid
///         PNG with plausible dimensions, not merely that a file appeared. Every scenario also
///         confirms the invariant DocDown layout exists, so the rendering package's contribution is
///         verified against the same contract a host consumes.
///     </para>
///     <para>
///         Selection is a simple two-backend contest: with page rendering requested, this rendering
///         backend (priority 5) is the only backend for <c>.pptx</c> that provides rendered pages, so
///         it always wins. With pages not requested, the managed Open XML backend wins instead,
///         since its priority, 10, outranks the rendering backend's, 5. Rendering through
///         CanvasNet.Pptx is always available, since it is a fully-managed library with no native
///         stack that could be absent.
///     </para>
/// </remarks>
public class DocDownPowerPointRenderingTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a page-rendering request produces real, valid PNG slides of plausible dimensions.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages()
    {
        // Arrange: an engine with every Office backend and the rendering backend, and the embedded probe
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();

        // Act: extract with page rendering requested at the default DPI
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the rendering backend was chosen and the run produced output
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
        Assert.Empty(result.Notes);

        // Assert: both slide images exist on disk and the contract layout is present
        var page1 = Path.Join(scratch, "pages", "page0001.png");
        var page2 = Path.Join(scratch, "pages", "page0002.png");
        Assert.True(File.Exists(page1), $"expected a rendered slide at '{page1}'");
        Assert.True(File.Exists(page2), $"expected a rendered slide at '{page2}'");
        ContractAssert.LayoutPresent(scratch);

        // Assert: the files are valid PNGs with plausible dimensions, not merely present
        var bytes = await File.ReadAllBytesAsync(page1, Ct);
        Assert.True(Png.HasSignature(bytes), "the rendered slide does not carry the PNG signature");
        var (width, height) = Png.ReadDimensions(bytes);
        Assert.True(width > 0 && height > 0, $"implausible dimensions {width}x{height}");
    }

    /// <summary>
    ///     Proves slides carrying SVG pictures and a native chart render to pages that show them, and
    ///     that the managed extraction of the same deck still delivers their text and vector images.
    /// </summary>
    /// <remarks>
    ///     The page images are read pixel by pixel: the SVG-only picture must appear in the SVG's
    ///     blue, the Office-shaped picture must be drawn in the SVG's blue with no red from its
    ///     raster fallback, and the chart page must carry its colored columns. The managed
    ///     extraction reads no chart data from a slide today, so for the chart slide only its text
    ///     is asserted.
    /// </remarks>
    [Fact]
    public async Task DocDownPowerPointRendering_Render_SvgAndChartSlides_RendersGraphicsAndExtractsContent()
    {
        // Arrange: the probe with an Office-shaped SVG picture, an SVG-only picture, and a chart appended
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "graphics.pptx", PptxRenderingFixtures.ProbeWithGraphicsSlides());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with page rendering requested
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: the rendering backend produced the run with nothing to explain
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);

        // Assert: each graphics slide's page shows its graphic
        var withFallback = await ReadPageAsync(scratch, PptxRenderingFixtures.SvgWithFallbackSlideIndex);
        var svgOnly = await ReadPageAsync(scratch, PptxRenderingFixtures.SvgOnlySlideIndex);
        var chart = await ReadPageAsync(scratch, PptxRenderingFixtures.ChartSlideIndex);
        Assert.True(RenderedImage.CountPixels(withFallback, RenderedImage.IsBlue) > 0, "the Office-shaped picture was not drawn from its SVG");
        Assert.Equal(0, RenderedImage.CountPixels(withFallback, RenderedImage.IsRed));
        Assert.True(RenderedImage.CountPixels(svgOnly, RenderedImage.IsBlue) > 0, "the SVG-only picture was not drawn from its SVG");
        Assert.Equal(PptxRenderingFixtures.ChartValues.Count, RenderedImage.MeasureColoredBars(chart).Count);

        // Assert: the managed extraction delivered every slide's text
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PptxRenderingFixtures.SvgWithFallbackCaption, content, StringComparison.Ordinal);
        Assert.Contains(PptxRenderingFixtures.SvgOnlyCaption, content, StringComparison.Ordinal);
        Assert.Contains(PptxRenderingFixtures.ChartCaption, content, StringComparison.Ordinal);

        // Assert: and wrote the vector asset and the raster fallback as images in their own encodings
        var images = Directory.GetFiles(Path.Join(scratch, "images"));
        Assert.Contains(images, path => path.EndsWith(".svg", StringComparison.Ordinal));
        Assert.Contains(images, path => path.EndsWith(".png", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Reads the rendered page image of a slide.
    /// </summary>
    /// <param name="scratch">The scratch folder the extraction wrote.</param>
    /// <param name="slideIndex">The zero-based slide index.</param>
    /// <returns>The PNG bytes of the slide's page.</returns>
    private static Task<byte[]> ReadPageAsync(string scratch, int slideIndex) =>
        File.ReadAllBytesAsync(
            Path.Join(scratch, "pages", $"page{(slideIndex + 1).ToString("D4", System.Globalization.CultureInfo.InvariantCulture)}.png"),
            Ct);
    /// <summary>
    ///     Proves a page-rendering request renders each template, slide-show, and macro-enabled variant.
    /// </summary>
    /// <param name="extension">The variant file extension.</param>
    /// <param name="contentType">The variant main-part content type.</param>
    [Theory]
    [InlineData(".pptm", "application/vnd.ms-powerpoint.presentation.macroEnabled.main+xml")]
    [InlineData(".potx", "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml")]
    [InlineData(".potm", "application/vnd.ms-powerpoint.template.macroEnabled.main+xml")]
    [InlineData(".ppsx", "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml")]
    [InlineData(".ppsm", "application/vnd.ms-powerpoint.slideshow.macroEnabled.main+xml")]
    public async Task DocDownPowerPointRendering_Render_Variant_ProducesValidPngPages(string extension, string contentType)
    {
        // Arrange: the probe presentation retyped as the variant and saved under its extension
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe" + extension, PptxRenderingFixtures.ProbeAs(contentType));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with page rendering requested
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: the rendering backend produced a valid PNG for the first slide
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
        var bytes = await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0001.png"), Ct);
        Assert.True(Png.HasSignature(bytes), "the rendered slide does not carry the PNG signature");
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves repeated renders of the same presentation in the same environment are byte-identical.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPointRendering_Render_Deterministic_ProducesByteIdenticalPages()
    {
        // Arrange: the probe presentation rendered twice into separate scratch folders
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var first = Path.Join(temp.Path, "first");
        var second = Path.Join(temp.Path, "second");

        // Act: render the same input twice
        var firstResult = await engine.ExtractAsync(input, first, RenderingOptions(), Ct);
        var secondResult = await engine.ExtractAsync(input, second, RenderingOptions(), Ct);

        // Assert: both runs completed cleanly
        Assert.Equal(ExtractionOutcome.Produced, firstResult.Outcome);
        Assert.Equal(ExtractionOutcome.Produced, secondResult.Outcome);
        ContractAssert.LayoutPresent(first);
        ContractAssert.LayoutPresent(second);

        // Assert: every rendered slide's bytes are identical across the two runs, not just the first
        var firstPages = Directory.GetFiles(Path.Join(first, "pages"), "*.png")
            .Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToList();
        var secondPages = Directory.GetFiles(Path.Join(second, "pages"), "*.png")
            .Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToList();
        Assert.Equal(firstPages, secondPages);
        Assert.NotEmpty(firstPages);
        foreach (var page in firstPages)
        {
            ContractAssert.FileEquals(Path.Join(first, "pages", page!), Path.Join(second, "pages", page!));
        }
    }

    /// <summary>
    ///     Proves the rendering backend is selected when page rendering is requested, since it is
    ///     the only page-renderer registered for <c>.pptx</c>.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPointRendering_Select_PagesRequested_RenderingBackendWins()
    {
        // Arrange
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: request rendered pages
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: the rendering backend won — it is the only backend for .pptx that provides
        // rendered pages — and pages were produced with nothing left incomplete
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
        Assert.NotEmpty(result.PagePaths);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the managed Open XML backend is selected when page rendering is not requested.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPointRendering_Select_PagesNotRequested_BaseBackendWins()
    {
        // Arrange
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract without requesting rendered pages
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the managed Open XML backend won — its priority, 10, outranks the rendering
        // backend's, 5 — and produced no pages
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-openxml", result.SelectedExtractor?.Id);
        Assert.Empty(result.PagePaths);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a requested page range restricts which slides are rasterized.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPointRendering_Render_PageRange_RestrictsRenderedPages()
    {
        // Arrange: the two-slide probe presentation with a page range limiting rendering to slide 1
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();
        options.Pages = new PageRange(1, 1);

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: exactly the one slide in range was rendered, named by its document slide number
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
        var pageFiles = Directory.GetFiles(Path.Join(scratch, "pages"), "*.png")
            .Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToList();
        Assert.Equal(["page0001.png"], pageFiles);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the requested DPI controls the rendered slide's pixel dimensions.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPointRendering_Render_HigherDpi_ProducesLargerPage()
    {
        // Arrange: the same presentation rendered at two different DPIs
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var lowScratch = Path.Join(temp.Path, "low");
        var highScratch = Path.Join(temp.Path, "high");

        var lowOptions = RenderingOptions();
        lowOptions.PageRenderDpi = 72;
        var highOptions = RenderingOptions();
        highOptions.PageRenderDpi = 200;

        // Act
        var lowResult = await engine.ExtractAsync(input, lowScratch, lowOptions, Ct);
        var highResult = await engine.ExtractAsync(input, highScratch, highOptions, Ct);

        // Assert: both runs completed cleanly
        Assert.Equal(ExtractionOutcome.Produced, lowResult.Outcome);
        Assert.Equal(ExtractionOutcome.Produced, highResult.Outcome);
        ContractAssert.LayoutPresent(lowScratch);
        ContractAssert.LayoutPresent(highScratch);

        // Assert: the higher-DPI render is strictly larger in both dimensions
        var (lowWidth, lowHeight) = Png.ReadDimensions(
            await File.ReadAllBytesAsync(Path.Join(lowScratch, "pages", "page0001.png"), Ct));
        var (highWidth, highHeight) = Png.ReadDimensions(
            await File.ReadAllBytesAsync(Path.Join(highScratch, "pages", "page0001.png"), Ct));
        Assert.True(highWidth > lowWidth, "a higher DPI should widen the raster");
        Assert.True(highHeight > lowHeight, "a higher DPI should heighten the raster");
    }

    /// <summary>
    ///     Proves a deck with a slide nested too deeply for the managed reader is still produced with
    ///     pages: the reader sets the slide's content aside with a note and the rasterizer still renders
    ///     every slide.
    /// </summary>
    /// <remarks>
    ///     A regression test with no requirement of its own: the rendering backend delegates the content
    ///     to the managed Open XML backend, so this proves the depth guard holds on that path too. The
    ///     nesting sits in an extension the rasterizer ignores, so every slide still renders; nesting the
    ///     rasterizer does walk is covered by
    ///     <see cref="DocDownPowerPointRendering_Extract_DeeplyNestedGroupSlide_IsProducedWithRasterNote"/>.
    /// </remarks>
    [Fact]
    public async Task DocDownPowerPointRendering_Extract_DeeplyNestedSlideWithPages_IsProduced()
    {
        // Arrange: the probe with a third slide nested 303 levels deep
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "deep.pptx", PptxRenderingFixtures.ProbeWithDeeplyNestedSlide());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with page rendering requested
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: produced by the rendering backend, every slide rendered, and the set-aside slide noted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
        Assert.Equal(3, Directory.GetFiles(Path.Join(scratch, "pages"), "*.png").Length);
        Assert.Contains(
            result.Notes,
            note => note.Message.StartsWith("1 slide part was not read", StringComparison.Ordinal));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck with a slide whose group shapes nest thousands of levels deep is still produced:
    ///     the managed reader sets the slide's content aside with a note, the rasterizer refuses that
    ///     slide with a reasoned could-not-be-rasterized note instead of crashing, and the other slides
    ///     still render.
    /// </summary>
    /// <remarks>
    ///     The nesting sits directly in the shape tree, where the rasterizer walks it, so this proves end
    ///     to end that CanvasNet.Pptx's own bound on group nesting holds on the rendering path, which
    ///     hands the rasterizer the original bytes rather than the managed reader's prepared copy.
    /// </remarks>
    [Fact]
    public async Task DocDownPowerPointRendering_Extract_DeeplyNestedGroupSlide_IsProducedWithRasterNote()
    {
        // Arrange: the probe with a third slide whose group shapes nest 5,000 levels deep
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "deep-groups.pptx", PptxRenderingFixtures.ProbeWithDeeplyNestedGroupSlide(5_000));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with page rendering requested
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: produced, slides 1 and 2 rendered, slide 3 noted with the rasterizer's reason
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal(2, result.PagePaths.Count);
        Assert.Contains(
            result.Notes,
            note => string.Equals(
                "Slide 3 could not be rasterized: the renderer could not read the slide's data (InvalidDataException).",
                note.Message,
                StringComparison.Ordinal));

        // Assert: the managed reader set the too-deep slide aside, as its depth guard requires
        Assert.Contains(
            result.Notes,
            note => note.Message.StartsWith("1 slide part was not read", StringComparison.Ordinal));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a slide carrying an element the rasterizer does not support is still rendered, and the
    ///     left-out element is noted with the fixed reason for its exception type, never the preset name
    ///     its message quotes, while its text and the other slides are still produced.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPointRendering_Extract_UnsupportedSlideContent_RendersSlideAndNotesOmission()
    {
        // Arrange: the probe with a third slide carrying a preset geometry the rasterizer does not draw
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "unsupported.pptx", PptxRenderingFixtures.ProbeWithUnsupportedPresetGeometry());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with page rendering requested
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: all three slides rendered, the omission on slide 3 noted with its reason, and its text still extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal(3, result.PagePaths.Count);
        var note = Assert.Single(result.Notes, note => note.Message.Contains("rasterized", StringComparison.Ordinal));
        Assert.Equal(
            "Slide 3 was rasterized with 1 element left out: the renderer does not support an element on the slide (PptxUnsupportedFeatureException).",
            note.Message);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PptxRenderingFixtures.UnsupportedShapeCaption, content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves slides too wide for the image size limit at the maximum DPI are still rendered,
    ///     within the limit, and counted as slides rendered at reduced resolution rather than noted.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPointRendering_Extract_AtMaximumDpi_CountsSlidesAtReducedResolution()
    {
        // Arrange: the probe with a 20-by-1-inch slide size, rendered at 1200 DPI
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "banner.pptx", PptxRenderingFixtures.ProbeWithSlideSize(20 * 914400, 914400));
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();
        options.PageRenderDpi = 1200;

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: both slides written within the limit, no note, and both counted in the summary
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        Assert.Equal(2, result.PagePaths.Count);
        var (width, _) = Png.ReadDimensions(await ReadPageAsync(scratch, 0));
        Assert.True(width <= 8192, $"slide width {width} exceeds the 8,192-pixel limit");
        var summary = Regex.Replace(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct), @"\s+", " ");
        Assert.Contains(
            "2 slides rendered at reduced resolution (slides 1 and 2; lowered from 1200 dpi to fit the 8,192-pixel "
            + "image limit, down to 409 dpi)",
            summary,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck whose slide size has zero width keeps its extracted text and reports the lost
    ///     slide images in one plain note.
    /// </summary>
    /// <remarks>
    ///     A regression test with no requirement of its own: CanvasNet.Pptx refuses to open a deck
    ///     whose slide size is not positive, so the slides cannot even be counted, and the count-failure
    ///     note is the one that explains the missing images. DocDown's own zero-size check therefore
    ///     never sees such a deck.
    /// </remarks>
    [Fact]
    public async Task DocDownPowerPointRendering_Extract_ZeroWidthSlideSize_ReportsCountNoteAndKeepsText()
    {
        // Arrange: the probe with a zero slide width
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "zero.pptx", PptxRenderingFixtures.ProbeWithSlideSize(0, 914400));
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: produced with the count note, no page images, and the text still extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => string.Equals(
                "Slides could not be counted, so no slide images were rendered.",
                note.Message,
                StringComparison.Ordinal));
        Assert.Empty(result.PagePaths);
        Assert.True(new FileInfo(Path.Join(scratch, "content.md")).Length > 0);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Builds an engine with every Office backend and the rendering backend registered.
    /// </summary>
    /// <returns>A configured engine.</returns>
    /// <remarks>Registers through the public extensions so every test also exercises the seams a host uses.</remarks>
    private static DocDownEngine BuildEngine() => new DocDownBuilder().AddOffice().AddPowerPointRendering().Build();

    /// <summary>
    ///     Creates options that request rendered pages.
    /// </summary>
    /// <returns>An options instance with rendering enabled.</returns>
    private static ExtractionOptions RenderingOptions() => new() { RenderPages = true };

    /// <summary>
    ///     Creates options with rendering off.
    /// </summary>
    /// <returns>A default options instance.</returns>
    /// <remarks>Used by the base-backend selection scenario, which must not request rendered pages.</remarks>
    private static ExtractionOptions FixedOptions() => new();

    /// <summary>
    ///     Materializes a fixture as a file on disk.
    /// </summary>
    /// <param name="temp">The owning temporary folder.</param>
    /// <param name="name">The file name, whose extension drives format detection.</param>
    /// <param name="bytes">The presentation bytes.</param>
    /// <returns>The absolute path of the written file.</returns>
    /// <remarks>The name ends in <c>.pptx</c> because detection trusts the file extension.</remarks>
    private static string WriteFixture(TempScratch temp, string name, byte[] bytes)
    {
        var path = Path.Join(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
