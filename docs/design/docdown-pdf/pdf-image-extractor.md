## PdfImageExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfImageExtractor` writes a PDF's embedded images through the sink. Its single responsibility is to
choose truthful bytes, media type, and transform metadata for each image and to record short factual
notes when an attempted image step could not complete. An image a PNG can carry losslessly is
written as PdfKit's PNG export of its stored data; every other image is decoded by CanvasNet.Pdf.

The unit also returns exact `Found` and `Written` counts so the caller can report image inventory
from the same walk that produced the files. Every image is counted before any decision is taken
about it.

### Data Model

`PdfImageExtractor` is an `internal static class`. It holds no mutable shared state; all accounting
lives for the duration of one call.

- **`EncodedImage`** (private `readonly record struct`) - the bytes, media type, transform, and pixel
  width and height chosen for one image; the three descriptive fields always agree with the bytes.
- **`ImageAccounting`** (private `sealed class`) - running counts and bounded ordered item lists for
  undecodable images (grouped by encoding and decoder reason) and for size-limited skips.
- **`DecoderMaxPixels`** (private constant, 536,870,897) - CanvasNet.Pdf's hard per-image pixel cap,
  which no decode budget raises and to which the lossless export path is also held; see *Decoder
  pixel budget*.
- **`DecoderDefaultMaxPixels`** (private constant, 67,108,864) - CanvasNet.Pdf's default pixel budget
  when no limit is set, which the lossless export path also applies before it exports an image; see
  *Lossless PNG export*.
- **PNG layout constants** (private) - the signature and `IHDR` lengths, the `IHDR`, `IDAT`, and
  `IEND` chunk types, the largest row filter type (4, Paeth), and the Adler-32 modulus (65,521) the
  integrity check reads an exported PNG with.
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
- **`DecodeOptionsFor`** (private) - the decoder options: JPEG passthrough allowed, masks applied (a
  soft mask, an explicit or color-key mask, or JPEG 2000 opacity becomes the PNG's alpha channel, so
  a masked JPEG is decoded to PNG rather than passed through), and, when the caller set a dimension
  limit, a pixel limit of that dimension squared. With no caller limit the pixel limit is left unset,
  which selects the decoder's default pixel budget (see *Decoder pixel budget*).
- **`WriteImageAsync`** (private) - applies the dimension limit to the image's declared size,
  exports or decodes, applies the byte limit to the chosen payload, and writes the image through the
  sink. An
  image the sink declines to store (it returns an empty path) is dropped silently: it is not linked
  and is not counted as written, and no note is recorded for it.
- **`Encode`** (private) - tries `TryExportPng` first and, when it yields a PNG, reports
  `image/png` and `RewrappedToPng`; otherwise calls `PdfImageDecoder.Decode` and maps its status
  (see below).
- **`TryExportPng`** (private) - calls PdfKit's `PdfPageImage.TryExportFile` and accepts the result
  only when it is an `image/png` file, the image is within the decode budget (capped at
  `DecoderMaxPixels`), and `CarriesWholeImage` confirms the exported file; returns a copy of the file
  bytes, or `null` to send the image to the decoder. See *Lossless PNG export*.
- **`CarriesWholeImage`** (private) - reads the exported PNG's `IHDR` and requires the declared width
  and height, a defined color type, and no interlacing; joins the `IDAT` data (`ImageDataOf`) and
  checks it with `InflatesToWholeRows` against `height × (1 + ceil(width × channels × bit depth / 8))`
  bytes, the channels following from the color type (one for a palette image).
- **`InflatesToWholeRows`** (private) - streams the zlib data through `ZLibStream` and a fixed
  4,096-byte buffer, requiring exactly the expected number of bytes, a row filter type of 0 to 4 at
  the start of every row, and a stream that ends with the Adler-32 checksum of those bytes. An
  `InvalidDataException` (damaged deflate data or a checksum mismatch) counts as a failed check.
- **`EncodingOf`** (private) - the last filter of the image's filter chain, or `unknown`.
- **`DescribeImage`** (private) - builds a stable reference such as `page 2 image 3` from the page
  and the discovery ordinal across the extraction. PdfKit's `ResourceName` and `ObjectId` are not
  used: an inline image has neither, and an image XObject drawn twice has the same name both times,
  so they would neither identify an image uniquely nor keep the existing references stable.
