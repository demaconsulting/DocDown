## ExcelOpenXmlReader

![DemaConsulting.DocDown.Excel Structure](ExcelView.svg)

### Purpose

`ExcelOpenXmlReader` is the one place that touches the Open XML spreadsheet object model. Its single
responsibility is to turn an `.xlsx` package into the backend-neutral `ExcelWorkbookModel`, preserving
every cell's value and formula verbatim and each sheet's identity and addressing, so every downstream
decision is made once against a model a test can build by hand.

### Data Model

`ExcelOpenXmlReader` is an `internal static class`, stateless and reusable. It produces an
`ExcelWorkbookModel`: the worksheets in workbook order, the deduplicated embedded images, and the workbook
metadata mapped from the OPC core properties. Each `ExcelSheetModel` carries its tab name, its non-empty
cells, its merged ranges, its image references, its charts, its shape texts, and its reviewer
comments. Each `ExcelCommentModel` carries the A1 cell reference the remark annotates, the resolved
author name (or `null` when the workbook names nobody), and the comment text taken whole.

The model also carries `CellValuesNotExtracted`, the number of cells whose value the text limits below kept out,
for the emitter to state in one note.

### Text limits

A cell refers to a shared string by index, so a small table can stand for an unbounded amount of text: a crafted
workbook holding one 1,048,576-character string referenced by 12,000 cells is 1 MiB to decode but 12 GiB of
resolved text, and reading it used about 4 GB of memory before failing with a raw `ArgumentOutOfRangeException`.
The reader therefore bounds both what it decodes and what it resolves, with two named constants:

- **`MaxWorkbookTextCharacters` = 16,000,000.** The same ceiling the PDF backend places on one document's text
  (`MaxTextLength` in `PdfTextExtractor`), so DocDown caps the text any one document contributes at one documented
  value. It bounds the characters decoded from the shared-string table, counting each item as at least one, and,
  separately, the characters of resolved cell text (values and formulas) across all worksheets.
- **`MaxSharedStringItems` = 1,048,576.** Excel's own row limit per worksheet. A table holding more distinct strings
  than one full-height column of unique values is not ordinary content; the limit bounds the index the reader
  keeps (about 8 MB of references) even when most items are empty.

The shared-string table is streamed with an `XmlReader` and never loaded as a tree. Loading stops before the item
that would exceed either limit, and text nodes are read in 4,096-character chunks, so a single enormous text node is
never materialized before the budget is checked. Resolution draws on one running `TextBudget` shared by every
worksheet. Each kept cell is charged the full length of its value and formula, so every reference to the same
string counts in full, which defeats the amplification. The first cell that does not fit, and every later cell in
the workbook, is skipped whole and counted: no value is truncated, so the extracted cells are an exact prefix of the
workbook and each one is still verbatim. A cell whose shared string lies beyond the part of the table that was
loaded is counted too. A shared-string index the table never had is malformed and still resolves to no value without
being counted. The `ArgumentOutOfRangeException` is prevented rather than caught: with the budget in place no
string the emitter builds can approach the runtime's limits, and a catch for that exception would hide real
defects.

These limits bound the shared-string table and the extracted text. They do not bound the worksheet object model
the Open XML SDK builds before a cell can be charged: inline strings, formulas, and comments are materialized
whole. What bounds that is `OfficePackageGuard.MaxPartXmlBytes` (256 MiB, sixteen bytes of XML for every character
of `MaxWorkbookTextCharacters`): the guard refuses a workbook whose workbook part or a worksheet decompresses to
more than that, before the SDK sees it, and sets aside any other oversized part, a comments or chart part for
example, with a note. A worksheet is refused rather than set aside because its cells are the workbook's content:
read as empty, it would show a complete-looking workbook whose `CellValuesNotExtracted` understates the loss.

### Comment deduplication rule

