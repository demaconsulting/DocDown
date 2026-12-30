# DemaConsulting.DocDown.Pdf.Rendering System Design

![DemaConsulting.DocDown.Pdf.Rendering Structure](DocDownPdfRenderingView.svg)

`DemaConsulting.DocDown.Pdf.Rendering` is the optional PDF page-rendering backend for the DocDown output contract.
It produces the same text, embedded images, and document metadata the managed PDF backend produces,
and adds the one thing that backend cannot: raster images of the pages themselves. It is a
separately distributed, opt-in NuGet package that a host registers explicitly alongside
`DemaConsulting.DocDown.Core` and `DemaConsulting.DocDown.Pdf`.

It opens each document with `DemaConsulting.PdfKit.Core` and rasterizes it through
`DemaConsulting.CanvasNet.Pdf`/`DemaConsulting.CanvasNet`, a fully managed PDF rendering stack with no
native binaries. Page rendering is still a separate package from
`DemaConsulting.DocDown.Pdf` because it is a distinct architectural concern — rasterization versus parsing — and an
additional dependency a consumer who only needs text and metadata should not have to carry, not
because of any native-binary consequence; both packages are fully managed and
runtime-identifier agnostic.

## Architecture

The system is flat: it has no subsystems, because there is one architectural boundary here —
rasterization — rather than several. Three units divide the work.

- **PdfPageRenderingExtractor** is the backend the engine selects and invokes. It exposes the stable
  PDF-rendering identity this package uses for selection and reporting; reports itself
  unconditionally available for rendered pages, since CanvasNet.Pdf has no load-time dependency that
  could be absent; delegates the managed aspects to the base PDF backend; drives the rasterization of
  the requested pages; reports one plain note per reason, naming the pages and the renderer's reason,
  when pages it attempted could not be rasterized; and
  returns `Produced` unless the delegated managed extraction reports `Unreadable`.
- **PageRenderer** is the single rasterization seam. On every call it opens the document with PdfKit,
  wraps that document for CanvasNet.Pdf (`PdfDocument.Open(PdfKit.PdfDocument)`), rasterizes one page
  to a `Surface`, and encodes it to PNG bytes with `PngCodec`; it also reads the page count from
  PdfKit. It is the only place in this package a CanvasNet.Pdf, CanvasNet, or PdfKit type appears.
  (The delegated `DemaConsulting.DocDown.Pdf` package names PdfKit and CanvasNet.Pdf types inside its
  own units, behind its own public surface.)
- **PdfRenderingDocDownBuilderExtensions** is the one visible edge from a host to this package: the
  single `AddPdfRendering` call that registers the backend. It carries no CanvasNet or PdfKit type on
  its surface, so a host can reference it without those types entering its own compilation.

### The single-backend selection problem, and its resolution

The engine selects exactly one backend for an extraction and runs only that backend. A rendering
backend that produced only raster images would therefore leave the managed PDF backend's text,
embedded-image, and metadata work undone. So the rendering backend cannot be a "pages-only" add-on
layered onto the base backend: once selected, it must deliver the same managed artifacts the base
backend delivers and add rendered pages on top.

It delivers the first three not by re-implementing them but by **delegating to a
`PdfDocumentExtractor`** with a cloned options object whose `RenderPages` is forced off. The managed
backend writes the content, the images, the document info, and its own notes; because rendering is
suppressed on the delegate, it does not attempt rendered-page output itself. This backend then
rasterizes the requested pages and adds them. The one honest artifact of the delegation is that the
managed backend's `pdf.pageRendering = not provided by this extractor` environment fact still appears
in a run that did render — which is literally true of the managed inner backend and is complemented,
not contradicted, by this backend's own `pages.renderer` fact.

Selection learns that this backend can satisfy a render request from
`ProbeAvailability()`, which unconditionally returns
`ExtractorAvailability.Available(providesRenderedPages: true)`: CanvasNet.Pdf is a fully managed
dependency resolved at restore time, with no runtime load step that could fail, so there is nothing
to probe for. That is the only selection-time statement this package makes about rendered pages.

### The division of honesty between Core, the managed backend, and this package

Core knows the selection-time picture: which backends were registered, which one was chosen, and
whether any available backend in this environment could render pages. The managed backend knows what
a PDF reader knows: which encoding an image used and whether the pages carried glyphs. This package
supplies the third layer — the facts only a rasterizer knows.

