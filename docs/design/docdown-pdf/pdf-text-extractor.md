## PdfTextExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfTextExtractor` turns PdfKit's layout analysis of the selected pages into markdown. Its responsibility is to
render, in human reading order, the text a reader of each page sees, taken from the glyphs the page draws and never
from a replacement text the PDF supplies for them: the headings a tagged document declares,
paragraphs (joined across a column break), tables and lists (through `PdfRegionWriter`), and the image links of the
page, placed where the figure that drew them is read. It preserves page boundaries; counts what it wrote and, for the
content inventory, what it left out on purpose or how a page was read (hidden characters by reason, page decorations,
pages without a text layer, pages with OCR-layer text, and private-use characters); and records the notes that say
what it could not read faithfully: glyphs without a Unicode mapping, flattened table cells, and pages a layout limit
cut short. It also collects the text of each figure so the image extractor can describe the figure's image.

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
  `AnnotationAppearances = None`, `ApplyActualText = false`, `ExpandLigatures = true`, `UnicodeNormalization = NFC`,
  `MinimumVisibleFontSize = 1`, `UnmappedCharacter = U+FFFD`, the default optional-content context, `MaxIssues =
  1000`, and `MaxTextLength = 16 000 000`. The page selection is applied per call through `PageIndexes`.
  `ApplyActualText = false` is a containment decision. A marked-content `/ActualText` entry is replacement text the
  PDF supplies for the glyphs of a span; it is never drawn. With replacement applied, PdfKit writes it once into the
  word that holds the span's first letter, so a single visible glyph (a period) can carry a replacement of any length
  into the paragraph, a table cell, a list item, or a figure caption, and from the caption into the image's link text
  and file name, while every letter of the span counts as visible and no hidden-text count reveals it. With it off,
  every word, line, and block holds the decoded text of its own glyphs, so DocDown writes the glyphs the page actually
  draws. The cost is that a producer's legitimate replacement (a glyph without Unicode text, a decorative ligature, a
  right-to-left run in visual order) is not used: such a glyph is written as it decodes, and one with no Unicode text
  is written as U+FFFD and stated in the unmapped-glyph note.
- **`BlockTextOptions`** (`PdfBlockTextOptions`) - how a block's text is read: lines joined into one paragraph
  (`LineBreaks = false`), line-end hyphenation removed (`Dehyphenate = true`), ligatures expanded, and NFC
  normalization. The ligature and normalization options of `LayoutOptions.Text` only shape PdfKit's page text, so
  these options are what actually clean the markdown.
- **`OcrLayerReason`** (private `const`) - `InvisibleRenderMode`, the only hidden reason a kept OCR-layer word may
  have; a word hidden for any further reason (clipped, occluded, white, in a layer that is off) is omitted even on a
  scanned page.
- **`OcrPageMinImageCoverage`** (`internal const double`, 0.8) - the smallest share of the displayed page (its crop
  box after rotation) that the visible part of one drawn image must cover for the page's invisible text to be kept. A
  scanner writes the whole page as one image; 80 percent leaves room for trimmed margins while a page carrying a
  picture or a logo stays far below it.
- **`OcrPageMaxVisibleLetterShare`** (`internal const double`, 0.05) and **`OcrPageVisibleLetterAllowance`**
  (`internal const int`, 20) - a page keeps its invisible text only when its visible letters (whitespace excluded,
  body, figures, and decorations alike) are fewer than 20 or at most 5 percent of all its letters. A stamp or a page
  number added after scanning is allowed; a meaningful visible paragraph beside invisible text is the shape of a
  planted instruction, so the page's invisible text is omitted.
