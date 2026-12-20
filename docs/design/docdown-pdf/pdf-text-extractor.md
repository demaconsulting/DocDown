## PdfTextExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfTextExtractor` turns PdfKit's layout analysis of the selected pages into markdown. Its responsibility is to
render, in human reading order, the text a reader of each page sees, taken from the glyphs the page draws and never
from a replacement text the PDF supplies for them: the headings a tagged document declares, or, on an untagged
page, the headings PdfKit infers from its font statistics,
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
  `InferHeadings = true` (a block of a page laid out from geometry gets the heading level PdfKit infers from the font
  statistics; a tagged page keeps only its declared levels);
  `MaxLettersPerPage = 250 000`; every grouping, reading-order, and header-and-footer option at its stated default;
  and `Text` = a `PdfTextExtractionOptions` with `HiddenText = Mark`, `IncludeInvisibleText = true`,
  `AnnotationAppearances = None`, `ApplyActualText = false`, `ExpandLigatures = true`, `UnicodeNormalization = NFC`,
  `MinimumVisibleFontSize = MinimumLegibleSize` (3 points), `MinimumContrast = MinimumLegibleContrast` (1.12),
  `UnmappedCharacter = UnmappedCharacter` (U+FFFD), the
  default optional-content context, `MaxIssues = 1000`, and `MaxTextLength = 16 000 000`. The page selection is
  applied per call through `PageIndexes`.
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
  normalization. The ligature and normalization choices match `LayoutOptions.Text`, so the page, block, and word text
  PdfKit builds is cleaned alike; stating them here keeps the block's cleaning visible where it is read.
- **`VisibleBlockTextOptions`** (`PdfBlockTextOptions`) - `BlockTextOptions` with `ExcludeHiddenText = true`: PdfKit
  drops the text of every hidden letter before it joins and cleans the lines, so the visible words of a block that
  mixes hidden and visible words read exactly as a block with nothing hidden. It drops every hidden letter, an OCR
  layer's included, and does not know DocDown's own glyph checks, so it is used only for a block that keeps no OCR
  word and holds no glyph DocDown leaves out itself.
- **`OcrLayerReason`** (private `const`) - `InvisibleRenderMode`, the hidden reason of an OCR layer drawn invisibly
  over a scan. A word whose letters are each hidden for this reason alone, or lie under the page image (see
  `CoveredReason`), may be kept; a word hidden for any further reason (clipped, white, in a layer that is off, covered
  by something other than the page image) is omitted even on a scanned page.
- **`CoveredReason`** (private `const`) - `Occluded`, the hidden reason of an OCR layer some producers draw in an
  ordinary rendering mode before the page image, so that PdfKit marks it covered by later paint rather than invisible
  (the shape of pdf.js's issue12963). A letter whose reasons within `OmittedReasons` are exactly `CoveredReason`, or
  `CoveredReason` and `OcrLayerReason`, may be kept, but only when a page image covers it (`CoveredLetters`).
- **`OcrPageMinImageCoverage`** (`internal const double`, 0.8) - the smallest share of the displayed page (its crop
  box after rotation) that the visible part of one drawn image must cover for the page's OCR text to be kept. A
  scanner writes the whole page as one image; 80 percent leaves room for trimmed margins while a page carrying a
  picture or a logo stays far below it. The same share makes an image a cover image whose letters under it may be
  kept.
- **`CoverContainmentTolerance`** (`internal const double`, 0.5) - the distance, in points, by which a letter's box
  may extend beyond a cover image's bounds and still lie under it. PdfKit marks a glyph covered only when the later
  image's bounds contain its whole box, so a covered letter lies inside up to rounding; half a point absorbs the
  rounding and stays far below the size of any letter.
- **`OcrPageMaxVisibleLetterShare`** (`internal const double`, 0.05) and **`OcrPageVisibleLetterAllowance`**
  (`internal const int`, 20) - a page keeps its invisible text only when its visible letters (whitespace excluded,
  body, figures, and decorations alike) are fewer than 20 or at most 5 percent of all its letters. A stamp or a page
  number added after scanning is allowed; a meaningful visible paragraph beside invisible text is the shape of a
  planted instruction, so the page's invisible text is omitted. A letter is visible text only when
  `PageTextReader.IsVisibleLetter` holds for it, so a glyph DocDown leaves out itself never counts.
- **`MaxGlyphTextLength`** (`internal const int`, 4) - the most Unicode scalar values the text of one drawn glyph may
  hold. A font's ToUnicode map gives each glyph its text, and a crafted map can give one visible period a whole
  sentence that no reader sees while every letter counts as visible. A glyph legitimately stands for several letters
  only as a ligature, the longest of which is three letters (`ffi`, `ffl`); four leaves room for a decomposed accent.
  Scalar values rather than grapheme clusters are counted, because a single cluster can carry an unbounded run of
  invisible tag characters.
- **`MinimumLegibleSize`** (`internal const double`, 3) - the smallest size, in points, at which drawn text is
  treated as readable, both across the baseline and along it. It is PdfKit's `MinimumVisibleFontSize`, which
  compares the smaller of the glyph's vertical em size (`PdfLetter.PointSize`) and horizontal em size (the font size
  times the horizontal scaling `Tz`, under the same matrices) with it, so a glyph squeezed to a hairline, or
  twelve-point capitals at 10 or 20 percent horizontal scaling (1.2 or 2.4 points along the baseline), is marked
  `BelowMinimumSize` although it keeps its full height. The glyph's advance width does not count, so a condensed
  font at an ordinary size is kept. Body text is 8 points or more and footnotes rarely go below 6. PdfKit compares
  the lengths of the em vectors, so a shear toward the baseline, which keeps both lengths, is measured by DocDown
  itself (`GlyphGeometry.HeightAcrossBaseline`) against the same minimum.
