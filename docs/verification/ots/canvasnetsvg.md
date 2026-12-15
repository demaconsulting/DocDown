## CanvasNet.Svg Verification

This document provides the verification evidence for the CanvasNet.Svg OTS software item.
Requirements for this OTS item are defined in the CanvasNet.Svg OTS Software Requirements document.

### Required Functionality

CanvasNet.Svg is the managed SVG rendering library CanvasNet.Pptx 0.3 uses to draw a slide picture that carries an
SVG. `DemaConsulting.DocDown.PowerPoint.Rendering` relies on it, through CanvasNet.Pptx, to draw a picture that
carries only an SVG into the rendered slide, and on it carrying no native asset.

### Verification Approach

**CanvasNet.Svg is verified by the DocDown slide-rendering tests that exercise the functionality DocDown uses.** The
fixture appends to the real probe presentation a slide whose picture carries only a blue SVG square, with no raster
fallback, so the slide can show the picture only if CanvasNet.Svg draws it. The tests read the rendered pixels rather
than only checking that a PNG was written. No OTS-specific test is written: the DocDown tests already drive the exact
path DocDown uses. The no-native-asset property is evidenced by the inspection of the shipped tool package.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.PowerPoint.Rendering` test run — xUnit v3 under the
.NET SDK, targeting net10.0 and net11.0, across the full CI operating-system matrix — and by the FileAssert package
checks run against the packed tool package.

### Test Scenarios

#### A picture that carries only an SVG is drawn from the SVG

**Tests**: `SlideRenderer_Render_SvgOnlyPicture_DrawsTheSvgGraphic`,
`DocDownPowerPointRendering_Render_SvgAndChartSlides_RendersGraphicsAndExtractsContent`

The unit test renders the SVG-only slide at 96 DPI and finds the picture's four-inch area filled with the SVG's blue;
nothing else on the slide is blue, and the picture names no raster image. The system test runs the full engine with
page rendering requested and finds the SVG's blue on that slide's page image. Evidence for `DocDown-OTS-CanvasNetSvg`.

#### The shipped package carries it and no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package carries `DemaConsulting.CanvasNet.Svg.dll` in each framework folder and nothing under
`runtimes/`. Evidence for `DocDown-OTS-CanvasNetSvg`.
