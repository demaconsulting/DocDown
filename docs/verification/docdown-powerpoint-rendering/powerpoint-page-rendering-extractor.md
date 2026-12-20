## PowerPointPageRenderingExtractor Verification Design

This document describes the unit-level verification strategy for `PowerPointPageRenderingExtractor`,
the superset backend that delegates the managed aspects and rasterizes the requested slides.

### Verification Approach

`PowerPointPageRenderingExtractor` is verified through unit tests in
`PowerPointPageRenderingExtractorTests.cs` in `DemaConsulting.DocDown.PowerPoint.Rendering.Tests`,
with method names beginning with `PowerPointPageRenderingExtractor_`.

The descriptor and availability are asserted directly on a constructed instance, protecting the
stable public identity and the unconditional-availability contract. The delegation and per-slide
failure scenarios run through the real `DocDownEngine`, so the backend is exercised exactly as
production selects and invokes it. The per-slide failure and slide-count failure paths are each
exercised by injecting, through the internal constructors, a rasterization or slide-count function
that throws — the only reliable way to drive those paths without depending on a genuine
CanvasNet.Pptx fault.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Rasterizer**: CanvasNet.Pptx is fully managed, so the delegation and self-test scenarios
  rasterize for real on every host; the fault scenarios substitute a throwing delegate
- **Filesystem**: a per-test `TempScratch` folder holds input and output
- **Mocking**: none, except the injected throwing render/slide-count functions for the fault
  scenarios
- **Isolation**: each test owns its temporary folder

### Acceptance Criteria

Per IEC 62304 §5.5.2, a `PowerPointPageRenderingExtractor` unit test run passes when the backend's public identity stays
stable; when it unconditionally reports rendered-page support without throwing; when a render delegates the managed
aspects and writes valid slide PNGs; when rasterization is skipped and no note is recorded for a plain (non-rendering)
request even as the sole registered backend; when a per-slide render fault or a slide-count fault each become a plain
note without an exception reaching the caller, with slides that fail for one reason named in one note with that reason
and a slide DocDown found unrenderable noted with its fixed reason in slide terms; when a fault message's names the
document chose (a relationship id, a font name, a part path) are replaced by ellipses; when more than five distinct
reasons leave five notes and one closing note naming the slides of the further reasons; when a slide rendered at reduced
resolution is counted in the inventory rather than noted; when page rendering is requested but no slide is selected to
render, yielding the single note explaining that outcome itself; when a null render function is rejected at
construction; and when it contributes a distinctly named render round-trip case that always passes.

### Test Scenarios

#### The descriptor stays stable

**Test**: `PowerPointPageRenderingExtractor_Descriptor_DeclaresStableIdentity`

Proves the identifier (`powerpoint-rendering`), display name, supported PPTX format, and priority
(`5`) stay stable for selection and reporting.

#### Availability is reported unconditionally, without throwing

**Test**: `PowerPointPageRenderingExtractor_ProbeAvailability_AnyEnvironment_ReportsUnconditionallyAvailable`

Proves the extractor always reports rendered-page support without throwing, since CanvasNet.Pptx
carries no environment-dependent failure mode. Evidence for
`DocDownPowerPointRendering-PowerPointPageRenderingExtractor-ReportsUnconditionalAvailability`.

#### The managed aspects are delegated and slides are written

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_RenderRequested_WritesPagePngs`

Proves the backend writes the delegated managed content (`content.md`, images, metadata) from
`PowerPointOpenXmlExtractor` and a valid slide PNG for each slide from its own rasterization, in one
run. Evidence for `DocDownPowerPointRendering-PowerPointPageRenderingExtractor-DelegatesManagedAspects`
and `DocDownPowerPointRendering-PowerPointPageRenderingExtractor-WritesRenderedPages` (the latter also
evidenced by the system scenario
`DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages`).

#### Rasterization is skipped when rendering was not requested

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_RenderNotRequested_WritesNoPages`

Proves that, even when this backend is the only one registered for `.pptx`, a plain (non-rendering)
request writes no `pages/` content and records no note, so selection handing this backend a
non-rendering request never costs a rasterization pass. Evidence for
`DocDownPowerPointRendering-PowerPointPageRenderingExtractor-SkipsRasterizationWhenNotRequested`.

