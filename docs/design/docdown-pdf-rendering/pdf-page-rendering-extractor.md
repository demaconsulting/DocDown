## PdfPageRenderingExtractor

![DemaConsulting.DocDown.Pdf.Rendering Structure](DocDownPdfRenderingView.svg)

### Purpose

`PdfPageRenderingExtractor` is the backend the engine selects and invokes when a PDF is detected and
page rendering is requested. Its single responsibility is to deliver the full DocDown output for a
PDF — text, embedded images, document metadata, and rendered page images — while carrying the
rasterization cost only when rendering is actually asked for.

It exists because the engine selects exactly one backend. A rendering-only backend would leave the
managed PDF backend's work undone, so this unit must deliver the managed artifacts too, obtaining
them by delegation and adding rendered pages itself. Rendering is always available, since
CanvasNet.Pdf is fully managed, so `ProbeAvailability()` is unconditional.

### Data Model

`PdfPageRenderingExtractor` is a `public sealed class` implementing `IDocumentExtractor` and
`ISelfValidating`. It holds no per-extraction state. Its single field is a `PageRenderingPipeline`
configured with the rasterization function it drives, which defaults to `PageRenderer.Render`, and
the page-count function, which defaults to `PageRenderer.GetPageCount`; internal constructors accept
substitutes so a test can inject a faulting renderer or counter and exercise the per-page and
count-fault note paths. The pipeline is also given `PageRenderer.DescribeFailure`, the failure describer,
in every constructor, so an injected fault is described exactly as a real one would be. The render
function's type is `Func<byte[], int, int, RenderedPage>`.

`PageRenderingPipeline` and `DelegatedExtractionContext` live in
`src/Shared/PageRendering/PageRenderingPipeline.cs`, a source file linked into each of the three
page-rendering assemblies (PDF, PowerPoint, and Visio) and compiled as `internal` types in each. It
holds the delegate-then-rasterize steps described below once, so the three backends cannot drift
apart, without Core publishing it as public API. `DelegatedExtractionContext` runs the managed
backend against the same sink with a rendering-suppressed options clone.

The same file holds three small types the render seam shares:

- **`RenderedPage(byte[] Png, int Dpi)`** — an `internal readonly record struct` the render function
  returns: the PNG bytes and the DPI the page was actually rendered at. The DPI travels with the image
  because only the renderer knows the page's size and so whether it had to lower the DPI.
- **`UnrenderablePageException`** — an `internal sealed` exception carrying a fixed DocDown reason as a
  predicate (`has zero width or height`, `is too large to render within the 8,192-pixel limit`). The
  pipeline phrases the note's reason as `the {unit} {predicate}`, so it reads naturally for pages and
  slides. It is internal by design (with Sonar rule S3871 suppressed and justified at the declaration),
  because it never escapes the per-page fault isolation and making it public would add API to three
  packages.
- **`FitDpi(double widthInches, double heightInches, int requestedDpi, int maxPixels)`** — a pure
  `internal static` function each renderer calls inside its single document open. It throws
  `UnrenderablePageException` when either size is zero, negative, or not finite; otherwise it computes
  `fit = floor(maxPixels / max(width, height))`, throws when `fit < 1`, and returns `min(requestedDpi,
  fit)`. The renderers size an image as `round(inches × dpi)`, and `inches × floor(maxPixels / inches)
  ≤ maxPixels`, so the result never exceeds the limit. `maxPixels` is CanvasNet's `Surface.MaxDimension`,
  passed in by the renderer so this linked file names no CanvasNet type.

### Key Methods

- **`ExtractAsync(DocumentSource, IExtractionContext)`** — buffers the source once; delegates the
  managed aspects to a `PdfDocumentExtractor` with `RenderPages` forced off; records the
  `pages.renderer` environment fact; and, only when `options.RenderPages` is `true`, rasterizes the
  requested pages, isolating each page's faults. The guard matters because selection may hand this
  backend a non-rendering request when it is the only registered candidate for `.pdf` (a host that
  calls `AddPdfRendering()` without the managed backend), and rasterization must not run uninvited
  in that case. Returns `Produced` unless the delegated managed extractor reports `Unreadable`.
  Precondition: `source` and `context` non-null. Postcondition: when rendering was requested, every
  selected page is either written or named in a plain note; when it was not, no page is rasterized.
