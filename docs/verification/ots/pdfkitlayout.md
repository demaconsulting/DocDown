## PdfKit.Layout Verification

This document provides the verification evidence for the PdfKit.Layout OTS software item. Requirements
for this OTS item are defined in the PdfKit.Layout OTS Software Requirements document.

### Required Functionality

PdfKit.Layout is the managed layout analysis `DemaConsulting.DocDown.Pdf` renders page text from. It must analyze
pages through a fully managed API, group letters into words and blocks in reading order, flag a page whose letters it
cut short, and report the heading levels and structure types a tagged document declares — and none for a page laid
out from geometry. It must also mark hidden text per word with its reasons, classify each page's content, report tables,
lists, figures, and decorations, link the parts of a broken paragraph, return cleaned block text, count unreadable
glyphs, and report the problems it found.

### Verification Approach

**PdfKit.Layout is verified by the DocDown tests that exercise the functionality DocDown uses, in the
`DemaConsulting.DocDown.Pdf` test suite**, for the same reason as PdfKit.Core: it is on the critical path of every
text extraction, and the tests named below drive it end to end on real PDFs. No OTS-specific test is written. The
no-native-asset property is evidenced by the inspection of the shipped tool package
(`DocDownTool_Package_CarriesNoNativeAssets`, FileAssert, `packages` tag), which carries it.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf` test run: xUnit v3 under the .NET SDK,
targeting net10.0 and net11.0, across the CI operating-system matrix, with every fixture generated at test time.

### Test Scenarios

#### Managed layout analysis

**Tests**: `DocDownPdf_Extract_SimpleTextPdf_ProducesContractLayout`

Proves a full extraction renders page text through the analysis. Evidence for `DocDown-OTS-PdfKitLayout`.

#### Words, blocks, and reading order

**Tests**: `PdfTextExtractor_Extract_SingleTextPage_RendersParagraphsInReadingOrder`,
`PdfTextExtractor_Extract_TwoColumnsDrawnOutOfOrder_RendersColumnsInReadingOrder`,
`PdfTextExtractor_Extract_AnyPage_ProducesStructureRawPageTextDoesNot`,
`DocDownPdf_Extract_TwoColumnPdfDrawnOutOfOrder_WritesColumnsInReadingOrder`

A rendering that comes out in reading order, with word separation, and that demonstrably differs from the page's
raw content-order letters is direct evidence the analysis grouped and ordered the text. The two-column fixture paints
each right-column line before the left-column line beside it, so only an analysis that recovers reading order emits
the whole left column before the right one, at the unit and system level. Evidence for
`DocDown-OTS-PdfKitLayout-ReadingOrder`.

#### A page cut short is flagged

**Tests**: `PdfTextExtractor_Extract_PageBeyondLetterLimit_WritesTextFoundAndNotesTruncatedPage`,
`DocDownPdf_Extract_PageBeyondLetterLimit_ReportsTruncatedPageNote`

A page carrying 260 000 letters, more than the analysis reads, is flagged truncated while the text before the bound is
still laid out, so the extractor writes that text and names the page in a note. Evidence for
`DocDown-OTS-PdfKitLayout-ReportsTruncation`.

#### Tagged headings

**Tests**: `PdfTextExtractor_Extract_TaggedHeadings_RendersMarkdownHeadingsAtDeclaredLevel`,
`PdfTextExtractor_Extract_TaggedHeadingDeeperThanSix_ClampsToLevelSix`,
`PdfTextExtractor_Extract_UntaggedDocument_EmitsParagraphsWithoutInventedHeadings`

The first proves the analysis reports level 1 for an `H1` element and structure type `H` for an unnumbered heading
of a tagged page, and a paragraph for a `P` element. The second proves it reports a level deeper than six for an
`H7` element in the PDF 2.0 standard structure namespace. The third proves an untagged page is laid out from
geometry and yields no heading. Evidence for `DocDown-OTS-PdfKitLayout-TaggedHeadings`.

#### Hidden text is marked per word with its reasons

**Tests**: `PdfTextExtractor_Extract_WhiteOnWhiteText_OmitsHiddenWordsAndNotesCountByReason`,
`PdfTextExtractor_Extract_ClippedText_OmitsItWithPageNote`,
`PdfTextExtractor_Extract_HiddenLayerText_OmitsItWithPageNote`,
`PdfTextExtractor_Extract_InvisibleTextOnTextPage_OmitsItWithPageNote`,
`DocDownPdf_Extract_WhiteOnWhiteText_OmitsItAndNotesCountByReason`

A white word sharing a line with visible words is left out alone, and each fixture's note names the reason PdfKit
gave, so the marking is per word and carries its reasons. Evidence for `DocDown-OTS-PdfKitLayout-HiddenText`.

#### Page content kinds

**Tests**: `PdfTextExtractor_Extract_OcrLayerPage_KeepsLayerTextWithNote`,
`PdfTextExtractor_Extract_ScannedPageWithoutTextLayer_NotesNoOcr`,
`DocDownPdf_Extract_OcrLayerPage_KeepsLayerTextWithNote`

A full-page image with an invisible text layer is classified as an OCR layer, and a full-page image without text as
an image with no text. Evidence for `DocDown-OTS-PdfKitLayout-ContentKind`.

#### Tables and lists

**Tests**: `PdfRegionWriter_WriteTable_TaggedTableWithMergedCells_FlattensSpansAndEscapesPipe`,
`PdfRegionWriter_WriteTable_RuledTableWithoutHeaderRow_UsesFirstRowAsHeader`,
`PdfRegionWriter_WriteList_TaggedLists_KeepsMeaningfulLabelsAndNests`,
`PdfRegionWriter_WriteList_UntaggedLists_WritesOrderedAndUnorderedLists`,
`DocDownPdf_Extract_UntaggedRuledTable_RendersMarkdownTable`

A tagged table's caption, header cells, and spans, a ruled grid with no tags, tagged lists with numbering, labels, and
nesting, and lists found from their labels are all reported as regions with the structure the markdown needs.
Evidence for `DocDown-OTS-PdfKitLayout-Regions`.

#### Figures

**Tests**: `PdfTextExtractor_CollectFigureText_CaptionedFigure_KeysCaptionByImageDrawOperation`,
`PdfTextExtractor_Extract_CaptionedFigure_PlacesImageLinkAtFigure`

An image with a `Figure 1:` caption below it is reported as a figure in reading order with its image and caption.
Evidence for `DocDown-OTS-PdfKitLayout-Figures`.

#### Decorations

**Tests**: `PdfTextExtractor_Extract_ArtifactMarkedText_OmitsItAndCountsItAsDecoration`,
`PdfTextExtractor_Extract_RunningHeaderAndFooter_OmitsDecorationsWithOneNote`

Artifact-marked header and footer text and a header and footer repeated over four pages are set apart as
decorations. Evidence for `DocDown-OTS-PdfKitLayout-Decorations`.

#### Paragraph continuations

**Tests**: `PdfTextExtractor_Extract_TwoColumnContinuation_JoinsParagraph`,
`PdfTextExtractor_Extract_PageBreakContinuation_KeepsPartsOnTheirPages`

A paragraph split by a column break and one split by a page break are both linked, with the page of each part.
Evidence for `DocDown-OTS-PdfKitLayout-Continuations`.

#### Cleaned block text

**Tests**: `PdfTextExtractor_Extract_LigatureAccentAndSuperscript_CleansTextToNfc`,
`PdfTextExtractor_Extract_LineEndHyphens_JoinsBrokenWordsAndKeepsCompounds`

A block read with ligature expansion and NFC normalization reads `find the café in room 4²`, and a block whose lines
end `inter-` before `national` and `non-` before `English`, read as one paragraph with de-hyphenation, reads
`international` and `non-English`. Evidence for `DocDown-OTS-PdfKitLayout-BlockText`.

#### Page statistics

**Tests**: `PdfTextExtractor_Extract_PrivateUseText_NotesCount`, `PdfTextExtractor_Extract_UnmappedGlyphs_NotesCount`

Three private-use characters and two glyphs without Unicode text are counted exactly. Evidence for
`DocDown-OTS-PdfKitLayout-Statistics`.

#### Analysis issues

**Tests**: `PdfDocumentExtractor_ExtractAsync_RepeatedContentIssue_ReportsOneAggregatedNote`,
`DocDownPdf_Extract_PageWithRepeatedContentIssue_ReportsOneAggregatedNote`

The 500 unknown-operator warnings of a damaged page are reported by the analysis with their code. Evidence for
`DocDown-OTS-PdfKitLayout-Issues`.