- **`MaxGlyphOverlapShare`** (`internal const double`, 0.5) - the largest share of a letter's or digit's width that the
  glyph box of the letter or digit before it along the same baseline may cover for it to be written. Negative character
  spacing can draw each glyph over most of the one before it while every glyph keeps its full size: 12-point Courier at
  `-6.5 Tc` covers 90 percent of each box. Ordinary typography stays well below half: `-0.3 Tc` at 10 points covers at
  most about 14 percent of the narrowest Helvetica letter, and the deepest letter kerning pairs ("AV", "To", "Tr") about
  a third of a narrow letter at most. Half lies between with room on both sides. Punctuation is not compared, because a
  kerned period after "P" covers about two thirds of its narrow box, and neither are accents a producer places over
  their letter.
- **`MaxRedrawOffset`** (`internal const double`, 0.05) - the largest distance, as a share of the larger point size
  of the two glyphs, between a glyph's origin and the origin of an earlier glyph with the same text, along the
  baseline and across it, for the glyph to be a redraw of the earlier one for a bold effect. A producer makes text
  look bold by drawing it again a fraction of a point to the side (0.3 points is 2.5 percent of 12-point text and
  under 4 percent of 8-point text), while a letter repeated under `-6.5 Tc` in 12-point Courier is drawn 0.7 points
  along, almost 6 percent, and still covers 90 percent of the glyph before it. The point size rather than the glyph's
  width is the measure, because a 0.3-point redraw of a narrow Helvetica "l" is 11 percent of its width, more than the
  Courier repetition's share of a Courier glyph (under 10 percent), so no share of the width separates the two.
- **`SameBaselineTolerance`** (`internal const double`, 0.25) - the largest distance between two glyphs' baselines, as
  a share of the smaller point size of the two, for them to lie on the same line when glyphs are compared for overlap.
  A quarter of the point size absorbs rounding and a slight rise or fall while staying far below the distance between
  two lines of text, which is at least the point size; measured against the smaller size, a large heading and small
  text set close under it never share a line. A glyph raised or lowered further, such as a superscript, forms a line
  of its own.
- **`SameDirectionTolerance`** (`internal const double`, 1 degree) - the largest angle between two glyphs' baselines
  (the bottom edges of their boxes in page space) for them to run in the same writing direction, so rotated, vertical,
  and mirrored text each form lines of their own.
- **`SizeTolerance`** (private `const double`, 1e-9) - the relative tolerance within which a height across the
  baseline counts as equal to `MinimumLegibleSize`, so rounding in the box corners never leaves out an upright glyph
  drawn at exactly the minimum, which PdfKit keeps.
- **`MinimumLegibleContrast`** (`internal const double`, 1.12) - the smallest WCAG 2.x contrast ratio between a
  glyph's color and the color behind it at which text is treated as readable; PdfKit marks text below it
  `LowContrast`, and text the very color of its background `SameColorAsBackground` instead. The ratio runs from 1
  (equal colors) to 21 (black on white). On white, 1.12 leaves out gray lighter than about 0.949 (about 95 percent
  lightness and above), which a reader sees at most as a faint tint, and keeps 0.94 gray (ratio about 1.14), the
  0.85 gray of a light watermark (about 1.42), and the 0.60 to 0.70 gray of ordinary de-emphasized text (about 2.1 to
  2.9). It is slightly stricter than PdfKit's default of 1.1 (which lets gray up to about 0.957 through), so text at
  95 percent lightness is caught, and far below the WCAG reading minimums of 3 and 4.5, which would leave out
  legitimate watermarks and light-gray captions.
