## PdfTextExtractor Verification Design

This document describes the unit-level verification strategy for `PdfTextExtractor`, which renders
PdfKit's layout analysis of the selected pages into markdown and records the notes about what it left out.

### Verification Approach

`PdfTextExtractor` is verified through unit tests in `PdfTextExtractorTests.cs` in
`DemaConsulting.DocDown.Pdf.Tests`, with method names beginning with `PdfTextExtractor_`.

The unit is driven directly against pages opened from generated fixtures (`PdfFixtures` and `PdfFidelityFixtures`),
analyzed with `Analyze` and rendered with `Extract` in the order the orchestrator calls them, with extracted images
supplied as plain values. Nothing is mocked. The behavior under test is the actual layout-analysis pipeline that
recovers reading order, chooses paragraph structure, preserves page boundaries, and places image links.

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
acquire invented headings; when hidden text (white on white, clipped, in a layer that is off, or drawn
invisibly on an ordinary page) is left out word by word with one page note counting it by reason, and
an OCR layer is kept with its note; when a scanned page without text is noted; when page decorations
are left out with one document note; when tables and lists are written as markdown where they are
read, counted, and not repeated as paragraphs, with flattened cells noted; when a figure's caption is
collected under its image's drawing operation and the image is linked at the figure; when a paragraph
split by a column break is joined and one split by a page break is not; when ligatures are expanded,
accents composed, and superscripts kept; when private-use characters and unmapped glyphs are noted;
and when text found only in an annotation's appearance is not written. Any raw-page-text output,
misplaced image link, invented heading, hidden text or decoration in the body, quoted hidden text,
or annotation appearance text in the body is a failure.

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
marker. Evidence for `DocDownPdf-PdfTextExtractor-LinksImages` and `DocDownPdf-PdfTextExtractor-PlacesFigureImages` (an
image no figure places is linked at the end of its page).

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

#### A tagged heading deeper than six is clamped to level six

**Test**: `PdfTextExtractor_Extract_TaggedHeadingDeeperThanSix_ClampsToLevelSix`

Proves, on a PdfKit-written tagged page whose `H7` element is in the PDF 2.0 standard structure namespace (so
PdfKit reports level seven), that the heading is written as a level-six markdown heading (`###### `), that no
deeper heading marker appears, and that the `H1` heading and the paragraph are unaffected. Evidence for
`DocDownPdf-PdfTextExtractor-RendersTaggedHeadings` and `DocDown-OTS-PdfKitLayout-TaggedHeadings`.

#### An empty page list produces empty output and zero counts

**Test**: `PdfTextExtractor_Extract_NoPages_ProducesZeroCountsAndNoMarkers`

Proves the empty-page case returns empty markdown with zero heading and paragraph counts. Evidence
for `DocDownPdf-PdfTextExtractor-ReportsZeroTextCounts`.

#### Artifact-marked text is left out and counted as a decoration

**Test**: `PdfTextExtractor_Extract_ArtifactMarkedText_OmitsItAndCountsItAsDecoration`

Proves, on a page whose header and footer are written inside `/Artifact` marked-content sequences, that the body is
written, neither artifact is, and one note counts two decoration blocks. Evidence for
`DocDownPdf-PdfTextExtractor-OmitsDecorations` and `DocDown-OTS-PdfKitLayout-Decorations`.

#### Running headers and footers are left out with one note

**Test**: `PdfTextExtractor_Extract_RunningHeaderAndFooter_OmitsDecorationsWithOneNote`

Proves, on four pages repeating an unmarked header and footer, that every body paragraph is written, no header or
footer text is, and a single note counts eight decoration blocks without quoting them. Evidence for
`DocDownPdf-PdfTextExtractor-OmitsDecorations` and `DocDown-OTS-PdfKitLayout-Decorations`.

#### Hidden text is left out word by word with a note by reason

**Tests**: `PdfTextExtractor_Extract_WhiteOnWhiteText_OmitsHiddenWordsAndNotesCountByReason`,
`PdfTextExtractor_Extract_ClippedText_OmitsItWithPageNote`,
`PdfTextExtractor_Extract_HiddenLayerText_OmitsItWithPageNote`,
`PdfTextExtractor_Extract_InvisibleTextOnTextPage_OmitsItWithPageNote`

The white-on-white fixture paints one white word inside a visible line and one whole line white; the test proves the
visible words of the mixed line survive, joined as the line joins them, while both hidden pieces are absent, and the
single page note reads `42 hidden characters … (same color as the background: 42)`. The others prove the same for
text clipped out of view, text in an optional-content layer that is off, and text drawn in text rendering mode 3 on
an ordinary text page, each with its reason named. Evidence for `DocDownPdf-PdfTextExtractor-OmitsHiddenText`,
`DocDownPdf-PdfTextExtractor-NotesHiddenTextByReason`, and `DocDown-OTS-PdfKitLayout-HiddenText`.

#### An OCR layer is kept with a note

**Test**: `PdfTextExtractor_Extract_OcrLayerPage_KeepsLayerTextWithNote`

