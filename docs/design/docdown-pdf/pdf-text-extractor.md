## PdfTextExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfTextExtractor` turns a PDF page's positioned glyphs into markdown. Its single responsibility is
to render page text in human reading order, write the headings a tagged document declares, preserve
page boundaries, place image links under the page they came from, count the headings and
paragraphs it emitted, and say which pages a layout limit cut short.

### Data Model

`PdfTextExtractor` is an `internal static class`. It holds no mutable shared state; the markdown
builder and counters live only for the duration of one call.

- **`LayoutOptions`** (`PdfLayoutOptions`) - the PdfKit layout options every analysis starts from,
  stated in full so the content contract is visible here: `RegionDetection = Tagged` (no geometric
  table or list detection), `HonorArtifacts = false` (`/Artifact` content stays in the body),
  `IncludeImages = false` (image links are placed from the image extractor's results), and
  `Text` = a `PdfTextExtractionOptions` with `HiddenText = Include` (hidden text is laid out like
  visible text) and `AnnotationAppearances = None`, every other text option left at PdfKit's default
  (no Unicode normalization or ligature expansion). The page selection is applied per
  call through `PageIndexes`.
- **`PageTextCounts`** (`internal readonly record struct`) - the heading and paragraph counts emitted
  for one page.
- **`PdfTextResult`** (`internal sealed record`) - the rendered markdown together with the total
  heading and paragraph counts for the selected pages.
- **`MaxNamedPages`** (private `const int`, 20) - bounds how many page numbers the truncated-pages
  note names; the count it states is exact even when the list is cut short.

### Key Methods

- **`static PdfTextResult Extract(PdfDocument document, IReadOnlyList<PdfPage> pages,
  string? documentTitle, IReadOnlyList<PdfExtractedImage> images, IExtractionSink sink,
  CancellationToken)`** - writes the document title when present, analyzes the selected pages in one
  `PdfLayoutAnalyzer.Analyze` call (passing the cancellation token), emits a `<!-- docdown:page N -->`
  marker for each page, renders page text, places that page's image links, and returns the total
  heading and paragraph counts. Every analyzed page PdfKit flags as truncated (`IsTruncated`: more
  letters than the analysis reads, 250 000 by default, or a limit of PdfKit.Core's text extraction)
  still contributes the text found before the limit, and is named through `ReportTruncatedPagesNote`.
  An empty page selection is not analyzed at all, because a null `PageIndexes` would mean every page.
  Preconditions: `document`, `pages`, `images`, and `sink` non-null.
- **`ReportTruncatedPagesNote`** (private) - records one plain note stating how many of the selected
  pages were cut short, naming them, and saying only the text before the limit is included. Nothing
  is recorded when no page was truncated.
- **`AppendPageText`** (private) - renders one analyzed page: its header decorations first, then its
  body blocks in reading order, then every other decoration (footer, page number, margin). PdfKit
  takes a block repeating at the page edges for a decoration only when at least three pages are
  analyzed together (two for a page number); content marked as an `/Artifact` stays in the body
  because `HonorArtifacts` is off. Writing decorations as ordinary paragraphs keeps the page text
  complete, as it was before decorations were recognized. A page with no blocks and no decorations
  contributes zero counts.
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

Null `document`, `pages`, `images`, or `sink` are rejected with `ArgumentNullException` as caller
errors. A page with no text contributes no text and zero counts rather than throwing. A page cut
short by a layout limit is handled locally: its text so far is written and the page is named in a
note. A `PdfFormatException`
from the layout analysis (an unreadable catalog or page tree) propagates to Core. Cancellation is
observed by the layout analysis and per page, and propagates.

### Dependencies

- **PdfKit.Core** (OTS) - the open document and its pages.
- **PdfKit.Layout** (OTS) - `PdfLayoutAnalyzer`, `PdfLayoutOptions`, and the analyzed pages' blocks,
  heading levels, structure types, and decorations.
- **PdfExtractedImage** - the image links supplied by `PdfImageExtractor`. See
  *PdfImageExtractor Design*.
- **DemaConsulting.DocDown.Core** - `IExtractionSink` and `ExtractionNote`, for the truncated-pages note.

### Callers

`PdfDocumentExtractor`, after image extraction has produced the links this unit places. See
*PdfDocumentExtractor Design*.
