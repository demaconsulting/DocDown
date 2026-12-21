using System.Text.RegularExpressions;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Rendering;
using DemaConsulting.DocDown.Pdf.Rendering.Tests.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Pdf.Rendering.Tests;

/// <summary>
///     System-level integration tests for the DemaConsulting.DocDown.Pdf.Rendering system, driven end to end
///     through <see cref="DocDownEngine"/> against PDFs generated at test time and rasterized by the
///     real CanvasNet.Pdf-backed renderer.
/// </summary>
/// <remarks>
///     <para>
///         The highest-value scenario produces a genuine rendered page and asserts it is a valid PNG
///         with plausible dimensions, not merely that a file appeared. Every scenario also confirms
///         the invariant DocDown layout exists, so the rendering package's contribution is verified
///         against the same contract a host consumes.
///     </para>
///     <para>
///         Selection is exercised both ways: with page rendering requested the rendering backend
///         must win, and with it not requested the lighter managed backend must win on the
///         identifier tie-break so rendering is skipped only when it is not requested. Rendering is
///         always available, since CanvasNet.Pdf is a fully-managed library with no native stack
///         that could be absent.
///     </para>
/// </remarks>
public class DocDownPdfRenderingTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a page-rendering request produces a real, valid PNG page of plausible dimensions.
    /// </summary>
    [Fact]
    public async Task DocDownPdfRendering_Render_GeneratedPdf_ProducesValidPngPages()
    {
        // Arrange: an engine with both PDF backends and a generated single-page document
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", RenderingFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();

        // Act: extract with page rendering requested at the default 150 DPI
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the rendering backend was chosen, the run produced output, and no note reports a shortfall
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("pdf-rendering", result.SelectedExtractor?.Id);
        Assert.Empty(result.Notes);

        // Assert: a page image exists on disk and the contract layout is present
        var pagePath = Path.Join(scratch, "pages", "page0001.png");
        Assert.True(File.Exists(pagePath), $"expected a rendered page at '{pagePath}'");
        ContractAssert.LayoutPresent(scratch);

        // Assert: the file is a valid PNG, not merely present
        var bytes = await File.ReadAllBytesAsync(pagePath, Ct);
        Assert.True(Png.HasSignature(bytes), "the rendered page does not carry the PNG signature");
        var (width, height) = Png.ReadDimensions(bytes);

        // Assert: the dimensions are plausible for A4 at 150 DPI and portrait-oriented
        Assert.InRange(width, 1100, 1400);
        Assert.InRange(height, 1600, 1900);
        Assert.True(height > width, "an A4 page should render taller than it is wide");
    }

    /// <summary>
    ///     Proves repeated renders of the same document in the same environment are byte-identical.
    /// </summary>
    [Fact]
    public async Task DocDownPdfRendering_Render_Deterministic_ProducesByteIdenticalPages()
    {
        // Arrange: one document rendered twice into separate scratch folders
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", RenderingFixtures.SimpleText());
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

        // Assert: the rendered page bytes are identical across the two runs
        ContractAssert.FileEquals(Path.Join(first, "pages", "page0001.png"), Path.Join(second, "pages", "page0001.png"));
    }

    /// <summary>
    ///     Proves the rendering backend is selected when page rendering is requested.
    /// </summary>
    [Fact]
    public async Task DocDownPdfRendering_Select_PagesRequested_RenderingBackendWins()
    {
        // Arrange
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", RenderingFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: request rendered pages
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: the rendering backend won, pages were produced, and nothing was left incomplete
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("pdf-rendering", result.SelectedExtractor?.Id);
        Assert.NotEmpty(result.PagePaths);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the lighter managed backend is selected when page rendering is not requested.
    /// </summary>
    [Fact]
    public async Task DocDownPdfRendering_Select_PagesNotRequested_BaseBackendWins()
    {
        // Arrange
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", RenderingFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract without requesting rendered pages
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the managed backend won on the identifier tie-break and produced no pages
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("pdf", result.SelectedExtractor?.Id);
        Assert.Empty(result.PagePaths);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a requested page range restricts which pages are rasterized.
    /// </summary>
    [Fact]
    public async Task DocDownPdfRendering_Render_PageRange_RestrictsRenderedPages()
    {
        // Arrange: a five-page document with a page range limiting rendering to pages 2 through 3
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "multi.pdf", RenderingFixtures.MultiPage(5));
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();
        options.Pages = new PageRange(2, 3);

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: exactly the two pages in range were rendered, named by their document page number
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("pdf-rendering", result.SelectedExtractor?.Id);
        var pageFiles = Directory.GetFiles(Path.Join(scratch, "pages"), "*.png")
            .Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToList();
        Assert.Equal(["page0002.png", "page0003.png"], pageFiles);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the requested DPI controls the rendered page's pixel dimensions.
    /// </summary>
    [Fact]
    public async Task DocDownPdfRendering_Render_HigherDpi_ProducesLargerPage()
    {
        // Arrange: the same document rendered at two different DPIs
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", RenderingFixtures.SimpleText());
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
    ///     Proves a rendered page shows the page's visible area: its crop box limited to its media box.
    /// </summary>
    /// <remarks>
    ///     At 72 DPI one point is one pixel. The fixture's media box, its crop box as written, and
    ///     their overlap all differ in both dimensions, so the written page can only have the overlap's
    ///     size when the visible area is what was rendered.
    /// </remarks>
    [Fact]
    public async Task DocDownPdfRendering_Render_CroppedPage_RendersVisibleAreaOnly()
    {
        // Arrange: a page whose crop box is smaller than, and partly outside, its media box
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "cropped.pdf", RenderingFixtures.CroppedPage());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();
        options.PageRenderDpi = 72;

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the page image has exactly the visible area's size
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var (width, height) = Png.ReadDimensions(
            await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0001.png"), Ct));
        Assert.Equal(RenderingFixtures.CroppedVisibleWidth, width);
        Assert.Equal(RenderingFixtures.CroppedVisibleHeight, height);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a page too wide for the image size limit at the requested DPI is still rendered,
    ///     within the limit, and counted as a page rendered at reduced resolution.
    /// </summary>
    [Fact]
    public async Task DocDownPdfRendering_Extract_OversizedPage_RendersWithinSurfaceLimitAndCountsIt()
    {
        // Arrange: a 200-inch-wide page, which would be 30,000 pixels wide at the default 150 DPI
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "wide.pdf", RenderingFixtures.WidePage());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: the page was written within the limit, with no note, and counted in the summary
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var (width, _) = Png.ReadDimensions(
            await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0001.png"), Ct));
        Assert.Equal(8000, width);
        var summary = await ReadSummaryAsync(scratch);
        Assert.Contains("1 page rendered at reduced resolution", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an ordinary page at the maximum DPI is rendered at the largest DPI that fits rather
    ///     than failing.
    /// </summary>
    /// <remarks>
    ///     The 10-by-1-inch strip would be 12,000 pixels wide at 1200 DPI; the largest whole DPI that
    ///     fits is 819, giving 8,190 by 819 pixels. A short page keeps the render small in memory.
    /// </remarks>
    [Fact]
    public async Task DocDownPdfRendering_Extract_PageAtMaximumDpi_RendersAtReducedResolution()
    {
        // Arrange: the strip page at the top of the documented DPI range
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "strip.pdf", RenderingFixtures.StripPage());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();
        options.PageRenderDpi = 1200;

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: rendered at 819 DPI, within the limit, with no note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var (width, height) = Png.ReadDimensions(
            await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0001.png"), Ct));
        Assert.Equal(8190, width);
        Assert.Equal(819, height);
        var summary = await ReadSummaryAsync(scratch);
        Assert.Contains("1 page rendered at reduced resolution", summary, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a document whose first page draws images with self-referencing color spaces is produced
    ///     normally: that page is noted with the fixed reason and not rendered, and the ordinary page is rendered.
    /// </summary>
    /// <remarks>
    ///     The managed extraction also refuses both images; page rendering then refuses page 1 before it
    ///     reaches the rasterizer. A walk without a bound would end the test process.
    /// </remarks>
    [Fact]
    public async Task DocDownPdfRendering_Extract_SelfReferencingColorSpaces_NotesPagesAndRendersTheRest()
    {
        // Arrange: page 1 draws an image with a self-referencing ICC alternate and one with a self-referencing
        // indexed base; page 2 is ordinary text
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "cycles.pdf", ColorSpaceCyclePdf.SelfReferencingColorSpaces());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderingOptions(), Ct);

        // Assert: produced, page 1 noted and not rendered, page 2 rendered, and both images noted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => string.Equals(
                "Page 1 could not be rasterized: the page has a color space that refers to itself.",
                note.Message,
                StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Join(scratch, "pages", "page0001.png")));
        Assert.True(File.Exists(Path.Join(scratch, "pages", "page0002.png")));
        Assert.Contains(
            result.Notes,
            note => note.Message.Contains("(a color space that refers to itself): 2", StringComparison.Ordinal));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves pages whose boxes leave nothing to draw as written — an empty media box, an empty crop
    ///     box, a crop box outside the media box — are all rendered at the size readers show them, with no note.
    /// </summary>
    [Fact]
    public async Task DocDownPdfRendering_Extract_EmptyPageBoxes_RendersFallbackSizesWithoutNote()
    {
        // Arrange: three pages with an empty media box, an empty crop box, and a disjoint crop box
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "empty-boxes.pdf", RenderingFixtures.EmptyPageBoxes());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderingOptions();
        options.PageRenderDpi = 72;

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: all three pages written, at US Letter and at the media box size, and no rasterization note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal(3, result.PagePaths.Count);
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("rasterized", StringComparison.Ordinal));
        Assert.Equal(
            (RenderingFixtures.UsLetterWidth, RenderingFixtures.UsLetterHeight),
            Png.ReadDimensions(await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0001.png"), Ct)));
        Assert.Equal(
            (RenderingFixtures.FallbackMediaWidth, RenderingFixtures.FallbackMediaHeight),
            Png.ReadDimensions(await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0002.png"), Ct)));
        Assert.Equal(
            (RenderingFixtures.FallbackMediaWidth, RenderingFixtures.FallbackMediaHeight),
            Png.ReadDimensions(await File.ReadAllBytesAsync(Path.Join(scratch, "pages", "page0003.png"), Ct)));
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Builds an engine with the managed PDF backend and the rendering backend registered.
    /// </summary>
    /// <returns>A configured engine.</returns>
    /// <remarks>Registers through the public extensions so every test also exercises the seams a host uses.</remarks>
    private static DocDownEngine BuildEngine() => new DocDownBuilder().AddPdf().AddPdfRendering().Build();

    /// <summary>
    ///     Creates options that request rendered pages.
    /// </summary>
    /// <returns>An options instance with rendering enabled.</returns>
    /// <remarks>Page images carry no timestamp, so repeated renders are directly byte-comparable.</remarks>
    private static ExtractionOptions RenderingOptions() => new() { RenderPages = true };

    /// <summary>
    ///     Creates default options, with rendering off.
    /// </summary>
    /// <returns>A default options instance.</returns>
    /// <remarks>Used by the base-backend selection scenario, which must not request rendered pages.</remarks>
    private static ExtractionOptions FixedOptions() => new();

    /// <summary>
    ///     Reads a scratch folder's summary with every run of whitespace collapsed to one space.
    /// </summary>
    /// <param name="scratch">The scratch folder the extraction wrote.</param>
    /// <returns>The summary text on one logical line.</returns>
    /// <remarks>The summary wraps long lines, so a phrase is matched against the text with its line breaks collapsed.</remarks>
    private static async Task<string> ReadSummaryAsync(string scratch) =>
        Regex.Replace(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct), @"\s+", " ");

    /// <summary>
    ///     Materializes a generated fixture as a file on disk.
    /// </summary>
    /// <param name="temp">The owning temporary folder.</param>
    /// <param name="name">The file name, whose extension drives format detection.</param>
    /// <param name="bytes">The generated document bytes.</param>
    /// <returns>The absolute path of the written file.</returns>
    /// <remarks>The name ends in <c>.pdf</c> because detection trusts the file extension.</remarks>
    private static string WriteFixture(TempScratch temp, string name, byte[] bytes)
    {
        var path = Path.Join(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
