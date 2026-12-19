## CanvasNet.Charts

### Purpose

`DemaConsulting.CanvasNet.Charts` is the managed chart-rendering library `CanvasNet.Pptx` uses to draw a slide's
native charts. A slide often carries its numbers as a chart, so a rendered slide is complete only if its charts are
drawn. `DemaConsulting.DocDown.PowerPoint.Rendering` does not call it directly or name any of its types; it is
referenced so the dependency resolves at restore and publish time for the `CanvasNet.Pptx` version this package pins.
It was chosen — indirectly, as part of adopting `CanvasNet.Pptx` — because it is fully managed with no native asset
and MIT licensed, compatible with this repository's MIT license.

### Features Used

DocDown relies on one behavior, reached through `CanvasNet.Pptx`'s `Render`: drawing a slide's native chart (a
`p:graphicFrame` referencing a chart part) from the values cached in the chart part, without the embedded workbook.
No member of `CanvasNet.Charts` is called from this package's code.

### Integration Pattern

`CanvasNet.Charts` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.PowerPoint.Rendering`
package so the four CanvasNet packages (`CanvasNet`, `CanvasNet.Pptx`, `CanvasNet.Charts`, `CanvasNet.Svg`) resolve
to the same pinned version at restore time, rather than letting NuGet pick a potentially mismatched transitive
version of `CanvasNet.Charts` through `CanvasNet.Pptx` alone.

**Version pinning.** Pinned to the same exact version as `CanvasNet.Pptx` and `CanvasNet`, for the same
reproducibility reason: an independently floating transitive reference could desynchronize from the version
`CanvasNet.Pptx` was built and tested against.

**Containment as a risk control.** No `CanvasNet.Charts` type is named anywhere in this package's code, so there is
nothing to contain beyond the package reference itself; the same reflection test that fails the build on a
`CanvasNet.Pptx` or `CanvasNet` type reaching the public surface also covers `CanvasNet.Charts`.

**Native assets.** None. `CanvasNet.Charts` is fully managed, matching `CanvasNet.Pptx` and `CanvasNet`. The
inspection of the shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`) checks the package carries
`DemaConsulting.CanvasNet.Charts.dll` and nothing under `runtimes/`.

### Licensing

`CanvasNet.Charts` is MIT, published by DEMA Consulting — the same license and maintainer as `CanvasNet.Pptx`. It
carries no third-party data of its own. Its dependency `CanvasNet` is `MIT AND OFL-1.1-RFN AND OFL-1.1-no-RFN`, because
it bundles fonts under the SIL Open Font License 1.1 — see *CanvasNet*.
