## CanvasNet.Pptx Verification

This document provides the verification evidence for the CanvasNet.Pptx OTS software item.
Requirements for this OTS item are defined in the CanvasNet.Pptx OTS Software Requirements document.

### Required Functionality

CanvasNet.Pptx is the managed rasterization API `DemaConsulting.DocDown.PowerPoint.Rendering` is built on. It must
rasterize a PowerPoint slide, including its pictures and charts, to an in-memory surface at a requested DPI through a
fully managed API, with no native asset and no runtime-identifier-specific resolution.

### Verification Approach

**CanvasNet.Pptx is verified by the DocDown tests that exercise the functionality DocDown uses, in the
`DemaConsulting.DocDown.PowerPoint.Rendering` test suite.** CanvasNet.Pptx is a runtime library on the critical path
of every rendered slide, and the tests named below each drive its managed rasterization API end to end, on net10.0
and net11.0, across the full CI operating-system matrix, since it carries no runtime-identifier-specific asset to
limit where it runs. No OTS-specific test is written: the DocDown tests already drive the exact path DocDown uses.

To avoid overclaiming, the evidence is the specific tests that actually call CanvasNet.Pptx's
rasterization path — no broader set is cited. Tests that only register the backend, assert the
descriptor, or inspect the public surface are not claimed here, because they execute none of
CanvasNet.Pptx's code. The no-native-asset property is evidenced by the inspection of the shipped tool package.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.PowerPoint.Rendering` test run: xUnit v3 under the
.NET SDK, targeting net10.0 and net11.0, across the full CI operating-system matrix, since
CanvasNet.Pptx is fully managed and runs identically on every platform in the matrix.

### Test Scenarios

#### Managed rasterization of a slide at a requested DPI

**Tests**: `SlideRenderer_Render_SingleSlide_ReturnsValidPng`,
`PowerPointPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePngs`,
`DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages`

The first calls CanvasNet.Pptx's `PptxDocument.Render` directly through `SlideRenderer` and proves it
rasterizes a valid surface for a single slide, which `PngCodec.Save` then encodes to a valid PNG. The
second proves the same call path inside a real extraction writes a slide PNG. The third proves it end
to end through the engine, producing a valid PNG of plausible dimensions for the requested DPI.
Together they are direct evidence that CanvasNet.Pptx rasterizes a slide at a requested DPI through
its managed API, without DocDown naming any CanvasNet.Pptx type outside `SlideRenderer.cs`. Evidence
for `DocDown-OTS-CanvasNetPptx`.

#### A slide's pictures and charts are drawn

**Tests**: `SlideRenderer_Render_SvgPictureWithRasterFallback_DrawsTheSvgNotTheFallback`,
`DocDownPowerPointRendering_Render_SvgAndChartSlides_RendersGraphicsAndExtractsContent`

The first renders a picture shaped as PowerPoint writes an inserted SVG — a red raster fallback plus a blue SVG in an
`svgBlip` extension — and finds the picture drawn from its SVG with none of the fallback's red, as CanvasNet.Pptx does
by default for a picture that carries an SVG. The second runs the full engine over the probe presentation with an
Office-shaped SVG picture, an SVG-only picture, and a native chart appended, and finds each slide's graphic on its page
image. Evidence for `DocDown-OTS-CanvasNetPptx`.

#### An element it cannot draw is left out, reported with a distinct exception type, and the slide still renders

**Tests**: `SlideRenderer_Render_UnsupportedPresetGeometry_RendersSlideAndReportsOmission`,
`DocDownPowerPointRendering_Extract_UnsupportedSlideContent_RendersSlideAndNotesOmission`

Both render a real slide carrying a `smileyFace` preset geometry, which CanvasNet.Pptx does not draw. The first
proves `Render` returns the slide image and reports the element through `OnElementSkipped` with a
`PptxUnsupportedFeatureException`, recognized by its type and described as `the renderer does not support an element
on the slide (PptxUnsupportedFeatureException)`; the second proves, through the full engine, that every slide image
is written and that fixed reason, and neither the quoted preset name nor the feature token, becomes the reason in the
slide's omission note. Evidence for `DocDown-OTS-CanvasNetPptx-SkipsUnsupportedElements` and
`DocDown-OTS-CanvasNetPptx-UnsupportedFeatureToken`.

#### The slide size is reported and rendered at exactly the size a DPI implies

**Test**: `SlideRenderer_Render_AtMaximumDpi_RendersWithinSurfaceLimit`

Proves `PptxDocument.SlideSize` reports a 20-by-1-inch slide so that the fitted DPI is 409, and that `Render`
at 409 DPI produces exactly 8,180 by 409 pixels, the size `EMUs × dpi / 914,400` implies. Evidence for
`DocDown-OTS-CanvasNetPptx-SlideSize`.

#### The shipped package carries no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package, which carries CanvasNet.Pptx and its dependencies, has nothing under `runtimes/`.
Evidence for `DocDown-OTS-CanvasNetPptx`.

#### A slide with deeply nested group shapes is refused, not a crash

**Tests**: `SlideRenderer_Render_DeeplyNestedGroupShapes_ThrowsForThatSlideOnly`,
`DocDownPowerPointRendering_Extract_DeeplyNestedGroupSlide_IsProducedWithRasterNote`

The first proves `PptxDocument.Render` refuses a slide whose `p:grpSp` group shapes nest 5,000 levels deep directly in
the shape tree with an `InvalidDataException` naming the nesting, and that an ordinary slide of the same deck still
renders; the second proves, through the full engine, that the slide is reported as could not be rasterized while the
other slides render and the extraction is produced. A rasterizer without the bound would end the test process with a
stack overflow. Evidence for `DocDown-OTS-CanvasNetPptx-NestedGroupsRefused`.
