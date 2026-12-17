## PdfIssueNotes Verification Design

This document describes the unit-level verification strategy for `PdfIssueNotes`, which turns the problems PdfKit
records while reading a document into plain notes aggregated per page and per code.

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

Per IEC 62304 Section 5.5.2, a `PdfIssueNotes` unit test run passes when many issues of one code on one page become
one note with their count and code; when an informational issue is not reported; when hidden-text, unmapped-glyph,
private-use, image, and annotation issues, a text limit on a truncated page, and a metadata defect after the
unreadable-information note are not reported; when a region-detection limit on a truncated page is still reported;
when the document's note comes first and the pages follow in ascending order; when an unknown kind is stated with a
generic phrase and its code; and when a null sink is refused. Any note per issue, quoted issue message, or condition
reported twice is a failure.

### Test Scenarios

#### Repeated issues are aggregated into one note with counts

**Test**: `PdfIssueNotes_Report_RepeatedIssuesOnOnePage_AggregatesIntoOneNoteWithCount`

Proves 500 unknown-operator warnings and one font defect on page 5 become the single note `Page 5: the PDF reader
reported problems on this page: 500 drawing operations it could not apply (content.unknown-operator); 1 font defect
that can make text wrong or missing (font.defect).` Evidence for `DocDownPdf-PdfIssueNotes-AggregatesPerPageAndCode`
and `DocDown-OTS-PdfKitCore-IssueModel`.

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

#### The document comes first, pages follow, and no message is quoted

**Test**: `PdfIssueNotes_Report_DocumentAndPageIssues_ReportsDocumentFirstThenPagesWithoutQuoting`

Proves issues on page 3, on the document, and on page 1 become three notes in the order document, page 1, page 3, and
that no note contains the issues' message text. Evidence for `DocDownPdf-PdfIssueNotes-AggregatesPerPageAndCode` and
`DocDownPdf-PdfIssueNotes-NamesCodeInPlainLanguage`.

#### An unknown kind gets a generic phrase and its code

**Test**: `PdfIssueNotes_Report_UnknownKind_UsesGenericPhraseAndCode`

Proves an issue of a kind this unit does not know is reported as `1 other problem (future.code)`. Evidence for
`DocDownPdf-PdfIssueNotes-NamesCodeInPlainLanguage`.

#### A null sink is rejected

**Test**: `PdfIssueNotes_Report_NullSink_ThrowsArgumentNullException`

Proves the sink is mandatory. Evidence for `DocDownPdf-PdfIssueNotes-AggregatesPerPageAndCode`.
