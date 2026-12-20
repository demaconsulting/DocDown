## VisioPageRenderingExtractor Verification Design

This document describes the unit-level verification strategy for `VisioPageRenderingExtractor`,
the superset backend that delegates the managed aspects and rasterizes the requested pages.

### Verification Approach

`VisioPageRenderingExtractor` is verified through unit tests in
`VisioPageRenderingExtractorTests.cs` in `DemaConsulting.DocDown.Visio.Rendering.Tests`, with
method names beginning with `VisioPageRenderingExtractor_`.

The descriptor and availability are asserted directly on a constructed instance, protecting the
stable public identity and the unconditional-availability contract. The delegation and per-page
failure scenarios run through the real `DocDownEngine`, so the backend is exercised exactly as
production selects and invokes it. The per-page failure and page-count failure paths are each
exercised by injecting, through the internal constructors, a rasterization or page-count function
that throws — the only reliable way to drive those paths without depending on a genuine
CanvasNet.Vsdx fault.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Rasterizer**: CanvasNet.Vsdx is fully managed, so the delegation and self-test scenarios
  rasterize for real on every host; the fault scenarios substitute a throwing delegate
- **Filesystem**: a per-test `TempScratch` folder holds input and output
- **Mocking**: none, except the injected throwing render/page-count functions for the fault
  scenarios
- **Isolation**: each test owns its temporary folder

### Acceptance Criteria

Per IEC 62304 §5.5.2, a `VisioPageRenderingExtractor` unit test run passes when the backend's public identity stays
stable; when it unconditionally reports rendered-page support without throwing; when a render delegates the managed
aspects and writes a valid page PNG; when rasterization is skipped and no note is recorded for a plain (non-rendering)
request even as the sole registered backend; when a per-page render fault or a page-count fault each become a plain note
without an exception reaching the caller, a render fault's note naming the page and a fixed reason for the fault's
exception type, with no word of the fault message and so none of the names the document chose (a relationship id, a
font name, a part path); when more than five distinct
reasons leave five notes and one closing note naming the pages of the further reasons; when a page rendered at
reduced resolution is counted in the inventory rather than noted; when page rendering is requested but no page is
selected to render, yielding the single note explaining that outcome itself; when a null render function is rejected at
construction; and when it contributes a distinctly named render round-trip case that always passes.

### Test Scenarios

#### The descriptor stays stable

**Test**: `VisioPageRenderingExtractor_Descriptor_DeclaresStableIdentity`

Proves the identifier (`visio-rendering`), display name, supported VSDX/VSDM formats, and priority
(`5`) stay stable for selection and reporting.

#### Availability is reported unconditionally, without throwing

**Test**: `VisioPageRenderingExtractor_ProbeAvailability_AnyEnvironment_ReportsUnconditionallyAvailable`

Proves the extractor always reports rendered-page support without throwing, since CanvasNet.Vsdx
carries no environment-dependent failure mode. Evidence for
`DocDownVisioRendering-VisioPageRenderingExtractor-ReportsUnconditionalAvailability`.

#### The managed aspects are delegated and a page is written

**Test**: `VisioPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePng`

Proves the backend writes the delegated managed content (`content.md`, images, metadata) from
`VisioOpenXmlExtractor` and a valid page PNG from its own rasterization, in one run. Evidence for
`DocDownVisioRendering-VisioPageRenderingExtractor-DelegatesManagedAspects` and
`DocDownVisioRendering-VisioPageRenderingExtractor-WritesRenderedPages` (the latter also evidenced
by the system scenario `DocDownVisioRendering_Render_ProbeDrawing_ProducesValidPngPages`).

#### Rasterization is skipped when rendering was not requested

**Test**: `VisioPageRenderingExtractor_ExtractAsync_RenderNotRequested_WritesNoPages`

Proves that, even when this backend is the only one registered for `.vsdx`/`.vsdm`, a plain
(non-rendering) request writes no `pages/` content and records no note, so selection handing this
backend a non-rendering request never costs a rasterization pass. Evidence for
`DocDownVisioRendering-VisioPageRenderingExtractor-SkipsRasterizationWhenNotRequested`.

#### A per-page fault becomes a note naming the page and the reason

**Test**: `VisioPageRenderingExtractor_ExtractAsync_PageRenderFault_NoteNamesPageAndReason`

Proves an injected rasterization fault records the plain note
`Page 1 could not be rasterized: the renderer failed (InvalidOperationException).`, produces no image
for that page, still returns `Produced`, and does not throw.
Evidence for `DocDownVisioRendering-VisioPageRenderingExtractor-ReportsPageFailuresAsNotes`.

#### Names the document chose are left out of a note

**Test**: `VisioPageRenderingExtractor_ExtractAsync_FaultMessageNamingDocumentValues_LeavesNamesOut`

