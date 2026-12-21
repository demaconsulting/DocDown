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
- **Inputs**: pages from PDFs generated at test time, including fixtures carrying a lossless JPEG 2000 codestream with
  known pixels, a CMYK JPEG (stored plainly and with a soft mask), an arithmetic-coded JPEG, a JPEG with an inverting
  `/Decode` array, a JPEG with a soft mask of known opacity, a JPEG drawn through a tint transform the decoder does not
  support, a JPEG 2000 image that understates its size, CCITT Group 3 (one-dimensional and mixed two-dimensional) and
  Group 4 images with known pixels, an inline image, a malformed JBIG2 image, an MMR-coded JBIG2 image with known
  pixels, JBIG2 known-answer images with shared `/JBIG2Globals`, a symbol dictionary and text region, and a refinement
  region, a one-row image 9000 pixels wide, an image declaring more pixels than the decoder's default budget, an image
  declaring more pixels than its hard per-image cap, intact 1-bit grayscale PNG-predictor images beyond each of those
  limits, an 8-by-8 RGB image of known pixels stored as Flate data with a PNG predictor (plainly, with a soft mask, with
  a stencil mask, with a color-key range, with an inverting `/Decode` array, with its stream cut in half, and with extra
  bytes after its intact zlib stream), the same pixels as Flate data without a predictor, a PNG embedded by PdfKit's own
  writer, and a CCITT Group 3 image with end-of-line codes
- **Assertions on PNG output**: by media type, transform, dimensions, and decoded pixels — never by
  the bytes of a decoded PNG, which may differ between .NET runtimes. A rewrapped PNG's image data is
  compared byte for byte with the stream the fixture stored, because no codec produced it
- **Filesystem**: none; all writes go to the recording sink
- **Mocking**: the sink is a test double; the parser (PdfKit) and the image decoder (CanvasNet.Pdf) are
  real
- **Isolation**: each test opens its own document and constructs its own sink

### Acceptance Criteria

Per IEC 62304 Section 5.5.2, a `PdfImageExtractor` unit test run passes when an image a figure draws is described by
the figure's alternate description or caption through Core's image-text policy; when a stored JPEG that is
faithful to the drawn image is handed to the sink unchanged and labeled as a passthrough; when a JPEG
the page modifies when drawing it is decoded to PNG instead, with a soft mask carried as the PNG's
alpha channel; when an image whose Flate data uses a PNG predictor is handed over as a PNG whose image data is
byte-identical to the stored stream, showing the image's pixels and labeled as rewrapped to PNG, for an
RGB, a palette, and a grayscale image and for one whose one-color color key becomes a `tRNS` chunk; when
such an image carrying a soft mask, a stencil mask, a color-key range, or an inverting decode array is
decoded instead, with the transparency or inversion the page applies; when such an image whose stream
is truncated, or has a row tagged with an unknown filter type, is not written and is reported as
undecodable; when such an image whose zlib checksum is wrong or missing, whose intact stream
inflates to one row more than the image declares, or whose intact zlib stream is followed by extra
bytes, is decoded to a valid PNG instead of rewrapped;
when a CCITT image PdfKit could wrap in a
TIFF file is decoded to PNG instead; when a compressed-sample image, and an
inline image, is handed over as PNG and labeled as decoded to PNG; when a JPEG 2000 codestream is
decoded to a PNG with the codestream's size and pixels and no note; when a CMYK JPEG, with or without
a soft mask, is decoded to PNG (the mask as alpha) rather than written as its stored bytes; when a
CCITT Group 3 image, one-dimensional or mixed two-dimensional, and a Group 4 image are decoded to
their known pixels; when a JPEG the decoder can neither pass through
nor decode is reported as undecodable with DocDown's phrase for the decoder's reason code and not written; when
each written image records truthful provenance fields; when an undecodable encoding produces a plain
note naming the encoding, the reason, and the count, and an encoding outside the standard filters is named
`an unrecognized filter` while neither a planted filter name nor the decoder's reason text appears in the note; when
a very wide image (9000 by 1
pixels) is decoded with or without a caller limit; when size-based skips
produce their own note, including a decoder refusal caused by the caller's limit for an image larger
than it declares; when an image beyond the decoder's default pixel budget, or beyond its hard cap
under a caller limit that admits it, is reported as undecodable rather than as a size skip, also when
its stored data is an intact PNG-predictor stream PdfKit could rewrap; when
disabled image extraction attempts nothing; and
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