Rendering is always available, so this package never reports a selection-time unavailability. If
rendering begins and specific pages cannot be rasterized, this package reports one short factual note per
reason — for example `Pages 3 and 5 could not be rasterized: the renderer could not read the page's data
(InvalidDataException).` —
because it attempted that step and could not complete it, and a reader needs to know why the image is
missing. The reason is a fixed phrase DocDown wrote, chosen by the kind of fault, followed by the fault's type name
when the renderer itself failed (for example `the renderer failed (InvalidOperationException)`); no message, token,
or code the fault carries is ever included, so no document text reaches a note. At most five reasons get notes of
their own; the pages that failed for any further reason are named in one closing note that counts those reasons.
If the pages cannot be counted it instead reports `Pages could not be counted, so no page images were
rendered.` and keeps the delegated content, and if no page is selected it reports `Page rendering was
requested and a renderer was available, but no pages were produced.` itself. The notes stay limited to
those extraction facts themselves. A page rendered below the requested DPI, so that its image fits the
8,192-pixel limit, is not a failure: it is a deliberate reduction, so it is counted in the inventory as
`pages rendered at reduced resolution`, with a detail naming the pages and the DPIs, rather than noted. A page whose
boxes declare no area as written — a missing, invalid, or empty media box, or a crop box that is empty or does not
overlap the media box — is not a failure either: CanvasNet.Pdf sizes it as PDF readers show it (US Letter for an
unusable media box, the media box for an unusable crop box), so it is rendered with no note.

## External Interfaces

| Interface | Direction | Format | Constraints |
| --------- | --------- | ------ | ----------- |
| `IDocumentExtractor` | Inbound, from the engine | .NET interface | See the probe obligations below |
| `ISelfValidating` | Inbound, from the engine | .NET interface | Enumeration must be cheap |
| `IExtractionSink` | Outbound, to Core | .NET interface | The only output channel |
| `PdfDocumentExtractor` | Outbound, to DemaConsulting.DocDown.Pdf | .NET class | Delegated to, rendering suppressed |
| `DocDownBuilder` | Inbound, from a host | .NET extension method | `AddPdfRendering` is the whole surface |
| Source document | Inbound | PDF byte stream | Not guaranteed seekable; buffered once |

- **`IDocumentExtractor`** is implemented by `PdfPageRenderingExtractor`. `ProbeAvailability` must be
  well under 50 ms, side-effect free, must not open the document, and must not throw; it
  unconditionally returns `Available(providesRenderedPages: true)` and never rasterizes.
- **`ISelfValidating`** enumeration is cheap; the render round-trip work happens only when the case's
  delegate is invoked.
- **`IExtractionSink`** is the only output channel; no filesystem path is ever constructed here.
- **`PdfDocumentExtractor`** is constructed and driven directly to produce the managed aspects, so
  the managed extraction is a single source of truth rather than a re-implementation.
- **`DocDownBuilder`** is extended by exactly one method, `AddPdfRendering`.
- **The source document** is buffered before use because both the managed backend and the
  rasterizer read it from the start, and a stream source is read-once and possibly non-seekable.

No CanvasNet.Pdf, CanvasNet, or PdfKit type appears on any public interface. That containment is
machine-enforced by a reflection test over the package's exported types.

## Dependencies

- **DemaConsulting.DocDown.Core** — the extraction contract, the sink, the options, and the output layout.
- **DemaConsulting.DocDown.Pdf** — the managed text/embedded-image/metadata extractor this package delegates to.
  This is a project reference; it adds no native asset.
- **CanvasNet.Pdf** (OTS) — the fully managed PDF rasterization API: `PdfDocument.Open(PdfKit.PdfDocument)`
  wraps an already-open PdfKit document without owning it, and `Render` produces a `Surface`. It
  sizes a page by its crop box clipped to its media box, parses leniently, and fails closed for a document
  it cannot open, a wrong password, an exhausted limit, or a document with no usable page. Confined to
  `PageRenderer` and absent from the public API. See *CanvasNet.Pdf* under the OTS integration design.
- **CanvasNet** (OTS) — the fully managed 2D canvas/codec library CanvasNet.Pdf builds on; this
  package references it directly for `PngCodec.Save`, which encodes the rendered `Surface` to PNG
  bytes. See *CanvasNet* under the OTS integration design.
- **PdfKit.Core** (OTS) — the managed PDF parser `PageRenderer` opens each document with before wrapping it
  for CanvasNet.Pdf, and the source of the page count, so a valid zero-page document counts zero rather
  than failing. It is also the parser of the delegated `DemaConsulting.DocDown.Pdf` extraction. Confined to
  `PageRenderer` and absent from the public API. This package keeps the same PdfKit.Core version CanvasNet.Pdf is
  built against, so a restore sees one version, and the page-rendering tests are the
  evidence that the two work together. See *PdfKit.Core* under the OTS integration design.
