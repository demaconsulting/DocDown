## CanvasNet.Pptx

### Purpose

`DemaConsulting.CanvasNet.Pptx` is the managed PowerPoint rasterization API
`DemaConsulting.DocDown.PowerPoint.Rendering` is built on. It was chosen because it turns a PPTX slide into pixel data
through a small managed API, is fully managed with no native asset, ships real `net10.0` and `net11.0` assets, and is
MIT licensed, compatible with this repository's MIT license. Adopting it lets this package add slide rendering without
introducing a native, runtime-identifier-specific dependency of its own.

### Features Used

- `DemaConsulting.CanvasNet.Pptx.PptxDocument.Open(Stream)` — opens a PPTX presentation from an
  in-memory stream
- `PptxDocument.SlideCount` — the slide count that drives page-range selection
- `PptxDocument.SlideSize` — the slide width and height in EMUs, read before rendering so the DPI can be
  lowered for a slide whose image would exceed the surface limit
- `PptxDocument.Render(int slideIndex, float dpi)` — rasterizes one slide directly at a requested
  DPI, reading the slide's size in EMUs and scaling by `dpi / 96`, returning a
  `DemaConsulting.CanvasNet.Canvas.Surface`
- `PptxUnsupportedFeatureException.Feature` — the short, stable token (for example `pptx-preset-geometry`)
  that `SlideRenderer.DescribeFailure` names as the reason a slide could not be rasterized, in place of the
  exception's message, which quotes document values

Through `Render`, DocDown also relies on the slide's graphics being drawn: a picture that carries an SVG
is drawn from that SVG through `CanvasNet.Svg`, even when its `a:blip` also names a raster fallback (as
PowerPoint writes an inserted SVG), because the default render options prefer SVG pictures; a picture
without an SVG is drawn from its raster image; a native chart is drawn from its cached data through
`CanvasNet.Charts`. No other `CanvasNet.Pptx` surface is used, and no type from it is named anywhere outside
`SlideRenderer.cs`.

### Integration Pattern

`CanvasNet.Pptx` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.PowerPoint.Rendering`
package. Its usage is confined to `SlideRenderer`: a stateless, per-call open-render-dispose
sequence with no retained configuration and no process-level state of this package's own.

**Version pinning.** The package reference is pinned to an exact version rather than a
floating minimum, for the same reason `DemaConsulting.DocDown.Pdf.Rendering` pins `CanvasNet.Pdf` —
a floating reference could pick up a breaking change between builds.

**Thread-safety.** `CanvasNet.Pptx` does not document its thread-safety either way. `SlideRenderer`
opens an independent `PptxDocument` and renders to an independent `Surface` per call, with no field
or static mutable state of its own, so there is nothing a lock would need to protect for concurrent
callers using distinct instances.

**Containment as a risk control.** `CanvasNet.Pptx` types appear in exactly one source file —
`SlideRenderer.cs` — and in no public signature of the package. A reflection test over the package's
exported types fails the build if any `CanvasNet.Pptx` type reaches the public surface, so a host can
reference the registration seam without those types entering its own compilation.

**Native assets.** None. `CanvasNet.Pptx` and its dependencies — `CanvasNet`, `CanvasNet.Charts`, and
`CanvasNet.Svg`, and through `CanvasNet` the Microsoft `System.Numerics.Tensors` — are fully managed.
`DemaConsulting.DocDown.PowerPoint.Rendering`'s published output contains no `runtimes/` folder and no `.dll`, `.so`,
or `.dylib` native binary, and the package declares no `<RuntimeIdentifier>`; the inspection of the shipped tool
package (`DocDownTool_Package_CarriesNoNativeAssets`) checks it carries nothing under `runtimes/`.

### Licensing

`CanvasNet.Pptx` is MIT, published by DEMA Consulting. Its dependencies `CanvasNet.Charts` and `CanvasNet.Svg` are also
MIT from the same maintainer — see *CanvasNet.Charts* and *CanvasNet.Svg*. `CanvasNet`, from the same maintainer, is
`MIT AND OFL-1.1-RFN AND OFL-1.1-no-RFN`, because it bundles fonts under the SIL Open Font License 1.1 — see
*CanvasNet* — and `System.Numerics.Tensors` is `MIT AND BSD-3-Clause` from Microsoft — see *System.Numerics.Tensors*.
The only copyleft terms in the graph are the font-scoped terms of OFL-1.1, which allow the fonts to be redistributed
with any software and require only that a modified font stays under OFL-1.1.