- **`ProbeAvailability()`** — unconditionally returns `ExtractorAvailability.Available(
  providesRenderedPages: true)`, since CanvasNet.Pdf is a fully managed dependency resolved at
  restore time with nothing to probe for at run time. Never rasterizes.
- **Descriptor members (`Id`, `DisplayName`, `SupportedFormats`, and `Priority`)** — expose the
  stable identity selection and reporting use when this backend participates in an extraction.
- **`GetSelfTestCases()`** — contributes one case, `pdf-rendering.renderRoundTrip`, named distinctly
  from the managed backend's `pdf.parseRoundTrip` and `pdf.pageRendering` cases so existing
  case-name assertions stay valid. The case rasterizes the embedded `Resources/probe.pdf` (loaded
  through Core's `SelfTestProbe`), not a document it builds itself.

### Error Handling

If the delegated managed extraction reports `Unreadable`, this unit returns `Unreadable` unchanged (passing the
delegated outcome straight through) and does not attempt page rendering. If the pages cannot be counted (the injectable
page-count function, `PageRenderer.GetPageCount` by default, throws), the managed content already written stands, no
page is rendered, and this unit reports the single note "Pages could not be counted, so no page images were rendered."
rather than turning an otherwise good extraction into an unreadable one; cancellation during the count still propagates.
When page rendering was requested but no page was selected to render — an empty document, or a page range matching
nothing — this unit reports that outcome itself, as the single note "Page rendering was requested and a renderer was
available, but no pages were produced.", rather than relying on Core to infer it: Core cannot tell this unit's own
explanation apart from an unrelated note the delegated managed backend may already have recorded during its earlier
content phase, so this unit records the note from its own selected-page count instead. During rendering, cancellation
propagates; every other per-page rasterization fault (including an `OutOfMemoryException`, which the general exception
clause catches) is caught in place and grouped by its reason, and the run continues. A page whose `RenderedPage.Dpi` is
below the requested DPI is written as usual and recorded as reduced. After the loop the pipeline reports one note per
reason, `{Pages} could not be rasterized ({reason}).`, ordered by the first page each names. The page list follows the
PDF backend's wording rule: `Page 3`, `Pages 1 and 2`, `Pages 1, 2, and 4`, and past 20 pages
`Pages 1, 2, …, 20, and 7 more pages`. The reason is composed in this order: an `UnrenderablePageException`'s fixed
predicate, as `the page {predicate}`; the renderer's description (`PageRenderer.DescribeFailure`, a stable CanvasNet
token); otherwise `{ExceptionTypeName}: {message}`, where the message is sanitized — first line only, the framework's
`(Parameter '…')` suffix cut, every span in straight or typographic quotes replaced by an ellipsis (an unclosed quote
removes the rest), non-ASCII characters turned into spaces, whitespace collapsed, at most 100 characters cut on a word
boundary, and the trailing period dropped; and the type name alone when nothing but ellipses remains. The sanitizer
exists because CanvasNet quotes document-derived values in its messages and notes are read by a model, so a quoted span
would be a channel for planted text. No render fault reaches the caller as an exception.

The reduced pages are reported once, after the loop, as the inventory feature
`new ContentFeature("pages rendered at reduced resolution", n, "page rendered at reduced resolution")` with the
detail `{pages}; lowered from {requested} dpi to fit the 8,192-pixel image limit, down to {lowest} dpi`, using
the same page-list rule. It is an inventory count, not a note, because the notes-versus-inventory contract
keeps notes for what could not be done, and a reduced resolution is a deliberate choice that still produced
the page; `LookedFor` is false, so nothing is reported when no page was reduced.

### Dependencies

- **DemaConsulting.DocDown.Core** — the extractor contract, the sink, the options, and the self-test types.
- **DemaConsulting.DocDown.Pdf** — `PdfDocumentExtractor`, delegated to for the managed aspects.
- **PageRenderer** — the rasterization seam, which also counts pages (`GetPageCount`) to honor a page
  range and describes a render fault by CanvasNet's stable token (`DescribeFailure`). See *PageRenderer Design*.

### Callers

The engine, once per extraction it selects this backend for. The registration seam constructs it via
a factory.
