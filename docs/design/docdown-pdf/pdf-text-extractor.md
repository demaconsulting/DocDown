## PdfTextExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfTextExtractor` turns a PDF page's positioned glyphs into markdown. Its single responsibility is
to render page text in human reading order, write the headings a tagged document declares, preserve
page boundaries, place image links under the page they came from, and count the headings and
paragraphs it emitted.

### Data Model

`PdfTextExtractor` is an `internal static class`. It holds no mutable shared state; the markdown
builder and counters live only for the duration of one call.

- **`LayoutOptions`** (`PdfLayoutOptions`) - the PdfKit layout options every analysis starts from,
  stated in full so the content contract is visible here: `HiddenText = Include` (hidden text is laid
  out like visible text), `AnnotationAppearances = None`, `RegionDetection = Tagged` (no geometric
  table or list detection), `HonorArtifacts = false` (`/Artifact` content stays in the body),
  `IncludeImages = false` (image links are placed from the image extractor's results), and
  `Text = null` (no Unicode normalization or ligature expansion). The page selection is applied per
  call through `PageIndexes`.
- **`PageTextCounts`** (`internal readonly record struct`) - the heading and paragraph counts emitted
  for one page.
- **`PdfTextResult`** (`internal sealed record`) - the rendered markdown together with the total
  heading and paragraph counts for the selected pages.

### Key Methods

- **`static PdfTextResult Extract(PdfDocument document, IReadOnlyList<PdfPage> pages,
  string? documentTitle, IReadOnlyList<PdfExtractedImage> images, CancellationToken)`** - writes the
  document title when present, analyzes the selected pages in one `PdfLayoutAnalyzer.Analyze` call
  (passing the cancellation token), emits a `<!-- docdown:page N -->` marker for each page, renders
  page text, places that page's image links, and returns the total heading and paragraph counts. An
  empty page selection is not analyzed at all, because a null `PageIndexes` would mean every page.
  Preconditions: `document`, `pages`, and `images` non-null.
- **`AppendPageText`** (private) - renders one analyzed page: its header decorations first, then its
  body blocks in reading order, then every other decoration (footer, page number, margin). PdfKit
  recognizes decorations only across three or more pages that repeat text; writing them as ordinary
  paragraphs keeps the page text complete, as it was before decorations were recognized. A page with
  no blocks and no decorations contributes zero counts.
- **`HeadingLevelOf`** (private) - the heading rule. A block's `HeadingLevel` (set by PdfKit for a
  numbered heading tag on a page laid out from structure) is used as the markdown level, clamped to
  six; otherwise a block whose `StructureType` is `H` is level two and one whose type is `Title` is
  level one. Pages laid out from geometry carry neither, so an untagged page never yields a heading:
  font-statistics headings are deliberately not used.
- **`AppendDecorations`** (private) - writes decoration text as plain paragraphs, never as headings.
- **`AppendPageImages`** (private) - writes markdown image links using the relative paths returned by
  the sink.
- **`Normalize`** (private) - collapses whitespace runs, including the line breaks between a block's
  lines, into single spaces.

### Error Handling

Null `document`, `pages`, or `images` are rejected with `ArgumentNullException` as caller errors. A
page with no text contributes no text and zero counts rather than throwing. A `PdfFormatException`
from the layout analysis (an unreadable catalog or page tree) propagates to Core. Cancellation is
observed by the layout analysis and per page, and propagates.

### Dependencies

- **PdfKit.Core** (OTS) - the open document and its pages.
- **PdfKit.Layout** (OTS) - `PdfLayoutAnalyzer`, `PdfLayoutOptions`, and the analyzed pages' blocks,
  heading levels, structure types, and decorations.
- **PdfExtractedImage** - the image links supplied by `PdfImageExtractor`. See
  *PdfImageExtractor Design*.

### Callers

`PdfDocumentExtractor`, after image extraction has produced the links this unit places. See
*PdfDocumentExtractor Design*.
