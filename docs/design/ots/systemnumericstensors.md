## System.Numerics.Tensors

### Purpose

`System.Numerics.Tensors` is the Microsoft .NET library `CanvasNet` depends on for vectorized pixel arithmetic.
No DocDown project references it directly and no DocDown code names any of its types: it is used only inside
`CanvasNet` and shipped transitively with every DocDown package that references `CanvasNet` —
`DemaConsulting.DocDown.Pdf`, `DemaConsulting.DocDown.Pdf.Rendering`, `DemaConsulting.DocDown.PowerPoint.Rendering`,
and `DemaConsulting.DocDown.Visio.Rendering`. It is recorded as its own OTS item because it is part of what those
packages deliver to consumers. Its license, `MIT AND BSD-3-Clause` (see *Licensing*), is compatible with this
repository's MIT license.

### Features Used

None directly. DocDown relies on the pixel work `CanvasNet` does with it: decoding embedded PDF images to pixels and
rasterizing PDF pages, PowerPoint slides, and Visio pages.

### Integration Pattern

`System.Numerics.Tensors` is not referenced by any DocDown project; NuGet resolves it through `CanvasNet`'s own
dependency, at the minimum version `CanvasNet` declares or later. It is deliberately not pinned here: it is a Microsoft
platform package that follows the .NET servicing cadence, and `CanvasNet` declares the minimum version it was built
against.

**Containment as a risk control.** No DocDown code names a `System.Numerics.Tensors` type, so nothing can leak onto a
public surface.

**Native assets.** None. The package ships a managed library and no `runtimes/` folder. A library's own build output
does not contain its NuGet dependencies, so the evidence is the inspection of the shipped tool package
(`DocDownTool_Package_CarriesNoNativeAssets`), which carries `System.Numerics.Tensors.dll` in each framework folder
and is checked to carry nothing under `runtimes/`.

### Licensing

`System.Numerics.Tensors` is published by Microsoft as part of .NET, and its concluded license is
`MIT AND BSD-3-Clause`. Its package declares MIT. Part of its vectorized math is based on code from AMD's open source
optimized math library, which is BSD-3-Clause; the package ships that notice in its `THIRD-PARTY-NOTICES.TXT`. Both
licenses are permissive and require only that the notices travel with the package. The same conclusion appears in the
SBOM that `CanvasNet` embeds.
