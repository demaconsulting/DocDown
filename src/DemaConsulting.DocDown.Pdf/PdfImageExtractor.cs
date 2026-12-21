using System.Collections.Frozen;
using System.Globalization;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf.Shared;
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

    /// <summary>The name used for an image whose filter is not one of the standard filters.</summary>
    /// <remarks>A filter name is chosen by the document, so a nonstandard one is described by its kind rather than repeated.</remarks>
    private const string UnrecognizedFilterName = "an unrecognized filter";

    /// <summary>The reason stated when the decoder gave no usable reason code.</summary>
    private const string NoReasonGiven = "no reason given";

    /// <summary>The reason stated for an image refused because a color space it uses refers to itself.</summary>
    /// <remarks>Fixed DocDown wording; see <see cref="PdfColorSpaceGuard"/>.</remarks>
    internal const string CyclicColorSpaceReason = "a color space that refers to itself";

    /// <summary>The reason stated for an image refused because its color spaces nest beyond the limit.</summary>
    /// <remarks>Fixed DocDown wording built from <see cref="PdfColorSpaceGuard.MaxColorSpaceNesting"/>.</remarks>
    internal static readonly string DeepColorSpaceReason = string.Format(
        CultureInfo.InvariantCulture, "color spaces nested more than {0} levels deep", PdfColorSpaceGuard.MaxColorSpaceNesting);

    /// <summary>The reason stated for an image refused because checking its color spaces would visit too many nodes.</summary>
    /// <remarks>
    ///     Fixed DocDown wording for <see cref="ColorSpaceFinding.TooComplex"/>; see
    ///     <see cref="PdfColorSpaceGuard.MaxNodesVisited"/>.
    /// </remarks>
    internal const string ComplexColorSpaceReason = "more color-space resources than DocDown checks safely";

    /// <summary>The longest decoder reason code repeated in a note when DocDown has no phrase for it.</summary>
    /// <remarks>The decoder's codes are short identifiers such as <c>unsupported-color-space</c>.</remarks>
    private const int MaxReasonCodeLength = 40;

    /// <summary>The standard image and transport filters of ISO 32000-2 §7.4, the only filter names a note repeats.</summary>
    private static readonly FrozenSet<string> StandardFilterNames = new[]
    {
        "ASCIIHexDecode", "ASCII85Decode", "LZWDecode", "FlateDecode", "RunLengthDecode", "CCITTFaxDecode",
        "JBIG2Decode", "DCTDecode", "JPXDecode", "Crypt", "BrotliDecode"
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>DocDown's plain phrase for each stable reason code of CanvasNet.Pdf's image decoder.</summary>
    /// <remarks>
    ///     Written here rather than taken from the decoder's reason text, which can name values the
    ///     document chose; the codes are stable and never reused for another cause.
    /// </remarks>
    private static readonly FrozenDictionary<string, string> ReasonPhrases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["unsupported-filter"] = "unsupported image filter",
        ["unsupported-color-space"] = "unsupported color space",
        ["unsupported-bit-depth"] = "unsupported bit depth",
        ["unsupported-jpeg"] = "unsupported JPEG encoding",
        ["unsupported-jpx"] = "unsupported JPEG 2000 feature",
        ["unsupported-jbig2"] = "unsupported JBIG2 feature",
        ["unsupported-feature"] = "unsupported image feature",
        ["invalid-image-data"] = "malformed or truncated image data",
        ["invalid-compressed-data"] = "corrupt or truncated compressed data",
        ["invalid-pdf-data"] = "an object the image refers to could not be read",
        ["document-disposed"] = "the document was closed",
        ["limit-exceeded"] = "a decoding limit was reached",
        ["out-of-memory"] = "not enough memory to decode"
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The decoder's reason code for an image beyond the configured pixel limit.</summary>
    /// <remarks>
    ///     When the caller set a dimension limit that admits the image's declared size to the decoder,
    ///     this outcome is the caller's size limit at work and is reported as a size skip rather than
    ///     as a decoding failure.
    /// </remarks>
    private const string ImageTooLargeReasonCode = "image-too-large";

    /// <summary>The media type of a PNG file, the only kind of exported file this unit writes.</summary>
    private const string PngMediaType = "image/png";

    /// <summary>The image decoder's default pixel budget, per image or mask, when no limit is set.</summary>
    /// <remarks>
    ///     CanvasNet.Pdf's default for an unset <see cref="PdfImageDecodeOptions.MaxPixels"/>. The
    ///     lossless export path applies the same budget before it exports an image, so an image the
    ///     decoder would refuse for its size is not admitted by the export path instead, and the
    ///     time PdfKit spends inflating an image's data to validate its export is bounded exactly as
    ///     a decode's is.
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
    /// <param name="figureText">
    ///     The caption and alternate description of each figure, keyed by the page and drawing
    ///     operation of the figure's image, offered as the image's description. Must not be null.
    /// </param>
    /// <param name="sink">The sink every image is written through. Must not be null.</param>
    /// <param name="options">The effective extraction options governing suppression and limits. Must not be null.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is checked between pages and between images, and passed into the image listing, the export, and decoding.</param>
    /// <returns>
    ///     The written images with the relative paths to link them by, together with the number of
    ///     images found and written. Returns an empty, zero-count result when embedded-image
    ///     extraction is disabled.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when any argument is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
    /// <remarks>
    ///     Reports any decode-failure or size-skip notes before returning, so
    ///     the extraction record explains every image this backend did not write as requested. An
    ///     image a figure draws is described by that figure's text, chosen by Core's
    ///     <see cref="ImageTextSelector"/> as the Word backend chooses it (see
    ///     <see cref="DescribeImage(int, int, PdfFigureText?)"/>). Side effect: writes images and
    ///     records notes on the sink.
    /// </remarks>
    internal static async ValueTask<PdfImageResult> ExtractAsync(
        PdfDocument document, IReadOnlyList<PdfPage> pages, IReadOnlyDictionary<PdfImageDrawKey, PdfFigureText> figureText,
        IExtractionSink sink, ExtractionOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(figureText);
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
                // Observe cancellation between images, not only between pages
                cancellationToken.ThrowIfCancellationRequested();
                accounting.Found++;
                var drawKey = PdfImageDrawKey.Of(page.Index, image);
                var text = drawKey is { } key && figureText.TryGetValue(key, out var found) ? found : null;
                var description = DescribeImage(pageNumber, accounting.Found, text);
                var extracted = await WriteImageAsync(
                        document, image, drawKey, description, decodeOptions, accounting, sink, options,
                        cancellationToken)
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
    /// <param name="image">The image to write.</param>
    /// <param name="drawKey">The page and drawing operation that painted the image, or <see langword="null"/> when unknown.</param>
    /// <param name="description">The image's reference, naming hint, link text, and manifest description.</param>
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
        PdfDocument document, PdfPageImage image, PdfImageDrawKey? drawKey, ImageDescription description,
        PdfImageDecodeOptions decodeOptions, ImageAccounting accounting, IExtractionSink sink,
        ExtractionOptions options, CancellationToken cancellationToken)
    {
        var reference = description.Reference;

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
            PreferredName: description.PreferredName,
            MediaType: encoded.Value.MediaType,
            WidthPx: encoded.Value.Width,
            HeightPx: encoded.Value.Height,
            SourcePage: description.PageNumber,
            SourceRef: reference,
            Transform: encoded.Value.Transform,
            Description: description.Description,
            DescriptionSource: description.DescriptionSource);
        using var stream = new MemoryStream(encoded.Value.Bytes, writable: false);
        var path = await sink.AddImageAsync(stream, hint, cancellationToken).ConfigureAwait(false);

        // An empty path means the sink declined to store the image; emit no link for it
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        return new PdfExtractedImage(description.PageNumber, path, description.AltText, drawKey);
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
    ///         carry the stored data unchanged in a PNG file and confirms that data is intact, the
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
        // An image whose color spaces refer to themselves or nest too deeply is never handed on
        if (ColorSpaceRefusal(document, image) is { } refusal)
        {
            accounting.RecordUndecodable(EncodingOf(image), refusal, reference);
            return null;
        }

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

        accounting.RecordUndecodable(EncodingOf(image), ReasonOf(result, decodeOptions), reference);
        return null;
    }

    /// <summary>
    ///     Checks an image's color spaces before it is exported or decoded, and gives the fixed reason when it is refused.
    /// </summary>
    /// <param name="document">The open document the image was listed from, which resolves its objects.</param>
    /// <param name="image">The image to check.</param>
    /// <returns>
    ///     <see cref="CyclicColorSpaceReason"/>, <see cref="DeepColorSpaceReason"/>, or
    ///     <see cref="ComplexColorSpaceReason"/> when the image must not be handed on; otherwise <see langword="null"/>.
    /// </returns>
    /// <remarks>
    ///     DocDown's own defense in depth in front of the decoder and the exporter: a color space that refers
    ///     to itself, or nests beyond <see cref="PdfColorSpaceGuard.MaxColorSpaceNesting"/> steps, could drive a
    ///     dependency's walk until the process's stack is exhausted, which no handler can catch, and one whose
    ///     check would visit more than <see cref="PdfColorSpaceGuard.MaxNodesVisited"/> nodes cannot be shown free
    ///     of either. Such an image is not decoded and not written, and the accounting states the fixed reason. Read-only.
    /// </remarks>
    private static string? ColorSpaceRefusal(PdfDocument document, PdfPageImage image) =>
        PdfColorSpaceGuard.Inspect(image, document) switch
        {
            ColorSpaceFinding.Cycle => CyclicColorSpaceReason,
            ColorSpaceFinding.TooDeep => DeepColorSpaceReason,
            ColorSpaceFinding.TooComplex => ComplexColorSpaceReason,
            _ => null
        };

    /// <summary>
    ///     Tries to make a lossless PNG file from an image's stored data without decoding any pixel.
    /// </summary>
    /// <param name="image">The image to export.</param>
    /// <param name="decodeOptions">The decoder options, whose pixel limit also bounds the export.</param>
    /// <param name="cancellationToken">Passed to the export, which observes it on entry and while it validates Flate data.</param>
    /// <returns>
    ///     The PNG file's bytes, whose image data is byte-identical to the image's stored compressed
    ///     data; or <see langword="null"/> when no faithful PNG can be made this way and the image
    ///     must be decoded instead.
    /// </returns>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is cancelled.</exception>
    /// <remarks>
    ///     <para>
    ///         PdfKit's <see cref="PdfPageImage.TryExportFile"/> writes only the PNG container around
    ///         the stored data and refuses, with a stable reason, any image a PNG cannot carry as the
    ///         page draws it: one with a soft mask, a stencil or color-key mask a PNG cannot express,
    ///         a non-default decode array, an unsupported color space or bit depth, or data that
    ///         needs decoding. It also validates the Flate data of a PNG export, refusing data that is
    ///         truncated or otherwise invalid, lacks or fails its zlib checksum, has bytes after its
    ///         end, or carries a row with an unknown PNG filter type (<c>export.corrupt-data</c>), and
    ///         data that inflates cleanly to a length other than the image's rows need
    ///         (<c>export.length-mismatch</c>), so a damaged stream is never carried into a PNG that
    ///         viewers show damaged or strict PNG readers reject. No refusal reason is needed here,
    ///         because a refused image, damaged or not, simply goes to the decoder, which decodes it
    ///         or explains what it cannot deliver. An export in any other format (JPEG, JPEG 2000,
    ///         TIFF) is discarded for the reasons the class remarks give.
    ///     </para>
    ///     <para>
    ///         The export is attempted only within the decode budget — the caller's limit squared, or
    ///         the decoder's default, and never more than the decoder's hard cap
    ///         (<see cref="DecoderMaxPixels"/>) — so an image beyond it reaches the decoder and is
    ///         refused for its size exactly as before, rather than being delivered by this route
    ///         instead; PdfKit's own export limit is larger and would admit it.
    ///     </para>
    ///     <para>
    ///         Cancellation is passed to PdfKit's export, which checks it on entry and at least once
    ///         for every megabyte of Flate data it inflates while validating, and throws
    ///         <see cref="OperationCanceledException"/> rather than reporting a refusal, so a
    ///         cancelled export is never mistaken for an image that needs the decoder. Pure apart
    ///         from reading the document.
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

        // The export observes the token itself and throws when it is cancelled
        var isExported = image.TryExportFile(out var file, out _, cancellationToken);

        // Only a PNG export PdfKit confirmed intact is written; every other outcome is left to the decoder
        if (!isExported
            || file is null
            || !string.Equals(file.MediaType, PngMediaType, StringComparison.Ordinal))
        {
            return null;
        }

        // Copy the file, which may share memory with the document
        return file.Data.ToArray();
    }

    /// <summary>
    ///     Names the effective filter of an image, as a note may name it.
    /// </summary>
    /// <param name="image">The image whose filter chain is inspected.</param>
    /// <returns>
    ///     The last filter in the chain when it is one of the standard filters
    ///     (<see cref="StandardFilterNames"/>); <see cref="UnrecognizedFilterName"/> for any other name;
    ///     <see cref="NoFilterName"/> when none is declared.
    /// </returns>
    /// <remarks>
    ///     The last entry of a filter chain is the image encoding; earlier entries are transport
    ///     compressions. PdfKit normalizes the abbreviated names inline images use. A filter name is a
    ///     PDF name the document chooses, and a note is read by a model, so a name outside the
    ///     standard set is never repeated: the item is described by its kind instead. Pure.
    /// </remarks>
    private static string EncodingOf(PdfPageImage image)
    {
        if (image.Filters.Count == 0)
        {
            return NoFilterName;
        }

        var name = image.Filters[^1].Value;
        return StandardFilterNames.Contains(name) ? name : UnrecognizedFilterName;
    }

    /// <summary>
    ///     States, in DocDown's own words, why the decoder could not deliver an image.
    /// </summary>
    /// <param name="result">The unsuccessful decode result.</param>
    /// <param name="decodeOptions">The decoder options the image was decoded with, whose pixel budget a too-large result names.</param>
    /// <returns>
    ///     The plain phrase for the decoder's stable reason code (<see cref="ReasonPhrases"/>); the code
    ///     itself when DocDown has no phrase for it and it is a short lower-case identifier; otherwise
    ///     <c>no reason given</c>.
    /// </returns>
    /// <remarks>
    ///     The decoder's own reason text can name values the document chose (a filter, a color space, a
    ///     function), and a note is read by a model, so only the stable code is used and the text is
    ///     never quoted. Never empty, so the note always says why. Pure.
    /// </remarks>
    private static string ReasonOf(PdfImageDecodeResult result, PdfImageDecodeOptions decodeOptions)
    {
        var code = result.ReasonCode;
        if (string.IsNullOrEmpty(code))
        {
            return NoReasonGiven;
        }

        // A size refusal names the budget DocDown set, a number of its own rather than of the document
        if (string.Equals(code, ImageTooLargeReasonCode, StringComparison.Ordinal))
        {
            return string.Format(
                CultureInfo.InvariantCulture, "more than the decoding budget of {0} pixels",
                Math.Min(decodeOptions.MaxPixels ?? DecoderDefaultMaxPixels, DecoderMaxPixels));
        }

        if (ReasonPhrases.TryGetValue(code, out var phrase))
        {
            return phrase;
        }

        // An unknown code is repeated only when it has the shape of a stable code
        var isStableCode = code.Length <= MaxReasonCodeLength
                           && char.IsAsciiLetterLower(code[0])
                           && code.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');
        return isStableCode ? code : NoReasonGiven;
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
    private static string ReferenceOf(int pageNumber, int ordinal) =>
        string.Format(CultureInfo.InvariantCulture, "page {0} image {1}", pageNumber, ordinal);

    /// <summary>
    ///     Describes an image from the text of the figure that draws it, following Core's image-text policy.
    /// </summary>
    /// <param name="pageNumber">The 1-based page the image was found on.</param>
    /// <param name="ordinal">The 1-based discovery ordinal across the whole extraction.</param>
    /// <param name="figureText">The caption and alternate description of the figure, or <see langword="null"/> when no figure draws the image.</param>
    /// <returns>The image's reference, naming hint, link text, and manifest description.</returns>
    /// <remarks>
    ///     The figure's alternate description is offered as a description and its caption as a
    ///     caption, and <see cref="ImageTextSelector"/> chooses between them exactly as it does for
    ///     the Word backend: the chosen text seeds the file name, a descriptive choice becomes the
    ///     link text (escaped by <see cref="ImageLinkText.Alt(string?)"/>), and the manifest records
    ///     the chosen text with its source. An image no figure describes keeps its stable reference
    ///     as its link text and has no description. Pure.
    /// </remarks>
    private static ImageDescription DescribeImage(int pageNumber, int ordinal, PdfFigureText? figureText)
    {
        var reference = ReferenceOf(pageNumber, ordinal);
        var selected = figureText is null
            ? null
            : ImageTextSelector.Select(
            [
                new ImageTextCandidate(figureText.AlternateDescription, ImageTextSource.Description),
                new ImageTextCandidate(figureText.Caption, ImageTextSource.Caption)
            ]);
        if (selected is null)
        {
            return new ImageDescription(pageNumber, reference, null, reference, null, null);
        }

        var altText = selected.Confidence == ImageTextConfidence.Descriptive ? ImageLinkText.Alt(selected.Text) : reference;
        var described = selected.Confidence != ImageTextConfidence.Fallback;
        return new ImageDescription(
            pageNumber,
            reference,
            selected.Text,
            altText,
            described ? selected.Text : null,
            described ? ImageTextSelector.SourceName(selected.Source) : null);
    }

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
        /// <returns>A phrase such as <c>JBIG2Decode (Invalid JBIG2 data: ...): 1</c>, for malformed JBIG2 data.</returns>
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

    /// <summary>
    ///     How one image is identified, named, linked, and described.
    /// </summary>
    /// <param name="PageNumber">The 1-based page the image was found on.</param>
    /// <param name="Reference">The stable reference (such as <c>page 2 image 3</c>) used in notes and as provenance.</param>
    /// <param name="PreferredName">The naming hint, or <see langword="null"/> when no figure text was usable.</param>
    /// <param name="AltText">The link text, already escaped for a markdown link.</param>
    /// <param name="Description">The description recorded in the manifest, or <see langword="null"/>.</param>
    /// <param name="DescriptionSource">The source of <paramref name="Description"/>, or <see langword="null"/>.</param>
    /// <remarks>Chosen once, before the image is written, so every use of it agrees. Immutable and thread-safe.</remarks>
    private readonly record struct ImageDescription(
        int PageNumber, string Reference, string? PreferredName, string AltText, string? Description,
        string? DescriptionSource);
}

