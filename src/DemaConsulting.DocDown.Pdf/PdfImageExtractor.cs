using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using DemaConsulting.DocDown.Core;
using DemaConsulting.PdfKit;
using PdfImageDecodeOptions = DemaConsulting.CanvasNet.Pdf.PdfImageDecodeOptions;
using PdfImageDecoder = DemaConsulting.CanvasNet.Pdf.PdfImageDecoder;
using PdfImageDecodeResult = DemaConsulting.CanvasNet.Pdf.PdfImageDecodeResult;
using PdfImageDecodeStatus = DemaConsulting.CanvasNet.Pdf.PdfImageDecodeStatus;
using PdfKitImageExtractor = DemaConsulting.PdfKit.PdfImageExtractor;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     Extracts the embedded images of a PDF through the sink, choosing an encoding per image and
///     recording plain notes for every image it could not deliver as requested.
/// </summary>
/// <remarks>
///     <para>
///         The central design decision is that this unit never writes bytes under an extension that
///         misrepresents them and never describes bytes as something they are not. PdfKit lists the
///         images each page draws (image XObjects and inline images alike). An image whose stored
///         compressed data a PNG file can carry unchanged — Flate data with a PNG predictor, and no
///         mask, decode array, or color space a PNG cannot express — is first exported by PdfKit
///         into a PNG container with no pixel decoded, and written losslessly, labeled
///         <see cref="ImageTransform.RewrappedToPng"/>. Only a PNG export is ever written: PdfKit
///         would also wrap a JPEG, JPEG 2000, or CCITT image in a JPEG, JPEG 2000, or TIFF file, but
///         many consumers cannot open the latter two, and whether a stored JPEG is faithful is the
///         decoder's decision, so those exports are discarded. Every other image goes to
///         CanvasNet.Pdf's single-image decoder (<see cref="PdfImageDecoder"/>), which decides what
///         it can honestly become: a JPEG whose stored bytes are a faithful image file on their own
///         is passed through unchanged, every other image it can decode — Flate, LZW, run-length,
///         uncompressed samples, CCITT Group 3 and Group 4, JPEG 2000, CMYK and YCCK JPEG data, and
///         a JPEG the page draws differently from its file — is decoded and re-encoded as PNG, with
///         any transparency mask the image carries as the PNG's alpha channel, and an image it
///         cannot decode is reported with the decoder's own reason instead of being written.
///     </para>
///     <para>
///         <strong>Standing warning to any future maintainer: the stored bytes of a PDF image are,
///         for every filter except <c>DCTDecode</c>, compressed pixel data or a bare codestream and
///         not an image file.</strong> There is no file extension that makes them viewable, because
///         interpreting them requires the width, height, color space, and bits-per-component that
///         live in the image dictionary and not in the stream. Do not "optimize" an undecodable image
///         into a passthrough by dumping its stored bytes to a file: the result is a file that opens
///         in nothing, which is the exact failure this unit exists to prevent. (The lossless PNG
///         export does not contradict this: PdfKit writes the PNG headers that state the image's
///         size and layout around the data, so the file it makes is a complete PNG.) The same holds for a
///         JPEG the decoder can neither pass through nor decode (an arithmetic-coded, 12-bit,
///         lossless, or hierarchical coding): typical image viewers cannot show it either, so it is
///         reported as undecodable rather than written.
///     </para>
///     <para>
///         Images that cannot be delivered are counted, grouped by encoding and the decoder's
///         reason, and reported in a plain note that says how many were lost and why. The same
///         accounting reports size-limit skips separately, so a caller can never mistake a deliberate
///         size skip for a decoding failure, nor either of those for an image that was written
///         successfully.
///     </para>
///     <para>
///         Performs no filesystem I/O of its own: every byte goes through the sink. Stateless and
///         thread-safe; the running accounting lives for the duration of a single call.
///     </para>
/// </remarks>
internal static class PdfImageExtractor
{
    /// <summary>The name used for an image whose dictionary declares no filter at all.</summary>
    /// <remarks>
    ///     Such an image holds uncompressed samples. The name doubles as the grouping key in note text,
    ///     so it is deliberately a word a reader can make sense of rather than an empty string.
    /// </remarks>
    private const string NoFilterName = "unknown";

    /// <summary>The decoder's reason code for an image beyond the configured pixel limit.</summary>
    /// <remarks>
    ///     When the caller set a dimension limit that admits the image's declared size to the decoder,
    ///     this outcome is the caller's size limit at work and is reported as a size skip rather than
    ///     as a decoding failure.
    /// </remarks>
    private const string ImageTooLargeReasonCode = "image-too-large";

    /// <summary>The media type of a PNG file, the only kind of exported file this unit writes.</summary>
    private const string PngMediaType = "image/png";

    /// <summary>The length of the signature every PNG file starts with.</summary>
    private const int PngSignatureLength = 8;

    /// <summary>The length of the data of a PNG <c>IHDR</c> chunk.</summary>
    private const int PngHeaderLength = 13;

    /// <summary>The PNG chunk type <c>IHDR</c>, the image header, as a big-endian number.</summary>
    private const uint IhdrChunkType = 0x49484452;

