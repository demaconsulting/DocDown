## PageRenderer

![DemaConsulting.DocDown.Pdf.Rendering Structure](DocDownPdfRenderingView.svg)

### Purpose

`PageRenderer` is the single rasterization seam of this package. Its responsibility is to rasterize
one PDF page to a PNG through `DemaConsulting.CanvasNet.Pdf` — a fully managed PDF rendering stack —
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
  `PdfKit.PdfDocument.Open`, checks the page's color spaces (see *Color-space check* below) and throws
  `UnrenderablePageException` when they are refused, then wraps that document with CanvasNet.Pdf's non-owning
  `PdfDocument.Open(PdfKit.PdfDocument)`, reads the page's displayed size in points through
  `GetPageInfo`, and passes it in inches with the requested DPI and `Surface.MaxDimension` (8,192) to the
  shared pipeline's `FitDpi`, which returns the requested DPI or, for a page that would otherwise be wider
  or taller than the surface limit, the largest whole DPI that fits. `GetPageInfo` already applies CanvasNet.Pdf's
  page-box fallbacks — US Letter for a missing, invalid, or empty media box, and the media box for a crop box that is
  empty or does not overlap it — so the reported size always has an area, and `FitDpi`'s zero-size refusal
  (`UnrenderablePageException`) is only a defensive backstop. It then renders the page at that DPI through the
  `Render(pageIndex, dpi)` overload (which computes pixel width/height from the page's crop-box size,
  clipped to its media box, using the standard `pixels = points * dpi / 72` conversion, so the
  raster is the page's visible area), and encodes
  the resulting `Surface` to PNG bytes with `PngCodec.Save`, returning a `RenderedPage` of the PNG bytes and
  the DPI used. Rejects a null document up front. The fit happens inside the one document open, so no page
  is parsed twice. Any
  fault during open, render, or encode surfaces as a thrown exception the caller isolates per page.
- **`GetPageCount(byte[] pdf)`** — opens the bytes with `PdfKit.PdfDocument.Open` and returns its `PageCount`. The count
  comes from PdfKit rather than from CanvasNet.Pdf because CanvasNet.Pdf refuses a document with no usable page (its
  stable `pdf-no-pages` code), whereas a valid zero-page document is an ordinary input whose page count is zero. Rejects
  a null document up front.
- **`DescribeFailure(Exception exception)`** — describes a fault `Render` threw by a fixed phrase for one of the
  rasterizer's own exception types, anywhere in the exception chain, outermost first: PdfKit's
  `PdfUnsupportedFeatureException` reads `the renderer does not support an element on the page`; PdfKit's
  `PdfFormatException` reads `the renderer could not read the page's data`; CanvasNet.Pdf's public
  `PdfRenderLimitException`, matched by its type (CanvasNet.Pdf throws it as the inner exception of an
  `InvalidDataException`, which the chain walk reaches), reads `the page exceeds the renderer's resource budget`; and
  its `PdfImageTooLargeException`, which is not public and so is matched by its type name, reads `an image on the page
  exceeds the renderer's size limit`. Returns `{phrase} ({ExceptionTypeName})`, such as `the renderer could not read
  the page's data (PdfFormatException)`, or `null` for any other type, including CanvasNet's shared image exceptions,
  which the shared pipeline describes itself. No message, `Feature` token, or `Code` the exception carries is ever
  read, because each can repeat a value the document chose. The chain walk is the shared pipeline's `DescribeByType`,
  so the three renderers apply one rule; this unit supplies only the phrases for its rasterizer's types.

**Color-space check.** Before the page reaches CanvasNet.Pdf, `Render` calls the shared linked source
`PdfColorSpaceGuard.Inspect(PdfPage, resolver)` (`src/Shared/Pdf/PdfColorSpaceGuard.cs`, also compiled into
`DemaConsulting.DocDown.Pdf`; its color-space walk is described under *PdfImageExtractor Design*, *Color-space
check*). The page walk covers every color space the rasterizer can resolve for the page: the page's `/Group /CS`,
and, for each resource dictionary reachable from the page — visited once each, iteratively, so deep form nesting
cannot exhaust the stack — its named `/ColorSpace` entries, its image XObjects' color spaces and soft masks' color
spaces, its form XObjects' `/Group /CS` and own resources, its tiling patterns' resources and shading patterns'
shadings, its `/Shading` entries, its graphics states' soft-mask groups (`/SMask /G`), and its Type 3 fonts'
resources. Annotation appearances are not walked, because the rasterizer does not draw them. A page that fills in a
self-referencing named space with no image at all (`/CS0 cs 1 sc … f`) is therefore refused.

Every object the walk keeps track of is identified by its object identity (`PdfObjectId`) when stored as a
reference, and by instance only when stored directly, because resolving the same reference again can yield a new
instance; a resource dictionary is visited once per such identity, so forms whose resources name one another in a
loop end the walk. A resource context — what a color-space name resolves through — is identified by the resources'
`/ColorSpace` dictionary, and each image, form, tiling pattern, and soft-mask group is walked once per context it
resolves in (a form's and a soft-mask group's own resources, or the naming context when it has none; a tiling
pattern's own resources), so an image reused from a form whose `/CS0` resolves differently from the page's is
checked there too. As a backstop the walk counts every resource dictionary, resource entry, and color-space value it
visits and stops with `TooComplex` once it reaches `MaxNodesVisited` (1,000,000), so a crafted fan-out (for example
1,000 forms that each name the same 1,000 images from a resource context of their own) fails closed instead of
costing unbounded work; real pages visit a few thousand nodes.

A `Cycle` finding throws `UnrenderablePageException` with the predicate `has a color space that refers to itself`
(`CyclicColorSpacePredicate`), a `TooDeep` finding with `has color spaces nested more than 8 levels deep`
(`DeepColorSpacePredicate`, built from `MaxColorSpaceNesting`), and a `TooComplex` finding with `has more color-space
resources than DocDown checks safely` (`ComplexColorSpacePredicate`), so the pipeline's note reads, for example,
`Page 1 could not be rasterized: the page has a color space that refers to itself.` and the other pages still render.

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

- **PdfKit.Core** (OTS) — `PdfDocument.Open(byte[], string?)`, `PageCount`, and `Pages`, the object model the
  color-space check reads (`PdfPage.Resources` and `Dictionary`, `PdfDocument.Resolve`, `PdfDictionary`, `PdfArray`,
  `PdfStream`, `PdfReference.Id`), and the `PdfUnsupportedFeatureException`
  and `PdfFormatException` types `DescribeFailure` recognizes. See *PdfKit.Core*
  under the OTS integration design.
- **CanvasNet.Pdf** (OTS) — `PdfDocument.Open(PdfKit.PdfDocument)`, `GetPageInfo` (the page's displayed size in points,
  used to fit the DPI), and `Render`, which rasterize the page into a `Surface`, and the `PdfRenderLimitException` type
  `DescribeFailure` recognizes. See *CanvasNet.Pdf* under the OTS
  integration design.
- **CanvasNet** (OTS) — `PngCodec.Save`, which encodes the rendered `Surface` to PNG bytes, and
  `Surface.MaxDimension`, the surface limit the DPI is fitted to. See
  *CanvasNet* under the OTS integration design.
- **PageRenderingPipeline** (linked source, `src/Shared/PageRendering/PageRenderingPipeline.cs`) —
  `DescribeByType`, the shared exception-chain walk `DescribeFailure` delegates to, and
  `FitDpi`, `RenderedPage`, and `UnrenderablePageException`, which `Render` uses to fit the DPI. See
  *PdfPageRenderingExtractor Design*, which describes the pipeline.
- **PdfColorSpaceGuard** (linked source, `src/Shared/Pdf/PdfColorSpaceGuard.cs`) — `Inspect(PdfPage, resolver)`,
  `ColorSpaceFinding`, `MaxColorSpaceNesting`, and `MaxNodesVisited`, which the color-space check uses.
- **System.Numerics.Tensors** (OTS, transitive) — used internally by CanvasNet's pixel processing and
  shipped through CanvasNet; this unit names no type from it. See *System.Numerics.Tensors* under the
  OTS integration design.
- **FileScope** (OTS, transitive) — shipped through CanvasNet, whose opening of linked files is built on it;
  this unit names no type from it and hands CanvasNet only in-memory bytes, so it never causes a file
  access through it. See *FileScope* under the OTS integration design.
- **Fonts** (OTS, transitive) — the Liberation, Noto, and Montserrat font packages CanvasNet draws the text of a
  rendered page with, shipped through CanvasNet; this unit names no type from them and never selects a font. See
  *Fonts* under the OTS integration design.

### Callers

`PdfPageRenderingExtractor`, per page during an extraction, during its page-count lookup, once during its self-test, and
(through the pipeline) once per render fault to describe it. Nothing outside this package calls it.
