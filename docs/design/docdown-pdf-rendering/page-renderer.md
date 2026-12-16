## PageRenderer

![DemaConsulting.DocDown.Pdf.Rendering Structure](DocDownPdfRenderingView.svg)

### Purpose

`PageRenderer` is the single rasterization seam of this package. Its responsibility is to rasterize
one PDF page to a PNG through `DemaConsulting.CanvasNet.Pdf` — a fully-managed PDF rendering stack —
over a document opened with `DemaConsulting.PdfKit.Core`, and `DemaConsulting.CanvasNet`'s `PngCodec`
for the PNG encode.

Confining every CanvasNet.Pdf/CanvasNet/PdfKit call of this package to this one unit is what keeps the
rest of the package, and the rest of DocDown, free of a dependency on those packages' types.

### Data Model

`PageRenderer` is an `internal static class` with no instance or shared mutable state: each call
opens its own PdfKit document and CanvasNet.Pdf wrapper, renders into its own `Surface`, and disposes
all of them before returning.

### Key Methods

- **`Render(byte[] pdf, int pageIndexZeroBased, int dpi)`** — opens the bytes with
  `PdfKit.PdfDocument.Open`, wraps that document with CanvasNet.Pdf's non-owning
  `PdfDocument.Open(PdfKit.PdfDocument)`, renders the requested page at the requested DPI through the
  `Render(pageIndex, dpi)` overload (which computes pixel width/height from the page's crop-box size,
  clipped to its media box, using the standard `pixels = points * dpi / 72` conversion, so the
  raster is the page's visible area), and encodes
  the resulting `Surface` to PNG bytes with `PngCodec.Save`. Rejects a null document up front. Any
  fault during open, render, or encode surfaces as a thrown exception the caller isolates per page.
- **`GetPageCount(byte[] pdf)`** — opens the bytes with `PdfKit.PdfDocument.Open` and returns its `PageCount`. The count
  comes from PdfKit rather than from CanvasNet.Pdf because CanvasNet.Pdf refuses a document with no usable page (its
  stable `pdf-no-pages` code), whereas a valid zero-page document is an ordinary input whose page count is zero. Rejects
  a null document up front.

The renderer still opens the document once per call rather than sharing the document the delegated
`DemaConsulting.DocDown.Pdf` extraction opened: the shared page-rendering pipeline (the
`src/Shared/PageRendering/PageRenderingPipeline.cs` source linked into each rendering package) passes document
bytes, not parsed documents, and it serves the PowerPoint and Visio renderers too. Sharing the open
document would be a change to that pipeline, not to this unit.

### Error Handling

`Render` and `GetPageCount` deliberately do not catch: they let any fault from opening, rendering, or
encoding propagate so the extractor can isolate it per page and turn it into a plain note.
CanvasNet.Pdf fails closed — throws — for a document it cannot open, a wrong or missing
password, an exhausted resource limit, or a document with no usable page.

### Dependencies

- **PdfKit.Core** (OTS) — `PdfDocument.Open(byte[], string?)` and `PageCount`. See *PdfKit.Core*
  under the OTS integration design.
- **CanvasNet.Pdf** (OTS) — `PdfDocument.Open(PdfKit.PdfDocument)` and `Render`, which rasterize the
  page into a `Surface` (`Render` reads the page's size internally; this unit does not call
  `GetPageInfo` itself). See *CanvasNet.Pdf* under the OTS integration design.
- **CanvasNet** (OTS) — `PngCodec.Save`, which encodes the rendered `Surface` to PNG bytes. See
  *CanvasNet* under the OTS integration design.
- **System.Numerics.Tensors** (OTS, transitive) — used internally by CanvasNet's pixel processing and
  shipped through CanvasNet; this unit names no type from it. See *System.Numerics.Tensors* under the
  OTS integration design.

### Callers

`PdfPageRenderingExtractor`, per page during an extraction, during its page-count lookup, and once
during its self-test. Nothing outside this package calls it.
