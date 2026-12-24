# DemaConsulting.DocDown.PowerPoint.Rendering Verification Design

This document describes the system-level verification strategy for `DemaConsulting.DocDown.PowerPoint.Rendering`,
the optional PowerPoint slide-rendering package.

## Verification Approach

`DemaConsulting.DocDown.PowerPoint.Rendering` is verified through system-level integration tests in
`DocDownPowerPointRenderingTests.cs` and focused unit tests per unit, all in
`DemaConsulting.DocDown.PowerPoint.Rendering.Tests`, running on xUnit v3 across net10.0 and net11.0.

### The central scenario produces a real rendered slide

The highest-value scenario renders the embedded probe presentation end to end and asserts each
produced `pages/pageNNNN.png` is a valid PNG — the PNG signature and a header with plausible
dimensions for the requested DPI — not merely that a file appeared. A file that exists but is not a
decodable image would satisfy a weaker check while failing the actual promise, so the check reads
the image structure rather than the directory listing.

### Every extraction scenario confirms the invariant layout

Every scenario that performs an extraction ends with `ContractAssert.LayoutPresent`, proving the
standard DocDown output layout exists on disk. This applies to the clean render, the two selection
scenarios, the page-range and DPI scenarios, and the forced fault-isolation scenarios, so a missing
core artifact or silently missing `pages/` output becomes a test failure rather than a review
finding.

### Selection is exercised both ways

Because the engine selects one backend, two scenarios assert the selection outcome directly: with
page rendering requested the rendering backend must win, since it is always available; without it
requested the lighter managed backend must win so rasterization is never touched. Unconditional
availability itself is verified in a companion unit scenario that asserts the extractor always
reports rendered-page support.

### A per-slide rasterization fault, and a slide-count fault, are proven to become notes, not exceptions

A real CanvasNet.Pptx fault cannot be produced reliably on cue, so both fault-isolation paths are
exercised by injecting delegates that throw, through the extractor's internal injectable-delegate
constructors. One scenario proves a per-slide rasterization fault still completes as `Produced`,
records one note per reason, such as `Slides 1 and 2 could not be rasterized: the renderer failed
(InvalidOperationException).`, produces no
image for those slides, and does not throw to the caller. A system scenario then renders a real slide
carrying an unsupported preset geometry, which the rasterizer leaves out while drawing the rest, and proves the slide
image is written and the omission note states the fixed reason for CanvasNet.Pptx's exception type rather than the
quoted preset name or any feature token. A second scenario proves a
slide-count fault
is reported once, as `Slides could not be counted, so no slide images were rendered.`, with the
delegated managed content (text, images, metadata) left intact.

### Test fixtures reuse the embedded self-test probe; no binary is duplicated

The test suite loads the real `Resources/probe.pptx` the production assembly embeds — the same file
`docdown --validate` rasterizes — via `DemaConsulting.DocDown.Core`'s public `SelfTestProbe.Load` helper, rather than
duplicating the binary in the test project. It is a real two-slide deck authored in Microsoft
PowerPoint, so the rasterizer is always exercised against a file a real producer wrote. The PNG
inspector reads only the signature and header. The graphics scenario appends three slides to that
same probe at test time, through the Open XML SDK, so they inherit its genuine theme, master, and
layout: a picture shaped as PowerPoint writes an inserted SVG (a red PNG fallback plus a blue SVG in an
`svgBlip` extension), a picture that carries only the blue SVG, and a native column chart whose
series caches the values 4, 7, and 9. Its pages are read pixel by pixel through CanvasNet's own PNG
codec, which the package already depends on, so the test proves what each slide shows.

## Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Rasterizer**: CanvasNet.Pptx, CanvasNet.Charts, CanvasNet.Svg, CanvasNet, System.Numerics.Tensors, FileScope, and
  the Fonts packages are fully managed and carry no runtime-identifier-specific asset, so the render scenarios exercise
  the real rasterizer on every operating system and framework in the CI matrix with no conditional skip path
- **Filesystem**: a per-test `TempScratch` folder holds the extraction output
- **Inputs**: the embedded `Resources/probe.pptx` the self-test reads, loaded through
  `SelfTestProbe.Load`, and that probe with graphics slides appended at test time; no other committed
  binary test fixtures and no network access
- **Determinism**: for the golden test, the run-varying timestamp and machine-specific lines are normalized
  so repeated runs are byte-comparable
- **Isolation**: each test owns its temporary folder and cleans it on dispose

## Acceptance Criteria

Per IEC 62304 §5.7.2, a system-level test run passes when:

- Every scenario below passes on every operating system and runtime in the CI matrix, with no
  unexpected exception, wrong exception type, or wrong return value.