A worksheet can carry comments in two grammars at once. The legacy grammar lives in
`WorksheetPart.WorksheetCommentsPart` and names its author by index into that part's own author list.
The modern threaded grammar lives in `WorksheetPart.WorksheetThreadedCommentsParts` and names its
author by a person identifier resolved through the workbook's person part. A spreadsheet application
that writes a threaded comment normally *also* writes a legacy entry on the same cell, so that an
older reader still sees something there. Reporting both would show one remark twice, which a reader
would take as two reviewers raising the same point.

The implemented rule is positional, not textual:

> Prefer the threaded comment. Keep a legacy comment only where no threaded comment exists for that
> cell reference.

A textual rule — recognizing the backward-compatibility placeholder by its wording — was deliberately
**not** implemented. The placeholder text is not fixed: it varies by application version and locale,
and no genuine application-generated fixture was available to confirm any single pattern. Guessing at
it could either fail to suppress a real placeholder or suppress a real reviewer comment that happened
to resemble one. The positional rule cannot double-count and cannot discard an unpaired remark, which
is the property that matters.

Ordering follows the legacy part's cell order where one exists, because that part lists every
commented cell in sheet order; a thread is substituted in place of the legacy entry it pairs with.
Cells commented only in a threaded part follow afterward, in the order the threaded parts declare
them. Cell references are compared case-insensitively. Replies within a thread keep their declared
order, because a conversation read out of order misstates who answered whom.

### Key Methods

- **`ExcelWorkbookModel Read(Stream stream)`** — reads within the production limits by calling the internal overload
  with `MaxSharedStringItems` and `MaxWorkbookTextCharacters`.
- **`ExcelWorkbookModel Read(Stream stream, int maxSharedStringItems, int maxWorkbookTextCharacters)`** (internal) —
  rejects a limit below 1 with `ArgumentOutOfRangeException`, buffers the package, and runs the private `ReadPackage`
  on it. The overload exists so unit tests can prove the limits with small workbooks. `ReadPackage` has
  `OfficePackageGuard.Prepare()` inspect the package before the SDK parses any of it (see *OfficePackageGuard*),
  which refuses a DTD in any XML entry, a chart part included, and caps decompressed size (see *Text limits*), and
  measures nesting because the SDK loads a part by recursion and a part nested past the
  guard's 256-level limit would overflow the stack, which cannot be caught; opens the prepared bytes read-only; loads
  the shared-string table within the limits; loads the workbook's person display names; resolves the embedded images
  through `ExcelOpenXmlImageReader`; then walks the workbook's sheet list in order, resolving each worksheet part,
  reading its cells against the shared text budget, merged ranges, images, charts (through `ExcelChartReader`), shape
  texts (through `ExcelDrawingTextReader`), and reviewer comments; and maps the package core properties to the
  metadata, carrying the guard's notes as the model's `PackageNotes` and the budget's count as
  `CellValuesNotExtracted`. Precondition: a readable, seekable stream. Postcondition: a model whose worksheets are in
  workbook (tab) order.
- **`LoadPersonNames`** (private) — reads the workbook's person parts up front so every threaded comment
  resolves its author without re-walking the package. A workbook with no person part yields an empty map,
  and every threaded comment is then reported unattributed rather than attributed to a guess.
- **`ReadComments`** (private) — reads both comment grammars for a worksheet and applies the
  deduplication rule described above, returning one ordered list keyed by cell reference.
- **`ReadLegacyComments`** (private) — reads `WorksheetCommentsPart`, resolving each comment's author
  index against the part's own author list. An index naming no author yields no attribution rather than a
  guess; a comment with neither text nor a cell reference is dropped because it cites nothing.
- **`ReadThreadedComments`** (private) — reads every `WorksheetThreadedCommentsPart` in document order,
  resolving each comment's person identifier against the loaded person names. An unresolved identifier
  yields no attribution rather than a raw identifier that would read as a name without being one.
