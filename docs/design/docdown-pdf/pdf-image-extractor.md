## PdfImageExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfImageExtractor` writes a PDF's embedded images through the sink. Its single responsibility is to
choose truthful bytes, media type, and transform metadata for each image and to record short factual
notes when an attempted image step could not complete. An image a PNG can carry losslessly is
written as PdfKit's PNG export of its stored data; every other image is decoded by CanvasNet.Pdf.

The unit also returns exact `Found` and `Written` counts so the caller can report image inventory
from the same walk that produced the files. Every image is counted before any decision is taken
about it. An image a figure draws is described by that figure's alternate description or caption,
chosen by Core's `ImageTextSelector` exactly as the Word backend chooses a picture's text.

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
- **`StandardFilterNames`** (private static frozen set) - the standard image and transport filters of ISO 32000-2
  §7.4, the only filter names a note repeats: `ASCIIHexDecode`, `ASCII85Decode`, `LZWDecode`, `FlateDecode`,
  `RunLengthDecode`, `CCITTFaxDecode`, `JBIG2Decode`, `DCTDecode`, `JPXDecode`, `Crypt`, and `BrotliDecode`, compared
  case-sensitively. Any other filter is named `an unrecognized filter` (`UnrecognizedFilterName`).
- **`ReasonPhrases`** (private static frozen dictionary) - DocDown's plain phrase for each stable reason code of
  CanvasNet.Pdf's decoder, written here rather than taken from the decoder's reason text: `unsupported-filter` →
  `unsupported image filter`, `unsupported-color-space` → `unsupported color space`, `unsupported-bit-depth` →
  `unsupported bit depth`, `unsupported-jpeg` → `unsupported JPEG encoding`, `unsupported-jpx` →
  `unsupported JPEG 2000 feature`, `unsupported-jbig2` → `unsupported JBIG2 feature`, `unsupported-feature` →
  `unsupported image feature`, `invalid-image-data` → `malformed or truncated image data`,
  `invalid-compressed-data` → `corrupt or truncated compressed data`, `invalid-pdf-data` →
  `an object the image refers to could not be read`, `document-disposed` → `the document was closed`,
  `limit-exceeded` → `a decoding limit was reached`, and `out-of-memory` → `not enough memory to decode`. The codes
  are stable and never reused for another cause; `image-too-large` is phrased with the budget (see `ReasonOf`).
- **`PdfExtractedImage`** (`internal sealed record`) - one written image: its source page, relative
  path, link text (already escaped), and `DrawKey`, which the text extractor uses to place the link at
  the figure that drew it.
- **`PdfImageDrawKey`** (`internal readonly record struct`) - the zero-based page index and the
  comma-separated path of the drawing operation that painted an image
  (`PdfPageImage.Location.GetPath()`). PdfKit's image listing and a layout figure's image report the
  same location, so the key ties a figure to its image without comparing positions; an image drawn
  twice is two keys. `Of` returns `null` when PdfKit reports no location.
- **`PdfFigureText`** (`internal sealed record`) - a figure's visible caption text and alternate
  description, collected by `PdfTextExtractor.CollectFigureText`.
- **`ImageDescription`** (private `readonly record struct`) - the stable reference, naming hint, link
  text, and recorded description and source chosen for one image before it is written.
- **`PdfImageResult`** (`internal sealed record`) - the written images together with the `Found` and
  `Written` counts. `PdfImageResult.Empty` represents the case where image extraction was disabled
  and this unit attempted nothing.

### Key Methods

- **`static ValueTask<PdfImageResult> ExtractAsync(PdfDocument document, IReadOnlyList<PdfPage> pages,
  IReadOnlyDictionary<PdfImageDrawKey, PdfFigureText> figureText, IExtractionSink sink, ExtractionOptions
  options, CancellationToken)`** - returns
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
- **`Encode`** (private) - first checks the image's color spaces (`ColorSpaceRefusal`; see *Color-space check*) and,
  when they are refused, records the image as undecodable with the fixed reason and hands it to neither the exporter
  nor the decoder; otherwise tries `TryExportPng` and, when it yields a PNG, reports
  `image/png` and `RewrappedToPng`; otherwise calls `PdfImageDecoder.Decode` and maps its status
  (see below).
- **`TryExportPng`** (private) - when the image is within the decode budget (capped at
  `DecoderMaxPixels`), calls PdfKit's `PdfPageImage.TryExportFile`, passing the cancellation token
  to it, and accepts the result only when
  PdfKit exported it, which it does only for data it confirmed intact, as an `image/png` file; returns
  a copy of the file bytes, or `null` to send the image to the decoder. See *Lossless PNG export*.
