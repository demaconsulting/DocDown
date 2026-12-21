## CanvasNet.Pdf Verification

This document provides the verification evidence for the CanvasNet.Pdf OTS software item.
Requirements for this OTS item are defined in the CanvasNet.Pdf OTS Software Requirements document.

### Required Functionality

CanvasNet.Pdf is the managed rasterization API `DemaConsulting.DocDown.Pdf.Rendering` is built on, and the
single-image decoder `DemaConsulting.DocDown.Pdf` decodes embedded images with. It must rasterize a PDF page's visible
area to an in-memory surface at a requested DPI through a fully managed API, with no native asset and no
runtime-identifier-specific resolution, and it must decode one embedded image listed by PdfKit to a PNG, pass a JPEG
through unchanged only when its stored file is faithful to the drawn image, limit a decode by its pixel count rather
than by its width or height, and report a stable reason code for an image it cannot deliver. The same decoder gives
`DemaConsulting.DocDown.Pdf`'s text extractor the pixels of a candidate scanned-page image, so it must also decode
such an image faithfully enough to judge whether it shows a page's content.

### Verification Approach

**CanvasNet.Pdf is verified by the DocDown tests that exercise the functionality DocDown uses, in the
`DemaConsulting.DocDown.Pdf.Rendering` and `DemaConsulting.DocDown.Pdf` test suites.** CanvasNet.Pdf is a runtime
library on the critical path of every rendered page and every decoded embedded image, and the tests named below each
drive its managed API end to end, on net10.0 and net11.0, across the full CI operating-system matrix, since it carries
no runtime-identifier-specific asset to limit where it runs. No OTS-specific test is written: the DocDown tests
already drive the exact paths DocDown uses.

To avoid overclaiming, the evidence is the specific tests that actually call CanvasNet.Pdf — no broader set is cited.
Tests that only register the backend, assert the descriptor, or inspect the public surface are not claimed here,
because they execute none of CanvasNet.Pdf's code. The no-native-asset property is evidenced by the inspection of the
shipped tool package.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf.Rendering` and `DemaConsulting.DocDown.Pdf`
test runs — xUnit v3 under the .NET SDK, targeting net10.0 and net11.0, across the full CI operating-system matrix —
and by the FileAssert package checks run against the packed tool package.

### Test Scenarios

#### Managed rasterization of a page at a requested DPI

**Tests**: `PageRenderer_Render_SinglePage_ReturnsValidPng`,
`PageRenderer_Render_CropBoxPartlyOutsideMediaBox_SizesToVisibleArea`,
`PdfPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePngs`,
`DocDownPdfRendering_Render_GeneratedPdf_ProducesValidPngPages`,
`DocDownPdfRendering_Render_CroppedPage_RendersVisibleAreaOnly`

The first calls CanvasNet.Pdf's `PdfDocument.Render` through `PageRenderer` and proves it rasterizes a valid surface
for a single page of a document `PageRenderer` opened with PdfKit and wrapped. The second and fifth prove a page whose
crop box is smaller than, and partly outside, its media box is rendered at exactly the size of their overlap, at the
unit and system level. The third proves the call path inside a real extraction writes a page PNG, and the fourth
proves it end to end through the engine. Within `DemaConsulting.DocDown.Pdf.Rendering`, no CanvasNet.Pdf type is
named outside `PageRenderer.cs`. Evidence for `DocDown-OTS-CanvasNetPdf`.

#### Single-image decoding

**Tests**: `PdfImageExtractor_AddImage_FlateImage_SetsDecodedToPngTransformHint`,
`PdfImageExtractor_AddImage_JpxImage_SetsDecodedToPngTransformHint`,
`PdfImageExtractor_Extract_JpegWithSoftMask_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_InlineImage_ListsAndDecodesToPng`,
`PdfImageExtractor_Extract_CmykJpeg_DecodesToPngWithoutNote`,
`PdfImageExtractor_Extract_SoftMaskedCmykJpeg_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_CcittGroup3Image_DecodesToPng`,
`PdfImageExtractor_Extract_CcittGroup3TwoDimensionalImage_DecodesToPng`,
`PdfImageExtractor_Extract_CcittGroup4Image_DecodesToPng`,
`PdfImageExtractor_Extract_Jbig2Image_DecodesToPng`,
`PdfImageExtractor_Extract_Jbig2ImageWithGlobalsTextOrRefinement_DecodesToKnownPage`,
`PdfTextExtractor_Extract_TextUnderDecodedScan_KeepsItAsOcrLayer`,
`DocDownPdf_Extract_CmykJpeg_IsDecodedToPngWithoutNote`,
`DocDownPdf_Extract_Jbig2Image_IsDecodedToPngWithoutNote`,
`DocDownPdf_Extract_Jbig2ImageWithGlobalsTextOrRefinement_IsDecodedToKnownPage`

These prove, in order of the list: a Flate sample buffer and a lossless JPEG 2000 codestream are decoded to PNG files of
the image's size (the JPEG 2000 one checked pixel by pixel, because PNG bytes can differ between .NET runtimes); a JPEG
with a soft mask is decoded, with masks applied, to a PNG whose alpha channel is the mask; an inline image is decoded
to its known pixels; a CMYK JPEG is decoded to PNG, also when it carries a soft mask, which becomes the alpha channel;
a CCITT Group 3 one-dimensional image, a Group 3 image mixing one- and two-dimensional rows (`/K 4`), and a Group 4
image (`/K -1`), each hand-coded from the same known rows, are decoded to exactly those pixels; an MMR-coded JBIG2
generic region is decoded to its known pixels, at the unit level and end to end through the engine; JBIG2 images with
generic regions split between shared `/JBIG2Globals` segments and the image's own stream, with a symbol dictionary in
`/JBIG2Globals` and a text region, and with a refinement region (known-answer vectors from the CanvasNet repository,
whose expected pages independent decoders produced) are each decoded to exactly their expected pages, at the unit
level and end to end through the engine; a 1-bit scanned-page image is decoded to a PNG, and a JPEG scanned-page
image is passed through, for the text extractor, which reads each back to pixels, finds a page's content, and keeps
the OCR text under it; and a CMYK JPEG is
decoded end to end through the engine. Within `DemaConsulting.DocDown.Pdf`, no CanvasNet.Pdf type is named outside
`PdfImageExtractor.cs` and `PdfTextExtractor.cs`. Evidence for `DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### JPEG passthrough only when faithful

