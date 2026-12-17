## PdfIssueNotes

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfIssueNotes` turns the problems PdfKit records while reading a document into plain extraction notes. PdfKit
records a structured `PdfIssue` for every defect it tolerated — an operator it could not apply, a font whose text may
be wrong, a stream it could not read — and each is a step of the extraction that did not fully complete, which is
what an `ExtractionNote` exists to carry. A damaged page can record hundreds of identical issues, and a long damaged
document can record them on every page, so this unit groups them by PdfKit's stable code and writes one note per code
for the whole document, naming at most twenty pages. It also words the bounded page lists every PDF note and
inventory count shares, and describes a damaged document's issues by code for the repair note and the page-loss
failure, so no PdfKit message reaches any of them.

### Data Model

`PdfIssueNotes` is an `internal static class` with no state.

- **`MaxNamedPages`** (`internal const int`, 20) - the most page numbers any PDF note or inventory detail names; the
  number of pages not named is always stated.
- **`RegionLimitNames`** (private static set) - the limits of geometric region detection (`MaxRulings`,
  `RulingIntersections`, `MaxTables`, `MaxGridCells`), which do not cut a page's text short and so are not covered by
  the truncated-pages note.
- **`PdfIssueNoteContext`** (`internal sealed record`) - what the extraction has already reported: the zero-based
  indexes of the pages the truncated-pages note names, and whether the unreadable-information note was recorded.

### Key Methods

- **`static void Report(IExtractionSink sink, IEnumerable<PdfIssue> issues, PdfIssueNoteContext context)`** - keeps
  the reportable issues (`IsReportable`), groups them by `Code` in ordinal order, and records one note per code with
  the total count and where the issues occurred: `The PDF reader reported 500 drawing operations it could not apply
  (content.unknown-operator) on page 1.`; `… for the document as a whole.` for issues with a null `PageIndex`; or
  `… for the document as a whole and on pages 2 and 3.` for both. Nothing is recorded when no issue survives.
- **`static string DescribePages(IReadOnlyCollection<int> pageIndexes)`** - states zero-based page indexes as a
  one-based, ascending list: `page 3`, `pages 1 and 2`, `pages 1, 2, and 4`, or, past `MaxNamedPages`, the first
  twenty followed by `and 7 more pages`. Used by every PDF note and inventory detail that names pages.
- **`static string DescribeByCode(IEnumerable<PdfIssue> issues, int maxCodes)`** - states issues as one phrase per
  code (`2 defects in the file's structure (xref.rebuilt)`), ordered by code and separated by semicolons, naming at
  most `maxCodes` codes and ending `; and N more kinds of problem` beyond them; empty when there are no issues.
  Every severity is described, because the caller describes a damaged document's whole account of its damage.
- **`IsReportable`** (private) - skips an issue of `Information` severity (it lost no content); a severity PdfKit adds
  later counts as at least a warning. It also skips the kinds another note states — `HiddenText`, `UnmappedGlyphs`,
  `PrivateUseCharacters` (the text extractor's note and inventory count), `ImageDefect` (the image accounting), and
  `AnnotationDefect` and `AnnotationAppearance` (annotations are read apart from the content) — a `MetadataDefect` of
  the document when the unreadable-information note was recorded, and a `LimitReached` issue on a truncated page
  unless it names a region-detection limit.
- **`Describe`** and **`PhraseFor`** (private) - state a group as its count, a fixed singular or plural phrase for
  its `PdfIssueKind` (for example "drawing operations it could not apply" for `ContentOperation`, "font defects that
  can make text wrong or missing" for `FontDefect`), and PdfKit's code in parentheses. A kind PdfKit adds later is
  stated as "other problems", and its code still identifies it exactly. PdfKit's `Message` is never quoted, because
  it can echo text of the document, hidden text included.

### Error Handling

A null sink, issue sequence, or context is rejected with `ArgumentNullException`. The methods otherwise cannot fail.

### Dependencies

- **PdfKit.Core** (OTS) - `PdfIssue` (`Kind`, `Severity`, `Code`, `PageIndex`, and `LimitName`), `PdfIssueKind`, and
  `PdfIssueSeverity`.
- **DemaConsulting.DocDown.Core** - `IExtractionSink` and `ExtractionNote`.

### Callers

`PdfDocumentExtractor` calls `Report` after the content has been read, with the issues of the document and of the
layout analysis and the context of the notes already recorded, and calls `DescribeByCode` for the repair note and
the page-loss failure. `PdfTextExtractor` calls `DescribePages` for its notes and inventory counts. See
*PdfDocumentExtractor Design* and *PdfTextExtractor Design*.