- **`OmittedUndeterminedReasons`** (private `const PdfHiddenReasons`, `SoftMasked | BlendModeUnevaluated`) - the
  undetermined reasons whose
  text is left out as if hidden. PdfKit sorts its reasons into definite ones, which make a letter hidden
  (`PdfLetter.IsHidden`), and undetermined ones, for a letter it cannot judge from the content alone
  (`PdfLetter.IsVisibilityUndetermined`), which it keeps. A soft mask can hide its text entirely and is not
  evaluated, and a blend mode PdfKit cannot evaluate (an unknown mode name, or a mode other than Normal over a
  backdrop it cannot see) can turn text into the color of what lies behind it, so text under either is suspect and is
  left out. `BackdropUnknown` (near-white or near-black text over a
  backdrop PdfKit cannot see) is not listed: that is ordinary text on pictures and diagrams, so it is kept, and the flag
  is never counted. **`OmittedReasons`** is `PdfHiddenReasons.Definite` with these reasons added: the reasons whose
  text is left out and counted.
- **`GlyphOmissions`** (private `[Flags]` enum) - the glyph checks DocDown makes itself: `TextLongerThanGlyph`,
  `VisibilityUndetermined`, `ShearedBelowMinimumSize`, and `DrawnOverPreviousGlyph`.
- **`GlyphGeometry`** (private nested static class) - measures, from each glyph's box (`PdfLetter.Quad`, in page space,
  whose bottom edge runs along the baseline for the glyph's width and whose left edge runs along its vertical axis from
  the font's descent to its ascent), what PdfKit's hidden-text marking does not judge. `HeightAcrossBaseline` is the
  glyph's `PointSize` times the sine of the angle between the two edges: the vertical em size perpendicular to the
  baseline, equal to the point size for upright, rotated, or mirrored text, unchanged in effect by an italic slant
  (10-point text slanted 12 degrees measures 10 points), and 2.4 points for 12-point text under `1 0 0.9 0.2 … Tm`.
  `OverlappedLetters` takes a whole page, every letter of its body blocks, decorations, and structured figures
  (`PdfLayoutFigure.Letters`), whichever of them PdfKit put each glyph in, and returns, by reference, the letters whose
  box the previous compared glyph's box on the same baseline covers by more than `MaxGlyphOverlapShare` of their width.
  The comparison crosses block boundaries because a payload drawn one glyph per text object or per tagged element can be
  laid out as one block per glyph, and the first glyph of a block has no predecessor within it. `BaselineLines` groups
  the compared glyphs into lines: glyphs whose baselines point within `SameDirectionTolerance` of one another share a
  writing direction; within one, measured in the frame of the baseline of the direction's first glyph, glyphs sorted
  across the baseline stay on a line while their baseline lies within `SameBaselineTolerance` of the smaller point size
  of the two from the baseline of the line's first (lowest) glyph; and each line is ordered by where each glyph's origin
  lies along the baseline, ties in PdfKit's order, so the glyph before a glyph is its neighbor on the page wherever in
  the content either was drawn. Two columns or table cells that share a baseline follow one another on that line, but
  only consecutive glyphs whose boxes actually overlap can be marked, and the gap between columns or cells leaves their
  boxes apart, so neither is counted as drawn over the other. The other box's corners are expressed in the frame of the
  glyph's own box (the unit square), so the share is the overlap of the two extents along the baseline, counted only
  when the extents across it overlap too; it is therefore independent of rotation, shear, and mirroring. Only a glyph
  PdfKit does not mark hidden, whose text starts with a letter or digit, whose box has width and height, and that
  passes DocDown's own checks of the glyph alone (`PageTextReader.OwnOmissionOf` finds nothing) takes part
  (`IsCompared`), as the glyph checked and as the glyph before the next. The checks of the glyph alone do not depend on
  the overlap, so they are decided first and the overlap is compared over the glyphs that remain: a glyph DocDown never
  writes (sheared below the minimum size, with text longer than the glyph, or of undetermined visibility that is left
  out) can therefore neither be marked overlapped nor be the glyph a legitimate neighbor is judged drawn over, which
  would leave that neighbor out. The text is classified by its first Unicode
  scalar value (`Rune.IsLetterOrDigit` of the first rune of `string.EnumerateRunes`), so a letter outside the Basic
  Multilingual Plane, such as a Mathematical Bold Capital, which UTF-16 writes as a surrogate pair, is compared like any
  other. The walk keeps the last compared glyph that is not itself a redraw (the original); a glyph that `IsRedraw`
  finds to be a redraw of it, the same text, other than whitespace, with its origin within `MaxRedrawOffset` of the
  original's along the baseline and across it, is returned only when the original is, so a redraw of a kept glyph is
  kept and a redraw inside an ink blob is left out with it. Every other glyph is compared with the glyph just before it
  and becomes the new original. Text equality alone does not make a redraw: "AAAA" at `-6.5 Tc` repeats the text of each
  glyph before it 0.7 points along, so each "A" after the first is compared by the overlap rule and left out. Measuring
  from the original rather than the glyph just before it bounds a chain of same-text glyphs each drawn a little further
  along to the glyphs that stay within the distance of where it began, which a reader sees as one glyph. A run of
  identical glyphs pulled within the redraw distance of each other (12-point Courier at `-6.9 Tc` to `-7.2 Tc`, 0.3 to 0
  points apart) is therefore one original with its redraws, the rest of the run past the distance a new original drawn
  over its neighbor and left out with its own redraws, and since the reader writes a redraw once, such a run cannot
  carry more than one character; a letter that differs from the one before it is never a redraw and falls under the
  overlap rule, so the distinct letters of a doubled payload (`PWNED` with each letter drawn twice) are left out. A box
  without width or height cannot be measured, so its glyph is judged by PdfKit's checks alone.
