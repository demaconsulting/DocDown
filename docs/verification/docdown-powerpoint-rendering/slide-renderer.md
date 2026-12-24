## SlideRenderer Verification Design

This document describes the unit-level verification strategy for `SlideRenderer`, the single
rasterization seam over CanvasNet.Pptx.

### Verification Approach

`SlideRenderer` is verified through unit tests in `SlideRendererTests.cs` in
`DemaConsulting.DocDown.PowerPoint.Rendering.Tests`, with method names beginning with
`SlideRenderer_`.

These tests exercise the real rasterizer and PNG encode through CanvasNet.Pptx and CanvasNet, so they
are also the transitive verification evidence for those OTS items. Thread-safety is verified
observably: several renders driven in parallel must all succeed, which is expected since each call
opens its own document with no shared mutable state in this unit.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Rasterizer**: CanvasNet.Pptx, CanvasNet.Charts, CanvasNet.Svg, CanvasNet, System.Numerics.Tensors, FileScope, and
  the Fonts packages are fully managed and carry no runtime-identifier-specific asset, so the render scenarios exercise
  the real rasterizer on every host
- **Filesystem**: none; the embedded `probe.pptx` resource is loaded into memory, with graphics slides
  appended in memory for the graphics scenarios, and rendered to in-memory PNG bytes
- **Pixel reading**: the graphics scenarios decode the rendered PNG through CanvasNet's own PNG codec
  and assert coarse facts — how many pixels are a given color, how tall the colored columns are — that
  do not depend on antialiasing details
- **Mocking**: none
- **Isolation**: stateless; the static seam is exercised directly

### Acceptance Criteria

Per IEC 62304 §5.5.2, a `SlideRenderer` unit test run passes when a single slide rasterizes to a valid PNG of positive
dimensions; when a higher DPI produces a strictly larger image; when a picture that carries only an SVG is drawn from
the SVG, a picture that carries an SVG and a raster fallback is drawn from the SVG with none of the fallback showing,
and a native chart is drawn as one column per cached value, rising as the values do; when the reported slide count of
the probe presentation matches its real slide count; when several parallel renders all produce valid PNGs; when a
null document is rejected at the call, for both rendering and slide counting; when a fault of one of the rasterizer's
own exception types is described by its fixed phrase and type name with none of its message or feature token, and a
fault of any other type is not described; and when a slide beyond the surface
limit at the requested DPI is rendered at the largest whole DPI that fits.

### Test Scenarios

#### A single slide rasterizes to a valid PNG

**Test**: `SlideRenderer_Render_SingleSlide_ReturnsValidPng`

Proves the real CanvasNet.Pptx raster and CanvasNet PNG encode produce a valid PNG of positive
dimensions. Evidence for `DocDownPowerPointRendering-SlideRenderer-RendersSlideToPng`.

#### A picture that carries only an SVG is drawn from the SVG

**Test**: `SlideRenderer_Render_SvgOnlyPicture_DrawsTheSvgGraphic`

The picture's `a:blip` names no raster image and carries a blue SVG square in an `svgBlip`
extension. Proves the four-inch picture area of the slide rendered at 96 DPI is filled with that blue,
which nothing else on the slide supplies, so the SVG itself was drawn. Evidence for
`DocDownPowerPointRendering-SlideRenderer-DrawsPicturesAndCharts` and `DocDown-OTS-CanvasNetSvg`.

#### A picture with an SVG and a raster fallback is drawn from the SVG

**Test**: `SlideRenderer_Render_SvgPictureWithRasterFallback_DrawsTheSvgNotTheFallback`

The picture is shaped as PowerPoint writes an inserted SVG: a red PNG fallback named by the `a:blip`
and a deliberately different blue SVG in its `svgBlip` extension. Proves the four-inch picture area
of the slide rendered at 96 DPI is filled with the SVG's blue and that not one red pixel appears, so
the SVG was drawn and the fallback was not. Evidence for
`DocDownPowerPointRendering-SlideRenderer-DrawsPicturesAndCharts`, `DocDown-OTS-CanvasNetSvg`, and
`DocDown-OTS-CanvasNetPptx`.

#### A native chart is drawn from its cached data

**Test**: `SlideRenderer_Render_ChartSlide_DrawsColumnsFromCachedData`

The chart's one series caches the values 4, 7, and 9, and the chart part carries no embedded workbook.
Proves the slide rendered at 96 DPI carries exactly three colored columns, each taller than the one
before, so the chart was drawn from its cached data. Evidence for
`DocDownPowerPointRendering-SlideRenderer-DrawsPicturesAndCharts` and `DocDown-OTS-CanvasNetCharts`.

#### A higher DPI produces a larger image

