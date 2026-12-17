## PdfRegionWriter

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfRegionWriter` renders the tables and lists PdfKit's layout analysis finds on a page as GitHub-flavored markdown
tables and markdown lists. A PDF draws a table as positioned text and ruling lines and a list as labels beside
indented text; written as paragraphs, both lose the structure a reader relies on. PdfKit reports that structure as
regions (from the tags of a tagged page, and from ruling lines, aligned whitespace, and list labels of an untagged
one), and this unit turns each region into the markdown construct that carries it, mirroring the Word backend's
`WordTableWriter`.

The unit never reads a block's text itself: the caller passes the function that turns blocks into the visible,
cleaned text written everywhere else, so a cell or a list item leaves hidden text out and expands ligatures exactly as
a paragraph does.

### Data Model

`PdfRegionWriter` is an `internal static class` with no state.

- **`OrderedNumberings`** (private static set) - the list numberings written as an ordered list: `Decimal`,
  `LowerAlpha`, `UpperAlpha`, `LowerRoman`, and `UpperRoman`. Every other numbering (`None`, the bullet shapes, and
  PdfKit's `Unordered` for a geometric list with any other marker) is written as an unordered list.
- **`PdfTableMarkdown`** (`internal sealed record`) - the rendered table (caption line and table, or empty) and the
  number of cells flattened.
- **`PdfListMarkdown`** (`internal sealed record`) - the rendered list (or empty) and the number of items written,
  nested ones included.

### Key Methods

- **`static PdfTableMarkdown WriteTable(PdfLayoutTable table, Func<IReadOnlyList<PdfLayoutBlock>, string> textOf)`** -
  builds a rectangular grid of this page's rows and `max(ColumnCount, rightmost cell edge)` columns. Each cell is
  placed at its row's position on the page and its own `Column` (`PlaceCell`); the other grid cells its `RowSpan` and
  `ColSpan` cover, on rows present on this page, are left empty and counted as flattened, and each table or list
  nested in a cell adds one more. A cell's text is its blocks' visible text separated by `<br>`, followed by the text
  of any nested region, with `|` escaped as `\|` and line breaks turned into `<br>` (`CellText`, `EscapeCell`). The
  header row is the first row PdfKit marks as a header (in a table head, or every cell a header cell); when there is
  none, the first row stands in, because a GitHub-flavored markdown table cannot exist without one. The caption
  blocks on this page, when there are any, are written as their own paragraph immediately before the table. A table
  with no cell text writes nothing, so no empty table shell is emitted.
- **`static PdfListMarkdown WriteList(PdfLayoutList list, Func<IReadOnlyList<PdfLayoutBlock>, string> textOf)`** -
  writes one line per item (`AppendList`): an ordered list's marker is the item's own decimal label number when its
  label is a decimal number (so the label is not repeated), and otherwise `{Index + 1}. ` followed by the label (such
  as `a)`); an unordered list's marker is `- `, followed by the label only when it holds a letter or digit, so a bare
  bullet glyph, dash, or private-use symbol is dropped. A list or table nested in an item is written under it,
  indented to the item's content column (`AppendNestedRegions`); an item holding nothing but a nested list (the way a
  tagged PDF often nests one) nests it under the item before. A table nested in a list item cannot be represented
  there, so its text becomes an indented line of the item.

### Error Handling

A null region or text function is rejected with `ArgumentNullException`. A cell whose column lies outside the grid is
ignored rather than throwing. Both methods are pure.

### Dependencies

- **PdfKit.Layout** (OTS) - `PdfLayoutTable`, `PdfLayoutTableRow`, `PdfLayoutTableCell`, `PdfLayoutList`,
  `PdfLayoutListItem`, `PdfLayoutRegion`, and `PdfLayoutBlock`.

### Callers

`PdfTextExtractor`, which writes each region where it is read and supplies its visible-text reader as the text
function. See *PdfTextExtractor Design*.