- Every rendered slide is a valid PNG of plausible dimensions, not merely a file that exists.
- A slide carrying an SVG picture or a native chart renders to a page image that shows it: a picture that carries an SVG
  appears in the SVG's color, never its raster fallback's, whether or not it also carries a fallback, and a chart
  appears as one column per cached value; the managed extraction of the same deck delivers every slide's text and writes
  both the SVG and its raster fallback as images.
- Every extraction scenario ends with `ContractAssert.LayoutPresent`.
- A slide that would exceed the 8,192-pixel image limit at the requested DPI is rendered within it, at
  the largest whole DPI that fits, with no note and with a `slides rendered at reduced resolution`
  inventory count.
- No successful render scenario emits notes; forced per-slide faults emit one plain note per reason,
  `Slide N could not be rasterized: reason.`, naming at most 20 slides, for at most five reasons and one closing note
  for the slides of any further reasons, with a fixed reason chosen by the fault's exception type and no word of any
  fault message, feature token, or code, and still
  return `Produced`;
  a slide with an element the rasterizer leaves out is rendered and noted as
  `Slide N was rasterized with M elements left out: reason.` with the fixed reason for CanvasNet.Pptx's exception
  type; a forced
  slide-count fault emits
  the single note `Slides could not be counted, so no slide images were rendered.` and keeps the
  delegated managed content.
- A requested page range that selects no slide emits the single note
  `Page rendering was requested and a renderer was available, but no pages were produced.`, writes no page
  file, and still returns `Produced`.
- A page-renderer (this backend) is selected whenever page rendering is requested, and it is not
  selected when it is not.
- The availability probe is cheap, non-throwing, and unconditionally reports rendered-page support.
- Each of the five platform requirements is satisfied by a source-filtered result from the matching
  operating system or runtime; a result from another platform does not count.
- Two renders of the same presentation produce byte-identical slide images.

## Test Scenarios

Each scenario corresponds to one system requirement and names the real test method that evidences it.
The CanvasNet.Pptx, CanvasNet.Charts, CanvasNet.Svg, CanvasNet, System.Numerics.Tensors, FileScope, and Fonts OTS items
are verified by transitive evidence from these same scenarios; the exact tests are named in their OTS
verification documents.

### The probe presentation renders to valid PNG slides

**Test**: `DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages`

Proves the central promise: with both backends registered and rendering requested, this backend is
selected and every `pages/pageNNNN.png` is a valid PNG of plausible dimensions for the requested DPI.
Evidence for `DocDownPowerPointRendering-RendersSlidesToPng`, and the anchor for the platform
requirements.

### Slides carrying SVG pictures and a chart render what they show

**Test**: `DocDownPowerPointRendering_Render_SvgAndChartSlides_RendersGraphicsAndExtractsContent`

Runs the full engine with page rendering requested over the probe with the three graphics slides appended. Proves the
rendering backend produces the run with no note; the Office-shaped picture's page carries the SVG's blue and none of its
red fallback; the SVG-only picture's page carries the SVG's blue, which no raster in the deck supplies; and the chart's
page carries one colored column per cached value. It also proves the delegated managed extraction delivers each graphics
slide's text to `content.md` and writes the SVG and the PNG fallback to `images/` in their own encodings. The managed
PowerPoint extraction reads no chart data from a slide today, so only the chart slide's text is asserted. Evidence for
`DocDownPowerPointRendering-RendersSlideGraphics` and `DocDownPowerPointRendering-ManagedInputsDelegated`.

### Repeated rendering is byte-identical

**Test**: `DocDownPowerPointRendering_Render_Deterministic_ProducesByteIdenticalPages`

Proves two renders of the same presentation in the same environment produce byte-identical slide
images, so a consumer can diff two extractions meaningfully. Evidence for
`DocDownPowerPointRendering-Determinism`.

### The rendering backend wins when pages are requested

**Test**: `DocDownPowerPointRendering_Select_PagesRequested_RenderingBackendWins`

Proves selection prefers the rendering backend over the non-rendering managed backend when page
rendering is requested, that slides are produced, and that a clean render completes without notes.
Evidence for `DocDownPowerPointRendering-SelectedWhenPagesRequested`.

### The managed backend wins when pages are not requested

**Test**: `DocDownPowerPointRendering_Select_PagesNotRequested_BaseBackendWins`

Proves that with rendering not requested the lighter managed backend wins and produces no slide
images, so a plain extraction touches no rasterization code. Evidence for
`DocDownPowerPointRendering-BaseSelectedWhenNotRequested`.

### A requested page range restricts which slides render

**Test**: `DocDownPowerPointRendering_Render_PageRange_RestrictsRenderedPages`

Proves only the in-range slides are rasterized, named by their slide number. Evidence for
`DocDownPowerPointRendering-HonorsPageRange`.

