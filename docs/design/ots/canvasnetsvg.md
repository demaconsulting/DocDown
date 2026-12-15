## CanvasNet.Svg

### Purpose

`DemaConsulting.CanvasNet.Svg` is the managed SVG rendering library `CanvasNet.Pptx` 0.3 depends on.
`DemaConsulting.DocDown.PowerPoint.Rendering` does not call it directly or name any of its types; it is referenced
only so the dependency resolves at restore and publish time at the same version as the other CanvasNet packages. It
was adopted — indirectly, as part of upgrading `CanvasNet.Pptx` — because it is fully managed with no native asset and
MIT licensed, compatible with this repository's MIT license.

### Features Used

None directly. `DemaConsulting.DocDown.PowerPoint.Rendering` references `CanvasNet.Svg` as a package reference only
to pin its version alongside `CanvasNet.Pptx`, `CanvasNet.Charts`, and `CanvasNet`; no member of `CanvasNet.Svg` is
called from this package's code.

### Integration Pattern

`CanvasNet.Svg` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.PowerPoint.Rendering`
package so the CanvasNet packages resolve to the same pinned version at restore time, rather than letting NuGet pick
the transitive version through `CanvasNet.Pptx` alone. This mirrors how `CanvasNet.Charts` is referenced.

**Version pinning.** Pinned to the same exact version as `CanvasNet.Pptx` and `CanvasNet`, for the same
reproducibility reason.

**Containment as a risk control.** No `CanvasNet.Svg` type is named anywhere in this package's code; the reflection
test that fails the build on a CanvasNet type reaching the public surface also covers it.

**Native assets.** None. `CanvasNet.Svg` is fully managed, and its only dependency is `CanvasNet`.

### Licensing

`CanvasNet.Svg` is MIT, published by DEMA Consulting — the same license and maintainer as `CanvasNet.Pptx` and
`CanvasNet`.