- **`ReasonOf`** (private) - the decoder's reason text without its trailing period (CanvasNet.Pdf
  always ends a reason with one, and the note quotes the reason mid-sentence), else its reason code,
  else a generic phrase, so the note always says why.
- **`ReportAccountingNotes`** and helpers (private) - emit one-sentence notes for undecodable images
  and for size-limit skips, each naming the "n of m" count and a bounded list of affected images.

### Lossless PNG export

An image whose stored data is Flate-compressed samples with a PNG predictor holds exactly what a PNG
file's image data is. PdfKit's `TryExportFile` writes the PNG container around that data — `IHDR`,
a `PLTE` for an indexed image, an `iCCP` for an ICC-based one, a `tRNS` for an exact color key —
without decoding a pixel, and the data itself becomes the PNG's `IDAT` byte for byte. DocDown writes
that file as `image/png` and labels it `RewrappedToPng`: the image data is the document's own, so it
is not `DecodedToPng`, but the file as a whole is new, so it is not `Passthrough`. The export comes
before the decoder because it is lossless and cheaper; Core names the file from its media type, so
naming stays deterministic and identical exports deduplicate like any other image.

| Export result | Handling |
| ------------- | -------- |
| `image/png`, data whole | write the PNG; report `image/png`, `RewrappedToPng` |
| `image/png`, data damaged (see *Integrity check*) | discard; decode (the decoder recovers or reports it) |
| `image/jpeg` | discard; decode (the decoder decides whether the stored JPEG is faithful) |
| `image/jp2`, `image/x-jp2-codestream`, `image/tiff` | discard; decode to PNG (many consumers open neither format) |
| refused (any `export.*` code) | decode |

PdfKit refuses an image a PNG cannot carry as the page draws it — a soft mask (`export.soft-mask`), a
stencil mask or a color-key range (`export.mask`), a non-default decode array
(`export.decode-array`), a stencil image (`export.image-mask`), a color space other than gray, RGB,
indexed, or a one- or three-component ICC profile (`export.unsupported-color-space`), and data that
needs decoding such as Flate without a predictor (`export.needs-decode`) — so such an image goes to
the decoder, which applies the mask, the decode array, or the color conversion. The refusal code is
not reported, because the decoder then either delivers the image or explains why it cannot.

**Integrity check.** PdfKit does not inflate the data it exports, so a damaged Flate stream is
exported as a PNG anyway: a truncated stream becomes a PNG that viewers show damaged, and a stream
whose zlib checksum is wrong becomes one that strict PNG readers reject, while the decoder reports
the first and recovers the second leniently, as a PDF viewer does. DocDown therefore checks the
exported file itself, the bytes a PNG reader will see, and accepts it only when its image data is a
complete zlib stream of exactly the rows its `IHDR` declares:

- the data inflates through `ZLibStream`, which fails with `InvalidDataException` on damaged
  deflate data or a checksum that does not match;
- it inflates to exactly `height × (1 + ceil(width × channels × bit depth / 8))` bytes, neither
  fewer nor more;
- every row starts with a filter type of 0 to 4 (a PDF predictor row with another tag would make a
  PNG no reader accepts); and
- the stream's last four bytes are the Adler-32 checksum DocDown computes over the inflated bytes.
  `ZLibStream` checks a checksum only when one is present and ignores bytes after it, so this
  comparison is what rejects a stream that lost its checksum or carries padding after it.

Any failed condition sends the image to the decoder, which delivers it as `DecodedToPng` or explains
why it cannot. The check streams the inflated rows through a fixed buffer, so its memory does not
grow with the decoded image size; it does grow with the compressed size, because the exported PNG is
copied out of PdfKit's buffer and its `IDAT` data is joined into one more array before it is
inflated, so the compressed data is held about twice beyond the document's own copy. The export is
attempted only for an image within the decode budget (the caller's limit squared, else
`DecoderDefaultMaxPixels`, and never above the hard cap `DecoderMaxPixels`), so a larger image
reaches the decoder and is refused for its size exactly as it would be without the export path. This
is an upstream enhancement candidate rather than a PdfKit defect (PdfKit documents the behavior), and
is requested as PdfKit issue #51: an opt-in validation of the compressed data in `TryExportFile`,
covering both truncation and checksum damage, would let DocDown drop the check.

### Decode-status handling

| Decoder result | Handling |
| -------------- | -------- |
| `Decoded` | write the PNG; report `image/png`, `DecodedToPng` |
| `Passthrough` | write the original JPEG; report `image/jpeg`, `Passthrough` |
| `TooLarge` under a caller limit, declared pixel count within the hard cap | record a size skip |
| any other failure | not written; note the encoding and the reason |

