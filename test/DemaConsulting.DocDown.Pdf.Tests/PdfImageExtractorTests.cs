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
    [Fact]
    public async Task PdfImageExtractor_AddImage_FlateImage_SetsDecodedToPngTransformHint()
    {
        // Arrange: a document whose image is stored as a Flate-compressed sample buffer
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithEmbeddedPng(), sink);

        // Assert: the bytes handed over are a PNG and are labeled as the re-encoding they are
        Assert.Equal(1, result.Written);
        var recorded = Assert.Single(sink.Images);
        Assert.Equal("image/png", recorded.Hint.MediaType);
        Assert.Equal(ImageTransform.DecodedToPng, recorded.Hint.Transform);
        Assert.NotEqual(ImageTransform.Passthrough, recorded.Hint.Transform);

        // Assert: and they really are a PNG of the embedded image's size
        using var surface = PngCodec.Load(new MemoryStream(recorded.Content));
        Assert.Equal(8, surface.Width);
        Assert.Equal(8, surface.Height);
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
    [Fact]
    public async Task PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt()
    {
        // Arrange: a document with one decodable JPEG and one JBIG2 image
        var sink = new RecordingSink();

        // Act: extract its images
        var result = await ExtractAsync(PdfFixtures.WithUndecodableImage(), sink);

        // Assert: the decodable image was delivered and the other was not silently omitted
        Assert.Equal(2, result.Found);
        Assert.Equal(1, result.Written);
        Assert.Single(sink.Images);

        // Assert: the note names the encoding, the decoder's reason, the count, and the consequence
        var note = SingleNoteMessage(sink);
        Assert.Contains("JBIG2Decode (JBIG2Decode is not supported): 1", note, StringComparison.Ordinal);
        Assert.Contains("1 of 2", note, StringComparison.Ordinal);
        Assert.Contains("were not written", note, StringComparison.Ordinal);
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
    ///     written; the note carries the decoder's reason instead.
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

        // Assert: and the note is a decoding note naming the encoding and the decoder's reason
        var note = SingleNoteMessage(sink);
        Assert.Contains("could not be decoded", note, StringComparison.Ordinal);
        Assert.Contains("DCTDecode (", note, StringComparison.Ordinal);
        Assert.Contains("FunctionType 7", note, StringComparison.Ordinal);
        Assert.Contains("page 1 image 1", note, StringComparison.Ordinal);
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
                document, document.Pages, null!, new ExtractionOptions(), Ct));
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
            document, document.Pages, sink, new ExtractionOptions(), Ct);

        // Assert: the image was offered to the sink but no link or written count results
        Assert.Equal(1, sink.Offered);
        Assert.Equal(1, result.Found);
        Assert.Equal(0, result.Written);
        Assert.Empty(result.Images);
    }

    /// <summary>
    ///     Returns the single note message recorded by the sink.
    /// </summary>
    /// <param name="sink">The sink whose notes are inspected.</param>
    /// <returns>The single recorded note message.</returns>
    /// <remarks>Used where one scenario is expected to explain itself with exactly one note.</remarks>
    private static string SingleNoteMessage(RecordingSink sink) => Assert.Single(sink.Notes).Message;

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
            document, document.Pages, sink, options ?? new ExtractionOptions(), Ct);
    }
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
