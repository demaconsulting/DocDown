# DemaConsulting.DocDown.PowerPoint.Rendering System Design

![DemaConsulting.DocDown.PowerPoint.Rendering Structure](DocDownPowerPointRenderingView.svg)

`DemaConsulting.DocDown.PowerPoint.Rendering` is the optional slide-rendering backend for the DocDown output
contract. It produces the same text, embedded images, and document metadata the managed PowerPoint
backend produces, and adds the one thing that backend cannot: raster images of the slides
themselves. It is a separately distributed, opt-in NuGet package that a host registers explicitly
alongside `DemaConsulting.DocDown.Core` and `DemaConsulting.DocDown.Office`.

It rasterizes through `DemaConsulting.CanvasNet.Pptx`/`DemaConsulting.CanvasNet`, a fully managed
rendering stack with no native binaries. Slide rendering is still a separate package from
`DemaConsulting.DocDown.Office` because it is a distinct architectural concern — rasterization versus parsing — and
an additional dependency a consumer who only needs text and metadata should not have to carry, not
because of any native-binary consequence; both packages are fully managed and
runtime-identifier agnostic.

## Architecture

The system is flat: it has no subsystems, because there is one architectural boundary here —
rasterization — rather than several. Three units divide the work.

- **PowerPointPageRenderingExtractor** is the backend the engine selects and invokes. It exposes the stable
  PowerPoint-rendering identity this package uses for selection and reporting; reports itself unconditionally available
  for rendered pages, since CanvasNet.Pptx has no load-time dependency that could be absent; delegates the managed
  aspects to the base PowerPoint backend; drives the rasterization of the requested slides; reports one plain note per
  reason, naming the slides and the renderer's reason, when slides it attempted could not be rasterized, and likewise
  when slides were rasterized with elements the renderer left out; and returns `Produced` unless the delegated managed
  extraction reports `Unreadable`.
- **SlideRenderer** is the single rasterization seam. It opens a `CanvasNet.Pptx.PptxDocument` per
  call, rasterizes one slide to a `Surface`, and encodes it to PNG bytes with `PngCodec`, returning with it one
  fixed reason per element CanvasNet.Pptx left out of the slide. It is the
  only place a CanvasNet.Pptx or CanvasNet type appears; no other DocDown type names either package.
- **PowerPointRenderingDocDownBuilderExtensions** is the one visible edge from a host to this
  package: the single `AddPowerPointRendering` call that registers the backend. It carries no
  CanvasNet type on its surface, so a host can reference it without those types entering its own
  compilation.

### The single-backend selection problem, and its resolution

The engine selects exactly one backend for an extraction and runs only that backend. A rendering
backend that produced only raster images would therefore leave the managed PowerPoint backend's
text, embedded-image, and metadata work undone. So the rendering backend cannot be a "pages-only"
add-on layered onto the base backend: once selected, it must deliver the same managed artifacts the
base backend delivers and add rendered pages on top.

It delivers the first three not by re-implementing them but by **delegating to a
`PowerPointOpenXmlExtractor`** with a cloned options object whose `RenderPages` is forced off. The
managed backend writes the content, the images, the document info, and its own notes; because
rendering is suppressed on the delegate, it does not attempt rendered-page output itself. This
backend then rasterizes the requested slides and adds them. The one honest artifact of the
delegation is that the managed backend's own page-rendering environment fact still reflects "not
provided by this extractor" in a run that did render — which is literally true of the managed inner
backend and is complemented, not contradicted, by this backend's own `pages.renderer` fact.

Selection learns that this backend can satisfy a render request from
`ProbeAvailability()`, which unconditionally returns
`ExtractorAvailability.Available(providesRenderedPages: true)`: CanvasNet.Pptx is a fully managed
dependency resolved at restore time, with no runtime load step that could fail, so there is nothing
to probe for. That is the only selection-time statement this package makes about rendered pages.

### The division of honesty between Core, the managed backend, and this package

Core knows the selection-time picture: which backends were registered, which one was chosen, and
whether any available backend in this environment could render pages. The managed backend knows what
an Open XML reader knows: which slide layout, master, and theme a slide inherited and whether the
slide carried text. This package supplies the third layer — the facts only a rasterizer knows.

