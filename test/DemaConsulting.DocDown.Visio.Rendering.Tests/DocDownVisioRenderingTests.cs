using System.Text.RegularExpressions;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office;
using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Visio.Rendering.Tests.TestData;

namespace DemaConsulting.DocDown.Visio.Rendering.Tests;

/// <summary>
///     System-level integration tests for the DemaConsulting.DocDown.Visio.Rendering system, driven
///     end to end through <see cref="DocDownEngine"/> against the embedded probe drawing and
///     rasterized by the real CanvasNet.Vsdx-backed renderer.
/// </summary>
/// <remarks>
///     <para>
///         The highest-value scenario produces a genuine rendered page and asserts it is a valid
///         PNG with plausible dimensions, not merely that a file appeared. Every scenario also
///         confirms the invariant DocDown layout exists, so the rendering package's contribution is
///         verified against the same contract a host consumes.
///     </para>
///     <para>
///         Selection is a simple two-backend contest: with page rendering requested, this rendering
///         backend (priority 5) is the only backend for <c>.vsdx</c> that provides rendered pages, so
///         it always wins. With pages not requested, the managed Open Packaging backend wins instead,
///         since its priority, 10, outranks the rendering backend's, 5. Rendering through
///         CanvasNet.Vsdx is always available, since it is a fully-managed library with no native
///         stack that could be absent.
///     </para>
/// </remarks>
public class DocDownVisioRenderingTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a page-rendering request produces a real, valid PNG page of plausible dimensions.
    /// </summary>
    [Fact]
    public async Task DocDownVisioRendering_Render_ProbeDrawing_ProducesValidPngPages()
    {
        // Arrange: an engine with every Office backend and the rendering backend, and the embedded probe
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();

        // Act: extract with page rendering requested at the default DPI
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the rendering backend was chosen and the run produced output
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-rendering", result.SelectedExtractor?.Id);
        Assert.Empty(result.Notes);

        // Assert: the page image exists on disk and the contract layout is present
        var page1 = Path.Join(scratch, "pages", "page0001.png");
        Assert.True(File.Exists(page1), $"expected a rendered page at '{page1}'");
        ContractAssert.LayoutPresent(scratch);

        // Assert: the file is a valid PNG with plausible dimensions, not merely present
        var bytes = await File.ReadAllBytesAsync(page1, Ct);
        Assert.True(Png.HasSignature(bytes), "the rendered page does not carry the PNG signature");
        var (width, height) = Png.ReadDimensions(bytes);
        Assert.True(width > 0 && height > 0, $"implausible dimensions {width}x{height}");
    }

    /// <summary>
    ///     Proves a page-rendering request renders each non-default Visio variant (macro-enabled drawing and templates).
    /// </summary>
    /// <param name="extension">The variant file extension.</param>
    /// <param name="contentType">The variant main-part content type.</param>
    [Theory]
    [InlineData(".vsdm", "application/vnd.ms-visio.drawing.macroEnabled.main+xml")]
    [InlineData(".vstx", "application/vnd.ms-visio.template.main+xml")]
    [InlineData(".vstm", "application/vnd.ms-visio.template.macroEnabled.main+xml")]
    public async Task DocDownVisioRendering_Render_Variant_ProducesValidPngPage(string extension, string contentType)
    {
        // Arrange: the probe drawing retyped as the variant and saved under its extension
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe" + extension, VsdxRenderingFixtures.ProbeAs(contentType));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with page rendering requested
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: the rendering backend produced a valid PNG for the page
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-rendering", result.SelectedExtractor?.Id);
        var bytes = await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0001.png"), Ct);
        Assert.True(Png.HasSignature(bytes), "the rendered page does not carry the PNG signature");
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves repeated renders of the same drawing in the same environment are byte-identical.
    /// </summary>
    [Fact]
    public async Task DocDownVisioRendering_Render_Deterministic_ProducesByteIdenticalPages()
    {
        // Arrange: the probe drawing rendered twice into separate scratch folders
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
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

        // Assert: every rendered page's bytes are identical across the two runs, not just the first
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
    ///     the only page-renderer registered for <c>.vsdx</c>.
    /// </summary>
    [Fact]
    public async Task DocDownVisioRendering_Select_PagesRequested_RenderingBackendWins()
    {
        // Arrange
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: request rendered pages
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: the rendering backend won — it is the only backend for .vsdx that provides
        // rendered pages — and pages were produced with nothing left incomplete
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-rendering", result.SelectedExtractor?.Id);
        Assert.NotEmpty(result.PagePaths);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the managed Open Packaging backend is selected when page rendering is not requested.
    /// </summary>
    [Fact]
    public async Task DocDownVisioRendering_Select_PagesNotRequested_BaseBackendWins()
    {
        // Arrange
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract without requesting rendered pages
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the managed Open Packaging backend won — its priority, 10, outranks the rendering
        // backend's, 5 — and produced no pages
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-openxml", result.SelectedExtractor?.Id);
        Assert.Empty(result.PagePaths);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a requested page range restricts which pages are rasterized.
    /// </summary>
    [Fact]
    public async Task DocDownVisioRendering_Render_PageRange_RestrictsRenderedPages()
    {
        // Arrange: the single-page probe drawing with a page range selecting the one page
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();
        options.Pages = new PageRange(1, 1);

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: exactly the one page in range was rendered, named by its document page number
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-rendering", result.SelectedExtractor?.Id);
        var pageFiles = Directory.GetFiles(Path.Join(scratch, "pages"), "*.png")
            .Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToList();
        Assert.Equal(["page0001.png"], pageFiles);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the requested DPI controls the rendered page's pixel dimensions.
    /// </summary>
    [Fact]
    public async Task DocDownVisioRendering_Render_HigherDpi_ProducesLargerPage()
    {
        // Arrange: the same drawing rendered at two different DPIs
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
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
    ///     Proves a page too wide for the image size limit at the maximum DPI is still rendered,
    ///     within the limit, and counted as a page rendered at reduced resolution rather than noted.
    /// </summary>
    [Fact]
    public async Task DocDownVisioRendering_Extract_AtMaximumDpi_CountsPagesAtReducedResolution()
    {
        // Arrange: the probe with a 20-by-1-inch page, rendered at 1200 DPI
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "banner.vsdx", VsdxRenderingFixtures.ProbeWithPageSize(20, 1));
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();
        options.PageRenderDpi = 1200;

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the page written within the limit, no note, and counted in the summary
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var (width, _) = Png.ReadDimensions(
            await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0001.png"), Ct));
        Assert.Equal(8180, width);
        var summary = Regex.Replace(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct), @"\s+", " ");
        Assert.Contains(
            "1 page rendered at reduced resolution (page 1; lowered from 1200 dpi to fit the 8,192-pixel image "
            + "limit, down to 409 dpi)",
            summary,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a drawing whose page has zero width keeps its extracted text and reports the lost
    ///     page image in one plain note.
    /// </summary>
    /// <remarks>
    ///     A regression test with no requirement of its own: CanvasNet.Vsdx refuses to open a drawing
    ///     whose page size is not positive, so the pages cannot even be counted, and the count-failure
    ///     note is the one that explains the missing image. DocDown's own zero-size check therefore
    ///     never sees such a drawing.
    /// </remarks>
    [Fact]
    public async Task DocDownVisioRendering_Extract_ZeroWidthPage_ReportsCountNoteAndKeepsText()
    {
        // Arrange: the probe with a zero page width
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "zero.vsdx", VsdxRenderingFixtures.ProbeWithPageSize(0, 11));
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: produced with the count note, no page image, and the text still extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => string.Equals(
                "Pages could not be counted, so no page images were rendered.",
                note.Message,
                StringComparison.Ordinal));
        Assert.Empty(result.PagePaths);
        Assert.True(new FileInfo(Path.Join(scratch, "content.md")).Length > 0);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a drawing whose page nests group shapes 10,000 levels deep is still produced: the
    ///     managed reader extracts the page's text, and the rasterizer refuses the page with a reasoned
    ///     could-not-be-rasterized note instead of crashing.
    /// </summary>
    /// <remarks>
    ///     The groups sit in the page's shape list, where the rasterizer walks them, so this proves end to
    ///     end that CanvasNet.Vsdx's own bound on group nesting holds on the rendering path. The managed
    ///     reader needs no depth guard, because it reads iteratively.
    /// </remarks>
    [Fact]
    public async Task DocDownVisioRendering_Extract_DeeplyNestedGroups_IsProducedWithRasterNote()
    {
        // Arrange: the probe with group shapes nested 10,000 levels deep
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "deep-groups.vsdx", VsdxRenderingFixtures.ProbeWithDeeplyNestedGroups(10_000));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with page rendering requested
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: produced with no page image, page 1 noted with the rasterizer's reason, and the text kept
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.PagePaths);
        Assert.Contains(
            result.Notes,
            note => note.Message.StartsWith("Page 1 could not be rasterized (InvalidDataException: ", StringComparison.Ordinal));
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Inlet Tank", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Builds an engine with every Office backend and the rendering backend registered.
    /// </summary>
    /// <returns>A configured engine.</returns>
    /// <remarks>Registers through the public extensions so every test also exercises the seams a host uses.</remarks>
    private static DocDownEngine BuildEngine() => new DocDownBuilder().AddOffice().AddVisioRendering().Build();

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
    /// <param name="bytes">The drawing bytes.</param>
    /// <returns>The absolute path of the written file.</returns>
    /// <remarks>The name ends in <c>.vsdx</c> because detection trusts the file extension.</remarks>
    private static string WriteFixture(TempScratch temp, string name, byte[] bytes)
    {
        var path = Path.Join(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
