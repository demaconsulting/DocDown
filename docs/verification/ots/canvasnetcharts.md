## CanvasNet.Charts Verification

This document provides the verification evidence for the CanvasNet.Charts OTS software item.
Requirements for this OTS item are defined in the CanvasNet.Charts OTS Software Requirements
document.

### Required Functionality

CanvasNet.Charts is the managed chart-rendering library CanvasNet.Pptx uses to draw a slide's native charts.
`DemaConsulting.DocDown.PowerPoint.Rendering` relies on it, through CanvasNet.Pptx, to draw a slide's chart from the
values cached in its chart part, and on it carrying no native asset.

### Verification Approach

**CanvasNet.Charts is verified by the DocDown slide-rendering tests that exercise the functionality DocDown uses.**
The fixture appends to the real probe presentation a slide carrying a native clustered column chart whose one series
caches the increasing values 4, 7, and 9, with no embedded workbook. The tests read the rendered pixels and measure
the chart's colored columns, so they prove the chart was drawn from its cached data rather than only that a PNG was
written. No OTS-specific test is written: the DocDown tests already drive the exact path DocDown uses. The
no-native-asset property is evidenced by the inspection of the shipped tool package.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.PowerPoint.Rendering` test run — xUnit v3 under the
.NET SDK, targeting net10.0 and net11.0, across the full CI operating-system matrix — and by the FileAssert package
checks run against the packed tool package.

### Test Scenarios

#### A slide's chart is drawn from its cached data

**Tests**: `SlideRenderer_Render_ChartSlide_DrawsColumnsFromCachedData`,
`DocDownPowerPointRendering_Render_SvgAndChartSlides_RendersGraphicsAndExtractsContent`

The unit test renders the chart slide at 96 DPI and finds exactly three colored columns, each taller than the one
before, matching the three increasing cached values; the slide's only colored shapes are the chart's columns. The
system test runs the full engine with page rendering requested and finds the same three columns on that slide's page
image. Evidence for `DocDown-OTS-CanvasNetCharts`.

#### The shipped package carries it and no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package carries `DemaConsulting.CanvasNet.Charts.dll` in each framework folder and nothing
under `runtimes/`. Evidence for `DocDown-OTS-CanvasNetCharts`.