- **`PageTextReader`** (private nested class) - reads one page's visible text, decides once per page whether it keeps
  an OCR layer (all three conditions above plus PdfKit's `ContentKind == OcrLayer`), tallies the hidden characters it
  leaves out, in total and by single `PdfHiddenReasons` flag, and counts the invisible characters it keeps.
- **`TextJoiner`** (private nested static class) - joins pieces of text as PdfKit joins a block's lines, and
  collapses whitespace.
- **`DocumentTally`** (private nested class) - heading, paragraph, list-item, flattened-cell, and decoration counts,
  the structure paths of the tables written, the truncated pages, and the per-document counts of hidden characters
  (by reason), pages without a text layer, pages with a kept OCR layer and the characters kept, private-use
  characters, and unmapped glyphs, each with the pages it occurred on.
- **`PdfTextResult`** (`internal sealed record`) - the rendered markdown, the heading, paragraph, table, and
  list-item counts, the zero-based indexes of the truncated pages (which the issue notes skip), and `PageFeatures`,
  the content-inventory counts of what the pages left out on purpose and how they were read.

### Key Methods

- **`static PdfLayoutDocument? Analyze(PdfDocument document, IReadOnlyList<PdfPage> pages, CancellationToken)`** -
  analyzes the selected pages in one `PdfLayoutAnalyzer.Analyze` call, so headers and footers repeating across them
  are recognized and a table continuing onto the next page is joined. An empty selection is not analyzed and yields
  `null`, because a null `PageIndexes` would mean every page.
- **`static IReadOnlyDictionary<PdfImageDrawKey, PdfFigureText> CollectFigureText(PdfLayoutDocument? layout)`** - for
  every figure that draws an image, its visible caption text and its alternate description, keyed by
  `PdfImageDrawKey.Of(page, figure.Image)`: the page and the path of the drawing operation that painted the image,
  which is the same for the image PdfKit's image listing returns. No position is compared. A caption is read with
  every kind of hidden text left out, an OCR layer included. The alternate description (`/Alt`) is the author's own
  description of the image rather than page text, so it is passed on unfiltered, as the Word backend passes a
  picture's description; the system design records this as an accepted risk.
- **`static PdfTextResult Extract(PdfLayoutDocument? layout, IReadOnlyList<PdfPage> pages, string? documentTitle,
  IReadOnlyList<PdfExtractedImage> images, IExtractionSink sink, CancellationToken)`** - writes the document title
  when present and, per page, a `<!-- docdown:page N -->` marker and the page body (`AppendPage`), and adds the page's
  counts to the tally; then the document notes: unmapped glyphs, truncated pages, and flattened table cells. The
  title is the document's declared title metadata (`/Title`), not drawn text, and is written as the level-one heading
  unfiltered, as declared metadata is written to `metadata.json`; the system design records this as an accepted risk.
  A page PdfKit classifies as an OCR layer is first measured with `LargestImageCoverage` on its `PdfPage` from `pages`;
  no other page is measured, so the extra image listing costs nothing on an ordinary page.
- **`LargestImageCoverage`** (private) - lists the page's drawn images with PdfKit.Core's image listing (PdfKit.Layout
  sets a page-sized image apart as a page background, not a figure) and returns the largest share of the page area
  that the visible part of one image covers. An image PdfKit marks hidden for any reason (`IsHidden`: clipped out
  entirely, outside the crop box, transparent, in a layer that is off, occluded) is skipped. For each other image two
  areas are computed: its display bounds clipped to the displayed page, and its whole bounds' area weighted by
  `PdfPageImage.VisibleFraction`, the share of its bounds inside both the clip and the crop box. The smaller of the two
  is the covered area: the visible fraction already excludes the part beyond the crop box, and the clipped bounds
  alone ignore the clip. PdfKit marks an image hidden only when nothing of it is inside the clip, so without the
  weighting a page-sized image clipped to a one-point square would count as covering the whole page.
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
  hidden, unless the page keeps its OCR layer and the word's only hidden reason is `OcrLayerReason`. The same reader
  supplies the text of table cells, table captions, list items, and figure captions, so hidden text is left out of
  each of them exactly as from a paragraph. Each hidden letter left out (explicit spaces excluded) is counted once in
  the total and once per reason; each kept invisible letter is counted as OCR text kept.
- **`TextJoiner.JoinParts`** - a soft hyphen at the end of the earlier piece is removed and the pieces touch; a
  hyphen after a letter is removed before a lowercase letter and kept, touching, before any other letter; anything
  else is joined with one space.
- **`DocumentTally.BuildPageFeatures`** (private) - the content-inventory counts, which follow the Word backend's
  convention for a skipped table of contents: a lower-case plural label, a singular label, and a `Detail` qualifier.
  `hidden characters omitted` is always stated, zero included (`LookedFor`), because "none was left out" is itself
  the reassurance a reader needs; its detail lists the reasons in plain words and the pages (`same color as the
  background: 42; page 1`). `page decoration blocks omitted`, `pages without a text layer`, `pages with OCR-layer
  text` (with the number of invisible characters kept), and `private-use characters` are stated only when not zero.
  None quotes the page's text.
- **`ReportUnmappedGlyphsNote`**, **`ReportTruncatedPagesNote`**, **`ReportFlattenedTableCellsNote`** (private) -
  one note each for the document: the glyphs without a Unicode mapping, from `PdfLayoutPage.Statistics`; the pages a
  text limit cut short; and the number of table cells and nested regions flattened, in the Word backend's exact
  sentence. Every page list is worded by `PdfIssueNotes.DescribePages`, naming at most twenty pages and counting the
  rest. Nothing is recorded for a zero count.

### Error Handling

Null `document`, `pages`, `images`, or `sink` are rejected with `ArgumentNullException` as caller errors. A page with
no text contributes zero counts rather than throwing. A layout page with no matching `PdfPage` is never measured, so
its invisible text is omitted. A page cut short by a layout limit is handled locally: its text
so far is written and the page is named in a note. A `PdfFormatException` from the layout analysis (an unreadable
catalog or page tree) propagates to Core. Cancellation is observed by the layout analysis and per page, and
propagates.

### Dependencies

- **PdfKit.Core** (OTS) - the open document and its pages, the image listing with each image's display bounds and
  visibility, `PdfHiddenReasons`, `PdfTextExtractionOptions`, `PdfTextNormalizer`, and `PdfTextStatistics`.
- **PdfKit.Layout** (OTS) - `PdfLayoutAnalyzer`, `PdfLayoutOptions`, `PdfBlockTextOptions`, and the analyzed pages'
  items, blocks, lines, words, regions, figures, decorations, continuations, content kind, and statistics.
- **PdfRegionWriter** - writes tables and lists. See *PdfRegionWriter Design*.
- **PdfIssueNotes** - words the bounded page lists of the notes and counts. See *PdfIssueNotes Design*.
- **PdfExtractedImage**, **PdfImageDrawKey**, and **PdfFigureText** - the image links supplied by, and the figure
  text supplied to, `PdfImageExtractor`. See *PdfImageExtractor Design*.
- **DemaConsulting.DocDown.Core** - `IExtractionSink`, `ExtractionNote`, and `ContentFeature`.

### Callers

`PdfDocumentExtractor` calls `Analyze` and `CollectFigureText` before image extraction, and `Extract` after it. See
*PdfDocumentExtractor Design*.
