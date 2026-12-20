## CanvasNet Verification

This document provides the verification evidence for the CanvasNet OTS software item. Requirements
for this OTS item are defined in the CanvasNet OTS Software Requirements document.

### Required Functionality

CanvasNet is the managed canvas and codec library on which DocDown's PNG output is produced. DocDown relies on it to
hold decoded and rasterized pixels in a `Surface` and to encode that surface as PNG bytes: for the embedded images
`DemaConsulting.DocDown.Pdf`'s decoder (`CanvasNet.Pdf`'s `PdfImageDecoder`) decodes, and for the pages and slides
`DemaConsulting.DocDown.Pdf.Rendering`, `DemaConsulting.DocDown.PowerPoint.Rendering`, and
`DemaConsulting.DocDown.Visio.Rendering` rasterize and encode through `PngCodec.Save`. It must also decode a PNG file,
and a baseline or progressive JPEG file, to a surface of its pixels, and give the luma of a pixel, which
`DemaConsulting.DocDown.Pdf`'s text extractor uses to judge whether a page-sized image shows a page's content. It must
carry no native asset.

### Verification Approach

**CanvasNet is verified by the DocDown tests that exercise the functionality DocDown uses, across all four packages
that use it.** CanvasNet is on the critical path of every decoded embedded image and every rendered page or slide, so
the DocDown tests named below each drive it end to end, on net10.0 and net11.0, across the full CI operating-system
matrix, since CanvasNet carries no runtime-identifier-specific asset to limit where it runs. No OTS-specific test is
written: the DocDown tests already drive the exact paths DocDown uses.

To avoid overclaiming, the evidence is the specific tests that actually produce a PNG through CanvasNet and check it
— decoded pixels, exact dimensions, or a valid image of plausible size — and no broader set is cited. Tests that only
register a backend, assert a descriptor, or inspect a public surface are not claimed here, because they execute none
of CanvasNet's code. The no-native-asset property is evidenced by the inspection of the shipped tool package.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf`, `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering` test runs — xUnit v3
under the .NET SDK, targeting net10.0 and net11.0, across the full CI operating-system matrix — and by the FileAssert
package checks run against the packed tool package. Every PDF fixture is generated at test time; the PowerPoint and
Visio fixtures are the embedded probe resources, with graphics slides appended to the PowerPoint probe at test time.
None depends on network access.

### Test Scenarios

#### Decoded embedded PDF images are encoded as PNG

**Tests**: `PdfImageExtractor_AddImage_FlateImage_SetsDecodedToPngTransformHint`,
`PdfImageExtractor_AddImage_JpxImage_SetsDecodedToPngTransformHint`,
`PdfImageExtractor_Extract_InlineImage_ListsAndDecodesToPng`,
`DocDownPdf_Extract_FlateSampleImage_IsLabeledDecodedToPng`

The decoder fills a CanvasNet surface with each image's pixels and encodes it with CanvasNet's PNG codec. The unit
tests decode the written PNG and check its size and, for the JPEG 2000 and inline images, its pixels against the known
source; the system test checks the written file and its manifest entry end to end. Evidence for
`DocDown-OTS-CanvasNet`.

#### A candidate scanned-page image is decoded to a surface and its luma measured

**Tests**: `PdfTextExtractor_Extract_TextUnderDecodedScan_KeepsItAsOcrLayer`,
`PdfTextExtractor_Extract_TextUnderImageThatIsNotAScan_OmitsIt`

The text extractor decodes the PNG or passed-through JPEG CanvasNet.Pdf's decoder returns for a page-sized image with
CanvasNet's `PngCodec.Load` or `JpegCodec.Load` and measures the spread of the pixels' luma with `Surface.Luma`. The
first test's rows, a 1-bit scan (decoded to a PNG) and a JPEG scan (passed through), are each read back to pixels
whose luma spread shows a page's content, so the OCR text under them is kept. The second test proves the other side
of the same luma rule: its blank 64-by-64 row has a luma spread of zero, so the text under it is left out. That
image is 8-bit gray, so its samples are measured raw rather than decoded by CanvasNet; the test is cited for the
luma rule the decoded pixels feed, and the first test is the evidence that CanvasNet decodes them. Evidence for
`DocDown-OTS-CanvasNet-DecodesToSurface`.

#### Managed PNG encoding of a rasterized PDF page

**Tests**: `PageRenderer_Render_SinglePage_ReturnsValidPng`,
`PageRenderer_Render_CropBoxPartlyOutsideMediaBox_SizesToVisibleArea`,
`PdfPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePngs`,
`DocDownPdfRendering_Render_GeneratedPdf_ProducesValidPngPages`

The first two call CanvasNet's `PngCodec.Save` through `PageRenderer` and prove it writes a valid PNG, the second of
exactly the page's visible size. The third proves the same call path inside a real extraction writes a page PNG. The
fourth proves it end to end through the engine. Evidence for `DocDown-OTS-CanvasNet`.

#### Managed PNG encoding of a rasterized slide

**Tests**: `SlideRenderer_Render_SingleSlide_ReturnsValidPng`,
`SlideRenderer_Render_SvgOnlyPicture_DrawsTheSvgGraphic`,
`PowerPointPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePngs`,
`DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages`

The first two call CanvasNet's `PngCodec.Save` through `SlideRenderer`; the second decodes the PNG and finds the
colors the slide draws. The third proves the same call path inside a real extraction writes a slide PNG, and the
fourth proves it end to end through the engine. Evidence for `DocDown-OTS-CanvasNet`.

#### Managed PNG encoding of a rasterized Visio page

**Tests**: `VisioPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePng`,
`DocDownVisioRendering_Render_ProbeDrawing_ProducesValidPngPages`

The first proves the Visio page-rendering call path inside a real extraction writes a page PNG encoded by CanvasNet;
the second proves it end to end through the engine, producing a valid PNG of plausible dimensions. Evidence for
`DocDown-OTS-CanvasNet`.

#### An unsupported image feature is refused with a distinct exception type

**Test**: `PdfPageRenderingExtractor_ExtractAsync_UnsupportedImageFeatureFault_NotesFixedReason`

Wraps CanvasNet's `UnsupportedImageFeatureException`, constructed with a feature token and a message that quotes a
value, inside another exception thrown by the PDF page renderer, and proves the page's note reads
`Page 1 could not be rasterized: the renderer does not support an image on the page
(UnsupportedImageFeatureException).`: the refusal is recognized by CanvasNet's exception type alone, and neither the
token nor the message reaches the note. Evidence for
`DocDown-OTS-CanvasNet-UnsupportedImageFeatureToken`.

#### A surface up to the published size limit can be created

**Tests**: `PageRenderer_Render_PageWiderThanSurfaceLimit_RendersAtReducedDpi`,
`SlideRenderer_Render_AtMaximumDpi_RendersWithinSurfaceLimit`,
`PageRenderer_Render_AtMaximumDpi_RendersWithinSurfaceLimit`

Each renders a page or slide whose image at the requested DPI would exceed `Surface.MaxDimension` (8,192
pixels), so the renderer fits the DPI to that published limit, and proves the render succeeds with an image
8,000 or 8,180 pixels wide — close to, and within, the limit. Evidence for `DocDown-OTS-CanvasNet-SurfaceLimit`.

#### The shipped package carries no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package, which carries every CanvasNet assembly DocDown ships, has nothing under `runtimes/`.
Evidence for `DocDown-OTS-CanvasNet`.