Rendering is always available, so this package never reports a selection-time unavailability. If
rendering begins and specific slides cannot be rasterized, this package reports one short factual note
per reason — for example `Slides 4 and 7 could not be rasterized: the renderer could not read the slide's data
(InvalidDataException).` — because it attempted that step and could not complete it, and a reader
needs to know why the image is missing. The reason is a fixed phrase DocDown wrote, chosen by the kind of fault,
followed by the fault's type name; no message, token, or code the fault carries is ever included, so no document text
reaches a note; at most five reasons get notes of their own, and
the slides of any further reason share one closing note. A single element CanvasNet.Pptx cannot draw (an unsupported
preset geometry, an undecodable picture) does not cost the slide: CanvasNet.Pptx leaves that element out and draws the
rest, and this package writes the slide image and reports the omission the same way, one note per reason with the
same bounds and the same fixed reasons — for example `Slides 1, 4, and 5 were rasterized with 3 elements left out:
the renderer does not support an element on the slide (PptxUnsupportedFeatureException).` — so an incomplete image is
never presented as complete. Two further cases are reported the same way: if the deck's
slides cannot be counted, it reports
`Slides could not be counted, so no slide images were rendered.` and keeps the delegated content; and if
no slide is selected to render (an empty deck, or a page range matching nothing), it reports
`Page rendering was requested and a renderer was available, but no pages were produced.` itself, because
Core cannot tell this backend's note apart from an unrelated one the delegated backend already recorded.
The notes stay limited to those extraction facts themselves.

## External Interfaces

| Interface | Direction | Format | Constraints |
| --------- | --------- | ------ | ----------- |
| `IDocumentExtractor` | Inbound, from the engine | .NET interface | See the probe obligations below |
| `ISelfValidating` | Inbound, from the engine | .NET interface | Enumeration must be cheap |
| `IExtractionSink` | Outbound, to Core | .NET interface | The only output channel |
| `PowerPointOpenXmlExtractor` | Outbound, to DemaConsulting.DocDown.Office | .NET class | Rendering suppressed |
| `DocDownBuilder` | Inbound, from a host | .NET extension method | `AddPowerPointRendering` is the whole surface |
| Source document | Inbound | PPTX byte stream | Not guaranteed seekable; buffered once |

- **`IDocumentExtractor`** is implemented by `PowerPointPageRenderingExtractor`. `ProbeAvailability`
  must be well under 50 ms, side-effect free, must not open the document, and must not throw; it
  unconditionally returns `Available(providesRenderedPages: true)` and never rasterizes.
- **`ISelfValidating`** enumeration is cheap; the render round-trip work happens only when the case's
  delegate is invoked.
- **`IExtractionSink`** is the only output channel; no filesystem path is ever constructed here.
- **`PowerPointOpenXmlExtractor`** is constructed and driven directly to produce the managed aspects,
  so the managed extraction is a single source of truth rather than a re-implementation.
- **`DocDownBuilder`** is extended by exactly one method, `AddPowerPointRendering`.
- **The source document** is buffered before use because both the managed backend and the
  rasterizer read it from the start, and a stream source is read-once and possibly non-seekable.

No CanvasNet.Pptx or CanvasNet type appears on any public interface. That containment is
machine-enforced by a reflection test over the package's exported types.

## Dependencies

- **DemaConsulting.DocDown.Core** — the extraction contract, the sink, the options, and the output layout.
- **DemaConsulting.DocDown.Office** — the managed text/embedded-image/metadata extractor this package delegates to
  (`PowerPointOpenXmlExtractor`). This is a project reference; it adds no native asset.
- **CanvasNet.Pptx** (OTS) — the fully managed PPTX rasterization API: `PptxDocument.Open`,
  `SlideCount`, and `Render` produce a `Surface`. Confined to `SlideRenderer` and absent from the
  public API. See *CanvasNet.Pptx* under the OTS integration design.
- **CanvasNet.Charts** (OTS) — the fully managed chart-rendering library CanvasNet.Pptx uses
  internally to rasterize embedded charts on a slide. This package references it only so the
  dependency resolves at restore/publish time; no type from it appears anywhere in this package's
  code. See *CanvasNet.Charts* under the OTS integration design.
- **CanvasNet.Svg** (OTS) — the fully managed SVG rendering library CanvasNet.Pptx uses internally
  for SVG content on a slide. This package references it only so its version is pinned alongside
  CanvasNet.Pptx and the dependency resolves at restore/publish time; no type from it appears
  anywhere in this package's code. See *CanvasNet.Svg* under the OTS integration design.
- **CanvasNet** (OTS) — the fully managed 2D canvas/codec library CanvasNet.Pptx builds on; this
  package references it directly for `PngCodec.Save`, which encodes the rendered `Surface` to PNG
  bytes. See *CanvasNet* under the OTS integration design.
