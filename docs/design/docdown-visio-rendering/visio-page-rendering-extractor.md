## VisioPageRenderingExtractor

![DemaConsulting.DocDown.Visio.Rendering Structure](DocDownVisioRenderingView.svg)

### Purpose

`VisioPageRenderingExtractor` is the backend the engine selects and invokes when a VSDX/VSDM is
detected and page rendering is requested. Its single responsibility is to deliver the full DocDown
output for a Visio drawing — page names, shape text, directed connector topology, embedded images,
document metadata, and rendered page images — while carrying the rasterization cost only when
rendering is actually asked for.

It exists because the engine selects exactly one backend. A rendering-only backend would leave the
managed Visio backend's work undone, so this unit must deliver the managed artifacts too, obtaining
them by delegation and adding rendered pages itself. Rendering is always available, since
CanvasNet.Vsdx is fully managed, so `ProbeAvailability()` is unconditional.

### Data Model

`VisioPageRenderingExtractor` is a `public sealed class` implementing `IDocumentExtractor` and
`ISelfValidating`. It holds no per-extraction state. Its single field is a `PageRenderingPipeline`
configured with the rasterization function it drives (default `PageRenderer.Render`) and the
page-count function it drives (default `PageRenderer.GetPageCount`); internal constructors accept
substitutes so a test can inject a faulting renderer or counter and exercise the per-page note path
and the count-failure path without depending on CanvasNet.Vsdx actually failing. Every constructor also
gives the pipeline `PageRenderer.DescribeFailure`, the failure describer, so an injected fault is described
exactly as a real one would be. The render function returns a `RenderedPage` (the PNG bytes and the DPI used);
see *PdfPageRenderingExtractor Design* for that type, `FitDpi`, and `UnrenderablePageException`.
`PageRenderingPipeline` and `DelegatedExtractionContext` come from
`src/Shared/PageRendering/PageRenderingPipeline.cs`, the source file linked into all three
page-rendering assemblies as `internal` types; see *PdfPageRenderingExtractor Design*.

### Key Methods

- **`ExtractAsync(DocumentSource, IExtractionContext)`** — buffers the source once; delegates the
  managed aspects to a `VisioOpenXmlExtractor` with `RenderPages` forced off via a
  `DelegatedExtractionContext`; records the `pages.renderer` environment fact; and, only when
  `options.RenderPages` is `true`, rasterizes the requested pages, isolating each page's faults.
  The guard matters because selection may hand this backend a non-rendering request when it is the
  only registered candidate for `.vsdx`/`.vsdm` (a host that calls `AddVisioRendering()` without the
  managed backend), and rasterization must not run uninvited in that case. Returns `Produced`
  unless the delegated managed extractor reports `Unreadable`. Precondition: `source` and `context`
  non-null. Postcondition: when rendering was requested, every selected page is either written or
  named in a plain note; when it was not, no page is rasterized.
- **`ProbeAvailability()`** — unconditionally returns `ExtractorAvailability.Available(
  providesRenderedPages: true)`, since CanvasNet.Vsdx is a fully managed dependency resolved at
  restore time with nothing to probe for at run time. Never rasterizes.
- **Descriptor members (`Id`, `DisplayName`, `SupportedFormats`, and `Priority`)** — expose the
  stable identity (`"visio-rendering"`, `"Visio pages (CanvasNet.Vsdx)"`, `[Vsdx, Vsdm, Vstx, Vstm]`,
  priority `5`) selection and reporting use when this backend participates in an extraction.
  The engine's selection step first narrows candidates to those that provide rendered pages
  whenever rendering is requested, so this backend's priority only decides ordering against other
  page-rendering-capable candidates; against the managed `VisioOpenXmlExtractor`'s priority
  `10` when rendering is not requested, the managed backend wins, which is correct because this
  backend's extra rasterization cost is unwanted in that case.
- **`GetSelfTestCases()`** — contributes one case, `visio-rendering.renderRoundTrip`, named
  distinctly from the managed backend's own self-test cases so existing case-name assertions stay
  valid.

### Error Handling

If the delegated managed extraction reports `Unreadable`, this unit returns `Unreadable` unchanged
and does not attempt page rendering. In practice the managed backend signals a corrupt package by
throwing, so the fault propagates to Core unmasked and no page is rendered either way. A page-count
fault is caught separately: the sink already has
the delegated content, so it is reported as a single note and the extraction still returns
`Produced`. When the page count succeeds but selects zero pages to render — an empty drawing, or a
page range matching nothing — this unit reports that outcome itself, rather than relying on Core to
infer it: Core cannot tell this unit's own explanation apart from an unrelated note the delegated
managed backend may already have recorded during its earlier content phase, so this unit records the
note from its own selected-page count instead. During rendering, cancellation propagates; every
other per-page rasterization fault is caught in place and grouped by its reason, and the run continues.
After the loop the pipeline reports one note per reason, `{Pages} could not be rasterized: {reason}.`,
naming at most 20 pages and then the number of further pages, for at most five reasons, and one closing note,
`{Pages} could not be rasterized for {n} more reasons.`, for the pages of any further reason. The reason is a fixed
DocDown-authored phrase: `the page {predicate}` for a page DocDown found unrenderable; otherwise, followed by the
fault's type name, `PageRenderer.DescribeFailure`'s phrase for a CanvasNet.Vsdx exception type, the pipeline's shared
phrase for the types every renderer meets (such as `the renderer could not read the page's data
(InvalidDataException)`), or `the renderer failed ({ExceptionTypeName})`; no message, token, or code the fault
carries is ever included (see *PdfPageRenderingExtractor Design* for the shared order and phrases). No render fault
reaches the caller as an exception. Pages whose `RenderedPage.Dpi` is below the
requested DPI are written as usual and reported once, after the loop, as the inventory count
`pages rendered at reduced resolution` with the detail
`{pages}; lowered from {requested} dpi to fit the 8,192-pixel image limit, down to {lowest} dpi` — an inventory
count rather than a note, because a reduced resolution is a deliberate choice that still produced the page.

### Dependencies

- **DemaConsulting.DocDown.Core** — the extractor contract, the sink, the options, and the self-test types.
- **DemaConsulting.DocDown.Office** — `VisioOpenXmlExtractor`, delegated to for the managed aspects.
- **PageRenderer** — the rasterization seam, which also counts pages and describes a render fault of its
  rasterizer's own exception type by a fixed phrase (`DescribeFailure`). See *PageRenderer Design*.

### Callers

The engine, once per extraction it selects this backend for. The registration seam constructs it via
a factory.