- **`UnmappedCharacter`** (private `const`, U+FFFD) - the text of a glyph without Unicode text, stated once so the
  layout options and a word rebuilt glyph by glyph write the same character.
- **`PageTextReader`** (private nested class) - reads one page's visible text, decides once per page whether it keeps
  an OCR layer (the coverage and visible-letter conditions above, plus most of its letters being its OCR layer:
  PdfKit's `ContentKind == OcrLayer`, or at least half of its letters under its page image, `IsMostlyCovered`),
  tallies the hidden characters it leaves out, in total, by single `PdfHiddenReasons` flag, as glyphs whose text is
  longer than the glyph, and as glyphs drawn on top of each other, and counts the OCR characters it keeps, drawn
  invisibly or under the page image.
- **`PageCover`** (private nested record) - what `MeasureCover` found on a page: the largest share of the page the
  visible part of one image covers, and the cover images, those covering at least `OcrPageMinImageCoverage`.
  `PageCover.None` stands for a page that was not measured, which keeps no hidden text.
- **`CoverImage`** (private nested record) - one cover image: its bounds clipped to the displayed page, in display
  space, and the path of the operation that drew it (`PdfContentLocation.GetPath`). `Contains` decides whether its
  bounds contain a letter's `DisplayBounds` within `CoverContainmentTolerance`.
- **`TextJoiner`** (private nested static class) - joins pieces of text by the core of PdfKit's line-joining rule
  (for the blocks DocDown rebuilds and for column continuations), and collapses whitespace.
- **`DocumentTally`** (private nested class) - heading, paragraph, list-item, flattened-cell, and decoration counts,
  the keys of the tables written (`TableKey`), the truncated pages, and the per-document counts of hidden characters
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
  A page PdfKit classifies as an OCR layer, or one with a letter PdfKit marks `Occluded` (`HasCoveredLetter`), is
  first measured with `MeasureCover` on its `PdfPage` from `pages`; no other page is measured, so the extra image
  listing costs nothing on an ordinary page. Every page's
  `PageTextReader` is made in a first pass, before any page is written, so each page's overlap set is computed once
  and serves both the page's text and the lazily measured body style.
- **`MeasureCover`** (private) - lists the page's drawn images with PdfKit.Core's image listing (PdfKit.Layout
  sets a page-sized image apart as a page background, not a figure) and returns the largest share of the page area
  that the visible part of one image covers, with every image whose share is at least `OcrPageMinImageCoverage` as a
  `CoverImage` (an image without a drawing location is never a cover). An image PdfKit marks hidden for any reason
  (`IsHidden`: clipped out
  entirely, outside the crop box, transparent, in a layer that is off, wholly covered by later paint) is skipped. For
  each other image two areas are computed: its display bounds clipped to the displayed page, and its whole bounds' area
  weighted by `PdfPageImage.VisibleFraction`, the share of its bounds inside both the clip and the crop box that no
  later opaque rectangle or image covers. The smaller of the two is the covered area: the visible fraction already
  excludes the part beyond the crop box, and the clipped bounds alone ignore the clip. PdfKit marks an image hidden
  only when nothing of it is inside the clip or one later cover contains all of it, so without the weighting a
  page-sized image clipped to a one-point square, or half painted over by a later white fill, would count as covering
  the whole page.
- **`PageTextReader.CoveredLetters`** (private) - the letters of the page under one of its cover images, compared by
  reference and found once, in the reader's constructor. PdfKit marks a glyph `Occluded` when a later opaque rectangle
  or image contains its box, but does not report which, so the image that covers a letter is inferred from the
  two facts that make an image cover it: the cover image's clipped bounds contain the letter's `DisplayBounds` within
  `CoverContainmentTolerance`, and its drawing operation comes after the letter's (`IsDrawnAfter`, which compares the
  two `PdfContentLocation.GetPath` paths index by index; equal paths and one path a prefix of the other are not
  ordered, so they never count as drawn after). A letter qualifies only when its reasons within `OmittedReasons` are
  exactly `CoveredReason` or `CoveredReason | OcrLayerReason`. A letter covered by an opaque rectangle, by an image
  under 80 percent of the page, or by anything drawn over a page image painted before the text therefore never
  qualifies.
