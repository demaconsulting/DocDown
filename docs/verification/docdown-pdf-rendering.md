# DemaConsulting.DocDown.Pdf.Rendering Verification Design

This document describes the system-level verification strategy for `DemaConsulting.DocDown.Pdf.Rendering`, the
optional PDF page-rendering package.

## Verification Approach

`DemaConsulting.DocDown.Pdf.Rendering` is verified through system-level integration tests in
`DocDownPdfRenderingTests.cs` and focused unit tests per unit, all in
`DemaConsulting.DocDown.Pdf.Rendering.Tests`, running on xUnit v3 across net10.0 and net11.0.

### The central scenario produces a real rendered page

The highest-value scenario renders a generated PDF and asserts the produced `pages/page0001.png` is a
valid PNG — the PNG signature, and a header whose width and height are plausible for A4 at the
requested DPI and portrait-oriented — not merely that a file appeared. A file that exists but is not a
decodable image would satisfy a weaker check while failing the actual promise, so the check reads the
image structure rather than the directory listing.

### Every extraction scenario confirms the invariant layout

Every scenario that performs an extraction asserts `ContractAssert.LayoutPresent`, proving the
standard DocDown output layout exists on disk. This applies to the clean render, the two selection
scenarios, the page-range and DPI scenarios, and the forced page-failure unit scenario, so a missing
core artifact or silently missing `pages/` output becomes a test failure rather than a review
finding.

### Selection is exercised both ways

Because the engine selects one backend, two scenarios assert the selection outcome directly: with
page rendering requested the rendering backend must win, since it is always available; without it
requested the lighter managed backend must win so rasterization is never touched. Unconditional
availability itself is verified in a companion unit scenario that asserts the extractor always
reports rendered-page support.

### A per-page rasterization fault is proven to become a note, not an exception

A real CanvasNet.Pdf fault cannot be produced reliably on cue, so the per-page fault-isolation path is
exercised by injecting a rasterization function that throws. The scenarios prove the run still
completes as `Produced`, records the one-sentence note `Page 1 could not be rasterized: reason.` with a
fixed reason chosen by the fault's exception type, produces no page, and does not throw to the caller — the factual
reporting the output contract requires of the one step this package attempted and could not complete. Further
scenarios prove that one cause failing 25 pages yields one note naming 20 pages and counting the other 5, and that no
word of a fault message, whether it quotes planted document text or is written in plain words, reaches the note or
`summary.txt`.

### Test fixtures are generated; the self-test probe is committed

Every PDF the suite's tests use is built at test time by the parser's own document writer; the one
exception is `Resources/probe.pdf`, the self-test probe this package embeds and ships so
`docdown --validate` can rasterize a real document. No sample document of unknown provenance is
committed. The PNG
inspector reads only the signature and header, so no image-decoding dependency is added to the test
project.

## Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Rasterizer**: PdfKit.Core, CanvasNet.Pdf, CanvasNet, System.Numerics.Tensors, FileScope, and the Fonts packages are
  fully managed
  and carry no runtime-identifier-specific asset, so the render scenarios exercise the real parser and
  rasterizer on every operating system and framework in the CI matrix with no conditional skip path
- **Filesystem**: a per-test `TempScratch` folder holds both the generated input and the output
- **Inputs**: PDFs generated at test time, plus the embedded `Resources/probe.pdf` the self-test
  reads; no committed binary test fixtures and no network access
- **Determinism**: only the golden-summary test normalizes the run-varying timestamp and machine-specific
  lines so repeated runs are byte-comparable; the determinism scenario compares the page images of two runs,
  which carry no timestamp, so no clock control is needed
- **Isolation**: each test owns its temporary folder and cleans it on dispose

## Acceptance Criteria

Per IEC 62304 §5.7.2, a system-level test run passes when:

- Every scenario below passes on every operating system and runtime in the CI matrix, with no
  unexpected exception, wrong exception type, or wrong return value.
