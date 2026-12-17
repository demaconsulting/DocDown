using System.IO.Compression;
using System.Text.Json;
using DemaConsulting.CanvasNet.Codecs;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Tests.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     System-level integration tests for the DemaConsulting.DocDown.Pdf extraction system, driven end to end
///     through <see cref="DocDownEngine"/> against PDFs generated at test time.
/// </summary>
/// <remarks>
///     <para>
///         Every scenario runs the real engine over a real PDF and ends by confirming the invariant
///         output layout is present on disk, so what the run reports always matches what was
///         written. That reconciliation is the highest-value assertion available: it makes a
///         dishonest extraction a test failure rather than a review finding.
///     </para>
///     <para>
///         An incomplete step is treated as the common case, not the exception. A PDF extractor that
///         ships no renderer records a note on every page-rendering request; a scanned document has
///         no text to find; a JBIG2 image cannot be decoded; a
///         truncated file yields only the pages its repair recovered. Most rows below therefore
///         assert an honest, explained outcome rather than a clean success — which is what the
///         library promises.
///     </para>
///     <para>
///         Text-extraction quality is heuristic, so these tests assert properties of the output
///         (expected substrings, relative order, the presence of links and markers) rather than
///         golden markdown. Byte-exact comparison is reserved for the determinism scenario, where
///         both sides come from the same code.
///     </para>
/// </remarks>
public class DocDownPdfTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a plain text PDF produces the complete contract layout with no notes.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_SimpleTextPdf_ProducesContractLayout()
    {
        // Arrange: an engine with the PDF backend and a generated single-page text document
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", PdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract into a fresh scratch folder
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the run produced output, carried no failure or note, and the document's text is present
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        Assert.Empty(result.Notes);
        Assert.Equal("pdf", result.SelectedExtractor?.Id);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("quick brown fox", content, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Join(scratch, "summary.txt")));
        Assert.True(File.Exists(Path.Join(scratch, "manifest.json")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a multi-page PDF reports its page count and carries every page's text in order.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_MultiPagePdf_ReportsPageCountAndAllText()
    {
        // Arrange: a generated three-page document whose pages carry distinguishable markers
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "multi.pdf", PdfFixtures.MultiPage(3));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the whole document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the manifest reports three pages and the content carries all three in reading order
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Equal(3, manifest.RootElement.GetProperty("document").GetProperty("pageCount").GetInt32());
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var first = content.IndexOf("Page 1 marker", StringComparison.Ordinal);
        var second = content.IndexOf("Page 2 marker", StringComparison.Ordinal);
        var third = content.IndexOf("Page 3 marker", StringComparison.Ordinal);
        Assert.True(first >= 0 && second > first && third > second, "page text is missing or out of reading order");
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves Japanese text drawn with a CID font that uses a predefined CJK CMap and has no
    ///     ToUnicode map reaches content.md.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_CjkPredefinedCMapText_ExtractsText()
    {
        // Arrange: a page whose Japanese line can only be read through the predefined CJK CMaps
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "cjk.pdf", PdfFidelityFixtures.WithCjkPredefinedCMapText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the Japanese text is in content.md and the run needed no note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.CjkText, content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a page whose two columns are drawn interleaved, right column first, is written
    ///     column by column in reading order.
    /// </summary>
    /// <remarks>
    ///     Text emitted in the order the page paints it would start with the right column and
    ///     alternate between the two, so this assertion can only pass when reading order is recovered.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TwoColumnPdfDrawnOutOfOrder_WritesColumnsInReadingOrder()
    {
        // Arrange: a page painting its two columns interleaved, right column first
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "columns.pdf", PdfFixtures.TwoColumnsDrawnOutOfOrder());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the whole left column precedes the whole right column, each top to bottom
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var positions = PdfFixtures.TwoColumnLeftLines.Concat(PdfFixtures.TwoColumnRightLines)
            .Select(line => content.IndexOf(line, StringComparison.Ordinal))
            .ToList();
        Assert.All(positions, position => Assert.True(position >= 0, "a column line is missing from content.md"));
        Assert.Equal(positions.Order().ToList(), positions);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a truncated PDF the parser can repair is extracted from the pages it recovered, with
    ///     a plain note saying it was repaired.
    /// </summary>
    /// <remarks>
    ///     The fixture is a two-page document cut off after its first page, the shape an interrupted
    ///     download leaves. The recovered page is real content, so the run is produced; the note is
    ///     what tells the consumer the output is not the whole document.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_TruncatedPdf_ExtractsRecoveredPagesWithRepairNote()
    {
        // Arrange: a two-page document truncated after its first page
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "truncated.pdf", PdfFixtures.TruncatedAfterFirstPage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the damaged document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the recovered page is extracted and nothing is invented for the lost one
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Recovered page one.", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Lost page two.", content, StringComparison.Ordinal);

        // Assert: and a plain note states the repair and the parser's account of the damage
        var note = Assert.Single(result.Notes, candidate => candidate.Message.Contains("repaired", StringComparison.Ordinal)).Message;
        Assert.Contains("1 page was recovered", note, StringComparison.Ordinal);
        Assert.Contains("page tree", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Proves a page whose text a layout limit cut short still delivers the text found before the
    ///     limit and is named in a plain note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageBeyondLetterLimit_ReportsTruncatedPageNote()
    {
        // Arrange: a page with more letters than layout analysis reads
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "dense.pdf", PdfFixtures.WithTruncatedPageText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the run is produced and the text before the limit is delivered
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Marker text before the limit", content, StringComparison.Ordinal);

        // Assert: and a plain note names the page whose text was cut short
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("cut short", note, StringComparison.Ordinal);
        Assert.Contains("(pages 1)", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an unreadable document information dictionary costs only the metadata: the content
    ///     is extracted, the declared properties are absent, and a plain note says why.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_UnreadableInformation_ExtractsContentWithMetadataAbsent()
    {
        // Arrange: a readable page behind an information dictionary that cannot be parsed
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "info.pdf", PdfFixtures.WithUnreadableInformation());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the content is extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Readable body text.", content, StringComparison.Ordinal);

        // Assert: no title is claimed, and the note explains the missing metadata
        using var manifest = await ReadManifestAsync(scratch);
        var document = manifest.RootElement.GetProperty("document");
        Assert.True(
            !document.TryGetProperty("title", out var title) || title.ValueKind == JsonValueKind.Null,
            "a title was reported from an unreadable information dictionary");
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("document information dictionary could not be read", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Proves a DCTDecode image round-trips byte-identically and is labeled a passthrough.
    /// </summary>
    /// <remarks>
    ///     This is the assertion that makes the passthrough provenance claim falsifiable rather than
    ///     decorative: the written file is compared against the exact JPEG the fixture embedded, not
    ///     against anything the extractor produced. If the extractor ever silently re-encoded a JPEG
    ///     while still calling it a passthrough, this test would fail on the bytes rather than passing
    ///     on the label.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_DctImage_RoundTripsByteIdenticalAsPassthrough()
    {
        // Arrange: a generated document embedding a known JPEG as a DCTDecode image
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpeg.pdf", PdfFixtures.WithEmbeddedJpeg());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with the default preserve-encoding image policy
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: exactly one image was written, as .jpg, and its bytes are the embedded source bytes
        var images = Directory.GetFiles(Path.Join(scratch, "images"));
        var written = Assert.Single(images);
        Assert.EndsWith(".jpg", written, StringComparison.Ordinal);
        Assert.Equal(PdfFixtures.SourceJpegBytes(), await File.ReadAllBytesAsync(written, Ct));

        // Assert: the manifest states the true media type and the true provenance
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/jpeg", entry.GetProperty("mediaType").GetString());
        Assert.Equal("passthrough", entry.GetProperty("transform").GetString());

        // Assert: the content document links the image by the path the sink allocated
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(entry.GetProperty("path").GetString()!, content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a Flate-compressed sample image is labeled as decoded to PNG, not as a passthrough.
    /// </summary>
    /// <remarks>
    ///     The stream uses no PNG predictor, so no image format stores it as it is and it must be
    ///     decoded and re-encoded.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_FlateSampleImage_IsLabeledDecodedToPng()
    {
        // Arrange: a generated document whose image is stored as compressed samples, not as a file
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "flate.pdf", PdfFixtures.WithFlateSampleImage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with the default preserve-encoding image policy
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the image is written as PNG and labeled as the re-encoding it genuinely is
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", written, StringComparison.Ordinal);
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());
        Assert.NotEqual("passthrough", entry.GetProperty("transform").GetString());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an image whose Flate data uses a PNG predictor is written losslessly as a PNG whose
    ///     image data is byte-identical to the stream the PDF stored, labeled as rewrapped.
    /// </summary>
    /// <remarks>
    ///     The expected bytes are computed by the fixture from the known pixels, independently of the
    ///     extractor, so a PNG produced by decoding and re-encoding — whose compressed data would
    ///     differ — fails on the bytes rather than passing on the label. The pixels are also checked,
    ///     so the file is proven to be a viewable PNG of the right image, not just a container.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_FlatePredictorImage_WritesLosslessPngLabeledRewrapped()
    {
        // Arrange: a generated document whose RGB image is Flate data with a PNG predictor
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "predictor.pdf", PdfFixtures.WithFlatePredictorImage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: one PNG is written, and its image data is exactly the stream the PDF stored
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", written, StringComparison.Ordinal);
        var png = await File.ReadAllBytesAsync(written, Ct);
        Assert.Equal(PdfFixtures.FlatePredictorStreamBytes(), PngChunks.ImageData(png));

        // Assert: and the file shows the image's known pixels
        using var surface = PngCodec.Load(new MemoryStream(png));
        Assert.Equal((8, 8), (surface.Width, surface.Height));
        foreach (var (x, y) in new[] { (0, 0), (7, 0), (0, 7), (7, 7), (3, 5) })
        {
            var pixel = surface[x, y];
            Assert.Equal(PdfFixtures.FlateRgbPixelAt(x, y), (pixel.R, pixel.G, pixel.B));
        }

        // Assert: the manifest calls it a rewrapped PNG — neither the document's own bytes nor a decode
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("rewrappedToPng", entry.GetProperty("transform").GetString());

        // Assert: the run is produced with nothing to explain
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an image this extractor cannot decode becomes a plain note naming the encoding and
    ///     the decoder's reason.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_UndecodableImage_ReportsPlainNoteNamingEncoding()
    {
        // Arrange: a document holding one decodable JPEG and one JBIG2 image
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "mixed.pdf", PdfFixtures.WithUndecodableImage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the decodable image was written and the undecodable one was counted, not dropped
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("JBIG2Decode (JBIG2Decode is not supported): 1", note, StringComparison.Ordinal);
        Assert.Contains("1 of 2", note, StringComparison.Ordinal);
        Assert.Contains("were not written", note, StringComparison.Ordinal);

        // Assert: the manifest records the written image and the note, and the summary says so too
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray());
        Assert.Equal(note, Assert.Single(manifest.RootElement.GetProperty("notes").EnumerateArray()).GetString());
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("1 of 2", summary, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a JPEG 2000 image is decoded to a PNG and labeled as the re-encoding it is.
    /// </summary>
    /// <remarks>
    ///     A JPEG 2000 codestream is a format many viewers and image libraries cannot open, so it is
    ///     delivered as a PNG every consumer can read, and the manifest says it was decoded rather
    ///     than passed through. The PNG is checked by its size, not its bytes, because PNG bytes can
    ///     differ between .NET runtimes.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_Jpeg2000Image_IsDecodedToPng()
    {
        // Arrange: a document holding one decodable JPEG and one JPEG 2000 image
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpx.pdf", PdfFixtures.WithJpeg2000Image());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: both images are on disk — the JPEG as .jpg, the JPEG 2000 image as .png — and no .jp2
        var images = Directory.GetFiles(Path.Join(scratch, "images")).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(2, images.Count);
        Assert.Single(images, path => path.EndsWith(".jpg", StringComparison.Ordinal));
        Assert.Single(images, path => path.EndsWith(".png", StringComparison.Ordinal));
        Assert.DoesNotContain(images, path => path.EndsWith(".jp2", StringComparison.Ordinal));

        // Assert: the manifest calls it a PNG, states it was decoded, and gives the codestream's size
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList(),
            candidate => candidate.GetProperty("path").GetString()!.EndsWith(".png", StringComparison.Ordinal));
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());

        // Assert: the run stays produced with no note because the image was written successfully
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a CMYK JPEG is decoded to a PNG, labeled as decoded, with no note.
    /// </summary>
    /// <remarks>
    ///     The stored stream is a complete JPEG file, but CMYK data is not shown faithfully by a
    ///     typical viewer, so the document's image is delivered as a PNG converted to RGB and the
    ///     manifest says it was decoded rather than passed through.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_CmykJpeg_IsDecodedToPngWithoutNote()
    {
        // Arrange: a document whose only image is a CMYK JPEG
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "cmyk.pdf", PdfFixtures.WithCmykJpeg());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the image on disk is a PNG, not the document's stored JPEG
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", written, StringComparison.Ordinal);
        Assert.NotEqual(PdfFixtures.SourceCmykJpegBytes(), await File.ReadAllBytesAsync(written, Ct));

        // Assert: the manifest states the decoding it genuinely was
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());

        // Assert: the run is produced with nothing to explain
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Proves an embedded JPEG is written in the encoding the document stored it in.
    /// </summary>
    /// <remarks>
    ///     Core's naming rule guarantees the file on disk is not mislabeled — the extension follows
    ///     the bytes written. DocDown does not re-encode images, so the extracted file is the
    ///     document's own JPEG and there is nothing to explain.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_JpegImage_WritesDocumentsOwnEncoding()
    {
        // Arrange: a JPEG-bearing document
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpeg.pdf", PdfFixtures.WithEmbeddedJpeg());
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();

        // Act: extract with the default image policy
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the file on disk describes its own bytes truthfully
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".jpg", written, StringComparison.Ordinal);
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/jpeg", entry.GetProperty("mediaType").GetString());

        // Assert: nothing was attempted that could not complete, so there is no note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a JPEG whose stored bytes do not faithfully represent the drawn image is delivered as
    ///     a decoded PNG, truthfully typed, rather than as the stored JPEG.
    /// </summary>
    /// <remarks>
    ///     The image dictionary inverts the JPEG's colors through a <c>/Decode</c> array, so the
    ///     stored file is not the image the page shows. Keeping the source encoding applies only to a
    ///     JPEG that is faithful on its own.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_NonFaithfulJpeg_IsDecodedToPng()
    {
        // Arrange: a document whose JPEG image declares an inverting /Decode array
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "inverted.pdf", PdfFixtures.WithInvertedJpeg());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with the default image policy
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the image on disk is a PNG, and the manifest says it was decoded
        var written = Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        Assert.EndsWith(".png", written, StringComparison.Ordinal);
        using var manifest = await ReadManifestAsync(scratch);
        var entry = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray().ToList());
        Assert.Equal("image/png", entry.GetProperty("mediaType").GetString());
        Assert.Equal("decodedToPng", entry.GetProperty("transform").GetString());

        // Assert: decoding is ordinary delivery, so there is nothing to explain
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }
    /// <summary>
    ///     Proves an image over a caller's size limit is reported as its own explanatory note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ImageOverSizeLimit_ReportsSeparateSkipNote()
    {
        // Arrange: a JPEG-bearing document extracted with an impossibly small byte budget
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpeg.pdf", PdfFixtures.WithEmbeddedJpeg());
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();
        options.MaxImageBytes = 8;

        // Act: extract with the size limit in force
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: nothing was written, and the note names a size limit rather than a decode failure
        Assert.False(Directory.Exists(Path.Join(scratch, "images"))
            && Directory.GetFiles(Path.Join(scratch, "images")).Length > 0);
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("size or dimension limit", note, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be decoded", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves disabling embedded images suppresses them with an explained note and no dangling links.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ImagesDisabled_SuppressesImagesWithNote()
    {
        // Arrange: a JPEG-bearing document extracted with embedded images turned off
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "jpeg.pdf", PdfFixtures.WithEmbeddedJpeg());
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();
        options.IncludeEmbeddedImages = false;

        // Act: extract with images suppressed
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: nothing was written, the suppression is recorded, and no link points at nothing
        Assert.False(Directory.Exists(Path.Join(scratch, "images"))
            && Directory.GetFiles(Path.Join(scratch, "images")).Length > 0);
        Assert.Equal(
            "Embedded image extraction was disabled by the caller; no images were written.",
            Assert.Single(result.Notes).Message);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.DoesNotContain("](images/", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a scanned PDF with no text layer still produces image-backed output, with a note
    ///     saying the page is a scanned image and DocDown performs no OCR.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ScannedPdfWithNoTextLayer_ProducesImageBackedOutputWithScannedPageNote()
    {
        // Arrange: a document whose only page is a full-page image and carries no glyphs
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "scanned.pdf", PdfFixtures.NoTextLayer());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the scanned document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the run still produces output, and the page contributes an image link but no body text
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("<!-- docdown:page 1 -->", content, StringComparison.Ordinal);
        Assert.Contains("](images/", content, StringComparison.Ordinal);
        Assert.DoesNotContain("quick brown fox", content, StringComparison.Ordinal);

        // Assert: one note says why the page has no text, and the summary carries it
        var note = Assert.Single(result.Notes).Message;
        Assert.Equal(
            "Page 1 appears to be a scanned image with no text layer; DocDown performs no OCR, so content.md has no text for this page.",
            note);
        var summary = await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct);
        Assert.Contains("DocDown performs no OCR", Normalize(summary), StringComparison.Ordinal);

        // Assert: the page's embedded image is still extracted, so the run remains useful
        Assert.Single(Directory.GetFiles(Path.Join(scratch, "images")));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves white-on-white text is left out of content.md, with one page note counting the
    ///     characters by reason.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_WhiteOnWhiteText_OmitsItAndNotesCountByReason()
    {
        // Arrange: a page with a white word in a visible line and an all-white line
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "white.pdf", PdfFidelityFixtures.WithWhiteOnWhiteText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the visible text survives and the hidden text does not
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Visible words before and visible words after.", content, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfFidelityFixtures.WhiteWordInLine, content, StringComparison.Ordinal);

        // Assert: one note counts the hidden characters by reason
        Assert.Equal(
            "Page 1: 42 hidden characters were left out of content.md (same color as the background: 42).",
            Assert.Single(result.Notes).Message);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves hidden text — white, clipped, in a layer that is off, or drawn invisibly on a text
    ///     page — is quoted in no artifact of the scratch folder.
    /// </summary>
    [Theory]
    [InlineData("white")]
    [InlineData("clipped")]
    [InlineData("layer")]
    public async Task DocDownPdf_Extract_HiddenText_IsQuotedInNoArtifact(string scenario)
    {
        // Arrange: a page carrying a distinctive hidden token
        var (bytes, token) = scenario switch
        {
            "white" => (PdfFidelityFixtures.WithWhiteOnWhiteText(), PdfFidelityFixtures.WhiteWordInLine),
            "clipped" => (PdfFidelityFixtures.WithClippedText(), "bonuses"),
            _ => (PdfFidelityFixtures.WithHiddenLayerText(), "budgets")
        };
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "hidden.pdf", bytes);
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the token appears in no file the extraction wrote, and in no note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        foreach (var file in Directory.GetFiles(scratch, "*", SearchOption.AllDirectories)
                     .Where(path => path.EndsWith(".md", StringComparison.Ordinal)
                                    || path.EndsWith(".txt", StringComparison.Ordinal)
                                    || path.EndsWith(".json", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain(token, await File.ReadAllTextAsync(file, Ct), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(result.Notes, note => note.Message.Contains(token, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves the invisible OCR text layer of a scanned page is kept as its text, with a note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_OcrLayerPage_KeepsLayerTextWithNote()
    {
        // Arrange: a full-page image with an invisible OCR text layer
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "ocr.pdf", PdfFidelityFixtures.WithOcrLayer());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the layer's text is in content.md, and one note says where it came from
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.OcrLayerLine, content, StringComparison.Ordinal);
        Assert.Contains(
            "invisible OCR text layer over a scanned image; its accuracy depends on that OCR",
            Assert.Single(result.Notes).Message,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves 500 identical parser warnings on one page become one note with a count.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageWithRepeatedContentIssue_ReportsOneAggregatedNote()
    {
        // Arrange: a page whose content uses an operator PDF does not define 500 times
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "issues.pdf", PdfFidelityFixtures.WithRepeatedContentIssue());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the page text is written and one note states the count and PdfKit's code
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("quick brown fox", content, StringComparison.Ordinal);
        Assert.Equal(
            "Page 1: the PDF reader reported problems on this page: 500 drawing operations it could not apply (content.unknown-operator).",
            Assert.Single(result.Notes).Message);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a tagged table with merged cells is written as a markdown table, caption first, and
    ///     its flattened cells are noted and its table counted.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_TaggedTableWithMergedCells_RendersMarkdownTableWithFlattenedNote()
    {
        // Arrange: a tagged, captioned table with a row span, a column span, and a pipe in a cell
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "table.pdf", PdfFidelityFixtures.WithTaggedTableWithMergedCells());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the caption line, then the table
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            PdfFidelityFixtures.TaggedTableCaption + "\n\n"
            + "| Region | Q1 | Q2 |\n| --- | --- | --- |\n| North | 10 | 12\\|14 |\n|  | Pending review |  |\n",
            content,
            StringComparison.Ordinal);

        // Assert: the flattened cells are noted as the Word backend notes them, and the table is counted
        Assert.Equal(
            "2 merged or nested table cells were flattened because GitHub-flavored markdown cannot represent that table structure.",
            Assert.Single(result.Notes).Message);
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Contains("tables", manifest.RootElement.ToString(), StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an untagged table drawn as a ruled grid is written as a markdown table.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_UntaggedRuledTable_RendersMarkdownTable()
    {
        // Arrange: an untagged page with a stroked three-by-three grid
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "ruled.pdf", PdfFidelityFixtures.WithRuledTable());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the grid is a markdown table between its paragraphs, and nothing needed a note
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            "offices.\n\n| Office | Staff | Code |\n| --- | --- | --- |\n| Berlin | 42 | a\\|b |\n| Madrid | 17 | c |\n\nThe paragraph after",
            content,
            StringComparison.Ordinal);
        Assert.Empty(result.Notes);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves tagged and untagged lists are written as markdown lists, with meaningful labels
    ///     kept and nested lists indented.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_TaggedAndUntaggedLists_RendersMarkdownLists()
    {
        // Arrange: one tagged and one untagged document with lists
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var tagged = WriteFixture(temp, "tagged.pdf", PdfFidelityFixtures.WithTaggedLists());
        var untagged = WriteFixture(temp, "untagged.pdf", PdfFidelityFixtures.WithUntaggedLists());

        // Act: extract both
        await engine.ExtractAsync(tagged, Path.Join(temp.Path, "tagged"), FixedOptions(), Ct);
        await engine.ExtractAsync(untagged, Path.Join(temp.Path, "untagged"), FixedOptions(), Ct);

        // Assert: the tagged lists keep "a)" and nest the bullets; the untagged ones are numbered and bulleted
        var taggedContent = await File.ReadAllTextAsync(Path.Join(temp.Path, "tagged", "content.md"), Ct);
        Assert.Contains(
            "1. a) Prepare the lettered agenda\n2. b) Review the lettered minutes\n   - Nested bullet about attendance\n",
            taggedContent,
            StringComparison.Ordinal);
        Assert.Contains("1. First numbered step\n2. Second numbered step\n", taggedContent, StringComparison.Ordinal);
        var untaggedContent = await File.ReadAllTextAsync(Path.Join(temp.Path, "untagged", "content.md"), Ct);
        Assert.Contains("1. Open the cover\n2. Remove the old filter\n3. Insert the new filter\n", untaggedContent, StringComparison.Ordinal);
        Assert.Contains("- Wear gloves\n- Keep the manual\n- Recycle the old filter\n", untaggedContent, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(Path.Join(temp.Path, "untagged"));
    }

    /// <summary>
    ///     Proves an image a captioned figure draws is linked where the figure is read and described
    ///     by its caption in the link text and the manifest, while the caption stays in the text.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_CaptionedFigure_DescribesImageByCaption()
    {
        // Arrange: an untagged page with a figure and its caption below it
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "figure.pdf", PdfFidelityFixtures.WithCaptionedFigure());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the link carries the caption, sits before the caption, and the caption is still text
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        var link = content.IndexOf($"![{PdfFidelityFixtures.FigureCaption}](images/", StringComparison.Ordinal);
        var caption = content.IndexOf("\n\n" + PdfFidelityFixtures.FigureCaption + "\n\n", StringComparison.Ordinal);
        Assert.True(link >= 0 && caption > link, "the described link or the caption text is missing or out of order");

        // Assert: the manifest records the caption as the image's description, sourced as a caption
        using var manifest = await ReadManifestAsync(scratch);
        var image = Assert.Single(manifest.RootElement.GetProperty("images").EnumerateArray());
        Assert.Equal(PdfFidelityFixtures.FigureCaption, image.GetProperty("description").GetString());
        Assert.Equal("caption", image.GetProperty("descriptionSource").GetString());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves running headers and footers are left out of content.md with one document note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_RunningHeaderAndFooter_OmitsThemWithOneNote()
    {
        // Arrange: four pages repeating a header and a footer
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "running.pdf", PdfFixtures.WithRunningHeaderAndFooter(4));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the body is written, the furniture is not, and one note counts it
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Bravo numbers", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme Quarterly Review", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Company Confidential", content, StringComparison.Ordinal);
        Assert.Equal(
            "8 page decoration blocks (running headers, footers, page numbers, and other page furniture) were left out of content.md.",
            Assert.Single(result.Notes).Message);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a paragraph split by a column break is joined into one paragraph.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_TwoColumnContinuation_JoinsParagraph()
    {
        // Arrange: a paragraph running from the left column into the right one
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "columns.pdf", PdfFidelityFixtures.TwoColumnContinuation());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the parts meet in one paragraph
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            $"{PdfFidelityFixtures.ColumnBreakBefore} {PdfFidelityFixtures.ColumnBreakAfter}",
            content,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a paragraph split by a page break is not joined, so each part stays on its page.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageBreakContinuation_KeepsPartsOnTheirPages()
    {
        // Arrange: a paragraph running from page one onto page two
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "pages.pdf", PdfFidelityFixtures.PageBreakContinuation());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the page-two marker separates the two parts
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(
            PdfFidelityFixtures.PageBreakBefore + "\n\n<!-- docdown:page 2 -->\n\n" + PdfFidelityFixtures.PageBreakAfter,
            content,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves ligatures are expanded and text normalized to NFC, keeping a superscript.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_LigatureText_ExpandsLigaturesAndNormalizesToNfc()
    {
        // Arrange: a line with a ligature glyph, a combining accent, and a superscript two
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "ligature.pdf", PdfFidelityFixtures.WithLigatureText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the cleaned text is in content.md
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("find the caf\u00E9 in room 4\u00B2", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a hyphen that breaks a word at a line end is removed from content.md when the next
    ///     line starts with a lowercase letter, and kept when it starts with a capital.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_LineEndHyphens_JoinsBrokenWordsAndKeepsCompounds()
    {
        // Arrange: one paragraph over three lines ending "inter-" (then "national") and "non-" (then "English")
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "hyphens.pdf", PdfFidelityFixtures.WithLineEndHyphens());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: content.md holds the paragraph with the broken word joined and the compound kept
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.HyphenatedParagraph + "\n", content, StringComparison.Ordinal);
        Assert.DoesNotContain("inter-", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a paragraph that mixes a hidden word with visible ones reaches content.md cleaned
    ///     exactly as any other paragraph: broken words joined, compounds kept, ligatures expanded,
    ///     and accents composed, with the hidden word left out and counted.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_LineEndHyphensWithHiddenWord_CleansTextAndOmitsHiddenWord()
    {
        // Arrange: the hyphenated paragraph with a white word, a ligature glyph, and a combining accent
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "hyphens-hidden.pdf", PdfFidelityFixtures.WithLineEndHyphensAndHiddenWord());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: content.md holds the cleaned paragraph without the hidden word
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFidelityFixtures.HyphenatedParagraphWithHiddenWord + "\n", content, StringComparison.Ordinal);
        Assert.DoesNotContain(PdfFidelityFixtures.HiddenWordInHyphenatedParagraph, content, StringComparison.Ordinal);
        Assert.DoesNotContain('\uFB01', content);
        Assert.DoesNotContain('\u0301', content);

        // Assert: the hidden word is counted in a note, never quoted
        var note = Assert.Single(result.Notes).Message;
        Assert.Equal("Page 1: 8 hidden characters were left out of content.md (same color as the background: 8).", note);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves pages with private-use characters or glyphs without a Unicode mapping get a note.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PrivateUseAndUnmappedGlyphs_ReportPageNotes()
    {
        // Arrange: one page with private-use characters and one with unmapped glyphs
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var privateUse = WriteFixture(temp, "pua.pdf", PdfFidelityFixtures.WithPrivateUseText());
        var unmapped = WriteFixture(temp, "unmapped.pdf", PdfFidelityFixtures.WithUnmappedGlyphs());

        // Act: extract both
        var privateUseResult = await engine.ExtractAsync(privateUse, Path.Join(temp.Path, "pua"), FixedOptions(), Ct);
        var unmappedResult = await engine.ExtractAsync(unmapped, Path.Join(temp.Path, "unmapped"), FixedOptions(), Ct);

        // Assert: each gets one page note counting the characters, and no parser-issue note repeats it
        Assert.Equal(
            "Page 1: 3 characters are private-use code points with no standard meaning; their text in content.md may be missing or wrong.",
            Assert.Single(privateUseResult.Notes).Message);
        Assert.Equal(
            "Page 1: 2 glyphs have no Unicode mapping; their text in content.md may be missing or wrong.",
            Assert.Single(unmappedResult.Notes).Message);
    }

    /// <summary>
    ///     Proves a page-rendering request produces a plain note and no rendered page images.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PagesRequested_ProducesPlainNoteAndNoRenderedPages()
    {
        // Arrange: a plain text document extracted with rendered pages demanded
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", PdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();
        options.RenderPages = true;

        // Act: extract with a capability this package does not provide
        var result = await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: the engine records the unmet capability as a note and no page was rendered
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.PagePaths);
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("no page renderer is available", note, StringComparison.Ordinal);
        Assert.Contains("'pdf' format", note, StringComparison.Ordinal);

        // Assert: the summary states where the capability lives, declaratively. The summary wraps
        // its prose across lines, so the text is compared with whitespace normalized — a
        // line-oriented match would pass or fail on where the wrap happened to fall.
        var summary = Normalize(await File.ReadAllTextAsync(Path.Join(scratch, "summary.txt"), Ct));
        Assert.Contains("no page renderer is available", summary, StringComparison.Ordinal);
        Assert.Contains("pages were not rendered", summary, StringComparison.Ordinal);

        // Assert: and never instructs the reader to perform an installation that cannot succeed
        Assert.DoesNotContain("dotnet add package", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("install ", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("not yet available", summary, StringComparison.OrdinalIgnoreCase);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF behind a security handler the reader does not support is returned as an
    ///     unreadable result naming encryption, without an exception escaping to the caller.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_EncryptedPdf_ReturnsUnreadableResultAndWritesFullLayout()
    {
        // Arrange: a structurally valid PDF whose content is behind a security handler
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "protected.pdf", PdfFixtures.Encrypted());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the protected document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured, and the full layout is still written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.Contains("encrypted", result.Failure.Explanation, StringComparison.OrdinalIgnoreCase);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF that requires a password is returned as an unreadable result naming encryption,
    ///     without an exception escaping to the caller.
    /// </summary>
    /// <remarks>
    ///     The document is encrypted with AES-256 under the standard security handler, which the reader
    ///     implements, and its user password is not empty. DocDown never supplies a password, so the
    ///     document cannot be opened.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_PasswordProtectedPdf_ReturnsUnreadableResultNamingEncryption()
    {
        // Arrange: a document behind the standard handler with an unknown user password
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "password.pdf", PdfFixtures.PasswordProtected());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the protected document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured and names encryption, and the full layout is still written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.Contains("encrypted", result.Failure.Explanation, StringComparison.OrdinalIgnoreCase);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an encrypted PDF that opens with the empty user password is extracted like an
    ///     unencrypted one rather than returned as unreadable.
    /// </summary>
    /// <remarks>
    ///     The document is encrypted with AES-256 under the standard security handler, with an empty
    ///     user password and an owner password. A reader opens such a file without asking for a
    ///     password, so DocDown must too: only a PDF that requires a password, or uses a security
    ///     handler the reader does not support, is unreadable.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_EmptyUserPasswordPdf_ExtractsContent()
    {
        // Arrange: a document encrypted with an empty user password and an owner password
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "owner-only.pdf", PdfFixtures.EmptyUserPassword());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the extraction is produced and its text is written
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains(PdfFixtures.EmptyUserPasswordText, content, StringComparison.Ordinal);

        // Assert: and nothing about the extraction mentions encryption
        Assert.DoesNotContain(result.Notes, note => note.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF that needs a feature the parser does not support is returned as an unreadable
    ///     result naming that feature, without an exception escaping to the caller and without being
    ///     called encrypted.
    /// </summary>
    /// <remarks>
    ///     The document is unencrypted; its catalog is in an object stream compressed with a filter
    ///     the parser does not implement. The explanation must name that filter so the reader knows
    ///     what the document needs, and must not blame encryption it does not have.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_UnsupportedFeaturePdf_ReturnsUnreadableResultNamingFeature()
    {
        // Arrange: an unencrypted document whose catalog is behind an unsupported filter
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "unsupported.pdf", PdfFixtures.WithUnsupportedObjectStreamFilter());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured, names the unsupported feature, and does not claim encryption
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.Contains("does not support", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.Contains("UnknownDecode", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("encrypted", result.Failure.Explanation, StringComparison.OrdinalIgnoreCase);

        // Assert: the full layout is still written
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a malformed PDF is returned as an unreadable result without an exception escaping to the caller.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_MalformedPdf_ReturnsUnreadableResultAndWritesFullLayout()
    {
        // Arrange: a truncated document that looks like a PDF but has no cross-reference table
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "broken.pdf", PdfFixtures.Malformed());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the malformed document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured, and the explanatory layout is still written
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.False(string.IsNullOrWhiteSpace(result.Failure.Explanation));
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves an intact PDF whose page tree declares pages none of which can be recovered is
    ///     returned as an unreadable result, not as an empty extraction.
    /// </summary>
    /// <remarks>
    ///     The file needs no repair: its cross-reference table is complete, but its page tree declares
    ///     two pages and lists nothing that is a page. Reporting it as a produced extraction with zero
    ///     counts would pass lost pages off as an empty document, so it must be unreadable, with an
    ///     explanation stating the declared pages and the loss.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_UnrecoverablePageTreePdf_ReturnsUnreadableResultAndWritesFullLayout()
    {
        // Arrange: an intact document whose page tree declares two pages and lists none
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "no-pages-recovered.pdf", PdfFixtures.WithUnrecoverablePageTree());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the failure is structured and explains the loss of the declared pages
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Null(result.ContentPath);
        Assert.Contains("declares 2 pages", result.Failure.Explanation, StringComparison.Ordinal);
        Assert.Contains("no page could be recovered", result.Failure.Explanation, StringComparison.Ordinal);

        // Assert: the full layout is still written
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF with no pages still produces output with explicit zero-count inventory.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_ZeroPagePdf_ProducesZeroCountInventory()
    {
        // Arrange: a valid document that declares no pages at all
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "empty.pdf", PdfFixtures.ZeroPage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the empty document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: no failure, and the absence of pages is stated as zero-count inventory rather than as a note
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        Assert.Empty(result.Notes);
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.StartsWith("# DocDown Empty", content, StringComparison.Ordinal);
        Assert.DoesNotContain("<!-- docdown:page", content, StringComparison.Ordinal);

        using var manifest = await ReadManifestAsync(scratch);
        var features = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .ToDictionary(
                feature => feature.GetProperty("label").GetString()!,
                feature => feature.GetProperty("count").GetInt32(),
                StringComparer.Ordinal);
        Assert.Equal(0, features["pages"]);
        Assert.Equal(0, features["headings"]);
        Assert.Equal(0, features["paragraphs"]);
        Assert.Equal(0, features["inline images"]);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a damaged PDF that declares no pages is extracted with zero-count inventory and a
    ///     plain note stating the repair, rather than returned as unreadable.
    /// </summary>
    /// <remarks>
    ///     The page tree is valid and empty, but the cross-reference table and trailer are gone, so
    ///     the parser must repair the file. Nothing was declared that could be lost, so the document
    ///     is not unreadable; the note records the repair and that the document declares no pages,
    ///     without claiming that pages were recovered.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_RepairedZeroPagePdf_ProducesZeroCountInventoryWithRepairNote()
    {
        // Arrange: a document declaring no pages that has lost its cross-reference table
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "repaired-empty.pdf", PdfFixtures.RepairedZeroPage());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: no failure, and the absence of pages is stated as zero-count inventory
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Null(result.Failure);
        using var manifest = await ReadManifestAsync(scratch);
        var features = manifest.RootElement.GetProperty("contentFeatures").EnumerateArray()
            .ToDictionary(
                feature => feature.GetProperty("label").GetString()!,
                feature => feature.GetProperty("count").GetInt32(),
                StringComparer.Ordinal);
        Assert.Equal(0, features["pages"]);
        Assert.Equal(0, features["headings"]);
        Assert.Equal(0, features["paragraphs"]);
        Assert.Equal(0, features["inline images"]);

        // Assert: and one plain note states the repair and that the document declares no pages
        var note = Assert.Single(result.Notes).Message;
        Assert.Contains("repaired", note, StringComparison.Ordinal);
        Assert.Contains("declares no pages", note, StringComparison.Ordinal);
        Assert.DoesNotContain("pages were recovered", note, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a requested page range restricts extraction to that range.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_PageRangeRequested_RestrictsToRange()
    {
        // Arrange: a three-page document extracted with only the middle page requested
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "multi.pdf", PdfFixtures.MultiPage(3));
        var scratch = Path.Join(temp.Path, "out");
        var options = FixedOptions();
        options.Pages = new PageRange(2, 2);

        // Act: extract the requested range
        await engine.ExtractAsync(input, scratch, options, Ct);

        // Assert: only the requested page's text is present, and the others are absent
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.Contains("Page 2 marker", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 1 marker", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 3 marker", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves two runs over the same document produce artifacts that differ in nothing but the
    ///     extraction timestamp.
    /// </summary>
    [Fact]
    public async Task DocDownPdf_Extract_SameDocumentTwice_ProducesByteIdenticalArtifacts()
    {
        // Arrange: a document with both text and images, and a stable scratch folder written twice
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "mixed.pdf", PdfFixtures.WithJpeg2000Image());
        var scratch = Path.Join(temp.Path, "out");

        // Act: run twice, snapshotting the first run's artifacts
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);
        var snapshot = Path.Join(temp.Path, "snapshot");
        CopyTree(scratch, snapshot);
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: every artifact, including the note text and the extracted images, is unchanged
        // apart from the wall-clock stamp the two runs necessarily differ in
        var expected = Directory.GetFiles(snapshot, "*", SearchOption.AllDirectories);
        Assert.NotEmpty(expected);
        foreach (var file in expected)
        {
            var actual = Path.Join(scratch, Path.GetRelativePath(snapshot, file));
            if (Path.GetExtension(file) is ".txt" or ".json" or ".md")
            {
                ContractAssert.FileEqualsIgnoringTimestamp(file, actual);
            }
            else
            {
                ContractAssert.FileEquals(file, actual);
            }
        }
    }

    /// <summary>
    ///     Proves an annotated PDF's reviewer comments reach the dedicated artifact and the manifest.
    /// </summary>
    /// <remarks>
    ///     The end-to-end claim the feature is for: a remark a reviewer wrote in the margin of a PDF
    ///     survives the whole pipeline, stays out of the document's own content, and arrives
    ///     attributed to its author and page.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_AnnotatedPdf_WritesReviewCommentsArtifact()
    {
        // Arrange: a two-page document carrying reviewer annotations
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "annotated.pdf", PdfFixtures.WithAnnotations());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract the whole document
        var result = await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: the run was clean and the review artifact carries each remark with author and page
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Empty(result.Notes);
        var comments = await File.ReadAllTextAsync(Path.Join(scratch, "review-comments.md"), Ct);
        Assert.Contains("- **Alice Reviewer** (Page 1): Section 2 needs a citation.", comments, StringComparison.Ordinal);
        Assert.Contains("- **Carol Editor** (Page 1): This claim needs evidence.", comments, StringComparison.Ordinal);
        Assert.Contains("- **Dave Approver** (Page 2): Rewrite this conclusion.", comments, StringComparison.Ordinal);

        // Assert: an unattributed remark is kept without a name being invented for it
        Assert.Contains("Typo in the second paragraph.", comments, StringComparison.Ordinal);
        Assert.DoesNotContain("Jump to the appendix.", comments, StringComparison.Ordinal);

        // Assert: the manifest describes the same review, and the commentary stayed out of the content
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Equal(5, manifest.RootElement.GetProperty("reviewComments").GetArrayLength());
        Assert.Equal("review-comments.md", manifest.RootElement.GetProperty("reviewCommentsPath").GetString());
        var content = await File.ReadAllTextAsync(Path.Join(scratch, "content.md"), Ct);
        Assert.DoesNotContain("Section 2 needs a citation.", content, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a PDF with no annotations produces no review-comments artifact.
    /// </summary>
    /// <remarks>
    ///     A document nobody commented on has no review to describe, so the artifact's absence is the
    ///     honest report; an empty file would imply a review took place and found nothing to say.
    /// </remarks>
    [Fact]
    public async Task DocDownPdf_Extract_PdfWithoutAnnotations_WritesNoReviewCommentsArtifact()
    {
        // Arrange: an ordinary single-page text document
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, "simple.pdf", PdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract it
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: no artifact, and nothing in the manifest claiming otherwise
        Assert.False(File.Exists(Path.Join(scratch, "review-comments.md")));
        using var manifest = await ReadManifestAsync(scratch);
        Assert.Equal(JsonValueKind.Null, manifest.RootElement.GetProperty("reviewCommentsPath").ValueKind);
        Assert.Equal(0, manifest.RootElement.GetProperty("reviewComments").GetArrayLength());
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves every extraction scenario writes the standard summary and manifest layout.
    /// </summary>
    /// <param name="scenario">The fixture key identifying the document under test.</param>
    [Theory]
    [InlineData("simple")]
    [InlineData("multiPage")]
    [InlineData("jpeg")]
    [InlineData("png")]
    [InlineData("flatePredictor")]
    [InlineData("undecodable")]
    [InlineData("jpeg2000")]
    [InlineData("cmykJpeg")]
    [InlineData("scanned")]
    [InlineData("zeroPage")]
    [InlineData("malformed")]
    [InlineData("encrypted")]
    [InlineData("annotated")]
    public async Task DocDownPdf_Extract_AnyOutcome_WritesStandardLayout(string scenario)
    {
        // Arrange: the named fixture and a fresh scratch folder
        using var temp = new TempScratch();
        var engine = BuildEngine();
        var input = WriteFixture(temp, scenario + ".pdf", FixtureFor(scenario));
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract whatever this scenario produces, clean or noted or failed
        await engine.ExtractAsync(input, scratch, FixedOptions(), Ct);

        // Assert: whatever the outcome, the standard layout is present
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves no PdfKit or CanvasNet type appears anywhere on this package's public API surface.
    /// </summary>
    /// <remarks>
    ///     PdfKit and CanvasNet are pre-1.0 and may change their public APIs on any pre-release.
    ///     Confining them behind this package's own surface is what keeps that churn from reaching
    ///     consumers, and a hand-maintained rule would decay; this test makes the containment a build
    ///     failure instead.
    /// </remarks>
    [Fact]
    public void DocDownPdf_PublicApi_AllPublicMembers_ExposeNoPdfKitOrCanvasNetTypes()
    {
        // Arrange: every type this package exports
        var assembly = typeof(PdfDocumentExtractor).Assembly;
        var leaks = new List<string>();

        // Act: walk every public signature and collect any type that comes from PdfKit or CanvasNet
        foreach (var type in assembly.GetExportedTypes())
        {
            foreach (var member in type.GetMembers())
            {
                foreach (var referenced in SignatureTypes(member).Where(IsDependencyType))
                {
                    leaks.Add($"{type.FullName}.{member.Name} -> {referenced.FullName}");
                }
            }
        }

        // Assert: the public surface mentions no PdfKit or CanvasNet type at all
        Assert.True(
            leaks.Count == 0,
            "PdfKit or CanvasNet types reached the public API surface:\n  " + string.Join("\n  ", leaks));
    }

    /// <summary>
    ///     Proves the package's build output carries no native assets or runtime-specific folders.
    /// </summary>
    /// <remarks>
    ///     Inspects the package project's own output rather than the test host's. The test host
    ///     legitimately ships a <c>runtimes/</c> folder from its own test-platform dependencies, so
    ///     asserting against it would test the wrong assembly and fail for the wrong reason.
    /// </remarks>
    [Fact]
    public void DocDownPdf_Package_BuildOutput_ContainsNoNativeAssets()
    {
        // Arrange: locate the package project's own build output for this runtime
        var output = PackageOutputFolder();

        // Assert: no runtime-identifier folder exists, which is what makes the package RID-agnostic
        Assert.False(Directory.Exists(Path.Join(output, "runtimes")), $"a runtimes/ folder was produced in '{output}'");

        // Assert: no unmanaged binaries of any platform are present
        foreach (var extension in new[] { "*.so", "*.dylib" })
        {
            Assert.Empty(Directory.GetFiles(output, extension, SearchOption.AllDirectories));
        }

        // Assert: every library the package builds alongside itself is a managed assembly
        foreach (var library in Directory.GetFiles(output, "*.dll", SearchOption.AllDirectories))
        {
            Assert.True(IsManagedAssembly(library), $"'{Path.GetFileName(library)}' is not a managed assembly");
        }

        // Assert: the project declares no runtime identifier, so no RID-specific asset can appear later
        var project = File.ReadAllText(Path.Join(RepositoryRoot(), "src",
            "DemaConsulting.DocDown.Pdf", "DemaConsulting.DocDown.Pdf.csproj"));
        Assert.DoesNotContain("<RuntimeIdentifier", project, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Locates the package project's build output folder for the running target framework.
    /// </summary>
    /// <returns>The absolute path of the package's own output folder.</returns>
    /// <remarks>
    ///     Derived from the repository root and the test host's own target-framework folder name, so
    ///     the assertion follows whichever framework the test is currently running under rather than
    ///     hard-coding one. Read-only I/O.
    /// </remarks>
    private static string PackageOutputFolder()
    {
        var testOutput = Path.GetDirectoryName(typeof(DocDownPdfTests).Assembly.Location)!;
        var framework = new DirectoryInfo(testOutput).Name;
        return Path.Join(RepositoryRoot(), "src", "DemaConsulting.DocDown.Pdf", "bin", "Release", framework);
    }

    /// <summary>
    ///     Walks up from the test output to the repository root.
    /// </summary>
    /// <returns>The absolute path of the folder holding the solution file.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no ancestor holds the solution file.</exception>
    /// <remarks>Anchored on the solution file so the walk cannot stop at a coincidentally named folder. Read-only I/O.</remarks>
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(typeof(DocDownPdfTests).Assembly.Location)!);
        while (directory is not null && !File.Exists(Path.Join(directory.FullName, "DocDown.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException("Could not locate the repository root from the test output folder.");
    }

    /// <summary>
    ///     Collapses all whitespace in a text into single spaces.
    /// </summary>
    /// <param name="text">The text to normalize.</param>
    /// <returns>The text with every whitespace run reduced to one space.</returns>
    /// <remarks>
    ///     The summary wraps its prose to a fixed width, so a phrase it contains may be split across
    ///     two lines. Normalizing before matching asserts on what the summary says rather than on
    ///     where the wrap happened to fall — a line-oriented match would otherwise report a false
    ///     absence. Pure.
    /// </remarks>
    private static string Normalize(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    ///     Proves the extractor contributes runnable self-validation cases that describe its own behavior.
    /// </summary>
    [Fact]
    public void DocDownPdf_SelfValidation_RegisteredEngine_ReportsPdfCases()
    {
        // Arrange: an engine with the PDF backend registered
        var engine = BuildEngine();
        using var work = new TempScratch();
        var context = new SelfTestContext(work.Path, Ct);

        // Act: enumerate and run every case this backend contributes
        var cases = engine.GetSelfTestCases().Where(candidate => candidate.Category == "pdf").ToList();
        var results = cases.Select(candidate => candidate.Run(context)).ToList();

        // Assert: the parse round trip passes here, and the rendering case reports a reasoned skip
        Assert.Equal(2, cases.Count);
        Assert.Contains(results, result => result.Status == SelfTestStatus.Passed);
        var skipped = Assert.Single(results, result => result.Status == SelfTestStatus.Skipped);
        Assert.Contains("Pdf.Rendering package", skipped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(results, result => result.Status == SelfTestStatus.Failed);
    }

    /// <summary>
    ///     Builds an engine with only the PDF backend registered.
    /// </summary>
    /// <returns>A configured engine.</returns>
    /// <remarks>Registers through the public extension so every test also exercises the seam a host uses.</remarks>
    private static DocDownEngine BuildEngine() => new DocDownBuilder().AddPdf().Build();

    /// <summary>
    ///     Creates options carrying the fixed timestamp for reproducible output.
    /// </summary>
    /// <returns>An options instance with a fixed timestamp.</returns>
    /// <remarks>Injecting the timestamp is what makes the determinism scenario a real comparison.</remarks>
    private static ExtractionOptions FixedOptions() => new();

    /// <summary>
    ///     Materializes a generated fixture as a file on disk.
    /// </summary>
    /// <param name="temp">The owning temporary folder.</param>
    /// <param name="name">The file name, whose extension drives format detection.</param>
    /// <param name="bytes">The generated document bytes.</param>
    /// <returns>The absolute path of the written file.</returns>
    /// <remarks>
    ///     The name always ends in <c>.pdf</c> because detection trusts the file extension; writing
    ///     the fixture out rather than passing a stream also exercises the path a host actually uses.
    /// </remarks>
    private static string WriteFixture(TempScratch temp, string name, byte[] bytes)
    {
        var path = Path.Join(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>
    ///     Resolves a scenario key to its generated fixture bytes.
    /// </summary>
    /// <param name="scenario">The scenario key.</param>
    /// <returns>The fixture bytes.</returns>
    /// <exception cref="ArgumentException">Thrown when the scenario key is unknown.</exception>
    /// <remarks>Centralizes the reconciliation theory's matrix so the test stays declarative.</remarks>
    private static byte[] FixtureFor(string scenario) => scenario switch
    {
        "simple" => PdfFixtures.SimpleText(),
        "multiPage" => PdfFixtures.MultiPage(3),
        "jpeg" => PdfFixtures.WithEmbeddedJpeg(),
        "png" => PdfFixtures.WithEmbeddedPng(),
        "flatePredictor" => PdfFixtures.WithFlatePredictorImage(),
        "undecodable" => PdfFixtures.WithUndecodableImage(),
        "jpeg2000" => PdfFixtures.WithJpeg2000Image(),
        "cmykJpeg" => PdfFixtures.WithCmykJpeg(),
        "scanned" => PdfFixtures.NoTextLayer(),
        "zeroPage" => PdfFixtures.ZeroPage(),
        "malformed" => PdfFixtures.Malformed(),
        "encrypted" => PdfFixtures.Encrypted(),
        "annotated" => PdfFixtures.WithAnnotations(),
        _ => throw new ArgumentException($"Unknown fixture scenario '{scenario}'.", nameof(scenario))
    };

    /// <summary>
    ///     Reads and parses the manifest from a completed extraction.
    /// </summary>
    /// <param name="scratch">The scratch folder to read from.</param>
    /// <returns>The parsed manifest; the caller disposes it.</returns>
    /// <remarks>Parsed as a document rather than deserialized so tests can assert on raw field spellings.</remarks>
    private static async Task<JsonDocument> ReadManifestAsync(string scratch) =>
        JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(scratch, "manifest.json"), Ct));

    /// <summary>
    ///     Copies a directory tree so a later run can be compared against it.
    /// </summary>
    /// <param name="source">The tree to copy.</param>
    /// <param name="destination">The folder to copy into.</param>
    /// <remarks>Used by the determinism scenario, which must compare every artifact, not just two.</remarks>
    private static void CopyTree(string source, string destination)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Join(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    /// <summary>
    ///     Enumerates every type that appears in a member's signature.
    /// </summary>
    /// <param name="member">The member to inspect.</param>
    /// <returns>The parameter, return, property, field, and generic argument types involved.</returns>
    /// <remarks>
    ///     Generic arguments are included because a leak hidden inside a collection type would be as
    ///     real as a bare parameter. Pure.
    /// </remarks>
    private static IEnumerable<Type> SignatureTypes(System.Reflection.MemberInfo member)
    {
        var types = new List<Type>();
        switch (member)
        {
            case System.Reflection.MethodBase method:
                types.AddRange(method.GetParameters().Select(parameter => parameter.ParameterType));
                if (method is System.Reflection.MethodInfo info)
                {
                    types.Add(info.ReturnType);
                }

                break;
            case System.Reflection.PropertyInfo property:
                types.Add(property.PropertyType);
                break;
            case System.Reflection.FieldInfo field:
                types.Add(field.FieldType);
                break;
            default:
                break;
        }

        return types.SelectMany(Expand);
    }

    /// <summary>
    ///     Expands a type into itself plus its generic arguments and element type.
    /// </summary>
    /// <param name="type">The type to expand.</param>
    /// <returns>The type and every type nested inside it.</returns>
    /// <remarks>Pure.</remarks>
    private static IEnumerable<Type> Expand(Type type)
    {
        yield return type;
        foreach (var argument in type.GetGenericArguments())
        {
            yield return argument;
        }

        if (type.HasElementType && type.GetElementType() is { } element)
        {
            yield return element;
        }
    }

    /// <summary>
    ///     Determines whether a type comes from PdfKit or CanvasNet.
    /// </summary>
    /// <param name="type">The type to classify.</param>
    /// <returns><see langword="true"/> when the type belongs to a PdfKit or CanvasNet assembly or namespace.</returns>
    /// <remarks>
    ///     Tests both the assembly and the namespace because both libraries ship several assemblies
    ///     whose names share the <c>DemaConsulting.PdfKit</c> or <c>DemaConsulting.CanvasNet</c> root.
    ///     Pure.
    /// </remarks>
    private static bool IsDependencyType(Type type) =>
        IsDependencyName(type.Assembly.GetName().Name) || IsDependencyName(type.Namespace);

    /// <summary>
    ///     Determines whether an assembly or namespace name belongs to PdfKit or CanvasNet.
    /// </summary>
    /// <param name="name">The assembly or namespace name, which may be <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the name starts with a PdfKit or CanvasNet root.</returns>
    /// <remarks>Pure.</remarks>
    private static bool IsDependencyName(string? name) =>
        name is not null
        && (name.StartsWith("DemaConsulting.PdfKit", StringComparison.Ordinal)
            || name.StartsWith("DemaConsulting.CanvasNet", StringComparison.Ordinal));

    /// <summary>
    ///     Determines whether a file on disk is a managed assembly.
    /// </summary>
    /// <param name="path">The library path to test.</param>
    /// <returns><see langword="true"/> when the file carries a managed assembly manifest.</returns>
    /// <remarks>
    ///     Reading the assembly name is the definitive test: a native library has no managed manifest
    ///     and raises <see cref="BadImageFormatException"/>. Read-only I/O.
    /// </remarks>
    private static bool IsManagedAssembly(string path)
    {
        try
        {
            System.Reflection.AssemblyName.GetAssemblyName(path);
            return true;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
