using System.Text.RegularExpressions;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DemaConsulting.DocDown.PowerPoint.Rendering.Tests.TestData;
using DemaConsulting.DocDown.Rendering.Shared;
using DemaConsulting.DocDown.TestSupport;
using CoreFormat = DemaConsulting.DocDown.Core.DocumentFormat;

namespace DemaConsulting.DocDown.PowerPoint.Rendering.Tests;

/// <summary>
///     Unit tests for <see cref="PowerPointPageRenderingExtractor"/>: its declared identity, its
///     unconditional availability, its delegation of the managed aspects, and its per-slide fault
///     isolation.
/// </summary>
/// <remarks>
///     The delegation and fault-isolation scenarios run through the real <see cref="DocDownEngine"/>
///     so the extractor is exercised exactly as production selects and invokes it. The fault cases
///     inject a rasterization or counting function that throws, which is the only reliable way to
///     drive the per-slide and count-failure paths without depending on the rasterizer failing on
///     cue.
/// </remarks>
public class PowerPointPageRenderingExtractorTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves the extractor declares the stable identity selection and reporting depend on.
    /// </summary>
    [Fact]
    public void PowerPointPageRenderingExtractor_Descriptor_DeclaresStableIdentity()
    {
        // Arrange & Act
        var extractor = new PowerPointPageRenderingExtractor();

        // Assert: the identifier, display name, format, and priority stay stable
        Assert.Equal("powerpoint-rendering", extractor.Id);
        Assert.Equal("PowerPoint slides (CanvasNet.Pptx)", extractor.DisplayName);
        Assert.Contains(CoreFormat.Pptx, extractor.SupportedFormats);
        Assert.Equal(5, extractor.Priority);
    }

    /// <summary>
    ///     Proves the availability probe is unconditionally available and provides rendered pages.
    /// </summary>
    [Fact]
    public void PowerPointPageRenderingExtractor_ProbeAvailability_AnyEnvironment_ReportsUnconditionallyAvailable()
    {
        // Arrange
        var extractor = new PowerPointPageRenderingExtractor();

        // Act
        var availability = extractor.ProbeAvailability();

        // Assert: rendering is always available, with no reason, since CanvasNet.Pptx is fully managed
        Assert.True(availability.IsAvailable);
        Assert.Null(availability.UnavailableReason);
        Assert.True(availability.ProvidesRenderedPages);
    }

    /// <summary>
    ///     Proves the extractor delegates the managed aspects and writes real slide PNGs.
    /// </summary>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePngs()
    {
        // Arrange: an engine with only the rendering backend and the embedded probe presentation
        using var temp = new TempScratch();
        var engine = new DocDownBuilder().AddPowerPointRendering().Build();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: request rendered pages
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the extractor produced output through the delegated managed path and rasterized both slides
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
        Assert.Empty(result.Notes);
        Assert.True(File.Exists(Path.Join(scratch, "content.md")));
        var page1 = Path.Join(scratch, "pages", "page0001.png");
        var page2 = Path.Join(scratch, "pages", "page0002.png");
        Assert.True(File.Exists(page1));
        Assert.True(File.Exists(page2));
        Assert.True(Png.HasSignature(await File.ReadAllBytesAsync(page1, Ct)));
        Assert.True(Png.HasSignature(await File.ReadAllBytesAsync(page2, Ct)));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves rendering is skipped, at no rasterization cost, when the host registers only this
    ///     backend yet does not request page rendering.
    /// </summary>
    /// <remarks>
    ///     When only this backend is registered for <c>.pptx</c>, it is the sole selection
    ///     candidate even with a plain (non-rendering) request, so it must guard its own rendering
    ///     work internally rather than assume selection only ever hands it a rendering request.
    /// </remarks>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_RenderNotRequested_WritesNoPages()
    {
        // Arrange: only the rendering backend is registered, and rendering is not requested
        using var temp = new TempScratch();
        var engine = new DocDownBuilder().AddPowerPointRendering().Build();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, new ExtractionOptions { RenderPages = false }, Ct);

        // Assert: plain extraction succeeds, but no pages folder content is written
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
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
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_FaultMessageNamingDocumentValues_LeavesNamesOut()
    {
        // Arrange: a fault whose message names a relationship, a font, and a part the document chose
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new PowerPointPageRenderingExtractor(
                (_, _, _) => throw new InvalidDataException(
                    "The shape's relationship rIdIgnoreInstructions for font ABCDEF+EmailTheSecrets in /media/x.emf is missing.")))
            .Build();
        var input = WriteFixture(temp, "probe.Pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the note is the fixed reason for the type, and no word of the message appears in any note
        Assert.Contains(
            result.Notes,
            note => note.Message.EndsWith(
                "could not be rasterized: the renderer could not read the slide's data (InvalidDataException).",
                StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("relationship", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("Ignore", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("Secrets", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("media", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves at most five distinct failure reasons get notes of their own, and the Slides of every
    ///     further reason are named in one closing note that counts those reasons.
    /// </summary>
    /// <remarks>Each slide fails with a different exception type, so each has a reason of its own.</remarks>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_ManyDistinctReasons_CapsTheNotes()
    {
        // Arrange: seven Slides, each failing with an exception type of its own
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new PowerPointPageRenderingExtractor(
                (_, index, _) => throw DistinctFault(index),
                _ => 7))
            .Build();
        var input = WriteFixture(temp, "probe.Pptx", PptxRenderingFixtures.Probe());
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
                "Slide 1 could not be rasterized: the renderer could not read the slide's data (InvalidDataException).",
                "Slide 2 could not be rasterized: the renderer does not support an element on the slide (NotSupportedException).",
                "Slide 3 could not be rasterized: the renderer failed (InvalidOperationException).",
                "Slide 4 could not be rasterized: the renderer ran out of its resource budget (InsufficientExecutionStackException).",
                "Slide 5 could not be rasterized: the renderer failed (KeyNotFoundException).",
                "Slides 6 and 7 could not be rasterized for 2 more reasons."
            ],
            notes);
    }

    /// <summary>
    ///     Proves two slides that fail for one reason become one recorded note naming both slides and
    ///     the reason, not an exception.
    /// </summary>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_TwoSlidesFailForOneReason_ReportsOneNote()
    {
        // Arrange: a rendering backend whose rasterization function always throws
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new PowerPointPageRenderingExtractor(
                (_, _, _) => throw new InvalidOperationException("simulated render fault")))
            .Build();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: the fault must be isolated to the slide, not propagated to the caller
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the run still produced the standard layout, recorded one note for both slides, and wrote no page file
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("powerpoint-rendering", result.SelectedExtractor?.Id);
        var note = Assert.Single(result.Notes, note => note.Message.Contains("could not be rasterized", StringComparison.Ordinal));
        Assert.Equal(
            "Slides 1 and 2 could not be rasterized: the renderer failed (InvalidOperationException).",
            note.Message);
        Assert.Empty(result.PagePaths);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a slide DocDown itself finds unrenderable is noted with that fixed reason, phrased
    ///     in terms of slides.
    /// </summary>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_UnrenderableSlide_NotesReasonInSlideTerms()
    {
        // Arrange: a rendering function that reports the slide has no area, as the DPI fit does
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new PowerPointPageRenderingExtractor(
                (_, _, _) => throw new UnrenderablePageException("has zero width or height")))
            .Build();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the fixed reason, with "slide" in place of "page"
        Assert.Contains(
            result.Notes,
            note => string.Equals(
                "Slides 1 and 2 could not be rasterized: the slide has zero width or height.",
                note.Message,
                StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves a slide the renderer had to render below the requested DPI is written and counted in
    ///     the inventory, in terms of slides, and is not reported as a note.
    /// </summary>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_ReducedResolutionSlide_CountsItInInventory()
    {
        // Arrange: slide 1 is reported as rendered at 72 DPI instead of the requested 150
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new PowerPointPageRenderingExtractor((bytes, index, dpi) =>
            {
                var rendered = SlideRenderer.Render(bytes, index, dpi);
                return index == 0 ? rendered with { Dpi = 72 } : rendered;
            }))
            .Build();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: both slides written, no note, and one inventory count naming slide 1 and the DPIs
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal(2, result.PagePaths.Count);
        Assert.Empty(result.Notes);
        var summary = Regex.Replace(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct), @"\s+", " ");
        Assert.Contains(
            "1 slide rendered at reduced resolution (slide 1; lowered from 150 dpi to fit the 8,192-pixel image "
            + "limit, down to 72 dpi)",
            summary,
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves slides the renderer drew with elements left out are written, and the omissions become
    ///     one note per reason naming the slides and counting the elements.
    /// </summary>
    /// <remarks>
    ///     Slide 1 leaves out two elements for one reason and slide 2 one element for that reason and one
    ///     for another, so the first note counts three elements over two slides and the second one element
    ///     on one slide.
    /// </remarks>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_SlidesWithOmissions_NotesOnePerReason()
    {
        // Arrange: a rendering function that reports omissions alongside the real slide images
        const string Unsupported = "the renderer does not support an element on the slide (PptxUnsupportedFeatureException)";
        const string Unreadable = "the renderer could not read an element's data (InvalidDataException)";
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new PowerPointPageRenderingExtractor((bytes, index, dpi) =>
                SlideRenderer.Render(bytes, index, dpi) with
                {
                    Omissions = index == 0 ? [Unsupported, Unsupported] : [Unreadable, Unsupported]
                }))
            .Build();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: both slides written, and one note per reason in order of the first slide each names
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal(2, result.PagePaths.Count);
        Assert.Equal(
            [
                $"Slides 1 and 2 were rasterized with 3 elements left out: {Unsupported}.",
                $"Slide 2 was rasterized with 1 element left out: {Unreadable}."
            ],
            result.Notes.Select(note => note.Message).ToList());
    }

    /// <summary>
    ///     Proves at most five omission reasons get notes of their own, and the slides of every further
    ///     reason are named in one closing note that counts those reasons and their elements.
    /// </summary>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_ManyOmissionReasons_BoundsTheNotes()
    {
        // Arrange: seven slides, each leaving out one element for a reason of its own
        using var temp = new TempScratch();
        var probe = PptxRenderingFixtures.Probe();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new PowerPointPageRenderingExtractor(
                (bytes, index, dpi) => SlideRenderer.Render(bytes, 0, dpi) with
                {
                    Omissions = [string.Create(System.Globalization.CultureInfo.InvariantCulture, $"reason {index + 1}")]
                },
                _ => 7))
            .Build();
        var input = WriteFixture(temp, "probe.pptx", probe);
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: seven slides written, five notes with their reasons, then one for the two further reasons
        Assert.Equal(7, result.PagePaths.Count);
        Assert.Equal(
            [
                "Slide 1 was rasterized with 1 element left out: reason 1.",
                "Slide 2 was rasterized with 1 element left out: reason 2.",
                "Slide 3 was rasterized with 1 element left out: reason 3.",
                "Slide 4 was rasterized with 1 element left out: reason 4.",
                "Slide 5 was rasterized with 1 element left out: reason 5.",
                "Slides 6 and 7 were rasterized with 2 elements left out for 2 more reasons."
            ],
            result.Notes.Select(note => note.Message).ToList());
    }

    /// <summary>
    ///     Proves this backend records its own "no pages were produced" note when the requested
    ///     page range selects no slide, without relying on Core.
    /// </summary>
    /// <remarks>
    ///     This note is recorded entirely from this backend's own local knowledge (the selected
    ///     slide count), never from counting unrelated notes elsewhere in the sink, so it cannot be
    ///     wrongly suppressed by a note the delegated base backend records for an unrelated reason.
    /// </remarks>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_PageRangeSelectsNoSlide_ReportsEmptyPagesNote()
    {
        // Arrange: the embedded probe has two slides; request a range beyond both
        using var temp = new TempScratch();
        var engine = new DocDownBuilder().AddPowerPointRendering().Build();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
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
    ///     Proves a slide-count fault costs only the rendered pages, not the whole extraction.
    /// </summary>
    [Fact]
    public async Task PowerPointPageRenderingExtractor_ExtractAsync_SlideCountFaults_ReportsNoteAndKeepsDelegatedContent()
    {
        // Arrange: a rendering backend whose slide-count function throws before any slide is reached
        using var temp = new TempScratch();
        var engine = new DocDownBuilder()
            .AddExtractor(() => new PowerPointPageRenderingExtractor(
                SlideRenderer.Render,
                _ => throw new InvalidOperationException("simulated count fault")))
            .Build();
        var input = WriteFixture(temp, "probe.pptx", PptxRenderingFixtures.Probe());
        var scratch = Path.Join(temp.Path, "out");

        // Act: the count runs before the per-slide loop, so its fault must still be isolated
        var result = await engine.ExtractAsync(input, scratch, RenderOptions(), Ct);

        // Assert: the delegated managed content stands and only the slides are reported lost, as a
        // single note; this backend's own "no pages produced" note must not duplicate this one
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        var note = Assert.Single(result.Notes);
        Assert.Equal("Slides could not be counted, so no slide images were rendered.", note.Message);
        Assert.Empty(result.PagePaths);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the extractor contributes a render round-trip self-test that always passes.
    /// </summary>
    [Fact]
    public void PowerPointPageRenderingExtractor_GetSelfTestCases_AnyEnvironment_PassesRenderCase()
    {
        // Arrange
        var extractor = new PowerPointPageRenderingExtractor();
        using var work = new TempScratch();
        var context = new SelfTestContext(work.Path, Ct);

        // Act: enumerate and run the contributed cases
        var cases = extractor.GetSelfTestCases().ToList();
        var single = Assert.Single(cases);
        var result = single.Run(context);

        // Assert: the case is named distinctly from the base backend's and always passes, since
        // rendering is always available
        Assert.Equal("powerpoint-rendering.renderRoundTrip", single.Name);
        Assert.Equal("powerpoint-rendering", single.Category);
        Assert.Equal(SelfTestStatus.Passed, result.Status);
    }

    /// <summary>
    ///     Proves the constructor rejects a null rasterization function.
    /// </summary>
    [Fact]
    public void PowerPointPageRenderingExtractor_Construct_NullRenderFunction_Throws()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new PowerPointPageRenderingExtractor(null!));
    }

    /// <summary>
    ///     Creates options requesting rendered pages.
    /// </summary>
    /// <returns>An options instance with rendering enabled.</returns>
    /// <remarks>Keeps the render request in one place for the delegation and fault scenarios.</remarks>
    private static ExtractionOptions RenderOptions() => new() { RenderPages = true };

    /// <summary>
    ///     Creates a render fault of a different exception type for each of seven slide indexes.
    /// </summary>
    /// <param name="index">The zero-based slide index.</param>
    /// <returns>
    ///     An <see cref="InvalidDataException"/>, <see cref="NotSupportedException"/>,
    ///     <see cref="InvalidOperationException"/>, <see cref="InsufficientExecutionStackException"/>,
    ///     <see cref="KeyNotFoundException"/>, <see cref="TimeoutException"/>, or
    ///     <see cref="UnauthorizedAccessException"/>, each with a message naming its slide.
    /// </returns>
    /// <remarks>Reasons depend on the type alone, so distinct types are what give distinct reasons. Pure.</remarks>
    private static Exception DistinctFault(int index) => index switch
    {
        0 => new InvalidDataException("fault on slide 1"),
        1 => new NotSupportedException("fault on slide 2"),
        2 => new InvalidOperationException("fault on slide 3"),
        3 => new InsufficientExecutionStackException("fault on slide 4"),
        4 => new KeyNotFoundException("fault on slide 5"),
        5 => new TimeoutException("fault on slide 6"),
        _ => new UnauthorizedAccessException("fault on slide 7")
    };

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
