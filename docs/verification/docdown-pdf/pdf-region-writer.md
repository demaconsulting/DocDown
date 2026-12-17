## PdfRegionWriter Verification Design

This document describes the unit-level verification strategy for `PdfRegionWriter`, which writes the tables and
lists PdfKit's layout analysis finds as GitHub-flavored markdown tables and markdown lists.

### Verification Approach

`PdfRegionWriter` is verified through unit tests in `PdfRegionWriterTests.cs` in `DemaConsulting.DocDown.Pdf.Tests`,
with method names beginning with `PdfRegionWriter_`.

The regions are produced by PdfKit's layout analysis — the unit's documented input — of PDFs generated at test time
by `PdfFidelityFixtures`, asking for tagged and geometric regions as the text extractor does. The text function is a
plain stand-in that joins each block's text, so the tests depend only on this unit and PdfKit.Layout. Because the
markdown of a table or list is exactly defined, the assertions compare the complete output.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: regions from PDFs generated at test time; no committed binaries and no network access
- **Filesystem**: none; the unit performs no I/O
- **Mocking**: the text function is a stand-in; PdfKit's analysis is real
- **Isolation**: each test opens and disposes its own document

### Acceptance Criteria

Per IEC 62304 Section 5.5.2, a `PdfRegionWriter` unit test run passes when a tagged table is written with its header
row first, its caption before it, its spanning cells' text in the first cell they cover, the covered cells empty and
counted, and a pipe escaped; when a table declaring no header row uses its first row as the header; when a table with
no visible cell text writes nothing; when a lettered list keeps its labels, a nested bulleted list is indented under
its item without its bullet glyphs, and a decimal list uses markdown's own numbers; when geometric lists are written
as an ordered and an unordered list; and when a null region is refused. Any merged or covered cell text written
twice, unescaped pipe, missing header row, or dropped meaningful label is a failure.

### Test Scenarios

#### A tagged table with merged cells is flattened and its pipe escaped

**Test**: `PdfRegionWriter_WriteTable_TaggedTableWithMergedCells_FlattensSpansAndEscapesPipe`

Proves the exact markdown of a captioned three-by-three tagged table whose header row is made of header cells, whose
first body cell spans two rows, and whose last row has a cell spanning two columns: the caption on its own line, the
header row, the covered cells empty, `12|14` escaped as `12\|14`, and two cells counted as flattened. Evidence for
`DocDownPdf-PdfRegionWriter-WritesGfmTables`, `DocDownPdf-PdfRegionWriter-FlattensMergedCells`,
`DocDownPdf-PdfRegionWriter-WritesTableCaption`, and `DocDown-OTS-PdfKitLayout-Regions`.

#### A table without a header row uses its first row

**Test**: `PdfRegionWriter_WriteTable_RuledTableWithoutHeaderRow_UsesFirstRowAsHeader`

Proves a table PdfKit detected from a ruled grid, which declares no header row, is written with its first row as the
header and nothing flattened. Evidence for `DocDownPdf-PdfRegionWriter-WritesGfmTables` and
`DocDown-OTS-PdfKitLayout-Regions`.

#### A table without visible text writes nothing

**Test**: `PdfRegionWriter_WriteTable_NoVisibleCellText_WritesNothing`

Proves no empty table shell is written when the text function sees nothing in any cell, as for a table whose text is
entirely hidden. Evidence for `DocDownPdf-PdfRegionWriter-WritesGfmTables`.

#### Tagged lists keep meaningful labels and nest

**Test**: `PdfRegionWriter_WriteList_TaggedLists_KeepsMeaningfulLabelsAndNests`

Proves a `/LowerAlpha` list is written as an ordered list keeping its `a)` and `b)` labels, that its nested `/Disc`
list is indented under item `b)` without the bullet glyphs, with four items counted, and that a `/Decimal` list's
`1.` and `2.` labels become markdown's own numbers. Evidence for `DocDownPdf-PdfRegionWriter-WritesMarkdownLists` and
`DocDown-OTS-PdfKitLayout-Regions`.

#### Geometric lists are written as ordered and unordered lists

**Test**: `PdfRegionWriter_WriteList_UntaggedLists_WritesOrderedAndUnorderedLists`

Proves a numbered list and a bulleted list PdfKit detected from their labels are written as `1.`-numbered and
`-`-marked lists. Evidence for `DocDownPdf-PdfRegionWriter-WritesMarkdownLists` and `DocDown-OTS-PdfKitLayout-Regions`.

#### A null table is rejected

**Test**: `PdfRegionWriter_WriteTable_NullTable_ThrowsArgumentNullException`

Proves the region is mandatory. Evidence for `DocDownPdf-PdfRegionWriter-WritesGfmTables`.
