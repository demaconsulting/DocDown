## PdfIssueNotes Verification Design

This document describes the unit-level verification strategy for `PdfIssueNotes`, which turns the problems PdfKit
records while reading a document into one plain note per issue code for the whole document, and words the page lists
and issue descriptions the other PDF notes share.

### Verification Approach

`PdfIssueNotes` is verified through unit tests in `PdfIssueNotesTests.cs` in `DemaConsulting.DocDown.Pdf.Tests`,
with method names beginning with `PdfIssueNotes_`.

The issues are built directly as PdfKit `PdfIssue` records, so every filtering and aggregation rule is exercised on
exactly the issue it concerns, including kinds and severities a generated PDF cannot easily provoke. Every issue's
message is a fixed piece of text that must never reach a note. The notes are recorded on a `RecordingSink`. The path
from a real damaged page to a note is proven at the `PdfDocumentExtractor` and system levels.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: PdfKit issue records built in the test; no document, no network access
- **Filesystem**: none; the unit performs no I/O
- **Mocking**: the sink is a test double
- **Isolation**: each test builds its own issues and sink

### Acceptance Criteria

Per IEC 62304 Section 5.5.2, a `PdfIssueNotes` unit test run passes when many issues of one code become one note for
the whole document with their exact count, the code, and where they occurred, each code getting its own note in code
order; when one code on more than twenty pages names the first twenty and counts the rest; when an issue of the
document as a whole and the same code on a page are placed in one note; when an informational issue is not reported;
when hidden-text, unmapped-glyph, private-use, image, and annotation issues, a text limit on a truncated page, and a
metadata defect after the unreadable-information note are not reported; when a region-detection limit on a truncated
page is still reported; when an unknown kind is stated with a generic phrase and its code; when page lists of one,
two, several, and more than twenty pages are worded naturally and bounded; when a set of issues is described by one
phrase per code with its count, the codes beyond the limit counted; and when a null sink is refused. Any note per
issue or per page, unbounded page list, quoted issue message, or condition reported twice is a failure.

### Test Scenarios

#### Repeated issues are aggregated into one note with counts

**Test**: `PdfIssueNotes_Report_RepeatedIssuesOnOnePage_AggregatesIntoOneNotePerCodeWithCount`

Proves 500 unknown-operator warnings and one font defect on page 5 become exactly two notes, in code order: `The PDF
reader reported 500 drawing operations it could not apply (content.unknown-operator) on page 5.` and `The PDF reader
reported 1 font defect that can make text wrong or missing (font.defect) on page 5.` Evidence for
`DocDownPdf-PdfIssueNotes-AggregatesPerCode`.

#### One code on many pages is one note with a bounded page list

**Test**: `PdfIssueNotes_Report_SameCodeOnManyPages_ReportsOneNoteWithBoundedPageList`

Proves two unknown-operator warnings on each of 25 pages become a single note stating the exact total of 50 drawing
operations it could not apply (content.unknown-operator), naming pages 1 to 20 one by one, and ending `and 5 more
pages.` Evidence for `DocDownPdf-PdfIssueNotes-AggregatesPerCode` and
`DocDownPdf-PdfIssueNotes-DescribesPages`.

#### Informational issues are skipped

**Test**: `PdfIssueNotes_Report_InformationalIssue_IsSkipped`

Proves an issue of information severity records nothing. Evidence for
`DocDownPdf-PdfIssueNotes-SkipsInformationalIssues`.

#### Conditions another note states are skipped

**Tests**: `PdfIssueNotes_Report_ConditionsReportedElsewhere_AreSkipped`,
`PdfIssueNotes_Report_RegionLimitOnTruncatedPage_IsStillReported`

Proves hidden-text, unmapped-glyph, private-use, image, and annotation issues, a `MaxLetters` limit on a page the
truncation note names, and a document metadata defect after the unreadable-information note record nothing; and that
a `MaxRulings` limit on that same page is still reported, because the truncation note covers only the text. Evidence
for `DocDownPdf-PdfIssueNotes-SkipsConditionsReportedElsewhere`.

#### Each issue is placed where it occurred and no message is quoted

**Test**: `PdfIssueNotes_Report_DocumentAndPageIssues_PlacesEachWithoutQuoting`

Proves a structure defect on the document and on page 3 and a syntax error on page 1 become exactly two notes: `The
PDF reader reported 2 defects in the document's tag structure (structure.defect) for the document as a whole and on
page 3.` and `The PDF reader reported 1 damaged piece of page content it had to skip or repair
(content.syntax-error) on page 1.`, and that no note contains the issues' message text. Evidence for
`DocDownPdf-PdfIssueNotes-AggregatesPerCode` and `DocDownPdf-PdfIssueNotes-NamesCodeInPlainLanguage`.

#### An unknown kind gets a generic phrase and its code

**Test**: `PdfIssueNotes_Report_UnknownKind_UsesGenericPhraseAndCode`

Proves an issue of a kind this unit does not know is reported as `The PDF reader reported 1 other problem
(future.code) on page 1.` Evidence for `DocDownPdf-PdfIssueNotes-NamesCodeInPlainLanguage`.

#### Page lists are worded naturally and bounded

**Test**: `PdfIssueNotes_DescribePages_PageSets_WordsBoundedLists`

Proves a set of pages, given zero-based and in any order, is worded `page 4`, `pages 1 and 2`, `pages 1, 2, and 5`,
and, for 21 pages, the first twenty pages followed by `and 1 more page`. Evidence for
`DocDownPdf-PdfIssueNotes-DescribesPages`.

#### Issues are described by code, never by message

**Test**: `PdfIssueNotes_DescribeByCode_DamagedDocumentIssues_DescribesByCodeWithoutQuoting`

Proves two page-tree defects and one structure defect are described as `2 defects in the document's page tree
(page.access-failure)` and `1 defect in the document's tag structure (structure.defect)`, that with room for one code
the description ends `; and 1 more kind of problem`, that no message text is quoted, and that no issues describe as
an empty string. Evidence for `DocDownPdf-PdfIssueNotes-DescribesIssuesByCode`.

#### A null sink is rejected

**Test**: `PdfIssueNotes_Report_NullSink_ThrowsArgumentNullException`

Proves the sink is mandatory. This scenario verifies argument validation only and is evidence for no requirement.
