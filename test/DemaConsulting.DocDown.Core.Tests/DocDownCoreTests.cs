using System.Text.Json;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Core.Tests;

/// <summary>
///     System-level integration tests for the DemaConsulting.DocDown.Core extraction system, driven end to end
///     through <see cref="DocDownEngine"/> with synthetic stub backends.
/// </summary>
public class DocDownCoreTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a successful text extraction produces the standard layout.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_TextDocument_ProducesContractLayout()
    {
        // Arrange: a plain-text input document and an available text backend
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Available("text", [DocumentFormat.Text]));
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction into a fresh scratch folder
        var result = await engine.ExtractAsync(temp.CreateFile("document.txt", "hello world"), scratch, FixedOptions(), Ct);

        // Assert: the layout is produced with no failure and the root artifacts exist
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        Assert.True(File.Exists(Path.Join(scratch, "content.md")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a detected docx document with no Word backend fails honestly, naming the Word package.
    /// </summary>
    [Fact]
    public async Task DocDownCore_ExtractAsync_DocxWithoutWordBackend_FailsHonestlyNamingThePackage()
    {
        // Arrange: only a text backend is registered, and the input is named as a Word document
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Available("text", [DocumentFormat.Text]));
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction against the detected docx format
        var result = await engine.ExtractAsync(
            temp.CreateFile("report.docx", "arbitrary bytes that are not a real package"),
            scratch,
            FixedOptions(),
            Ct);

        // Assert: the unreadable failure names the format and its providing package
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains("docx", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.Contains("DemaConsulting.DocDown.Office", result.Failure.Explanation, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);

        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(scratch, "manifest.json"), Ct));
        var source = manifest.RootElement.GetProperty("source");
        Assert.Equal("docx", source.GetProperty("format").GetString());
        Assert.Equal("extension", source.GetProperty("detectionBasis").GetString());
    }

    /// <summary>
    ///     Proves a legacy binary <c>.doc</c> input fails with the fixed unsupported-format wording.
    /// </summary>
    [Fact]
    public async Task DocDownCore_ExtractAsync_DocWithoutWordBackend_FailsNoExtractorNamingLegacyFormat()
    {
        // Arrange: only a text backend is registered, and the input is named as a legacy Word document
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Available("text", [DocumentFormat.Text]));
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction against the detected legacy format
        var result = await engine.ExtractAsync(
            temp.CreateFile("report.doc", "arbitrary bytes that are not a real document"),
            scratch,
            FixedOptions(),
            Ct);

        // Assert: the failure states the legacy-binary fact and names no package
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            "DocDown does not support the legacy binary Office formats",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        Assert.DoesNotContain("DemaConsulting.DocDown.Office", result.Failure.Explanation, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an unavailable backend's reason appears verbatim in the summary when it is the only option.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_BackendUnavailable_ReasonAppearsInSummary()
    {
        // Arrange: the single text backend is unavailable with a distinctive reason
        using var temp = new TempScratch();
        const string reason = "the native text renderer 'libtxt 4.2' is not installed on this host";
        var engine = BuildEngine(StubExtractor.Unavailable("text", [DocumentFormat.Text], reason));
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction with no available backend
        var result = await engine.ExtractAsync(
            temp.CreateFile("document.txt", "hello world"),
            scratch,
            FixedOptions(),
            Ct);

        // Assert: the summary carries the unavailability reason verbatim
        var summary = await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct);
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.Contains(reason, summary, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves requesting page rendering an available backend cannot provide records a note while still producing output.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_PagesRequestedButUnsupported_ProducesWithNote()
    {
        // Arrange: the available backend offers text only, but the caller requests rendered pages
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Available("text", [DocumentFormat.Text]));
        var options = FixedOptions();
        options.RenderPages = true;
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction with an unsatisfied render request
        var result = await engine.ExtractAsync(
            temp.CreateFile("document.txt", "hello world"),
            scratch,
            options,
            Ct);

        // Assert: the standard layout is produced and the missing renderer is described as a note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => note.Message.Contains("Page rendering was requested", StringComparison.Ordinal));
        Assert.False(Directory.Exists(Path.Join(scratch, "pages")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an unrecognized format returns an unreadable result with unknown detection.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_UnknownFormat_ReturnsUnreadableResult()
    {
        // Arrange: an input whose extension and content match no known format
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Available("text", [DocumentFormat.Text]));
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction against the unknown document
        var result = await engine.ExtractAsync(
            temp.CreateFile("mystery.xyz", "no recognizable signature here"),
            scratch,
            FixedOptions(),
            Ct);

        // Assert: the failure is unreadable and the detected format is unknown
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.True(result.DetectedFormat.Format.IsUnknown);
        Assert.Contains("could not be recognized", result.Failure?.Summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a throwing backend still writes the summary and manifest with an explanation.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_Failure_StillWritesSummaryAndManifest()
    {
        // Arrange: a backend that throws partway through extraction
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Failing("failing", [DocumentFormat.Text]));
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction so the backend faults
        var result = await engine.ExtractAsync(
            temp.CreateFile("document.txt", "hello world"),
            scratch,
            FixedOptions(),
            Ct);

        // Assert: the run is unreadable but still writes the full layout
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Failure?.Explanation));
        Assert.False(File.Exists(Path.Join(scratch, "content.md")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves two runs into the same folder differ in nothing but the extraction timestamp. The timestamp
    ///     is not injected; <see cref="ContractAssert.FileEqualsIgnoringTimestamp"/> normalizes it away.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_RepeatedRun_IsByteIdentical()
    {
        // Arrange: a deterministic engine and a stable scratch folder
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Available("text", [DocumentFormat.Text]));
        var input = temp.CreateFile("document.txt", "hello world");
        var scratch = Path.Join(temp.Path, "out");

        // Act: run twice into the same scratch folder, snapshotting the first run's files
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);
        var firstSummary = Path.Join(temp.Path, "first-summary.txt");
        var firstManifest = Path.Join(temp.Path, "first-manifest.json");
        File.Copy(Path.Join(scratch, "summary.txt"), firstSummary);
        File.Copy(Path.Join(scratch, "manifest.json"), firstManifest);
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: both outputs are identical between runs apart from the wall-clock stamp
        ContractAssert.FileEqualsIgnoringTimestamp(firstSummary, Path.Join(scratch, "summary.txt"));
        ContractAssert.FileEqualsIgnoringTimestamp(firstManifest, Path.Join(scratch, "manifest.json"));
    }

    /// <summary>
    ///     Proves a backend-supplied hostile image name cannot place a file outside the scratch folder.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_HostileImageName_StaysInsideScratchFolder()
    {
        // Arrange: a backend that asks for an image named with traversal segments and a reserved device name
        using var temp = new TempScratch();
        var engine = BuildEngine(new StubExtractor
        {
            Id = "text",
            SupportedFormats = [DocumentFormat.Text],
            ExtractBehavior = WriteHostileNamedImagesAsync
        });
        var workRoot = Path.Join(temp.Path, "work");
        var scratch = Path.Join(workRoot, "out");
        Directory.CreateDirectory(workRoot);
        var input = temp.CreateFile("document.txt", "hello world");

        // Act: run the extraction end to end
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: nothing was written beside or above the scratch folder, and every image path is relative
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal([scratch], Directory.GetFileSystemEntries(workRoot));
        Assert.Equal(2, ReadImageCount(scratch));
        var scratchPrefix = Path.GetFullPath(scratch) + Path.DirectorySeparatorChar;
        foreach (var file in Directory.GetFiles(scratch, "*", SearchOption.AllDirectories))
        {
            Assert.StartsWith(scratchPrefix, Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase);
        }

        Assert.False(File.Exists(Path.Join(temp.Path, "escape.png")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a populated folder that DocDown cannot prove it owns is refused, returns an unreadable
    ///     result, and leaves the caller's files and the folder untouched.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_UnownedPopulatedScratchFolder_IsRefusedAndLeftUntouched()
    {
        // Arrange: a scratch folder holding a caller file and no DocDown manifest
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Available("text", [DocumentFormat.Text]));
        var scratch = Path.Join(temp.Path, "out");
        Directory.CreateDirectory(scratch);
        var userFile = Path.Join(scratch, "precious.txt");
        await File.WriteAllTextAsync(userFile, "keep me", Ct);

        // Act: extract into that folder in the default safe mode
        var result = await engine.ExtractAsync(temp.CreateFile("document.txt", "hello world"), scratch, FixedOptions(), Ct);

        // Assert: refusal is reported, no artifacts are written, and the caller's file is intact
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.Contains("was refused", result.Failure?.Summary, StringComparison.Ordinal);
        Assert.Equal([userFile], Directory.GetFileSystemEntries(scratch));
        Assert.Equal("keep me", await File.ReadAllTextAsync(userFile, Ct));
    }

    /// <summary>
    ///     Proves re-running into a previous DocDown folder that gained an unaccounted file is refused and
    ///     does not delete that file, while the prior run's artifacts stay in place.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_RerunWithForeignFileAdded_IsRefusedWithoutDeletingIt()
    {
        // Arrange: a completed run followed by a caller file dropped into the same folder
        using var temp = new TempScratch();
        var engine = BuildEngine(StubExtractor.Available("text", [DocumentFormat.Text]));
        var input = temp.CreateFile("document.txt", "hello world");
        var scratch = Path.Join(temp.Path, "out");
        var first = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);
        var foreign = Path.Join(scratch, "notes.txt");
        await File.WriteAllTextAsync(foreign, "mine", Ct);

        // Act: run again into the same folder
        var second = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the first run succeeded, the second is refused, and the foreign file survives
        Assert.Equal(ExtractionOutcome.Produced, first.Outcome);
        Assert.Equal(ExtractionOutcome.Unreadable, second.Outcome);
        Assert.Equal("mine", await File.ReadAllTextAsync(foreign, Ct));
        Assert.True(File.Exists(Path.Join(scratch, "manifest.json")));
    }

    /// <summary>
    ///     Proves mutating the options after one call does not affect that call's result.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_OptionsMutatedAfterCall_DoNotAffectResult()
    {
        // Arrange: one options instance, two scratch folders, and a backend that writes one image
        using var temp = new TempScratch();
        var engine = BuildEngine(new StubExtractor
        {
            Id = "text",
            SupportedFormats = [DocumentFormat.Text],
            ExtractBehavior = WriteImageAsync
        });
        var input = temp.CreateFile("document.txt", "hello world");
        var firstScratch = Path.Join(temp.Path, "out1");
        var secondScratch = Path.Join(temp.Path, "out2");
        var options = FixedOptions();
        options.IncludeEmbeddedImages = true;

        // Act: run once, mutate the options, then run again
        await engine.ExtractAsync(input, firstScratch, options, Ct);
        options.IncludeEmbeddedImages = false;
        await engine.ExtractAsync(input, secondScratch, options, Ct);

        // Assert: the first run kept its original snapshot while the second reflects the mutation
        Assert.Equal(1, ReadImageCount(firstScratch));
        Assert.Equal(0, ReadImageCount(secondScratch));
    }

    /// <summary>
    ///     Proves the self-test seam includes Core's own current case names.
    /// </summary>
    [Fact]
    public void DocDownCore_GetSelfTestCases_IncludesCurrentCoreCases()
    {
        // Arrange: an engine with one available self-validating backend
        var backend = StubExtractor.Available("backend", [DocumentFormat.Text]);
        backend.SelfTestCases.Add(new SelfTestCase("backend.case", "backend", _ => SelfTestResult.Passed(TimeSpan.Zero)));
        var engine = BuildEngine(backend);

        // Act: enumerate the self-test suite
        var cases = engine.GetSelfTestCases();

        // Assert: the two Core cases and the backend case are all present
        Assert.Contains(cases, testCase => testCase.Name == "core.layout-invariance");
        Assert.Contains(cases, testCase => testCase.Name == "core.manifest-schema");
        Assert.Contains(cases, testCase => testCase.Name == "backend.case");
    }

    /// <summary>
    ///     Proves the manifest states, per image, how that image was produced.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_ImageProvenance_ManifestRecordsTransformPerImage()
    {
        // Arrange: a backend scripted to add a verbatim, a re-encoded, and a rewrapped image
        using var temp = new TempScratch();
        var engine = BuildEngine(new StubExtractor
        {
            Id = "text",
            SupportedFormats = [DocumentFormat.Text],
            ExtractBehavior = WriteImagesOfDifferingProvenanceAsync
        });
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction end to end through the engine
        var result = await engine.ExtractAsync(
            temp.CreateFile("document.txt", "hello world"),
            scratch,
            FixedOptions(),
            Ct);

        // Assert: the manifest records distinct per-image provenance
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(scratch, "manifest.json"), Ct));
        var images = manifest.RootElement.GetProperty("images");
        Assert.Equal(3, images.GetArrayLength());
        Assert.Equal("passthrough", images[0].GetProperty("transform").GetString());
        Assert.Equal("image/jpeg", images[0].GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", images[1].GetProperty("transform").GetString());
        Assert.Equal("image/png", images[1].GetProperty("mediaType").GetString());
        Assert.Equal("rewrappedToPng", images[2].GetProperty("transform").GetString());
        Assert.Equal("image/png", images[2].GetProperty("mediaType").GetString());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the manifest names every page that references an image, exposes the first as a
    ///     scalar alias, and flags an image reached only through a template container.
    /// </summary>
    [Fact]
    public async Task DocDownCore_Extract_ImageReferrers_ManifestRecordsPagesAliasAndTemplateFlag()
    {
        // Arrange: a backend scripted to add one page-referenced image and one template-only image
        using var temp = new TempScratch();
        var engine = BuildEngine(new StubExtractor
        {
            Id = "text",
            SupportedFormats = [DocumentFormat.Text],
            ExtractBehavior = WriteImagesOfDifferingReferrersAsync
        });
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction end to end through the engine
        var result = await engine.ExtractAsync(
            temp.CreateFile("document.txt", "hello world"),
            scratch,
            FixedOptions(),
            Ct);

        // Assert: the manifest records the referrer set, the scalar alias, and the template flag
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(scratch, "manifest.json"), Ct));
        var images = manifest.RootElement.GetProperty("images");
        Assert.Equal(2, images.GetArrayLength());

        // The page-referenced image lists every referrer and aliases the first
        Assert.Equal(
            [3, 7],
            images[0].GetProperty("sourcePages").EnumerateArray().Select(element => element.GetInt32()).ToArray());
        Assert.Equal(3, images[0].GetProperty("sourcePage").GetInt32());
        Assert.False(images[0].GetProperty("referencedByTemplate").GetBoolean());

        // The template-only image is flagged rather than given a fabricated page
        Assert.True(images[1].GetProperty("referencedByTemplate").GetBoolean());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Builds an engine from the given extractors.
    /// </summary>
    /// <param name="extractors">The extractors to register.</param>
    /// <returns>The built engine.</returns>
    private static DocDownEngine BuildEngine(params IDocumentExtractor[] extractors)
    {
        var builder = new DocDownBuilder();
        foreach (var extractor in extractors)
        {
            builder.AddExtractor(extractor);
        }

        return builder.Build();
    }

    /// <summary>
    ///     Creates default extraction options; the extraction timestamp is not fixed.
    /// </summary>
    /// <returns>Default options.</returns>
    private static ExtractionOptions FixedOptions() => new();

    /// <summary>
    ///     Writes one image so the image-suppression option is observable in end-to-end output.
    /// </summary>
    /// <param name="source">The source document.</param>
    /// <param name="context">The extraction context to write through.</param>
    /// <returns>An outcome of <see cref="ExtractionOutcome.Produced"/>.</returns>
    private static async ValueTask<ExtractionOutcome> WriteImageAsync(DocumentSource source, IExtractionContext context)
    {
        _ = source;
        await context.Sink.WriteContentAsync("# Document\n\nWith an image.\n", context.CancellationToken);
        using var image = new MemoryStream([1, 2, 3, 4], writable: false);
        await context.Sink.AddImageAsync(image, new ImageHint("figure", "image/png"), context.CancellationToken);
        return ExtractionOutcome.Produced;
    }

    /// <summary>
    ///     Reads the manifest image count from a completed extraction folder.
    /// </summary>
    /// <param name="scratchFolder">The scratch folder whose manifest is read.</param>
    /// <returns>The number of image entries recorded in the manifest.</returns>
    private static int ReadImageCount(string scratchFolder)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Join(scratchFolder, "manifest.json")));
        return manifest.RootElement.GetProperty("images").GetArrayLength();
    }

    /// <summary>
    ///     Writes text plus one passthrough, one decoded-to-PNG, and one rewrapped-to-PNG image through the sink.
    /// </summary>
    /// <param name="source">The source document.</param>
    /// <param name="context">The extraction context to write through.</param>
    /// <returns>An outcome of <see cref="ExtractionOutcome.Produced"/>.</returns>
    private static async ValueTask<ExtractionOutcome> WriteImagesOfDifferingProvenanceAsync(
        DocumentSource source,
        IExtractionContext context)
    {
        _ = source;
        await context.Sink.WriteContentAsync("# Document\n\nThree images.\n", context.CancellationToken);

        using (var first = new MemoryStream([10, 20, 30, 40], writable: false))
        {
            await context.Sink.AddImageAsync(first, new ImageHint("photo", "image/jpeg"), context.CancellationToken);
        }

        using (var second = new MemoryStream([11, 21, 31, 41], writable: false))
        {
            await context.Sink.AddImageAsync(
                second,
                new ImageHint("chart", "image/png", Transform: ImageTransform.DecodedToPng),
                context.CancellationToken);
        }

        using var third = new MemoryStream([12, 22, 32, 42], writable: false);
        await context.Sink.AddImageAsync(
            third,
            new ImageHint("scan", "image/png", Transform: ImageTransform.RewrappedToPng),
            context.CancellationToken);

        return ExtractionOutcome.Produced;
    }

    /// <summary>
    ///     Writes two images whose preferred names try to escape the folder or name a reserved device.
    /// </summary>
    /// <param name="source">The document source, unused by this scripted behavior.</param>
    /// <param name="context">The extraction context whose sink receives the images.</param>
    /// <returns>The produced outcome.</returns>
    private static async ValueTask<ExtractionOutcome> WriteHostileNamedImagesAsync(
        DocumentSource source,
        IExtractionContext context)
    {
        _ = source;
        await context.Sink.WriteContentAsync("# Document\n\nHostile names.\n", context.CancellationToken);

        using (var traversal = new MemoryStream([14, 24, 34, 44], writable: false))
        {
            await context.Sink.AddImageAsync(
                traversal,
                new ImageHint("..\\..\\escape", "image/png"),
                context.CancellationToken);
        }

        using var reserved = new MemoryStream([15, 25, 35, 45], writable: false);
        await context.Sink.AddImageAsync(reserved, new ImageHint("CON", "image/png"), context.CancellationToken);

        return ExtractionOutcome.Produced;
    }

    /// <summary>
    ///     Writes one image referenced by two pages and one image reached only through a template.
    /// </summary>
    /// <param name="source">The document source, unused by this scripted behavior.</param>
    /// <param name="context">The extraction context whose sink receives the images.</param>
    /// <returns>The produced outcome.</returns>
    private static async ValueTask<ExtractionOutcome> WriteImagesOfDifferingReferrersAsync(
        DocumentSource source,
        IExtractionContext context)
    {
        _ = source;
        await context.Sink.WriteContentAsync("# Document\n\nTwo images.\n", context.CancellationToken);

        using (var referenced = new MemoryStream([12, 22, 32, 42], writable: false))
        {
            await context.Sink.AddImageAsync(
                referenced,
                new ImageHint("figure", "image/png", SourcePages: [3, 7]),
                context.CancellationToken);
        }

        using var template = new MemoryStream([13, 23, 33, 43], writable: false);
        await context.Sink.AddImageAsync(
            template,
            new ImageHint("watermark", "image/png", ReferencedByTemplate: true),
            context.CancellationToken);

        return ExtractionOutcome.Produced;
    }
}