- **`AppendPage`** (private) - walks `PdfLayoutPage.Items` in reading order. Every item a region holds, and every
  caption block of a table, is consumed first, and each region is written where its first item, or its caption
  when the caption comes first, is read (`AppendRegions`). A figure links the extracted images whose `DrawKey`
  matches its image (`AppendFigureImages`); a block is written by `AppendBlock`. Images no figure placed (a scanned
  page's background, an image inside a table) are linked at the end of the page. Decorations are never written;
  only their number is added to the tally.
- **`AppendRegions`** (private) - writes a table through `PdfRegionWriter.WriteTable` and a list through
  `PdfRegionWriter.WriteList`, passing `PageTextReader.VisibleText` as the text function, and adds their counts: a
  table by its `TableKey`, so a table spanning pages counts once and separate tables each count; list items are
  summed as written, with no key.
- **`static string TableKey(PdfLayoutSource source, string? structurePath, int pageIndex, int firstItemIndex)`**
  (internal) - the identity a written table is counted by. A tagged table is keyed by its `StructurePath`, which its
  parts share on every page. A geometric table has no structure element, so it is keyed in its own namespace by
  the synthetic path PdfKit gives each geometric region (shared only by the parts PdfKit joined across pages) or,
  when that path is empty, by its own region: the page and the reading index of its first item. Pure.
- **`AppendBlock`** (private) - reads the block's visible text and appends every later part PdfKit links to it
  (`NextPart`) that is on the same page and read after it, joined by `TextJoiner.JoinParts`, consuming each part. A
  part on another page is not joined, so text stays under its own page marker. The result is a heading when
  `HeadingLevelOf` says so, and a paragraph otherwise.
- **`HeadingLevelOf`** (private) - a block's `HeadingLevel`, clamped to levels one to six. PdfKit sets it from a
  numbered heading tag on a page laid out from its tags (`HeadingSource = Structure`), and from the font statistics
  on a page laid out from geometry (`HeadingSource = FontStatistics`); the structure always wins, so a block of a
  tagged page never carries an inferred level. Otherwise a tagged block is a heading when its tag is `H` (level two)
  or `Title` (level one). PdfKit's inference is conservative: a body block of at most two lines and twenty words,
  not ending in sentence punctuation, not a list label, table cell, caption, or decoration, outside the top and
  bottom bands of the page, and either at least 1.15 times the body size or a bold body-sized line that introduces
  regular text; the levels are ranked by size and weight across the analyzed pages. A bold run-in label at the start
  of a paragraph is part of that paragraph. PdfKit takes the body size from the letters it does not mark hidden, so
  white filler leaves it alone, but it counts the letters whose visibility it leaves undetermined: forty lines of
  4-point filler under a soft mask that hides them, which DocDown leaves out itself, make 12-point body text three
  times the body size. An inferred level (`FontStatistics`) is therefore kept only when `IsVisiblyHeading` confirms
  it, and a declared level always is. With that check, body text is never promoted, whatever hidden text the page
  carries.
- **`IsVisiblyHeading`** (private) - confirms an inferred heading from the visible letters alone.
  `VisibleStyle.OfPages` measures the body style once over every block of the analyzed pages (the scope PdfKit's body
  size has), each page with the overlap set its reader already computed (`Overlapped`), and `VisibleStyle.OfBlock`
  the block's own style with the page reader's `Overlapped`. `Extract` makes every page's reader before it writes the
  first page, so the overlap sets are computed once per page and reused rather than compared again. The body style is
  measured lazily, when the first inferred heading is checked, so a document
  whose layout carries no inferred heading (a tagged one, or one with no text set apart) never walks its letters for
  it. Both styles are: the most common point size, rounded to 0.1 point and weighted by letter count (the smaller
  size on a tie), and the share of letters in bold words. A letter counts only when `PageTextReader.IsVisibleLetter`
  holds for it (text other than whitespace, not marked hidden by PdfKit, and passing DocDown's own glyph checks,
  `OmissionOf`), so a kept OCR
  layer, which is invisible, does not count either. The block passes PdfKit's own two style rules measured that way:
  its size is at least `InferredHeadingMinSizeRatio` (1.15) times the body size; or it is at least
  `InferredBoldHeadingMinSizeRatio` (0.95) times that size with at least `InferredBoldHeadingMinBoldShare` (0.9) of
  its letters bold, over body text under `BoldBodyMinBoldShare` (half) of whose body-sized letters are bold. With no
  visible letter on the analyzed pages it fails. PdfKit's remaining conditions (a short line, no closing
  punctuation, a following regular block) are not repeated, so the check can only take an inferred heading away.
