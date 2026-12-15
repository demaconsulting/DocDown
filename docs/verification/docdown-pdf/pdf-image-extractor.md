## PdfImageExtractor Verification Design

This document describes the unit-level verification strategy for `PdfImageExtractor`, which writes a
PDF's embedded images and records factual notes when an attempted image step cannot complete.

### Verification Approach

`PdfImageExtractor` is verified through unit tests in `PdfImageExtractorTests.cs` in
`DemaConsulting.DocDown.Pdf.Tests`, with method names beginning with `PdfImageExtractor_`.

The unit is driven directly against pages opened from generated fixtures, writing through the shared
`RecordingSink`. The sink retains the exact bytes and `ImageHint` values that reached it, which is
what makes this the right level to verify truthful media types, transform provenance, source-page
references, and note content.

The parser is not mocked. The behavior under test depends on real image dictionaries and real image
payloads, so the tests exercise the actual parser output the production code consumes.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: pages from PDFs generated at test time, including fixtures carrying a lossless JPEG 2000
  codestream with known pixels, a CMYK JPEG (stored plainly, inside a Flate layer, behind an unknown
  transport filter, and with a soft mask), a JPEG with an inverting `/Decode` array, a JPEG with a
  soft mask of known opacity, a JPEG drawn through a tint transform the decoder does not support, a
  JPEG 2000 image that understates its size, an inline image, a JBIG2 image, and a one-row image wider
  than the decoder's 8192-pixel ceiling
- **Assertions on PNG output**: by media type, transform, dimensions, and decoded pixels — never by
  PNG bytes, which may differ between .NET runtimes
- **Filesystem**: none; all writes go to the recording sink
- **Mocking**: the sink is a test double; the parser (PdfKit) and the image decoder (CanvasNet.Pdf) are
  real
- **Isolation**: each test opens its own document and constructs its own sink

### Acceptance Criteria

Per IEC 62304 Section 5.5.2, a `PdfImageExtractor` unit test run passes when a stored JPEG that is
faithful to the drawn image is handed to the sink unchanged and labeled as a passthrough; when a JPEG
the page modifies when drawing it is decoded to PNG instead, with a soft mask carried as the PNG's
alpha channel; when a compressed-sample image, and an
inline image, is handed over as PNG and labeled as decoded to PNG; when a JPEG 2000 codestream is
decoded to a PNG with the codestream's size and pixels and no note; when a JPEG whose JPEG data the
decoder does not support is written as the exact JPEG file its stream holds (with any transport layer
undone), labeled as a passthrough, with a note saying it was not decoded and why, and is reported as
undecodable when no JPEG file can be read out of its stream, when it carries a soft mask, or when the
decoder refuses it for a reason other than its JPEG data; when
each written image records truthful provenance fields; when an undecodable encoding produces a plain
note naming the encoding, the decoder's reason, and the count; when size-based skips
produce their own note, including a decoder refusal caused by the caller's limit for an image larger
than it declares; when an image beyond the decoder's size ceiling is reported as undecodable
rather than as a size skip; when disabled image extraction attempts nothing; and
when an image-free document returns zero counts without a note. Any mismatched media type,
misreported transform, silent image loss, or conflation of note categories is a failure.

### Test Scenarios

#### A stored JPEG is passed through unchanged and labeled so

**Test**: `PdfImageExtractor_AddImage_DctImage_SetsPassthroughTransformHint`

Proves the bytes handed to the sink are the exact embedded JPEG, typed as JPEG, and labeled as a
passthrough. Evidence for `DocDownPdf-PdfImageExtractor-JpegPassthrough` and
`DocDownPdf-PdfImageExtractor-RecordsTransformProvenance`.

#### A compressed-sample image is re-encoded and labeled so

**Test**: `PdfImageExtractor_AddImage_FlateImage_SetsDecodedToPngTransformHint`

Proves a sample-backed image is written as a decodable 8-by-8 PNG and labeled as a
decode-and-re-encode. Evidence for
`DocDownPdf-PdfImageExtractor-DecodesToPng` and
`DocDownPdf-PdfImageExtractor-RecordsTransformProvenance`.

#### Provenance fields are populated

**Test**: `PdfImageExtractor_AddImage_AnyImage_PopulatesHintProvenanceFields`

Proves source page, dimensions, and stable source reference are reported for each written image.
Evidence for `DocDownPdf-PdfImageExtractor-ReportsImageHints`.

#### A JPEG 2000 image is decoded to PNG

**Test**: `PdfImageExtractor_AddImage_JpxImage_SetsDecodedToPngTransformHint`

Proves a JPEG 2000 codestream is handed over as an `image/png` labeled as decoded to PNG, reports the
codestream's 8-by-8 size, and decodes to the codestream's known pixels at the corners and an interior
point. Evidence for `DocDownPdf-PdfImageExtractor-DecodesJpeg2000ToPng`.