- **`EncodingOf`** (private, pure) - names the image's effective filter as a note may name it: the last filter of its
  filter chain when that is one of the standard filters (`StandardFilterNames`), `an unrecognized filter` for any
  other name, or `unknown` when none is declared. A filter name is a PDF name the document chooses and a note is read
  by a model, so a name outside the standard set is never repeated: the image is described by its kind instead.
- **`ReferenceOf`** (private) - builds a stable reference such as `page 2 image 3` from the page
  and the discovery ordinal across the extraction. PdfKit's `ResourceName` and `ObjectId` are not
  used: an inline image has neither, and an image XObject drawn twice has the same name both times,
  so they would neither identify an image uniquely nor keep the existing references stable.
- **`DescribeImage`** (private) - looks up the image's figure text by its `PdfImageDrawKey` and offers
  the alternate description as `ImageTextSource.Description` and the caption as
  `ImageTextSource.Caption` to `ImageTextSelector.Select`. As in the Word backend's image reader, the
  selected text becomes the `ImageHint.PreferredName` (the file-name hint); a descriptive selection
  becomes the link text through `ImageLinkText.Alt`; and a selection that is not the bare fallback is
  recorded as the hint's `Description` and `DescriptionSource`. An image no figure describes keeps
  its reference as the link text, no naming hint, and no description, as before. The caption is visible text with
  hidden text already left out; the alternate description is the author's own description of the image, never painted
  on the page, and is used unfiltered, as Word uses a picture's description — an accepted risk the system design
  records.
- **`ReasonOf`** (private, pure) - states, in DocDown's own words, why the decoder could not deliver an image, from
  the decoder's stable reason code alone: for `image-too-large`, `more than the decoding budget of N pixels`, naming
  the budget DocDown set (the caller's limit squared, else `DecoderDefaultMaxPixels`, never above `DecoderMaxPixels`),
  a number of DocDown's own rather than of the document; for a code in `ReasonPhrases`, its phrase; for any other code
  that has the shape of a stable code (at most `MaxReasonCodeLength`, 40, characters of lower-case ASCII letters,
  digits, and hyphens, starting with a letter), the code itself; otherwise `no reason given`. The decoder's own
  reason text can name values the document chose (a filter, a color space, a function), so it is never quoted. The
  result is never empty, so the note always says why.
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
| `image/png` | write the PNG; report `image/png`, `RewrappedToPng` |
| refused, data damaged (see *Damaged data*) | decode (the decoder recovers or reports it) |
| `image/jpeg` | discard; decode (the decoder decides whether the stored JPEG is faithful) |
| `image/jp2`, `image/x-jp2-codestream`, `image/tiff` | discard; decode to PNG (many consumers open neither format) |
| refused (any other `export.*` code) | decode |

PdfKit refuses an image a PNG cannot carry as the page draws it — a soft mask (`export.soft-mask`), a
stencil mask or a color-key range (`export.mask`), a non-default decode array
(`export.decode-array`), a stencil image (`export.image-mask`), a color space other than gray, RGB,
indexed, or a one- or three-component ICC profile (`export.unsupported-color-space`), and data that
needs decoding such as Flate without a predictor (`export.needs-decode`) — so such an image goes to
the decoder, which applies the mask, the decode array, or the color conversion. The refusal code is
not reported, because the decoder then either delivers the image or explains why it cannot.

**Damaged data.** A damaged Flate stream carried unchanged into a PNG would make a file that viewers
show damaged (a truncated stream) or that strict PNG readers reject (a wrong or missing zlib
checksum, or a row tagged with an unknown filter type), while the decoder reports the first and
recovers the second leniently, as a PDF viewer does. PdfKit's export validates the Flate data of a
PNG export itself, inflating it once within its decoded-size limit, and refuses it with
`export.corrupt-data` when the zlib stream is truncated or otherwise invalid, its Adler-32 checksum
fails or is missing, bytes follow its end, or a row's filter type is above 4, and with
`export.length-mismatch` when a clean inflate gives a length other than
`height × (1 + ceil(width × colors × bits per component / 8))`. DocDown relies on that refusal and
does not inspect the exported data: like every other refusal, either code sends the image to the
decoder, which delivers it as `DecodedToPng` or explains why it cannot, and the code itself is not
reported.

The export is attempted only for an image within the decode budget (the caller's limit squared, else
`DecoderDefaultMaxPixels`, and never above the hard cap `DecoderMaxPixels`), so a larger image
reaches the decoder and is refused for its size exactly as it would be without the export path;
PdfKit's own export limit is larger and would admit it. The cancellation token is passed to the
export, which checks it on entry and at least once for every megabyte of Flate data it inflates while
validating, and throws `OperationCanceledException` rather than reporting a refusal, so a cancelled
export is never mistaken for an image that needs the decoder; cancellation is also observed between
images and inside the decoder. The exported
PNG is copied out of PdfKit's buffer, so the compressed data is held once beyond the document's own
copy while it is written.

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
- **Any other failure.** Any other `Unsupported`, `Invalid`, or `TooLarge` result is not written; its encoding
  (`EncodingOf`) and the decoder's reason, in DocDown's words (`ReasonOf`), go in the undecodable note. That includes
  malformed JBIG2 data and a JBIG2 pattern or halftone region
  (JBIG2 the decoder reads is decoded to PNG like any other image), an image beyond the decoder's pixel budget when no
  caller limit is set or beyond its hard cap under any limit, and every `DCTDecode` image the decoder refuses: JPEG data
  it cannot read (`unsupported-jpeg`: an arithmetic-coded, 12-bit, lossless, or hierarchical coding, which typical
  viewers cannot show either) or a JPEG the page reinterprets in a way it cannot apply (for example
  `unsupported-feature` for a tint transform it cannot evaluate). Writing the stored bytes would deliver a file that
  opens in nothing or a picture the page does not draw, so DocDown never writes them.

The decoder never throws for content, so no image condition raises an exception after the walk
starts.

### Color-space check

A PDF color space can name another one — an ICC-based space its `/Alternate`, an indexed space its base, a separation
or DeviceN space its alternate (and a DeviceN space its `/Colorants` and `/Process` spaces), a pattern space its
underlying space — and a crafted document can make that chain refer back to itself or nest without end. A walk that
follows it without a bound exhausts the stack and ends the process, beyond any exception handler. CanvasNet bounds its
own walk; DocDown checks the chain itself before the image reaches the exporter or the decoder, as cheap defense in
depth that also lets it state a fixed reason.

The check is the shared linked source `src/Shared/Pdf/PdfColorSpaceGuard.cs` (`PdfColorSpaceGuard`), compiled into
this assembly and into `DemaConsulting.DocDown.Pdf.Rendering` as an internal type. `Inspect(PdfPageImage, resolver)`
walks the image's stored `/ColorSpace` (its dictionary value, so a reference keeps its identity, else PdfKit's
`RawColorSpace`) and its soft mask's `/ColorSpace`, resolving names through `PdfPageImage.Resources`:

- a device name (`DeviceGray`, `DeviceRGB`, `DeviceCMYK`, their inline abbreviations) or `Pattern` ends the chain;
  any other name is looked up in the resources' `/ColorSpace` dictionary and counts as one step. A name is kept on
  the current path (identified by its resource context, the `/ColorSpace` dictionary it resolves through, and its
  text) while what it names is walked, so names that refer to one another in a loop are reported as `Cycle`, not as
  too deep;
- an array is a definition: if it is already on the current path (identified by its object identity when stored as
  a reference, else by instance) the result is `Cycle`; if the step count exceeds `MaxColorSpaceNesting` (8, the same
  bound PdfKit's own color-space reader uses; real documents nest at most a few levels) the result is `TooDeep`;
  otherwise the values its family refers to are walked one step deeper. The on-path checks come before the step
  limit, so a loop is always reported as a cycle;
- a definition found to end is remembered per resource context together with its height, the number of steps its
  longest chain takes counting itself, so a sub-space shared by many images is walked once. A remembered definition
  met again at step `n` is accepted only when `n + height - 1` is within the limit, otherwise the result is `TooDeep`;
  so a chain longer than the limit is refused even when a shorter tail of it was walked first (for example an image
  whose own color space is the last eight links of a fifteen-link chain and whose soft mask uses the whole chain);
- every color-space value met counts as one node visited, memo hits included; once the check has visited
  `MaxNodesVisited` (1,000,000) nodes it stops with `TooComplex` rather than walk on, so a crafted color space that
  fans out across many shared definitions (for example a DeviceN space whose 1,024 colorants each list the same 1,024
  colorants again) fails closed instead of costing unbounded work;
- an object that cannot be read ends the chain (the decoder reports damage itself); only `ObjectDisposedException`
  and cancellation propagate.

`ColorSpaceRefusal` maps `Cycle` to `CyclicColorSpaceReason` (`a color space that refers to itself`), `TooDeep`
to `DeepColorSpaceReason` (`color spaces nested more than 8 levels deep`, built from the constant), and `TooComplex`
to `ComplexColorSpaceReason` (`more color-space resources than DocDown checks safely`). The image is
recorded with that reason under its encoding, so the existing undecodable note names it, for example
`1 of 1 embedded images could not be decoded (FlateDecode (a color space that refers to itself): 1); those images
were not written; affected items: page 1 image 1.` An ordinary chain such as an indexed space over an ICC-based
space over DeviceRGB is not refused.

### Decoder pixel budget

CanvasNet.Pdf limits a decode by its pixel count, never by its width or height alone, so an image of
any shape is decoded when its pixels (and those of each of its masks) fit the budget. When the caller
set a dimension limit, DocDown sets `PdfImageDecodeOptions.MaxPixels` to that limit squared, so the
caller's own limit governs. When the caller set none, `MaxPixels` is left unset, which selects the
decoder's default budget of 67,108,864 pixels: a memory safeguard against a document that declares
an enormous image, not a limit DocDown imposes on shape. A larger image is counted and named in the
undecodable note with the reason `more than the decoding budget of 67108864 pixels`; the caller raises it by setting
a dimension limit. No budget raises the decoder beyond its hard cap of 536,870,897 pixels per image
(what one array of four-byte pixels can hold), so an image declaring more pixels than that is
reported as undecodable even when the caller's dimension limit admitted it — never as a size skip,
because the caller's limit did not exclude it. The lossless export path applies the same budget and
the same hard cap before it exports an image, so an image refused for its size is refused whether or
not its stored data could have been rewrapped. A JPEG passed through unchanged is not subject to the
budget, because no pixels are decoded.

### Notes

- Undecodable: `{n of m} embedded images could not be decoded ({encoding} ({reason}): {count}; ...);
  those images were not written; affected items: ...`, for example `DCTDecode (unsupported image feature): 1` or
  `FlateDecode (more than the decoding budget of 67108864 pixels): 1`, each affected image named by its page and
  ordinal (`page 1 image 1`)
- Size skip: `{n of m} embedded images exceeded the caller's image size or dimension limit and were
  not written; affected items: ...`

Groups are sorted and numbers are formatted with the invariant culture, so the note text is
byte-deterministic. No part of either note is text or a name the document chose: the encoding is a standard filter
name or a description of its kind, the reason is DocDown's phrase for the decoder's stable code, and the image is
identified by its page and ordinal, never by its resource name.

### Error Handling

Null arguments are rejected with `ArgumentNullException` as caller errors. An image that cannot be decoded or exceeds a
caller-supplied size limit is recorded in the accounting, reported as a note, and the walk continues. `TryExportFile`
reports a refusal rather than throwing, including its refusal of damaged data, which only sends that image to the
decoder. Cancellation is observed per page, between images, inside each `TryExportFile` call's Flate validation, by
the image listing and decoder, and propagates as `OperationCanceledException`.

### Dependencies

- **PdfKit.Core** (OTS) - `PdfImageExtractor.Extract`, and on each `PdfPageImage` its `Width`,
  `Height`, `Filters`, and `Location` (`PdfContentLocation.GetPath()`), and `TryExportFile` with the
  extraction's cancellation token and the
  `PdfExportedImage` it returns (`Data` and `MediaType`).
- **PdfTextExtractor** - supplies the figure text through `CollectFigureText`. See *PdfTextExtractor
  Design*.
- **CanvasNet.Pdf** (OTS) - `PdfImageDecoder.Decode`, `PdfImageDecodeOptions`, and
  `PdfImageDecodeResult`.
- **PdfColorSpaceGuard** (linked source, `src/Shared/Pdf/PdfColorSpaceGuard.cs`) - `Inspect(PdfPageImage, resolver)`,
  `ColorSpaceFinding`, `MaxColorSpaceNesting`, and `MaxNodesVisited`, which the color-space check uses; it reads
  PdfKit.Core's object model (`PdfPageImage.Dictionary`, `RawColorSpace`, `SoftMask`, and `Resources`,
  `PdfDocument.Resolve`, `PdfDictionary`, `PdfArray`, `PdfStream`, and `PdfReference.Id`). See *Color-space check*.
- **CanvasNet** (OTS) - the pixel and PNG codec foundation the image decoder builds on; this unit
  names no type from it.
- **System.Numerics.Tensors** (OTS, transitive) - used internally by CanvasNet's pixel processing and
  shipped through CanvasNet; this unit names no type from it.
- **FileScope** (OTS, transitive) - shipped through CanvasNet, whose opening of linked files is built on it;
  this unit names no type from it and hands CanvasNet only in-memory bytes, so it never causes a file
  access through it. See *FileScope*.
- **DemaConsulting.DocDown.Core** - `IExtractionSink`, `ImageHint`, `ImageTransform`, `ExtractionOptions`,
  `ExtractionNote`, `ImageTextSelector` (with `ImageTextCandidate`, `ImageTextSource`, and
  `ImageTextConfidence`), and `ImageLinkText`.

### Callers

`PdfDocumentExtractor`, after the layout analysis supplied the figure text and before text rendering places the links
for the images written here. See *PdfDocumentExtractor Design*.