- **System.Numerics.Tensors** (OTS, transitive) — the vector-math library CanvasNet uses for its
  pixel processing, shipped through CanvasNet. This package does not reference it and no type from
  it appears anywhere in this package's code. See *System.Numerics.Tensors* under the OTS
  integration design.
- **FileScope** (OTS, transitive) — the confined file-access library CanvasNet opens linked files
  with, shipped through CanvasNet. This package does not reference it, names no type from it, and
  hands CanvasNet only in-memory bytes, so it never causes a file access through it. See
  *FileScope* under the OTS integration design.
- **Fonts** (OTS, transitive) — the Liberation, Noto, and Montserrat font packages (`DemaConsulting.Fonts` and its six
  data packages) CanvasNet draws the text of a rendered slide with, shipped through CanvasNet. This package does not
  reference them, names no type from them, and never selects a font, so the text of a rendered slide is the same on
  every machine. See *Fonts* under the OTS integration design.
- **Open XML SDK** — reached only through the `DemaConsulting.DocDown.Office` project reference, for the delegated
  managed extraction. No type in this package names it.

## Risk Control Measures

- **Rasterizer containment.** CanvasNet.Pptx, CanvasNet.Charts, CanvasNet.Svg, and CanvasNet types
  appear in exactly one file (`SlideRenderer.cs`) and in no public signature. A reflection test fails
  the build if any of them reaches the exported surface, so the rasterizer stays confined and
  replaceable.
- **Portability of the whole package graph.** `DemaConsulting.DocDown.Core`, `DemaConsulting.DocDown.Office`,
  `DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Tool` are all fully managed and free of
  runtime-identifier-specific dependencies. That this package ships no native asset is asserted
  against its produced `.nupkg` file, not merely its build output.
