using System.IO.Compression;
using DemaConsulting.CanvasNet.Codecs;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf.Tests.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     Unit tests for the PDF image extractor, proving the encoding decision, the provenance it
///     reports for each decision, the plain-language notes for what it could not deliver, suppression,
///     and the size limits.
/// </summary>
/// <remarks>
///     These tests drive the internal extractor directly against a <see cref="RecordingSink"/>, so
///     the <see cref="ImageHint"/> the unit actually supplied can be inspected rather than inferred
///     from the manifest. That matters most for provenance: the system tests prove the label reaches
///     the manifest, and these prove the label originated here, honestly, per image.
/// </remarks>
public class PdfImageExtractorTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a stored JPEG is passed through unchanged and labeled as such.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_AddImage_DctImage_SetsPassthroughTransformHint()
    {
        // Arrange: a document whose image is stored as a complete JPEG file
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithEmbeddedJpeg(), sink);

        // Assert: one image, handed over as the exact source bytes, with the honest media type
        Assert.Equal(1, result.Found);
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal(PdfFixtures.SourceJpegBytes(), recorded.Content);
        Assert.Equal("image/jpeg", recorded.Hint.MediaType);

        // Assert: and labeled a passthrough, which the byte comparison above makes falsifiable
        Assert.Equal(ImageTransform.Passthrough, recorded.Hint.Transform);
    }

    /// <summary>
    ///     Proves a compressed-sample image is re-encoded and labeled as such.
    /// </summary>
    /// <remarks>
    ///     The Flate stream uses no PNG predictor, so no image format stores it as it is: the lossless
    ///     export is refused and the image is decoded.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_AddImage_FlateImage_SetsDecodedToPngTransformHint()
    {
        // Arrange: a document whose image is stored as a Flate-compressed sample buffer
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithFlateSampleImage(), sink);

        // Assert: the bytes handed over are a PNG and are labeled as the re-encoding they are
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.NotEqual(ImageTransform.Passthrough, recorded.Hint.Transform);

        // Assert: and they really are a PNG of the embedded image's size and pixels
        AssertFlateRgbPixels(recorded.Content);
    }

    /// <summary>
    ///     Proves an image whose Flate data uses a PNG predictor is written as a PNG whose image data
    ///     is byte-identical to the stored stream, with no pixel decoded.
    /// </summary>
    /// <remarks>
    ///     The expected bytes come from the fixture, computed from the known pixels independently of
    ///     PdfKit and of this unit, so a PNG re-encoded from decoded pixels — whose compressed data
    ///     would differ — fails on the bytes.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImage_WritesPngWhoseImageDataIsTheStreamData()
    {
        // Arrange: a document whose RGB image is Flate data with a PNG predictor
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithFlatePredictorImage(), sink);

        // Assert: one PNG is written, with nothing to explain
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Empty(sink.Notes);

        // Assert: its image data is exactly the stream the PDF stored, inside a minimal PNG container
        Assert.Equal(PdfFixtures.FlatePredictorStreamBytes(), PngChunks.ImageData(recorded.Content));
        Assert.Equal(["IHDR", "IDAT", "IEND"], PngChunks.Types(recorded.Content));

        // Assert: and it shows the image's known pixels
        AssertFlateRgbPixels(recorded.Content);
    }

    /// <summary>
    ///     Proves a losslessly exported PNG is labeled as rewrapped, with the image's size.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_AddImage_FlatePredictorImage_SetsRewrappedToPngTransformHint()
    {
        // Arrange: a document whose RGB image is Flate data with a PNG predictor
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorImage(), sink);

        // Assert: the label is neither a passthrough of the document's bytes nor a decode
        var hint = Assert.Single(sink.Images).Hint;
        Assert.Equal(ImageTransform.RewrappedToPng, hint.Transform);
        Assert.Equal(8, hint.WidthPx);
        Assert.Equal(8, hint.HeightPx);
    }

    /// <summary>
    ///     Proves a PNG that PdfKit's own writer embedded is written back losslessly, showing the
    ///     source PNG's pixels.
    /// </summary>
    /// <remarks>
    ///     The realistic producer case: a PDF writer stores a PNG's compressed data with a PNG
    ///     predictor, so the extractor recovers a PNG without decoding it.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_WriterEmbeddedPng_WritesRewrappedPngOfTheSourcePixels()
    {
        // Arrange: a document built by PdfKit's writer from a known PNG
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithEmbeddedPng(), sink);

        // Assert: the image is a rewrapped PNG
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.RewrappedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        // Assert: and every pixel matches the source PNG the document was built from
        using var expected = PngCodec.Load(new MemoryStream(PdfFixtures.SourcePngBytes()));
        using var actual = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        for (var y = 0; y < expected.Height; y++)
        {
            for (var x = 0; x < expected.Width; x++)
            {
                Assert.Equal(
                    (expected[x, y].R, expected[x, y].G, expected[x, y].B),
                    (actual[x, y].R, actual[x, y].G, actual[x, y].B));
            }
        }
    }

    /// <summary>
    ///     Proves a PNG-predictor image with a soft mask is decoded with the mask as alpha rather
    ///     than exported without it.
    /// </summary>
    /// <remarks>
    ///     A PNG cannot carry a separate soft mask, so PdfKit refuses the export; were it accepted,
    ///     the image would be labeled rewrapped and lose its transparency.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithSoftMask_DecodesToPngWithAlpha()
    {
        // Arrange: a PNG-predictor image carrying a soft mask
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithSoftMask(), sink);

        // Assert: the image is decoded, and its alpha channel is the mask
        AssertDecodedWithLeftHalfTransparent(sink);
    }

    /// <summary>
    ///     Proves a PNG-predictor image with an explicit stencil mask is decoded with the mask as
    ///     alpha rather than exported without it.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithStencilMask_DecodesToPngWithAlpha()
    {
        // Arrange: a PNG-predictor image carrying a stencil /Mask stream
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithStencilMask(), sink);

        // Assert: the image is decoded, and its alpha channel is the stencil
        AssertDecodedWithLeftHalfTransparent(sink);
    }

    /// <summary>
    ///     Proves a PNG-predictor image with a color-key mask range is decoded with the mask as alpha.
    /// </summary>
    /// <remarks>
    ///     A PNG transparency chunk names exact colors only, so a range is a mask a PNG cannot
    ///     represent and the export is refused.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithColorKeyRange_DecodesToPngWithAlpha()
    {
        // Arrange: a PNG-predictor image whose color-key mask hides the two leftmost columns
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithColorKeyRange(), sink);

        // Assert: the image is decoded, not rewrapped
        var recorded = Assert.Single(sink.Images);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        // Assert: and the keyed columns are transparent while the rest stay opaque
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        foreach (var (x, y) in new[] { (0, 0), (1, 7), (2, 0), (7, 7) })
        {
            Assert.Equal(x < 2 ? 0 : 255, surface[x, y].A);
        }
    }

    /// <summary>
    ///     Proves a PNG-predictor image with an inverting <c>/Decode</c> array is decoded as the page
    ///     draws it rather than exported with its colors un-inverted.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithDecodeArray_DecodesInvertedPng()
    {
        // Arrange: a PNG-predictor image whose decode array inverts every component
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithDecodeArray(), sink);

        // Assert: the image is decoded, not rewrapped
        var recorded = Assert.Single(sink.Images);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        // Assert: and its pixels are the inverted samples the page shows
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        foreach (var (x, y) in new[] { (0, 0), (7, 0), (0, 7), (3, 5) })
        {
            var (red, green, blue) = PdfFixtures.FlateRgbPixelAt(x, y);
            Assert.Equal(((byte)(255 - red), (byte)(255 - green), (byte)(255 - blue)), (surface[x, y].R, surface[x, y].G, surface[x, y].B));
        }
    }

    /// <summary>
    ///     Proves a PNG-predictor image whose stream is truncated is not written as a damaged PNG and
    ///     is reported as undecodable with the decoder's reason.
    /// </summary>
    /// <remarks>
    ///     PdfKit's export refuses the damaged stream (<c>export.corrupt-data</c>), and the refusal
    ///     sends the image to the decoder like any other. Run end to end through PdfKit and CanvasNet,
    ///     this proves no damaged PNG is ever written for it: nothing is written, and the note carries
    ///     CanvasNet's own reason, which names the truncation.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithTruncatedData_ReportsUndecodableNotWritten()
    {
        // Arrange: a PNG-predictor image that has lost the second half of its stream
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithTruncatedData(), sink);

        // Assert: nothing is written for it
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);

        // Assert: and the note is a decoding note naming the encoding, a reason, and the image
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.Contains("FlateDecode (", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);

        // Assert: and the reason is the decoder's own, which names the truncation
        Assert.Contains("truncated", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a PNG-predictor image whose stream ends with a wrong zlib checksum is decoded to a
    ///     valid PNG rather than rewrapped into one strict PNG readers reject.
    /// </summary>
    /// <remarks>
    ///     Every row inflates, so only a checksum check catches the damage; PdfKit's export verifies
    ///     it and refuses the stream (<c>export.corrupt-data</c>). Run end to end through PdfKit and
    ///     CanvasNet, this proves no damaged PNG is written: the image decoder recovers the pixels as
    ///     a PDF viewer does, so the delivered PNG is the decoded one, its own image data passes a
    ///     checksum-verifying inflate, and it shows the image's known pixels.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithBadChecksum_DecodesToPngNotRewrapped()
    {
        // Arrange: a PNG-predictor image whose Adler-32 checksum is wrong
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithBadChecksum(), sink);

        // Assert: one PNG is written, decoded rather than rewrapped, with nothing to explain
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        // Assert: its image data is a valid zlib stream, and it shows the image's known pixels
        AssertImageDataInflatesWithValidChecksum(recorded.Content);
        AssertFlateRgbPixels(recorded.Content);
    }

    /// <summary>
    ///     Proves a PNG-predictor image whose stream lacks its zlib checksum is not rewrapped.
    /// </summary>
    /// <remarks>
    ///     A lenient inflate accepts a stream that stops before its checksum, but a strict PNG reader
    ///     does not; PdfKit's export refuses it (<c>export.corrupt-data</c>). Run end to end through
    ///     PdfKit and CanvasNet, this proves the stream without a checksum is never reused in a written PNG:
    ///     the image is still delivered, by the decoder, as a PNG with a valid stream of its own.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithoutChecksum_DecodesToPngNotRewrapped()
    {
        // Arrange: a PNG-predictor image whose stream stops before its Adler-32 checksum
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithoutChecksum(), sink);

        // Assert: the image is decoded rather than rewrapped, and its own stream is valid
        var recorded = Assert.Single(sink.Images);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        AssertImageDataInflatesWithValidChecksum(recorded.Content);
        Assert.NotEqual(PdfFixtures.FlatePredictorStreamBytes()[..^4], PngChunks.ImageData(recorded.Content));
    }

    /// <summary>
    ///     Proves a PNG-predictor image with a row tagged by an unknown filter type is not written as
    ///     a rewrapped PNG.
    /// </summary>
    /// <remarks>
    ///     The stream is otherwise intact and its checksum correct, so only a row-tag check stops
    ///     the export; every PNG reader rejects such a row, and PdfKit's export refuses it
    ///     (<c>export.corrupt-data</c>). Run end to end through PdfKit and CanvasNet, this proves no
    ///     damaged PNG is written: nothing is written, and the decoder reports the image.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithBadRowFilter_ReportsUndecodableNotRewrapped()
    {
        // Arrange: a PNG-predictor image whose fourth row is tagged with filter type 7
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithBadRowFilter(), sink);

        // Assert: nothing is written for it
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);

        // Assert: and the note is a decoding note naming the encoding and the image
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.Contains("FlateDecode (", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a PNG-predictor image whose intact stream inflates to one row more than its height
    ///     is decoded to a valid PNG rather than rewrapped into one whose data contradicts its header.
    /// </summary>
    /// <remarks>
    ///     The stream is a complete zlib stream with a correct checksum and valid row tags, so only a
    ///     length check catches it; PdfKit's export refuses it (<c>export.length-mismatch</c>). Run end
    ///     to end through PdfKit and CanvasNet, this proves the stored stream is not reused: the
    ///     decoder reads the rows the image declares, so the delivered PNG is the decoded one and shows
    ///     the image's known pixels.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithExtraRow_DecodesToPngNotRewrapped()
    {
        // Arrange: a PNG-predictor image whose intact stream carries a ninth row
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithExtraRow(), sink);

        // Assert: one PNG is written, decoded rather than rewrapped, with nothing to explain
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        // Assert: its image data is a valid zlib stream of its own, and it shows the image's known pixels
        AssertImageDataInflatesWithValidChecksum(recorded.Content);
        Assert.NotEqual(
            PdfFixtures.FlatePredictorExtraRowStreamBytes(), PngChunks.ImageData(recorded.Content));
        AssertFlateRgbPixels(recorded.Content);
    }

    /// <summary>
    ///     Proves a PNG-predictor image whose intact zlib stream is followed by extra bytes is decoded
    ///     to a valid PNG rather than rewrapped into one that carries the extra bytes.
    /// </summary>
    /// <remarks>
    ///     The zlib stream itself is complete, its checksum correct and its rows valid, so only the
    ///     bytes after its end are wrong; PdfKit's export refuses such data. Run end to end through
    ///     PdfKit and CanvasNet, this proves the stored data is not reused: the decoder stops at the
    ///     end of the zlib stream, so the delivered PNG is the decoded one and shows the image's known
    ///     pixels.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithTrailingBytes_DecodesToPngNotRewrapped()
    {
        // Arrange: a PNG-predictor image whose intact zlib stream is followed by unrelated bytes
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithTrailingBytes(), sink);

        // Assert: one PNG is written, decoded rather than rewrapped, with nothing to explain
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        // Assert: its image data is a valid zlib stream of its own, and it shows the image's known pixels
        AssertImageDataInflatesWithValidChecksum(recorded.Content);
        Assert.NotEqual(
            PdfFixtures.FlatePredictorTrailingBytesStreamBytes(), PngChunks.ImageData(recorded.Content));
        AssertFlateRgbPixels(recorded.Content);
    }

    /// <summary>
    ///     Proves a PNG-predictor palette image is written as a rewrapped PNG palette image.
    /// </summary>
    /// <remarks>
    ///     A palette image has one sample, the index, per pixel, so this exercises the one-channel
    ///     row length of PdfKit's export with a color image.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorIndexedImage_WritesRewrappedPaletteImage()
    {
        // Arrange: a PNG-predictor image in an /Indexed color space
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorIndexedImage(), sink);

        // Assert: one rewrapped PNG with a palette, carrying the stored stream unchanged
        var recorded = Assert.Single(sink.Images);
        Assert.Equal(ImageTransform.RewrappedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);
        Assert.Equal(["IHDR", "PLTE", "IDAT", "IEND"], PngChunks.Types(recorded.Content));
        Assert.Equal(PdfFixtures.IndexedPredictorStreamBytes(), PngChunks.ImageData(recorded.Content));

        // Assert: and it shows the palette colors the indices select
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        foreach (var (x, y) in new[] { (0, 0), (1, 0), (0, 7), (7, 7), (3, 5) })
        {
            Assert.Equal(PdfFixtures.IndexedPixelAt(x, y), (surface[x, y].R, surface[x, y].G, surface[x, y].B));
        }
    }

    /// <summary>
    ///     Proves a PNG-predictor grayscale image is written as a rewrapped grayscale PNG.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorGrayImage_WritesRewrappedGrayImage()
    {
        // Arrange: a PNG-predictor image in DeviceGray
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorGrayImage(), sink);

        // Assert: one rewrapped PNG carrying the stored stream unchanged
        var recorded = Assert.Single(sink.Images);
        Assert.Equal(ImageTransform.RewrappedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);
        Assert.Equal(PdfFixtures.GrayPredictorStreamBytes(), PngChunks.ImageData(recorded.Content));

        // Assert: and it shows the known gray levels
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        foreach (var (x, y) in new[] { (0, 0), (7, 0), (0, 7), (7, 7), (3, 5) })
        {
            var gray = PdfFixtures.GrayPixelAt(x, y);
            Assert.Equal((gray, gray, gray), (surface[x, y].R, surface[x, y].G, surface[x, y].B));
        }
    }

    /// <summary>
    ///     Proves a PNG-predictor image with a color-key mask of one exact color is written as a
    ///     rewrapped PNG whose transparency chunk keys that color.
    /// </summary>
    /// <remarks>
    ///     Unlike a key range, one exact color is what a PNG <c>tRNS</c> chunk expresses, so the
    ///     export keeps the image's transparency and needs no decode.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageWithExactColorKey_WritesRewrappedPngWithTransparency()
    {
        // Arrange: a PNG-predictor image whose color key hides only its top-left color
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithFlatePredictorImageWithExactColorKey(), sink);

        // Assert: one rewrapped PNG with a transparency chunk, carrying the stored stream unchanged
        var recorded = Assert.Single(sink.Images);
        Assert.Equal(ImageTransform.RewrappedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);
        Assert.Contains("tRNS", PngChunks.Types(recorded.Content));
        Assert.Equal(PdfFixtures.FlatePredictorStreamBytes(), PngChunks.ImageData(recorded.Content));

        // Assert: and only the keyed pixel is transparent
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        foreach (var (x, y) in new[] { (0, 0), (1, 0), (0, 1), (7, 7) })
        {
            Assert.Equal(x == 0 && y == 0 ? 0 : 255, surface[x, y].A);
        }
    }
    /// <summary>
    ///     Proves a CCITT image PdfKit could wrap in a TIFF file is decoded to PNG instead.
    /// </summary>
    /// <remarks>
    ///     Only a PNG export is ever written: many consumers cannot open a TIFF file, so the export is
    ///     discarded and the image decoded.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_CcittImageExportableAsTiff_DecodesToPngNotTiff()
    {
        // Arrange: a CCITT Group 3 image with end-of-line codes, which PdfKit can export as TIFF
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithCcittGroup3EndOfLineImage(), sink);

        // Assert: the image is a decoded PNG, never a TIFF
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        // Assert: and its pixels are the coded rows, white left and black right
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        foreach (var (x, y) in new[] { (0, 0), (3, 4), (4, 0), (7, 7) })
        {
            Assert.Equal(PdfFixtures.CcittGrayAt(x, y), surface[x, y].R);
        }
    }

    /// <summary>
    ///     Proves the hint carries the provenance fields the manifest records.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_AddImage_AnyImage_PopulatesHintProvenanceFields()
    {
        // Arrange: a single-page document with one embedded image
        var sink = new RecordingSink();

        // Act: extract its images
        await ExtractAsync(PdfFixtures.WithEmbeddedJpeg(), sink);

        // Assert: the dimensions, source page, and a stable source reference are all supplied
        var hint = Assert.Single(sink.Images).Hint;
        Assert.Equal(8, hint.WidthPx);
        Assert.Equal(8, hint.HeightPx);
        Assert.Equal(1, hint.SourcePage);
        Assert.Equal("page 1 image 1", hint.SourceRef);
    }

    /// <summary>
    ///     Proves a JPEG 2000 image is decoded to PNG and labeled as the re-encoding it is.
    /// </summary>
    /// <remarks>
    ///     PNG bytes can differ between .NET runtimes, so the written image is checked by decoding it
    ///     and comparing its pixels with the lossless codestream's known content, not by its bytes.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_AddImage_JpxImage_SetsDecodedToPngTransformHint()
    {
        // Arrange: a document with one JPEG and one JPEG 2000 image
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithJpeg2000Image(), sink);

        // Assert: both images reached the output, so neither is a loss
        Assert.Equal(2, result.Found);
        Assert.Equal(2, result.Written);
        Assert.Equal(2, sink.Images.Count);

        // Assert: the JPEG 2000 image is a PNG, labeled as decoded, with the codestream's size
        var recorded = sink.Images[1];
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Equal(8, recorded.Hint.WidthPx);
        Assert.Equal(8, recorded.Hint.HeightPx);

        // Assert: and its pixels are the codestream's, corner to corner
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal(8, surface.Width);
        Assert.Equal(8, surface.Height);
        foreach (var (x, y) in new[] { (0, 0), (7, 0), (0, 7), (7, 7), (3, 5) })
        {
            var expected = PdfFixtures.Jpeg2000PixelAt(x, y);
            var actual = surface[x, y];
            Assert.Equal(expected, (actual.R, actual.G, actual.B));
        }
    }

    /// <summary>
    ///     Proves an undecodable image is counted and named rather than dropped.
    /// </summary>
    /// <remarks>
    ///     The JBIG2 image's data is malformed, so the decoder, which reads JBIG2, reports it as
    ///     invalid image data; its reason is quoted after the encoding, whatever its wording.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt()
    {
        // Arrange: a document with one decodable JPEG and one malformed JBIG2 image
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithUndecodableImage(), sink);

        // Assert: the decodable image was delivered and the other was not silently omitted
        Assert.Equal(2, result.Found);
        Assert.Equal(1, result.Written);
        Assert.Single(sink.Images);

        // Assert: the note names the encoding, the decoder's reason, the count, and the consequence
        var note = SingleNoteMessage(sink);
        Assert.Contains("JBIG2Decode (", note, StringComparison.Ordinal);
        Assert.Contains("): 1", note, StringComparison.Ordinal);
        Assert.Contains("1 of 2", note, StringComparison.Ordinal);
        Assert.Contains("were not written", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a JBIG2 image is decoded to a PNG with its pixels, labeled as decoded, with no note.
    /// </summary>
    /// <remarks>
    ///     The image is an 8 by 8 MMR-coded generic region whose four left columns are black, so the
    ///     PNG must be dark on the left and light on the right, as the page draws it.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_Jbig2Image_DecodesToPng()
    {
        // Arrange: a document with one JPEG and one JBIG2 image
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithJbig2Image(), sink);

        // Assert: both images reached the output, and nothing needed a note
        Assert.Equal(2, result.Found);
        Assert.Equal(2, result.Written);
        Assert.Equal(2, sink.Images.Count);
        Assert.Empty(sink.Notes);

        // Assert: the JBIG2 image is a PNG, labeled as decoded, with the region's size
        var recorded = sink.Images[1];
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Equal(8, recorded.Hint.WidthPx);
        Assert.Equal(8, recorded.Hint.HeightPx);

        // Assert: and its pixels are the region's, black on the left and white on the right
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var pixel = surface[x, y];
                var black = PdfFixtures.Jbig2IsBlackAt(x, y);
                Assert.True(black ? pixel.R < 64 : pixel.R > 191, $"pixel ({x}, {y}) is {pixel.R}, expected {(black ? "black" : "white")}");
            }
        }
    }

    /// <summary>
    ///     Proves JBIG2 images coded with shared <c>/JBIG2Globals</c> segments, a symbol dictionary and
    ///     text region, and a refinement region are each decoded to a PNG of exactly the page the
    ///     independent decoders produced, labeled as decoded, with no note.
    /// </summary>
    /// <param name="vector">The name of the known-answer vector (see <see cref="PdfFixtures.Jbig2Vectors"/>).</param>
    /// <remarks>
    ///     The vectors are CanvasNet's known-answer fixtures, whose expected pages were decoded by
    ///     pdf.js, poppler, and PDFium; the PNG's pixels are packed as those pages were and compared by
    ///     size, black-pixel count, and digest.
    /// </remarks>
    [Theory]
    [InlineData("globals")]
    [InlineData("text-global-dictionary")]
    [InlineData("refine-region-page-t0")]
    public async Task PdfImageExtractor_Extract_Jbig2ImageWithGlobalsTextOrRefinement_DecodesToKnownPage(string vector)
    {
        // Arrange: a document with the vector's one JBIG2 image, and the page it must decode to
        var sink = new RecordingSink();
        var expected = PdfFixtures.Jbig2Vectors[vector];

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithJbig2Vector(vector), sink);

        // Assert: the image reached the output as a PNG, labeled as decoded, with no note
        Assert.Equal(1, result.Found);
        Assert.Equal(1, result.Written);
        Assert.Empty(sink.Notes);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Equal(expected.Width, recorded.Hint.WidthPx);
        Assert.Equal(expected.Height, recorded.Hint.HeightPx);

        // Assert: its pixels are exactly the expected page
        var page = PdfFixtures.DescribeBlackAndWhitePng(recorded.Content);
        Assert.Equal((expected.Width, expected.Height), (page.Width, page.Height));
        Assert.Equal(expected.BlackPixels, page.BlackPixels);
        Assert.Equal(expected.PackedRowsSha256, page.PackedRowsSha256);
    }

    /// <summary>
    ///     Proves a size-limit skip is a distinct note from a decode failure.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_ImageOverByteLimit_ReportsSizeNoteDistinctFromDecodeFailure()
    {
        // Arrange: a JPEG-bearing document with an impossibly small byte budget
        var sink = new RecordingSink();
        var options = new ExtractionOptions { MaxImageBytes = 8 };

        // Act: extract with the limit in force
        var result = await ExtractAsync(PdfFixtures.WithEmbeddedJpeg(), sink, options);

        // Assert: nothing written, and the note names a limit rather than an undecodable encoding
        Assert.Equal(0, result.Written);
        var note = SingleNoteMessage(sink);
        Assert.Contains("size or dimension limit", note, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be decoded", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a dimension limit skips the image the same way a byte limit does.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_ImageOverDimensionLimit_ReportsCountedSizeNote()
    {
        // Arrange: an 8x8 image excluded by a four-pixel dimension limit
        var sink = new RecordingSink();
        var options = new ExtractionOptions { MaxImageDimensionPx = 4 };

        // Act: extract with the limit in force
        var result = await ExtractAsync(PdfFixtures.WithEmbeddedJpeg(), sink, options);

        // Assert: the image is skipped and counted rather than written or silently ignored
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        var note = SingleNoteMessage(sink);
        Assert.Contains("1 of 1", note, StringComparison.Ordinal);
        Assert.Contains("size or dimension limit", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a JPEG stored in a PDF is written in its own encoding, with nothing to explain.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_JpegImage_WritesSourceEncodingWithoutNote()
    {
        // Arrange: a JPEG-bearing document
        var sink = new RecordingSink();

        // Act: extract with the default options
        var result = await ExtractAsync(PdfFixtures.WithEmbeddedJpeg(), sink, new ExtractionOptions());

        // Assert: the image is delivered, truthfully, as the JPEG it is, and nothing is reported
        Assert.Equal(1, result.Written);
        Assert.Equal("image/jpeg", Assert.Single(sink.Images).Hint.MediaType);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a JPEG 2000 image is delivered as a PNG with nothing to explain.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_Jpeg2000Image_WritesPngWithoutNote()
    {
        // Arrange: a document holding a JPEG and a JPEG 2000 image
        var sink = new RecordingSink();

        // Act: extract with the default options
        var result = await ExtractAsync(PdfFixtures.WithJpeg2000Image(), sink, new ExtractionOptions());

        // Assert: both images are delivered — the JPEG as itself, the JPEG 2000 image as a PNG — and nothing is reported
        Assert.Equal(2, result.Written);
        Assert.Equal("image/jpeg", sink.Images[0].Hint.MediaType);
        Assert.Equal("image/png", sink.Images[1].Hint.MediaType);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a CMYK JPEG is decoded to PNG rather than written as its stored bytes, with nothing
    ///     to explain.
    /// </summary>
    /// <remarks>
    ///     The stored stream is a complete JPEG file, but four-component data is not shown faithfully
    ///     by a typical viewer, so the honest delivery is a PNG converted to RGB, labeled as decoded.
    ///     The comparison with the stored bytes makes "not passed through" falsifiable.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_CmykJpeg_DecodesToPngWithoutNote()
    {
        // Arrange: a document whose only image is a CMYK JPEG
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithCmykJpeg(), sink);

        // Assert: the image is written as a decoded PNG of its size, not as the stored JPEG
        Assert.Equal(1, result.Found);
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.NotEqual(PdfFixtures.SourceCmykJpegBytes(), recorded.Content);
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal(8, surface.Width);
        Assert.Equal(8, surface.Height);

        // Assert: and decoding it is ordinary delivery, with nothing to explain
        Assert.Empty(sink.Notes);
    }
    /// <summary>
    ///     Proves a JPEG whose stored bytes do not faithfully represent the drawn image is decoded to
    ///     PNG rather than passed through.
    /// </summary>
    /// <remarks>
    ///     The image dictionary inverts every component through its <c>/Decode</c> array, so the
    ///     stored JPEG file shows different colors from the page. Passing it through would deliver an
    ///     image the document never showed; the honest delivery is a decoded PNG labeled as such.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_JpegWithDecodeInversion_DecodesToPngInsteadOfPassthrough()
    {
        // Arrange: a document whose JPEG image declares an inverting /Decode array
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithInvertedJpeg(), sink);

        // Assert: the image is written as a decoded PNG, not as the stored JPEG bytes
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.NotEqual(PdfFixtures.SourceJpegBytes(), recorded.Content);
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal(8, surface.Width);
        Assert.Equal(8, surface.Height);

        // Assert: and decoding it is ordinary delivery, with nothing to explain
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a JPEG with a soft mask is delivered as a PNG whose alpha channel is the mask, not
    ///     as the stored JPEG file.
    /// </summary>
    /// <remarks>
    ///     The JPEG on its own would pass through, but its <c>/SMask</c> makes half of it transparent
    ///     on the page. A JPEG file cannot carry that, so the faithful delivery is a PNG with the mask
    ///     as alpha, labeled as decoded; its alpha is checked against the mask the fixture holds.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_JpegWithSoftMask_DecodesToPngWithAlpha()
    {
        // Arrange: a document whose RGB JPEG carries a soft mask
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithSoftMaskedJpeg(), sink);

        // Assert: the image is written as a decoded PNG, not as the stored JPEG bytes
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.NotEqual(PdfFixtures.SourceJpegBytes(), recorded.Content);

        // Assert: and its alpha channel is the soft mask, transparent left and opaque right
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal(8, surface.Width);
        Assert.Equal(8, surface.Height);
        foreach (var (x, y) in new[] { (0, 0), (3, 7), (4, 0), (7, 7) })
        {
            Assert.Equal(PdfFixtures.SoftMaskAlphaAt(x, y), surface[x, y].A);
        }

        // Assert: decoding is ordinary delivery, with nothing to explain
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a JPEG the decoder refuses for a reason other than its JPEG data is reported as
    ///     undecodable rather than written as its stored JPEG file.
    /// </summary>
    /// <remarks>
    ///     The JPEG data is decodable, but the page draws it through a DeviceN color space whose tint
    ///     transform the decoder does not support, so the decoder reports an unsupported feature, not
    ///     unsupported JPEG data. The stored file does not show what the page draws, so it must not be
    ///     written; the note carries DocDown's phrase for the decoder's reason code instead, never the
    ///     decoder's own text, which names a value of the document.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_JpegUnsupportedForNonJpegReason_ReportsUndecodable()
    {
        // Arrange: a document whose JPEG is drawn through an unsupported tint transform
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithJpegThroughUnsupportedTintTransform(), sink);

        // Assert: nothing is written for it
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);

        // Assert: and the note is a decoding note naming the encoding and the reason by its kind
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.Contains("DCTDecode (unsupported image feature)", note, StringComparison.Ordinal);
        Assert.DoesNotContain("FunctionType", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an image whose filter and color space names are planted instructions is reported as
    ///     undecodable by the kind of its filter and reason, without repeating either name.
    /// </summary>
    /// <remarks>
    ///     A PDF name is chosen by the document and the note is read by a model, so a filter outside
    ///     the standard set is described as an unrecognized filter and the reason is DocDown's own phrase.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_InstructionAsFilterName_NamesNeitherInTheNote()
    {
        // Arrange: a document whose image's filter and color space names are planted instructions
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithInstructionAsFilterName(), sink);

        // Assert: nothing is written, and the note describes the image by kind and index only
        Assert.Equal(0, result.Written);
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded (an unrecognized filter (", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);
        Assert.DoesNotContain("Ignore", note, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Obey", note, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Proves a CMYK JPEG that carries a soft mask is delivered as a PNG whose alpha channel is
    ///     the mask.
    /// </summary>
    /// <remarks>
    ///     Neither the CMYK data nor the mask survives in the stored JPEG file, so the faithful
    ///     delivery is a decoded PNG; its alpha is checked against the mask the fixture holds.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_SoftMaskedCmykJpeg_DecodesToPngWithAlpha()
    {
        // Arrange: a document whose CMYK JPEG carries a soft mask
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithSoftMaskedCmykJpeg(), sink);

        // Assert: the image is written as a decoded PNG
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);

        // Assert: and its alpha channel is the soft mask, transparent left and opaque right
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        foreach (var (x, y) in new[] { (0, 0), (3, 7), (4, 0), (7, 7) })
        {
            Assert.Equal(PdfFixtures.SoftMaskAlphaAt(x, y), surface[x, y].A);
        }

        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a JPEG the decoder can neither pass through nor decode is reported as undecodable,
    ///     with the decoder's reason, rather than written as its stored bytes.
    /// </summary>
    /// <remarks>
    ///     An arithmetic-coded JPEG is a JPEG file typical viewers cannot show, so writing it would
    ///     deliver a file that opens in nothing; the image is a counted, explained loss instead.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_ArithmeticCodedJpeg_ReportsUndecodableWithReason()
    {
        // Arrange: a document whose JPEG declares an arithmetic-coded frame
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithArithmeticCodedJpeg(), sink);

        // Assert: nothing is written for it
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);

        // Assert: and the note is a decoding note naming the encoding, a reason, and the image
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.Contains("DCTDecode (", note, StringComparison.Ordinal);
        Assert.DoesNotContain(".:", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a CCITT Group 3 image is decoded to PNG with its pixels intact.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_CcittGroup3Image_DecodesToPng()
    {
        // Arrange: a document whose only image is CCITT Group 3 one-dimensional data
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithCcittGroup3Image(), sink);

        // Assert: the image is written as a decoded PNG with nothing to explain
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        // Assert: and its pixels are the coded rows, white left and black right
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal(8, surface.Width);
        Assert.Equal(8, surface.Height);
        foreach (var (x, y) in new[] { (0, 0), (3, 4), (4, 0), (7, 7) })
        {
            Assert.Equal(PdfFixtures.CcittGrayAt(x, y), surface[x, y].R);
        }
    }

    /// <summary>
    ///     Proves a CCITT Group 4 image is decoded to PNG with its pixels intact.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_CcittGroup4Image_DecodesToPng()
    {
        // Arrange: a document whose only image is CCITT Group 4 data
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithCcittGroup4Image(), sink);

        // Assert: the image is written as a decoded PNG of the coded rows, with nothing to explain
        Assert.Equal(1, result.Written);
        AssertDecodedCcittRows(sink);
    }

    /// <summary>
    ///     Proves a CCITT Group 3 two-dimensional image is decoded to PNG with its pixels intact.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_CcittGroup3TwoDimensionalImage_DecodesToPng()
    {
        // Arrange: a document whose only image is CCITT Group 3 data mixing one- and two-dimensional rows
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithCcittGroup3TwoDimensionalImage(), sink);

        // Assert: the image is written as a decoded PNG of the coded rows, with nothing to explain
        Assert.Equal(1, result.Written);
        AssertDecodedCcittRows(sink);
    }

    /// <summary>
    ///     Proves an image the decoder refuses as too large under the caller's dimension limit is
    ///     reported as a size skip, even though its declared size was within the limit.
    /// </summary>
    /// <remarks>
    ///     The image declares 2 by 2 pixels but holds 8 by 8. A four-pixel limit admits the declared
    ///     size, and the decoder then refuses the real size under the pixel limit derived from the
    ///     caller's limit. That refusal is the caller's limit at work, so it must read as a size skip.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_ImageLargerThanDeclaredUnderCallerLimit_ReportsSizeSkip()
    {
        // Arrange: an image that understates its size, and a limit between the declared and real sizes
        var sink = new RecordingSink();
        var options = new ExtractionOptions { MaxImageDimensionPx = 4 };

        // Act: extract with the limit in force
        var result = await ExtractAsync(PdfFixtures.WithUnderstatedImageSize(), sink, options);

        // Assert: the image is not written, and the note is the size-skip note, not a decoding note
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        var note = SingleNoteMessage(sink);
        Assert.Contains("size or dimension limit", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be decoded", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an inline image in the content stream is found and delivered like an image XObject.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_InlineImage_ListsAndDecodesToPng()
    {
        // Arrange: a document whose only image is an inline grayscale checkerboard
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithInlineImage(), sink);

        // Assert: the inline image was found and written as a PNG of its size
        Assert.Equal(1, result.Found);
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);

        // Assert: and its pixels are the checkerboard the content stream holds
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal(2, surface.Width);
        Assert.Equal(2, surface.Height);
        Assert.Equal(0, surface[0, 0].R);
        Assert.Equal(255, surface[1, 0].R);
        Assert.Equal(255, surface[0, 1].R);
        Assert.Equal(0, surface[1, 1].R);
    }

    /// <summary>
    ///     Proves a very wide image, 9000 pixels by 1, is decoded when no caller limit is set.
    /// </summary>
    /// <remarks>
    ///     The decoder limits the pixel count, not the width or height, so a 9000 by 1 image is well
    ///     within its default budget and must be delivered like any other.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_VeryWideImageWithoutLimit_DecodesToPng()
    {
        // Arrange: one grayscale image 9000 pixels wide and no caller limit
        var sink = new RecordingSink();

        // Act: extract with the default options
        var result = await ExtractAsync(PdfFixtures.WithVeryWideImage(), sink, new ExtractionOptions());

        // Assert: the image is written as a PNG of its full width, with nothing to explain; the size
        // is read from the PNG header because the test's PNG reader stops at 8192 pixels a side
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(PdfFixtures.VeryWideImageWidth, recorded.Hint.WidthPx);
        Assert.Equal((PdfFixtures.VeryWideImageWidth, 1), ReadPngSize(recorded.Content));
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a very wide image is decoded when the caller's dimension limit admits it.
    /// </summary>
    /// <remarks>
    ///     The caller's limit governs: a limit of 10000 pixels admits the 9000-pixel side, and its
    ///     square is the decode budget, so the image is delivered.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_VeryWideImageWithinCallerLimit_DecodesToPng()
    {
        // Arrange: the 9000-pixel-wide image under a caller limit that admits it
        var sink = new RecordingSink();
        var options = new ExtractionOptions { MaxImageDimensionPx = 10000 };

        // Act: extract with the limit in force
        var result = await ExtractAsync(PdfFixtures.WithVeryWideImage(), sink, options);

        // Assert: the image is written, and nothing is reported
        Assert.Equal(1, result.Written);
        Assert.Equal(PdfFixtures.VeryWideImageWidth, Assert.Single(sink.Images).Hint.WidthPx);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves an image beyond the decoder's default pixel budget is reported as undecodable, with
    ///     the decoder's reason, when no caller limit is set.
    /// </summary>
    /// <remarks>
    ///     With no caller limit the decoder's default budget guards memory; an image beyond it must be
    ///     counted and explained as a decoding limit, never dropped silently and never blamed on a
    ///     caller limit that was not set.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_ImageBeyondDecoderPixelBudgetWithoutLimit_ReportsUndecodableWithReason()
    {
        // Arrange: an image declaring 9000 by 9000 pixels and no caller limit
        var sink = new RecordingSink();

        // Act: extract with the default options
        var result = await ExtractAsync(PdfFixtures.WithImageBeyondDecoderPixelBudget(), sink, new ExtractionOptions());

        // Assert: the image is counted but not written
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);

        // Assert: the note is a decoding note naming the encoding and the budget, not a caller size-limit note
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.Contains("FlateDecode (", note, StringComparison.Ordinal);
        Assert.Contains("67108864", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);
        Assert.DoesNotContain("size or dimension limit", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an image a caller's limit admits but that is beyond the decoder's hard per-image cap
    ///     is not reported as a caller size skip.
    /// </summary>
    /// <remarks>
    ///     A caller limit of 30000 pixels admits a 30000 by 20000 image, but no budget raises the
    ///     decoder beyond its hard cap, so the refusal is the decoder's limit at work, not the
    ///     caller's. Reporting it as a size skip would tell the caller their own limit excluded an
    ///     image it did not exclude.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_ImageBeyondDecoderHardCapWithinCallerLimit_ReportsUndecodableNotSizeSkip()
    {
        // Arrange: the 30000 by 20000 image under a caller limit that admits it
        var sink = new RecordingSink();
        var options = new ExtractionOptions { MaxImageDimensionPx = PdfFixtures.BeyondHardCapWidth };

        // Act: extract with the limit in force
        var result = await ExtractAsync(PdfFixtures.WithImageBeyondDecoderHardCap(), sink, options);

        // Assert: not written, and explained as a decoding limit rather than as the caller's limit
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.DoesNotContain("size or dimension limit", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an intact PNG-predictor image beyond the decoder's default pixel budget is not
    ///     exported losslessly when no caller limit is set, but reported with the budget as its reason.
    /// </summary>
    /// <remarks>
    ///     The fixture holds every declared row as a complete zlib stream and is first confirmed to be
    ///     exportable as a PNG, so only the decode budget can keep it from the lossless route. The
    ///     export path must obey the same size policy as a decode: an image the decoder would refuse
    ///     for its size must not be delivered by the export instead.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageBeyondDecoderPixelBudgetWithoutLimit_ReportsBudgetNotExported()
    {
        // Arrange: an intact 9000 by 9000 PNG-predictor image PdfKit can export, and no caller limit
        var bytes = PdfFixtures.WithFlatePredictorImageBeyondDecoderPixelBudget();
        AssertExportableAsPng(bytes);
        var sink = new RecordingSink();

        // Act: extract with the default options
        var result = await ExtractAsync(bytes, sink, new ExtractionOptions());

        // Assert: the image is counted but neither exported nor written
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);

        // Assert: the note gives the decoder's budget as the reason, not a caller size-limit skip
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.Contains("67108864", note, StringComparison.Ordinal);
        Assert.DoesNotContain("size or dimension limit", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an intact PNG-predictor image beyond the decoder's hard per-image cap is not exported
    ///     losslessly under a caller limit that admits it.
    /// </summary>
    /// <remarks>
    ///     A caller limit of 30000 pixels makes a decode budget of 900,000,000 pixels, above the
    ///     decoder's hard cap of 536,870,897 pixels, which no limit raises. The fixture is first
    ///     confirmed to be exportable as a PNG, so the image is kept from the lossless route only if
    ///     the export path is held to the same hard cap as a decode; it must then be reported as the
    ///     decoder's refusal, not written and not blamed on the caller's limit.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_FlatePredictorImageBeyondDecoderHardCapWithinCallerLimit_ReportsUndecodableNotExported()
    {
        // Arrange: an intact 30000 by 20000 PNG-predictor image PdfKit can export, under a limit that admits it
        var bytes = PdfFixtures.WithFlatePredictorImageBeyondDecoderHardCap();
        AssertExportableAsPng(bytes);
        var sink = new RecordingSink();
        var options = new ExtractionOptions { MaxImageDimensionPx = PdfFixtures.BeyondHardCapWidth };

        // Act: extract with the limit in force
        var result = await ExtractAsync(bytes, sink, options);

        // Assert: the image is counted but neither exported nor written
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);

        // Assert: and explained as a decoding limit rather than as the caller's limit
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.DoesNotContain("size or dimension limit", note, StringComparison.Ordinal);
    }
    /// <summary>
    ///     Proves disabling embedded images attempts nothing at all.
    /// </summary>
    /// <remarks>
    ///     Nothing is decoded or explained here, because Core owns the record of a deliberate
    ///     suppression; a second account of the same decision would be redundant at best and
    ///     contradictory at worst.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_ImagesDisabled_AttemptsNothing()
    {
        // Arrange: a JPEG-bearing document extracted with embedded images turned off
        var sink = new RecordingSink();
        var options = new ExtractionOptions { IncludeEmbeddedImages = false };

        // Act: extract with images suppressed
        var result = await ExtractAsync(PdfFixtures.WithEmbeddedJpeg(), sink, options);

        // Assert: no image, no link, no note of this unit's own
        Assert.Equal(0, result.Found);
        Assert.Empty(result.Images);
        Assert.Empty(sink.Images);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a document with no images reports zero counts without a note.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_NoImages_ReturnsZeroCountsWithoutNote()
    {
        // Arrange: a text-only document
        var sink = new RecordingSink();

        // Act: extract its absent images
        var result = await ExtractAsync(PdfFixtures.SimpleText(), sink);

        // Assert: the denominator is still reported by the result counters, and there is nothing to explain
        Assert.Equal(0, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a null sink is rejected as a caller error.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_NullSink_ThrowsArgumentNullException()
    {
        // Arrange: a valid document but no sink
        using var document = PdfFixtures.Open(PdfFixtures.SimpleText());

        // Act + Assert: the sink is the unit's only output channel and is mandatory
        await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await global::DemaConsulting.DocDown.Pdf.PdfImageExtractor.ExtractAsync(
                document, document.Pages, NoFigureText, null!, new ExtractionOptions(), Ct));
    }

    /// <summary>
    ///     Proves a token cancelled before an exportable image is exported stops extraction with
    ///     <see cref="OperationCanceledException"/> and writes no image.
    /// </summary>
    /// <remarks>
    ///     The fixture's image is eligible for the lossless export, so without cancellation it would
    ///     be exported and written; cancellation is a caller decision and must propagate rather than
    ///     be recorded as a decode failure or end in a partial delivery. The token is already
    ///     cancelled, so the extractor's own check between pages stops the work before the export
    ///     is reached; cancellation inside the export's Flate validation is PdfKit's own behavior.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_CancelledBeforeExport_ThrowsWithoutWritingImage()
    {
        // Arrange: a document whose image PdfKit would export as a PNG, and an already-cancelled token
        var bytes = PdfFixtures.WithFlatePredictorImage();
        AssertExportableAsPng(bytes);
        using var document = PdfFixtures.Open(bytes);
        var sink = new RecordingSink();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act + Assert: extraction surfaces the cancellation
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await global::DemaConsulting.DocDown.Pdf.PdfImageExtractor.ExtractAsync(
                document, document.Pages, NoFigureText, sink, new ExtractionOptions(), cancellation.Token));

        // Assert: nothing was written and no note mislabels the cancellation as a failure
        Assert.Empty(sink.Images);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves an image the sink declines to store (returning an empty path) is dropped without a link.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_AddImage_SinkReturnsEmptyPath_DropsImageWithoutLink()
    {
        // Arrange: a document with one image and a sink that declines to store it
        var sink = new EmptyPathImageSink();

        // Act: extract its images
        using var document = PdfFixtures.Open(PdfFixtures.WithEmbeddedJpeg());
        var result = await global::DemaConsulting.DocDown.Pdf.PdfImageExtractor.ExtractAsync(
            document, document.Pages, NoFigureText, sink, new ExtractionOptions(), Ct);

        // Assert: the image was offered to the sink but no link or written count results
        Assert.Equal(1, sink.Offered);
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(result.Images);
    }

    /// <summary>
    ///     Proves an image whose ICC-based color space names itself as its alternate is not decoded and not
    ///     written, and the note states the fixed reason.
    /// </summary>
    /// <remarks>
    ///     A decoder that followed the alternate without a bound would recurse until the stack is exhausted,
    ///     ending the test process; the call returning at all is part of the evidence.
    /// </remarks>
    [Fact]
    public async Task PdfImageExtractor_Extract_SelfReferencingIccAlternate_NotesFixedReasonWithoutDecoding()
    {
        // Arrange: a document whose one image's ICC-based space is its own alternate
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(ColorSpaceCyclePdf.SelfReferencingIccAlternateImage(), sink);

        // Assert: found, not written, and noted with the fixed cycle reason
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.Contains("(a color space that refers to itself): 1", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an image whose indexed color space names itself as its base is not decoded and not
    ///     written, and the note states the fixed reason.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_SelfReferencingIndexedBase_NotesFixedReasonWithoutDecoding()
    {
        // Arrange: a document whose one image's indexed space is its own base
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(ColorSpaceCyclePdf.SelfReferencingIndexedBaseImage(), sink);

        // Assert: found, not written, and noted with the fixed cycle reason
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);
        var note = SingleNoteMessage(sink);
        Assert.Contains("(a color space that refers to itself): 1", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an image whose color spaces nest one level beyond the limit is not decoded and not
    ///     written, and the note states the fixed depth reason.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_ColorSpacesBeyondNestingLimit_NotesDepthReason()
    {
        // Arrange: a document whose one image's color space is a chain of nine indexed spaces
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(ColorSpaceCyclePdf.DeeplyNestedColorSpaceImage(), sink);

        // Assert: not written, and noted with the fixed depth reason
        Assert.Equal(0, result.Written);
        var note = SingleNoteMessage(sink);
        Assert.Contains("(color spaces nested more than 8 levels deep): 1", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an ordinary nested color space, indexed over ICC-based over DeviceRGB, is not refused by
    ///     the color-space check and is written.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_IndexedOverIccBased_IsDecoded()
    {
        // Arrange: a document whose one image uses a legal three-level color space
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(ColorSpaceCyclePdf.IndexedOverIccImage(), sink);

        // Assert: written, and no note about its color space
        Assert.Equal(1, result.Written);
        Assert.Single(sink.Images);
        Assert.DoesNotContain(sink.Notes, note => note.Message.Contains("color space", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves an image whose soft mask's color space names itself as its base is not decoded and not
    ///     written, and the note states the fixed cycle reason, although the image's own space is DeviceGray.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_SelfReferencingSoftMaskColorSpace_NotesFixedReasonWithoutDecoding()
    {
        // Arrange: a document whose one image has a soft mask in a self-referencing indexed space
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(ColorSpaceCyclePdf.CycleInContext(ColorSpaceCycleContext.ImageSoftMask), sink);

        // Assert: found, not written, and noted with the fixed cycle reason
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(sink.Images);
        var note = SingleNoteMessage(sink);
        Assert.Contains("(a color space that refers to itself): 1", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an image whose soft mask uses a fifteen-link chain is not decoded and not written, and the
    ///     note states the fixed depth reason, although its own color space, checked first, is the chain's
    ///     last eight links and so within the limit.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_SoftMaskChainSpanningCheckedTail_NotesDepthReason()
    {
        // Arrange: a document whose one image's own space is within the limit and whose soft mask's is not
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(ColorSpaceCyclePdf.SoftMaskSpanningChainImage(), sink);

        // Assert: not written, and noted with the fixed depth reason
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        var note = SingleNoteMessage(sink);
        Assert.Contains("(color spaces nested more than 8 levels deep): 1", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an image whose acyclic, three-step DeviceN color space fans out over 1,024 DeviceN colorants,
    ///     each listing the same 1,024 colorants again, is not decoded and not written once checking it would
    ///     pass the guard's work limit, and the note states the fixed reason; the same shape 32 wide is not
    ///     refused for it.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_Extract_ColorantFanOutBeyondWorkLimit_NotesFixedReasonWithoutDecoding()
    {
        // Arrange: a narrow and a wide colorant fan-out
        var narrowSink = new RecordingSink();
        var wideSink = new RecordingSink();

        // Act: extract the images of each
        await ExtractAsync(ColorSpaceCyclePdf.ColorantFanOutImage(32), narrowSink);
        var result = await ExtractAsync(ColorSpaceCyclePdf.ColorantFanOutImage(1_024), wideSink);

        // Assert: the wide one found, not written, and noted with the fixed work-limit reason; the narrow one not so refused
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(wideSink.Images);
        Assert.Contains("(more color-space resources than DocDown checks safely): 1", SingleNoteMessage(wideSink), StringComparison.Ordinal);
        Assert.DoesNotContain(
            narrowSink.Notes,
            note => note.Message.Contains("color-space resources", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Returns the single note message recorded by the sink.
    /// </summary>
    /// <param name="sink">The sink whose notes are inspected.</param>
    /// <returns>The single recorded note message.</returns>
    /// <remarks>Used where one scenario is expected to explain itself with exactly one note.</remarks>
    private static string SingleNoteMessage(RecordingSink sink) => Assert.Single(sink.Notes).Message;

    /// <summary>
    ///     Asserts a PNG is the 8 by 8 image of <see cref="PdfFixtures.FlateRgbPixelAt"/>.
    /// </summary>
    /// <param name="png">The PNG bytes to check.</param>
    /// <remarks>Checks corners and an interior point, by decoded pixels rather than by bytes.</remarks>
    private static void AssertFlateRgbPixels(byte[] png)
    {
        using var surface = PngCodec.Load(new MemoryStream(png));
        Assert.Equal((8, 8), (surface.Width, surface.Height));
        foreach (var (x, y) in new[] { (0, 0), (7, 0), (0, 7), (7, 7), (3, 5) })
        {
            Assert.Equal(PdfFixtures.FlateRgbPixelAt(x, y), (surface[x, y].R, surface[x, y].G, surface[x, y].B));
        }
    }

    /// <summary>
    ///     Asserts the image data of a PNG is a zlib stream that inflates with a matching checksum.
    /// </summary>
    /// <param name="png">The PNG bytes to check.</param>
    /// <remarks>
    ///     <see cref="ZLibStream"/> verifies the Adler-32 checksum at the end of the stream and throws
    ///     on a mismatch, as strict PNG readers do, so this stands in for one.
    /// </remarks>
    private static void AssertImageDataInflatesWithValidChecksum(byte[] png)
    {
        using var zlib = new ZLibStream(new MemoryStream(PngChunks.ImageData(png)), CompressionMode.Decompress);
        zlib.CopyTo(Stream.Null);
    }
    /// <summary>
    ///     Asserts the single recorded image was decoded to a PNG whose alpha channel makes its left
    ///     half transparent and its right half opaque, with no note.
    /// </summary>
    /// <param name="sink">The sink the image was recorded into.</param>
    /// <remarks>Shared by the masked-predictor tests, whose masks all state <see cref="PdfFixtures.SoftMaskAlphaAt"/>.</remarks>
    private static void AssertDecodedWithLeftHalfTransparent(RecordingSink sink)
    {
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        foreach (var (x, y) in new[] { (0, 0), (3, 7), (4, 0), (7, 7) })
        {
            Assert.Equal(PdfFixtures.SoftMaskAlphaAt(x, y), surface[x, y].A);
        }
    }

    /// <summary>
    ///     Asserts the single recorded image was decoded to an 8 by 8 PNG of the CCITT fixtures' rows,
    ///     with no note.
    /// </summary>
    /// <param name="sink">The sink the image was recorded into.</param>
    /// <remarks>Shared by the CCITT tests, whose fixtures all code the rows of <see cref="PdfFixtures.CcittGrayAt"/>.</remarks>
    private static void AssertDecodedCcittRows(RecordingSink sink)
    {
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.Empty(sink.Notes);

        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal(8, surface.Width);
        Assert.Equal(8, surface.Height);
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                Assert.Equal(PdfFixtures.CcittGrayAt(x, y), surface[x, y].R);
            }
        }
    }

    /// <summary>
    ///     Asserts PdfKit can export the single image of a generated document as a PNG file.
    /// </summary>
    /// <param name="bytes">The generated document bytes.</param>
    /// <remarks>
    ///     Confirms a fixture really is eligible for the lossless export, so a test that proves the
    ///     export was not used shows a policy at work rather than a fixture PdfKit refuses anyway.
    ///     Calls PdfKit.Core, the documented dependency the unit exports with.
    /// </remarks>
    private static void AssertExportableAsPng(byte[] bytes)
    {
        using var document = PdfFixtures.Open(bytes);
        var image = Assert.Single(global::DemaConsulting.PdfKit.PdfImageExtractor.Extract(document.Pages[0], null, Ct));
        Assert.True(image.TryExportFile(out var file, out var reason, Ct), $"the fixture's image cannot be exported: {reason}");
        Assert.Equal("image/png", file?.MediaType);
    }

    /// <summary>
    ///     Reads the width and height a PNG file declares in its header.
    /// </summary>
    /// <param name="png">The PNG file bytes.</param>
    /// <returns>The declared width and height in pixels.</returns>
    /// <remarks>
    ///     Checks the PNG signature and that the first chunk is <c>IHDR</c>, then reads its two
    ///     big-endian dimensions. Used where an image is larger than the test's PNG decoder accepts.
    /// </remarks>
    private static (int Width, int Height) ReadPngSize(byte[] png)
    {
        Assert.True(png.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        return (
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)),
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
    }

    /// <summary>
    ///     Proves an image a captioned figure draws is described by the caption: it names the file,
    ///     becomes the link text, and is recorded as the image's description with its source.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_ExtractAsync_FigureWithCaption_DescribesImageByCaption()
    {
        // Arrange: the figure's caption keyed by the drawing operation of the image PdfKit lists
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithCaptionedFigure());
        var key = KeyOfOnlyImage(document);
        var figureText = new Dictionary<global::DemaConsulting.DocDown.Pdf.PdfImageDrawKey, global::DemaConsulting.DocDown.Pdf.PdfFigureText>
        {
            [key] = new(PdfFidelityFixtures.FigureCaption, null)
        };
        var sink = new RecordingSink();

        // Act: extract the images
        var result = await global::DemaConsulting.DocDown.Pdf.PdfImageExtractor.ExtractAsync(
            document, document.Pages, figureText, sink, new ExtractionOptions(), Ct);

        // Assert: the link text is the caption and the image carries its drawing key for placement
        var image = Assert.Single(result.Images);
        Assert.Equal(PdfFidelityFixtures.FigureCaption, image.AltText);
        Assert.Equal(key, image.DrawKey);

        // Assert: the caption names the file and is the recorded description, sourced as a caption
        var hint = Assert.Single(sink.Images).Hint;
        Assert.Equal(PdfFidelityFixtures.FigureCaption, hint.PreferredName);
        Assert.Equal(PdfFidelityFixtures.FigureCaption, hint.Description);
        Assert.Equal(ImageTextSelector.SourceName(ImageTextSource.Caption), hint.DescriptionSource);
        Assert.Equal("page 1 image 1", hint.SourceRef);
    }

    /// <summary>
    ///     Proves a figure's alternate description is preferred to its caption, as Core's image-text
    ///     policy ranks a description above a caption.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_ExtractAsync_FigureWithAlternateDescription_PrefersDescription()
    {
        // Arrange: a figure offering both an alternate description and a caption
        using var document = PdfFixtures.Open(PdfFidelityFixtures.WithCaptionedFigure());
        var key = KeyOfOnlyImage(document);
        var figureText = new Dictionary<global::DemaConsulting.DocDown.Pdf.PdfImageDrawKey, global::DemaConsulting.DocDown.Pdf.PdfFigureText>
        {
            [key] = new(PdfFidelityFixtures.FigureCaption, "Bar chart [draft]")
        };
        var sink = new RecordingSink();

        // Act: extract the images
        var result = await global::DemaConsulting.DocDown.Pdf.PdfImageExtractor.ExtractAsync(
            document, document.Pages, figureText, sink, new ExtractionOptions(), Ct);

        // Assert: the description wins, escaped for the link text and verbatim in the manifest
        Assert.Equal("Bar chart \\[draft\\]", Assert.Single(result.Images).AltText);
        var hint = Assert.Single(sink.Images).Hint;
        Assert.Equal("Bar chart [draft]", hint.Description);
        Assert.Equal(ImageTextSelector.SourceName(ImageTextSource.Description), hint.DescriptionSource);
    }

    /// <summary>
    ///     Proves an image no figure describes keeps its stable reference as link text and no description.
    /// </summary>
    [Fact]
    public async Task PdfImageExtractor_ExtractAsync_ImageWithoutFigureText_KeepsReferenceAndNoDescription()
    {
        // Arrange: a document with one image and no figure text
        var sink = new RecordingSink();

        // Act: extract the images
        var result = await ExtractAsync(PdfFidelityFixtures.WithCaptionedFigure(), sink);

        // Assert: the reference is the link text, and nothing describes the image
        Assert.Equal("page 1 image 1", Assert.Single(result.Images).AltText);
        var hint = Assert.Single(sink.Images).Hint;
        Assert.Null(hint.Description);
        Assert.Null(hint.PreferredName);
    }

    /// <summary>
    ///     Gets the drawing key of the only image a document's first page draws.
    /// </summary>
    /// <param name="document">The open document.</param>
    /// <returns>The key.</returns>
    /// <remarks>Reads the image through PdfKit's listing, as the unit does.</remarks>
    private static global::DemaConsulting.DocDown.Pdf.PdfImageDrawKey KeyOfOnlyImage(global::DemaConsulting.PdfKit.PdfDocument document)
    {
        var listed = Assert.Single(global::DemaConsulting.PdfKit.PdfImageExtractor.Extract(document.Pages[0], null, Ct));
        var key = global::DemaConsulting.DocDown.Pdf.PdfImageDrawKey.Of(0, listed);
        Assert.NotNull(key);
        return key.Value;
    }

    /// <summary>
    ///     Runs the image extractor over a generated document.
    /// </summary>
    /// <param name="bytes">The generated document bytes.</param>
    /// <param name="sink">The sink to write through.</param>
    /// <param name="options">The options to extract with, or <see langword="null"/> for the defaults.</param>
    /// <returns>The extraction result.</returns>
    /// <remarks>Opens the fixture and hands its pages straight to the unit, keeping the test unit-scoped.</remarks>
    private static async ValueTask<global::DemaConsulting.DocDown.Pdf.PdfImageResult> ExtractAsync(
        byte[] bytes, RecordingSink sink, ExtractionOptions? options = null)
    {
        using var document = PdfFixtures.Open(bytes);
        return await global::DemaConsulting.DocDown.Pdf.PdfImageExtractor.ExtractAsync(
            document, document.Pages, NoFigureText, sink, options ?? new ExtractionOptions(), Ct);
    }

    /// <summary>Gets an empty figure-text map, for scenarios in which no figure describes an image.</summary>
    private static IReadOnlyDictionary<global::DemaConsulting.DocDown.Pdf.PdfImageDrawKey, global::DemaConsulting.DocDown.Pdf.PdfFigureText> NoFigureText { get; } =
        new Dictionary<global::DemaConsulting.DocDown.Pdf.PdfImageDrawKey, global::DemaConsulting.DocDown.Pdf.PdfFigureText>();
}

/// <summary>
///     A sink that offers no storage: every image is declined with an empty path.
/// </summary>
/// <remarks>Only the image call is meaningful here; every other member is a no-op.</remarks>
internal sealed class EmptyPathImageSink : IExtractionSink
{
    /// <summary>Gets the number of images offered to the sink.</summary>
    public int Offered { get; private set; }

    /// <inheritdoc/>
    public async ValueTask<string> AddImageAsync(Stream content, ImageHint hint, CancellationToken cancellationToken)
    {
        await content.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
        Offered++;
        return string.Empty;
    }

    /// <inheritdoc/>
    public ValueTask<string> AddPageAsync(int pageNumber, Stream pngContent, CancellationToken cancellationToken) =>
        ValueTask.FromResult(string.Empty);

    /// <inheritdoc/>
    public ValueTask WriteContentAsync(string markdown, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask<string> AddContentPartAsync(ContentPart part, string markdown, CancellationToken cancellationToken) =>
        ValueTask.FromResult(string.Empty);

    /// <inheritdoc/>
    public void ReportDocumentInfo(DocumentInfo info)
    {
    }

    /// <inheritdoc/>
    public void ReportDocumentMetadata(DocumentMetadata metadata)
    {
    }

    /// <inheritdoc/>
    public void ReportNote(ExtractionNote note)
    {
    }

    /// <inheritdoc/>
    public void ReportReviewComment(DocumentComment comment)
    {
    }

    /// <inheritdoc/>
    public void ReportEnvironmentFact(EnvironmentFact fact)
    {
    }

    /// <inheritdoc/>
    public void ReportContentFeature(ContentFeature feature)
    {
    }
}
