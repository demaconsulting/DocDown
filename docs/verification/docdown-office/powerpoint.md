# DemaConsulting.DocDown.PowerPoint Verification Design

This document describes the subsystem-level verification strategy for `DemaConsulting.DocDown.PowerPoint`, the
PowerPoint extraction subsystem.

## Verification Approach

`DemaConsulting.DocDown.PowerPoint` is verified through subsystem-level integration tests in `DocDownPowerPointTests.cs`
and unit tests per unit in `DemaConsulting.DocDown.Office.Tests`.

### Every extraction test reconciles against the filesystem

Every scenario that performs an extraction ends with layout assertions proving the invariant output
folders and files are present on disk. This is the highest-value assertion available to this subsystem:
it makes a dishonest extraction a test failure rather than a review finding, and it applies to both
clean `Produced` runs and `Unreadable` runs. The legacy `.ppt` refusal scenario is checked the same
way, so the structured unreadable layout is verified alongside successful modern-deck extractions.
Beyond the layout, each scenario asserts the extraction outcome, the inventory counts written into
`summary.txt` and `manifest.json`, and the exact set of notes the run recorded.

### One reader, one emitter

The subsystem ships one backend. The managed Open XML backend reads a deck into the reader-neutral
model and drives the content emitter, so every mapping decision is made in exactly one place and can
be proved from a hand-built model with no deck behind it. Rendered slide images are a separate,
opt-in concern provided by `DemaConsulting.DocDown.PowerPoint.Rendering` and verified there.

### Speaker-notes inventory is the headline reporting property

Speaker notes are the half of a deck no render can supply, so the suite asserts they are extracted
from the file itself for every slide, in presentation order, alongside the slide text and title. The
whole-deck absence of notes is verified as an inventory fact rather than as a separate shortfall:
`PowerPointContentEmitter_Emit_NoNotes_ReportsZeroNotesFeatureWithoutNote` proves the emitter reports
the zero and records no note, and
`DocDownPowerPoint_Extract_DeckWithoutNotes_ReportsZeroNotesInSummaryAndManifest` proves the zero
reaches both `summary.txt` and `manifest.json` end to end, with the run still a clean `Produced`
result.

### Test fixtures are generated; the self-test probe is committed

Every deck the suite uses is built at test time by the Open XML SDK writer in `TestData/PptxFixtures.cs`.
The legacy `.ppt` scenario writes a placeholder byte sequence whose extension drives format detection,
because the selection path never opens the file: no registered backend supports the format. No
fixture is committed.
The one committed binary is the backend's self-test probe: a real deck authored in Microsoft
PowerPoint, embedded in the subsystem so the self-test reads what that application emits.
The suite's own fixtures stay generated. No `.pptx` or
`.ppt` beyond that probe is committed, so every slide title, body line, speaker note,
image name, and rendered payload in the fixtures is synthetic.

## Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Filesystem**: a per-test `TempScratch` folder holds both the generated input deck and the
  extraction output
- **Inputs**: PresentationML decks generated at test time by the Open XML SDK writer, plus a short
  byte sequence for the legacy `.ppt` refusal scenario; no committed binary fixtures and no network
  access
- **Mocking**: none; the managed integration scenarios exercise the real Open XML SDK against
  generated decks
- **Determinism**: a fixed timestamp is injected so repeated runs are byte-comparable
- **Isolation**: each test owns its temporary folder and cleans it on dispose

## Acceptance Criteria

Per IEC 62304 §5.7.2, a subsystem-level test run passes when:

- Every scenario below passes on every operating system and runtime in the CI matrix, with no
  unexpected exception or wrong return value.
- Every extraction scenario produces the expected DocDown layout on disk, and the notes the run
  records are exactly the notes the scenario expects.
- Every successful deck extraction completes as `Produced`, including a deck with no speaker notes, a
  deck whose only image is an EMF, and a deck with no slides.
- Every slide's text, title, and speaker notes reach the output, extracted from the file itself, in
  presentation order.
- The content inventory reports the looked-for document structure honestly, including
  `0 sets of speaker notes` for a notes-less deck.
- The legacy binary `.ppt` format is refused with an `Unreadable` result carrying a plain explanation
  that states DocDown does not support legacy binary Office formats, never an installation
  instruction.