#### Slides that fail for one reason become one note

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_TwoSlidesFailForOneReason_ReportsOneNote`

Proves an injected rasterization fault on both slides records exactly one rasterization note,
`Slides 1 and 2 could not be rasterized (InvalidOperationException: simulated render fault).`, produces no
image, still returns `Produced`, and does not throw.
Evidence for `DocDownPowerPointRendering-PowerPointPageRenderingExtractor-ReportsSlideFailuresAsNotes`.

#### Names the document chose are left out of a fault message

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_FaultMessageNamingDocumentValues_LeavesNamesOut`

Proves the message `The shape's relationship rIdIgnoreInstructions for font ABCDEF+EmailTheSecrets in /media/x.emf is
missing.` is noted as `could not be rasterized (InvalidDataException: The shape's relationship … for font … in … is
missing).`, and that no note contains `Ignore`, `Secrets`, or `media`: the relationship id, the font name, and the part
path are replaced by ellipses, while the possessive `shape's` is kept as wording. Evidence for
`DocDownPowerPointRendering-PowerPointPageRenderingExtractor-ReportsSlideFailuresAsNotes`.

#### Many distinct reasons are capped at five notes and one closing note

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_ManyDistinctReasons_CapsTheNotes`

Injects a seven-slide count and a rasterization fault whose message carries the slide's own row number, so each slide
fails for a reason of its own. Proves exactly five notes, `Slide 1` to `Slide 5` with their reasons in slide order,
and then `Slides 6 and 7 could not be rasterized for 2 more reasons.` Evidence for
`DocDownPowerPointRendering-PowerPointPageRenderingExtractor-ReportsSlideFailuresAsNotes`.

#### A slide-count fault is reported without losing delegated content

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_SlideCountFaults_ReportsNoteAndKeepsDelegatedContent`

Proves a fault reading the slide count is recorded as the single note
`Slides could not be counted, so no slide images were rendered.` while the delegated managed content
is still written, so one failed step does not discard output the delegate already produced. Evidence
for `DocDownPowerPointRendering-PowerPointPageRenderingExtractor-ReportsSlideCountFailureAsNote`.

#### An empty slide selection is reported by this backend, not Core

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_PageRangeSelectsNoSlide_ReportsEmptyPagesNote`

Proves a page range beyond the presentation's slide count selects zero slides and this backend
itself records the single note "Page rendering was requested and a renderer was available, but no
pages were produced.", independent of any note the delegated managed backend may have already
recorded. Evidence for
`DocDownPowerPointRendering-PowerPointPageRenderingExtractor-ReportsEmptySelectionAsNote`.

#### A null render function is rejected at construction

**Test**: `PowerPointPageRenderingExtractor_Construct_NullRenderFunction_Throws`

Proves a missing rasterization function is rejected where the mistake is made, at construction,
rather than surfacing later as a null-reference fault during extraction.

#### A distinctly named self-test case always passes

**Test**: `PowerPointPageRenderingExtractor_GetSelfTestCases_AnyEnvironment_PassesRenderCase`

Proves the backend contributes exactly one case, named `powerpoint-rendering.renderRoundTrip` in
category `powerpoint-rendering`, that passes unconditionally since CanvasNet.Pptx carries no
environment-dependent failure mode. Evidence for
`DocDownPowerPointRendering-PowerPointPageRenderingExtractor-ContributesSelfTests`.

#### A slide DocDown finds unrenderable is noted in slide terms

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_UnrenderableSlide_NotesReasonInSlideTerms`

Injects a render function that throws DocDown's `UnrenderablePageException` with the predicate
`has zero width or height` and proves the note reads
`Slides 1 and 2 could not be rasterized (the slide has zero width or height).` Evidence for
`DocDownPowerPointRendering-PowerPointPageRenderingExtractor-ReportsSlideFailuresAsNotes`.

#### A slide rendered at reduced resolution is counted, not noted

**Test**: `PowerPointPageRenderingExtractor_ExtractAsync_ReducedResolutionSlide_CountsItInInventory`

Injects a render function that reports slide 1 as rendered at 72 DPI instead of the requested 150, and proves
both slides are written, no note is recorded, and the summary counts `1 slide rendered at reduced resolution
(slide 1; lowered from 150 dpi to fit the 8,192-pixel image limit, down to 72 dpi)`. Evidence for
`DocDownPowerPointRendering-PowerPointPageRenderingExtractor-CountsReducedResolutionSlides`.
