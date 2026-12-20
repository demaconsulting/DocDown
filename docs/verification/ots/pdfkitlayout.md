## PdfKit.Layout Verification

This document provides the verification evidence for the PdfKit.Layout OTS software item. Requirements
for this OTS item are defined in the PdfKit.Layout OTS Software Requirements document.

### Required Functionality

PdfKit.Layout is the managed layout analysis `DemaConsulting.DocDown.Pdf` renders page text from. It must analyze pages
through a fully managed API, group letters into words and blocks in reading order, flag a page whose letters it cut
short, report the heading levels and structure types a tagged document declares, and infer heading levels from the font
statistics of a page laid out from geometry without promoting body text. It must also mark hidden text per word with its
reasons, classify each page's content, report tagged tables and detect ruled and whitespace tables, report lists and the
tables and lists nested in cells and items, report figures with their captions and alternate descriptions, set
decorations such as page numbers and margin text apart, link the parts of a broken paragraph, return cleaned block text,
with hidden letters left out when asked, count unreadable glyphs, and report the problems it found.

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
`PdfTextExtractor_Extract_TaggedLargeBoldParagraph_StaysParagraph`,
`DocDownPdf_Extract_TaggedHeadings_WritesDeclaredLevels`,
`DocDownPdf_Extract_TaggedLargeBoldParagraph_KeepsDeclaredHeadingsOnly`

The first and fourth prove the analysis reports level 1 for an `H1` element and structure type `H` for an unnumbered
heading of a tagged page, and a paragraph for a `P` element, with heading inference on. The third and fifth prove a
tagged page keeps only its declared levels: a short 24-point bold line tagged `P` is reported with no heading level,
although the same line drawn with no structure is inferred as a heading, and an `H1` set in the body style keeps
level 1. The second proves it reports a level deeper than six for an `H7` element in the PDF 2.0 standard structure
namespace. Evidence for `DocDown-OTS-PdfKitLayout-TaggedHeadings`.

#### Inferred headings

**Tests**: `PdfTextExtractor_Extract_UntaggedDocument_WritesInferredHeadingAndBodyParagraph`,
`PdfTextExtractor_Extract_UntaggedHeadings_RendersInferredLevels`,
`PdfTextExtractor_Extract_UntaggedBodyTextOnly_EmitsNoHeading`,
`PdfTextExtractor_Extract_HiddenFillerUnderBodyText_EmitsNoHeading`,
`PdfTextExtractor_Extract_UntaggedHeadingsOverHiddenFiller_KeepsGenuineHeadings`,
`PdfTextExtractor_Extract_UndeterminedFillerUnderBodyText_EmitsNoHeading`,
`PdfTextExtractor_Extract_BoldBodySizeLineOverRegularBody_WritesInferredHeading`,
`PdfTextExtractor_Extract_BoldBodySizeLineOverBoldBody_EmitsNoHeading`,
`DocDownPdf_Extract_UntaggedHeadings_WritesInferredHeadingsAndKeepsBodyText`,
`DocDownPdf_Extract_BoldBodySizeLine_IsHeadingOnlyOverRegularBody`

An untagged page with an 18-point line over 12-point body text gets one level-one heading; an untagged page with a
24-point bold title and 16-point bold section headings over 11-point body text gets levels one and two, while every body
paragraph, one opening with a bold run-in label included, gets none; and an untagged page whose lines all share the body
style, a short heading-shaped line included, gets no heading. Forty lines of white 4-point filler under 12-point body
text leave the visible short body lines without an inferred level, which shows the body size leaves out the letters
PdfKit marks hidden; the same filler under the headings page leaves its genuine levels in place. The same filler drawn
in black under a soft mask that hides it, or under a blend mode PdfKit cannot evaluate, is reported as undetermined
rather than hidden and still gives the visible short body lines an inferred level, which shows the body size counts
the letters whose visibility PdfKit leaves undetermined. A standalone 11-point bold line followed by a regular
paragraph over regular 11-point body text gets a level from its weight alone, at the unit and system level, while the
same line over mostly bold body text gets none. Evidence for `DocDown-OTS-PdfKitLayout-InferredHeadings`.

#### Hidden text is marked per word with its reasons

