## PdfKit.Layout Verification

This document provides the verification evidence for the PdfKit.Layout OTS software item. Requirements
for this OTS item are defined in the PdfKit.Layout OTS Software Requirements document.

### Required Functionality

PdfKit.Layout is the managed layout analysis `DemaConsulting.DocDown.Pdf` renders page text from. It must analyze
pages through a fully managed API, group letters into words and blocks in reading order, flag a page whose letters it
cut short, and report the heading levels and structure types a tagged document declares — and none for a page laid
out from geometry.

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
`PdfTextExtractor_Extract_UntaggedDocument_EmitsParagraphsWithoutInventedHeadings`

The first proves the analysis reports level 1 for an `H1` element and structure type `H` for an unnumbered heading
of a tagged page, and a paragraph for a `P` element. The second proves an untagged page is laid out from geometry
and yields no heading. Evidence for `DocDown-OTS-PdfKitLayout-TaggedHeadings`.
