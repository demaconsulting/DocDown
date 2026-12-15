using System.Globalization;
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
///         images each page draws (image XObjects and inline images alike), and CanvasNet.Pdf's
///         single-image decoder (<see cref="PdfImageDecoder"/>) decides what each one can honestly
///         become: a JPEG whose stored bytes are a faithful image file on their own is passed through
///         unchanged, every other image it can decode — Flate, LZW, run-length, uncompressed samples,
///         CCITT Group 4, JPEG 2000, and a JPEG the page draws differently from its file — is decoded
///         and re-encoded as PNG, with any transparency mask the image carries as the PNG's alpha
///         channel, and an image it cannot decode is reported with the decoder's own reason instead
///         of being written.
///     </para>
///     <para>
///         <strong>Standing warning to any future maintainer: the stored bytes of a PDF image are,
///         for every filter except <c>DCTDecode</c>, compressed pixel data or a bare codestream and
///         not an image file.</strong> There is no file extension that makes them viewable, because
///         interpreting them requires the width, height, color space, and bits-per-component that
///         live in the image dictionary and not in the stream. Do not "optimize" an undecodable image
///         into a passthrough by dumping its stored bytes to a file: the result is a file that opens
///         in nothing, which is the exact failure this unit exists to prevent.
///     </para>
///     <para>
///         The single exception is a <c>DCTDecode</c> image whose JPEG data itself the decoder does
///         not support (its <c>unsupported-jpeg</c> reason: CMYK or YCCK data, RGB-component data,
///         or a JPEG coding other than baseline or progressive 8-bit Huffman). Such a JPEG file is
///         still a complete image a JPEG viewer can show, so it is written unchanged as
///         <c>.jpg</c>, labeled a passthrough — which is exactly what happened to it — and named in
///         a note that says it was passed through undecoded and why. The fallback is narrow on
///         purpose: it is not taken when the decoder refused the image for any other reason (an
///         unsupported color space, tint transform, or filter, for example), because then the page
///         draws the JPEG differently from how the file shows it; nor when the image carries a
///         transparency mask, because the JPEG file alone cannot carry the mask's effect; nor unless
///         PdfKit can reduce the stream to nothing but its JPEG layer, so the bytes on disk are
///         always the JPEG file itself. In every one of those cases the image is reported as
///         undecodable with the decoder's reason, like any other.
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
    /// <summary>The PDF filter name whose stored stream is a complete JPEG file.</summary>
    /// <remarks>Named once so the fallback decision and the note text agree.</remarks>
    private const string DctDecodeFilter = "DCTDecode";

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

    /// <summary>The decoder's reason code for JPEG data it cannot decode.</summary>
    /// <remarks>
    ///     CanvasNet.Pdf gives this code, and only this code, when the JPEG data itself is beyond it:
    ///     CMYK or YCCK data, RGB-component data, or a coding other than baseline or progressive 8-bit
    ///     Huffman. Every other unsupported result (a color space, tint transform, bit depth, or filter
    ///     it cannot handle) has its own code, and it is only this one that leaves the stored JPEG
    ///     file a faithful picture of the image, so it alone admits the JPEG fallback.
    /// </remarks>
    private const string UnsupportedJpegReasonCode = "unsupported-jpeg";

    /// <summary>The largest width or height, in pixels, the image decoder can produce.</summary>
    /// <remarks>
    ///     CanvasNet.Pdf decodes into its largest surface, 8192 by 8192 pixels, and no
    ///     <see cref="PdfImageDecodeOptions.MaxPixels"/> value raises that ceiling. An image declaring a
    ///     side beyond it is refused by the decoder whatever limit the caller set, so its refusal is a
    ///     decoding limit and never a caller size skip.
    /// </remarks>
    private const int DecoderMaxSidePx = 8192;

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
    ///     Reports any decode-failure, undecoded-passthrough, or size-skip notes before returning, so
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
    ///         With no caller limit the pixel limit is left unset, which is the decoder's largest
    ///         allowance: its 8192 by 8192 surface (see <see cref="DecoderMaxSidePx"/>). That is a
    ///         hard ceiling of the decoder, not a DocDown limit — no larger value raises it — so an
    ///         image beyond it is reported as undecodable with the decoder's reason. A passed-through
    ///         JPEG is not subject to it, because no pixels are decoded. Pure.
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
    ///     failure and must not be conflated with one — then decodes, then applies the byte limit to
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

        // An undecoded JPEG is on disk, but the reader is told it was not checked by a decoder
        if (encoded.Value.UndecodedReason is { } undecodedReason)
        {
            accounting.RecordUndecodedPassthrough(undecodedReason, reference);
        }

        return new PdfExtractedImage(pageNumber, path, reference);
    }

    /// <summary>
    ///     Decodes one image and chooses the bytes, media type, and honest transform label for it.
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
    ///         The decoder's status decides the route: <see cref="PdfImageDecodeStatus.Decoded"/>
    ///         is a PNG labeled <see cref="ImageTransform.DecodedToPng"/>, and
    ///         <see cref="PdfImageDecodeStatus.Passthrough"/> is the original JPEG labeled
    ///         <see cref="ImageTransform.Passthrough"/>. Core derives the extension from the media
    ///         type, so the bytes on disk and the name they are under always agree.
    ///     </para>
    ///     <para>
    ///         An unsupported <c>DCTDecode</c> image whose reason is <see cref="UnsupportedJpegReasonCode"/>
    ///         and which carries no transparency mask takes the JPEG fallback described on this class
    ///         (see <see cref="QualifiesForJpegFallback"/>). Every other unsuccessful status — including
    ///         an <see cref="PdfImageDecodeStatus.Unsupported"/> <c>DCTDecode</c> image refused for
    ///         any other reason — yields <see langword="null"/> and a recorded failure carrying the
    ///         decoder's reason, except a too-large result under a caller-set dimension
    ///         limit for an image whose declared size is within the decoder's ceiling, which is that
    ///         limit at work and is recorded as a size skip. An image declaring a side beyond the
    ///         decoder's ceiling (<see cref="DecoderMaxSidePx"/>) was admitted by the caller's limit
    ///         and refused by the decoder, so it is recorded as a failure. Side effect: mutates
    ///         <paramref name="accounting"/> when the image is not delivered.
    ///     </para>
    /// </remarks>
    private static EncodedImage? Encode(
        PdfDocument document, PdfPageImage image, PdfImageDecodeOptions decodeOptions, ExtractionOptions options,
        string reference, ImageAccounting accounting, CancellationToken cancellationToken)
    {
        var result = PdfImageDecoder.Decode(document, image, decodeOptions, cancellationToken);
        var width = result.Width > 0 ? result.Width : image.Width;
        var height = result.Height > 0 ? result.Height : image.Height;

        switch (result.Status)
        {
            case PdfImageDecodeStatus.Decoded when result.Data is { Length: > 0 } png:
                return new EncodedImage(png, "image/png", ImageTransform.DecodedToPng, width, height, null);

            case PdfImageDecodeStatus.Passthrough when result.Data is { Length: > 0 } jpeg:
                return new EncodedImage(
                    jpeg, result.MediaType ?? "image/jpeg", ImageTransform.Passthrough, width, height, null);

            case PdfImageDecodeStatus.TooLarge
                when options.MaxImageDimensionPx is not null
                     && image.Width <= DecoderMaxSidePx
                     && image.Height <= DecoderMaxSidePx
                     && string.Equals(result.ReasonCode, ImageTooLargeReasonCode, StringComparison.Ordinal):
                accounting.RecordSizeSkip(reference);
                return null;
        }

        var encoding = EncodingOf(image);
        var reason = ReasonOf(result);

        // JPEG data the decoder cannot decode is still a complete JPEG file: write it unchanged
        if (QualifiesForJpegFallback(result, encoding, image) && TryReadJpegFile(image) is { } original)
        {
            return new EncodedImage(original, "image/jpeg", ImageTransform.Passthrough, width, height, reason);
        }

        accounting.RecordUndecodable(encoding, reason, reference);
        return null;
    }

    /// <summary>
    ///     Decides whether an undelivered image may be written as its stored JPEG file.
    /// </summary>
    /// <param name="result">The decoder's unsuccessful result for the image.</param>
    /// <param name="encoding">The image's effective filter name (see <see cref="EncodingOf"/>).</param>
    /// <param name="image">The image the result belongs to.</param>
    /// <returns>
    ///     <see langword="true"/> when the stored JPEG file would be a faithful picture of the image;
    ///     <see langword="false"/> when writing it would show something the page does not draw.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         Writing the stored file is honest only when the decoder's sole objection is the JPEG
    ///         data itself (<see cref="UnsupportedJpegReasonCode"/>): any other unsupported reason —
    ///         an unsupported color space, tint transform, or filter — means the page reinterprets
    ///         the JPEG when drawing it, so the file on its own would misrepresent the image. A
    ///         <c>/SMask</c> or <c>/Mask</c> likewise changes what the page draws (the decoder would
    ///         have applied it as transparency), and a JPEG file cannot carry it, so a masked image
    ///         never qualifies either.
    ///     </para>
    ///     <para>
    ///         This is the only decision the fallback takes on the decoder's result; whether the
    ///         stream can actually be reduced to the JPEG file is checked separately by
    ///         <see cref="TryReadJpegFile"/>. Pure.
    ///     </para>
    /// </remarks>
    private static bool QualifiesForJpegFallback(PdfImageDecodeResult result, string encoding, PdfPageImage image) =>
        result.Status == PdfImageDecodeStatus.Unsupported
        && string.Equals(result.ReasonCode, UnsupportedJpegReasonCode, StringComparison.Ordinal)
        && string.Equals(encoding, DctDecodeFilter, StringComparison.Ordinal)
        && image.SoftMask is null
        && image.Mask is null;

    /// <summary>
    ///     Reads the complete JPEG file stored in a <c>DCTDecode</c> image.
    /// </summary>
    /// <param name="image">The image whose stream ends in <c>DCTDecode</c>.</param>
    /// <returns>The JPEG file bytes, or <see langword="null"/> when the stream does not reduce to exactly a JPEG file.</returns>
    /// <remarks>
    ///     Undoes every transport filter in front of the JPEG layer (for example a Flate layer around
    ///     it) and accepts the result only when the JPEG layer is all that remains, which is what
    ///     guarantees the bytes written are the JPEG file itself. A stream PdfKit cannot read is
    ///     treated as undeliverable rather than allowed to abort the extraction. Pure apart from
    ///     reading the image.
    /// </remarks>
    private static byte[]? TryReadJpegFile(PdfPageImage image)
    {
        try
        {
            var decoded = image.Decode();
            return decoded.RemainingFilters.Count == 1
                   && string.Equals(decoded.RemainingFilters[0].Value, DctDecodeFilter, StringComparison.Ordinal)
                   && decoded.Data.Length > 0
                ? decoded.Data.ToArray()
                : null;
        }
        catch (PdfException)
        {
            return null;
        }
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
    ///     Never empty, so the note always says why. A trailing full stop is dropped because the reason
    ///     is quoted inside a sentence of the note, before a count. Pure.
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
    ///     Reports the decode-failure, undecoded-passthrough, and size-skip notes.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="accounting">The completed accounting for the run.</param>
    /// <remarks>
    ///     Each condition gets its own note so a reader can tell a decode failure from a size skip
    ///     and both from a JPEG written without being decoded; collapsing them into one would blur
    ///     the difference between "could not decode", "written but not checked", and "did not write
    ///     because of the chosen limits". Side effect: records notes on the sink.
    /// </remarks>
    private static void ReportAccountingNotes(IExtractionSink sink, ImageAccounting accounting)
    {
        if (accounting.UndecodableCount > 0)
        {
            ReportUndecodableNote(sink, accounting);
        }

        if (accounting.UndecodedPassthroughCount > 0)
        {
            ReportUndecodedPassthroughNote(sink, accounting);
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
    ///     Reports a note for JPEG images written as their original bytes without being decoded.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="accounting">The completed accounting supplying the counts and reasons.</param>
    /// <remarks>
    ///     The images are on disk, so this is not a loss; but they were never checked by a decoder,
    ///     and a consumer deserves to know that a JPEG reached it unchanged and unverified, with the
    ///     decoder's reason for not decoding it. Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportUndecodedPassthroughNote(IExtractionSink sink, ImageAccounting accounting)
    {
        var reasons = accounting.DescribeUndecodedPassthroughs();
        var counted = Counted(accounting.UndecodedPassthroughCount, accounting.Found);
        var affectedItems = DescribeAffectedItems(
            accounting.UndecodedPassthroughItems, accounting.UndecodedPassthroughCount);

        sink.ReportNote(new ExtractionNote(
            $"{counted} embedded JPEG images were written as their original, undecoded JPEG bytes because "
            + $"the decoder does not support them ({reasons}){affectedItems}."));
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
    ///     The running tally of what an image extraction found, skipped, passed through undecoded, and
    ///     could not decode.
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

        /// <summary>Counts of JPEG images written undecoded, by decoder reason, sorted for deterministic text.</summary>
        private readonly SortedDictionary<string, int> _undecodedPassthroughByReason = [with(StringComparer.Ordinal)];

        /// <summary>The references of undecodable images, in document order and bounded in length.</summary>
        private readonly List<string> _undecodableItems = [];

        /// <summary>The references of JPEG images written undecoded, in document order and bounded in length.</summary>
        private readonly List<string> _undecodedPassthroughItems = [];

        /// <summary>The references of images skipped for size, in document order and bounded in length.</summary>
        private readonly List<string> _sizeSkippedItems = [];

        /// <summary>Gets or sets the number of images found, counting every image on every selected page.</summary>
        /// <remarks>The ledger denominator; incremented before any decision is taken about an image.</remarks>
        public int Found { get; set; }

        /// <summary>Gets the number of images that could not be decoded and were not written.</summary>
        /// <remarks>
        ///     Counts losses only. A JPEG written as its original bytes is not counted here, because it
        ///     is on disk and this number is what the "not written" note reports.
        /// </remarks>
        public int UndecodableCount { get; private set; }

        /// <summary>Gets the number of JPEG images written as their original bytes without being decoded.</summary>
        public int UndecodedPassthroughCount { get; private set; }

        /// <summary>Gets the number of images skipped because of a caller size limit.</summary>
        public int SizeSkippedCount { get; private set; }

        /// <summary>Gets the bounded, ordered references of the undecodable images.</summary>
        public IReadOnlyList<string> UndecodableItems => _undecodableItems;

        /// <summary>Gets the bounded, ordered references of the JPEG images written undecoded.</summary>
        public IReadOnlyList<string> UndecodedPassthroughItems => _undecodedPassthroughItems;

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
        ///     Records a JPEG image written as its original bytes because the decoder does not support it.
        /// </summary>
        /// <param name="reason">The decoder's plain-language reason.</param>
        /// <param name="reference">The image's stable reference.</param>
        /// <remarks>Tracked apart from losses, because the image was written.</remarks>
        public void RecordUndecodedPassthrough(string reason, string reference)
        {
            UndecodedPassthroughCount++;
            _undecodedPassthroughByReason[reason] = _undecodedPassthroughByReason.GetValueOrDefault(reason) + 1;
            Append(_undecodedPassthroughItems, reference);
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
        ///     Renders the reasons JPEG images were written undecoded, with their counts, as deterministic text.
        /// </summary>
        /// <returns>A phrase such as <c>CMYK and YCCK JPEG data is not supported: 1</c>.</returns>
        /// <remarks>Sorted for the same reason as <see cref="DescribeUndecodable"/>. Pure.</remarks>
        public string DescribeUndecodedPassthroughs() => Describe(_undecodedPassthroughByReason);

        /// <summary>
        ///     Renders a tally as deterministic text.
        /// </summary>
        /// <param name="tally">The counts to render, already sorted by key.</param>
        /// <returns>A phrase such as <c>a: 1; b: 2</c>.</returns>
        /// <remarks>Shared so every note names its groups in one recognizable shape. Pure.</remarks>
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
    /// <param name="UndecodedReason">
    ///     The decoder's reason when the bytes are a JPEG written without being decoded; otherwise
    ///     <see langword="null"/>.
    /// </param>
    /// <remarks>
    ///     The bytes, media type, and transform travel together because they must agree: a mismatch
    ///     between them is precisely the dishonesty this unit exists to avoid. Immutable and
    ///     thread-safe.
    /// </remarks>
    private readonly record struct EncodedImage(
        byte[] Bytes, string MediaType, ImageTransform Transform, int Width, int Height, string? UndecodedReason);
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