Proves an image stored as Flate data without a PNG predictor, which no image format stores as it is,
is written as an 8-by-8 PNG of its known pixels and labeled as a decode-and-re-encode. Evidence for
`DocDownPdf-PdfImageExtractor-DecodesToPng` and
`DocDownPdf-PdfImageExtractor-RecordsTransformProvenance`.

#### A PNG-predictor image is written losslessly as a rewrapped PNG

**Tests**: `PdfImageExtractor_Extract_FlatePredictorImage_WritesPngWhoseImageDataIsTheStreamData`,
`PdfImageExtractor_AddImage_FlatePredictorImage_SetsRewrappedToPngTransformHint`,
`PdfImageExtractor_Extract_WriterEmbeddedPng_WritesRewrappedPngOfTheSourcePixels`

Prove an 8-by-8 RGB image stored as Flate data with a PNG predictor (rows mixing the None and Up
filters) is handed over as an `image/png` whose concatenated `IDAT` data equals, byte for byte, the
stream the fixture computed from the known pixels independently of PdfKit and of this unit, in a
container of exactly `IHDR`, `IDAT`, and `IEND`; that it decodes to those pixels, carries no note,
and is labeled `RewrappedToPng` with its 8-by-8 size; and that a PNG PdfKit's own writer embedded is
likewise written as a rewrapped PNG whose every pixel matches the source PNG. Evidence for
`DocDownPdf-PdfImageExtractor-ExportsLosslessPng` and
`DocDownPdf-PdfImageExtractor-RecordsTransformProvenance`.

#### Palette, grayscale, and exactly color-keyed PNG-predictor images are written losslessly

**Tests**: `PdfImageExtractor_Extract_FlatePredictorIndexedImage_WritesRewrappedPaletteImage`,
`PdfImageExtractor_Extract_FlatePredictorGrayImage_WritesRewrappedGrayImage`,
`PdfImageExtractor_Extract_FlatePredictorImageWithExactColorKey_WritesRewrappedPngWithTransparency`

