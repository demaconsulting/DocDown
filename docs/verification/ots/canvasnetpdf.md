## CanvasNet.Pdf Verification

This document provides the verification evidence for the CanvasNet.Pdf OTS software item.
Requirements for this OTS item are defined in the CanvasNet.Pdf OTS Software Requirements document.

### Required Functionality

CanvasNet.Pdf is the managed rasterization API `DemaConsulting.DocDown.Pdf.Rendering` is built on, and the
single-image decoder `DemaConsulting.DocDown.Pdf` decodes embedded images with. It must rasterize a PDF page's visible
area to an in-memory surface at a requested DPI through a fully managed API, with no native asset and no
runtime-identifier-specific resolution, and it must decode one embedded image listed by PdfKit to a PNG, pass a JPEG
through unchanged only when its stored file is faithful to the drawn image, and report a stable reason for an image it
cannot deliver.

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

**Tests**: `PdfImageExtractor_AddImage_DctImage_SetsPassthroughTransformHint`,
`PdfImageExtractor_AddImage_FlateImage_SetsDecodedToPngTransformHint`,
`PdfImageExtractor_AddImage_JpxImage_SetsDecodedToPngTransformHint`,
`PdfImageExtractor_Extract_JpegWithDecodeInversion_DecodesToPngInsteadOfPassthrough`,
`PdfImageExtractor_Extract_JpegWithSoftMask_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_InlineImage_ListsAndDecodesToPng`,
`PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt`,
`PdfImageExtractor_Extract_CmykJpeg_DecodesToPngWithoutNote`,
`PdfImageExtractor_Extract_SoftMaskedCmykJpeg_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_ArithmeticCodedJpeg_ReportsUndecodableWithReason`,
`PdfImageExtractor_Extract_CcittGroup3Image_DecodesToPng`,
`PdfImageExtractor_Extract_JpegUnsupportedForNonJpegReason_ReportsUndecodable`,
`PdfImageExtractor_Extract_ImageLargerThanDeclaredUnderCallerLimit_ReportsSizeSkip`,
`PdfImageExtractor_Extract_VeryWideImageWithoutLimit_DecodesToPng`,
`PdfImageExtractor_Extract_VeryWideImageWithinCallerLimit_DecodesToPng`,
`PdfImageExtractor_Extract_ImageBeyondDecoderPixelBudgetWithoutLimit_ReportsUndecodableWithReason`,
`PdfImageExtractor_Extract_ImageBeyondDecoderHardCapWithinCallerLimit_ReportsUndecodableNotSizeSkip`,
`DocDownPdf_Extract_NonFaithfulJpeg_IsDecodedToPng`,
`DocDownPdf_Extract_CmykJpeg_IsDecodedToPngWithoutNote`

These prove, in order of the list: a faithful JPEG is returned as its exact source bytes; a Flate sample buffer and a
lossless JPEG 2000 codestream are decoded to PNG files of the image's size (the JPEG 2000 one checked pixel by pixel,
because PNG bytes can differ between .NET runtimes); a JPEG with a `/Decode` inversion is decoded rather than passed
through; a JPEG with a soft mask is decoded, with masks applied, to a PNG whose alpha channel is the mask; an inline
image is decoded to its known pixels; a JBIG2 image is reported with the decoder's reason rather than thrown; a CMYK
JPEG is decoded to PNG rather than passed through, also when it carries a soft mask, which becomes the alpha channel; an
arithmetic-coded JPEG is reported as unsupported with a reason; a CCITT Group 3 image is decoded to its known pixels; a
JPEG drawn through a tint transform the decoder does not support is reported with a reason naming the transform; an
image larger than it declares is refused as too large under the pixel limit derived from the caller's limit; an image
9000 pixels wide is decoded with and without a caller limit, because only the pixel count is limited; an image beyond
the default pixel budget is refused with a reason stating the budget, and one beyond the hard cap is refused even under
a caller limit that admits it; and a non-faithful JPEG and a CMYK JPEG are decoded end to end through the engine. Within
`DemaConsulting.DocDown.Pdf`, no CanvasNet.Pdf type is named outside `PdfImageExtractor.cs`. Evidence for
`DocDown-OTS-CanvasNetPdf-ImageDecoding`.

#### The shipped package carries no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package, which carries CanvasNet.Pdf and its dependencies, has nothing under `runtimes/`.
Evidence for `DocDown-OTS-CanvasNetPdf`.
