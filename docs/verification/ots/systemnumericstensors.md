## System.Numerics.Tensors Verification

This document provides the verification evidence for the System.Numerics.Tensors OTS software item.
Requirements for this OTS item are defined in the System.Numerics.Tensors OTS Software Requirements document.

### Required Functionality

System.Numerics.Tensors is the Microsoft library CanvasNet 0.3 depends on. No DocDown code calls it; DocDown relies
on the pixel work CanvasNet does with it — image decoding and page and slide rasterization — and on it shipping as a
managed assembly with no native asset.

### Verification Approach

**System.Numerics.Tensors is verified by the DocDown tests that exercise CanvasNet's pixel work, and by the inspection
of the shipped tool package.** There is no direct call site, so the functional evidence is that every CanvasNet path
DocDown uses produces the expected pixels and dimensions with the dependency resolved: decoded PDF images are checked
pixel by pixel, a cropped PDF page by its exact size, and the PowerPoint graphics slides by the colors and columns they
show. The packaging evidence is a check over the packed tool package, which carries this assembly. No OTS-specific
test is written.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf`, `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering` test runs — xUnit v3
under the .NET SDK, targeting net10.0 and net11.0, across the CI operating-system matrix — and by the FileAssert
package checks run against the packed tool package.

### Test Scenarios

#### CanvasNet's pixel work produces the expected images

**Tests**: `PdfImageExtractor_AddImage_FlateImage_SetsDecodedToPngTransformHint`,
`PdfImageExtractor_AddImage_JpxImage_SetsDecodedToPngTransformHint`,
`PageRenderer_Render_CropBoxPartlyOutsideMediaBox_SizesToVisibleArea`,
`DocDownPdfRendering_Render_GeneratedPdf_ProducesValidPngPages`,
`SlideRenderer_Render_SvgOnlyPicture_DrawsTheSvgGraphic`,
`SlideRenderer_Render_ChartSlide_DrawsColumnsFromCachedData`,
`DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages`,
`DocDownVisioRendering_Render_ProbeDrawing_ProducesValidPngPages`

Each decodes or renders through CanvasNet with this dependency resolved and checks the result: decoded pixels against
the known source, an exact rendered size, the colors and chart columns a slide shows, or a valid page image of the
expected size. Evidence for `DocDown-OTS-SystemNumericsTensors`.

#### The shipped package carries it and no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package carries `System.Numerics.Tensors.dll` in each framework folder and nothing under
`runtimes/`. Evidence for `DocDown-OTS-SystemNumericsTensors`.