- **`LoadSharedStrings`** (private) — streams the shared-string table up front, within the item and character
  limits, so every string-typed cell resolves its text without re-walking the part. An item's text is the character
  data of every `t` element inside it, in document order (plain text, each rich-text run, and phonetic runs), which is
  the whole inner text the SDK reports for the item. DTDs are prohibited, as the SDK prohibits them. Returns the
  loaded items and whether loading stopped at a limit.
- **`ReadCells`** (private) — keeps only cells that carry a value or a formula, in row-major order, so a
  sparse sheet yields only its real content, charging each kept cell to the workbook's `TextBudget` and counting
  the cells the budget or the table limits kept out (see *Text limits*).
- **`ResolveValue`** (private) — resolves a cell to its verbatim text following the cell's data type: a
  shared-string or inline-string cell to its full text, a boolean to `TRUE`/`FALSE`, and every other type
  (number, date serial, error) exactly as stored so no precision is lost. Never truncated. Flags a shared-string
  index beyond the loaded items when loading stopped at a limit.
- **`TextBudget`** (private nested class) — the running cell-text budget of one read: the characters left, whether a
  cell has been refused (which refuses every later cell), and the count of cell values not extracted.
- **`ReadMergedRanges`** (private) — reads the declared merged ranges in document order, skipping a blank
  reference, so the emitter can note them beside a grid table a GFM table cannot span.

### Error Handling

A package it cannot open (`OpenXmlPackageException`, `FileFormatException`) — an encrypted, malformed, or
non-spreadsheet file — and a missing workbook part are wrapped in an `ExcelExtractionException` whose message names the
condition, so Core sees a structured failure rather than a raw SDK error and still writes the full layout. A sheet whose
relationship id the workbook does not declare is malformed and reads as a sheet with no cells, keeping its name and
position. A workbook part nested past the guard's limit surfaces as the guard's `InvalidDataException`, which explains
the refusal, and so does a workbook part or worksheet over the guard's per-part size cap, or a package over its total
cap; a worksheet or other part nested past the depth limit, and a part other than a worksheet over the size cap, reaches
the SDK only as an empty part, so a worksheet reads as a sheet with no cells, keeping its name and position, and the
guard's note says so. A relationship to a part the package does not contain is removed by the guard before the SDK opens
the package, so the item that used it is skipped like an undeclared id, and the guard's note says so. A DTD in any XML
entry of the package surfaces as the guard's `InvalidDataException` carrying `DtdRefusalMessage()` for the workbook,
decided before the SDK or the chart reader parses anything, so the parser's advice to enable DTD processing never
reaches the user and no other failure is ever explained as a DTD. A workbook whose text exceeds the limits is not an
error: the cells that fit are read and the rest are counted in `CellValuesNotExtracted` (see *Text limits*). Every other
fault propagates to Core for the same treatment. A null stream is rejected with `ArgumentNullException`.

### Dependencies

- **DemaConsulting.DocDown.Core** — `DocumentMetadata` and the OPC metadata mapping helpers.
- **DocumentFormat.OpenXml** (OTS) — `SpreadsheetDocument`, the spreadsheet element types, and the package
  parts, including the shared-string part's stream.
- **System.Xml** (.NET runtime) — `XmlReader` to stream the shared-string table without building a tree.
- **ExcelOpenXmlImageReader**, **ExcelChartReader**, **ExcelDrawingTextReader** — the three focused
  readers it delegates the drawing layer to.
- **ExcelExtractionException** — the exception it raises for an unreadable package.
- **OfficePackageGuard** — a direct unit of the Office system, outside this subsystem: inspects the package
  before the SDK opens it, refusing a DTD and what exceeds its limits, and supplies the bytes to open and the
  package notes. The reader's unit tests exercise
  it through `Read`, as a documented dependency. See *OfficePackageGuard*.

### Callers

`ExcelOpenXmlExtractor.ExtractAsync` calls `Read` over the buffered workbook bytes. The self-test round
trip also reads the embedded workbook. Nothing else calls it directly.