#### An unsupported JPEG is written as its original bytes with a note

**Test**: `PdfImageExtractor_Extract_UnsupportedJpeg_WritesOriginalBytesWithNote`

Proves a CMYK JPEG the decoder reports as unsupported is handed over as the exact embedded bytes,
typed `image/jpeg`, labeled as a passthrough, with its 8-by-8 size, and that exactly one note names
the count, says the JPEG was written undecoded, gives the decoder's CMYK reason, and names the image —
without claiming it was not written. Evidence for
`DocDownPdf-PdfImageExtractor-PassesUnsupportedJpegThrough`.

#### An unsupported JPEG inside a Flate layer is written as the unwrapped JPEG

**Test**: `PdfImageExtractor_Extract_FlateWrappedUnsupportedJpeg_WritesUnwrappedJpegWithNote`

The CMYK JPEG is stored with the filter chain `[/FlateDecode /DCTDecode]`. Proves the bytes handed to
the sink are the source JPEG file itself — the Flate layer undone — typed `image/jpeg`, labeled a
passthrough, with the undecoded note naming the image. Evidence for
`DocDownPdf-PdfImageExtractor-PassesUnsupportedJpegThrough` and `DocDown-OTS-PdfKitCore-ImageListing`.

#### An unsupported JPEG that cannot be read out of its stream is undecodable

**Test**: `PdfImageExtractor_Extract_UnsupportedJpegThatCannotBeRead_ReportsUndecodable`

The JPEG sits behind `/UnknownDecode`, a transport filter nothing implements, so the decoder reports
it unsupported but no JPEG file can be read out of the stream. Proves nothing is written for it and
the note is the decoding note naming `DCTDecode` and the decoder's reason (which names the unknown
filter), never the undecoded-JPEG note. Evidence for
`DocDownPdf-PdfImageExtractor-PassesUnsupportedJpegThrough`.

#### A JPEG refused for a reason other than its JPEG data is undecodable

**Test**: `PdfImageExtractor_Extract_JpegUnsupportedForNonJpegReason_ReportsUndecodable`

The JPEG data is decodable, but the page draws it through a DeviceN color space whose
`/FunctionType 7` tint transform the decoder does not support, so the decoder reports an unsupported
feature rather than unsupported JPEG data. Proves the stored JPEG file is not written and the note is
the decoding note naming `DCTDecode`, the decoder's reason (which names the tint transform), and the
image, never the undecoded-JPEG note. Evidence for
`DocDownPdf-PdfImageExtractor-PassesUnsupportedJpegThrough` and
`DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### An unsupported JPEG with a soft mask is undecodable

**Test**: `PdfImageExtractor_Extract_SoftMaskedUnsupportedJpeg_ReportsUndecodable`

The CMYK JPEG carries a soft mask, which its JPEG file cannot carry. Proves nothing is written for it
and the note is the decoding note naming `DCTDecode` and the decoder's CMYK reason, never the
undecoded-JPEG note. Evidence for `DocDownPdf-PdfImageExtractor-PassesUnsupportedJpegThrough`.

#### A JPEG the page draws differently from its stored file is decoded to PNG

**Test**: `PdfImageExtractor_Extract_JpegWithDecodeInversion_DecodesToPngInsteadOfPassthrough`

The JPEG's image dictionary declares `/Decode [1 0 1 0 1 0]`, inverting every component. Proves the
image is handed over as an 8-by-8 `image/png` labeled as decoded to PNG, not as the stored JPEG
bytes, with no note. Evidence for `DocDownPdf-PdfImageExtractor-DecodesNonFaithfulJpegToPng` and
`DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### A JPEG with a soft mask is decoded to PNG with the mask as alpha

**Test**: `PdfImageExtractor_Extract_JpegWithSoftMask_DecodesToPngWithAlpha`

