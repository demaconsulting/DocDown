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
- `PptxDocument.Render(int slideIndex, float dpi, PptxRenderOptions options)` — rasterizes one slide directly at a
  requested DPI, reading the slide's size in EMUs and scaling by `dpi / 96`, returning a
  `DemaConsulting.CanvasNet.Canvas.Surface`
- `PptxRenderOptions.OnElementSkipped` and `PptxSkippedElement.Exception` / `Feature` — in its default tolerant mode
  (`StrictUnsupportedElements` left `false`), `CanvasNet.Pptx` leaves out a shape-tree element it cannot draw (an
  unsupported feature such as a preset geometry, or malformed data such as an undecodable picture), draws the rest of
  the slide, and reports each left-out element through this callback. `SlideRenderer` reads only the report's
  exception type, to choose a fixed reason (`DescribeOmission`), and its `Feature` code only to ignore the
  `pptx-svg-picture-fallback` report, which says a picture was drawn from its raster fallback and so is not an
  omission. The element's name, shape id, frame, and the exception's message are never read
- `PptxUnsupportedFeatureException` — the exception type `SlideRenderer` recognizes by type alone and maps to the
  fixed reason `the renderer does not support an element on the slide`, whether it is reported for a left-out element
  or thrown for a whole slide. Neither its `Feature` token (for example `pptx-preset-geometry`) nor its message, which
  quotes document values, is ever read, because either can repeat a value the deck chose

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

**Versioning.** The package reference is a plain (minimum) version, kept at the same version as the other
CanvasNet references (see `CanvasNet.Pdf`) by the Dependabot group. No exact pin is used; a version bump is
accepted only when the build and the tests, which exercise the rendering on every run, pass.

**Thread-safety.** `CanvasNet.Pptx` does not document its thread-safety either way. `SlideRenderer`
opens an independent `PptxDocument` and renders to an independent `Surface` per call, with no field
or static mutable state of its own, so there is nothing a lock would need to protect for concurrent
callers using distinct instances.

**Element-level tolerance.** Slide-level failures (a damaged slide part, the group-nesting bound below, an exhausted
resource limit) and cancellation still throw from `Render`; only a single element it cannot draw is skipped. An
element of a layout or master that is skipped is reported on every slide that uses it, which is why the pipeline names
the slides and counts the elements per reason rather than listing elements. An OLE object's preview picture and a
SmartArt diagram's cached drawing are drawn in place of the object they stand for and are not reported.

**Nested group shapes.** The rasterizer opens the original deck, not the copy the Office package guard prepares for
the managed reader, so no DocDown guard limits the nesting it walks. DocDown relies on `CanvasNet.Pptx`'s own bound:
it refuses a slide whose `p:grpSp` group shapes nest more than 100 levels deep with an `InvalidDataException`, whatever
the depth, rather than recursing until the stack is exhausted; a nested slide whose XML is larger can be refused
earlier, while that XML is still being read, with an `InvalidDataException` that calls the slide not well-formed.
`SlideRenderer` lets either exception propagate, and the
per-slide isolation in the page-rendering pipeline turns it into a could-not-be-rasterized note naming the reason,
so one crafted slide costs only its own image. The bound is proven at 5,000 levels by the unit and system tests named
in `DocDown-OTS-CanvasNetPptx-NestedGroupsRefused`; nesting inside an extension list, which the rasterizer ignores,
is not walked at all.

**Containment as a risk control.** `CanvasNet.Pptx` types appear in exactly one source file —
`SlideRenderer.cs` — and in no public signature of the package. A reflection test over the package's
exported types fails the build if any `CanvasNet.Pptx` type reaches the public surface, so a host can
reference the registration seam without those types entering its own compilation.

**Native assets.** None. `CanvasNet.Pptx` and its dependencies — `CanvasNet`, `CanvasNet.Charts`, and
`CanvasNet.Svg`, and through `CanvasNet` the Microsoft `System.Numerics.Tensors` and `DemaConsulting.FileScope` — are
fully managed.
`DemaConsulting.DocDown.PowerPoint.Rendering`'s published output contains no `runtimes/` folder and no `.dll`, `.so`,
or `.dylib` native binary, and the package declares no `<RuntimeIdentifier>`; the inspection of the shipped tool
package (`DocDownTool_Package_CarriesNoNativeAssets`) checks it carries nothing under `runtimes/`.

### Licensing

`CanvasNet.Pptx` is MIT, published by DEMA Consulting. Its dependencies `CanvasNet.Charts` and `CanvasNet.Svg` are also
MIT from the same maintainer — see *CanvasNet.Charts* and *CanvasNet.Svg*. `CanvasNet`, from the same maintainer, is
`MIT`; its fonts are the `DemaConsulting.Fonts` packages — see *CanvasNet* and *Fonts* —
`System.Numerics.Tensors` is `MIT AND BSD-3-Clause` from Microsoft — see *System.Numerics.Tensors* — and
`DemaConsulting.FileScope` is MIT — see *FileScope*.
The only copyleft terms in the graph are the font-scoped terms of OFL-1.1 of the Fonts packages, which allow the fonts
to be redistributed with any software and require only that a modified font stays under OFL-1.1.
