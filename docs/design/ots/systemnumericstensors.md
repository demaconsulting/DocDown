## System.Numerics.Tensors

### Purpose

`System.Numerics.Tensors` is the Microsoft .NET library `CanvasNet` 0.3 depends on for vectorized pixel arithmetic.
No DocDown project references it directly and no DocDown code names any of its types: it is shipped transitively with
every DocDown package that references `CanvasNet` — `DemaConsulting.DocDown.Pdf`,
`DemaConsulting.DocDown.Pdf.Rendering`, `DemaConsulting.DocDown.PowerPoint.Rendering`, and
`DemaConsulting.DocDown.Visio.Rendering`. It is recorded as its own OTS item because it is part of what those packages
deliver to consumers. It is MIT licensed, compatible with this repository's MIT license.

### Features Used

None directly. `CanvasNet` uses it internally.

### Integration Pattern

`System.Numerics.Tensors` is not referenced by any DocDown project; NuGet resolves it through `CanvasNet`'s own
dependency (version 10.0.14 or later). It is deliberately not pinned here: it is a Microsoft platform package that
follows the .NET servicing cadence, and `CanvasNet` declares the minimum version it was built against.

**Containment as a risk control.** No DocDown code names a `System.Numerics.Tensors` type, so nothing can leak onto a
public surface.

**Native assets.** None. The package ships a managed `net10.0` library and no `runtimes/` folder; the
`DemaConsulting.DocDown.Pdf` build-output test asserts that no native asset is present.

### Licensing

`System.Numerics.Tensors` is MIT, published by Microsoft as part of .NET.