    /// <summary>The PNG chunk type <c>IDAT</c>, a piece of the image data, as a big-endian number.</summary>
    private const uint IdatChunkType = 0x49444154;

    /// <summary>The PNG chunk type <c>IEND</c>, the end of the file, as a big-endian number.</summary>
    private const uint IendChunkType = 0x49454E44;

    /// <summary>The largest PNG row filter type, Paeth; a PNG reader rejects any row tagged higher.</summary>
    private const byte MaxPngFilterType = 4;

    /// <summary>The modulus of the Adler-32 checksum that ends every zlib stream.</summary>
    private const uint AdlerModulus = 65521;

    /// <summary>The image decoder's default pixel budget, per image or mask, when no limit is set.</summary>
    /// <remarks>
    ///     CanvasNet.Pdf's default for an unset <see cref="PdfImageDecodeOptions.MaxPixels"/>. The
    ///     lossless export path applies the same budget before it exports an image, so an image the
    ///     decoder would refuse for its size is not admitted by the export path instead, and the
    ///     time spent inflating an image's data to check it is bounded exactly as a decode's is.
    /// </remarks>
    private const long DecoderDefaultMaxPixels = 67_108_864L;

    /// <summary>The largest number of pixels, per image or mask, the image decoder can produce.</summary>
    /// <remarks>
    ///     CanvasNet.Pdf places no limit on a width or height by itself; it bounds the pixel count,
    ///     and no <see cref="PdfImageDecodeOptions.MaxPixels"/> value raises it beyond this hard cap,
    ///     the largest pixel array .NET can allocate for one image. An image declaring more pixels
    ///     than this is refused by the decoder whatever limit the caller set, so its refusal is a
    ///     decoding limit and never a caller size skip. The lossless export path is held to the same
    ///     cap, so it never delivers an image the decoder would refuse.
    /// </remarks>
    private const long DecoderMaxPixels = 536_870_897L;

    /// <summary>The maximum number of affected item references recorded in any one note.</summary>
    /// <remarks>
    ///     Bounds the note text for a pathological document while still naming enough items to be
    ///     actionable; the count is always exact even when the item list is truncated.
    /// </remarks>
    private const int MaxAffectedItems = 20;

    /// <summary>
    ///     Extracts every embedded image on the selected pages, returning the links and the accounting.
    /// </summary>
    /// <param name="document">The open document the pages belong to; the decoder resolves image resources through it. Must not be null.</param>
    /// <param name="pages">The pages to extract from, already restricted to any requested range. Must not be null.</param>
    /// <param name="sink">The sink every image is written through. Must not be null.</param>
    /// <param name="options">The effective extraction options governing suppression and limits. Must not be null.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the image listing and decoding.</param>
    /// <returns>
    ///     The written images with the relative paths to link them by, together with the number of
    ///     images found and written. Returns an empty, zero-count result when embedded-image
    ///     extraction is disabled.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when any argument is <see langword="null"/>.</exception>
    /// <remarks>
    ///     Reports any decode-failure or size-skip notes before returning, so
    ///     the extraction record explains every image this backend did not write as requested. Side
    ///     effect: writes images and records notes on the sink.
    /// </remarks>
    internal static async ValueTask<PdfImageResult> ExtractAsync(
        PdfDocument document, IReadOnlyList<PdfPage> pages, IExtractionSink sink, ExtractionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(options);

        // A caller who disabled embedded images asked for none to be attempted; Core records that
        // deliberate absence itself, so this unit must not decode, count, or explain anything here
        if (!options.IncludeEmbeddedImages)
        {
            return PdfImageResult.Empty;
        }

        var accounting = new ImageAccounting();
        var written = new List<PdfExtractedImage>();
        var decodeOptions = DecodeOptionsFor(options);

        // Walk the selected pages in order so image ordinals follow document order
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pageNumber = page.Index + 1;
            foreach (var image in PdfKitImageExtractor.Extract(page, null, cancellationToken))
            {
                accounting.Found++;
                var extracted = await WriteImageAsync(
                        document, pageNumber, image, decodeOptions, accounting, sink, options, cancellationToken)
                    .ConfigureAwait(false);
                if (extracted is not null)
                {
                    written.Add(extracted);
                }
            }
        }

