## PdfImageExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfImageExtractor` writes a PDF's embedded images through the sink. Its single responsibility is to
choose truthful bytes, media type, and transform metadata for each image and to record short factual
notes when an attempted image step could not complete.

The unit also returns exact `Found` and `Written` counts so the caller can report image inventory
from the same walk that produced the files. Every image is counted before any decision is taken
about it.

### Data Model

`PdfImageExtractor` is an `internal static class`. It holds no mutable shared state; all accounting
lives for the duration of one call.

- **`EncodedImage`** (private `readonly record struct`) - the bytes, media type, transform, pixel
  width and height chosen for one image, and, for a JPEG written without being decoded, the
  decoder's reason.
- **`ImageAccounting`** (private `sealed class`) - running counts and bounded ordered item lists for
  undecodable images (grouped by encoding and decoder reason), for JPEG images written undecoded
  (grouped by decoder reason), and for size-limited skips.
- **`PdfExtractedImage`** (`internal sealed record`) - one written image: its source page, relative
  path, and stable reference.
- **`PdfImageResult`** (`internal sealed record`) - the written images together with the `Found` and
  `Written` counts. `PdfImageResult.Empty` represents the case where image extraction was disabled
  and this unit attempted nothing.

### Key Methods

- **`static ValueTask<PdfImageResult> ExtractAsync(PdfDocument document, IReadOnlyList<PdfPage> pages,
  IExtractionSink sink, ExtractionOptions options, CancellationToken)`** - returns
  `PdfImageResult.Empty` immediately when embedded-image extraction is disabled because Core records
  that deliberate suppression. Otherwise, it lists the images each selected page draws (image
  XObjects and inline images, in content order) through PdfKit's `PdfImageExtractor`, counts every
  image found, writes each deliverable image through the sink, emits plain notes for incomplete
  attempts, and returns the written-image list with exact counts. Preconditions: all arguments
  non-null.
- **`DecodeOptionsFor`** (private) - the decoder options: JPEG passthrough allowed, masks not
  applied (an image is delivered as its own pixels, so a masked JPEG is still passed through
  unchanged), and, when the caller set a dimension limit, a pixel limit of that dimension squared.
  With no caller limit the pixel limit is left unset, which is the decoder's largest allowance (see
  *Decoder size ceiling*).
- **`WriteImageAsync`** (private) - applies the dimension limit to the image's declared size,
  decodes, applies the byte limit to the chosen payload, and writes the image through the sink. An
  image the sink declines to store (it returns an empty path) is dropped silently: it is not linked
  and is not counted as written, and no note is recorded for it.
- **`Encode`** (private) - calls `PdfImageDecoder.Decode` and maps its status (see below).
- **`TryReadJpegFile`** (private) - for the JPEG fallback, undoes any transport filter in front of the
  JPEG layer and accepts the result only when `DCTDecode` is the single filter that remains, so the
  bytes written are the JPEG file itself.
- **`EncodingOf`** (private) - the last filter of the image's filter chain, or `unknown`.
- **`DescribeImage`** (private) - builds a stable reference such as `page 2 image 3` from the page
  and the discovery ordinal across the extraction. PdfKit's `ResourceName` and `ObjectId` are not
  used: an inline image has neither, and an image XObject drawn twice has the same name both times,
  so they would neither identify an image uniquely nor keep the existing references stable.
- **`ReportAccountingNotes`** and helpers (private) - emit one-sentence notes for undecodable images,
  for JPEG images written undecoded, and for size-limit skips, each naming the "n of m" count and a
  bounded list of affected images.

### Decode-status handling

| Decoder result | Handling |
| -------------- | -------- |
| `Decoded` | write the PNG; report `image/png`, `DecodedToPng` |
| `Passthrough` | write the original JPEG; report `image/jpeg`, `Passthrough` |
| `Unsupported`, `DCTDecode` image, JPEG file readable | write the stored JPEG unchanged as `Passthrough`; note it |
| `TooLarge` under a caller limit, declared size within the ceiling | record a size skip |
| any other failure | not written; note the encoding and the reason |

- **Decoded.** JPEG 2000, Flate, LZW, run-length, CCITT Group 4, and uncompressed images take this
  route, and so does a JPEG the decoder does not judge faithful on its own: one whose `/Decode` array
  inverts it, whose color space is Indexed, Lab, a calibrated space, Separation, or DeviceN, whose
  frame size differs from the declared size, or whose `/ColorTransform` overrides the file's own.
  Copying such a JPEG out would show an image the page does not draw.
