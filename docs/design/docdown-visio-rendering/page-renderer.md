## PageRenderer

![DemaConsulting.DocDown.Visio.Rendering Structure](DocDownVisioRenderingView.svg)

### Purpose

`PageRenderer` is the single rasterization seam of this package. Its responsibility is to rasterize
one Visio page to a PNG through `DemaConsulting.CanvasNet.Vsdx` — a fully managed Visio
rendering stack — and `DemaConsulting.CanvasNet`'s `PngCodec` for the PNG encode.

Confining every CanvasNet.Vsdx/CanvasNet call to this one unit is what keeps the rest of the package,
and the rest of DocDown, free of a dependency on either package's types.

### Data Model

`PageRenderer` is an `internal static class` with no instance or shared mutable state: each call
opens its own `VsdxDocument`, renders into its own `Surface`, and disposes both before returning.

### Key Methods

- **`Render(byte[] vsdx, int pageIndexZeroBased, int dpi)`** — opens a `VsdxDocument` over the supplied bytes, reads the
  page's declared size (EMUs) through `GetPageSize` and passes it in inches with the requested DPI and
  `Surface.MaxDimension` (8,192) to the shared pipeline's `FitDpi`, which returns the requested DPI or, for a page that
  would otherwise be wider or taller than the surface limit, the largest whole DPI that fits. It then renders the
  requested page at that DPI through `VsdxDocument.Render(int pageIndex, int dpi, VsdxRenderOptions?)`, which reads the
  page's size in EMUs, scales by `dpi / 96`, and rounds to the nearest pixel, preserving the page's aspect ratio. The
  resulting `Surface` is encoded to PNG bytes with `PngCodec.Save`, and a `RenderedPage` of the PNG bytes and the DPI
  used is returned. Rejects a null document up front. The DPI overload deliberately accepts `dpi` as an `int`, not a
  `float`, unlike `CanvasNet.Pptx.PptxDocument`'s own float-DPI overload used by
  `DemaConsulting.DocDown.PowerPoint.Rendering`'s `SlideRenderer` — this is a documented API deviation in
  CanvasNet.Vsdx, passed through unchanged here rather than cast. Any fault during open, render, or encode surfaces as a
  thrown exception the caller isolates per page.
- **`GetPageCount(byte[] vsdx)`** — opens a `VsdxDocument` over the supplied bytes and returns its
  `PageCount`. Rejects a null document up front. Kept here rather than in the caller so this type
  stays the package's single rasterization seam: the count comes from the same component that will
  rasterize the pages.
- **`DescribeFailure(Exception exception)`** — describes a fault `Render` threw by a fixed phrase for the rasterizer's
  own exception type, anywhere in the exception chain, outermost first: `VsdxUnsupportedFeatureException` (an
  unsupported drawing construct, thrown only when a caller opts in to strict rendering, which this unit does not)
  reads `the renderer does not support an element on the page`. Returns `{phrase} ({ExceptionTypeName})`, such as
  `the renderer does not support an element on the page (VsdxUnsupportedFeatureException)`, or `null` for any other
  type, including CanvasNet's shared image exceptions, which the shared pipeline describes itself. No message,
  `Feature` token, or code the exception carries is ever read, because each can repeat a value the drawing chose (for
  example the arrowhead number in `vsdx-arrowhead-13`). The chain walk is the shared pipeline's `DescribeByType`.

### Error Handling

`Render` and `GetPageCount` deliberately do not catch: they let any fault from opening, rendering, or
encoding propagate so the extractor can isolate it per page and turn it into a plain note. That includes a page whose
group shapes nest too deeply, which CanvasNet.Vsdx refuses with an `InvalidDataException` rather than exhausting the
stack (see *CanvasNet.Vsdx*), so a pathological page fails as an exception for that page alone.

### Dependencies

- **CanvasNet.Vsdx** (OTS) — `VsdxDocument.Open`, `PageCount`, and `Render`, which rasterize the page into a `Surface`,
  `GetPageSize`, used to fit the DPI, and the `VsdxUnsupportedFeatureException` type. See *CanvasNet.Vsdx* under the
  OTS integration design.
- **CanvasNet** (OTS) — `PngCodec.Save`, which encodes the rendered `Surface` to PNG bytes, and
  `Surface.MaxDimension`, the surface limit the DPI is fitted to. See
  *CanvasNet* under the OTS integration design.
- **PageRenderingPipeline** (linked source, `src/Shared/PageRendering/PageRenderingPipeline.cs`) —
  `DescribeByType`, the shared exception-chain walk `DescribeFailure` delegates to, and
  `FitDpi` and `RenderedPage`, which `Render` uses to fit the DPI. See
  *PdfPageRenderingExtractor Design*, which describes the pipeline.
- **System.Numerics.Tensors** (OTS, transitive) — used internally by CanvasNet's pixel processing and
  shipped through CanvasNet; this unit names no type from it. See *System.Numerics.Tensors* under the
  OTS integration design.
- **FileScope** (OTS, transitive) — shipped through CanvasNet, whose opening of linked files is built on it;
  this unit names no type from it and hands CanvasNet only in-memory bytes, so it never causes a file
  access through it. See *FileScope* under the OTS integration design.
- **Fonts** (OTS, transitive) — the Liberation, Noto, and Montserrat font packages CanvasNet draws the text of a
  rendered page with, shipped through CanvasNet; this unit names no type from them and never selects a font. See
  *Fonts* under the OTS integration design.

Unlike `DemaConsulting.DocDown.PowerPoint.Rendering`'s `SlideRenderer`, this unit has no
`CanvasNet.Charts`-equivalent dependency to carry, since CanvasNet.Vsdx has no chart-rasterization
dependency of its own.

### Callers

`VisioPageRenderingExtractor`, per page during an extraction, during its page-count lookup, once during its self-test,
and (through the pipeline) once per render fault to describe it. Nothing outside this package calls it.