        ReportAccountingNotes(sink, accounting);
        return new PdfImageResult(written, accounting.Found, written.Count);
    }

    /// <summary>
    ///     Builds the decoder options that match this backend's delivery contract.
    /// </summary>
    /// <param name="options">The effective extraction options.</param>
    /// <returns>The decoder options.</returns>
    /// <remarks>
    ///     <para>
    ///         JPEG passthrough is allowed so a faithful JPEG keeps its own encoding. Masks are
    ///         applied: a soft mask, an explicit or color-key mask, or JPEG 2000 opacity becomes the
    ///         PNG's alpha channel, so the image delivered is the image the page draws, transparency
    ///         included. The decoder then never passes a masked JPEG through, because the JPEG file
    ///         alone cannot carry the mask; such a JPEG is decoded to PNG instead. The caller's
    ///         dimension limit, when set, also bounds the decoded pixel count (of the image and of
    ///         its masks), which guards an image whose decoded size differs from its dictionary's
    ///         declared size.
    ///     </para>
    ///     <para>
    ///         With no caller limit the pixel limit is left unset, which selects the decoder's
    ///         default pixel budget (67,108,864 pixels per image or mask) — a memory safeguard
    ///         against a document that declares a huge image, not a limit on width or height: an
    ///         image of any shape within that pixel count is decoded. An image beyond it is reported
    ///         as undecodable with the decoder's reason, which names the budget; a caller who wants
    ///         larger images decoded sets a dimension limit, whose square then becomes the budget,
    ///         up to the decoder's hard cap (see <see cref="DecoderMaxPixels"/>). A passed-through
    ///         JPEG is not subject to the budget, because no pixels are decoded. Pure.
    ///     </para>
    /// </remarks>
    private static PdfImageDecodeOptions DecodeOptionsFor(ExtractionOptions options) => new()
    {
        AllowJpegPassthrough = true,
        ApplyMasks = true,
        MaxPixels = options.MaxImageDimensionPx is { } maxDimension ? (long)maxDimension * maxDimension : null
    };

    /// <summary>
    ///     Writes one image through the sink, or records why it could not be written.
    /// </summary>
    /// <param name="document">The open document the image was listed from.</param>
    /// <param name="pageNumber">The 1-based page the image was found on, used for provenance.</param>
    /// <param name="image">The image to write.</param>
    /// <param name="decodeOptions">The decoder options.</param>
    /// <param name="accounting">The running accounting to record a skip or failure into.</param>
    /// <param name="sink">The sink to write through.</param>
    /// <param name="options">The effective options governing the size limits.</param>
    /// <param name="cancellationToken">A token to observe for cancellation.</param>
    /// <returns>The written image, or <see langword="null"/> when nothing was written.</returns>
    /// <remarks>
    ///     Applies the dimension limit first — a skip for size is a different fact from a decode
    ///     failure and must not be conflated with one — then exports or decodes, then applies the byte limit to
    ///     the bytes that would be written. Side effect: writes through the sink and mutates
    ///     <paramref name="accounting"/>.
    /// </remarks>
    private static async ValueTask<PdfExtractedImage?> WriteImageAsync(
        PdfDocument document, int pageNumber, PdfPageImage image, PdfImageDecodeOptions decodeOptions,
        ImageAccounting accounting, IExtractionSink sink, ExtractionOptions options,
        CancellationToken cancellationToken)
    {
        var reference = DescribeImage(pageNumber, accounting.Found);

        // A dimension beyond the caller's limit is skipped deliberately, not failed
        if (options.MaxImageDimensionPx is { } maxDimension
            && (image.Width > maxDimension || image.Height > maxDimension))
        {
            accounting.RecordSizeSkip(reference);
            return null;
        }

        var encoded = Encode(document, image, decodeOptions, options, reference, accounting, cancellationToken);
        if (encoded is null)
        {
            return null;
        }

        // A payload beyond the caller's byte budget is likewise a deliberate skip
        if (options.MaxImageBytes is { } maxBytes && encoded.Value.Bytes.LongLength > maxBytes)
        {
            accounting.RecordSizeSkip(reference);
            return null;
        }

        // Hand the bytes to Core, which allocates the name, deduplicates, and records the provenance
        var hint = new ImageHint(
            PreferredName: null,
            MediaType: encoded.Value.MediaType,
            WidthPx: encoded.Value.Width,
            HeightPx: encoded.Value.Height,
            SourcePage: pageNumber,
            SourceRef: reference,
            Transform: encoded.Value.Transform);
        using var stream = new MemoryStream(encoded.Value.Bytes, writable: false);
        var path = await sink.AddImageAsync(stream, hint, cancellationToken).ConfigureAwait(false);

        // An empty path means the sink declined to store the image; emit no link for it
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        return new PdfExtractedImage(pageNumber, path, reference);
    }

    /// <summary>
    ///     Exports or decodes one image and chooses the bytes, media type, and honest transform label for it.
    /// </summary>
    /// <param name="document">The open document the image was listed from.</param>
    /// <param name="image">The image to encode.</param>
    /// <param name="decodeOptions">The decoder options.</param>
    /// <param name="options">The effective extraction options, consulted for whether a size limit was set.</param>
    /// <param name="reference">The image's stable reference, for the accounting.</param>
    /// <param name="accounting">The running accounting to record a failure or size skip into.</param>
    /// <param name="cancellationToken">A token to observe for cancellation.</param>
    /// <returns>The encoded payload, or <see langword="null"/> when this extractor cannot deliver it.</returns>
    /// <remarks>
    ///     <para>
    ///         A lossless PNG export comes first (see <see cref="TryExportPng"/>): when PdfKit can
    ///         carry the stored data unchanged in a PNG file and that data holds the whole image, the
    ///         PNG is labeled <see cref="ImageTransform.RewrappedToPng"/> and the decoder is not
    ///         called. Otherwise the decoder's status decides the route: <see cref="PdfImageDecodeStatus.Decoded"/>
    ///         is a PNG labeled <see cref="ImageTransform.DecodedToPng"/>, and
    ///         <see cref="PdfImageDecodeStatus.Passthrough"/> is the original JPEG labeled
    ///         <see cref="ImageTransform.Passthrough"/>. Core derives the extension from the media
    ///         type, so the bytes on disk and the name they are under always agree.
    ///     </para>
    ///     <para>
    ///         Every other status yields <see langword="null"/> and a recorded failure carrying the
    ///         decoder's reason — including an <see cref="PdfImageDecodeStatus.Unsupported"/> JPEG,
    ///         whose stored file is not written because the decoder found nothing a typical viewer
    ///         could show faithfully — except a too-large result under a caller-set dimension limit
    ///         for an image whose declared pixel count is within the decoder's hard cap, which is
    ///         that limit at work and is recorded as a size skip. An image declaring more pixels than
    ///         the hard cap (<see cref="DecoderMaxPixels"/>) was admitted by the caller's limit and
    ///         refused by the decoder, so it is recorded as a failure. Side effect: mutates
    ///         <paramref name="accounting"/> when the image is not delivered.
    ///     </para>
    /// </remarks>
    private static EncodedImage? Encode(
        PdfDocument document, PdfPageImage image, PdfImageDecodeOptions decodeOptions, ExtractionOptions options,
        string reference, ImageAccounting accounting, CancellationToken cancellationToken)
    {
        // A PNG that carries the stored data unchanged is lossless, so it is preferred to a decode
        if (TryExportPng(image, decodeOptions, cancellationToken) is { } exported)
        {
            return new EncodedImage(
                exported, PngMediaType, ImageTransform.RewrappedToPng, image.Width, image.Height);
        }

        var result = PdfImageDecoder.Decode(document, image, decodeOptions, cancellationToken);
        var width = result.Width > 0 ? result.Width : image.Width;
        var height = result.Height > 0 ? result.Height : image.Height;

        switch (result.Status)
        {
            case PdfImageDecodeStatus.Decoded when result.Data is { Length: > 0 } png:
                return new EncodedImage(png, PngMediaType, ImageTransform.DecodedToPng, width, height);

            case PdfImageDecodeStatus.Passthrough when result.Data is { Length: > 0 } jpeg:
                return new EncodedImage(
                    jpeg, result.MediaType ?? "image/jpeg", ImageTransform.Passthrough, width, height);

            case PdfImageDecodeStatus.TooLarge
                when options.MaxImageDimensionPx is not null
                     && (long)image.Width * image.Height <= DecoderMaxPixels
                     && string.Equals(result.ReasonCode, ImageTooLargeReasonCode, StringComparison.Ordinal):
                accounting.RecordSizeSkip(reference);
                return null;
        }

        accounting.RecordUndecodable(EncodingOf(image), ReasonOf(result), reference);
        return null;
    }

    /// <summary>
    ///     Tries to make a lossless PNG file from an image's stored data without decoding any pixel.
    /// </summary>
    /// <param name="image">The image to export.</param>
    /// <param name="decodeOptions">The decoder options, whose pixel limit also bounds the export.</param>
    /// <param name="cancellationToken">A token to observe for cancellation while the data is checked.</param>
    /// <returns>
    ///     The PNG file's bytes, whose image data is byte-identical to the image's stored compressed
    ///     data; or <see langword="null"/> when no faithful PNG can be made this way and the image
    ///     must be decoded instead.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         PdfKit's <see cref="PdfPageImage.TryExportFile"/> writes only the PNG container around
    ///         the stored data and refuses, with a stable reason, any image a PNG cannot carry as the
    ///         page draws it: one with a soft mask, a stencil or color-key mask a PNG cannot express,
    ///         a non-default decode array, an unsupported color space or bit depth, or data that
    ///         needs decoding. Its refusal reason is not needed here, because a refused image simply
    ///         goes to the decoder, which explains anything it cannot deliver. An export in any other
    ///         format (JPEG, JPEG 2000, TIFF) is discarded for the reasons the class remarks give.
    ///     </para>
    ///     <para>
    ///         PdfKit does not inflate the data it exports, so a damaged stream — truncated, or with
    ///         a wrong zlib checksum — would be carried into a PNG that viewers show damaged or strict
    ///         PNG readers reject, while the decoder would report it or recover it leniently. An
    ///         exported PNG is therefore accepted only when the image data it carries is a complete,
    ///         checksum-verified zlib stream of exactly the rows its header declares (see
    ///         <see cref="CarriesWholeImage"/>). The export is attempted only within the decode
    ///         budget — the caller's limit squared, or the decoder's default, and never more than the
    ///         decoder's hard cap (<see cref="DecoderMaxPixels"/>) — so an image beyond it reaches the
    ///         decoder and is refused for its size exactly as before, rather than being delivered by
    ///         this route instead. Pure apart from reading the document.
    ///     </para>
    /// </remarks>
    private static byte[]? TryExportPng(
        PdfPageImage image, PdfImageDecodeOptions decodeOptions, CancellationToken cancellationToken)
    {
        // The export obeys a decode's size policy, hard cap included, so the route never decides admission
        var exportBudget = Math.Min(decodeOptions.MaxPixels ?? DecoderDefaultMaxPixels, DecoderMaxPixels);
        if ((long)image.Width * image.Height > exportBudget)
        {
            return null;
        }

        // Only a PNG export is written; every other container is left to the decoder's judgment
        if (!image.TryExportFile(out var file, out _)
            || file is null
            || !string.Equals(file.MediaType, PngMediaType, StringComparison.Ordinal))
        {
            return null;
        }

        // Copy the file, which may share memory with the document, then check the bytes it will carry
        var png = file.Data.ToArray();
        return CarriesWholeImage(png, image.Width, image.Height, cancellationToken) ? png : null;
    }

    /// <summary>
    ///     Checks that a PNG file carries a whole, undamaged image of the declared size.
    /// </summary>
    /// <param name="png">The PNG file bytes PdfKit exported.</param>
    /// <param name="width">The image's declared width, which the PNG header must state.</param>
    /// <param name="height">The image's declared height, which the PNG header must state.</param>
    /// <param name="cancellationToken">A token to observe for cancellation while the data is inflated.</param>
    /// <returns>
    ///     <see langword="true"/> when the file's image data inflates, checksum verified, to exactly
    ///     the rows its header declares, each tagged with a valid PNG filter type; otherwise
    ///     <see langword="false"/>.
    /// </returns>
    /// <remarks>
    ///     A row holds one filter-type byte followed by <c>width × channels × bit depth</c> bits
    ///     rounded up to a whole byte, the channels following from the header's color type (one for
    ///     a palette image, whose samples are indices). An interlaced layout, which PdfKit never
    ///     writes, is not accepted. The check reads the file, not the PDF stream, so it judges the
    ///     bytes a PNG reader will see. Pure apart from the allocation of the joined image data.
    /// </remarks>
    private static bool CarriesWholeImage(byte[] png, int width, int height, CancellationToken cancellationToken)
    {
        // A PNG file starts with its signature and then its IHDR chunk
        const int HeaderOffset = PngSignatureLength + 8;
        if (png.Length < HeaderOffset + PngHeaderLength
            || BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(PngSignatureLength + 4, 4)) != IhdrChunkType)
        {
            return false;
        }

        var header = png.AsSpan(HeaderOffset, PngHeaderLength);
        if (BinaryPrimitives.ReadUInt32BigEndian(header) != (uint)width
            || BinaryPrimitives.ReadUInt32BigEndian(header[4..]) != (uint)height
            || header[12] != 0
            || PngChannelsOf(header[9]) is not { } channels
            || ImageDataOf(png) is not { } data)
        {
            return false;
        }

        var rowLength = 1 + ((((long)width * channels * header[8]) + 7) / 8);
        return InflatesToWholeRows(data, rowLength, rowLength * height, cancellationToken);
    }

    /// <summary>
    ///     Gets the number of samples per pixel a PNG color type declares.
    /// </summary>
    /// <param name="colorType">The color type from the PNG header.</param>
    /// <returns>The channel count, or <see langword="null"/> for a color type PNG does not define.</returns>
    /// <remarks>Pure.</remarks>
    private static int? PngChannelsOf(byte colorType) => colorType switch
    {
        0 or 3 => 1,
        2 => 3,
        4 => 2,
        6 => 4,
        _ => null
    };

    /// <summary>
    ///     Joins the data of every <c>IDAT</c> chunk of a PNG file into the one zlib stream they form.
    /// </summary>
    /// <param name="png">The PNG file bytes.</param>
    /// <returns>
    ///     The compressed image data, or <see langword="null"/> when the chunk framing is broken or
    ///     the file carries no image data.
    /// </returns>
    /// <remarks>
    ///     Walks the length-type-data-CRC chunks after the signature through <c>IEND</c>; the chunk
    ///     CRCs are PdfKit's own and are not rechecked. Pure apart from the allocation.
    /// </remarks>
    private static byte[]? ImageDataOf(byte[] png)
    {
        using var data = new MemoryStream();
        var offset = PngSignatureLength;
        while (png.Length - offset >= 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            var type = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 4, 4));
            if (length > (uint)(png.Length - offset - 12))
            {
                return null;
            }

            if (type == IdatChunkType)
            {
                data.Write(png, offset + 8, (int)length);
            }
            else if (type == IendChunkType)
            {
                return data.Length > 0 ? data.ToArray() : null;
            }

            offset += 12 + (int)length;
        }

        return null;
    }

    /// <summary>
    ///     Inflates a zlib stream and checks it holds exactly the expected PNG rows and nothing else.
    /// </summary>
    /// <param name="data">The zlib stream.</param>
    /// <param name="rowLength">The length of one row, its filter-type byte included.</param>
    /// <param name="expectedLength">The total inflated length the rows make.</param>
    /// <param name="cancellationToken">A token to observe for cancellation between reads.</param>
    /// <returns>
    ///     <see langword="true"/> when the stream inflates to exactly <paramref name="expectedLength"/>
    ///     bytes, every row starts with a filter type of 0 to 4, and the stream ends with the
    ///     Adler-32 checksum of those bytes; otherwise <see langword="false"/>.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         The inflated data is streamed through a small fixed buffer, so the memory the check
    ///         needs does not grow with the decoded image size; it grows only with the compressed
    ///         size, because the caller holds the exported PNG and its joined image data.
    ///         <see cref="ZLibStream"/> verifies the checksum when the stream ends with one,
    ///         failing with <see cref="InvalidDataException"/> on a mismatch or damaged deflate data,
    ///         but it accepts a stream whose checksum is missing or that has bytes after it. The
    ///         checksum is therefore also computed here and compared with the stream's last four
    ///         bytes, which holds only when the checksum is present and nothing follows it — so a
    ///         short, long, unchecked, or padded stream all fall back to the decoder.
    ///     </para>
    ///     <para>
    ///         The filter-type check stands in for the one a PNG reader makes: a PDF predictor row
    ///         with an unknown tag would otherwise be carried into a PNG no reader accepts. Pure.
    ///     </para>
    /// </remarks>
    private static bool InflatesToWholeRows(
        byte[] data, long rowLength, long expectedLength, CancellationToken cancellationToken)
    {
        // The buffer is kept below 5552 bytes, the longest run Adler-32's 32-bit sums allow unreduced
        Span<byte> buffer = stackalloc byte[4096];
        uint sum = 1;
        uint sumOfSums = 0;
        long total = 0;
        long nextRow = 0;
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(data, writable: false), CompressionMode.Decompress);
            int read;
            while ((read = zlib.Read(buffer)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (read > expectedLength - total)
                {
                    return false;
                }

                // Every row starts with its PNG filter type, which runs from 0 (None) to 4 (Paeth)
                for (; nextRow < total + read; nextRow += rowLength)
                {
                    if (buffer[(int)(nextRow - total)] > MaxPngFilterType)
                    {
                        return false;
                    }
                }

                foreach (var value in buffer[..read])
                {
                    sum += value;
                    sumOfSums += sum;
                }

                sum %= AdlerModulus;
                sumOfSums %= AdlerModulus;
                total += read;
            }
        }
        catch (InvalidDataException)
        {
            return false;
        }

        return total == expectedLength
               && data.Length >= 6
               && BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(data.Length - 4)) == ((sumOfSums << 16) | sum);
    }
    /// <summary>
    ///     Reads the effective PDF filter name of an image.
    /// </summary>
    /// <param name="image">The image whose filter chain is inspected.</param>
    /// <returns>The last filter in the chain, or <see cref="NoFilterName"/> when none is declared.</returns>
    /// <remarks>
    ///     The last entry of a filter chain is the image encoding; earlier entries are transport
    ///     compressions. PdfKit normalizes the abbreviated names inline images use. Pure.
    /// </remarks>
    private static string EncodingOf(PdfPageImage image) =>
        image.Filters.Count > 0 ? image.Filters[^1].Value : NoFilterName;

    /// <summary>
    ///     Reads the plain-language reason the decoder gave for not delivering an image.
    /// </summary>
    /// <param name="result">The unsuccessful decode result.</param>
    /// <returns>The decoder's reason, its reason code when it gave no text, or a generic phrase.</returns>
    /// <remarks>
    ///     Never empty, so the note always says why. The decoder's reason always ends with a full
    ///     stop; that stop is dropped because the reason is quoted inside a sentence of the note,
    ///     before a count, and keeping it would leave the note with a stray period mid-sentence. Pure.
    /// </remarks>
    private static string ReasonOf(PdfImageDecodeResult result)
    {
        var reason = result.Reason?.Trim().TrimEnd('.').Trim();
        if (!string.IsNullOrEmpty(reason))
        {
            return reason;
        }

        return string.IsNullOrWhiteSpace(result.ReasonCode) ? "no reason given" : result.ReasonCode;
    }

    /// <summary>
    ///     Builds the stable reference that identifies an image within the document.
    /// </summary>
    /// <param name="pageNumber">The 1-based page the image was found on.</param>
    /// <param name="ordinal">The 1-based discovery ordinal across the whole extraction.</param>
    /// <returns>A reference such as <c>page 2 image 3</c>.</returns>
    /// <remarks>
    ///     The page and discovery ordinal are used rather than the image's resource name or object
    ///     number: an inline image has neither, and one image XObject drawn twice has the same name
    ///     both times, whereas the ordinal is unique and stable for a given document and page range.
    ///     That keeps note text and manifest provenance byte-deterministic across runs. Pure.
    /// </remarks>
    private static string DescribeImage(int pageNumber, int ordinal) =>
        string.Format(CultureInfo.InvariantCulture, "page {0} image {1}", pageNumber, ordinal);

    /// <summary>
    ///     Reports the decode-failure and size-skip notes.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="accounting">The completed accounting for the run.</param>
    /// <remarks>
    ///     Each condition gets its own note so a reader can tell a decode failure from a size skip;
    ///     collapsing them into one would blur the difference between "could not decode" and "did
    ///     not write because of the chosen limits". Side effect: records notes on the sink.
    /// </remarks>
    private static void ReportAccountingNotes(IExtractionSink sink, ImageAccounting accounting)
    {
        if (accounting.UndecodableCount > 0)
        {
            ReportUndecodableNote(sink, accounting);
        }

        if (accounting.SizeSkippedCount > 0)
        {
            ReportSizeSkipNote(sink, accounting);
        }
    }

    /// <summary>
    ///     Reports a note for images the decoder could not deliver.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="accounting">The completed accounting supplying the counts, encodings, and reasons.</param>
    /// <remarks>
    ///     A decode refusal means DocDown tried to produce an extracted image and could not complete
    ///     that step, which is exactly the kind of fact an <see cref="ExtractionNote"/> exists to
    ///     carry. Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportUndecodableNote(IExtractionSink sink, ImageAccounting accounting)
    {
        var encodings = accounting.DescribeUndecodable();
        var counted = Counted(accounting.UndecodableCount, accounting.Found);
        var affectedItems = DescribeAffectedItems(accounting.UndecodableItems, accounting.UndecodableCount);

        sink.ReportNote(new ExtractionNote(
            $"{counted} embedded images could not be decoded ({encodings}); "
            + $"those images were not written{affectedItems}."));
    }

    /// <summary>
    ///     Reports a note for images skipped because they exceed a caller-supplied limit.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="accounting">The completed accounting supplying the counts and references.</param>
    /// <remarks>
    ///     Kept separate from the decode-failure note because the two facts mean different things: a
    ///     size skip came from the chosen extraction options rather than from the document encoding.
    ///     Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportSizeSkipNote(IExtractionSink sink, ImageAccounting accounting)
    {
        var counted = Counted(accounting.SizeSkippedCount, accounting.Found);
        var affectedItems = DescribeAffectedItems(accounting.SizeSkippedItems, accounting.SizeSkippedCount);
        sink.ReportNote(new ExtractionNote(
            $"{counted} embedded images exceeded the caller's image size or dimension limit and were "
            + $"not written{affectedItems}."));
    }

    /// <summary>
    ///     Formats the affected item list for inclusion in a note.
    /// </summary>
    /// <param name="items">The bounded list of item references.</param>
    /// <param name="totalCount">The true number of affected items represented by the list.</param>
    /// <returns>
    ///     A semicolon-prefixed clause naming the affected items, or an empty string when no item was
    ///     recorded.
    /// </returns>
    /// <remarks>
    ///     The clause stays within one sentence by using semicolons, which lets the surrounding note
    ///     remain a single factual statement while still naming specific examples. Pure.
    /// </remarks>
    private static string DescribeAffectedItems(IReadOnlyList<string> items, int totalCount)
    {
        if (items.Count == 0)
        {
            return string.Empty;
        }

        var description = string.Join(", ", items);
        return totalCount > items.Count
            ? string.Format(
                CultureInfo.InvariantCulture,
                "; affected items: {0} (first {1} shown)",
                description,
                items.Count)
            : "; affected items: " + description;
    }

    /// <summary>
    ///     Formats an "n of m" phrase with invariant digits.
    /// </summary>
    /// <param name="count">The affected count.</param>
    /// <param name="found">The total number of images found.</param>
    /// <returns>A phrase such as <c>2 of 8</c>.</returns>
    /// <remarks>Invariant formatting keeps note text byte-identical across locales. Pure.</remarks>
    private static string Counted(int count, int found) => string.Format(
        CultureInfo.InvariantCulture, "{0} of {1}", count, found);

    /// <summary>
    ///     The running tally of what an image extraction found, skipped, and could not decode.
    /// </summary>
    /// <remarks>
    ///     Separated from the extraction walk so the note-reporting rules can be read and tested as one
    ///     coherent accounting policy rather than as side effects scattered through a loop. Encodings
    ///     and reasons are held in sorted maps and item lists are appended in document order, which is
    ///     what makes the resulting note text byte-deterministic across runs. Not thread-safe.
    /// </remarks>
    private sealed class ImageAccounting
    {
        /// <summary>Counts of undecodable images by encoding and decoder reason, sorted for deterministic text.</summary>
        private readonly SortedDictionary<string, int> _undecodableByEncoding = [with(StringComparer.Ordinal)];

        /// <summary>The references of undecodable images, in document order and bounded in length.</summary>
        private readonly List<string> _undecodableItems = [];

        /// <summary>The references of images skipped for size, in document order and bounded in length.</summary>
        private readonly List<string> _sizeSkippedItems = [];

        /// <summary>Gets or sets the number of images found, counting every image on every selected page.</summary>
        /// <remarks>The ledger denominator; incremented before any decision is taken about an image.</remarks>
        public int Found { get; set; }

        /// <summary>Gets the number of images that could not be decoded and were not written.</summary>
        /// <remarks>Counts losses only; this number is what the "not written" note reports.</remarks>
        public int UndecodableCount { get; private set; }

        /// <summary>Gets the number of images skipped because of a caller size limit.</summary>
        public int SizeSkippedCount { get; private set; }

        /// <summary>Gets the bounded, ordered references of the undecodable images.</summary>
        public IReadOnlyList<string> UndecodableItems => _undecodableItems;

        /// <summary>Gets the bounded, ordered references of the size-skipped images.</summary>
        public IReadOnlyList<string> SizeSkippedItems => _sizeSkippedItems;

        /// <summary>
        ///     Records an image the decoder could not deliver, grouped by its encoding and the reason.
        /// </summary>
        /// <param name="encoding">The PDF filter name of the image.</param>
        /// <param name="reason">The decoder's plain-language reason.</param>
        /// <param name="reference">The image's stable reference.</param>
        /// <remarks>Grouping by encoding and reason is what lets the note say why rather than just how many.</remarks>
        public void RecordUndecodable(string encoding, string reason, string reference)
        {
            UndecodableCount++;
            var key = string.Format(CultureInfo.InvariantCulture, "{0} ({1})", encoding, reason);
            _undecodableByEncoding[key] = _undecodableByEncoding.GetValueOrDefault(key) + 1;
            Append(_undecodableItems, reference);
        }

        /// <summary>
        ///     Records an image skipped because it exceeds a caller-supplied limit.
        /// </summary>
        /// <param name="reference">The image's stable reference.</param>
        /// <remarks>Tracked apart from decode failures so the two are never conflated in a note.</remarks>
        public void RecordSizeSkip(string reference)
        {
            SizeSkippedCount++;
            Append(_sizeSkippedItems, reference);
        }

        /// <summary>
        ///     Renders the undecodable encodings, their reasons, and their counts as deterministic text.
        /// </summary>
        /// <returns>A phrase such as <c>JBIG2Decode (JBIG2Decode is not supported): 1</c>.</returns>
        /// <remarks>
        ///     Sorted so two runs over the same document produce byte-identical note text regardless of
        ///     the order the images happened to be visited. Pure.
        /// </remarks>
        public string DescribeUndecodable() => Describe(_undecodableByEncoding);

        /// <summary>
        ///     Renders a tally as deterministic text.
        /// </summary>
        /// <param name="tally">The counts to render, already sorted by key.</param>
        /// <returns>A phrase such as <c>a: 1; b: 2</c>.</returns>
        /// <remarks>Kept separate from the tally it renders so the note shape is stated once. Pure.</remarks>
        private static string Describe(SortedDictionary<string, int> tally) => string.Join("; ", tally.Select(
            entry => string.Format(CultureInfo.InvariantCulture, "{0}: {1}", entry.Key, entry.Value)));

        /// <summary>
        ///     Appends a reference to a bounded list.
        /// </summary>
        /// <param name="items">The list to append to.</param>
        /// <param name="reference">The reference to append.</param>
        /// <remarks>Bounded so a pathological document cannot produce an unreadable note. Pure apart from the append.</remarks>
        private static void Append(List<string> items, string reference)
        {
            if (items.Count < MaxAffectedItems)
            {
                items.Add(reference);
            }
        }
    }

    /// <summary>
    ///     The bytes, media type, honest provenance label, and pixel size chosen for one image.
    /// </summary>
    /// <param name="Bytes">The bytes to write.</param>
    /// <param name="MediaType">The media type those bytes actually are.</param>
    /// <param name="Transform">How the bytes were produced, as reported to the sink.</param>
    /// <param name="Width">The image width in pixels.</param>
    /// <param name="Height">The image height in pixels.</param>
    /// <remarks>
    ///     The bytes, media type, and transform travel together because they must agree: a mismatch
    ///     between them is precisely the dishonesty this unit exists to avoid. Immutable and
    ///     thread-safe.
    /// </remarks>
    private readonly record struct EncodedImage(
        byte[] Bytes, string MediaType, ImageTransform Transform, int Width, int Height);
}