**Tests**: `PdfImageExtractor_AddImage_DctImage_SetsPassthroughTransformHint`,
`PdfImageExtractor_Extract_JpegWithDecodeInversion_DecodesToPngInsteadOfPassthrough`,
`PdfImageExtractor_Extract_JpegWithSoftMask_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_CmykJpeg_DecodesToPngWithoutNote`,
`DocDownPdf_Extract_NonFaithfulJpeg_IsDecodedToPng`

The first proves a faithful JPEG is returned as its exact source bytes. The others prove a JPEG the page changes or a
typical viewer cannot show faithfully is decoded rather than passed through: one with a `/Decode` inversion, one with a
soft mask, and one holding CMYK data, the inversion case also end to end through the engine. Evidence for
`DocDown-OTS-CanvasNetPdf-JpegPassthrough`.

#### Decodes limited by pixel count

**Tests**: `PdfImageExtractor_Extract_VeryWideImageWithoutLimit_DecodesToPng`,
`PdfImageExtractor_Extract_VeryWideImageWithinCallerLimit_DecodesToPng`,
`PdfImageExtractor_Extract_ImageLargerThanDeclaredUnderCallerLimit_ReportsSizeSkip`,
`PdfImageExtractor_Extract_ImageBeyondDecoderPixelBudgetWithoutLimit_ReportsUndecodableWithReason`,
`PdfImageExtractor_Extract_ImageBeyondDecoderHardCapWithinCallerLimit_ReportsUndecodableNotSizeSkip`

These prove an image 9000 pixels wide is decoded with and without a caller limit, because only the pixel count is
limited; an image larger than it declares is refused as too large under the pixel limit derived from the caller's
limit; an image beyond the default pixel budget is refused when no limit is given; and one beyond the hard cap is
refused even under a caller limit whose square exceeds the cap. Evidence for `DocDown-OTS-CanvasNetPdf-PixelBudget`.

#### A stable reason for every image not delivered

**Tests**: `PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt`,
`PdfImageExtractor_Extract_ArithmeticCodedJpeg_ReportsUndecodableWithReason`,
`PdfImageExtractor_Extract_JpegUnsupportedForNonJpegReason_ReportsUndecodable`,
`PdfImageExtractor_Extract_ImageBeyondDecoderPixelBudgetWithoutLimit_ReportsUndecodableWithReason`,
`PdfImageExtractor_Extract_FlatePredictorImageWithTruncatedData_ReportsUndecodableNotWritten`

These prove the decoder reports, rather than throws, every image it cannot deliver, with a stable reason code the note
states in DocDown's own words (never quoting the decoder's reason text, which can name values the document chose): a
JBIG2 image whose data is malformed with a code stating so, an arithmetic-coded JPEG as unsupported JPEG data, a JPEG
drawn through a tint transform the decoder does not support as an unsupported image feature (the note contains no
`FunctionType`), an image beyond the default pixel budget as too large (the note naming the budget), and a truncated
Flate stream with a code whose phrase names the truncation.
Evidence for `DocDown-OTS-CanvasNetPdf-UndecodableReasons`.

#### The shipped package carries no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package, which carries CanvasNet.Pdf and its dependencies, has nothing under `runtimes/`.
Evidence for `DocDown-OTS-CanvasNetPdf`.

#### A page's displayed size is reported and rendered at exactly the size a DPI implies

**Tests**: `PageRenderer_Render_PageWiderThanSurfaceLimit_RendersAtReducedDpi`,
`PageRenderer_Render_EmptyMediaBox_RendersAtUsLetterSize`,
`PageRenderer_Render_EmptyCropBox_RendersAtMediaBoxSize`

The first proves `PdfDocument.GetPageInfo` reports a 14,400-by-600-point page so that the fitted DPI is 40, and
that `Render` at 40 DPI produces exactly 8,000 by 333 pixels, the size `points × dpi / 72` implies. The second
proves a page with a zero-width media box is sized as US Letter, 612 by 792 pixels at 72 DPI, and the third that an
empty or non-overlapping crop box falls back to the media box. Evidence for `DocDown-OTS-CanvasNetPdf-PageSize`.
