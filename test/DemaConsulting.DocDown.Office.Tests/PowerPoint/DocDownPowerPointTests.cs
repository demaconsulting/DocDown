using System.Text.Json;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office.Tests.PowerPoint.TestData;
using DemaConsulting.DocDown.Office.Tests.TestData;
using DemaConsulting.DocDown.PowerPoint;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Office.Tests.PowerPoint;

/// <summary>
///     Subsystem-level integration tests for the DocDown PowerPoint extraction subsystem, driven end to
///     end through <see cref="DocDownEngine"/> against decks generated at test time.
/// </summary>
/// <remarks>
///     Every scenario runs the real engine over a real deck and confirms the invariant output
///     layout is present. Rendering is not requested, so the managed backend is selected and the
///     tests stay green on a CI host without Office.
/// </remarks>
public class DocDownPowerPointTests
{
    /// <summary>Gets the ambient test cancellation token.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves the managed Open XML backend is the one selected for a modern deck when rendering is
    ///     not requested — the deterministic, CI-verifiable default.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_Pptx_SelectsOpenXml()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "deck.pptx", PptxFixtures.DeckWithNotes(), FixedOptions());

        Assert.Equal("powerpoint-openxml", result.SelectedExtractor?.Id);
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck's embedded image is extracted into the <c>images/</c> folder, byte-for-byte,
    ///     and the run succeeds cleanly with the full contract layout.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeckWithImage_WritesEmbeddedImage()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "deck.pptx", PptxFixtures.DeckWithImage(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var images = Directory.GetFiles(Path.Join(scratch, "images"));
        var image = Assert.Single(images);
        Assert.EndsWith(".png", image, StringComparison.Ordinal);
        Assert.Empty(result.Notes);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("images/" + Path.GetFileName(images[0]), content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck whose only image is an EMF vector metafile still reports <see
    ///     cref="ExtractionOutcome.Produced"/>: the bytes are written unchanged and no vector-only
    ///     caveat is recorded.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeckWithVectorImage_Succeeds()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "deck.pptx", PptxFixtures.DeckWithVectorImage(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var images = Directory.GetFiles(Path.Join(scratch, "images"));
        var image = Assert.Single(images);
        Assert.EndsWith(".emf", image, StringComparison.Ordinal);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves speaker notes — the half no render can supply — are extracted into the content, and
    ///     the layout is present with no violations.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeckWithNotes_ExtractsSpeakerNotes()
    {
        using var temp = new TempScratch();
        var (scratch, _) = await ExtractAsync(temp, "deck.pptx", PptxFixtures.DeckWithNotes(), FixedOptions());

        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Say this out loud on slide one.", content, StringComparison.Ordinal);
        Assert.Contains("Remember the caveat on slide two.", content, StringComparison.Ordinal);
        Assert.Contains("Overview", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck with speaker notes reports the inventory count in both the summary and the
    ///     manifest.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeckWithNotes_ReportsSpeakerNotesInventory()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "deck.pptx", PptxFixtures.DeckWithNotes(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);

        var summary = await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct);
        Assert.Contains("2 sets of speaker notes", summary, StringComparison.Ordinal);

        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(scratch, "manifest.json"), Ct));
        var feature = manifest.RootElement
            .GetProperty("contentFeatures")
            .EnumerateArray()
            .Single(candidate => candidate.GetProperty("label").GetString() == "sets of speaker notes");
        Assert.Equal(2, feature.GetProperty("count").GetInt32());
    }

    /// <summary>
    ///     Proves a deck without speaker notes succeeds cleanly and states the absence as a counted
    ///     zero in the summary's content outline and the manifest's <c>contentFeatures</c> — a
    ///     notes-less deck is well-formed, so the absence is inventory, never a gap or a diagnostic.
    /// </summary>
    /// <remarks>
    ///     This is the end-to-end proof that a looked-for feature survives to both artifacts at zero:
    ///     a consuming agent reading either one can tell "we read every notes slide and there are
    ///     none" from "notes are not something DocDown counts".
    /// </remarks>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeckWithoutNotes_ReportsZeroNotesInSummaryAndManifest()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "deck.pptx", PptxFixtures.DeckWithoutNotes(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);

        var summary = await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct);
        Assert.Contains("0 sets of speaker notes", summary, StringComparison.Ordinal);
        Assert.Contains("Nothing was left incomplete.", summary, StringComparison.Ordinal);

        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(scratch, "manifest.json"), Ct));
        Assert.Equal("3.3", manifest.RootElement.GetProperty("schemaVersion").GetString());
        Assert.Equal("produced", manifest.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, manifest.RootElement.GetProperty("notes").GetArrayLength());
        var feature = manifest.RootElement
            .GetProperty("contentFeatures")
            .EnumerateArray()
            .Single(candidate => candidate.GetProperty("label").GetString() == "sets of speaker notes");
        Assert.Equal(0, feature.GetProperty("count").GetInt32());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck's legacy review comments reach the review-comments artifact, qualified by
    ///     slide, and are counted in the content outline, end to end.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeckWithComment_WritesReviewComments()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "deck.pptx", PptxFixtures.DeckWithComment(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var reviewComments = await File.ReadAllTextAsync(Path.Join(scratch, "review-comments.md"), Ct);
        Assert.Contains("Dana Reyes", reviewComments, StringComparison.Ordinal);
        Assert.Contains("Slide 1", reviewComments, StringComparison.Ordinal);
        Assert.Contains("Tighten this claim", reviewComments, StringComparison.Ordinal);

        var summary = await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct);
        Assert.Contains("1 comment", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck whose only comments are modern persona comments records an extraction note
    ///     naming the unread comments, rather than reading as a deck nobody commented on.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeckWithModernComments_ReportsUnreadCommentsNote()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(
            temp, "deck.pptx", PptxFixtures.DeckWithModernComments(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var note = Assert.Single(result.Notes);
        Assert.Contains("1 modern", note.Message, StringComparison.Ordinal);
        Assert.Contains("does not read", note.Message, StringComparison.Ordinal);

        var summary = await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct);
        Assert.Contains("modern (persona-based, cloud-synced) comment", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a legacy binary deck fails as unreadable with a structured explanation that states
    ///     plainly the format is unsupported and never instructs an installation.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_LegacyPpt_FailsWithUnsupportedFormatExplanation()
    {
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "deck.ppt", PptxFixtures.LegacyPptBytes(), FixedOptions());

        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        var failure = Assert.IsType<ExtractionFailure>(result.Failure);
        Assert.Equal("No registered extractor supports the detected format.", failure.Summary);
        Assert.Contains(
            "DocDown does not support the legacy binary Office formats",
            failure.Explanation,
            StringComparison.Ordinal);
        Assert.DoesNotContain("install", failure.Explanation, StringComparison.OrdinalIgnoreCase);

        var summary = await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct);
        Assert.Contains("UNREADABLE  - no output could be produced; see \"Failure\"", summary, StringComparison.Ordinal);
        Assert.Contains("No backend was selected. See \"Failure\" for the reason.", summary, StringComparison.Ordinal);

        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(scratch, "manifest.json"), Ct));
        Assert.Equal("unreadable", manifest.RootElement.GetProperty("status").GetString());
        Assert.True(manifest.RootElement.TryGetProperty("failure", out _));

        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a slide nested too deeply to load safely is set aside with a note while the other slide
    ///     is still extracted.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeeplyNestedSlide_SkipsSlideContentWithNote()
    {
        // Arrange / Act: extract a deck whose second slide nests 303 levels deep
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(
            temp, "deep-slide.pptx", PptxFixtures.DeckWithDeeplyNestedSlide(), new ExtractionOptions());

        // Assert: produced, the slide is reported by role, and the readable slide's text is present
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var note = Assert.Single(result.Notes);
        Assert.Equal(
            "1 slide part was not read because its XML nests more than 256 levels deep, beyond what DocDown reads safely.",
            note.Message);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), TestContext.Current.CancellationToken);
        Assert.Contains("Body on the readable slide", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck whose presentation part declares a relationship to a missing part is still
    ///     extracted, with a note, instead of failing as a whole.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_RelationshipToMissingPart_ReadsDeckWithNote()
    {
        // Arrange / Act: extract a two-slide deck with one dangling image relationship
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(
            temp, "missing-part.pptx", PptxFixtures.DeckWithRelationshipToMissingPart(), new ExtractionOptions());

        // Assert: produced, with one plain note, and both slides still extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var note = Assert.Single(result.Notes);
        Assert.Equal(
            "1 relationship in the package points to a part that is missing, so that item was skipped.",
            note.Message);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), TestContext.Current.CancellationToken);
        Assert.Contains("First bullet", content, StringComparison.Ordinal);
        Assert.Contains("Detail line", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck carrying a DTD is reported as unreadable with an explanation that says it
    ///     contains a DTD, which DocDown refuses for safety.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_DeckWithDtd_IsUnreadableWithDtdExplanation()
    {
        // Arrange / Act: extract a deck whose presentation part opens with a DTD
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "dtd.pptx", PptxFixtures.DeckWithDtd(), new ExtractionOptions());

        // Assert: unreadable, explained as a DTD refusal, and the layout still written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains("The presentation contains a DTD", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.Contains("DocDown refuses DTDs for safety", result.Failure.Explanation, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a deck whose package relationships entry carries a DTD is reported as unreadable with
    ///     the DTD explanation rather than the package reader's advice to enable DTD processing.
    /// </summary>
    [Fact]
    public async Task DocDownPowerPoint_Extract_RelationshipsWithDtd_IsUnreadableWithDtdExplanation()
    {
        // Arrange / Act: extract a deck whose package relationships entry declares a DTD
        using var temp = new TempScratch();
        var bytes = OfficePackageEditor.TransformEntry(PptxFixtures.DeckWithNotes(), "_rels/.rels", OfficePackageEditor.WithDtd);
        var (scratch, result) = await ExtractAsync(temp, "rels-dtd.pptx", bytes, new ExtractionOptions());

        // Assert: unreadable, explained as a DTD refusal, never as a setting to change
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains("The presentation contains a DTD", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("DtdProcessing", result.Failure.Explanation, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Extracts a fixture through the full PowerPoint subsystem and returns the folder and result.
    /// </summary>
    private static async Task<(string Folder, ExtractionResult Result)> ExtractAsync(
        TempScratch temp, string name, byte[] bytes, ExtractionOptions options)
    {
        var engine = new DocDownBuilder().AddPowerPoint().Build();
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