**Tests**: `PdfTextExtractor_Extract_WhiteOnWhiteText_OmitsHiddenWordsAndCountsThemByReason`,
`PdfTextExtractor_Extract_ClippedText_OmitsItAndCountsIt`,
`PdfTextExtractor_Extract_HiddenLayerText_OmitsItAndCountsIt`,
`PdfTextExtractor_Extract_InvisibleTextOnTextPage_OmitsItAndCountsIt`,
`PdfTextExtractor_Extract_OcrLayerPageWithClippedInvisibleLine_KeepsLayerAndOmitsClippedLine`,
`DocDownPdf_Extract_WhiteOnWhiteText_OmitsItAndCountsItByReason`

A white word sharing a line with visible words is left out alone, and each fixture's `hidden characters omitted`
count names the reason PdfKit gave, so the marking is per word and carries its reasons. An invisible line drawn
outside the clip on a scanned OCR page is counted under both `drawn invisibly` and `clipped out of view` and left out
while the OCR layer is kept, so PdfKit reports every reason a letter is hidden, not only the first. Evidence for
`DocDown-OTS-PdfKitLayout-HiddenText`.

#### Word text is the drawn glyphs' text when replacement text is off

**Tests**: `PdfTextExtractor_Extract_ReplacementTextOnVisibleGlyph_WritesDrawnGlyphsOnly`,
`PdfTextExtractor_Extract_ReplacementTextOverVisibleAndInvisibleWords_WritesVisibleGlyphsOnly`,
`PdfTextExtractor_CollectFigureText_ReplacementTextInCaption_CollectsDrawnGlyphsOnly`,
`DocDownPdf_Extract_ReplacementText_IsQuotedInNoArtifact`

The replacement texts of the visible-glyph and figure-caption fixtures are first confirmed to appear in the analysis's
page text when replacement is applied; with it off, as DocDown analyzes, no word, block, or figure caption of any
fixture holds any part of a replacement, and the drawn text is written. Evidence for
`DocDown-OTS-PdfKitLayout-DrawnGlyphText`.

#### Page content kinds

**Tests**: `PdfTextExtractor_Extract_OcrLayerPage_KeepsLayerTextAndCountsIt`,
`PdfTextExtractor_Extract_OcrLayerPageWithOmittedPayloadLetters_KeepsLayerAndOmitsPayload`,
`PdfTextExtractor_Extract_ScannedPageWithoutTextLayer_CountsPageWithoutTextLayer`,
`DocDownPdf_Extract_OcrLayerPage_KeepsLayerTextAndCountsIt`

A full-page image with an invisible text layer is classified as an OCR layer, and a full-page image without text as an
image with no text; a scanned page that also carries visible payload lines DocDown leaves out is still classified as an
OCR layer. Evidence for `DocDown-OTS-PdfKitLayout-ContentKind`.

#### Tagged tables

**Tests**: `PdfRegionWriter_WriteTable_TaggedTableWithMergedCells_FlattensSpansAndEscapesPipe`,
`PdfRegionWriter_WriteTable_HeaderRowNotFirst_WritesHeaderRowFirst`,
`PdfTextExtractor_Extract_TaggedTable_RendersTableInReadingOrderWithFlattenedNote`,
`DocDownPdf_Extract_TaggedTableWithMergedCells_RendersMarkdownTableWithFlattenedNote`

A tagged table's caption, header cells, row and column spans, and the items it holds are reported, so the table is
written caption first with its spans flattened and none of its cells repeated as a paragraph; and a header row the
tags declare as the table's second row is reported as the header row, so it leads the markdown table. Evidence for
`DocDown-OTS-PdfKitLayout-TaggedTables`.

#### Ruled tables

**Tests**: `PdfRegionWriter_WriteTable_RuledTableWithoutHeaderRow_UsesFirstRowAsHeader`,
`DocDownPdf_Extract_UntaggedRuledTable_RendersMarkdownTable`

A table an untagged page draws as a grid of ruling lines is detected with its rows and cells and written as a
markdown table between its paragraphs. Evidence for `DocDown-OTS-PdfKitLayout-RuledTables`.

#### Whitespace tables

**Tests**: `PdfRegionWriter_WriteTable_WhitespaceTable_WritesMarkdownTable`,
`DocDownPdf_Extract_UntaggedWhitespaceTable_RendersMarkdownTable`

A five-row table an untagged page sets only as aligned columns of text, with no ruling lines, is detected with its
three columns and five rows and written as the exact markdown table between its paragraphs. Evidence for
`DocDown-OTS-PdfKitLayout-WhitespaceTables`.

