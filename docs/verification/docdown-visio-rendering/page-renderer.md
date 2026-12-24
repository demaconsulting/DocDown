## PageRenderer Verification Design

This document describes the unit-level verification strategy for `PageRenderer`, the single
rasterization seam over CanvasNet.Vsdx.

### Verification Approach

`PageRenderer` is verified through unit tests in `PageRendererTests.cs` in
`DemaConsulting.DocDown.Visio.Rendering.Tests`, with method names beginning with `PageRenderer_`.

These tests exercise the real rasterizer and PNG encode through CanvasNet.Vsdx and CanvasNet, so they
are also the transitive verification evidence for those OTS items. Thread-safety is verified
observably: several renders driven in parallel must all succeed, which is expected since each call
opens its own document with no shared mutable state in this unit.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Rasterizer**: CanvasNet.Vsdx, CanvasNet, System.Numerics.Tensors, FileScope, and the Fonts packages are fully
  managed and carry no runtime-identifier-specific asset, so the render scenarios exercise the real rasterizer on every
  host
- **Filesystem**: none; the embedded `probe.vsdx` resource is loaded into memory and rendered to
  in-memory PNG bytes
- **Mocking**: none
- **Isolation**: stateless; the static seam is exercised directly

### Acceptance Criteria

Per IEC 62304 §5.5.2, a `PageRenderer` unit test run passes when a single page rasterizes to a
valid PNG of positive dimensions; when a higher DPI produces a strictly larger image; when the
reported page count of the probe drawing matches its real page count; when several parallel
renders all produce valid PNGs; when a null document is rejected at the call, for both
rendering and page counting; when a fault of the rasterizer's own exception type is described by its fixed phrase and
type name with none of its message or feature token, and a fault of any other type is not described; and when a page
beyond the surface limit at the requested DPI is rendered at
the largest whole DPI that fits.

### Test Scenarios

#### A single page rasterizes to a valid PNG

**Test**: `PageRenderer_Render_SinglePage_ReturnsValidPng`

Proves the real CanvasNet.Vsdx raster and CanvasNet PNG encode produce a valid PNG of positive
dimensions. Evidence for `DocDownVisioRendering-PageRenderer-RendersPageToPng`.

#### A higher DPI produces a larger image

**Test**: `PageRenderer_Render_HigherDpi_ProducesLargerImage`

Proves the requested DPI genuinely scales the raster: a higher-DPI render of the same page is
strictly larger in both dimensions than a lower-DPI render. Evidence for
`DocDownVisioRendering-PageRenderer-RendersPageToPng`.

#### The probe drawing reports its real page count

**Test**: `PageRenderer_GetPageCount_ProbeDrawing_ReturnsPageCount`

Proves the page count CanvasNet.Vsdx reports for the embedded probe drawing matches its known
page count. Evidence for `DocDownVisioRendering-PageRenderer-GetsPageCount`.

#### Concurrent renders all succeed

**Test**: `PageRenderer_Render_ConcurrentCalls_AllProduceValidPng`

Proves several renders driven in parallel all produce valid PNGs, the observable proof that opening
an independent `VsdxDocument` per call, with no shared mutable state in this unit, lets concurrent
callers succeed without corrupting one another's output. Evidence for
`DocDownVisioRendering-PageRenderer-ConcurrentCallsDoNotInterfere`.

#### A null document is rejected at the call

**Tests**: `PageRenderer_Render_NullVsdx_Throws`, `PageRenderer_GetPageCount_NullVsdx_Throws`

Prove a null document is rejected up front, for both rendering and page counting, rather than
carried into the rasterization call. Evidence for
`DocDownVisioRendering-PageRenderer-RejectsNullDocument`.

#### A render fault is described by a fixed phrase for its type, or not at all

**Tests**: `PageRenderer_DescribeFailure_UnsupportedFeature_UsesFixedPhrase`,
`PageRenderer_DescribeFailure_ExceptionOfOtherType_ReturnsNull`

Prove a `VsdxUnsupportedFeatureException` whose message quotes a shape name is described as
`the renderer does not support an element on the page (VsdxUnsupportedFeatureException)`, with neither its message
nor its feature token; and that an `InvalidDataException` gets no description, so the pipeline's shared and generic
reasons apply. CanvasNet.Vsdx throws its
unsupported-feature exception only when a caller opts in to strict rendering, which this unit does not, so
the exception is constructed directly. Evidence for `DocDownVisioRendering-PageRenderer-DescribesFailures`
and the CanvasNet.Vsdx OTS requirement `DocDown-OTS-CanvasNetVsdx-UnsupportedFeatureToken`.

#### A page beyond the surface limit is rendered at the largest DPI that fits

**Test**: `PageRenderer_Render_AtMaximumDpi_RendersWithinSurfaceLimit`

Proves the probe drawing with a 20-by-1-inch page, requested at 1200 DPI, is rendered at 409 DPI, 8,180 by 409
pixels, and reports 409 as its DPI. Evidence for `DocDownVisioRendering-PageRenderer-FitsSurfaceLimit` and the
OTS requirements `DocDown-OTS-CanvasNet-SurfaceLimit` and `DocDown-OTS-CanvasNetVsdx-PageSize`.

#### A page with deeply nested group shapes fails as an exception for that page

**Test**: `PageRenderer_Render_DeeplyNestedGroupShapes_ThrowsForThatPage`

Proves the probe drawing with group shapes nested 100 and 10,000 levels deep on its page raises an
`InvalidDataException` when the page is rendered, rather than exhausting the stack, and that the ordinary probe page
still renders to a valid PNG. Evidence for `DocDownVisioRendering-PageRenderer-ContainsNestedGroups` and the
CanvasNet.Vsdx OTS requirement `DocDown-OTS-CanvasNetVsdx-NestedGroupsRefused`.