- **Passthrough.** A JPEG the decoder judges faithful: its stored file, alone, is the image the page
  draws.
- **Unsupported `DCTDecode` image.** Taken for every `Unsupported` result on an image whose last
  filter is `DCTDecode`, whatever the decoder's reason: CMYK, YCCK, or RGB-component JPEG data, an
  arithmetic-coded, 12-bit, or lossless JPEG (`unsupported-jpeg`), an unsupported color space or
  feature, or a transport filter in front of the JPEG layer it does not implement. When
  `TryReadJpegFile` can reduce the stream to exactly the JPEG file, those bytes are written
  unchanged, reported `image/jpeg` and `Passthrough`, and a note says the JPEG was written undecoded,
  with the decoder's reason; the bytes are still a JPEG file whatever the reason, so writing them is
  never a mislabeling. When the stream cannot be reduced (for example a transport filter PdfKit
  cannot undo), the image is handled as any other failure.
- **Too large under a caller limit.** A `TooLarge` result with reason code `image-too-large`, when the
  caller set a dimension limit and the image's declared width and height are within the decoder's
  8192-pixel ceiling, is that limit at work and is recorded as a size skip.
- **Any other failure.** Any other `Unsupported`, `Invalid`, or `TooLarge` result (for example JBIG2,
  CCITT Group 3, or an image beyond the decoder's ceiling) is not written; its encoding and the
  decoder's reason go in the undecodable note.

The decoder never throws for content, so no image condition raises an exception after the walk
starts.

### Decoder size ceiling

CanvasNet.Pdf decodes an image into its largest surface, 8192 by 8192 pixels. That is a hard ceiling
of the decoder: `PdfImageDecodeOptions.MaxPixels` can lower the limit but no value raises it, and
leaving it unset already selects the ceiling. DocDown therefore leaves `MaxPixels` unset when the
caller set no dimension limit, so it asks for the most the decoder can give. An image declaring a
width or height beyond 8192 pixels is still refused. It is counted, and the undecodable note names
it with the decoder's reason. It is never reported as a size skip, because no caller limit excluded
it. A JPEG passed through unchanged is not subject to the ceiling, because no pixels are decoded.

This is a known gap against the parser used before PdfKit, which re-encoded such images with no size
ceiling. The ceiling belongs to CanvasNet.Pdf and cannot be lifted from DocDown; lifting it is an
upstream change. A very large image that is not a faithful JPEG is now reported rather than
delivered.

### Notes

- Undecodable: `{n of m} embedded images could not be decoded ({encoding} ({reason}): {count}; ...);
  those images were not written; affected items: ...`
- Undecoded JPEG: `{n of m} embedded JPEG images were written as their original, undecoded JPEG bytes
  because the decoder does not support them ({reason}: {count}); affected items: ...`
- Size skip: `{n of m} embedded images exceeded the caller's image size or dimension limit and were
  not written; affected items: ...`

Groups are sorted and numbers are formatted with the invariant culture, so the note text is
byte-deterministic.

### Error Handling

Null arguments are rejected with `ArgumentNullException` as caller errors. An image that cannot be
decoded or exceeds a caller-supplied size limit is recorded in the accounting, reported as a note,
and the walk continues; a `PdfException` while reading a JPEG's stored bytes for the fallback makes
that image undeliverable rather than aborting the walk. Cancellation is observed per page and by the
image listing and decoder, and propagates.

### Dependencies

- **PdfKit.Core** (OTS) - `PdfImageExtractor.Extract`, and on each `PdfPageImage` its `Width`,
  `Height`, `Filters`, and `Decode()`.
- **CanvasNet.Pdf** (OTS) - `PdfImageDecoder.Decode`, `PdfImageDecodeOptions`, and
  `PdfImageDecodeResult`.
- **CanvasNet** (OTS) - the pixel and PNG codec foundation the image decoder builds on; this unit
  names no type from it.
- **System.Numerics.Tensors** (OTS, transitive) - used internally by CanvasNet's pixel processing and
  shipped through CanvasNet; this unit names no type from it.
- **DemaConsulting.DocDown.Core** - `IExtractionSink`, `ImageHint`, `ImageTransform`, `ExtractionOptions`,
  and `ExtractionNote`.

### Callers

`PdfDocumentExtractor`, before text rendering places the links for the images written here. See
*PdfDocumentExtractor Design*.