/// <summary>
///     Identifies the drawing operation that painted an image on a page.
/// </summary>
/// <param name="PageIndex">The zero-based index of the page.</param>
/// <param name="Path">
///     The indexes of the operations from the page content down to the image's drawing operation,
///     separated by commas.
/// </param>
/// <remarks>
///     PdfKit lists a page's images and reports a layout figure's image with the same content
///     location, so this key ties a figure to the extracted image it draws without comparing
///     positions. An image drawn twice is two operations and two keys. Immutable and thread-safe.
/// </remarks>
internal readonly record struct PdfImageDrawKey(int PageIndex, string Path)
{
    /// <summary>
    ///     Gets the key of an image PdfKit listed or a figure reported.
    /// </summary>
    /// <param name="pageIndex">The zero-based index of the page the image is drawn on.</param>
    /// <param name="image">The image.</param>
    /// <returns>The key, or <see langword="null"/> when PdfKit reports no drawing location for the image.</returns>
    /// <remarks>Pure.</remarks>
    internal static PdfImageDrawKey? Of(int pageIndex, PdfPageImage image) =>
        image.Location is { } location
            ? new PdfImageDrawKey(
                pageIndex,
                string.Join(",", location.GetPath().Select(index => index.ToString(CultureInfo.InvariantCulture))))
            : null;
}

