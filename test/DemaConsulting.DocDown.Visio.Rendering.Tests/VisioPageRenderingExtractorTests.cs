using System.Text.RegularExpressions;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Rendering.Shared;
using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Visio.Rendering.Tests.TestData;
using CoreFormat = DemaConsulting.DocDown.Core.DocumentFormat;

namespace DemaConsulting.DocDown.Visio.Rendering.Tests;

/// <summary>
///     Unit tests for <see cref="VisioPageRenderingExtractor"/>: its declared identity, its
///     unconditional availability, its delegation of the managed aspects, and its per-page fault
///     isolation.
/// </summary>
/// <remarks>
///     The delegation and fault-isolation scenarios run through the real <see cref="DocDownEngine"/>
///     so the extractor is exercised exactly as production selects and invokes it. The fault cases
///     inject a rasterization or counting function that throws, which is the only reliable way to
///     drive the per-page and count-failure paths without depending on the rasterizer failing on
///     cue.
/// </remarks>
public class VisioPageRenderingExtractorTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves the extractor declares the stable identity selection and reporting depend on.
    /// </summary>
    [Fact]
    public void VisioPageRenderingExtractor_Descriptor_DeclaresStableIdentity()
    {
        // Arrange & Act
        var extractor = new VisioPageRenderingExtractor();

        // Assert: the identifier, display name, formats, and priority stay stable
        Assert.Equal("visio-rendering", extractor.Id);
        Assert.Equal("Visio pages (CanvasNet.Vsdx)", extractor.DisplayName);
        Assert.Contains(CoreFormat.Vsdx, extractor.SupportedFormats);
        Assert.Contains(CoreFormat.Vsdm, extractor.SupportedFormats);
        Assert.Equal(5, extractor.Priority);
    }

    /// <summary>
    ///     Proves the availability probe is unconditionally available and provides rendered pages.
    /// </summary>
    [Fact]
    public void VisioPageRenderingExtractor_ProbeAvailability_AnyEnvironment_ReportsUnconditionallyAvailable()
    {
        // Arrange
        var extractor = new VisioPageRenderingExtractor();

        // Act
        var availability = extractor.ProbeAvailability();

        // Assert: rendering is always available, with no reason, since CanvasNet.Vsdx is fully managed
        Assert.True(availability.IsAvailable);
        Assert.Null(availability.UnavailableReason);
        Assert.True(availability.ProvidesRenderedPages);
    }

    /// <summary>
    ///     Proves the extractor delegates the managed aspects and writes a real page PNG.
    /// </summary>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePng()
    {
        // Arrange: an engine with only the rendering backend and the embedded probe drawing
        using var temp = new TempScratch();
        var engine = new DocDownBuilder().AddVisioRendering().Build();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: request rendered pages
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the extractor produced output through the delegated managed path and rasterized the page
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-rendering", result.SelectedExtractor?.Id);
        Assert.Empty(result.Notes);
        Assert.True(File.Exists(Path.Join(scratch, "content.md")));
        var page1 = Path.Join(scratch, "pages", "page0001.png");
        Assert.True(File.Exists(page1));
        Assert.True(Png.HasSignature(await File.ReadAllBytesAsync(page1, Ct)));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves rendering is skipped, at no rasterization cost, when the host registers only this
    ///     backend yet does not request page rendering.
    /// </summary>
    /// <remarks>
    ///     When only this backend is registered for <c>.vsdx</c>, it is the sole selection
    ///     candidate even with a plain (non-rendering) request, so it must guard its own rendering
    ///     work internally rather than assume selection only ever hands it a rendering request.
    /// </remarks>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_RenderNotRequested_WritesNoPages()
    {
        // Arrange: only the rendering backend is registered, and rendering is not requested
        using var temp = new TempScratch();
        var engine = new DocDownBuilder().AddVisioRendering().Build();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = false }, Ct);

        // Assert: plain extraction succeeds, but no pages folder content is written
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-rendering", result.SelectedExtractor?.Id);
        Assert.Empty(result.Notes);
        Assert.Empty(result.PagePaths);
        Assert.True(File.Exists(Path.Join(scratch, "content.md")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves names and identifiers the document chose, and every other word of the renderer's
    ///     message, possessives included, reach no note.
    /// </summary>
    /// <remarks>
    ///     A renderer names the item that failed by the name the document gave it, unquoted, so its
    ///     message is a channel for planted text; the note states a fixed reason for the exception's
    ///     type instead.
    /// </remarks>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_FaultMessageNamingDocumentValues_LeavesNamesOut()
    {
        // Arrange: a fault whose message names a relationship, a font, and a part the document chose
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new VisioPageRenderingExtractor(
                (_, _, _) => throw new InvalidDataException(
                    "The shape's relationship rIdIgnoreInstructions for font ABCDEF+EmailTheSecrets in /media/x.emf is missing.")))
            .Build();
        var input = WriteFixture(temp, "probe.Vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the note is the fixed reason for the type, and no word of the message appears in any note
        Assert.Contains(
            result.Notes,
            note => note.Message.EndsWith(
                "could not be rasterized: the renderer could not read the page's data (InvalidDataException).",
                StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("relationship", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("Ignore", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("Secrets", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("media", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves at most five distinct failure reasons get notes of their own, and the Pages of every
    ///     further reason are named in one closing note that counts those reasons.
    /// </summary>
    /// <remarks>Each page fails with a different exception type, so each has a reason of its own.</remarks>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_ManyDistinctReasons_CapsTheNotes()
    {
        // Arrange: seven Pages, each failing with an exception type of its own
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new VisioPageRenderingExtractor(
                (_, index, _) => throw DistinctFault(index),
                _ => 7))
            .Build();
        var input = WriteFixture(temp, "probe.Vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: five notes with their reasons, then one note for the two further reasons
        var notes = result.Notes
            .Where(note => note.Message.Contains("could not be rasterized", StringComparison.Ordinal))
            .Select(note => note.Message)
            .ToList();
        Assert.Equal(
            [
                "Page 1 could not be rasterized: the renderer could not read the page's data (InvalidDataException).",
                "Page 2 could not be rasterized: the renderer does not support an element on the page (NotSupportedException).",
                "Page 3 could not be rasterized: the renderer failed (InvalidOperationException).",
                "Page 4 could not be rasterized: the renderer ran out of its resource budget (InsufficientExecutionStackException).",
                "Page 5 could not be rasterized: the renderer failed (KeyNotFoundException).",
                "Pages 6 and 7 could not be rasterized for 2 more reasons."
            ],
            notes);
    }

    /// <summary>
    ///     Proves a page whose rasterization faults becomes a recorded note naming the page and the
    ///     renderer's reason, not an exception.
    /// </summary>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_PageRenderFault_NoteNamesPageAndReason()
    {
        // Arrange: a rendering backend whose rasterization function always throws
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new VisioPageRenderingExtractor(
                (_, _, _) => throw new InvalidOperationException("simulated render fault")))
            .Build();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: the fault must be isolated to the page, not propagated to the caller
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the run still produced the standard layout, recorded the page's note with its reason, and wrote no page file
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-rendering", result.SelectedExtractor?.Id);
        Assert.Contains(
            result.Notes,
            note => string.Equals(
                "Page 1 could not be rasterized: the renderer failed (InvalidOperationException).",
                note.Message,
                StringComparison.Ordinal));
        Assert.Empty(result.PagePaths);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a page the renderer had to render below the requested DPI is written and counted in
    ///     the inventory, and is not reported as a note.
    /// </summary>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_ReducedResolutionPage_CountsItInInventory()
    {
        // Arrange: the page is reported as rendered at 72 DPI instead of the requested 150
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new VisioPageRenderingExtractor(
                (bytes, index, dpi) => PageRenderer.Render(bytes, index, dpi) with { Dpi = 72 }))
            .Build();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the page written, no note, and one inventory count naming page 1 and the DPIs
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Single(result.PagePaths);
        Assert.Empty(result.Notes);
        var summary = Regex.Replace(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct), @"\s+", " ");
        Assert.Contains(
            "1 page rendered at reduced resolution (page 1; lowered from 150 dpi to fit the 8,192-pixel image "
            + "limit, down to 72 dpi)",
            summary,
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves this backend records its own "no pages were produced" note when the requested
    ///     page range selects no page, without relying on Core.
    /// </summary>
    /// <remarks>
    ///     This note is recorded entirely from this backend's own local knowledge (the selected
    ///     page count), never from counting unrelated notes elsewhere in the sink, so it cannot be
    ///     wrongly suppressed by a note the delegated base backend records for an unrelated reason.
    /// </remarks>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_PageRangeSelectsNoPage_ReportsEmptyPagesNote()
    {
        // Arrange: the embedded probe has a single page; request a range beyond it
        using var temp = new TempScratch();
        var engine = new DocDownBuilder().AddVisioRendering().Build();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");
        var options = RenderOptions();
        options.Pages = new PageRange(5, 6);

        // Act
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: a single note explains the empty outcome and no page file was written
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var note = Assert.Single(result.Notes);
        Assert.Equal(
            "Page rendering was requested and a renderer was available, but no pages were produced.",
            note.Message);
        Assert.Empty(result.PagePaths);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a page-count fault costs only the rendered pages, not the whole extraction.
    /// </summary>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_PageCountFaults_ReportsNoteAndKeepsDelegatedContent()
    {
        // Arrange: a rendering backend whose page-count function throws before any page is reached
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new VisioPageRenderingExtractor(
                PageRenderer.Render,
                _ => throw new InvalidOperationException("simulated count fault")))
            .Build();
        var input = WriteFixture(temp, "probe.vsdx", VsdxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: the count runs before the per-page loop, so its fault must still be isolated
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the delegated managed content stands and only the pages are reported lost, as a
        // single note; this backend's own "no pages produced" note must not duplicate this one
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        var note = Assert.Single(result.Notes);
        Assert.Equal("Pages could not be counted, so no page images were rendered.", note.Message);
        Assert.Empty(result.PagePaths);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a corrupt drawing is reported as unreadable with the full layout, and that no page
    ///     rasterization is ever attempted for it.
    /// </summary>
    /// <remarks>
    ///     The delegated managed backend faults on a corrupt package and Core converts that into an
    ///     unreadable result; this backend must not mask it as <c>Produced</c> or render over it. The
    ///     recording render function proves rasterization was never reached.
    /// </remarks>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_CorruptPackage_ReturnsUnreadableWithoutRendering()
    {
        // Arrange: a rendering backend with a counting render function, and non-package bytes
        using var temp = new TempScratch();
        var renderCalls = 0;
        var engine = new DocDownBuilder()
            .AddExtractor(() => new VisioPageRenderingExtractor((_, _, _) =>
            {
                renderCalls++;
                return new RenderedPage([], 96);
            }))
            .Build();
        var input = WriteFixture(temp, "corrupt.vsdx", "this is not a zip package"u8.ToArray());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: unreadable with an explanation, the layout still written, and nothing rendered
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.False(string.IsNullOrWhiteSpace(result.Failure.Explanation));
        Assert.Equal(0, renderCalls);
        Assert.Empty(result.PagePaths);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an already-canceled token propagates as <see cref="OperationCanceledException"/>
    ///     rather than becoming an unreadable result, and no page is rendered.
    /// </summary>
    [Fact]
    public async Task VisioPageRenderingExtractor_ExtractAsync_Cancelled_Propagates()
    {
        // Arrange: a valid drawing, a counting render function, and a token that is already canceled
        var renderCalls = 0;
        var extractor = new VisioPageRenderingExtractor((_, _, _) =>
        {
            renderCalls++;
            return new RenderedPage([], 96);
        });
        var sink = new RecordingSink();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var context = new StubExtractionContext(RenderOptions(), sink, cancellation.Token);
        using var stream = new MemoryStream(VsdxRenderingFixtures.Probe());
        var source = DocumentSource.FromStream(stream, "probe.vsdx");

        // Act & Assert: the cancellation reaches the caller and rasterization never ran
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await extractor.ExtractAsync(source, context));
        Assert.Equal(0, renderCalls);
    }

    /// <summary>
    ///     Proves the extractor contributes a render round-trip self-test that always passes.
    /// </summary>
    [Fact]
    public void VisioPageRenderingExtractor_GetSelfTestCases_AnyEnvironment_PassesRenderCase()
    {
        // Arrange
        var extractor = new VisioPageRenderingExtractor();
        using var work = new TempScratch();
        var context = new SelfTestContext(work.Path, Ct);

        // Act: enumerate and run the contributed cases
        var cases = extractor.GetSelfTestCases().ToList();
        var single = Assert.Single(cases);
        var result = single.Run(context);

        // Assert: the case is named distinctly from the base backend's and always passes, since
        // rendering is always available
        Assert.Equal("visio-rendering.renderRoundTrip", single.Name);
        Assert.Equal("visio-rendering", single.Category);
        Assert.Equal(SelfTestStatus.Passed, result.Status);
    }

    /// <summary>
    ///     Proves the constructor rejects a null rasterization function.
    /// </summary>
    [Fact]
    public void VisioPageRenderingExtractor_Construct_NullRenderFunction_Throws()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new VisioPageRenderingExtractor(null!));
    }

    /// <summary>
    ///     Creates options requesting rendered pages.
    /// </summary>
    /// <returns>An options instance with rendering enabled.</returns>
    /// <remarks>Keeps the render request in one place for the delegation and fault scenarios.</remarks>
    private static ExtractionOptions RenderOptions() => new() { RenderPages = true };

    /// <summary>
    ///     Creates a render fault of a different exception type for each of seven page indexes.
    /// </summary>
    /// <param name="index">The zero-based page index.</param>
    /// <returns>
    ///     An <see cref="InvalidDataException"/>, <see cref="NotSupportedException"/>,
    ///     <see cref="InvalidOperationException"/>, <see cref="InsufficientExecutionStackException"/>,
    ///     <see cref="KeyNotFoundException"/>, <see cref="TimeoutException"/>, or
    ///     <see cref="UnauthorizedAccessException"/>, each with a message naming its page.
    /// </returns>
    /// <remarks>Reasons depend on the type alone, so distinct types are what give distinct reasons. Pure.</remarks>
    private static Exception DistinctFault(int index) => index switch
    {
        0 => new InvalidDataException("fault on page 1"),
        1 => new NotSupportedException("fault on page 2"),
        2 => new InvalidOperationException("fault on page 3"),
        3 => new InsufficientExecutionStackException("fault on page 4"),
        4 => new KeyNotFoundException("fault on page 5"),
        5 => new TimeoutException("fault on page 6"),
        _ => new UnauthorizedAccessException("fault on page 7")
    };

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