- **System.Numerics.Tensors** (OTS, transitive) — shipped through CanvasNet. See *System.Numerics.Tensors*.
- **FileScope** (OTS, transitive) — shipped through CanvasNet, whose opening of linked files is built on it. This
  package hands CanvasNet only in-memory bytes, so it never causes a file access through it. See *FileScope*.
- **Fonts** (OTS, transitive) — the Liberation, Noto, and Montserrat font packages (`DemaConsulting.Fonts` and its six
  data packages) CanvasNet draws the text of a rendered page with, shipped through CanvasNet. This package never
  selects or supplies a font, so the text of a rendered page is the same on every machine. See *Fonts*.

## Risk Control Measures

- **Rasterizer containment.** CanvasNet.Pdf, CanvasNet, and PdfKit types appear in exactly one file
  of this package (`PageRenderer.cs`) and in no public signature. A reflection test fails the build if
  any reaches the exported surface, so the rasterizer stays confined and replaceable.
- **Portability of the whole package graph.** `DemaConsulting.DocDown.Core`, `DemaConsulting.DocDown.Pdf`,
  `DemaConsulting.DocDown.Pdf.Rendering`, and `DemaConsulting.DocDown.Tool` are all fully managed and free of
  runtime-identifier-specific dependencies. That the PDF packages ship no native asset is asserted against their
  produced `.nupkg` files, not merely their build output.
- **Per-page fault isolation.** Each page is rasterized independently. An unsupported page or an
  out-of-memory at a high DPI is caught per page and grouped by its reason; after the loop one plain note
  per reason, such as `Page 3 could not be rasterized: the renderer failed (InvalidOperationException).`, names the
  pages (at most 20, then the number of further pages), for at most five reasons in order of their first page, and
  one closing note such as `Pages 6 and 7 could not be rasterized for 2 more reasons.` names the pages of every further
  reason, under the same 20-page bound, so a document that fails its pages in many different ways cannot flood the
  notes. The run continues with the remaining pages. No render fault reaches the
  caller as an exception.
- **Image size limit.** CanvasNet cannot create a surface wider or taller than 8,192 pixels
  (`Surface.MaxDimension`), so a poster-sized page, or an ordinary page at the top of the 36-1200 DPI
  range (an 11-inch page at 1200 DPI is 13,200 pixels), would fail outright. `PageRenderer` reads the
  page's displayed size and lowers the DPI for that page alone to the largest whole value that fits
  (`PageRenderingPipeline.FitDpi`), inside the same document open, so no page is parsed twice. Because
  `inches × floor(8192 / inches) ≤ 8192`, the rounded image size never exceeds the limit. Each such page
  is counted in the inventory, not noted. CanvasNet.Pdf's own `Render(page, dpi)` also shrinks a page over the
  limit, but to an exact pixel size at a fractional DPI; DocDown keeps its own fit first because the PowerPoint and
  Visio renderers, which share the pipeline, still need it, and because a whole DPI lets the inventory state exactly
  the resolution each reduced page carries. CanvasNet.Pdf's fit remains as a backstop. The pipeline's refusal of a
  page with no area is likewise kept as a defensive backstop, but a PDF page no longer reaches it: CanvasNet.Pdf
  reports US Letter for an unusable media box and the media box for an unusable crop box, so every PDF page has an
  area. Pages are thus handled consistently: DocDown renders at the size the renderer reports and refuses only a
  page that still reports no area (which, of the three renderers, only a Visio page can).
- **No document text in a failure reason.** CanvasNet.Pdf quotes or names document-derived values in its
  messages (a quoted value, or a resource, font, filter, or color space name), its feature tokens and codes can repeat
  them too, and notes are read by a model through `summary.txt`. Plain lower-case words a document planted look
  exactly like the rasterizer's own wording, so no filter over that text can be trusted. A reason is therefore built
  only from what no document can change: a fixed DocDown-authored phrase chosen by the fault's exception type (for
  example `the renderer could not read the page's data`) and the type's name, which the rasterizer's code fixes, as in
  `the renderer could not read the page's data (PdfFormatException)`. A fault of a type with no phrase reads
  `the renderer failed ({ExceptionTypeName})`. See *PdfPageRenderingExtractor Design* for the order the phrases are
  chosen in and *PageRenderer Design* for the phrases specific to CanvasNet.Pdf.
- **Unconditional, honest availability.** CanvasNet.Pdf is a fully managed dependency resolved at
  restore time, with nothing to probe for at run time, so `ProbeAvailability()` always reports page
  rendering as available; a plain extraction that does not request rendering still pays nothing,
  because the backend is only selected and only opens a document when rendering is requested.
