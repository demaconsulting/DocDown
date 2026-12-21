## CanvasNet.Vsdx Verification

This document provides the verification evidence for the CanvasNet.Vsdx OTS software item.
Requirements for this OTS item are defined in the CanvasNet.Vsdx OTS Software Requirements document.

### Required Functionality

CanvasNet.Vsdx is the managed rasterization API `DemaConsulting.DocDown.Visio.Rendering` is built on.
It must rasterize a Visio page to an in-memory surface at a requested integer DPI through a fully
managed API, with no native asset and no runtime-identifier-specific resolution.

### Verification Approach

**CanvasNet.Vsdx is verified by the DocDown tests that exercise the functionality DocDown uses, in the
`DemaConsulting.DocDown.Visio.Rendering` test suite.** CanvasNet.Vsdx is a runtime library on the critical path of
every rendered Visio page, and the tests named below each drive its managed rasterization API end to end, on net10.0
and net11.0, across the full CI operating-system matrix, since it carries no runtime-identifier-specific asset to limit
where it runs. No OTS-specific test is written: the DocDown tests already drive the exact path DocDown uses.

To avoid overclaiming, the evidence is the specific tests that actually call CanvasNet.Vsdx's
rasterization path — no broader set is cited. Tests that only register the backend, assert the
descriptor, or inspect the public surface are not claimed here, because they execute none of
CanvasNet.Vsdx's code. The no-native-asset property is evidenced by the inspection of the shipped tool package
(`DocDownTool_Package_CarriesNoNativeAssets`, FileAssert, `packages` tag), which carries CanvasNet.Vsdx and checks
nothing is under `runtimes/`.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Visio.Rendering` test run: xUnit v3
under the .NET SDK, targeting net10.0 and net11.0, across the full CI operating-system
matrix, since CanvasNet.Vsdx is fully managed and runs identically on every platform in the matrix.

### Test Scenarios

#### Managed rasterization of a page at a requested DPI

**Tests**: `PageRenderer_Render_SinglePage_ReturnsValidPng`,
`VisioPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePng`,
`DocDownVisioRendering_Render_ProbeDrawing_ProducesValidPngPages`

The first calls CanvasNet.Vsdx's `VsdxDocument.Render` directly through `PageRenderer` and proves it
rasterizes a valid surface for a single page, which `PngCodec.Save` then encodes to a valid PNG. The
second proves the same call path inside a real extraction writes a page PNG. The third proves it end
to end through the engine, producing a valid PNG of plausible dimensions for the requested DPI.
Together they are direct evidence that CanvasNet.Vsdx rasterizes a page at a requested integer DPI
through its managed API, without DocDown naming any CanvasNet.Vsdx type outside `PageRenderer.cs`.
Evidence for `DocDown-OTS-CanvasNetVsdx`.

#### An unsupported drawing construct is refused with a distinct exception type

**Test**: `PageRenderer_DescribeFailure_UnsupportedFeature_UsesFixedPhrase`

Constructs CanvasNet.Vsdx's `VsdxUnsupportedFeatureException` through its feature-carrying constructor, with a
message that quotes a shape name, and proves `PageRenderer.DescribeFailure` recognizes it by its type alone,
describing it as `the renderer does not support an element on the page (VsdxUnsupportedFeatureException)` with neither
the feature token nor the message. CanvasNet.Vsdx throws this exception only when a caller opts in to
strict rendering, which DocDown does not, so the evidence is the exception's own contract rather than a refused
drawing. Evidence for `DocDown-OTS-CanvasNetVsdx-UnsupportedFeatureToken`.

#### A page's declared size is reported and rendered at exactly the size a DPI implies

**Test**: `PageRenderer_Render_AtMaximumDpi_RendersWithinSurfaceLimit`

Proves `VsdxDocument.GetPageSize` reports a 20-by-1-inch page so that the fitted DPI is 409, and that `Render`
at 409 DPI produces exactly 8,180 by 409 pixels, the size `EMUs × dpi / 914,400` implies. Evidence for
`DocDown-OTS-CanvasNetVsdx-PageSize`.

#### A page with deeply nested group shapes is refused, not a crash

**Tests**: `PageRenderer_Render_DeeplyNestedGroupShapes_ThrowsForThatPage`,
`DocDownVisioRendering_Extract_DeeplyNestedGroups_IsProducedWithRasterNote`

The first proves `VsdxDocument.Render` refuses a page whose group shapes nest 100 levels deep (past the group nesting
limit) and 10,000 levels deep (refused while the page's XML is read) with an `InvalidDataException`, and that the
ordinary probe page still renders; the second proves, through the full engine, that the 10,000-level page is reported
as could not be rasterized while its text is still extracted and the extraction is produced. A rasterizer without
these bounds would end the test process with a stack overflow. Evidence for
`DocDown-OTS-CanvasNetVsdx-NestedGroupsRefused`.