- **Per-slide fault isolation.** Each slide is rasterized independently. A slide-level fault (a damaged slide part,
  group shapes nested beyond the rasterizer's bound) or an out-of-memory at a high DPI is caught per slide and grouped
  by its reason; after the loop one plain note per reason, such as
  `Slide 3 could not be rasterized: the renderer failed (InvalidOperationException).`, names the slides (at most 20,
  then the number of further slides), for at most five reasons, and one closing note such as
  `Slides 6 and 7 could not be rasterized for 2 more reasons.` names the slides of every further reason; the run
  continues with the remaining slides. No render fault reaches the caller as an exception, except cancellation, which
  always propagates.
- **Element-level omissions.** CanvasNet.Pptx's default tolerant mode skips an element it cannot draw and reports it
  through `PptxRenderOptions.OnElementSkipped`; `SlideRenderer` maps each report to a fixed reason by the exception's
  type alone (never the element's name, the feature code, or the message) and ignores the report that a picture was
  drawn from its raster fallback, since nothing was left out. The pipeline groups the reasons into notes such as
  `Slide 12 was rasterized with 1 element left out: the renderer does not support an element on the slide
  (PptxUnsupportedFeatureException).`, bounded exactly like the failure notes.
- **Image size limit.** CanvasNet cannot create a surface wider or taller than 8,192 pixels (`Surface.MaxDimension`), so
  a large Slide, or an ordinary Slide at the top of the 36-1200 DPI range (a 13.33-inch slide at 1200 DPI is 16,000
  pixels), would fail outright. `SlideRenderer` reads the slide size and lowers the DPI for that Slide to the largest
  whole value that fits (the shared pipeline's `FitDpi`), inside the same document open. Because
  `inches × floor(8192 / inches) ≤ 8192`, the rounded image size never exceeds the limit. Each such Slide is counted in
  the inventory as `slides rendered at reduced resolution`, not noted, because it is a deliberate reduction rather than
  a failure. CanvasNet already refuses to open a document whose slide size is zero, so such a document is reported
  through the count-failure note.
- **No document text in a failure reason.** CanvasNet.Pptx quotes or names document-derived values in its
  messages (a preset name, a graphic-frame URI, an attribute value, a relationship id, a part path), its feature tokens
  and codes can repeat them too, and notes are read by a model through `summary.txt`. Plain lower-case words a deck
  planted look exactly like the rasterizer's own wording, so no filter over that text can be trusted. A reason is
  therefore built only from a fixed DocDown-authored phrase chosen by the fault's exception type and the type's name,
  as in `the renderer does not support a chart on the slide (ChartUnsupportedFeatureException)`; a fault of a type with
  no phrase reads `the renderer failed ({ExceptionTypeName})` (see *PdfPageRenderingExtractor Design* for the shared
  order and phrases, and *SlideRenderer Design* for the phrases specific to CanvasNet.Pptx).
- **Nested group shapes cost one slide, never the process.** The rasterizer reads the original deck, not the
  copy the Office package guard prepares for the managed reader, and walks the group shapes of each slide's shape
  tree. CanvasNet.Pptx bounds that walk itself and refuses a slide nested too deeply with an exception, which the
  per-slide isolation reports as a could-not-be-rasterized note, so a slide nested thousands of levels deep cannot
  exhaust the stack. A slide nested past the guard's 256-level limit is also set aside, with its own note, by the
  managed reader that runs first, so its text is not extracted either; a slide nested past the rasterizer's bound
  but within the guard's limit keeps its text. See *CanvasNet.Pptx* under the OTS integration design.
- **Unconditional, honest availability.** CanvasNet.Pptx is a fully managed dependency resolved at
  restore time, with nothing to probe for at run time, so `ProbeAvailability()` always reports page
  rendering as available; a plain extraction that does not request rendering still pays nothing,
  because the backend is only selected and only opens a document when rendering is requested.
- **Independent per-call document instances.** `SlideRenderer` opens and disposes its own
  `PptxDocument` per call rather than sharing mutable state across calls, so concurrent renders do
  not corrupt each other's state. The concurrent-render test in this package's test suite is the
  regression guard for this behavior.

## Data Flow

1. The engine selects this backend when a PPTX is detected and page rendering is requested, and
   calls `ExtractAsync` with a context exposing the options, the sink, and a cancellation token.
2. `PowerPointPageRenderingExtractor` buffers the source once, then delegates to a
   `PowerPointOpenXmlExtractor` with a cloned options object whose `RenderPages` is off. The managed
   backend writes the content, images, metadata, inventory, and its own notes. If the delegated
   extractor reports `Unreadable`, this backend returns `Unreadable` and does not attempt slide
   rendering. Because rendering is suppressed on the delegate and selection already handled ordinary
   renderer unavailability, this backend adds no "renderer unavailable" note of its own.
3. It records the authoritative `pages.renderer` environment fact.
4. It counts the slides and selects those to render, honoring any requested range. A count fault becomes
   the note `Slides could not be counted, so no slide images were rendered.` and rendering stops with the
   delegated content intact; an empty selection becomes the note `Page rendering was requested and a
   renderer was available, but no pages were produced.` Otherwise, for each selected slide it renders a
   PNG through `SlideRenderer` and writes it through the sink, named by its slide number. A per-slide
   fault is grouped by its reason and the run continues; after the loop each reason becomes one note,
   `Slides N and M could not be rasterized: reason.`, for at most five reasons, with one closing note for the slides
   of any further reasons; the elements left out of rendered slides become one note per reason,
   `Slides N and M were rasterized with K elements left out: reason.`, under the same bounds; and the slides rendered
   below the requested DPI to fit
   the 8,192-pixel image limit become one inventory count, `slides rendered at reduced resolution`.
5. It returns `Produced` after the attempted slide loop completes.
6. The engine finalizes the content and writes `summary.txt` and `manifest.json`.

## Design Constraints

- **CanvasNet.Pptx is a fully managed rasterizer with no native binaries.** Its transitive
  dependencies (CanvasNet, CanvasNet.Charts, CanvasNet.Svg, System.Numerics.Tensors, FileScope, and the Fonts
  packages) are
  confirmed to carry no native assets either.
  Adopting it means this backend never introduces a per-runtime-identifier native asset, a
  publish-matrix concern, or a process-wide rasterization lock.
- **No `<RuntimeIdentifier>` in the library project, and nothing RID-specific to resolve.** The
  package is RID-agnostic end to end: a framework-dependent reference and a self-contained
  single-file publish behave the same way on every supported platform, because there is no
  per-runtime-identifier native asset to select at publish or run time.
- **Thread-safety is not documented by CanvasNet.Pptx either way.** This package does not rely on any
  shared mutable rasterization state: `SlideRenderer` opens, uses, and disposes its own
  `PptxDocument` per call.
- **Trim and AOT compatibility are unverified for this stack.** They are not claimed. `PublishTrimmed`
  and AOT are left off, and this constraint is recorded rather than worked around; explicit,
  reflection-free registration keeps single-file publish viable regardless.