/// <summary>
///     The text a figure carries about its image.
/// </summary>
/// <param name="Caption">The visible text of the figure's caption, or <see langword="null"/>.</param>
/// <param name="AlternateDescription">The alternate description a tagged figure declares, or <see langword="null"/>.</param>
/// <remarks>
///     Collected from the layout analysis and offered to the image extractor as candidate
///     descriptions; free of PdfKit types. Immutable and thread-safe.
/// </remarks>
internal sealed record PdfFigureText(string? Caption, string? AlternateDescription);

/// <summary>
///     One embedded image that was successfully written, with the path to link it by.
/// </summary>
/// <param name="PageNumber">The 1-based page the image was found on.</param>
/// <param name="RelativePath">The relative path the sink allocated, used in the markdown link.</param>
/// <param name="AltText">
///     The link text, already escaped for a markdown link: the figure's description or caption when
///     one describes the image, otherwise the stable reference identifying the image.
/// </param>
/// <param name="DrawKey">The drawing operation that painted the image, used to place its link at its figure, or <see langword="null"/>.</param>
/// <remarks>
///     Returned rather than linked in place so the text extractor decides where in the markdown flow
///     each image appears. Immutable and thread-safe.
/// </remarks>
internal sealed record PdfExtractedImage(int PageNumber, string RelativePath, string AltText, PdfImageDrawKey? DrawKey = null);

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
