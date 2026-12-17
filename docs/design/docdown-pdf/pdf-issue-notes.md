## PdfIssueNotes

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfIssueNotes` turns the problems PdfKit records while reading a document into plain extraction notes. PdfKit
records a structured `PdfIssue` for every defect it tolerated — an operator it could not apply, a font whose text may
be wrong, a stream it could not read — and each is a step of the extraction that did not fully complete, which is
what an `ExtractionNote` exists to carry. A damaged page can record hundreds of identical issues, so this unit groups
them by page and by PdfKit's stable code and writes one note per page and one for the document.

### Data Model

`PdfIssueNotes` is an `internal static class` with no state.

- **`RegionLimitNames`** (private static set) - the limits of geometric region detection (`MaxRulings`,
  `RulingIntersections`, `MaxTables`, `MaxGridCells`), which do not cut a page's text short and so are not covered by
  the truncated-pages note.
- **`PdfIssueNoteContext`** (`internal sealed record`) - what the extraction has already reported: the zero-based
  indexes of the pages the truncated-pages note names, and whether the unreadable-information note was recorded.

### Key Methods

- **`static void Report(IExtractionSink sink, IEnumerable<PdfIssue> issues, PdfIssueNoteContext context)`** - keeps
  the reportable issues (`IsReportable`), groups them by `PageIndex` (the document's own issues, with a null index,
  first; then the pages in ascending order) and, within a group, by `Code` in ordinal order, and records one note per
  group: `Page 5: the PDF reader reported problems on this page: 500 drawing operations it could not apply
  (content.unknown-operator).`, or for the document `The PDF reader reported problems with the document as a whole:
  …`. Several codes on one page are separated by semicolons. Nothing is recorded when no issue survives.
- **`IsReportable`** (private) - skips an issue of `Information` severity (it lost no content); a severity PdfKit adds
  later counts as at least a warning. It also skips the kinds another note states — `HiddenText`, `UnmappedGlyphs`,
  `PrivateUseCharacters` (the text extractor's page notes), `ImageDefect` (the image accounting), and
  `AnnotationDefect` and `AnnotationAppearance` (annotations are read apart from the content) — a `MetadataDefect` of
  the document when the unreadable-information note was recorded, and a `LimitReached` issue on a truncated page
  unless it names a region-detection limit.
- **`Describe`** and **`PhraseFor`** (private) - state a group as its count, a fixed singular or plural phrase for
  its `PdfIssueKind` (for example "drawing operations it could not apply" for `ContentOperation`, "font defects that
  can make text wrong or missing" for `FontDefect`), and PdfKit's code in parentheses. A kind PdfKit adds later is
  stated as "other problems", and its code still identifies it exactly. PdfKit's `Message` is never quoted, because
  it can echo text of the document, hidden text included.

### Error Handling

A null sink, issue sequence, or context is rejected with `ArgumentNullException`. The method otherwise cannot fail.

### Dependencies

- **PdfKit.Core** (OTS) - `PdfIssue` (`Kind`, `Severity`, `Code`, `PageIndex`, and `LimitName`), `PdfIssueKind`, and
  `PdfIssueSeverity`.
- **DemaConsulting.DocDown.Core** - `IExtractionSink` and `ExtractionNote`.

### Callers

`PdfDocumentExtractor`, after the content has been read, with the issues of the document and of the layout analysis
and the context of the notes already recorded. See *PdfDocumentExtractor Design*.
