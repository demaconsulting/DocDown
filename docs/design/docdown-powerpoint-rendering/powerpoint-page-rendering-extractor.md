## PowerPointPageRenderingExtractor

![DemaConsulting.DocDown.PowerPoint.Rendering Structure](DocDownPowerPointRenderingView.svg)

### Purpose

`PowerPointPageRenderingExtractor` is the backend the engine selects and invokes when a PPTX is
detected and page rendering is requested. Its single responsibility is to deliver the full DocDown
output for a PowerPoint presentation — text, embedded images, document metadata, and rendered slide
images — while carrying the rasterization cost only when rendering is actually asked for.

It exists because the engine selects exactly one backend. A rendering-only backend would leave the
managed PowerPoint backend's work undone, so this unit must deliver the managed artifacts too,
obtaining them by delegation and adding rendered slides itself. Rendering is always available, since
CanvasNet.Pptx is fully managed, so `ProbeAvailability()` is unconditional.

### Data Model

`PowerPointPageRenderingExtractor` is a `public sealed class` implementing `IDocumentExtractor` and `ISelfValidating`.
It holds no per-extraction state. Its single field is a `PageRenderingPipeline` configured with the rasterization
function it drives (default `SlideRenderer.Render`), the slide-count function it drives (default
`SlideRenderer.GetSlideCount`), and the unit name `slide` used in its notes; internal constructors accept substitutes so
a test can inject a faulting renderer or counter and exercise the per-slide note path and the count-failure path without
depending on CanvasNet.Pptx actually failing. Every constructor also gives the pipeline `SlideRenderer.DescribeFailure`,
the failure describer, so an injected fault is described exactly as a real one would be. The render function
returns a `RenderedPage` (the PNG bytes and the DPI used); see *PdfPageRenderingExtractor Design* for that type,
`FitDpi`, and `UnrenderablePageException`. `PageRenderingPipeline` and
`DelegatedExtractionContext` come from `src/Shared/PageRendering/PageRenderingPipeline.cs`, the source file linked into
all three page-rendering assemblies as `internal` types; see *PdfPageRenderingExtractor Design*.

### Key Methods

- **`ExtractAsync(DocumentSource, IExtractionContext)`** — buffers the source once; delegates the
  managed aspects to a `PowerPointOpenXmlExtractor` with `RenderPages` forced off via a
  `DelegatedExtractionContext`; records the `pages.renderer` environment fact; and, only when
  `options.RenderPages` is `true`, rasterizes the requested slides, isolating each slide's faults.
  The guard matters because selection may hand this backend a non-rendering request when it is the
  only registered candidate for `.pptx` (a host that calls `AddPowerPointRendering()` without the
  managed backend), and rasterization must not run uninvited in that case. Returns `Produced`
  unless the delegated managed extractor reports `Unreadable`. Precondition: `source` and `context`
  non-null. Postcondition: when rendering was requested, every selected slide is either written or
  named in a plain note; when it was not, no slide is rasterized.
- **`ProbeAvailability()`** — unconditionally returns `ExtractorAvailability.Available(
  providesRenderedPages: true)`, since CanvasNet.Pptx is a fully managed dependency resolved at
  restore time with nothing to probe for at run time. Never rasterizes.
- **Descriptor members (`Id`, `DisplayName`, `SupportedFormats`, and `Priority`)** — expose the stable identity
  (`"powerpoint-rendering"`, `"PowerPoint slides (CanvasNet.Pptx)"`, `[Pptx, Pptm, Potx, Potm, Ppsx, Ppsm]`, priority
  `5`) selection and reporting use when this backend participates in an extraction. The engine's selection step first
  narrows candidates to those that provide rendered pages whenever rendering is requested, so this backend's priority
  only decides ordering against other page-rendering-capable candidates; against the managed
  `PowerPointOpenXmlExtractor`'s priority `10` when rendering is not requested, the managed backend wins, which is
  correct because this backend's extra rasterization cost is unwanted in that case.
- **`GetSelfTestCases()`** — contributes one case, `powerpoint-rendering.renderRoundTrip`, named
  distinctly from the managed backend's own self-test cases so existing case-name assertions stay
  valid.

### Error Handling

If the delegated managed extraction reports `Unreadable`, this unit returns `Unreadable` unchanged and does not attempt
slide rendering. A slide-count fault is caught separately: the sink already has the delegated content, so it is reported
as the single note `Slides could not be counted, so no slide images were rendered.` and the extraction still returns
`Produced`. When the slide count succeeds but selects zero slides to render — an empty presentation, or a page range
matching nothing — this unit reports that outcome itself, as the single note "Page rendering was requested and a
renderer was available, but no pages were produced.", rather than relying on Core to infer it: Core cannot tell this
unit's own explanation apart from an unrelated note the delegated managed backend may already have recorded during its
earlier content phase, so this unit records the note from its own selected-slide count instead. During rendering,
cancellation propagates; every other per-slide rasterization fault — `InvalidDataException`,
`ArgumentOutOfRangeException`, `OutOfMemoryException`, and a final catch-all covering any other exception CanvasNet.Pptx
throws (including its own `PptxUnsupportedFeatureException` when it costs the whole slide, caught generically rather
than named here so this unit does not need its own reference to that CanvasNet.Pptx type) — is caught in place and
grouped by its reason, and the run continues. After the loop the pipeline reports one note per reason,
`{Slides} could not be rasterized: {reason}.`, naming at most 20 slides and then the number of further slides, for at
most five reasons, and one closing note, `{Slides} could not be rasterized for {n} more reasons.`, for the slides of any
further reason. The reason is a fixed DocDown-authored phrase: `the slide {predicate}` for a slide DocDown found
unrenderable; otherwise, followed by the fault's type name, `SlideRenderer.DescribeFailure`'s phrase for a
CanvasNet.Pptx or CanvasNet.Charts exception type, the pipeline's shared phrase for the types every renderer meets (such
as `the renderer could not read the slide's data (InvalidDataException)`), or
`the renderer failed ({ExceptionTypeName})`; no message, token, or code the fault carries is ever included (see
*PdfPageRenderingExtractor Design* for the shared order and phrases). No render fault reaches the caller as an
exception. A slide `SlideRenderer` drew with elements left out is written as usual, and its `RenderedPage.Omissions` are
grouped by reason after the loop into notes such as
`Slides 1, 4, and 5 were rasterized with 3 elements left out: the renderer does not support an element on the slide (PptxUnsupportedFeatureException).`,
under the same bounds as the failure notes (see *PdfPageRenderingExtractor Design*). Slides whose `RenderedPage.Dpi` is
below the requested DPI are written as usual and reported once, after the loop, as the inventory count
`slides rendered at reduced resolution` with the detail
`{slides}; lowered from {requested} dpi to fit the 8,192-pixel image limit, down to {lowest} dpi` — an inventory count
rather than a note, because a reduced resolution is a deliberate choice that still produced the slide.

### Dependencies

- **DemaConsulting.DocDown.Core** — the extractor contract, the sink, the options, and the self-test types.
- **DemaConsulting.DocDown.Office** — `PowerPointOpenXmlExtractor`, delegated to for the managed aspects.
- **SlideRenderer** — the rasterization seam, which also counts slides and describes a render fault of one of its
  rasterizer's own exception types by a fixed phrase (`DescribeFailure`). See *SlideRenderer Design*.

### Callers

The engine, once per extraction it selects this backend for. The registration seam constructs it via
a factory.
