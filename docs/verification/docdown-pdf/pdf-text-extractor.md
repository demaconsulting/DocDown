## PdfTextExtractor Verification Design

This document describes the unit-level verification strategy for `PdfTextExtractor`, which renders a
PDF page's glyphs into markdown.

### Verification Approach

`PdfTextExtractor` is verified through unit tests in `PdfTextExtractorTests.cs` in
`DemaConsulting.DocDown.Pdf.Tests`, with method names beginning with `PdfTextExtractor_`.

The unit is driven directly against pages opened from generated fixtures, with extracted images
supplied as plain values. Nothing is mocked. The behavior under test is the actual layout-analysis
pipeline that recovers reading order, chooses paragraph structure, preserves page boundaries, and
places image links.

Assertions are property-based rather than golden. Reading-order recovery and segmentation are
heuristic, so the tests assert ordering, structure, and zero-count behavior rather than exact
markdown formatting.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: pages from PDFs generated at test time; no committed binaries and no network access
- **Filesystem**: none; the unit performs no I/O
- **Mocking**: none; the parser and layout-analysis pipeline are exercised as used in production
- **Isolation**: each test opens and disposes its own document

### Acceptance Criteria

Per IEC 62304 Section 5.5.2, a `PdfTextExtractor` unit test run passes when a page's text is emitted
in reading order; when the output is not the page's raw content-order text; when every selected page
produces its boundary marker; when a declared document title heads the output; when image links appear
under the page they came from; when two columns painted interleaved are emitted column by column;
when a page cut short by a text-extraction limit keeps its text so far and is named in a note, while
an ordinary page records no note; when text-free or empty inputs yield zero heading and paragraph counts;
when headings a tagged PDF declares are written at their declared level; when untagged PDFs do not
acquire invented headings; and when page text set apart as an artifact or a decoration, or drawn
invisibly, is still written to the page content while text found only in an annotation's appearance
is not. Any raw-page-text output, misplaced image link, invented heading, dropped header, footer, or
hidden text, or annotation appearance text in the body is a failure.

### Test Scenarios

#### A page's text is rendered in reading order

**Test**: `PdfTextExtractor_Extract_SingleTextPage_RendersParagraphsInReadingOrder`

Proves the upper line of a simple page precedes the lower line in the emitted markdown. Evidence for
`DocDownPdf-PdfTextExtractor-ReadingOrder`. This fixture paints its lines in reading order, so on
its own it does not distinguish reading order from paint order; the next scenario does.

#### Two columns drawn out of order are emitted in reading order

**Test**: `PdfTextExtractor_Extract_TwoColumnsDrawnOutOfOrder_RendersColumnsInReadingOrder`

The fixture paints each right-column line before the left-column line beside it, and the test first
confirms that the parser's raw letters start with the right column. Proves the emitted markdown
holds every left-column line before every right-column line, each column top to bottom, and that no
note is recorded for an ordinary page. Paint-order output would fail it. Evidence for
`DocDownPdf-PdfTextExtractor-ReadingOrder`, `DocDownPdf-PdfTextExtractor-NotesTruncatedPages` (no
note when nothing was cut short), and `DocDown-OTS-PdfKitLayout-ReadingOrder`.

#### A page cut short by a text-extraction limit is named in a note

**Test**: `PdfTextExtractor_Extract_PageBeyondLetterLimit_WritesTextFoundAndNotesTruncatedPage`

The fixture draws 260 000 letters on one page, more than the 250 000 the layout analysis reads.
Proves the marker line drawn before the limit is still written and that one note names page 1 and
says its text was cut short. Evidence for `DocDownPdf-PdfTextExtractor-NotesTruncatedPages` and
`DocDown-OTS-PdfKitLayout-ReportsTruncation`.

#### The output is not the parser's raw page text

**Test**: `PdfTextExtractor_Extract_AnyPage_ProducesStructureRawPageTextDoesNot`

Proves the extractor emits structure the raw page text does not provide. Evidence for
`DocDownPdf-PdfTextExtractor-AvoidsRawPageText`.

#### Every page contributes a boundary marker

**Test**: `PdfTextExtractor_Extract_MultiplePages_EmitsAPageMarkerPerPage`

Proves each selected page emits its own trace marker in page order. Evidence for
`DocDownPdf-PdfTextExtractor-MarksPageBoundaries`.

#### A declared document title heads the output

