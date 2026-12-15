## System.Numerics.Tensors Verification

This document provides the verification evidence for the System.Numerics.Tensors OTS software item.
Requirements for this OTS item are defined in the System.Numerics.Tensors OTS Software Requirements document.

### Required Functionality

System.Numerics.Tensors is the Microsoft library CanvasNet 0.3 depends on. No DocDown code calls it; it must only
resolve as a transitive dependency of CanvasNet, carry no native asset, and let the image decoding and page
rendering built on CanvasNet produce valid images.

### Verification Approach

**System.Numerics.Tensors is verified by transitive evidence from the tests that exercise CanvasNet.** There is no
direct call site, so the evidence is that the packaged output carries no native asset and that every CanvasNet path
DocDown uses — embedded-image decoding and PDF, PowerPoint, and Visio page rendering — still produces a valid,
decodable PNG with the dependency resolved. No `test/OtsSoftwareTests/` project is created.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf`, `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering` test runs: xUnit v3
under the .NET SDK, targeting net10.0 and net11.0, across the CI operating-system matrix.

### Test Scenarios

#### Resolves without native assets

**Tests**: `DocDownPdf_Package_BuildOutput_ContainsNoNativeAssets`

Asserts the `DemaConsulting.DocDown.Pdf` build output, which includes this transitive dependency, contains no
runtime-identifier folder and no unmanaged binary. Evidence for `DocDown-OTS-SystemNumericsTensors`.

#### CanvasNet paths still produce valid images

**Tests**: `PdfImageExtractor_AddImage_FlateImage_SetsDecodedToPngTransformHint`,
`DocDownPdfRendering_Render_GeneratedPdf_ProducesValidPngPages`,
`DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages`,
`DocDownVisioRendering_Render_ProbeDrawing_ProducesValidPngPages`

Each decodes or renders through CanvasNet with this dependency resolved and confirms a valid, decodable PNG of the
expected size. Evidence for `DocDown-OTS-SystemNumericsTensors`.