## Test Scenarios

Each scenario corresponds to one subsystem requirement and names the real test method that evidences it.

### The default engine registers the managed PowerPoint backend

**Test**: `AddPowerPoint_RegistersOpenXmlBackend`

Proves the one-liner the host uses to add PowerPoint support registers exactly the managed Open XML
backend on the resulting engine. Evidence for `DocDownPowerPoint-Registration`.

### Backend selection stays explicit and observable

**Test**: `PowerPointOpenXmlExtractor_Descriptor_MatchesContract`

Proves the managed extractor exposes a stable backend identity, priority, and page-rendering
applicability through the selection surface the engine reads. Evidence for
`DocDownPowerPoint-BackendSelectionSurface`.

### The Open XML backend is selected and produces the contract layout

**Test**: `DocDownPowerPoint_Extract_Pptx_SelectsOpenXml`

Proves a clean extraction: the managed backend is selected for a `.pptx`, the full output layout is
produced, and the run completes as `Produced` with no notes recorded. Evidence for
`DocDownPowerPoint-Extraction`.

### Slide body text is extracted

**Tests**: `PowerPointOpenXmlReader_Read_Slide_ExtractsBodyTextLines`,
`PowerPointOpenXmlReader_Read_DeckWithTable_ReadsRowsAsLines`,
`PowerPointOpenXmlReader_Read_DeckWithGroupedShapes_ReadsNestedGroupText`,
`PowerPointOpenXmlReader_Read_DeckWithSmartArt_ReadsNodeText`

Prove a slide's body text lines are extracted from the file, separate from its title, including text held
in tables, grouped shapes, and SmartArt diagrams. Evidence for `DocDownPowerPoint-SlideText`.

### Slide titles are extracted and written

**Test**: `PowerPointContentEmitter_Emit_WritesTitleBodyAndNotes`

Proves a slide's title becomes its heading and its body and notes are written under it. Evidence for
`DocDownPowerPoint-SlideTitle`.

### Speaker notes are always extracted

**Test**: `DocDownPowerPoint_Extract_DeckWithNotes_ExtractsSpeakerNotes`

Proves the speaker notes that never appear in any render are written into the content flow. Evidence
for `DocDownPowerPoint-SpeakerNotes`.

### A deck with no speaker notes is stated as a counted zero in the inventory

**Tests**: `PowerPointContentEmitter_Emit_NoNotes_ReportsZeroNotesFeatureWithoutNote`,
`DocDownPowerPoint_Extract_DeckWithoutNotes_ReportsZeroNotesInSummaryAndManifest`

Prove a notes-less deck reports `0 sets of speaker notes` in the content outline and in the
manifest's `contentFeatures`, records no note, and still succeeds. Evidence for
`DocDownPowerPoint-SpeakerNotesAbsenceInventory`.

### Slides are returned in presentation order

**Test**: `PowerPointOpenXmlReader_Read_DeckWithNotes_ReturnsSlidesInOrder`

Proves the slides come out in presentation order with their 1-based ordinals and their titles.
Evidence for `DocDownPowerPoint-SlideOrder`.

### The managed backend states plainly that it renders no pages

**Test**: `PowerPointOpenXmlExtractor_Descriptor_MatchesContract`

Proves the managed backend's descriptor and environment facts state plainly, on every extraction,
that it provides no rendered pages rather than ever fabricating one. Rendered slide images are a
separate, opt-in concern delivered entirely by `DemaConsulting.DocDown.PowerPoint.Rendering`. Evidence for
`DocDownPowerPoint-PageRendering`.

### Embedded images are written and linked from the slide

**Test**: `DocDownPowerPoint_Extract_DeckWithImage_WritesEmbeddedImage`

Proves a deck's embedded image is written to `images/` and the extraction reconciles cleanly, with
the slide association recorded as an `images/` link in `content.md`. Evidence for `DocDownPowerPoint-EmbeddedImages`.

### A vector image is written unchanged

**Test**: `DocDownPowerPoint_Extract_DeckWithVectorImage_Succeeds`

Proves an EMF metafile is written unchanged and the run stays a clean `Produced` result with no
PowerPoint-specific note. Evidence for `DocDownPowerPoint-VectorImagePassthrough`.