**Test**: `PdfTextExtractor_Extract_DocumentTitle_HeadsTheMarkdown`

Proves the content document is self-identifying when a title is supplied. This is a supporting
scenario with no linked requirement.

#### Image links land under their own page

**Test**: `PdfTextExtractor_Extract_ExtractedImages_LinksThemUnderTheirOwnPage`

Proves the extractor uses the sink-provided relative path and places the link after the correct page
marker. Evidence for `DocDownPdf-PdfTextExtractor-LinksImages`.

#### Text-free input yields zero text counts

**Test**: `PdfTextExtractor_Extract_PageWithNoGlyphs_YieldsZeroTextCounts`

Proves a page with no glyphs contributes no invented text and returns zero heading and paragraph
counts. Evidence for `DocDownPdf-PdfTextExtractor-ReportsZeroTextCounts`.

#### An untagged document gets no invented headings

**Test**: `PdfTextExtractor_Extract_UntaggedDocument_EmitsParagraphsWithoutInventedHeadings`

Proves, on a page confirmed to be laid out from geometry rather than tagged structure, that the
extractor emits plain paragraphs rather than guessing headings from appearance. Evidence for
`DocDownPdf-PdfTextExtractor-AvoidsRawPageText` and `DocDownPdf-PdfTextExtractor-RendersTaggedHeadings`.

#### Tagged headings are written at their declared level

**Test**: `PdfTextExtractor_Extract_TaggedHeadings_RendersMarkdownHeadingsAtDeclaredLevel`

Proves, on a PdfKit-written tagged page, that an `H1` element becomes a level-one markdown heading, an
unnumbered `H` element a level-two heading, and a `P` element a plain paragraph, with two headings and
one paragraph counted. Evidence for `DocDownPdf-PdfTextExtractor-RendersTaggedHeadings`.

#### An empty page list produces empty output and zero counts

**Test**: `PdfTextExtractor_Extract_NoPages_ProducesZeroCountsAndNoMarkers`

Proves the empty-page case returns empty markdown with zero heading and paragraph counts. Evidence
for `DocDownPdf-PdfTextExtractor-ReportsZeroTextCounts`.

#### Artifact-marked text stays in the page content

**Test**: `PdfTextExtractor_Extract_ArtifactMarkedText_KeepsItInPageContent`

Proves, on a page whose header and footer are written inside `/Artifact` marked-content sequences
(confirmed by PdfKit's default analysis setting them apart from the body), that both lines still
reach the markdown, in page order around the body text. This is a supporting scenario for the
design's `HonorArtifacts = false` choice, with no linked requirement.

#### Recognized decorations stay in the page content

**Test**: `PdfTextExtractor_Extract_RunningHeaderAndFooter_KeepsDecorationsInPageContent`

Proves, on a four-page document repeating an unmarked header and footer (confirmed by layout analysis
to produce decorations), that each page's header is written before its body and its footer after it,
once per page, and never as a heading. This is a supporting scenario for the design's decoration
placement, with no linked requirement.

#### Invisible text stays in the page content

**Test**: `PdfTextExtractor_Extract_InvisibleText_KeepsItInPageContent`

Proves, on a page with one visible line and one line shown in text rendering mode 3 (confirmed hidden by
PdfKit's analysis dropping it when hidden text is excluded), that both lines reach the markdown, as a
scanned page's recognized text layer must. This is a supporting scenario for the design's
`HiddenText = Include` choice, with no linked requirement.

#### Annotation appearance text stays out of the page content

**Test**: `PdfTextExtractor_Extract_AnnotationAppearanceText_KeepsItOutOfPageContent`

Proves, on a page with body text and a FreeText annotation whose text exists only in its appearance
stream (confirmed readable by PdfKit's analysis reporting it as annotation text when every appearance
kind is read), that the body text reaches the markdown and the appearance text does not. This is a
supporting scenario for the design's `AnnotationAppearances = None` choice, with no linked requirement.

#### A null page list is rejected

**Test**: `PdfTextExtractor_Extract_NullPages_ThrowsArgumentNullException`

Proves the page list is mandatory. This is a defensive test with no linked requirement.

#### A null sink is rejected

**Test**: `PdfTextExtractor_Extract_NullSink_ThrowsArgumentNullException`

Proves a missing sink, which carries the truncated-pages note, is refused at the boundary with
`ArgumentNullException`.
