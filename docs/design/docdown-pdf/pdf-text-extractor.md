## PdfTextExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfTextExtractor` turns PdfKit's layout analysis of the selected pages into markdown. Its responsibility is to
render, in human reading order, the text a reader of each page sees: the headings a tagged document declares,
paragraphs (joined across a column break), tables and lists (through `PdfRegionWriter`), and the image links of the
page, placed where the figure that drew them is read. It preserves page boundaries, counts what it wrote, and records
the notes that say what it left out or could not read faithfully: hidden text by reason, an OCR layer, a scanned
page, unreadable glyphs, flattened table cells, left-out page decorations, and pages a layout limit cut short. It also
collects the text of each figure so the image extractor can describe the figure's image.

### Data Model

`PdfTextExtractor` is an `internal static class`. It holds no mutable shared state; the per-page reader and the
document tally live only for the duration of one call.

- **`LayoutOptions`** (`PdfLayoutOptions`) - the layout options every analysis starts from, stated in full so the
  content contract is visible here: `Mode = Automatic` with `Reading = null` (tagged structure is used where it
  covers enough of the page, at PdfKit's default threshold); `RegionDetection = TaggedThenGeometric` with
  `StructuredRegions = true` and `GeometricRegions` detecting ruled tables, whitespace tables, and lists;
  `HonorArtifacts = true` (`/Artifact` content becomes decorations); `IncludeImages = true` (images become figures);
  `MaxLettersPerPage = 250 000`; every grouping, reading-order, and header-and-footer option at its stated default;
  and `Text` = a `PdfTextExtractionOptions` with `HiddenText = Mark`, `IncludeInvisibleText = true`,
  `AnnotationAppearances = None`, `ApplyActualText = true`, `ExpandLigatures = true`, `UnicodeNormalization = NFC`,
  `MinimumVisibleFontSize = 1`, `UnmappedCharacter = U+FFFD`, the default optional-content context, `MaxIssues =
  1000`, and `MaxTextLength = 16 000 000`. The page selection is applied per call through `PageIndexes`.
- **`BlockTextOptions`** (`PdfBlockTextOptions`) - how a block's text is read: lines joined into one paragraph
  (`LineBreaks = false`), line-end hyphenation removed (`Dehyphenate = true`), ligatures expanded, and NFC
  normalization. The ligature and normalization options of `LayoutOptions.Text` only shape PdfKit's page text, so
  these options are what actually clean the markdown.
- **`OcrLayerReasons`** (private `const`) - `InvisibleRenderMode | Occluded`, the hidden-text reasons of an OCR layer
  drawn invisibly over or under its scan.
- **`PageTextReader`** (private nested class) - reads one page's visible text and tallies the hidden characters it
  leaves out, in total and by single `PdfHiddenReasons` flag.
- **`TextJoiner`** (private nested static class) - joins pieces of text as PdfKit joins a block's lines, and
  collapses whitespace.
- **`DocumentTally`** (private nested class) - heading, paragraph, list-item, flattened-cell, and decoration counts,
  the structure paths of the tables written, and the truncated pages.
- **`PdfTextResult`** (`internal sealed record`) - the rendered markdown, the heading, paragraph, table, and
  list-item counts, and the zero-based indexes of the truncated pages (which the issue notes skip).
- **`MaxNamedPages`** (private `const int`, 20) - bounds how many page numbers the truncated-pages note names; the
  count it states is exact even when the list is cut short.

### Key Methods

- **`static PdfLayoutDocument? Analyze(PdfDocument document, IReadOnlyList<PdfPage> pages, CancellationToken)`** -
  analyzes the selected pages in one `PdfLayoutAnalyzer.Analyze` call, so headers and footers repeating across them
  are recognized and a table continuing onto the next page is joined. An empty selection is not analyzed and yields
  `null`, because a null `PageIndexes` would mean every page.
- **`static IReadOnlyDictionary<PdfImageDrawKey, PdfFigureText> CollectFigureText(PdfLayoutDocument? layout)`** - for
  every figure that draws an image, its visible caption text and its alternate description, keyed by
  `PdfImageDrawKey.Of(page, figure.Image)`: the page and the path of the drawing operation that painted the image,
  which is the same for the image PdfKit's image listing returns. No position is compared.
- **`static PdfTextResult Extract(PdfLayoutDocument? layout, string? documentTitle,
  IReadOnlyList<PdfExtractedImage> images, IExtractionSink sink, CancellationToken)`** - writes the document title
  when present and, per page, a `<!-- docdown:page N -->` marker, the page body (`AppendPage`), and the page notes
  (`ReportPageNotes`); then the document notes: truncated pages, left-out decorations, and flattened table cells.
- **`AppendPage`** (private) - walks `PdfLayoutPage.Items` in reading order. Every item a region holds, and every
  caption block of a table, is consumed first, and each region is written where its first item, or its caption
  when the caption comes first, is read (`AppendRegions`). A figure links the extracted images whose `DrawKey`
  matches its image (`AppendFigureImages`); a block is written by `AppendBlock`. Images no figure placed (a scanned
  page's background, an image inside a table) are linked at the end of the page. Decorations are never written;
  only their number is added to the tally.
- **`AppendRegions`** (private) - writes a table through `PdfRegionWriter.WriteTable` and a list through
  `PdfRegionWriter.WriteList`, passing `PageTextReader.VisibleText` as the text function, and adds their counts: a
  table by its `StructurePath`, so a table spanning pages counts once.
- **`AppendBlock`** (private) - reads the block's visible text and appends every later part PdfKit links to it
  (`NextPart`) that is on the same page and read after it, joined by `TextJoiner.JoinParts`, consuming each part. A
  part on another page is not joined, so text stays under its own page marker. The result is a heading when
  `HeadingLevelOf` says so, and a paragraph otherwise.
- **`HeadingLevelOf`** (private) - a block's `HeadingLevel` (set by PdfKit for a numbered heading tag) clamped to six;
  otherwise `H` is level two and `Title` level one. A page laid out from geometry carries neither, and PdfKit exposes
  no heading level or flag of its own for such a page (its font statistics are raw sizes, not a heading signal), so
  an untagged page never yields a heading.
- **`PageTextReader.VisibleText`** - the visible, cleaned text of a sequence of blocks, joined with spaces and
  collapsed. A block with nothing to leave out is read with `BlockTextOptions`. A block with a hidden word is rebuilt
  line by line from its visible words, each separated as the line's own text separates it (one space, or none for
  touching words), the lines joined by `TextJoiner.JoinLines`, and the result normalized with
  `PdfTextNormalizer.Normalize(text, true, NFC)`. Under PdfKit's marking a word is wholly hidden or wholly visible,
  which is why filtering is per word: a white word can share a line with visible ones. A word is left out when it is
  hidden, unless the page is an OCR layer (`ContentKind == OcrLayer`) and its reasons are within `OcrLayerReasons`.
  Each hidden letter left out (explicit spaces excluded) is counted once in the total and once per reason.
- **`TextJoiner.JoinParts`** - a soft hyphen at the end of the earlier piece is removed and the pieces touch; a
  hyphen after a letter is removed before a lowercase letter and kept, touching, before any other letter; anything
  else is joined with one space.
- **`ReportPageNotes`** (private) - per page: the hidden characters left out with their reasons in plain words
  (`Page N: 42 hidden characters were left out of content.md (same color as the background: 42).`); for an OCR-layer
  page, that its text comes from an invisible OCR layer and is only as accurate as that OCR; for an image-only page,
  that it appears to be a scanned image with no text layer and that DocDown performs no OCR; and, through
  `ReportUnreadableGlyphsNote`, the page's private-use characters and glyphs without Unicode text from
  `PdfLayoutPage.Statistics`. No note quotes the page's text.
- **`ReportTruncatedPagesNote`**, **`ReportDecorationsNote`**, **`ReportFlattenedTableCellsNote`** (private) - one
  note each for the document: the pages a text limit cut short; the number of decoration blocks left out; and the
  number of table cells flattened, in the Word backend's exact sentence. Nothing is recorded for a zero count.

### Error Handling

Null `document`, `pages`, `images`, or `sink` are rejected with `ArgumentNullException` as caller errors. A page with
no text contributes zero counts rather than throwing. A page cut short by a layout limit is handled locally: its text
so far is written and the page is named in a note. A `PdfFormatException` from the layout analysis (an unreadable
catalog or page tree) propagates to Core. Cancellation is observed by the layout analysis and per page, and
propagates.

### Dependencies

- **PdfKit.Core** (OTS) - the open document and its pages, `PdfHiddenReasons`, `PdfTextExtractionOptions`,
  `PdfTextNormalizer`, and `PdfTextStatistics`.
- **PdfKit.Layout** (OTS) - `PdfLayoutAnalyzer`, `PdfLayoutOptions`, `PdfBlockTextOptions`, and the analyzed pages'
  items, blocks, lines, words, regions, figures, decorations, continuations, content kind, and statistics.
- **PdfRegionWriter** - writes tables and lists. See *PdfRegionWriter Design*.
- **PdfExtractedImage**, **PdfImageDrawKey**, and **PdfFigureText** - the image links supplied by, and the figure
  text supplied to, `PdfImageExtractor`. See *PdfImageExtractor Design*.
- **DemaConsulting.DocDown.Core** - `IExtractionSink` and `ExtractionNote`.

### Callers

`PdfDocumentExtractor` calls `Analyze` and `CollectFigureText` before image extraction, and `Extract` after it. See
*PdfDocumentExtractor Design*.