- **`PageTextReader.VisibleText`** - the visible, cleaned text of a sequence of blocks, joined with spaces and
  collapsed. Each block is read one of three ways (`BlockText`). A block with nothing hidden, or whose hidden text is
  all a kept OCR layer, and with no glyph that fails one of DocDown's glyph checks (`OmissionOf`) is read by PdfKit with
  `BlockTextOptions`. A block whose hidden letters are all left out, with no such glyph and no kept OCR word, is read by
  PdfKit with `VisibleBlockTextOptions`, which drops the hidden letters before joining and cleaning; its hidden letters
  are counted. Only two kinds of block are rebuilt here, because PdfKit has no equivalent for them: a block holding a
  glyph that fails a DocDown glyph check, and a block of a scanned page that mixes kept OCR words with hidden words that
  are left out. Such a block is rebuilt line by line from its visible words, each separated as the line's own text
  separates it (one space, or none for touching words), the lines joined by `TextJoiner.JoinLines`, and the result
  normalized with `PdfTextNormalizer.Normalize(text, true, NFC)`. Under PdfKit's marking a word is wholly hidden or
  wholly visible, so a rebuilt line leaves a hidden word out whole, unless the page keeps its OCR layer and the word is
  kept (`IsKept`): its only reason to be left out is `OcrLayerReason`, or, on a page with letters under its image, each
  of its letters has no reason to be left out, `OcrLayerReason` alone, or is one of `CoveredLetters` (`IsKeptLetter`).
  The union of reasons is compared first, so a page with no letter under its image is decided exactly by the reasons
  alone. Reasons are compared within `OmittedReasons`, so a `BackdropUnknown` flag raised by a visible stamp over a scan
  does not take an OCR word off the page. A block with nothing hidden but kept OCR letters is decided the same way.
  Within a word that is kept, a glyph that fails a glyph check is left out on its own and the word is rebuilt from the
  text of the glyphs it keeps (a glyph without Unicode text as `UnmappedCharacter`), because a crafted period sits
  inside the visible word it ends; a kept glyph that is a redraw (`GlyphGeometry.IsRedraw`) of the glyph written just
  before it is not written again, so a word drawn twice for a bold effect is written once, as PdfKit writes its own word
  text. That redraw decision (`ComposeWordText`) is applied to every kept word, also one with no glyph left out, so a
  word whose every glyph is a redraw of the one before it (a whole-word run such as `AAAAAAAA`) is written as one letter
  whatever text PdfKit gives it; PdfKit's own word text is kept only for a word with neither a glyph left out nor a
  redraw. The same reader supplies the text of table cells, table captions, list items, and figure captions, so hidden
  text is left out of each of them exactly as from a paragraph. Each hidden letter left out (explicit spaces excluded)
  is counted once in the total and once per reason within `OmittedReasons`; each kept hidden letter (drawn invisibly or
  under the page image) is counted as OCR text kept. A page's visible letters, which decide whether it keeps an OCR
  layer, are counted with `IsVisibleLetter` and the page's overlapped letters, so every glyph the reader leaves out
  itself is excluded. The reader computes the page's `GlyphGeometry.OverlappedLetters` once, in its constructor, and
  exposes it as `Overlapped`, the one overlap set that the text it writes, the OCR-page qualification, and an inferred
  heading's visible style all read.
