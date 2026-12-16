using System.Text;
using System.Text.Json;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Core.Tests.Output;

/// <summary>
///     Unit tests for <see cref="ManifestWriter"/>, proving the reduced schema shape, the status
///     values, note serialization, failure serialization, requested options, and deterministic JSON
///     encoding.
/// </summary>
public class ManifestWriterTests
{
    /// <summary>A fixed timestamp used to make the serialized manifest byte-reproducible across runs.</summary>
    private static readonly DateTimeOffset FixedTimestamp = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves the manifest declares schema version 3.3.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_AnyRun_DeclaresSchemaVersionThreePointThree()
    {
        // Arrange / Act: a produced text run serialized to a manifest
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, WriteText);
        using var document = await ParseManifestAsync(folder);

        // Assert: the reduced manifest shape pins the 3.3 schema
        Assert.Equal("3.3", document.RootElement.GetProperty("schemaVersion").GetString());
    }

    /// <summary>
    ///     Proves a document with no reviewer comments serializes an empty array and no path.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_NoReviewComments_SerializesEmptyArrayAndNullPath()
    {
        // Arrange / Act: a produced run whose document carries no reviewer comments
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, WriteText);
        using var document = await ParseManifestAsync(folder);
        var root = document.RootElement;

        // Assert: the array is always serialized, and the conditional artifact is honestly unclaimed
        Assert.Empty(root.GetProperty("reviewComments").EnumerateArray().ToList());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("reviewCommentsPath").ValueKind);
    }

    /// <summary>
    ///     Proves reported reviewer comments are serialized in report order with their claimed path.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_ReviewCommentsReported_SerializesCommentsInOrderAndClaimsPath()
    {
        // Arrange: a produced run that records two reviewer comments
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, async sink =>
        {
            await sink.WriteContentAsync("# Document\n\nWith reviewer comments.\n", CancellationToken.None);
            sink.ReportReviewComment(new DocumentComment("Ada", "Check this figure.", "Page 1"));
            sink.ReportReviewComment(new DocumentComment(null, "Agreed.", "Page 2"));
        });

        // Act: parse the manifest
        using var document = await ParseManifestAsync(folder);
        var root = document.RootElement;
        var comments = root.GetProperty("reviewComments").EnumerateArray().ToList();

        // Assert: each comment is recorded verbatim, in report order, alongside the claimed artifact path
        Assert.Equal(2, comments.Count);
        Assert.Equal("Ada", comments[0].GetProperty("author").GetString());
        Assert.Equal("Check this figure.", comments[0].GetProperty("body").GetString());
        Assert.Equal("Page 1", comments[0].GetProperty("location").GetString());
        Assert.Equal(JsonValueKind.Null, comments[1].GetProperty("author").ValueKind);
        Assert.Equal("Agreed.", comments[1].GetProperty("body").GetString());
        Assert.Equal("review-comments.md", root.GetProperty("reviewCommentsPath").GetString());
    }

    /// <summary>
    ///     Proves a feature detail and the revision kind of a recorded tracked change are serialized, and
    ///     that a comment keeps its <c>comment</c> kind.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_FeatureDetailAndRevisionKind_AreSerialized()
    {
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, async sink =>
        {
            await sink.WriteContentAsync("# Document\n\nWith tracked changes.\n", CancellationToken.None);
            sink.ReportContentFeature(new ContentFeature(
                "tracked changes", 2, "tracked change", LookedFor: true)
            { Detail = "shown as markup; 1 distinct author" });
            sink.ReportContentFeature(new ContentFeature("headings", 1));
            sink.ReportReviewComment(new DocumentComment("Ada", "A comment.", "Page 1"));
            sink.ReportReviewComment(new DocumentComment("Bob", "Inserted: text", "Body") { IsRevision = true });
        });

        using var document = await ParseManifestAsync(folder);
        var root = document.RootElement;
        var features = root.GetProperty("contentFeatures").EnumerateArray().ToList();
        var comments = root.GetProperty("reviewComments").EnumerateArray().ToList();

        Assert.Equal("shown as markup; 1 distinct author", features[0].GetProperty("detail").GetString());
        Assert.False(features[1].TryGetProperty("detail", out _));
        Assert.Equal("comment", comments[0].GetProperty("kind").GetString());
        Assert.Equal("revision", comments[1].GetProperty("kind").GetString());
    }

    /// <summary>
    ///     Proves a produced run records the tool, selected backend, scratch path, and produced status.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_ProducedRun_RecordsToolBackendScratchAndStatus()
    {
        // Arrange / Act: a clean text run serialized and round-tripped
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, WriteText);
        var json = await File.ReadAllTextAsync(Path.Join(folder.AbsolutePath, "manifest.json"), Ct);
        var manifest = JsonSerializer.Deserialize(json, DocDownJsonContext.Default.ExtractionManifest);

        // Assert: the manifest records the tool, selected backend, scratch folder, and produced status
        Assert.NotNull(manifest);
        Assert.Equal("DocDown", manifest.Tool.Name);
        Assert.Equal("text", manifest.Extractor?.Id);
        Assert.Equal(folder.AbsolutePath, manifest.ScratchFolder);
        Assert.Equal("produced", manifest.Status);
    }

    /// <summary>
    ///     Proves an unreadable run serializes the failure block and unreadable status.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_UnreadableRun_RecordsFailureAndUnreadableStatus()
    {
        // Arrange: an unreadable report with no selected extractor
        using var temp = new TempScratch();
        var folder = ScratchFolder.Prepare(Path.Join(temp.Path, "out"), ScratchFolderMode.CleanIfDocDownFolder);
        var sink = new ExtractionSink(folder, Options());
        var failure = new ExtractionFailure(
            "No available extractor can process the detected format in this environment.",
            "No available extractor can process the detected format in this environment.\nDetected format: text (text/plain) - detected by file extension");
        var report = BuildReport(temp, Options(), ExtractionOutcome.Unreadable, null, failure);

        // Act: serialize the unreadable manifest
        await ManifestWriter.WriteAsync(folder, sink, report, null, null, Ct);
        using var document = await ParseManifestAsync(folder);

        // Assert: the failure is recorded verbatim and the extractor block is null
        Assert.Equal("unreadable", document.RootElement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("extractor").ValueKind);
        Assert.Equal(
            "No available extractor can process the detected format in this environment.",
            document.RootElement.GetProperty("failure").GetProperty("summary").GetString());
    }

    /// <summary>
    ///     Proves notes are serialized as a string array in emission order.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_NotesReported_SerializesMessagesInOrder()
    {
        // Arrange: a produced run that records two notes
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, async sink =>
        {
            await sink.WriteContentAsync("# Document\n\nWith notes.\n", CancellationToken.None);
            sink.ReportNote(new ExtractionNote("The first note."));
            sink.ReportNote(new ExtractionNote("The second note."));
        });

        // Act: parse the manifest
        using var document = await ParseManifestAsync(folder);
        var notes = document.RootElement.GetProperty("notes").EnumerateArray().Select(note => note.GetString()).ToArray();

        // Assert: notes are plain strings, ordered as emitted
        Assert.Equal(["The first note.", "The second note."], notes);
    }

    /// <summary>
    ///     Proves the caller's options are not echoed back into the manifest.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_ProducedRun_OmitsRequestedOptions()
    {
        // Arrange: a produced run with distinctive, non-default requested options
        using var temp = new TempScratch();
        var options = new ExtractionOptions
        {
            RenderPages = true,
            Pages = new PageRange(2, 4),
            IncludeEmbeddedImages = false,
            MaxImageDimensionPx = 600,
            MaxImageBytes = 1024,
            PageRenderDpi = 300,
            ScratchFolder = ScratchFolderMode.Overwrite
        };
        var folder = await RunProducedAsync(temp, WriteText, options);

        // Act: parse the manifest
        using var document = await ParseManifestAsync(folder);

        // Assert: the manifest describes the document, not the request that produced it
        Assert.False(document.RootElement.TryGetProperty("requestedOptions", out _));
    }

    /// <summary>
    ///     Proves the manifest records no environment block, which describes the machine rather than
    ///     the document.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_ProducedRun_OmitsEnvironment()
    {
        // Arrange / Act: a clean produced run serialized to a manifest
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, WriteText);
        using var document = await ParseManifestAsync(folder);

        // Assert: the environment block is absent; summary.txt remains its home
        Assert.False(document.RootElement.TryGetProperty("environment", out _));
    }

    /// <summary>
    ///     Proves no integrity digest is recorded for the source, an image, or a rendered page.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_ProducedRun_OmitsDigests()
    {
        // Arrange / Act: a produced run carrying an image and a rendered page
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, async sink =>
        {
            await sink.WriteContentAsync("# Document\n\nWith an image and a page.\n", CancellationToken.None);
            using var image = new MemoryStream([1, 2, 3, 4], writable: false);
            await sink.AddImageAsync(image, new ImageHint("figure", "image/png"), CancellationToken.None);
            using var page = new MemoryStream([5, 6, 7, 8], writable: false);
            await sink.AddPageAsync(1, page, CancellationToken.None);
        });
        using var document = await ParseManifestAsync(folder);

        // Assert: no digest survives anywhere in the manifest
        Assert.False(document.RootElement.GetProperty("source").TryGetProperty("sha256", out _));
        var image = Assert.Single(document.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.False(image.TryGetProperty("sha256", out _));
        var page = Assert.Single(document.RootElement.GetProperty("pages").EnumerateArray().ToList());
        Assert.False(page.TryGetProperty("sha256", out _));
    }

    /// <summary>
    ///     Proves the removed top-level manifest keys are absent from the new schema.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_ProducedRun_OmitsRemovedTopLevelKeys()
    {
        // Arrange / Act: a clean produced run serialized to a manifest
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, WriteText);
        using var document = await ParseManifestAsync(folder);
        var root = document.RootElement;

        // Assert: the reduced manifest no longer serializes the removed blocks
        Assert.False(root.TryGetProperty("complete", out _));
        Assert.False(root.TryGetProperty("selection", out _));
        Assert.False(root.TryGetProperty("artifacts", out _));
        Assert.False(root.TryGetProperty("gaps", out _));
        Assert.False(root.TryGetProperty("diagnostics", out _));
        Assert.False(root.TryGetProperty("environment", out _));
        Assert.False(root.TryGetProperty("requestedOptions", out _));
    }

    /// <summary>
    ///     Proves the extractor block contains the reduced field set with no capabilities.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_SelectedExtractor_SerializesReducedExtractorShape()
    {
        // Arrange / Act: a produced run serialized to a manifest
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, WriteText);
        using var document = await ParseManifestAsync(folder);
        var extractor = document.RootElement.GetProperty("extractor");

        // Assert: the extractor block records identity, package, and priority only
        Assert.Equal("text", extractor.GetProperty("id").GetString());
        Assert.Equal("Text (stub)", extractor.GetProperty("displayName").GetString());
        Assert.Equal("DemaConsulting.DocDown.TestSupport", extractor.GetProperty("package").GetString());
        Assert.Equal(0, extractor.GetProperty("priority").GetInt32());
        Assert.False(extractor.TryGetProperty("capabilities", out _));
    }

    /// <summary>
    ///     Proves the JSON encoding is deterministic: byte-identical, no BOM, and <c>\n</c>-only.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_SameContentTwice_ProducesByteIdenticalNoBomJson()
    {
        // Arrange: a prepared folder, sink, and fixed report
        using var temp = new TempScratch();
        var options = Options();
        var folder = ScratchFolder.Prepare(Path.Join(temp.Path, "out"), ScratchFolderMode.CleanIfDocDownFolder);
        var sink = new ExtractionSink(folder, options);
        await WriteText(sink);
        var report = BuildReport(temp, options, ExtractionOutcome.Produced, SuccessExtractor(), null);
        var content = await ContentWriter.WriteAsync(sink, "Document", Ct);
        var reviewComments = await ReviewCommentsWriter.WriteAsync(sink, Ct);

        // Act: serialize twice into the same folder, snapshotting the first output
        await ManifestWriter.WriteAsync(folder, sink, report, content, reviewComments, Ct);
        var firstSnapshot = Path.Join(temp.Path, "first-manifest.json");
        File.Copy(Path.Join(folder.AbsolutePath, "manifest.json"), firstSnapshot);
        await ManifestWriter.WriteAsync(folder, sink, report, content, reviewComments, Ct);
        var manifestBytes = await File.ReadAllBytesAsync(Path.Join(folder.AbsolutePath, "manifest.json"), Ct);

        // Assert: the bytes are stable, BOM-free, and use Unix line endings only
        ContractAssert.FileEquals(firstSnapshot, Path.Join(folder.AbsolutePath, "manifest.json"));
        Assert.False(manifestBytes.Length >= 3 && manifestBytes[0] == 0xEF && manifestBytes[1] == 0xBB && manifestBytes[2] == 0xBF);
        Assert.DoesNotContain("\r", Encoding.UTF8.GetString(manifestBytes), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a re-encoded image reaches the manifest as the camelCase <c>decodedToPng</c> value.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_DecodedToPngImage_SerializesCamelCaseTransform()
    {
        // Arrange / Act: a run whose single image was decoded and re-encoded as PNG
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, WriteDecodedImage);
        using var document = await ParseManifestAsync(folder);

        // Assert: the image transform is serialized with the expected camelCase value
        var image = Assert.Single(document.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("decodedToPng", image.GetProperty("transform").GetString());
    }

    /// <summary>
    ///     Proves an image whose compressed data was carried unchanged into a new PNG container
    ///     reaches the manifest as the camelCase <c>rewrappedToPng</c> value.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_RewrappedToPngImage_SerializesCamelCaseTransform()
    {
        // Arrange / Act: a run whose single image was rewrapped into a PNG without decoding
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, WriteRewrappedImage);
        using var document = await ParseManifestAsync(folder);

        // Assert: the image transform is serialized with its own camelCase value
        var image = Assert.Single(document.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("rewrappedToPng", image.GetProperty("transform").GetString());
        Assert.Equal("image/png", image.GetProperty("mediaType").GetString());
    }

    /// <summary>
    ///     Gets every image transform the extraction contract defines, one theory row each.
    /// </summary>
    /// <remarks>
    ///     Read from the enum itself, so a transform added later becomes a row here without anyone
    ///     remembering to list it, and the theory fails until the writer maps it.
    /// </remarks>
    public static TheoryData<ImageTransform> AllImageTransforms => new(Enum.GetValues<ImageTransform>());

    /// <summary>
    ///     Proves every image transform, passthrough included, reaches the manifest as its own
    ///     documented camelCase value.
    /// </summary>
    /// <param name="transform">The image transform reported for the written image.</param>
    /// <remarks>
    ///     The expected strings are the manifest vocabulary the schema promises. A transform the
    ///     writer does not map fails the write, and one the vocabulary does not list fails the lookup,
    ///     so neither can reach a consumer as undocumented output.
    /// </remarks>
    [Theory]
    [MemberData(nameof(AllImageTransforms))]
    public async Task ManifestWriter_WriteAsync_AnyImageTransform_SerializesItsManifestValue(ImageTransform transform)
    {
        // Arrange: the manifest vocabulary for image transforms
        var expected = new Dictionary<ImageTransform, string>
        {
            [ImageTransform.Passthrough] = "passthrough",
            [ImageTransform.DecodedToPng] = "decodedToPng",
            [ImageTransform.RewrappedToPng] = "rewrappedToPng"
        };
        Assert.True(expected.ContainsKey(transform), $"the manifest vocabulary lists no value for {transform}");

        // Act: a run whose single image reports the transform under test
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, async sink =>
        {
            await sink.WriteContentAsync("# Document\n\nWith one image.\n", CancellationToken.None);
            using var bytes = new MemoryStream([1, 2, 3], writable: false);
            await sink.AddImageAsync(
                bytes, new ImageHint("figure", "image/png", Transform: transform), CancellationToken.None);
        });
        using var document = await ParseManifestAsync(folder);

        // Assert: the image carries exactly that transform's manifest value
        var image = Assert.Single(document.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal(expected[transform], image.GetProperty("transform").GetString());
    }

    /// <summary>
    ///     Proves image referrer sets, template provenance, and descriptions reach the manifest.
    /// </summary>
    [Fact]
    public async Task ManifestWriter_WriteAsync_ImageMetadata_SerializesReferrersTemplateAndDescription()
    {
        // Arrange / Act: a run whose single image carries every optional manifest-facing field
        using var temp = new TempScratch();
        var folder = await RunProducedAsync(temp, async sink =>
        {
            await sink.WriteContentAsync("# Document\n\nWith a described image.\n", CancellationToken.None);
            using var bytes = new MemoryStream([9, 8, 7, 6], writable: false);
            await sink.AddImageAsync(
                bytes,
                new ImageHint(
                    "figure",
                    "image/png",
                    SourcePages: [3, 7],
                    ReferencedByTemplate: true,
                    Description: "A wiring diagram",
                    DescriptionSource: "caption"),
                CancellationToken.None);
        });
        using var document = await ParseManifestAsync(folder);

        // Assert: the manifest records the full image metadata set honestly
        var image = Assert.Single(document.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal([3, 7], image.GetProperty("sourcePages").EnumerateArray().Select(element => element.GetInt32()).ToArray());
        Assert.Equal(3, image.GetProperty("sourcePage").GetInt32());
        Assert.True(image.GetProperty("referencedByTemplate").GetBoolean());
        Assert.Equal("A wiring diagram", image.GetProperty("description").GetString());
        Assert.Equal("caption", image.GetProperty("descriptionSource").GetString());
    }

    /// <summary>
    ///     Runs the content and manifest pipeline for a produced scenario.
    /// </summary>
    /// <param name="temp">The owning temporary folder.</param>
    /// <param name="write">The action that writes through the sink.</param>
    /// <param name="options">The effective options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The prepared folder whose manifest was written.</returns>
    private static async Task<ScratchFolder> RunProducedAsync(
        TempScratch temp,
        Func<IExtractionSink, ValueTask> write,
        ExtractionOptions? options = null)
    {
        var effective = options ?? Options();
        var folder = ScratchFolder.Prepare(Path.Join(temp.Path, "out"), effective.ScratchFolder);
        var sink = new ExtractionSink(folder, effective);
        await write(sink);
        var content = await ContentWriter.WriteAsync(sink, "Document", Ct);
        var reviewComments = await ReviewCommentsWriter.WriteAsync(sink, Ct);
        var report = BuildReport(temp, effective, ExtractionOutcome.Produced, SuccessExtractor(), null);
        await ManifestWriter.WriteAsync(folder, sink, report, content, reviewComments, Ct);
        return folder;
    }

    /// <summary>
    ///     Parses the serialized manifest from a scratch folder.
    /// </summary>
    /// <param name="folder">The scratch folder whose manifest is read.</param>
    /// <returns>The parsed JSON document.</returns>
    private static async Task<JsonDocument> ParseManifestAsync(ScratchFolder folder) =>
        JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(folder.AbsolutePath, "manifest.json"), Ct));

    /// <summary>
    ///     Builds a consistent extraction report for the manifest writer.
    /// </summary>
    /// <param name="temp">The owning temporary folder used to materialize a source document.</param>
    /// <param name="options">The effective options the report records.</param>
    /// <param name="outcome">The recorded outcome.</param>
    /// <param name="selected">The selected extractor, or <see langword="null"/>.</param>
    /// <param name="failure">The failure, or <see langword="null"/>.</param>
    /// <returns>The assembled report.</returns>
    private static ExtractionReport BuildReport(
        TempScratch temp,
        ExtractionOptions options,
        ExtractionOutcome outcome,
        ExtractorDescriptor? selected,
        ExtractionFailure? failure)
    {
        var environment = new ExtractionEnvironment("TestOS", "X64", "test-runtime", "test-rid", []);
        var source = DocumentSource.FromFile(temp.CreateFile("source.txt", "hello"));
        var detection = new FormatDetection(DocumentFormat.Text, DetectionBasis.Extension);
        return new ExtractionReport(
            outcome,
            source,
            detection,
            selected,
            environment,
            options,
            FixedTimestamp,
            failure,
            selected is null ? null : "DemaConsulting.DocDown.TestSupport");
    }

    /// <summary>
    ///     Creates the selected extractor used by the produced scenarios.
    /// </summary>
    /// <returns>The selected extractor descriptor.</returns>
    private static ExtractorDescriptor SuccessExtractor() =>
        new("text", "Text (stub)", [DocumentFormat.Text], 0);

    /// <summary>
    ///     Creates the fixed options used across the manifest scenarios.
    /// </summary>
    /// <returns>The default options.</returns>
    private static ExtractionOptions Options() => new();

    /// <summary>
    ///     Writes a small text document through the sink.
    /// </summary>
    /// <param name="sink">The sink to write through.</param>
    /// <returns>A task that completes when the text is written.</returns>
    private static ValueTask WriteText(IExtractionSink sink) =>
        sink.WriteContentAsync("# Document\n\nManifest writer content.\n", CancellationToken.None);

    /// <summary>
    ///     Writes text and one image the extractor reports as decoded and re-encoded as PNG.
    /// </summary>
    /// <param name="sink">The sink to write through.</param>
    /// <returns>A task that completes when the writes finish.</returns>
    private static async ValueTask WriteDecodedImage(IExtractionSink sink)
    {
        await sink.WriteContentAsync("# Document\n\nWith a re-encoded image.\n", CancellationToken.None);
        using var bytes = new MemoryStream([3, 1, 4, 1, 5], writable: false);
        await sink.AddImageAsync(
            bytes,
            new ImageHint("figure", "image/png", Transform: ImageTransform.DecodedToPng),
            CancellationToken.None);
    }

    /// <summary>
    ///     Writes text plus one image whose compressed data was rewrapped into a PNG container.
    /// </summary>
    /// <param name="sink">The sink to write through.</param>
    /// <returns>A task that completes when the writes finish.</returns>
    private static async ValueTask WriteRewrappedImage(IExtractionSink sink)
    {
        await sink.WriteContentAsync("# Document\n\nWith a rewrapped image.\n", CancellationToken.None);
        using var bytes = new MemoryStream([2, 7, 1, 8, 2], writable: false);
        await sink.AddImageAsync(
            bytes,
            new ImageHint("figure", "image/png", Transform: ImageTransform.RewrappedToPng),
            CancellationToken.None);
    }
}