/// <summary>
///     One embedded image that was successfully written, with the path to link it by.
/// </summary>
/// <param name="PageNumber">The 1-based page the image was found on.</param>
/// <param name="RelativePath">The relative path the sink allocated, used in the markdown link.</param>
/// <param name="Description">The stable reference identifying the image, used as link text.</param>
/// <remarks>
///     Returned rather than linked in place so the text extractor decides where in the markdown flow
///     each image appears. Immutable and thread-safe.
/// </remarks>
internal sealed record PdfExtractedImage(int PageNumber, string RelativePath, string Description);

/// <summary>
///     The outcome of extracting a document's embedded images.
/// </summary>
/// <param name="Images">The images written, in document order.</param>
/// <param name="Found">The number of images found across the selected pages.</param>
/// <param name="Written">The number of images actually written.</param>
/// <remarks>
///     Carries the found and written counts alongside the links so the caller can describe the
///     extraction without recounting. Immutable and thread-safe.
/// </remarks>
internal sealed record PdfImageResult(IReadOnlyList<PdfExtractedImage> Images, int Found, int Written)
{
    /// <summary>The result of an extraction that attempted nothing.</summary>
    /// <remarks>Used when embedded-image extraction is disabled, where Core owns the explanation.</remarks>
    public static PdfImageResult Empty { get; } = new([], 0, 0);
}