- **`PageTextReader.IsVisibleLetter`** (internal, the single check of visible text) - a letter is visible text when it
  has text other than whitespace, PdfKit does not mark it hidden, and `OmissionOf` finds no glyph check it fails. The
  reader writes exactly the letters that are not hidden (or are a kept OCR layer) and pass `OmissionOf`;
  `HasNoMeaningfulVisibleText` counts the letters this check accepts when it decides whether a page is a scan; and
  `VisibleStyle` measures a heading from them (`OfBlock` with the reader's `Overlapped`, `OfPages` for the body style
  with each page reader's `Overlapped`). One predicate for all three means a glyph sheared flat, drawn over
  the glyph before it, of undetermined visibility, or carrying text longer than the glyph, which DocDown never
  writes, can neither make a heading look large nor make a scanned page look like a page of visible text and take its
  OCR layer away.
- **`ComposeWordText`** (internal, pure, so the redraw rule can be tested without PdfKit's own collapsing) - given
  a word's text as PdfKit gives it, the glyphs the reader keeps, and whether any other glyph of the word was left out,
  joins the kept glyphs' own text (a glyph without Unicode text as `UnmappedCharacter`) and skips each glyph that
  `GlyphGeometry.IsRedraw` finds to be a redraw of the glyph written before it. It returns PdfKit's text only when no
  glyph was left out and no redraw was skipped, so a word is never written with a redraw repeated.
- **`PageTextReader.OmissionOf`** (internal, so that `VisibleStyle` counts only the letters the reader writes) - the
  glyph checks PdfKit's hidden-text marking does not settle, given the letter and its page's
  `GlyphGeometry.OverlappedLetters` (computed once per page by `PageTextReader` and shared with `VisibleStyle`): the
  checks of the letter alone (`OwnOmissionOf`, internal so that `GlyphGeometry.IsCompared` excludes the same letters
  from the overlap comparison) and `DrawnOverPreviousGlyph`.
  `VisibilityUndetermined`: PdfKit leaves the letter's visibility undetermined (`IsVisibilityUndetermined`) and one of
  its reasons is in `OmittedUndeterminedReasons`; the letter is counted under that reason ("possibly hidden by a soft
  mask", "possibly hidden by a blend mode"). `TextLongerThanGlyph`: the letter's `Text` holds more than
  `MaxGlyphTextLength` Unicode scalar values; it is counted under its own reason, "glyph text longer than the glyph".
  `ShearedBelowMinimumSize`: the letter's `GlyphGeometry.HeightAcrossBaseline` is below `MinimumLegibleSize` (within
  `SizeTolerance`); it is counted under `BelowMinimumSize`, "too small to read", as PdfKit counts a glyph too small.
  `DrawnOverPreviousGlyph`: the letter is in the page's overlapped letters; it is counted under its own reason,
  "glyphs drawn on top of each other". Text squeezed along its baseline needs no check here: PdfKit's minimum visible
  size measures the horizontal em size, horizontal scaling included, and a regression test proves twelve-point text at
  10 and 20 percent horizontal scaling is marked `BelowMinimumSize` by PdfKit and left out as too small to read.
- **`TextJoiner.JoinParts`** - a soft hyphen at the end of the earlier piece is removed and the pieces touch; a
  hyphen after a letter is removed before a lowercase letter and kept, touching, before any other letter; anything
  else is joined with one space. This is the core of PdfKit's rule, not all of it: PdfKit also weighs the document's
  own words and a list of compound prefixes before it removes a line-end hyphen, and joins a hyphen or dash between
  digits without a space, so a rebuilt block or a joined column continuation can differ from PdfKit's joining at
  such a line end.
- **`DocumentTally.BuildPageFeatures`** (private) - the content-inventory counts, which follow the Word backend's
  convention for a skipped table of contents: a lower-case plural label, a singular label, and a `Detail` qualifier.
  `hidden characters omitted` is always stated, zero included (`LookedFor`), because "none was left out" is itself the
  reassurance a reader needs; its detail lists PdfKit's reasons in plain words (`drawn invisibly`,
  `clipped out of view`, `outside the visible page area`, `in a layer that is turned off`, `fully transparent`,
  `of zero size`, `too small to read`, `same color as the background`, `covered by something drawn over it`,
  `possibly hidden by a soft mask`, `possibly hidden by a blend mode`, `too faint against the background`,
  `glyph draws nothing`, and, for a reason a later PdfKit adds, `hidden for another reason`), then the glyphs whose text
  is longer than the glyph, then the glyphs drawn on top of each other, and the pages
  (`same color as the background: 42; page 1`, `glyph text longer than the glyph: 2; page 1`,
  `glyphs drawn on top of each other: 30; page 1`). `page decoration blocks omitted`, `pages without a text layer`,
  `pages with OCR-layer text` (with the number of invisible characters kept, text under the page image included,
  which a reader cannot see either), and `private-use characters` are stated
  only when not zero. None quotes the page's text.
- **`ReportUnmappedGlyphsNote`**, **`ReportTruncatedPagesNote`**, **`ReportFlattenedTableCellsNote`** (private) -
  one note each for the document: the glyphs without a Unicode mapping, from `PdfLayoutPage.Statistics`; the pages a
  text limit cut short; and the number of table cells and nested regions flattened, in the Word backend's exact
  sentence. Every page list is worded by `PdfIssueNotes.DescribePages`, naming at most twenty pages and counting the
  rest. Nothing is recorded for a zero count.

**Hidden-text detection limits.** Hidden-text detection is a best-effort defense, not a guarantee, and the system
design records these limits as residual risk. Whether a glyph is hidden is decided from the content alone, nothing is
rasterized, and most of the decision is PdfKit's (`PdfLetter.HiddenReasons`), so its limits are inherited here. PdfKit
now compares colors in sRGB from every convertible color space (Lab, Separation, and DeviceN included), composites the
text color over the background under the blend mode in effect (all sixteen standard modes), takes as the
background the solid fill under most (more than half) of the glyph and ignores a stroke unless it covers more than half
of the glyph (so white text inside a white-bordered box or a ruled table cell, or crossed by a hairline, is judged
against the fill behind it), flags low contrast and glyphs that draw nothing, and subtracts later opaque covers from an
image's visible fraction. Text that a reader cannot see in the following cases is still written, and is not counted:

- Text over a backdrop PdfKit cannot see: an image, a shading, or a pattern; a curved or rotated shape; translucent
  paint over more than a tenth of the glyph; a stroke over more than half of it; no single solid fill under more than
  half of it; or a page with more paints than are tracked. Neither its color nor its contrast is judged. PdfKit flags
  near-white and near-black text there as undetermined (`BackdropUnknown`), but it is kept (see
  `OmittedUndeterminedReasons`), because that is ordinary text on pictures and diagrams. A pattern color is never
  judged either.
- Text whose contrast with its background is at or above `MinimumLegibleContrast` but that is still hard to read,
  for example small, light text.
- Glyphs that draw nothing in a font PdfKit does not examine (the standard 14 fonts, Type 1 programs, and fonts with
  no embedded program), and glyphs that draw something other than their mapped text, such as a ToUnicode map that
  gives a glyph different text within `MaxGlyphTextLength`. Neither can be detected without rendering the glyph.
- Text covered by later paint other than an opaque axis-aligned rectangle or image (a curved, stroked, rotated, or
  translucent shape), by a cover after the first 4,096 paints of the page, or text inside the bounding box of a
  non-rectangular clip but outside the clip itself. The same bounds apply to the part of a scanned page's image that
  later paint covers.
- Text inside a transparency group (a form XObject) that is drawn with a blend mode other than Normal. PdfKit does not
  evaluate such a group, so black text in a group drawn with `/BM /Screen` on a white page, which shows white, is
  written and not counted. Text drawn under a blend mode itself is judged, and a mode PdfKit cannot evaluate leaves
  it undetermined (`BlendModeUnevaluated`), which is left out, legitimate text over a picture, a shading, or a curved
  shape included.
- Glyphs that overlap the glyph before them by up to `MaxGlyphOverlapShare` of their width (such as 12-point Courier
  at `-3 Tc`, 42 percent), which can still be hard to read, and overlapping glyphs `GlyphGeometry.OverlappedLetters`
  does not compare: punctuation and accents, and glyphs whose baselines differ by more than `SameBaselineTolerance`
  of the smaller point size (such as a glyph raised by a text rise over the glyph before it) or point more than
  `SameDirectionTolerance` apart.
- Glyphs whose box has no width or no height, such as those of a font that gives every glyph a width of 0 and places
  them one on top of another, or shears them flat. Their shear and overlap cannot be measured from the box, so only
  PdfKit's em-size check applies to them.

A tagged figure's `/Alt` and the document's `/Title` are not page text and are written unfiltered, as accepted risks
(see *Key Methods* above and the system design). Closing the inherited gaps is tracked with the PDF library.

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
