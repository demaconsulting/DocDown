## PdfKit.Layout Verification

This document provides the verification evidence for the PdfKit.Layout OTS software item. Requirements
for this OTS item are defined in the PdfKit.Layout OTS Software Requirements document.

### Required Functionality

PdfKit.Layout is the managed layout analysis `DemaConsulting.DocDown.Pdf` renders page text from. It must analyze
pages through a fully managed API, group letters into words and blocks in reading order, and report the heading
levels and structure types a tagged document declares — and none for a page laid out from geometry.

### Verification Approach

**PdfKit.Layout is verified by transitive evidence from the `DemaConsulting.DocDown.Pdf` test suite**, for the same
reason as PdfKit.Core: it is on the critical path of every text extraction, and the tests named below drive it end
to end on real PDFs. No `test/OtsSoftwareTests/` project is created.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf` test run: xUnit v3 under the .NET SDK,
targeting net10.0 and net11.0, across the CI operating-system matrix, with every fixture generated at test time.

### Test Scenarios

#### Managed layout analysis

**Tests**: `DocDownPdf_Extract_SimpleTextPdf_ProducesContractLayout`

Proves a full extraction renders page text through the analysis. Evidence for `DocDown-OTS-PdfKitLayout`.

#### Words, blocks, and reading order

**Tests**: `PdfTextExtractor_Extract_SingleTextPage_RendersParagraphsInReadingOrder`,
`PdfTextExtractor_Extract_AnyPage_ProducesStructureRawPageTextDoesNot`

A rendering that comes out in reading order, with word separation, and that demonstrably differs from the page's
raw content-order letters is direct evidence the analysis grouped and ordered the text. Evidence for
`DocDown-OTS-PdfKitLayout-ReadingOrder`.

#### Tagged headings

**Tests**: `PdfTextExtractor_Extract_TaggedHeadings_RendersMarkdownHeadingsAtDeclaredLevel`,
`PdfTextExtractor_Extract_UntaggedDocument_EmitsParagraphsWithoutInventedHeadings`

The first proves the analysis reports level 1 for an `H1` element and structure type `H` for an unnumbered heading
of a tagged page, and a paragraph for a `P` element. The second proves an untagged page is laid out from geometry
and yields no heading. Evidence for `DocDown-OTS-PdfKitLayout-TaggedHeadings`.