### An empty deck is reported by empty content and zero-count inventory

**Test**: `PowerPointContentEmitter_Emit_EmptyDeck_WritesEmptyContentAndZeroInventory`

Proves a deck with no slides writes empty content and reports zero-count inventory for the looked-for
document structure. Evidence for `DocDownPowerPoint-EmptyDeckInventory`.

### The content outline is reported from the model

**Tests**: `PowerPointContentEmitter_Emit_Deck_ReportsContentFeaturesIncludingSpeakerNotes`,
`DocDownPowerPoint_Extract_DeckWithNotes_ReportsSpeakerNotesInventory`,
`DocDownPowerPoint_Extract_DeckWithComment_WritesReviewComments`

Prove the outline counts — slides, slide titles, sets of speaker notes, inline images, comments, and
distinct comment authors — are reported from the model and reach the end-to-end artifacts. Evidence for
`DocDownPowerPoint-ContentOutline`.

### Reviewer comments reach the review-comments artifact

**Test**: `DocDownPowerPoint_Extract_DeckWithComment_WritesReviewComments`

Proves a legacy slide comment is written to `review-comments.md` with its resolved author and a
`Slide 1` location, and is counted in the summary. Evidence for `DocDownPowerPoint-ReviewComments`.

### Unread modern comments are stated in a note

**Test**: `DocDownPowerPoint_Extract_DeckWithModernComments_ReportsUnreadCommentsNote`

Proves a deck whose only comments are modern persona comments records one extraction note naming the
count of unread comments, and that the note reaches `summary.txt`. The emitter's no-note case for a deck
without modern comments is proved at unit level. Evidence for `DocDownPowerPoint-ModernCommentsNote`.

### A legacy binary deck is refused with a plain explanation

**Test**: `DocDownPowerPoint_Extract_LegacyPpt_FailsWithUnsupportedFormatExplanation`

Proves an engine with the PowerPoint subsystem registered completes a `.ppt` request as `Unreadable`
with a plain explanation stating that DocDown does not support the legacy binary Office formats, with
no installation instruction. Evidence for `DocDownPowerPoint-LegacyFormatRefusal`.

### Self-validation cases are exposed and run

**Test**: `PowerPointOpenXmlExtractor_SelfTestCases_RoundTripPassesAndRenderingSkipped`

Proves the managed backend contributes its cases, that the round-trip case genuinely passes in the
environment under test, and that the page-rendering case reports a skip with a reason rather than a
failure. Evidence for `DocDownPowerPoint-SelfValidation`.

### A slide nested too deeply is skipped with a note

**Test**: `DocDownPowerPoint_Extract_DeeplyNestedSlide_SkipsSlideContentWithNote`

Extracts a deck whose second slide nests 303 levels deep and proves the result is produced with exactly one
note naming one slide part and the 256-level limit, and the readable slide's text present in `content.md`.
Evidence for `DocDownPowerPoint-DeepNestingContained`.

### A relationship to a missing part is skipped with a note

**Test**: `DocDownPowerPoint_Extract_RelationshipToMissingPart_ReadsDeckWithNote`

Extracts a two-slide deck whose presentation part declares an image relationship to a missing part and proves
the result is produced with exactly that one note and the text of both slides in `content.md`. Evidence for
`DocDownPowerPoint-MissingPartsSkipped`.

### A presentation with a DTD is unreadable with a DTD explanation

**Test**: `DocDownPowerPoint_Extract_DeckWithDtd_IsUnreadableWithDtdExplanation`

Extracts a presentation whose main part opens with a document type declaration and proves the result is unreadable,
with an explanation that says the presentation contains a DTD, which DocDown refuses for safety, and the output layout
still written. Evidence for `DocDownPowerPoint-DtdRefusalExplained`.

### A DTD in a relationship entry refuses the presentation with DocDown's explanation

**Test**: `DocDownPowerPoint_Extract_RelationshipsWithDtd_IsUnreadableWithDtdExplanation`

Extracts a deck whose package relationships entry, which the package reader parses on opening, declares a DTD, and
proves the result is unreadable with the DTD explanation rather than the parser's `DtdProcessing` advice, and the
output layout still written. Evidence for `DocDownPowerPoint-DtdRefusalExplained`.