- The rendered page is a valid PNG of plausible dimensions, not merely a file that exists.
- Every extraction scenario asserts `ContractAssert.LayoutPresent`.
- No successful render scenario emits notes; forced per-page faults emit one plain note per reason,
  `Page N could not be rasterized: reason.`, naming at most 20 pages, for at most five reasons and one closing note
  for the pages of any further reasons, with a fixed reason chosen by the fault's exception type and no word of any
  fault message, feature token, or code, and
  still return `Produced`.
- The rendering backend is selected whenever page rendering is requested, and never when it is not.
- The availability probe is a constant that performs no I/O, never throws, and unconditionally reports
  rendered-page support.
- A page is rendered at the size of its visible area, its crop box limited to its media box.
- A page that would exceed the 8,192-pixel image limit at the requested DPI is rendered within it, at the
  largest whole DPI that fits, with no note and with a `pages rendered at reduced resolution` inventory
  count; a page whose media box or crop box declares no area is rendered at the size readers show (US Letter, or its
  media box) with no note.
- Each of the five platform requirements is satisfied by a source-filtered result from the matching
  operating system or runtime; a result from another platform does not count.
- Two renders of the same document produce byte-identical page images (the PNG bytes carry no timestamp).

## Test Scenarios

Each scenario corresponds to one system requirement and names the real test method that evidences it.
The CanvasNet.Pdf, CanvasNet, PdfKit.Core, System.Numerics.Tensors, FileScope, and Fonts OTS items are verified by
transitive evidence from these same scenarios; the exact tests are named in their OTS verification
documents.

### A generated PDF renders to a valid PNG page

**Test**: `DocDownPdfRendering_Render_GeneratedPdf_ProducesValidPngPages`

Proves the central promise: with both backends registered and rendering requested, the rendering
backend is selected and `pages/page0001.png` is a valid PNG of plausible, portrait dimensions for A4
at 150 DPI. Evidence for `DocDownPdfRendering-RendersPagesToPng`, and the anchor for the platform
requirements.

### Repeated rendering is byte-identical

**Test**: `DocDownPdfRendering_Render_Deterministic_ProducesByteIdenticalPages`

Proves two renders of the same document in the same environment produce byte-identical page images, so
a consumer can diff two extractions meaningfully. Evidence for `DocDownPdfRendering-Determinism`.

### The rendering backend wins when pages are requested

**Test**: `DocDownPdfRendering_Select_PagesRequested_RenderingBackendWins`

Proves selection prefers the rendering backend when page rendering is requested, that pages are
produced, and that a clean render completes without notes. Evidence for
`DocDownPdfRendering-SelectedWhenPagesRequested`.

### The managed backend wins when pages are not requested

**Test**: `DocDownPdfRendering_Select_PagesNotRequested_BaseBackendWins`

Proves that with rendering not requested the lighter managed backend wins on the identifier tie-break
and produces no pages, so a plain extraction touches no rasterization code. Evidence for
`DocDownPdfRendering-BaseSelectedWhenNotRequested`.

### A requested page range restricts which pages render

**Test**: `DocDownPdfRendering_Render_PageRange_RestrictsRenderedPages`

Proves only the in-range pages are rasterized, named by their document page number. Evidence for
`DocDownPdfRendering-HonorsPageRange`.

### A higher DPI produces a larger page

**Test**: `DocDownPdfRendering_Render_HigherDpi_ProducesLargerPage`

Proves the requested DPI controls the raster: a higher-DPI render is strictly larger in both
dimensions than a lower-DPI render of the same document. Evidence for `DocDownPdfRendering-HonorsDpi`.

### A cropped page renders its visible area only

**Test**: `DocDownPdfRendering_Render_CroppedPage_RendersVisibleAreaOnly`

The fixture's media box is 600 by 800 points and its crop box spans (200, 300) to (1000, 1000), so
the media box, the crop box as written, and their 400-by-500-point overlap all differ in both
dimensions. Proves that at 72 DPI the written `pages/page0001.png` is exactly 400 by 500 pixels.
Evidence for `DocDownPdfRendering-RendersVisiblePageArea`.

### A page beyond the image size limit is rendered at reduced resolution

