## PdfKit.Layout

### Purpose

`DemaConsulting.PdfKit.Layout` is the managed layout analysis `DemaConsulting.DocDown.Pdf`'s text extractor renders
page text from. It groups a page's positioned letters into words, lines, and blocks and orders the blocks as a reader
would read them — from the document's tagged structure when that structure is usable, and from the page geometry
otherwise — and it carries the heading levels a tagged document declares through to the blocks, and infers heading
levels from the font statistics of an untagged page. It also marks hidden
text, classifies each page's content, finds tables, lists, figures, and page decorations, links the parts of a
broken paragraph, and reports the problems it found. It was chosen because
it is the layout companion of `PdfKit.Core`, is fully managed with no dependency beyond `PdfKit.Core`, ships real
`net10.0` and `net11.0` assets, and is MIT licensed.

### Features Used

- `PdfLayoutAnalyzer.Analyze(PdfDocument, PdfLayoutOptions?, CancellationToken)`
- `PdfLayoutOptions`, every member stated explicitly: `Mode` (`Automatic`), `Reading` (null, PdfKit's default
  structure-coverage threshold), `RegionDetection` (`TaggedThenGeometric`), `StructuredRegions` (`true`),
  `GeometricRegions` (`PdfGeometricRegionOptions.Default` with ruled tables, whitespace tables, and lists detected),
  `HonorArtifacts` (`true`), `IncludeImages` (`true`), `InferHeadings` (`true`), `MaxLettersPerPage` (250 000),
  `Words`, `Lines`, `Blocks`,
  `Figures`, `ReadingOrder`, and `HeadersFooters` (each at its `Default`), `PageIndexes`, and `Text`: a
  `PdfTextExtractionOptions` (from `PdfKit.Core`) with `HiddenText = Mark`, `ApplyActualText = false`, and every
  other text option stated
- `PdfBlockTextOptions` (`LineBreaks = false`, `Dehyphenate = true`, `ExpandLigatures = true`,
  `UnicodeNormalization = NFC`, and, for a block that mixes hidden and visible words, `ExcludeHiddenText = true`,
  which drops only the letters PdfKit marks hidden for a definite reason) through `PdfLayoutBlock.GetText`
- `PdfLayoutDocument.Pages` and `Issues`; `PdfLayoutPage.PageIndex`, `Items`, `Blocks`, `Regions`, `Figures`,
  `Decorations` (with `PdfLayoutDecoration.Block` and its `Letters`), `ContentKind`, `Statistics`, and `IsTruncated`
  (a page whose letters the analysis cut short, which `PdfTextExtractor` names in a plain note)
- `PdfLayoutItem.ReadingIndex`, `PageIndex`, `HeadingLevel` (declared by the structure, or inferred from the font
  statistics of a page laid out from geometry), `HeadingSource`, and `StructureType`; `PdfLayoutBlock.Lines`,
  `IsHidden`, `HiddenReasons`, `NextPart`, and `Letters`; `PdfLayoutLine.Text` and `Words`; `PdfLayoutWord.Text`,
  `IsHidden`, `HiddenReasons`, `IsBold`, and `Letters`
- `PdfLayoutRegion.FirstItemIndex`, `ContentItems`, and `StructurePath`; `PdfLayoutTable.Rows`, `ColumnCount`, and
  `CaptionBlocks`; `PdfLayoutTableRow.Index`, `IsHeader`, and `Cells`; `PdfLayoutTableCell.Column`, `RowSpan`,
  `ColSpan`, `IsHeader`, `Blocks`, and `Regions`; `PdfLayoutList.ListNumbering` and `ListItems`;
  `PdfLayoutListItem.Index`, `LabelBlocks`, `BodyBlocks`, and `Regions`
- `PdfLayoutFigure.Image`, `CaptionBlocks`, `AlternateDescription`, and `Letters`

The options are pinned explicitly so that DocDown's content contract is stated in DocDown's code rather than inherited
from a library default: hidden text is marked (so it can be left out word by word, counted, and kept on a page shaped
like a scan), replacement text (`/ActualText`) is not applied (so every word holds the text of the glyphs the page
draws, and a replacement that is never drawn reaches no output), `/Artifact` content and repeating headers, footers,
page numbers, and margin text become decorations
that are left out, images become figures whose captions and alternate descriptions describe them, and tables and
lists come from tags and from ruling lines, aligned columns, and list labels. `ContentKind == OcrLayer` is one of the
conditions for keeping invisible text, never the only one: it needs only that half of a page's letters be invisible,
and a page-sized image is set apart as a page background rather than a figure, so the image under an OCR layer is
measured through `PdfKit.Core`'s image listing instead. Heading inference is on: a block of a page laid out from
geometry gets the level PdfKit infers from the font statistics (`HeadingSource = FontStatistics`), conservatively
and ranked by size and weight across the analyzed pages, while a tagged page keeps only the levels its structure
declares (`HeadingSource = Structure`), because the structure always wins. PdfKit takes the body size it ranks against
from the letters of the analyzed pages it does not mark hidden, so white filler in a small size leaves it alone, but
it counts the letters whose visibility it leaves undetermined, so filler under a soft mask or a blend mode it cannot
evaluate, which `PdfTextExtractor` leaves out itself, can still make visible body text look like headings;
`PdfTextExtractor` therefore keeps an inferred level only when the block's letters stand out from the body size of
the letters it writes by PdfKit's own two style rules, so body text is never promoted. A block whose hidden letters
are all left
out is read with `ExcludeHiddenText = true`, so PdfKit drops them before it joins and cleans the visible words; a
block holding a glyph DocDown leaves out itself, or mixing kept OCR words with hidden words that are left out, is
rebuilt by DocDown instead, because the option drops every hidden letter and knows nothing of DocDown's own glyph
checks. A letter whose visibility PdfKit leaves undetermined is not hidden, so a word, line, or block holding one is
not marked hidden and `ExcludeHiddenText` keeps it; its reasons are still kept per letter, which is how
`PdfTextExtractor` finds the soft-masked letters it leaves out itself.

### Integration Pattern

`PdfKit.Layout` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.Pdf` package. It is called
once per extraction, over the selected pages of the already-open `PdfKit.Core` document, inside
`PdfTextExtractor`. It holds no state between calls.

**Versioning.** A plain (minimum) version, kept at the same version as `PdfKit.Core` (see the project file) by
the Dependabot group. No exact pin is used.

**Containment as a risk control.** `PdfKit.Layout` types appear only in `PdfTextExtractor.cs`, `PdfRegionWriter.cs`, and
`PdfDocumentExtractor.cs` (which passes the analysis between units) and in no public
signature; the same reflection test that guards `PdfKit.Core` covers it.

**Native assets.** None. `PdfKit.Layout` is fully managed, and its only dependency is `PdfKit.Core`. The inspection of
the shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`), which carries it, checks nothing is under
`runtimes/` and that the assembly is present.

### Licensing

`PdfKit.Layout` is MIT, published by DEMA Consulting (<https://github.com/demaconsulting/PdfKit>) — the same maintainer
as `PdfKit.Core`. It carries no third-party data of its own; the Adobe data that `PdfKit.Core` embeds makes that
package `MIT AND BSD-3-Clause AND APAFML` — see *PdfKit.Core*.