Proves, on a full-page image with an invisible text layer (classified by PdfKit as an OCR layer), that the layer's
text is written and the only note says the page's text comes from an invisible OCR layer. Evidence for
`DocDownPdf-PdfTextExtractor-KeepsOcrLayerText` and `DocDown-OTS-PdfKitLayout-ContentKind`.

#### A scanned page without text is noted

**Test**: `PdfTextExtractor_Extract_ScannedPageWithoutTextLayer_NotesNoOcr`

Proves a page that is one large image and no text yields no paragraph and one note that it appears to be a scanned
image with no text layer and that DocDown performs no OCR. Evidence for
`DocDownPdf-PdfTextExtractor-NotesScannedPages` and `DocDown-OTS-PdfKitLayout-ContentKind`.

#### Paragraphs split by a column break are joined, and by a page break are not

**Tests**: `PdfTextExtractor_Extract_TwoColumnContinuation_JoinsParagraph`,
`PdfTextExtractor_Extract_PageBreakContinuation_KeepsPartsOnTheirPages`

Proves a paragraph running from the left column into the right one is one paragraph joined with a single space, and
that a paragraph running from page one onto page two keeps its first part before the page-two marker and its second
after it. Evidence for `DocDownPdf-PdfTextExtractor-JoinsColumnContinuations` and
`DocDown-OTS-PdfKitLayout-Continuations`.

#### Text is cleaned to NFC

**Test**: `PdfTextExtractor_Extract_LigatureAccentAndSuperscript_CleansTextToNfc`

Proves a line drawn with the `fi` ligature glyph, a combining acute accent, and a superscript two reads
`find the café in room 4²`: the ligature expanded, the accent composed, and the superscript kept. Evidence for
`DocDownPdf-PdfTextExtractor-CleansText` and `DocDown-OTS-PdfKitLayout-BlockText`.

#### Line-end hyphens are removed from broken words and kept in compounds

**Tests**: `PdfTextExtractor_Extract_LineEndHyphens_JoinsBrokenWordsAndKeepsCompounds`,
`PdfTextExtractor_Extract_LineEndHyphensWithHiddenWord_CleansRebuiltText`

The first proves a paragraph drawn over three lines, ending `inter-` before the lowercase `national` and `non-`
before the capital `English`, is one paragraph reading `international` and `non-English`. The second draws the
same kind of paragraph with one white word, a `fi` ligature glyph, and a combining acute accent, so the block mixes
hidden and visible words and is rebuilt from its visible words; it proves the rebuilt paragraph reads
`The first international café meeting with the non-English delegates was brief.`, contains neither the hidden word
nor the ligature or combining characters, and that the one page note counts the eight hidden characters. Evidence for
`DocDownPdf-PdfTextExtractor-CleansText`; the first is also evidence for `DocDown-OTS-PdfKitLayout-BlockText`.

#### Private-use characters and unmapped glyphs are noted

**Tests**: `PdfTextExtractor_Extract_PrivateUseText_NotesCount`, `PdfTextExtractor_Extract_UnmappedGlyphs_NotesCount`

Proves a page with three private-use characters and a page with two glyphs of a font without a Unicode mapping each
get one note counting them. Evidence for `DocDownPdf-PdfTextExtractor-NotesUnreadableGlyphs` and
`DocDown-OTS-PdfKitLayout-Statistics`.

#### Tables and lists are written where they are read and counted

**Tests**: `PdfTextExtractor_Extract_TaggedTable_RendersTableInReadingOrderWithFlattenedNote`,
`PdfTextExtractor_Extract_UntaggedLists_RendersListsAndCountsItems`

Proves a tagged, captioned table is written caption first and before the paragraph that follows it, with no cell
written again as a paragraph, one table counted, and the Word backend's flattened-cells sentence counting two cells;
and that a numbered and a bulleted list are written between the paragraphs around them, with six list items
counted. Evidence for `DocDownPdf-PdfTextExtractor-RendersRegionsInReadingOrder`,
`DocDownPdf-PdfTextExtractor-NotesFlattenedTableCells`, `DocDownPdf-PdfTextExtractor-ReportsTableAndListCounts`, and
`DocDown-OTS-PdfKitLayout-Regions`.

#### A figure's caption is keyed by its image, and its link placed at the figure

**Tests**: `PdfTextExtractor_CollectFigureText_CaptionedFigure_KeysCaptionByImageDrawOperation`,
`PdfTextExtractor_Extract_CaptionedFigure_PlacesImageLinkAtFigure`

Proves the caption below a figure is collected under the key of the image PdfKit's image listing returns, and that an
extracted image carrying that key is linked between the paragraph above the figure and the caption below it rather
than at the page end. Evidence for `DocDownPdf-PdfTextExtractor-ProvidesFigureText`,
`DocDownPdf-PdfTextExtractor-PlacesFigureImages`, `DocDown-OTS-PdfKitLayout-Figures`, and
`DocDown-OTS-PdfKitCore-ImageDrawLocation`.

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