#### Lists

**Tests**: `PdfRegionWriter_WriteList_TaggedLists_KeepsMeaningfulLabelsAndNests`,
`PdfRegionWriter_WriteList_UntaggedLists_WritesOrderedAndUnorderedLists`,
`PdfRegionWriter_WriteList_FirstItemHoldsOnlyNestedList_NestsItUnderBareMarker`,
`DocDownPdf_Extract_TaggedAndUntaggedLists_RendersMarkdownLists`

Tagged lists are reported with their numbering, labels, and the list nested in an item, including a first item that
holds nothing but a nested list, and lists on an untagged page are found from their labels, all with the structure the
markdown needs. Evidence for `DocDown-OTS-PdfKitLayout-Lists`.

#### Nested regions

**Tests**: `PdfRegionWriter_WriteTable_ListNestedInCell_FlattensItIntoTheCellAndCountsIt`,
`PdfRegionWriter_WriteList_TableNestedInItem_WritesItAsTextAndCountsIt`

A bulleted list a tagged table nests in a cell is reported as a region of that cell, and a table a tagged list nests
in an item as a region of that item, so each is written as plain text where it is nested and counted as flattened.
Evidence for `DocDown-OTS-PdfKitLayout-NestedRegions`.

#### Figures

**Tests**: `PdfTextExtractor_CollectFigureText_CaptionedFigure_KeysCaptionByImageDrawOperation`,
`PdfTextExtractor_Extract_CaptionedFigure_PlacesImageLinkAtFigure`,
`DocDownPdf_Extract_TaggedFigureWithAlternateDescription_DescribesImageByIt`

An image with a `Figure 1:` caption below it is reported as a figure in reading order with its image and caption, and
a tagged figure with an `/Alt` entry and no caption is reported with its alternate description, which becomes the
image's link text, file name, and manifest description. Evidence for `DocDown-OTS-PdfKitLayout-Figures`.

#### Decorations

**Tests**: `PdfTextExtractor_Extract_ArtifactMarkedText_OmitsItAndCountsItAsDecoration`,
`PdfTextExtractor_Extract_RunningHeaderAndFooter_OmitsDecorationsAndCountsThem`,
`PdfTextExtractor_Extract_PageNumbersAndMarginText_OmitsThemAsDecorations`,
`DocDownPdf_Extract_PageNumbersAndMarginText_OmitsThemAndCountsThem`

Artifact-marked header and footer text, a header and footer repeated over four pages, and the page numbers and
repeated left-margin text of four pages are set apart as decorations, so none reaches the content and each is
counted among the page decoration blocks omitted. Evidence for `DocDown-OTS-PdfKitLayout-Decorations`.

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

#### Visible block text

**Tests**: `PdfTextExtractor_Extract_WhiteOnWhiteText_OmitsHiddenWordsAndCountsThemByReason`,
`PdfTextExtractor_Extract_LineEndHyphensWithHiddenWord_CleansVisibleText`,
`DocDownPdf_Extract_LineEndHyphensWithHiddenWord_CleansTextAndOmitsHiddenWord`

A block that mixes white words with visible ones, read with hidden text excluded, keeps its visible words joined as
the line joins them and holds no hidden word; a three-line hyphenated paragraph with one white word, a `fi` ligature
glyph, and a combining accent, read the same way, reads `The first international café meeting with the non-English
delegates was brief.` at the unit and system level, so the hidden word is dropped before the lines are joined,
de-hyphenated, and cleaned. Evidence for `DocDown-OTS-PdfKitLayout-VisibleBlockText`.

#### Page statistics

**Tests**: `PdfTextExtractor_Extract_PrivateUseText_CountsThem`, `PdfTextExtractor_Extract_UnmappedGlyphs_NotesCount`

Three private-use characters and two glyphs without Unicode text are counted exactly, the first in the `private-use
characters` count and the second in the unmapped-glyph note. Evidence for
`DocDown-OTS-PdfKitLayout-Statistics`.

#### Analysis issues

**Tests**: `PdfDocumentExtractor_ExtractAsync_RepeatedContentIssue_ReportsOneAggregatedNote`,
`DocDownPdf_Extract_PageWithRepeatedContentIssue_ReportsOneAggregatedNote`

The 500 unknown-operator warnings of a damaged page are reported by the analysis with their code. Evidence for
`DocDown-OTS-PdfKitLayout-Issues`.
