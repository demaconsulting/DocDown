## CanvasNet.Vsdx

### Purpose

`DemaConsulting.CanvasNet.Vsdx` is the managed Visio rasterization API
`DemaConsulting.DocDown.Visio.Rendering` is built on. It was chosen because it turns a VSDX/VSDM page
into pixel data through a small managed API, is fully managed with no native asset, ships real
`net10.0` and `net11.0` assets, and is
MIT licensed, compatible with this repository's MIT license. Adopting it lets this package add page
rendering without introducing a native, runtime-identifier-specific dependency of its own.

### Features Used

- `DemaConsulting.CanvasNet.Vsdx.VsdxDocument.Open(Stream)` — opens a Visio drawing from an
  in-memory stream
- `VsdxDocument.PageCount` — the page count that drives page-range selection
- `VsdxDocument.GetPageSize(int pageIndex)` — the page's declared width and height in EMUs, read before
  rendering so the DPI can be lowered for a page whose image would exceed the surface limit
- `VsdxDocument.Render(int pageIndex, int dpi, VsdxRenderOptions?)` — rasterizes one page directly at
  a requested DPI, reading the page's size in EMUs and scaling by `dpi / 96`, returning a
  `DemaConsulting.CanvasNet.Canvas.Surface`
- `VsdxUnsupportedFeatureException` — the exception type `PageRenderer.DescribeFailure` recognizes by type alone and
  maps to the fixed reason `the renderer does not support an element on the page` when a page could not be
  rasterized. Neither its `Feature` token nor its message is ever read, because either can repeat a value the drawing
  chose (for example the arrowhead number in `vsdx-arrowhead-13`). CanvasNet.Vsdx throws this exception only when a
  caller opts in to strict rendering, which DocDown does not, so in practice the mapping is a safeguard rather than a
  common reason

**Notable deviation: `dpi` is an `int`, not a `float`.** Unlike `CanvasNet.Pptx.PptxDocument.Render`,
which `DemaConsulting.DocDown.PowerPoint.Rendering` calls with a `float` DPI, CanvasNet.Vsdx's
`Render` overload accepts `dpi` as an `int`. `PageRenderer` passes the caller's DPI through
unchanged rather than casting, so this API deviation is documented rather than silently absorbed.

No other `CanvasNet.Vsdx` surface is used, and no type from it is named anywhere outside
`PageRenderer.cs`.

### Integration Pattern

`CanvasNet.Vsdx` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.Visio.Rendering`
package. Its usage is confined to `PageRenderer`: a stateless, per-call open-render-dispose
sequence with no retained configuration and no process-level state of this package's own.

**Version pinning.** The package reference is pinned to an exact version rather than a
floating minimum, for the same reason `DemaConsulting.DocDown.PowerPoint.Rendering` pins
`CanvasNet.Pptx` — a floating reference could pick up a breaking change between builds.

**No `CanvasNet.Charts`-equivalent dependency.** Unlike `CanvasNet.Pptx`, which depends on
`CanvasNet.Charts` to rasterize embedded charts on a slide, `CanvasNet.Vsdx` has no comparable
dependency: Visio drawings have no embedded chart content to render, so this package's dependency
graph is `CanvasNet.Vsdx` and `CanvasNet` only.

**Thread-safety.** `CanvasNet.Vsdx` does not document its thread-safety either way. `PageRenderer`
opens an independent `VsdxDocument` and renders to an independent `Surface` per call, with no field
or static mutable state of its own, so there is nothing a lock would need to protect for concurrent
callers using distinct instances.

**Nested group shapes.** The rasterizer opens the original drawing, so no DocDown guard limits the nesting it walks.
DocDown relies on `CanvasNet.Vsdx`'s own bounds: it refuses a page whose group shapes nest more than 64 levels deep
with an `InvalidDataException`, and nesting thousands of levels deep is refused while the page's XML is still being
read, with an `InvalidDataException` that calls the page not well-formed, whatever the depth, rather than recursing
until the stack is exhausted. Either way `PageRenderer` lets the exception propagate, and the per-page isolation in the
page-rendering pipeline turns it into a could-not-be-rasterized note naming the reason, while the managed reader still
extracts the page's text. The bounds are proven at 100 and 10,000 levels by the tests named in
`DocDown-OTS-CanvasNetVsdx-NestedGroupsRefused`. A DTD in a page never reaches the rasterizer: the managed reader,
which runs first, refuses the drawing.

**Containment as a risk control.** `CanvasNet.Vsdx` types appear in exactly one source file —
`PageRenderer.cs` — and in no public signature of the package. A reflection test over the package's
exported types fails the build if any `CanvasNet.Vsdx` type reaches the public surface, so a host can
reference the registration seam without those types entering its own compilation.

**Native assets.** None. `CanvasNet.Vsdx` and its one dependency, `CanvasNet`, are fully managed, as are the Microsoft
`System.Numerics.Tensors` package and the `DemaConsulting.FileScope` package `CanvasNet` brings (see
*System.Numerics.Tensors* and *FileScope*).
`DemaConsulting.DocDown.Visio.Rendering`'s published output contains no `runtimes/` folder and no `.dll`, `.so`, or
`.dylib` native binary, and the package declares no `<RuntimeIdentifier>`.

**Known fidelity gaps.** Spline and bezier curve geometry and ellipse shapes have deferred support,
the arrow-style table is incomplete, and theme resolution is simplified — the same category of
rasterization-fidelity gap documented for `CanvasNet.Pptx`. A page relying on one of these features
may rasterize with reduced fidelity rather than with a reported fault.

**`.vsdm` support is untested extrapolation.** `CanvasNet.Vsdx` reads the same Open Packaging
Conventions container for both `.vsdx` and `.vsdm` — the macro-enabled variant differs only in its
content type — so macro-enabled drawings are expected to rasterize identically. This codebase has not
independently verified that expectation against a real `.vsdm` sample.

### Licensing

`CanvasNet.Vsdx` is MIT, published by DEMA Consulting. Its one dependency, `CanvasNet`, from the same maintainer, is
`MIT` since 0.4.0, which moved the fonts into the `DemaConsulting.Fonts` packages — see *CanvasNet* and *Fonts*. The
only copyleft terms in the graph are the font-scoped terms of OFL-1.1 of the Fonts packages, which allow the fonts to be
redistributed with any software and require only that a modified font stays under OFL-1.1.