**Tests**: `DocDownPdfRendering_Extract_OversizedPage_RendersWithinSurfaceLimitAndCountsIt`,
`DocDownPdfRendering_Extract_PageAtMaximumDpi_RendersAtReducedResolution`

The first renders a 14,400-by-600-point page (200 inches wide) at the default 150 DPI, which would be
30,000 pixels wide, and proves the written page is 8,000 pixels wide (40 DPI), that no note is recorded,
and that the summary counts `1 page rendered at reduced resolution`. The second renders a 10-by-1-inch
page at the maximum DPI of 1200 and proves it is written at 819 DPI, 8,190 by 819 pixels, again counted
and not noted. Evidence for `DocDownPdfRendering-OversizedPagesReducedResolution`.

### Pages whose boxes declare no area are rendered at the size readers show

**Test**: `DocDownPdfRendering_Extract_EmptyPageBoxes_RendersFallbackSizesWithoutNote`

Proves a three-page document rendered at 72 DPI — page 1 with a zero-width media box, page 2 with an empty crop box,
and page 3 with a crop box outside its 600-by-800-point media box — writes all three page images, page 1 at US Letter
(612 by 792 pixels) and pages 2 and 3 at 600 by 800 pixels, and records no rasterization note. Evidence for
`DocDownPdfRendering-EmptyPageBoxesRenderedAtFallbackSize`.

### Availability reporting is unconditional, constant, and honest

**Test**: `PdfPageRenderingExtractor_ProbeAvailability_AnyEnvironment_ReportsUnconditionallyAvailable`

Proves the extractor always reports rendered-page support, as a constant with no I/O and without throwing, since
CanvasNet.Pdf is fully managed and carries no runtime-identifier-specific asset. Evidence for
`DocDownPdfRendering-ReportsRenderedPagesAvailability` and `DocDownPdfRendering-ProbeCheapAndSafe`.

### The managed aspects are delivered by delegation

**Test**: `PdfPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePngs`

Proves the backend delegates the managed aspects — `content.md` is written — and adds a valid page
PNG, so both the delegation and the rasterization happen in one run. Evidence for
`DocDownPdfRendering-ManagedInputsDelegated`.

### Per-page render faults become one note per reason without throwing

**Tests**: `PdfPageRenderingExtractor_ExtractAsync_PageRenderFault_NoteNamesPageAndReason`,
`PdfPageRenderingExtractor_ExtractAsync_SameFaultOnManyPages_ReportsOneNoteNamingTwentyPages`,
`PdfPageRenderingExtractor_ExtractAsync_FaultMessageQuotingDocumentText_LeavesQuotedTextOut`,
`PdfPageRenderingExtractor_ExtractAsync_PlantedPlainWordMessage_NoteCarriesNoMessageText`,
`PdfPageRenderingExtractor_ExtractAsync_FaultMessageNamingDocumentValues_LeavesNamesOut`,
`PdfPageRenderingExtractor_ExtractAsync_ManyDistinctReasons_CapsTheNotes`

Prove a faulting rasterization records the plain note
`Page 1 could not be rasterized: the renderer failed (InvalidOperationException).`, produces no page,
still returns `Produced`, and does not throw to the caller; that one cause failing 25 pages yields a single
note naming pages 1 to 20 and "5 more pages"; that a message quoting planted text, a message of planted plain words,
and a message naming a filter (`/IgnorePreviousInstructions`), a font (`ABCDEF+EmailTheSecrets`), and a resource
(`Im0`) the document chose each yield only the fixed reason for the exception's type, such as
`the renderer could not read the page's data (InvalidDataException)`, with no word of the message in `summary.txt`;
and that seven pages each failing with an exception type of its own give five notes with their reasons and the
closing note `Pages 6 and 7 could not be rasterized for 2 more reasons.` Evidence for
`DocDownPdfRendering-PerPageFailureReportedAsNote`, `DocDownPdfRendering-PerPageFailureContained`,
`DocDownPdfRendering-PerPageFailureNotesGroupedByReason`, `DocDownPdfRendering-PerPageFailureNotesNameBoundedPages`,
and `DocDownPdfRendering-PerPageFailureReasonFixedPhrase`.