The JPEG would be faithful on its own, but its `/SMask` makes the left half of the image transparent
on the page. Proves the image is handed over as an 8-by-8 `image/png` labeled as decoded to PNG, not
as the stored JPEG bytes, that its alpha channel matches the mask (transparent left, opaque right)
when decoded, and that no note is recorded. Evidence for
`DocDownPdf-PdfImageExtractor-DecodesNonFaithfulJpegToPng` and `DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### An inline image is listed and decoded

**Test**: `PdfImageExtractor_Extract_InlineImage_ListsAndDecodesToPng`

The page's only image is a 2-by-2 grayscale checkerboard written inline in the content stream (`BI`
... `ID` ... `EI`). Proves it is found, written as an `image/png` labeled as decoded, and decodes to
the checkerboard's pixels. Evidence for `DocDownPdf-PdfImageExtractor-DecodesToPng` and
`DocDown-OTS-PdfKitCore-ImageListing`.

#### An undecodable encoding is counted and named in a note

**Test**: `PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt`

Proves an undecodable image is not written silently and instead produces a one-sentence note naming
the encoding (`JBIG2Decode`), the decoder's reason, the count, and the consequence. Evidence for
`DocDownPdf-PdfImageExtractor-NotesUndecodableEncodings`.

#### Size limits produce their own explanatory note

**Tests**: `PdfImageExtractor_Extract_ImageOverByteLimit_ReportsSizeNoteDistinctFromDecodeFailure`,
`PdfImageExtractor_Extract_ImageOverDimensionLimit_ReportsCountedSizeNote`

Proves byte and dimension limits each produce a size-oriented note rather than a decode-failure
note. Evidence for `DocDownPdf-PdfImageExtractor-HonorsSizeLimits`.

#### A decoder refusal caused by the caller's limit is a size skip

**Test**: `PdfImageExtractor_Extract_ImageLargerThanDeclaredUnderCallerLimit_ReportsSizeSkip`

The JPEG 2000 image declares 2 by 2 pixels but holds 8 by 8. Under a four-pixel caller limit the
declared size is admitted, and the decoder then refuses the real size against the pixel limit derived
from the caller's limit. Proves the image is not written and the note is the size-limit note naming
the image, not a decoding note. Evidence for `DocDownPdf-PdfImageExtractor-HonorsSizeLimits`.

#### The byte limit applies to an unsupported JPEG's fallback bytes

**Test**: `PdfImageExtractor_Extract_UnsupportedJpegOverByteLimit_ReportsSizeSkipOnly`

Under an eight-byte limit, the CMYK JPEG the fallback would write is over budget. Proves nothing is
written and the only note is the size-limit note, never the undecoded-JPEG note, because the image was
not written. Evidence for `DocDownPdf-PdfImageExtractor-HonorsSizeLimits`.

#### An image beyond the decoder's ceiling is undecodable, not a size skip

**Tests**: `PdfImageExtractor_Extract_ImageBeyondDecoderCeilingWithoutLimit_ReportsUndecodableWithReason`,
`PdfImageExtractor_Extract_ImageBeyondDecoderCeilingWithinCallerLimit_ReportsUndecodableNotSizeSkip`

Prove that a 9000-by-1-pixel Flate image, beyond the decoder's 8192-pixel-per-side ceiling, is
counted but not written. With no caller limit, the image gets an undecodable note naming
`FlateDecode`, the decoder's reason, and the image. Under a caller dimension limit that admits it, the
image also gets an undecodable note, never the caller's size-limit note. Evidence for
`DocDownPdf-PdfImageExtractor-NotesUndecodableEncodings` and
`DocDownPdf-PdfImageExtractor-HonorsSizeLimits`.

#### A JPEG and a JPEG 2000 image are delivered with nothing to report

**Tests**: `PdfImageExtractor_Extract_JpegImage_WritesSourceEncodingWithoutNote`,
`PdfImageExtractor_Extract_Jpeg2000Image_WritesPngWithoutNote`

Prove a JPEG is delivered in the encoding the document stored it in, and a JPEG 2000 codestream beside
a JPEG is delivered as a PNG, each with no note, because nothing was attempted that could not
complete. Evidence for `DocDownPdf-PdfImageExtractor-JpegPassthrough` and
`DocDownPdf-PdfImageExtractor-DecodesJpeg2000ToPng`.

#### Disabling embedded images attempts nothing

**Test**: `PdfImageExtractor_Extract_ImagesDisabled_AttemptsNothing`

Proves the unit does not decode, write, count, or explain images when image extraction is disabled.
Evidence for `DocDownPdf-PdfImageExtractor-HonorsSuppression`.

#### An image the sink declines is dropped without a link

**Test**: `PdfImageExtractor_AddImage_SinkReturnsEmptyPath_DropsImageWithoutLink`

Proves a sink that returns an empty path leaves the image counted as found but not written and produces no
link. Evidence for `DocDownPdf-PdfImageExtractor-DropsDeclinedImage`.

#### A document with no images returns zero counts without a note

**Test**: `PdfImageExtractor_Extract_NoImages_ReturnsZeroCountsWithoutNote`

Proves an image-free document still reports zero found and written counts and emits no note. This is
supporting evidence for the inventory behavior consumed by `PdfDocumentExtractor`.

#### A null sink is rejected

**Test**: `PdfImageExtractor_Extract_NullSink_ThrowsArgumentNullException`

Proves the sink is mandatory. Evidence for `DocDownPdf-PdfImageExtractor-RejectsNullSink`.
