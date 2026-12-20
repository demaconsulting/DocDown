using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office.Tests.TestData;
using DemaConsulting.DocDown.Office.Tests.Visio.TestData;
using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Visio;

namespace DemaConsulting.DocDown.Office.Tests.Visio;

/// <summary>
///     Subsystem-level integration tests for the DocDown Visio extraction subsystem, driven end to end
///     through <see cref="DocDownEngine"/> against drawings generated at test time.
/// </summary>
/// <remarks>
///     Every scenario runs the real engine over a real drawing and confirms the invariant layout is
///     present. Rendering is not requested unless a test says otherwise, so the managed backend is
///     selected and the tests stay green on a CI host without Office — while still proving the
///     topology, the guaranteed content, is recovered with no Visio present.
/// </remarks>
public class DocDownVisioTests
{
    /// <summary>Gets the ambient test cancellation token.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves the managed Open Packaging backend is the one selected for a modern drawing when
    ///     rendering is not requested — the deterministic, CI-verifiable default.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_Vsdx_SelectsOpenXml()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "wash.vsdx", VsdxFixtures.WashSystem(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Equal("visio-openxml", result.SelectedExtractor?.Id);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a drawing whose only image is an EMF vector metafile still reports <see
    ///     cref="ExtractionOutcome.Produced"/>: the bytes are written unchanged with the original
    ///     extension, and no note is needed when PNG output was not requested.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_PageWithVectorImage_ProducesLayoutAndEmfImage()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "schematic.vsdx", VsdxFixtures.PageWithVectorImage(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var images = Directory.GetFiles(Path.Join(scratch, "images"));
        var image = Assert.Single(images);
        Assert.EndsWith(".emf", image, StringComparison.Ordinal);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves the directed connector topology is recovered with no Visio present, rendered as a
    ///     readable directed graph under the page name.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_WashSystem_RecoversDirectedTopology()
    {
        using var temp = new TempScratch();
        var (scratch, _) = await ExtractAsync(temp, "wash.vsdx", VsdxFixtures.WashSystem(), FixedOptions());

        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Wash System", content, StringComparison.Ordinal);
        Assert.Contains("Inlet Tank \u2192 Transfer Pump", content, StringComparison.Ordinal);
        Assert.Contains("Transfer Pump \u2192 Outlet Valve", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a macro-enabled drawing (<c>.vsdm</c>) is handled as a drawing, using the same bytes
    ///     the modern <c>.vsdx</c> fixture builds, so the topology is recovered identically.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_Vsdm_HandledAsDrawing()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "wash.vsdm", VsdxFixtures.WashSystem(), FixedOptions());

        Assert.Equal("visio-openxml", result.SelectedExtractor?.Id);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Inlet Tank \u2192 Transfer Pump", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves page names are surfaced for every page of a multi-page drawing, in order.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_TwoPages_SurfacesEveryPageName()
    {
        using var temp = new TempScratch();
        var (scratch, _) = await ExtractAsync(temp, "two.vsdx", VsdxFixtures.TwoPages(), FixedOptions());

        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Schematic", content, StringComparison.Ordinal);
        Assert.Contains("Legend", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a page nested deeper than the Open XML SDK could load is still read without fault,
    ///     because the Visio backend parses with LINQ to XML, which reads iteratively.
    /// </summary>
    /// <remarks>
    ///     A regression test with no requirement of its own: it guards the reason the Visio backend
    ///     needs no depth guard. The page nests 2,002 levels, beyond the depth at which the SDK
    ///     exhausts a 1 MB stack.
    /// </remarks>
    [Fact]
    public async Task DocDownVisio_Extract_DeeplyNestedPage_IsProduced()
    {
        // Arrange / Act: extract a drawing whose first page nests 2,002 levels deep
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "deep.vsdx", VsdxFixtures.DeeplyNestedPage(), FixedOptions());

        // Assert: produced, and the ordinary second page is still read
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Legend", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves that when page rendering is requested with only the managed backend registered,
    ///     DocDown still produces the layout and records the missing renderer as a plain note while
    ///     keeping the topology content.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_RenderRequestedWithoutVisio_RecordsNoteButKeepsTopology()
    {
        using var temp = new TempScratch();
        var options = FixedOptions();
        options.RenderPages = true;
        var (scratch, result) = await ExtractAsync(temp, "wash.vsdx", VsdxFixtures.WashSystem(), options);

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.PagePaths);
        Assert.Contains(
            result.Notes,
            note => note.Message.Contains("Page rendering was requested", StringComparison.Ordinal));
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Inlet Tank \u2192 Transfer Pump", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a legacy binary drawing returns an unreadable result whose prose states plainly
    ///     that the format is unsupported and never instructs an installation.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_LegacyVsd_ReturnsUnreadableFailure()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "drawing.vsd", VsdxFixtures.LegacyVsdBytes(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.SelectedExtractor);
        Assert.Null(result.ContentPath);
        Assert.Contains(
            "No registered extractor supports the detected format.",
            result.Failure.Summary,
            StringComparison.Ordinal);
        Assert.Contains(
            "DocDown does not support the legacy binary Office formats",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        Assert.DoesNotContain("install", result.Failure.Explanation, StringComparison.OrdinalIgnoreCase);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a corrupt <c>.vsdx</c> yields an unreadable result with a plain explanation and the
    ///     full layout, rather than an exception reaching the caller.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_CorruptVsdx_ReturnsUnreadableWithExplanation()
    {
        // Arrange: bytes that are not an Open Packaging container, under a .vsdx name
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(
            temp, "corrupt.vsdx", "this is not a zip package"u8.ToArray(), FixedOptions());

        // Assert: Core converted the extractor's fault into a structured failure
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.False(string.IsNullOrWhiteSpace(result.Failure.Explanation));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an already-canceled token propagates as <see cref="OperationCanceledException"/>
    ///     through the engine instead of being reported as an unreadable drawing.
    /// </summary>
    [Fact]
    public async Task DocDownVisio_Extract_CancelledToken_PropagatesCancellation()
    {
        // Arrange: a valid drawing and a token that is already canceled
        using var temp = new TempScratch();
        var engine = new DocDownBuilder().AddVisio().Build();
        var input = WriteFixture(temp, "wash.vsdx", VsdxFixtures.WashSystem());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act & Assert: the caller sees the cancellation, not a failure result
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await engine.ExtractAsync(
            DocumentSource.FromFile(input), Path.Join(temp.Path, "out"), FixedOptions(), cancellation.Token));
    }

    /// <summary>
    ///     Proves a drawing that carries a DTD in a page, its core properties, or a relationship entry is
    ///     reported as unreadable with an explanation that says it contains a DTD, which DocDown refuses
    ///     for safety, and the entity the DTD defines reaches no output.
    /// </summary>
    /// <param name="where">Which entry carries the DTD.</param>
    [Theory]
    [InlineData("page")]
    [InlineData("core properties")]
    [InlineData("relationships")]
    public async Task DocDownVisio_Extract_DtdInAnyEntry_IsUnreadableWithDtdExplanation(string where)
    {
        // Arrange / Act: extract a drawing with a DTD in the named entry
        using var temp = new TempScratch();
        var bytes = where switch
        {
            "page" => VsdxFixtures.PageWithDtd(),
            "core properties" => VsdxFixtures.CorePropertiesWithDtd(),
            _ => VsdxFixtures.RelationshipsWithDtd()
        };
        var (scratch, result) = await ExtractAsync(temp, "dtd.vsdx", bytes, FixedOptions());

        // Assert: unreadable, explained as a DTD refusal, never as a setting to change
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            "The drawing contains a DTD (a document type declaration). DocDown refuses DTDs for safety",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        Assert.DoesNotContain("DtdProcessing", result.Failure.Explanation, StringComparison.Ordinal);

        // Assert: the entity was never expanded into any output file
        var allText = string.Concat(Directory.GetFiles(scratch, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.DoesNotContain(OfficePackageEditor.EntityExpansionText, allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Extracts a fixture through the full Visio subsystem and returns the folder and result.
    /// </summary>
    private static async Task<(string Folder, ExtractionResult Result)> ExtractAsync(
        TempScratch temp, string name, byte[] bytes, ExtractionOptions options)
    {
        var engine = new DocDownBuilder().AddVisio().Build();
        var input = WriteFixture(temp, name, bytes);
        var scratch = Path.Join(temp.Path, "out");
        var result = await engine.ExtractAsync(DocumentSource.FromFile(input), scratch, options, Ct);
        return (scratch, result);
    }

    /// <summary>Creates options carrying the fixed timestamp for reproducible output.</summary>
    private static ExtractionOptions FixedOptions() => new();

    /// <summary>Writes a fixture to disk.</summary>
    private static string WriteFixture(TempScratch temp, string name, byte[] bytes)
    {
        var path = Path.Join(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
