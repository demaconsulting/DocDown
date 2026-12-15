## CanvasNet.Svg Verification

This document provides the verification evidence for the CanvasNet.Svg OTS software item.
Requirements for this OTS item are defined in the CanvasNet.Svg OTS Software Requirements document.

### Required Functionality

CanvasNet.Svg is the managed SVG rendering library CanvasNet.Pptx 0.3 depends on.
`DemaConsulting.DocDown.PowerPoint.Rendering` calls no member of it directly; it must only be present, resolve at
restore/publish time, and carry no native asset.

### Verification Approach

**CanvasNet.Svg is verified by transitive evidence from the `DemaConsulting.DocDown.PowerPoint.Rendering` test
suite.** No type from CanvasNet.Svg is named in this package's code, so there is no direct call site to test. Its
correctness as an SVG renderer is CanvasNet's own concern; this package's only stake in it is that the dependency
resolves and that the package graph as a whole produces a real, decodable slide PNG. No `test/OtsSoftwareTests/`
project is created, because there is no direct call to re-test.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.PowerPoint.Rendering` test run: xUnit v3 under the
.NET SDK, targeting net10.0 and net11.0, across the full CI operating-system matrix.

### Test Scenarios

#### Package resolves and the dependent render path still produces a valid PNG

**Tests**: `DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages`

This end-to-end test renders the embedded probe presentation through the full package graph, including
`CanvasNet.Svg` as a resolved dependency of `CanvasNet.Pptx`, and confirms the result is a valid, decodable PNG.
Evidence for `DocDown-OTS-CanvasNetSvg`.