### A higher DPI produces a larger slide image

**Test**: `DocDownPowerPointRendering_Render_HigherDpi_ProducesLargerPage`

Proves the requested DPI controls the raster: a higher-DPI render is strictly larger in both
dimensions than a lower-DPI render of the same slide. Evidence for
`DocDownPowerPointRendering-HonorsDpi`.

### Availability reporting is unconditional, cheap, and honest

**Test**: `PowerPointPageRenderingExtractor_ProbeAvailability_AnyEnvironment_ReportsUnconditionallyAvailable`

Proves the extractor always reports rendered-page support, cheaply and without throwing, since
CanvasNet.Pptx is fully managed and carries no runtime-identifier-specific asset. Evidence for
`DocDownPowerPointRendering-ReportsRenderedPagesAvailability` and
`DocDownPowerPointRendering-ProbeCheapAndSafe`.

### The managed aspects are delivered by delegation

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePngs`

Proves the backend delegates the managed aspects to `PowerPointOpenXmlExtractor` — content, images,
and metadata are written — and adds valid slide PNGs, so both the delegation and the rasterization
happen in one run. Evidence for `DocDownPowerPointRendering-ManagedInputsDelegated` and
`DocDownPowerPointRendering-RendersSlidesToPng`.

### Per-slide render faults become one note per reason without throwing

**Tests**: `PowerPointPageRenderingExtractor_ExtractAsync_TwoSlidesFailForOneReason_ReportsOneNote`,
`DocDownPowerPointRendering_Extract_DeeplyNestedGroupSlide_IsProducedWithRasterNote`,
`PowerPointPageRenderingExtractor_ExtractAsync_FaultMessageNamingDocumentValues_LeavesNamesOut`,
`PowerPointPageRenderingExtractor_ExtractAsync_ManyDistinctReasons_CapsTheNotes`

Prove a faulting rasterization function that fails both slides of the probe for one reason records the
single note `Slides 1 and 2 could not be rasterized: the renderer failed (InvalidOperationException).`,
produces no image, still returns `Produced`, and does not throw to the caller; that a real third slide whose group
shapes nest 5,000 levels deep, which CanvasNet.Pptx refuses as a whole, is noted as `Slide 3 could not be rasterized:
the renderer could not read the slide's data (InvalidDataException).` while slides 1 and 2 are still rendered; that a
message naming a relationship id,
a font, and a part path the document chose yields only the fixed reason
`the renderer could not read the slide's data (InvalidDataException)`, with no word of the message; and
that seven slides each failing with an exception type of its own give five notes and the closing note `Slides 6 and 7
could not be rasterized for 2 more reasons.` Evidence for
`DocDownPowerPointRendering-PerSlideFailureReportedAsNote`, `DocDownPowerPointRendering-PerSlideFailureContained`,
`DocDownPowerPointRendering-PerSlideFailureNotesGroupedByReason`,
`DocDownPowerPointRendering-PerSlideFailureNotesNameBoundedSlides` (through its unit requirement), and
`DocDownPowerPointRendering-PerSlideFailureReasonFixedPhrase`.

### A slide with an element the rasterizer cannot draw is rendered and the omission noted

**Test**: `DocDownPowerPointRendering_Extract_UnsupportedSlideContent_RendersSlideAndNotesOmission`

Proves a real third slide carrying a `smileyFace` preset geometry, which CanvasNet.Pptx does not draw, is still
rendered — all three slide images are written — and the left-out element is noted as `Slide 3 was rasterized with 1
element left out: the renderer does not support an element on the slide (PptxUnsupportedFeatureException).`, with
no word of the preset name, while the third slide's text is still extracted. Evidence for
`DocDownPowerPointRendering-OmittedElementsReportedAsNote` and the CanvasNet.Pptx OTS requirements
`DocDown-OTS-CanvasNetPptx-SkipsUnsupportedElements` and `DocDown-OTS-CanvasNetPptx-UnsupportedFeatureToken`.

### A slide-count fault becomes a single note and preserves delegated content

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_SlideCountFaults_ReportsNoteAndKeepsDelegatedContent`

Proves a faulting slide-count function is caught once, records the single note
`Slides could not be counted, so no slide images were rendered.`, still returns `Produced`, and keeps
the delegated managed content the base extractor already wrote. Evidence for
`DocDownPowerPointRendering-SlideCountFailureReportedAsNote`.

### An empty slide selection becomes a single note

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_PageRangeSelectsNoSlide_ReportsEmptyPagesNote`

Proves a requested page range that selects no slide (the probe deck has two slides; the test requests
slides 5 to 6) still completes as `Produced`, records the single note
`Page rendering was requested and a renderer was available, but no pages were produced.` from this
backend's own knowledge of the selection, writes no page file, and leaves the layout present. Evidence for
`DocDownPowerPointRendering-EmptySelectionReportedAsNote`.