- **Decoded.** JPEG 2000, Flate, LZW, run-length, CCITT Group 3 and Group 4, and uncompressed images
  take this route, and so does a JPEG the decoder does not judge faithful on its own: one holding
  CMYK, YCCK, or RGB-component data, one whose `/Decode` array inverts it, whose color space is
  Indexed, Lab, a calibrated space, Separation, or DeviceN, whose frame size differs from the
  declared size, whose `/ColorTransform` overrides the file's own, or that carries a soft mask, an
  explicit mask, or a color-key mask. Copying such a JPEG out would show an image the page does not
  draw, or one a typical viewer does not show as the page does. Any mask the image carries becomes
  the PNG's alpha channel.
- **Passthrough.** A JPEG the decoder judges faithful: its stored file, alone, is the image the page
  draws.
- **Too large under a caller limit.** A `TooLarge` result with reason code `image-too-large`, when the
  caller set a dimension limit and the image's declared pixel count (width times height) is within
  the decoder's hard cap, is that limit at work and is recorded as a size skip.
- **Any other failure.** Any other `Unsupported`, `Invalid`, or `TooLarge` result is not written; its
  encoding and the decoder's reason go in the undecodable note. That includes JBIG2, an image beyond
  the decoder's pixel budget when no caller limit is set or beyond its hard cap under any limit, and
  every `DCTDecode` image the decoder refuses: JPEG data it cannot read (`unsupported-jpeg`: an
  arithmetic-coded, 12-bit, lossless, or hierarchical coding, which typical viewers cannot show
  either) or a JPEG the page reinterprets in a way it cannot apply (for example
  `unsupported-feature` for a tint transform it cannot evaluate). Writing the stored bytes would
  deliver a file that opens in nothing or a picture the page does not draw, so DocDown never writes
  them.

The decoder never throws for content, so no image condition raises an exception after the walk
starts.

### Decoder pixel budget

CanvasNet.Pdf limits a decode by its pixel count, never by its width or height alone, so an image of
any shape is decoded when its pixels (and those of each of its masks) fit the budget. When the caller
set a dimension limit, DocDown sets `PdfImageDecodeOptions.MaxPixels` to that limit squared, so the
caller's own limit governs. When the caller set none, `MaxPixels` is left unset, which selects the
decoder's default budget of 67,108,864 pixels: a memory safeguard against a document that declares
an enormous image, not a limit DocDown imposes on shape. A larger image is counted and named in the
undecodable note with the decoder's reason, which states the budget; the caller raises it by setting
a dimension limit. No budget raises the decoder beyond its hard cap of 536,870,897 pixels per image
(what one array of four-byte pixels can hold), so an image declaring more pixels than that is
reported as undecodable even when the caller's dimension limit admitted it — never as a size skip,
because the caller's limit did not exclude it. The lossless export path applies the same budget and
the same hard cap before it exports an image, so an image refused for its size is refused whether or
not its stored data could have been rewrapped. A JPEG passed through unchanged is not subject to the
budget, because no pixels are decoded.

### Notes

- Undecodable: `{n of m} embedded images could not be decoded ({encoding} ({reason}): {count}; ...);
  those images were not written; affected items: ...`
- Size skip: `{n of m} embedded images exceeded the caller's image size or dimension limit and were
  not written; affected items: ...`

Groups are sorted and numbers are formatted with the invariant culture, so the note text is
byte-deterministic.

### Error Handling

Null arguments are rejected with `ArgumentNullException` as caller errors. An image that cannot be decoded or exceeds a
caller-supplied size limit is recorded in the accounting, reported as a note, and the walk continues. `TryExportFile`
reports a refusal rather than throwing, and an `InvalidDataException` from the integrity check's inflate only sends that
image to the decoder. Cancellation is observed per page, by the image listing and decoder, and between the integrity
check's reads, and propagates.

### Dependencies

- **PdfKit.Core** (OTS) - `PdfImageExtractor.Extract`, and on each `PdfPageImage` its `Width`,
  `Height`, and `Filters`, and `TryExportFile` with the `PdfExportedImage` it returns (`Data` and
  `MediaType`).
- **.NET base class library** - `ZLibStream` and `BinaryPrimitives` for the integrity check of an
  exported PNG.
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