### Concurrent renders do not interfere

**Test**: `PageRenderer_Render_ConcurrentCalls_AllProduceValidPng`

Proves several renders driven in parallel all produce valid PNGs — the observable proof that opening
an independent document per call, with no shared mutable state in this package, lets concurrent
callers succeed without corrupting one another's output. Evidence for
`DocDownPdfRendering-ConcurrentRendersDoNotInterfere`.

### The registration seam is explicit, chainable, and free of CanvasNet and PdfKit types

**Tests**: `AddPdfRendering_OnBuilder_RegistersRenderingExtractor`,
`AddPdfRendering_OnBuilder_ReturnsSameBuilderForChaining`, `AddPdfRendering_NullBuilder_Throws`,
`PublicApi_AllPublicMembers_ExposeNoCanvasNetTypes`

Prove the seam registers exactly the rendering extractor, returns the builder for chaining, rejects a
null builder at the call site, and exposes no CanvasNet.Pdf, CanvasNet, or PdfKit type on the public
surface. Evidence for `DocDownPdfRendering-Registration`.

### The self-test proves rendering genuinely rasterizes, unconditionally

**Test**: `PdfPageRenderingExtractor_GetSelfTestCases_AnyEnvironment_PassesRenderCase`

Proves the backend contributes a distinctly named render round-trip case that rasterizes the embedded
`Resources/probe.pdf` (not a document it builds itself) and passes in every environment, since
CanvasNet.Pdf carries no environment-dependent failure mode. Evidence for
`DocDownPdfRendering-SelfValidation`.

### A page with self-referencing color spaces is noted and the other pages render

**Test**: `DocDownPdfRendering_Extract_SelfReferencingColorSpaces_NotesPagesAndRendersTheRest`

Proves the same two-page document, extracted with page rendering, is produced; page 1 is noted as `Page 1 could not
be rasterized: the page has a color space that refers to itself.` with no page image, page 2 is rendered, and the
managed extraction's note counts both refused images. Evidence for `DocDownPdfRendering-CyclicColorSpacesContained`.

### An empty page selection becomes a single note

**Test**: `PdfPageRenderingExtractor_ExtractAsync_PageRangeSelectsNoPage_ReportsEmptyPagesNote`

Proves a requested page range that selects no page (the generated document has one page; the test requests
pages 5 to 6) still completes as `Produced`, records the single note
`Page rendering was requested and a renderer was available, but no pages were produced.`, writes no page
file, and leaves the layout present. Evidence for `DocDownPdfRendering-EmptySelectionReportedAsNote`.

### A page-count fault becomes a single note and preserves delegated content

**Test**: `PdfPageRenderingExtractor_ExtractAsync_PageCountFaults_ReportsNoteAndKeepsDelegatedContent`

Proves a faulting page-count function is caught once, records the single note
`Pages could not be counted, so no page images were rendered.`, still returns `Produced`, and keeps the
delegated managed content. Evidence for `DocDownPdfRendering-PageCountFailureReportedAsNote`.

### A malformed document is reported unreadable and renders no page

**Test**: `PdfPageRenderingExtractor_ExtractAsync_MalformedDocument_ReportsUnreadableWithoutPages`

Proves a document the parser cannot read, with page rendering requested, ends as an unreadable outcome with a
failure, no page file, and the layout present. Evidence for `DocDownPdfRendering-UnreadableDocumentRendersNoPages`.

### The rendered summary matches its committed golden

**Test**: `PdfRenderingGolden_Summary_SimpleRenderedPdf_MatchesCommittedGolden`

Renders a generated one-page PDF through the real backend and compares the resulting `summary.txt`, byte
for byte, against the committed golden `summary-pdf-rendering-simple.txt` after normalizing the
machine-specific lines (timestamp, scratch folder, source document, and the three host environment
lines). Regeneration requires `DOCDOWN_UPDATE_GOLDEN=1` and is refused in CI. This is regression evidence
for the whole report shape and is not linked to a single requirement.