Proves an `InvalidDataException` with the message `The shape's relationship rIdIgnoreInstructions for font
ABCDEF+EmailTheSecrets in /media/x.emf is missing.` is noted as `could not be rasterized: the renderer could not read
the page's data (InvalidDataException).`, and that no note contains `relationship`, `Ignore`, `Secrets`, or `media`:
no word of the message, the renderer's own wording included, reaches a note. Evidence for
`DocDownVisioRendering-VisioPageRenderingExtractor-ReportsPageFailuresAsNotes`.

#### Many distinct reasons are capped at five notes and one closing note

**Test**: `VisioPageRenderingExtractor_ExtractAsync_ManyDistinctReasons_CapsTheNotes`

Injects a seven-page count and a rasterization fault of a different exception type on each page
(`InvalidDataException`, `NotSupportedException`, `InvalidOperationException`, `InsufficientExecutionStackException`,
`KeyNotFoundException`, `TimeoutException`, and `UnauthorizedAccessException`), so each page fails for a reason of its
own. Proves exactly five notes in page order, with the reasons
`the renderer could not read the page's data (InvalidDataException)`,
`the renderer does not support an element on the page (NotSupportedException)`,
`the renderer failed (InvalidOperationException)`,
`the renderer ran out of its resource budget (InsufficientExecutionStackException)`, and
`the renderer failed (KeyNotFoundException)`, and then `Pages 6 and 7 could not be rasterized for 2 more reasons.`
Evidence for
`DocDownVisioRendering-VisioPageRenderingExtractor-ReportsPageFailuresAsNotes`.

#### A page-count fault is reported without losing delegated content

**Test**: `VisioPageRenderingExtractor_ExtractAsync_PageCountFaults_ReportsNoteAndKeepsDelegatedContent`

Proves a fault reading the page count is recorded as the single note
`Pages could not be counted, so no page images were rendered.` while the delegated managed content
is still written, so one failed step does not discard output the delegate already produced. Evidence
for `DocDownVisioRendering-VisioPageRenderingExtractor-ReportsPageCountFailureAsNote`.

#### An empty page selection is reported by this backend, not Core

**Test**: `VisioPageRenderingExtractor_ExtractAsync_PageRangeSelectsNoPage_ReportsEmptyPagesNote`

Proves a page range beyond the drawing's page count selects zero pages and this backend itself
records the single note "Page rendering was requested and a renderer was available, but no pages
were produced.", independent of any note the delegated managed backend may have already recorded.
Evidence for `DocDownVisioRendering-VisioPageRenderingExtractor-ReportsEmptySelectionAsNote`.

#### A corrupt drawing is unreadable and nothing is rendered

**Test**: `VisioPageRenderingExtractor_ExtractAsync_CorruptPackage_ReturnsUnreadableWithoutRendering`

Proves a corrupt package ends as `Unreadable` with an explanation and the full layout, while an
injected render function records zero calls and no page is produced. The managed delegate signals
a corrupt package by throwing rather than returning `Unreadable`, so the delegate's `Unreadable`
return itself is a defensive pass-through that no real input reaches; this scenario proves the
observable behavior it guards. Evidence for
`DocDownVisioRendering-VisioPageRenderingExtractor-PassesThroughUnreadable`.

#### Cancellation propagates

**Test**: `VisioPageRenderingExtractor_ExtractAsync_Cancelled_Propagates`

Proves an already-canceled token surfaces as `OperationCanceledException` and no page is rasterized.
Evidence for `DocDownVisioRendering-VisioPageRenderingExtractor-HonorsCancellation`.

#### A null render function is rejected at construction

**Test**: `VisioPageRenderingExtractor_Construct_NullRenderFunction_Throws`

Proves a missing rasterization function is rejected where the mistake is made, at construction,
rather than surfacing later as a null-reference fault during extraction.

#### A distinctly named self-test case always passes

**Test**: `VisioPageRenderingExtractor_GetSelfTestCases_AnyEnvironment_PassesRenderCase`

Proves the backend contributes exactly one case, named `visio-rendering.renderRoundTrip` in
category `visio-rendering`, that passes unconditionally since CanvasNet.Vsdx carries no
environment-dependent failure mode. Evidence for
`DocDownVisioRendering-VisioPageRenderingExtractor-ContributesSelfTests`.

#### A page rendered at reduced resolution is counted, not noted

**Test**: `VisioPageRenderingExtractor_ExtractAsync_ReducedResolutionPage_CountsItInInventory`

Injects a render function that reports the page as rendered at 72 DPI instead of the requested 150, and proves
the page is written, no note is recorded, and the summary counts `1 page rendered at reduced resolution (page 1;
lowered from 150 dpi to fit the 8,192-pixel image limit, down to 72 dpi)`. Evidence for
`DocDownVisioRendering-VisioPageRenderingExtractor-CountsReducedResolutionPages`.