**Test**: `SlideRenderer_Render_HigherDpi_ProducesLargerImage`

Proves the requested DPI genuinely scales the raster: a higher-DPI render of the same slide is
strictly larger in both dimensions than a lower-DPI render. Evidence for
`DocDownPowerPointRendering-SlideRenderer-RendersSlideToPng`.

#### The probe presentation reports its real slide count

**Test**: `SlideRenderer_GetSlideCount_ProbePresentation_ReturnsSlideCount`

Proves the slide count CanvasNet.Pptx reports for the embedded probe presentation matches its known
slide count. Evidence for `DocDownPowerPointRendering-SlideRenderer-GetsSlideCount`.

#### Concurrent renders all succeed

**Test**: `SlideRenderer_Render_ConcurrentCalls_AllProduceValidPng`

Proves several renders driven in parallel all produce valid PNGs, the observable proof that opening
an independent `PptxDocument` per call, with no shared mutable state in this unit, lets concurrent
callers succeed without corrupting one another's output. Evidence for
`DocDownPowerPointRendering-SlideRenderer-ConcurrentCallsDoNotInterfere`.

#### A null document is rejected at the call

**Tests**: `SlideRenderer_Render_NullPptx_Throws`, `SlideRenderer_GetSlideCount_NullPptx_Throws`

Prove a null document is rejected up front, for both rendering and slide counting, rather than
carried into the rasterization call. Evidence for
`DocDownPowerPointRendering-SlideRenderer-RejectsNullDocument`.

#### A render fault is described by a fixed phrase for its type, or not at all

**Tests**: `SlideRenderer_DescribeFailure_UnsupportedFeature_UsesFixedPhrase`,
`SlideRenderer_DescribeFailure_ExceptionOfOtherType_ReturnsNull`

Prove that a `PptxUnsupportedFeatureException` whose message quotes a preset name is described as `the renderer
does not support an element on the slide (PptxUnsupportedFeatureException)`, without the quoted name; and that an
`InvalidDataException` gets no description, so the pipeline's shared and generic reasons apply. CanvasNet.Pptx now
leaves an unsupported element out instead of throwing for it, so the exception is constructed directly. Evidence for
`DocDownPowerPointRendering-SlideRenderer-DescribesFailures`.

#### An element the rasterizer leaves out is reported by a fixed reason, and the slide still renders

**Tests**: `SlideRenderer_Render_UnsupportedPresetGeometry_RendersSlideAndReportsOmission`,
`SlideRenderer_Render_FullyDrawnSlide_ReportsNoOmission`,
`SlideRenderer_DescribeOmission_InvalidData_UsesFixedPhrase`,
`SlideRenderer_DescribeOmission_OtherType_UsesGenericPhrase`

Prove that a real slide carrying an unsupported preset geometry renders to a valid PNG and reports exactly one
omission, `the renderer does not support an element on the slide (PptxUnsupportedFeatureException)`, with neither the
preset name nor the feature code; that a slide whose every element is drawn reports none; and that the reason for an
element left out for malformed data is `the renderer could not read an element's data (InvalidDataException)` and for
any other type `the renderer could not draw an element ({ExceptionTypeName})`, never the message. Evidence for
`DocDownPowerPointRendering-SlideRenderer-ReportsOmittedElements` and the CanvasNet.Pptx OTS requirements
`DocDown-OTS-CanvasNetPptx-SkipsUnsupportedElements` and `DocDown-OTS-CanvasNetPptx-UnsupportedFeatureToken`.

#### A slide beyond the surface limit is rendered at the largest DPI that fits

**Test**: `SlideRenderer_Render_AtMaximumDpi_RendersWithinSurfaceLimit`

Proves the probe deck with a 20-by-1-inch slide size, requested at 1200 DPI, is rendered at 409 DPI, 8,180 by
409 pixels, and reports 409 as its DPI. Evidence for `DocDownPowerPointRendering-SlideRenderer-FitsSurfaceLimit`
and the OTS requirements `DocDown-OTS-CanvasNet-SurfaceLimit` and `DocDown-OTS-CanvasNetPptx-SlideSize`.

#### A slide with deeply nested group shapes fails as an exception for that slide alone

**Test**: `SlideRenderer_Render_DeeplyNestedGroupShapes_ThrowsForThatSlideOnly`

Proves the probe deck with a slide whose group shapes nest 5,000 levels deep in the shape tree raises an
`InvalidDataException` naming the nesting when that slide is rendered, rather than exhausting the stack, and that slide
1 of the same deck still renders to a valid PNG. Evidence for
`DocDownPowerPointRendering-SlideRenderer-ContainsNestedGroups` and the CanvasNet.Pptx OTS requirement
`DocDown-OTS-CanvasNetPptx-NestedGroupsRefused`.