### The rendered summary matches its committed golden

**Test**: `PowerPointRenderingGolden_Summary_ProbePresentation_MatchesCommittedGolden`

Renders the embedded probe presentation through the real backend and compares the resulting `summary.txt`,
byte for byte, against the committed golden `summary-powerpoint-rendering-probe.txt`. The
machine-specific lines (timestamp, scratch folder, source document, and the three host environment lines)
are normalized first. Regeneration requires `DOCDOWN_UPDATE_GOLDEN=1` and is refused in CI. This is
regression evidence for the whole report shape and is not linked to a single requirement.

### Concurrent renders do not interfere

**Test**: `SlideRenderer_Render_ConcurrentCalls_AllProduceValidPng`

Proves several renders driven in parallel all produce valid PNGs — the observable proof that opening
an independent document per call, with no shared mutable state in this package, lets concurrent
callers succeed without corrupting one another's output. Evidence for
`DocDownPowerPointRendering-ConcurrentRendersDoNotInterfere`.

### The registration seam is explicit, chainable, and CanvasNet-type-free

**Tests**: `AddPowerPointRendering_OnBuilder_RegistersRenderingExtractor`,
`AddPowerPointRendering_OnBuilder_ReturnsSameBuilderForChaining`,
`AddPowerPointRendering_NullBuilder_Throws`, `PublicApi_AllPublicMembers_ExposeNoCanvasNetTypes`

Prove the seam registers exactly the rendering extractor, returns the builder for chaining, rejects a
null builder at the call site, and exposes no CanvasNet.Pptx, CanvasNet.Charts, CanvasNet.Svg, or
CanvasNet type on the public surface. Evidence for `DocDownPowerPointRendering-Registration`.

### The self-test proves rendering genuinely rasterizes, unconditionally

**Test**: `PowerPointPageRenderingExtractor_GetSelfTestCases_AnyEnvironment_PassesRenderCase`

Proves the backend contributes a distinctly named render round-trip case that rasterizes the embedded
probe presentation and passes in every environment, since CanvasNet.Pptx carries no
environment-dependent failure mode. Evidence for `DocDownPowerPointRendering-SelfValidation`.

### A deck with a slide nested too deeply is still rendered (regression)

**Test**: `DocDownPowerPointRendering_Extract_DeeplyNestedSlideWithPages_IsProduced`

Extracts the probe with a third slide nested 303 levels deep, with page rendering requested, and proves the
rendering backend produced the result, rendered all three slides, and carried the managed reader's note that
the slide part was not read. A regression test with no requirement of its own: it proves the depth guard holds
on the delegated managed path. The nesting sits in a slide extension the rasterizer ignores, so every slide still
renders; nesting the rasterizer does walk is covered by
`DocDownPowerPointRendering_Extract_DeeplyNestedGroupSlide_IsProducedWithRasterNote`.

### Slides beyond the image size limit are rendered at reduced resolution

**Test**: `DocDownPowerPointRendering_Extract_AtMaximumDpi_CountsSlidesAtReducedResolution`

Renders the probe deck with its slide size set to 20 by 1 inches at the maximum DPI of 1200, which would be
24,000 pixels wide, and proves both slides are written no wider than 8,192 pixels, no note is recorded, and
the summary counts `2 slides rendered at reduced resolution (slides 1 and 2; lowered from 1200 dpi to fit the
8,192-pixel image limit, down to 409 dpi)`. Evidence for
`DocDownPowerPointRendering-OversizedSlidesReducedResolution`.

### A deck with a zero slide width keeps its text

**Test**: `DocDownPowerPointRendering_Extract_ZeroWidthSlideSize_ReportsCountNoteAndKeepsText`

A regression test with no linked requirement. CanvasNet.Pptx refuses to open a deck whose slide size is not
positive, so the slides cannot be counted; the test proves the run is `Produced`, records
`Slides could not be counted, so no slide images were rendered.`, writes no slide image, and still writes the
deck's text to `content.md`.

### A slide with deeply nested group shapes is noted and the deck still produced

**Test**: `DocDownPowerPointRendering_Extract_DeeplyNestedGroupSlide_IsProducedWithRasterNote`

Extracts, with rendering requested, the probe deck with a third slide whose group shapes nest 5,000 levels deep in the
shape tree, and proves the result is produced by the rendering backend with slides 1 and 2 rendered, the note "Slide 3
could not be rasterized: the renderer could not read the slide's data (InvalidDataException).", and the managed
reader's note that one slide
part was not read because it nests more than 256 levels deep. Evidence for
`DocDownPowerPointRendering-NestedGroupsContained`.