- **Independent per-call document instances.** `PageRenderer` opens and disposes its own PdfKit document and
  CanvasNet.Pdf wrapper per call rather than sharing mutable state across calls, so concurrent renders do not corrupt
  each other's state. The one shared mutable state in the dependency graph — CanvasNet's process-wide cache of the
  parsed bundled fonts (from the DemaConsulting.Fonts packages) — is confirmed safe for concurrent use by design, not
  merely assumed: it is a bounded, thread-safe, least-recently-used cache whose entries each parse their font once
  through a `Lazy<T>` in execution-and-publication mode, so concurrent callers block on a single parse and share its
  published result, and a lock guards only the dictionary and the recency list. The concurrent-render test in this
  package's test suite is the regression guard for this behavior.

## Data Flow

1. The engine selects this backend when a PDF is detected and page rendering is requested, and calls
   `ExtractAsync` with a context exposing the options, the sink, and a cancellation token.
2. `PdfPageRenderingExtractor` buffers the source once, then delegates to a `PdfDocumentExtractor`
   with a cloned options object whose `RenderPages` is off. The managed backend writes the content,
   images, metadata, inventory, and its own notes. If the delegated extractor reports
   `Unreadable`, this backend returns `Unreadable` (the delegated outcome, passed straight through) and
   does not attempt page rendering. Because
   rendering is suppressed on the delegate and selection already handled ordinary renderer
   unavailability, this backend adds no "renderer unavailable" note of its own.
3. It records the authoritative `pages.renderer` environment fact.
4. It counts the pages through `PageRenderer.GetPageCount` and selects those to render, honoring any
   requested range. A count fault becomes the note `Pages could not be counted, so no page images were
   rendered.` and rendering stops with the delegated content intact; an empty selection becomes the note
   `Page rendering was requested and a renderer was available, but no pages were produced.` Otherwise,
   for each selected page it renders a PNG through `PageRenderer`, which lowers the DPI for a page that
   would exceed the 8,192-pixel image limit, and writes it through the sink, named by its document page
   number. A per-page fault is grouped by its reason and the run continues; after
   the loop each reason becomes one note, `Pages N and M could not be rasterized: reason.`, for at most five
   reasons, with one closing note for the pages of any further reasons, and the pages
   rendered below the requested DPI become one inventory count, `pages rendered at reduced resolution`.
5. It returns `Produced` after the attempted page loop completes.
6. The engine finalizes the content and writes `summary.txt` and `manifest.json`.

## Design Constraints

- **CanvasNet.Pdf replaces the previously used PDFtoImage (PDFium/SkiaSharp) backend.** CanvasNet.Pdf is fully managed.
  Its dependencies are CanvasNet and PdfKit.Core, both fully managed, and through CanvasNet the managed
  `System.Numerics.Tensors`, `DemaConsulting.FileScope`, and the `DemaConsulting.Fonts` packages; the shipped tool
  package is inspected to confirm none carries a native binary. Adopting it removes the per-runtime-identifier native
  asset, the publish-matrix and single-file-extraction concerns, and the process-wide rasterization lock that a native
  rasterizer required.
- **No `<RuntimeIdentifier>` in the library project, and nothing RID-specific to resolve.** The
  package is RID-agnostic end to end: a framework-dependent reference and a self-contained
  single-file publish behave the same way on every supported platform, because there is no
  per-runtime-identifier native asset to select at publish or run time.
- **Thread-safety is not documented by CanvasNet.Pdf or PdfKit either way.** This package does not
  rely on any shared mutable parsing or rasterization state: `PageRenderer` opens, uses, and disposes
  its own PdfKit document and CanvasNet.Pdf wrapper per call, and PdfKit documents one document per
  thread, which this satisfies. See the font-catalog residual risk recorded under Risk Control
  Measures above.
- **The rendered extent is the visible page area.** CanvasNet.Pdf sizes a rendered page by its crop
  box limited to its media box, so a page that declares printer's marks or bleed outside its crop box
  renders as a reader sees it.
- **No page image exceeds 8,192 pixels on a side.** That is CanvasNet's surface limit; a page that
  would exceed it at the requested DPI is rendered at the largest whole DPI that fits and counted as a
  page rendered at reduced resolution.
- **Trim and AOT compatibility are unverified for this stack.** They are not claimed. `PublishTrimmed`
  and AOT are left off, and this constraint is recorded rather than worked around; explicit,
  reflection-free registration keeps single-file publish viable regardless.