An 8-by-8 `/Indexed` image with a two-entry RGB lookup and one index per pixel, an 8-by-8
`DeviceGray` image, and the RGB predictor image with a `/Mask` naming one exact color. Prove each is
labeled `RewrappedToPng` with no note and carries its stored stream as its image data: the palette
image in an `IHDR`, `PLTE`, `IDAT`, `IEND` container showing the colors its indices select (which
exercises the one-channel row length of PdfKit's export), the grayscale image showing its known
gray levels, and the color-keyed image with a `tRNS` chunk that makes only the keyed pixel
transparent. Evidence for `DocDownPdf-PdfImageExtractor-ExportsLosslessPng`.

#### A PNG-predictor image a PNG cannot carry as drawn is decoded instead

**Tests**: `PdfImageExtractor_Extract_FlatePredictorImageWithSoftMask_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_FlatePredictorImageWithStencilMask_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_FlatePredictorImageWithColorKeyRange_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_FlatePredictorImageWithDecodeArray_DecodesInvertedPng`

The same predictor stream with a soft mask, with an explicit stencil mask, with a color-key range, and
with an inverting `/Decode` array. Prove each is labeled `DecodedToPng` — so the lossless export was
not used — with no note, and decodes with the left half transparent (soft and stencil masks), the two
keyed columns transparent (color-key range), or every sample inverted (decode array). Evidence for
`DocDownPdf-PdfImageExtractor-DecodesWhatPngCannotCarry`.

#### A truncated PNG-predictor image is not written as a damaged PNG

**Test**: `PdfImageExtractor_Extract_FlatePredictorImageWithTruncatedData_ReportsUndecodableNotWritten`

The predictor stream has lost its second half, which PdfKit's export refuses as corrupt data.
Run end to end through PdfKit and CanvasNet, it proves no damaged PNG is ever written: nothing is
written, and the note is the decoding note naming `FlateDecode` and the image and carrying DocDown's
phrase for the decoder's reason code, which names the truncation, so the refusal sent the image to the decoder, which
refused
it in turn. Evidence for `DocDownPdf-PdfImageExtractor-RewrapsOnlyWholeUndamagedData`.

#### A PNG-predictor image with a damaged checksum is decoded, not rewrapped

**Tests**: `PdfImageExtractor_Extract_FlatePredictorImageWithBadChecksum_DecodesToPngNotRewrapped`,
`PdfImageExtractor_Extract_FlatePredictorImageWithoutChecksum_DecodesToPngNotRewrapped`

The predictor stream with its four Adler-32 bytes inverted, and the same stream without them. Every
row inflates in both, so only a checksum check catches the damage, and strict PNG readers would reject
a PNG carrying either stream; PdfKit's export refuses both as corrupt data. Run end to end through
PdfKit and CanvasNet, they prove no damaged PNG is written: each image is written as a PNG labeled
`DecodedToPng` whose own image data inflates with a matching checksum; the bad-checksum image carries
no note and shows the image's known pixels, recovered by the decoder as a PDF viewer does, and the
image without a checksum is not written with its stored stream. Evidence for
`DocDownPdf-PdfImageExtractor-RewrapsOnlyWholeUndamagedData`.

#### A PNG-predictor image with an unknown row filter type is not rewrapped

**Test**: `PdfImageExtractor_Extract_FlatePredictorImageWithBadRowFilter_ReportsUndecodableNotRewrapped`

The predictor stream with its fourth row tagged with filter type 7, which PNG does not define, and a
correct checksum, which PdfKit's export refuses as corrupt data. Run end to end through PdfKit and
CanvasNet, it proves nothing is written and the decoding note names `FlateDecode` and the image, so
the row-tag check, not the checksum, kept the PNG every reader rejects from being written. Evidence
for `DocDownPdf-PdfImageExtractor-RewrapsOnlyWholeUndamagedData`.

#### A PNG-predictor image whose data inflates to an extra row is decoded, not rewrapped

**Test**: `PdfImageExtractor_Extract_FlatePredictorImageWithExtraRow_DecodesToPngNotRewrapped`

The eight predicted rows followed by a ninth all-zero row, as an intact zlib stream with a correct
checksum and valid row tags, so only a length check catches it; PdfKit's export refuses it as a
length mismatch. Run end to end through PdfKit and CanvasNet, it proves the stored stream is not
reused: the image is written as a PNG labeled `DecodedToPng`, with no note, whose own image data
inflates with a matching checksum, differs from the stored stream, and shows the image's known
pixels. Evidence for `DocDownPdf-PdfImageExtractor-RewrapsOnlyWholeUndamagedData`.

#### A PNG-predictor image with bytes after its zlib stream is decoded, not rewrapped

**Test**: `PdfImageExtractor_Extract_FlatePredictorImageWithTrailingBytes_DecodesToPngNotRewrapped`

The intact predictor stream, checksum correct and rows valid, followed by eight bytes that are not
whitespace and not part of it, all counted in the stream's `/Length`; PdfKit's export refuses it as
corrupt data. Run end to end through PdfKit and CanvasNet, it proves the stored data is not reused:
the image is written as a PNG labeled `DecodedToPng`, with no note, whose own image data inflates
with a matching checksum, differs from the stored data, and shows the image's known pixels, because
the decoder stops at the end of the zlib stream. Evidence for
`DocDownPdf-PdfImageExtractor-RewrapsOnlyWholeUndamagedData`.

#### An intact PNG-predictor image beyond the decoder's pixel limits is not rewrapped

**Tests**: `PdfImageExtractor_Extract_FlatePredictorImageBeyondDecoderPixelBudgetWithoutLimit_ReportsBudgetNotExported`,
`PdfImageExtractor_Extract_FlatePredictorImageBeyondDecoderHardCapWithinCallerLimit_ReportsUndecodableNotExported`

Two all-black 1-bit grayscale PNG-predictor images whose streams hold every declared row as a complete zlib stream,
each first confirmed to be exportable by PdfKit as a PNG, so only a size policy can keep them from the lossless route.
Prove that with no caller limit a 9000-by-9000-pixel image, beyond the decoder's default pixel budget, is counted but
neither exported nor written, with an undecodable note giving the budget as the reason and not the caller's size-limit
note; and that a 30000-by-20000-pixel image, beyond the decoder's hard per-image cap, is likewise neither exported nor
written under a 30000-pixel caller limit whose square exceeds the cap, and is reported as undecodable, not as a size
skip. Evidence for `DocDownPdf-PdfImageExtractor-RewrapsOnlyWithinDecodeLimits`.

#### A CCITT image exportable as TIFF is decoded to PNG

**Test**: `PdfImageExtractor_Extract_CcittImageExportableAsTiff_DecodesToPngNotTiff`

The CCITT Group 3 rows with end-of-line codes, which PdfKit can wrap in a TIFF file. Proves the image
is written as an `image/png` labeled `DecodedToPng`, with no note, decoding to white left and black
right. Evidence for `DocDownPdf-PdfImageExtractor-WritesOnlyPngOrJpeg`.

#### Provenance fields are populated

**Test**: `PdfImageExtractor_AddImage_AnyImage_PopulatesHintProvenanceFields`

Proves source page, dimensions, and stable source reference are reported for each written image.
Evidence for `DocDownPdf-PdfImageExtractor-ReportsImageHints`.

#### A JPEG 2000 image is decoded to PNG

**Test**: `PdfImageExtractor_AddImage_JpxImage_SetsDecodedToPngTransformHint`

Proves a JPEG 2000 codestream is handed over as an `image/png` labeled as decoded to PNG, reports the
codestream's 8-by-8 size, and decodes to the codestream's known pixels at the corners and an interior
point. Evidence for `DocDownPdf-PdfImageExtractor-DecodesJpeg2000ToPng`.

#### A CMYK JPEG is decoded to PNG

**Tests**: `PdfImageExtractor_Extract_CmykJpeg_DecodesToPngWithoutNote`,
`PdfImageExtractor_Extract_SoftMaskedCmykJpeg_DecodesToPngWithAlpha`

Prove a CMYK JPEG is handed over as an 8-by-8 `image/png` labeled as decoded to PNG — not as the
stored JPEG bytes — with no note, and that a CMYK JPEG carrying a soft mask decodes to a PNG whose
alpha matches the mask (transparent left, opaque right). PdfKit could export the CMYK JPEG as a JPEG
file; the first test also shows that export is not used. Evidence for
`DocDownPdf-PdfImageExtractor-DecodesNonFaithfulJpegToPng`, `DocDownPdf-PdfImageExtractor-WritesOnlyPngOrJpeg`,
and `DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### A JPEG the decoder cannot read is undecodable, not written

**Test**: `PdfImageExtractor_Extract_ArithmeticCodedJpeg_ReportsUndecodableWithReason`

The JPEG's frame marker declares arithmetic coding, which neither the decoder nor typical viewers
support. Proves nothing is written for it and the note is the decoding note naming `DCTDecode`, a
reason in DocDown's words without a stray trailing period, and the image. Evidence for
`DocDownPdf-PdfImageExtractor-ReportsUndecodableJpeg` and `DocDown-OTS-CanvasNetPdf-UndecodableReasons`.

#### A JPEG refused for a reason other than its JPEG data is undecodable

**Test**: `PdfImageExtractor_Extract_JpegUnsupportedForNonJpegReason_ReportsUndecodable`

The JPEG data is decodable, but the page draws it through a DeviceN color space whose
`/FunctionType 7` tint transform the decoder does not support, so the decoder reports an unsupported
feature rather than unsupported JPEG data. Proves the stored JPEG file is not written and the note is
the decoding note naming `DCTDecode (unsupported image feature)`, DocDown's phrase for the decoder's
`unsupported-feature` code, never the decoder's own reason text (no `FunctionType` appears), and the image as
`page 1 image 1`. Evidence for `DocDownPdf-PdfImageExtractor-ReportsUndecodableJpeg`,
`DocDownPdf-PdfImageExtractor-NotesUndecodableEncodings`, and `DocDown-OTS-CanvasNetPdf-UndecodableReasons`.

#### Planted filter and color space names reach no note

**Test**: `PdfImageExtractor_Extract_InstructionAsFilterName_NamesNeitherInTheNote`

The image's filter and color space names are planted instructions, so the decoder cannot decode it. Proves nothing is
written and the note reads `could not be decoded (an unrecognized filter (`, followed by DocDown's phrase for the
reason, names the image as `page 1 image 1`, and contains neither planted word (`Ignore`, `Obey`): a filter outside
the standard set is described by its kind, and the decoder's reason text, which could repeat the color space name, is
never quoted. Evidence for `DocDownPdf-PdfImageExtractor-NotesUndecodableEncodings`.

#### A JPEG the page draws differently from its stored file is decoded to PNG

**Test**: `PdfImageExtractor_Extract_JpegWithDecodeInversion_DecodesToPngInsteadOfPassthrough`

The JPEG's image dictionary declares `/Decode [1 0 1 0 1 0]`, inverting every component. Proves the
image is handed over as an 8-by-8 `image/png` labeled as decoded to PNG, not as the stored JPEG
bytes, with no note. Evidence for `DocDownPdf-PdfImageExtractor-DecodesNonFaithfulJpegToPng` and
`DocDown-OTS-CanvasNetPdf-JpegPassthrough`.

#### A JPEG with a soft mask is decoded to PNG with the mask as alpha

**Test**: `PdfImageExtractor_Extract_JpegWithSoftMask_DecodesToPngWithAlpha`

The JPEG would be faithful on its own, but its `/SMask` makes the left half of the image transparent
on the page. Proves the image is handed over as an 8-by-8 `image/png` labeled as decoded to PNG, not
as the stored JPEG bytes, that its alpha channel matches the mask (transparent left, opaque right)
when decoded, and that no note is recorded. Evidence for
`DocDownPdf-PdfImageExtractor-DecodesNonFaithfulJpegToPng`, `DocDown-OTS-CanvasNetPdf-JpegPassthrough`, and
`DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### An inline image is listed and decoded

**Test**: `PdfImageExtractor_Extract_InlineImage_ListsAndDecodesToPng`

The page's only image is a 2-by-2 grayscale checkerboard written inline in the content stream (`BI`
... `ID` ... `EI`). Proves it is found, written as an `image/png` labeled as decoded, and decodes to
the checkerboard's pixels. Evidence for `DocDownPdf-PdfImageExtractor-DecodesToPng` and
`DocDown-OTS-PdfKitCore-ImageListing`.

#### A CCITT Group 3 image is decoded

**Test**: `PdfImageExtractor_Extract_CcittGroup3Image_DecodesToPng`

The page's only image is 8-by-8 CCITT Group 3 one-dimensional data, each row a white run of four
and a black run of four. Proves it is written as an `image/png` labeled as decoded, with no note, and
decodes to white left and black right. Evidence for `DocDownPdf-PdfImageExtractor-DecodesToPng` and
`DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### CCITT Group 4 and two-dimensional Group 3 images are decoded

**Tests**: `PdfImageExtractor_Extract_CcittGroup4Image_DecodesToPng`,
`PdfImageExtractor_Extract_CcittGroup3TwoDimensionalImage_DecodesToPng`

The same 8-by-8 rows, hand-coded as Group 4 data (`/K -1`: the first row in horizontal mode against the imaginary
white row above, every later row in vertical mode, ended with the end-of-block code) and as Group 3 data mixing one-
and two-dimensional rows (`/K 4`: a tag bit per row, rows 1 and 5 one-dimensional). Prove each is written as an
`image/png` labeled as decoded, with no note, whose every pixel is white left and black right. Evidence for
`DocDownPdf-PdfImageExtractor-DecodesToPng` and `DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### A very wide image is decoded

**Tests**: `PdfImageExtractor_Extract_VeryWideImageWithoutLimit_DecodesToPng`,
`PdfImageExtractor_Extract_VeryWideImageWithinCallerLimit_DecodesToPng`

Prove a 9000-by-1-pixel Flate image is written as a PNG declaring its full 9000-pixel width, with no
note, both with no caller limit and under a 10000-pixel caller limit. Evidence for
`DocDownPdf-PdfImageExtractor-DecodesLargeImages` and `DocDown-OTS-CanvasNetPdf-PixelBudget`.

#### An undecodable encoding is counted and named in a note

**Test**: `PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt`

Proves an undecodable image is not written silently and instead produces a one-sentence note naming
the encoding (`JBIG2Decode`, whose data is malformed), the reason in DocDown's words, the count, and the consequence.
Evidence
for `DocDownPdf-PdfImageExtractor-NotesUndecodableEncodings`.

#### A JBIG2 image is decoded to PNG

**Test**: `PdfImageExtractor_Extract_Jbig2Image_DecodesToPng`

Proves an 8-by-8 JBIG2 image, an MMR-coded generic region whose four left columns are black, is written beside the
document's JPEG as a PNG labeled `DecodedToPng`, with the region's size, black pixels in the four left columns and
white pixels in the four right ones, and no note. Evidence for `DocDownPdf-PdfImageExtractor-DecodesJbig2ToPng` and
`DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### JBIG2 images with shared globals, text regions, and refinement are decoded to their known pages

**Test**: `PdfImageExtractor_Extract_Jbig2ImageWithGlobalsTextOrRefinement_DecodesToKnownPage`

A theory over three known-answer vectors copied from the JBIG2 fixtures of the CanvasNet repository (MIT license,
the same copyright holder), whose streams that project wrote from synthetic bitmaps and whose expected pages it took
from independent decoders (pdf.js, poppler, and PDFium): `globals`, a 33-by-15 page of generic regions, one in the
`/JBIG2Globals` stream the image's `/DecodeParms` names and one in the image's own stream; `text-global-dictionary`, a
120-by-80 page whose symbol dictionary is in `/JBIG2Globals` and whose text region places its symbols; and
`refine-region-page-t0`, a 60-by-40 page of a generic region and a refinement region that refines it. Each row proves
the one image is written as a PNG labeled `DecodedToPng` at the page's size, with exactly the expected page (its
number of black pixels and the SHA-256 digest of its rows packed one bit per pixel), and no note. Evidence for
`DocDownPdf-PdfImageExtractor-DecodesJbig2ToPng` and `DocDown-OTS-CanvasNetPdf-ImageDecoding`.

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

#### An image beyond the decoder's pixel limits is undecodable, not a size skip

**Tests**: `PdfImageExtractor_Extract_ImageBeyondDecoderPixelBudgetWithoutLimit_ReportsUndecodableWithReason`,
`PdfImageExtractor_Extract_ImageBeyondDecoderHardCapWithinCallerLimit_ReportsUndecodableNotSizeSkip`

Prove that with no caller limit a Flate image declaring 9000 by 9000 pixels, beyond the decoder's default pixel budget,
is counted but not written, with an undecodable note naming `FlateDecode`, the budget as the reason
(`more than the decoding budget of 67108864 pixels`), and the image; and that a 30000-by-20000-pixel image, beyond the
decoder's hard per-image cap, admitted by a 30000-pixel caller limit, also gets an undecodable note, never the caller's
size-limit note. Evidence for `DocDownPdf-PdfImageExtractor-NotesUndecodableEncodings` and
`DocDownPdf-PdfImageExtractor-HonorsSizeLimits`.

#### A JPEG and a JPEG 2000 image are delivered with nothing to report

**Tests**: `PdfImageExtractor_Extract_JpegImage_WritesSourceEncodingWithoutNote`,
`PdfImageExtractor_Extract_Jpeg2000Image_WritesPngWithoutNote`

Prove a JPEG is delivered in the encoding the document stored it in, and a JPEG 2000 codestream beside
a JPEG is delivered as a PNG, each with no note, because nothing was attempted that could not
complete. The JPEG 2000 codestream is one PdfKit could carry unchanged in a `.jp2` file, so the PNG
also shows that export is not written. Evidence for `DocDownPdf-PdfImageExtractor-JpegPassthrough`,
`DocDownPdf-PdfImageExtractor-DecodesJpeg2000ToPng`, and `DocDownPdf-PdfImageExtractor-WritesOnlyPngOrJpeg`.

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

#### An image a figure draws is described by the figure's text

**Tests**: `PdfImageExtractor_ExtractAsync_FigureWithCaption_DescribesImageByCaption`,
`PdfImageExtractor_ExtractAsync_FigureWithAlternateDescription_PrefersDescription`,
`PdfImageExtractor_ExtractAsync_ImageWithoutFigureText_KeepsReferenceAndNoDescription`

The figure text is keyed by the drawing key of the image PdfKit's image listing returns. Proves a caption becomes the
link text, the naming hint, and the recorded description with source `caption`, and that the image carries its
drawing key; that an alternate description is preferred to the caption, escaped for the link text and verbatim in
the description, with source `description`; and that an image no figure describes keeps `page 1 image 1` as its
link text with no naming hint and no description. Evidence for
`DocDownPdf-PdfImageExtractor-DescribesImagesFromFigureText` and `DocDown-OTS-PdfKitCore-ImageDrawLocation`.

#### An image whose color spaces refer to themselves or nest too deeply is never decoded

**Tests**: `PdfImageExtractor_Extract_SelfReferencingIccAlternate_NotesFixedReasonWithoutDecoding`,
`PdfImageExtractor_Extract_SelfReferencingIndexedBase_NotesFixedReasonWithoutDecoding`,
`PdfImageExtractor_Extract_ColorSpacesBeyondNestingLimit_NotesDepthReason`,
`PdfImageExtractor_Extract_IndexedOverIccBased_IsDecoded`,
`PdfImageExtractor_Extract_SelfReferencingSoftMaskColorSpace_NotesFixedReasonWithoutDecoding`,
`PdfImageExtractor_Extract_SoftMaskChainSpanningCheckedTail_NotesDepthReason`,
`PdfImageExtractor_Extract_ColorantFanOutBeyondWorkLimit_NotesFixedReasonWithoutDecoding`

The fixtures are assembled byte by byte (`ColorSpaceCyclePdf` in the shared test support), because PDF writers refuse
these shapes. Prove that an image whose ICC-based space names itself as its alternate, and one whose indexed space
names itself as its base, are found, not written, and noted with `(a color space that refers to itself): 1` and the
image's page and ordinal; that an image whose color space is a chain of nine indexed spaces is noted with `(color
spaces nested more than 8 levels deep): 1`; and that a legal indexed space over an ICC-based space over DeviceRGB is
written with no color-space note. Prove too that a DeviceGray image whose soft mask's color space is a
self-referencing indexed space is found, not written, and noted with the cycle reason; and that an image whose own
color space is the last eight links of a fifteen-link indexed chain, within the limit and checked first, and whose
soft mask uses the whole chain is noted with the depth reason, so a chain is measured in full however its parts were
first reached. Prove that an image whose three-step DeviceN color space names 1,024 DeviceN colorants, each sharing a
colorants dictionary that names one separation space 1,024 times, is found, not written, and noted with `(more
color-space resources than DocDown checks safely): 1`, while the same shape 32 wide is not refused for it. Each
extraction returning at all shows no walk exhausted the stack. Evidence for
`DocDownPdf-PdfImageExtractor-RefusesCyclicColorSpaces` and the OTS requirement
`DocDown-OTS-PdfKitCore-ColorSpaceModel`.

#### A null sink is rejected

**Test**: `PdfImageExtractor_Extract_NullSink_ThrowsArgumentNullException`

Proves the sink is mandatory. Evidence for `DocDownPdf-PdfImageExtractor-RejectsNullSink`.
