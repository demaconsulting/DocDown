## FileScope Verification

This document provides the verification evidence for the FileScope OTS software item.
Requirements for this OTS item are defined in the FileScope OTS Software Requirements document.

### Required Functionality

FileScope is the confined file-access library CanvasNet depends on. No DocDown code calls it, and DocDown never asks
CanvasNet to open a file; DocDown relies only on it resolving and loading wherever CanvasNet does, and on it shipping
as a managed assembly with no native asset.

### Verification Approach

**FileScope is verified by the DocDown tests that exercise CanvasNet, and by the inspection of the shipped tool
package.** There is no direct call site, so the functional evidence is that every CanvasNet path DocDown uses runs and
produces the expected pixels and dimensions with the dependency resolved: decoded PDF images are checked pixel by
pixel, a cropped PDF page by its exact size, and the PowerPoint graphics slides by the colors and columns they show.
The packaging evidence is a check over the packed tool package, which carries this assembly. No OTS-specific test is
written.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf`, `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering` test runs — xUnit v3
under the .NET SDK, targeting net10.0 and net11.0, across the CI operating-system matrix — and by the FileAssert
package checks run against the packed tool package.

### Test Scenarios

#### CanvasNet runs with the dependency resolved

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
expected size. Evidence for `DocDown-OTS-FileScope`.

#### The shipped package carries it and no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package carries `DemaConsulting.FileScope.dll` in each framework folder and nothing under
`runtimes/`. Evidence for `DocDown-OTS-FileScope`.
