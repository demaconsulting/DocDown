## CanvasNet.Svg

### Purpose

`DemaConsulting.CanvasNet.Svg` is the managed SVG rendering library `CanvasNet.Pptx` uses to draw a slide picture
that carries an SVG. Current PowerPoint inserts icons and diagrams as SVG pictures, so a rendered slide is complete
only if such pictures can be drawn. `DemaConsulting.DocDown.PowerPoint.Rendering` does not call it directly or name
any of its types; it is referenced so the dependency resolves at restore and publish time at the same version as the
other CanvasNet packages. It was adopted — indirectly, as part of upgrading `CanvasNet.Pptx` — because it is fully
managed with no native asset and MIT licensed, compatible with this repository's MIT license.

### Features Used

DocDown relies on one behavior, reached through `CanvasNet.Pptx`'s `Render`: drawing the SVG of a slide picture
(`<p:pic>` whose `a:blip` carries an `svgBlip` extension) into the rendered slide. `CanvasNet.Pptx` hands the SVG
to `CanvasNet.Svg` whenever a picture carries one — in preference to the raster fallback the `a:blip` names beside it,
as PowerPoint writes for an inserted SVG — so the slide shows the vector picture the author inserted, sharp at any
DPI, rather than a fixed-resolution copy. DocDown uses `CanvasNet.Pptx`'s default render options, which prefer the
SVG. No member of `CanvasNet.Svg` is called from this package's code.

### Integration Pattern

`CanvasNet.Svg` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.PowerPoint.Rendering`
package so the CanvasNet packages resolve to the same version at restore time, rather than letting NuGet pick
the transitive version through `CanvasNet.Pptx` alone. This mirrors how `CanvasNet.Charts` is referenced.

**Versioning.** A plain (minimum) version, kept at the same version as `CanvasNet.Pptx` and `CanvasNet` by the
Dependabot group, for the same reason. No exact pin is used.

**Containment as a risk control.** No `CanvasNet.Svg` type is named anywhere in this package's code; the reflection
test that fails the build on a CanvasNet type reaching the public surface also covers it.

**Native assets.** None. `CanvasNet.Svg` is fully managed, and its only dependency is `CanvasNet`. The inspection of
the shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`) checks the package carries
`DemaConsulting.CanvasNet.Svg.dll` and nothing under `runtimes/`.

### Licensing

`CanvasNet.Svg` is MIT, published by DEMA Consulting — the same license and maintainer as `CanvasNet.Pptx`. It carries
no third-party data of its own. Its dependency `CanvasNet` is `MIT`; its fonts are the
`DemaConsulting.Fonts` packages — see *CanvasNet* and *Fonts*.
