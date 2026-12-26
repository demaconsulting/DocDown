# DemaConsulting.DocDown.Pdf System Design

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

`DemaConsulting.DocDown.Pdf` is the managed PDF extraction backend for DocDown. It reads document metadata, page
text, embedded images, and reviewer annotations from a PDF and writes the extracted facts through
`IExtractionSink`. Its reporting model is intentionally narrow: DocDown reports what it extracted
and where. Ordinary document absences, deliberate omissions, and facts about how a page was read
become content-inventory counts, and attempted steps that could not complete become short factual
notes.

## Architecture

The system is flat: it has no subsystems. Seven units divide the work.

- **PdfDocumentExtractor** is the backend the engine selects and invokes. It reports parser and
  page-rendering environment facts, buffers the source, opens the document, selects pages, reports
  document metadata, registers the predefined CJK CMaps, runs the layout analysis before image
  extraction so figure captions can describe images, delegates image and text extraction, writes the
  markdown content, reports the content inventory (including tables, list items, and what the pages
  left out on purpose), reports the reviewer comments the selected pages carry, reports PdfKit's issues
  through PdfIssueNotes, notes a document PdfKit had to repair (describing its damage by PdfKit's
  codes), and returns `ExtractionOutcome.Produced` on normal completion. Parser faults
  propagate to Core, which converts them to `ExtractionOutcome.Unreadable`; an unreadable document
  information dictionary costs only the metadata and is noted.
- **PdfTextExtractor** turns PdfKit's layout analysis into markdown in reading order: the headings a
  tagged document declares (or, on an untagged page, the headings PdfKit infers from its font
  statistics), paragraphs joined across a column break (never across a page break),
  tables and lists through PdfRegionWriter, and image links placed at the figure that drew them. It
  leaves hidden text (except the OCR layer of a page shaped like a scan whose page image looks like a genuine scan)
  and page decorations out,
  expands ligatures, removes line-end hyphenation, normalizes to NFC, emits page markers, and counts
  what it wrote and what it left out on purpose: hidden characters by reason, page decorations, pages
  without a text layer, pages with OCR-layer text, and private-use characters. It notes unmapped
  glyphs, flattened table cells, and pages a layout limit cut short. It also collects each figure's
  caption and alternate description for the image extractor.
- **PdfRegionWriter** writes a table region as a GitHub-flavored markdown table (header row first,
  merged cells and nested regions flattened and counted, pipes escaped, caption before the table) and
  a list region as a markdown list (numbered, labeled, or unordered, meaningful labels kept without a
  second marker, nested lists indented).
- **PdfIssueNotes** turns the warning-or-worse problems PdfKit recorded into one note per code for the
  whole document, each stated with a count, a plain-language phrase, and at most twenty page numbers,
  skipping what another note already states. It also words the bounded page lists every PDF note and
  count shares, and describes a damaged document's issues by code for the repair note.
- **PdfImageExtractor** lists the images each selected page draws, writes an image a PNG can carry
  losslessly as PdfKit's PNG export of its stored data (labeled rewrapped to PNG), decodes every other
  one through CanvasNet.Pdf's single-image decoder (a JPEG whose stored file faithfully represents the drawn image
  is passed through; every other image it can decode, including a JPEG the page modifies when drawing
  it and a CMYK or YCCK JPEG, becomes a PNG), counts every image found before any decision is taken,
  emits plain notes for undecodable images and size-limit skips, and describes an image a figure
  draws by the figure's alternate description or caption through Core's `ImageTextSelector`, keyed by
  the drawing operation that painted it.
- **PdfAnnotationExtractor** reads the reviewer commentary a PDF carries as annotations, applies a
  documented list of annotation types that count as commentary, skips annotations carrying no text,
  resolves each remark's author from the annotation dictionary, and returns the author, body, and
  1-based page of every remark in document order.
- **PdfDocDownBuilderExtensions** is the registration seam. The single `AddPdf` call adds this
  backend to a `DocDownBuilder`.

### Reporting model

This package uses only two reporting mechanisms beyond the extracted artifacts themselves:

- **Content inventory** for counts the extractor knows exactly from the structures it walked,
  including zero when it genuinely looked for something and found none. What DocDown leaves out on
  purpose (hidden characters, page decorations) and how a page was read (pages without a text layer,
  pages with OCR-layer text, private-use characters) are counts too, labeled as the Word backend labels
  its skipped table of contents, because none of them is a step DocDown could not complete.
- **Extraction notes** for facts about an attempted extraction step that could not complete: PdfKit's
  warning-or-worse issues, glyphs without a Unicode mapping, truncated pages, flattened table cells,
  a repair, and image and annotation failures. Each condition is one note for the document, naming
  at most twenty pages, so a long document cannot flood the record.

The package uses no third reporting channel beyond inventory and notes. A note states a fact about
the extraction step; it does not judge the document.

## External Interfaces

- **`IDocumentExtractor`** - inbound from the engine as a .NET interface. The probe stays cheap,
  side-effect free, and non-throwing.
- **`ISelfValidating`** - inbound from the engine as a .NET interface. Case enumeration is cheap,
  and work happens only when a case runs.
- **`IExtractionSink`** - outbound to Core as a .NET interface. It is the only output channel for
  content, images, metadata, and notes.
- **`DocDownBuilder`** - inbound from a host as a .NET extension surface. `AddPdf` is the only
  registration entry point.
- **Source document** - inbound as a PDF byte stream. A stream source is not guaranteed seekable.

Additional interface constraints:

- `ProbeAvailability` is unconditional because this backend is managed-only and environment
  independent.
- `IExtractionSink` owns naming, deduplication, and file layout. This package never constructs
  output paths.
- A stream-backed `DocumentSource` is buffered before parsing because the parser must seek within
  the PDF.

## Dependencies

- **DemaConsulting.DocDown.Core** - the extraction contract, sink interfaces, options, metadata model, note model,
  and output layout. See the *DemaConsulting.DocDown.Core System Design*.
- **PdfKit.Core** (OTS) - managed PDF parsing (with repair), page access, the document-information
  dictionary, annotations, the list of images each page draws with their bounds, visibility, masks, and samples, the
  content interpreter that reports the graphics state and clip each image is painted under, the
  lossless export of a PNG-compatible image's stored data into a PNG file, the stable issue codes, and
  the text normalizer. See *PdfKit.Core* in the OTS integration design.
- **PdfKit.Layout** (OTS) - word, block, and reading-order analysis, the heading levels of tagged
  structure and those inferred from the font statistics of an untagged page, hidden-text marks, page content kinds,
  tagged and detected tables and lists and the regions
  nested in them, figures with their captions and alternate descriptions, page decorations, paragraph
  continuations, cleaned block text, page statistics, and analysis issues. See
  *PdfKit.Layout* in the OTS integration design.
- **PdfKit.CJK** (OTS) - the predefined CJK CMaps, registered explicitly so the text of a CID font that
  has no ToUnicode map can be read. See *PdfKit.CJK* in the OTS integration design.
- **CanvasNet.Pdf** (OTS) - `PdfImageDecoder`, which decodes one embedded image to a PNG or passes a
  faithful JPEG through, both for the image extractor and for the text extractor, which decodes a candidate
  scanned-page image to judge whether it shows a page's content. See *CanvasNet.Pdf* in the OTS integration design.
- **CanvasNet** (OTS) - the pixel and codec foundation of the image decoder, and the PNG and JPEG codecs and pixel
  luma the text extractor decodes and measures a candidate scanned-page image with. See *CanvasNet*.
- **System.Numerics.Tensors** (OTS, transitive) - shipped through CanvasNet. See
  *System.Numerics.Tensors*.
- **FileScope** (OTS, transitive) - shipped through CanvasNet, whose opening of linked files is built on it. This
  package hands CanvasNet only in-memory bytes, so it never causes a file access through it. See *FileScope*.
- **Fonts** (OTS, transitive) - the Liberation, Noto, and Montserrat font packages (`DemaConsulting.Fonts` and its six
  data packages) CanvasNet draws all of its text with, shipped through CanvasNet. This package draws no text itself and
  never selects a font. See *Fonts*.

Every one of these is fully managed and carries no native asset. The package does not rasterize
pages: page rasterization lives in the separate `DemaConsulting.DocDown.Pdf.Rendering` package.

## Risk Control Measures

- **Parser containment.** PdfKit and CanvasNet types appear only in the units that read PDF
  structures or decode images and do not reach the public API surface; a reflection test fails the
  build if one does.
- **Provenance segregation.** `PdfImageExtractor` chooses the bytes, media type, and transform hint
  together so the manifest cannot describe an image differently from how it was produced.
- **Failure containment.** Encrypted PDFs that require a password or use a security handler PdfKit does not support,
  PDFs that need another unsupported feature, and malformed PDFs propagate as parser faults for Core to convert into
  unreadable outcomes with the standard output layout still written; an encrypted PDF that opens with the empty user
  password is extracted like any other. PdfKit's encryption exceptions are wrapped so the explanation names encryption;
  any other feature PdfKit does not support is wrapped so the explanation names that feature instead, never encryption;
  and a damaged file from which PdfKit reports that no page could be recovered, whether or not it had to repair the
  file, is rejected the same way rather than reported as an empty document. A repaired file that yields pages is
  extracted as far as it was recovered, and a plain note states the repair, the pages recovered, and the kinds of
  damage PdfKit recorded, by code, so
  the partial output never passes as the whole document; a repaired file that declares no pages is extracted with zero
  counts, and its note states the repair and that it declares no pages. Two defects are contained rather than
  propagated: annotation reading is guarded per page, so a damaged comment cannot cost a reader a document whose text
  and images were perfectly readable, and an unreadable document information dictionary costs only the metadata, with a
  note.
- **Color-space cycle containment.** A crafted color space can refer back to itself (an ICC-based space whose alternate
  is itself, an indexed space whose base is itself) or nest without end, and a walk that follows it without a bound
  exhausts the stack and ends the host process beyond any handler, as a real document once did in the rasterizer. Before
  an image is handed to PdfKit's exporter or CanvasNet.Pdf's decoder — by `PdfImageExtractor` and by
  `PdfTextExtractor`'s scan check — DocDown walks its color spaces itself with the shared linked source
  `PdfColorSpaceGuard`, with an on-path set, a limit of eight steps, and a limit of 1,000,000 nodes visited, past which
  it fails closed. A refused image is not decoded and not written; the undecodable note gives the fixed reason
  `a color space that refers to itself`, `color spaces nested more than 8 levels deep`, or
  `more color-space resources than DocDown checks safely`, and the extraction completes normally. This is defense in
  depth: CanvasNet bounds its own walk too.
- **Truncation disclosure.** PdfKit's layout analysis bounds the letters it reads per page; a page
  it cut short keeps the text found before the limit and is named in a plain note.
- **Hidden-text containment.** Text a reader cannot see (white on white, also inside a stroked box or a ruled table cell
  or crossed by a line, made the color of the page by a blend mode, and in Lab, spot, and other convertible color
  spaces, too faint against its background, clipped away, in a layer that is off, drawn invisibly, drawn with a glyph
  that paints nothing, and the like) is a known way to plant content a human never sees. It is left out word by word
  wherever it occurs — paragraphs, table cells, table captions, list items, and figure captions — counted by reason in
  the content inventory, and quoted nowhere: not in `content.md`, not in an image's link text, file name, or manifest
  description, not in a note (PdfKit's messages are never quoted, in issue notes, the repair note, or the page-loss
  explanation, because they can echo document text), and not in the summary or manifest. PdfKit reports text it cannot
  judge from the content alone as of undetermined visibility rather than hidden, and DocDown decides about it itself:
  text drawn under a soft mask, which can hide it entirely, or under a blend mode PdfKit cannot evaluate, which can turn
  it into the color of what lies behind it, is suspect, so it is left out letter by letter and counted as possibly
  hidden by a soft mask or by a blend mode; near-white or near-black text over a backdrop PdfKit cannot see (a picture,
  a shading, a curved shape) is ordinary text on pictures and diagrams, so it is kept and nothing is counted for it.
- **Drawn glyphs only, never replacement text.** A PDF can attach replacement text to the glyphs of a marked-content
  span (`/ActualText`); the replacement is never drawn, and one visible glyph can carry a replacement of any length.
  PdfKit's replacement is therefore turned off for the layout analysis (`ApplyActualText = false`), so the text of
  every paragraph, heading, table cell, table caption, list item, and figure caption, and so of every image link text,
  file name, and manifest description taken from a caption, is the text of the glyphs the page draws. A glyph whose
  own text a replacement would have repaired is written as it decodes, and one with no Unicode text is stated in the
  unmapped-glyph note.
- **Glyph text no longer than a ligature.** A font's ToUnicode map gives each drawn glyph its text, and a crafted map
  can make one visible period read as a whole sentence, the same bypass as a replacement text, through the font. A
  glyph whose text holds more than four Unicode scalar values (`MaxGlyphTextLength`; the longest real ligature, `ffi`,
  is three) is therefore left out of every text built from the page, letter by letter so the rest of its word is
  kept, and counted among the hidden characters as glyph text longer than the glyph.
- **Readable size only.** Text drawn smaller than 3 points (`MinimumLegibleSize`) is left out and counted as too
  small to read. PdfKit's minimum visible size compares the smaller of the glyph's vertical and horizontal em sizes
  with it, horizontal scaling (`Tz`) and the text matrix included, so text squeezed along its baseline, which keeps
  its full height, is caught too, from a squeeze to a hairline to twelve-point text at 10 or 20 percent horizontal
  scaling. PdfKit measures the lengths of the em vectors, so a text matrix that shears the glyph toward its baseline
  (`1 0 0.9 0.2 … Tm`, 2.4 points high, or `1 1 1 1.02 … Tm`, a diagonal hairline) keeps both lengths while it draws
  the glyph flat; DocDown therefore also measures each glyph's height perpendicular to its baseline from its glyph box
  (the point size times the sine of the angle between the box's baseline and vertical edges) and leaves a glyph below
  the minimum out under the same reason. An oblique or italic slant changes that height very little (10-point text
  slanted 12 degrees keeps its 10 points). Footnotes and fine print are well above the limit.
- **Glyphs drawn on top of each other.** Negative character spacing (`Tc`) can draw each glyph of a line over most of
  the one before it, so the line renders as an ink blob while every glyph keeps its full size and color (12-point
  Courier at `-6.5 Tc` covers 90 percent of each glyph). A letter or digit whose glyph box the box of the letter or
  digit before it on the same baseline covers by more than half of its width (`MaxGlyphOverlapShare`) is left out and
  counted as one of the glyphs drawn on top of each other. Glyphs are compared along each baseline of the page,
  whichever block PdfKit put them in, so a payload drawn one glyph per text object or tagged element is caught too;
  glyphs of two columns or table cells on one baseline are never counted, because their boxes do not overlap. Ordinary
  typography stays well below half (tight tracking at `-0.3 Tc` about 14 percent of a narrow letter, the deepest letter
  kerning pairs about a third), punctuation and accents, which legitimately overlap more and carry no words, are not
  compared, and a glyph that repeats the text of an earlier glyph with its origin within 5 percent of the point size of
  that glyph's, along the baseline and across it (`MaxRedrawOffset`), is a redraw for a bold effect, which is written
  once and left out only with that glyph. A glyph DocDown already leaves out for its own sake (sheared below the
  minimum size, text longer than the glyph, or of undetermined visibility that is left out) is not compared either, so
  such a payload glyph drawn over a legitimate letter cannot take that letter out. The text alone does not make a
  redraw: a letter repeated under `-6.5 Tc`
  (`AAAA`) is drawn too far along and is left out by the overlap rule, and a run repeated closer than the redraw
  distance (`-6.9 Tc` to `-7.2 Tc`) is a glyph with its redraws, written once, so it carries no more than one character.
- **Readable contrast only.** Text whose WCAG contrast ratio with its background is below 1.12
  (`MinimumLegibleContrast`) is left out and counted as too faint against the background. On white that is gray
  lighter than about 0.949, which a reader sees at most as a faint tint; 0.94 gray, light watermarks, and 0.60 to 0.70
  gray de-emphasized text are kept.
- **Hidden-text detection limits (residual risk).** Hidden-text detection is a best-effort defense, and `content.md`
  must be treated as untrusted input. Detection works from the content alone, nothing is rasterized, and most of it is
  PdfKit's, so these cases still reach the output with no hidden characters counted: text over a backdrop PdfKit cannot
  see (an image, a shading, or a pattern; a curved or rotated shape; translucent paint over more than a tenth of the
  glyph; a stroke over more than half of it; no single solid fill under more than half of it; or a page with more paints
  than are tracked), whose color and contrast are not judged (PdfKit flags near-white and near-black text there as
  undetermined, but DocDown keeps it, because that is ordinary text on pictures and diagrams; a pattern color is never
  judged); text at or above the contrast threshold that is still hard to read; glyphs that draw nothing in a font PdfKit
  does not examine (standard 14, Type 1, or not embedded), and glyphs that draw something other than their mapped text
  within the length limit; text, or part of a scanned page's image, covered only by later paint that is not an
  opaque axis-aligned rectangle or image, covered after the first 4,096 paints of a page, or outside a non-rectangular
  clip but inside its bounding box; text under an opaque fill painted after 64 or more page-sized images, because
  PdfKit combines at most 64 covers and stops tracking beyond that budget, so the fill is not seen as covering it;
  text under a white stencil image mask (`/ImageMask`), which PdfKit does not treat as covering it; text inside a
  transparency group (a form XObject) that is drawn with a blend
  mode other than Normal, which PdfKit does not evaluate, so black text in a group drawn with `/BM /Screen` on white is
  written; text whose glyphs overlap the glyph before them by up to half of their width (such as 12-point Courier at
  `-3 Tc`), which can still be hard to read, and overlapping glyphs that are not compared: punctuation and glyphs
  PdfKit places on different lines; and glyphs whose box has no
  width or no height (a font that gives its glyphs no width, drawn one on top of another or sheared flat), whose
  shear and overlap cannot be measured, so only PdfKit's em-size check applies to them. Text drawn under a blend
  mode itself is judged: PdfKit composites its color over the background under any of the sixteen standard modes,
  and a mode it cannot evaluate (an unknown name, or a non-Normal mode over a backdrop it cannot see, such as a
  picture, a shading, or a curved shape) leaves the text undetermined, which DocDown leaves out as possibly hidden by
  a blend mode, legitimate text included. The figure `/Alt` and document `/Title` risks below are accepted. Closing
  the detection gaps is tracked with the PDF library.
- **OCR-layer exception, narrowed.** PdfKit classifies a page as an OCR layer when at least half of its letters are
  invisible, which needs no image: a planted instruction beside one visible line satisfies it. Invisible text is
  therefore kept only when every condition holds: PdfKit classifies the page as an OCR layer; the visible part of one
  image the page draws covers at least 80 percent of the displayed page (`OcrPageMinImageCoverage`), measured from
  PdfKit.Core's image listing because PdfKit.Layout sets a page-sized image apart as a background rather than a figure
  (an image PdfKit marks hidden does not count, and a visible one counts only for its bounds on the page weighted by the
  share of it inside the clip and not covered by later opaque paint, so a page-sized image clipped to a dot covers
  almost nothing, and one half painted over by a later white fill covers half the page); that image looks like a genuine
  scan (see *Scan-like page image* below); and the page's visible letters, the letters DocDown would write
  (`IsVisibleLetter`, so no glyph DocDown leaves out itself counts), are fewer than 20 (`OcrPageVisibleLetterAllowance`)
  or at most 5 percent of its letters (`OcrPageMaxVisibleLetterShare`). Even then only a word whose sole hidden reason
  is the invisible rendering mode is kept; text hidden for any further reason is omitted and counted. The kept pages and
  characters are counted in the inventory, so a reader knows the text is only as accurate as the OCR. The same exception
  covers an OCR layer a producer draws under the page image, so that PdfKit marks it covered by later paint (`Occluded`)
  rather than invisible and classifies the page as text (the shape of pdf.js's issue12963). Such a letter is kept only
  under the same page conditions, with at least half of the page's letters under the image standing in for PdfKit's
  OCR-layer classification, and only when its only reason to be left out is that cover, alone or with the invisible
  rendering mode, and the cover is the page image itself: PdfKit does not report what covers a glyph, so DocDown
  requires a scan-like image covering at least 80 percent of the page whose bounds contain the letter and whose drawing
  operation comes after the letter's, and nothing drawn after that image may overlap the letter, because such paint,
  however small (a patch within the rounding allowance below leaves the image qualifying), is what a reader sees there
  instead of the scan. Text covered by an opaque rectangle, by a smaller image, by anything drawn over a page image
  painted before the text, or by anything drawn over the text after the page image stays omitted, as does text hidden
  for any other reason (fully transparent text over a picture among them). *Scan-like page image.* On both paths (text
  drawn invisibly over the image, and text under it) the image must look like a genuine scan, because otherwise
  something other than a scan hides the text: (a) a raster image XObject or inline image, not a stencil mask
  (`/ImageMask`); (b) at least 16 source pixels on each side (`CoverMinSourcePixels`); (c) real content: its decoded
  luma, averaged over the cells of a grid of at most 256 cells a side (`CoverLumaGridSize`; each cell the mean of every
  pixel it covers), has a standard deviation of at least 8 of 255 levels (`CoverMinLumaStandardDeviation`) and at least
  1 percent of the cells (`CoverMinFarFromModeShare`) more than 32 levels (`CoverFarFromModeLevels`) from the most
  common cell luma; area averaging, not point sampling, so a blank image dotted exactly where a regular sample grid
  would land does not pass; (d) fully opaque: no soft mask, no explicit or color-key mask, no JPEG 2000 opacity, painted
  at fill alpha 1 in the Normal blend mode with no soft mask in the graphics state, also through any form or
  transparency group it is drawn in; and (e) drawn whole: an axis-aligned rectangle, under rectangular clips only (a
  curved, rotated, self-intersecting, multi-part, or text clip disqualifies it), with at least 99.99 percent of its part
  inside the crop box visible (`CoverUnclippedTolerance`), in addition to the 80 percent coverage. The image's own
  properties come from PdfKit.Core's image listing; the graphics state and clip it was painted under, which the listing
  does not carry, are recorded by running the page once through a content device that passes every event to PdfKit's
  image extractor, so the listing is unchanged, and pairs each paint with the listed image by content order and drawing
  location. The checks run cheapest first, so only an image that passes all the others is decoded: 8-bit gray or RGB
  samples without a decode array are read as PdfKit decodes the stream, and every other image is decoded by
  CanvasNet.Pdf's image decoder and CanvasNet's PNG or JPEG codec. Both paths share one decode budget, checked from the
  image's dictionary before anything is decompressed (8,192 by 8,192 pixels, and 64 MiB of raw samples). An image that
  cannot be decoded within it does not qualify. Each image object is judged once per document and the verdict reused on
  every page that draws it, and the pixels decoded for the whole document are bounded (`CoverMaxDocumentDecodePixels`,
  64 decodes of the largest admissible image, or more than 500 pages scanned at 300 dpi); an image the remaining budget
  cannot pay for does not qualify, so a document that draws many large images cannot multiply the work, and the pages
  beyond the budget lose their OCR text the safe way. Each condition shuts out a crafted page that passed planted text
  as OCR text: a 1×1 white image stretched over the page (also inside a form, or beside a visible decoy), a large blank
  image, a soft-masked or nearly transparent image over a white fill, and an image clipped to a strip or around a hole
  over a white fill. Residual risk: a document crafted as a page-sized image that looks like a genuine scan (raster, at
  least 16 pixels a side, opaque, drawn whole, and with real varied content, such as noise or any unrelated picture)
  with an invisible text layer, or with text drawn under the image, and almost no visible text still has that layer
  kept, because it is indistinguishable from a genuine scan; its text is then exactly what the page claims to say, and
  the inventory counts it as OCR-layer text. Up to 0.01 percent of the image's on-page area may be hidden by a clip or
  later paint, a rounding allowance. The failures go the safe way: a genuine scan whose image is near-uniform (nearly
  blank), smaller than 16 pixels a side, masked or translucent, clipped, or undecodable loses its OCR layer, which is
  left out and counted as hidden text.
- **Alternate descriptions are author text (accepted risk).** A tagged figure's `/Alt` is never painted
  on the page: it is the author's own description of the image, which is what assistive technology
  reads. Like the Word backend's picture descriptions, it is offered to Core's `ImageTextSelector` and
  can become the image's link text, part of its file name, and its manifest description. It is not
  hidden page content, so it is not filtered; a hostile document could place instructions in it, and
  this exposure is accepted and stated in the user guide.
- **The document title is declared metadata (accepted risk).** The title the document information dictionary
  declares (`/Title`) is never drawn on a page either. It is the document's own name for itself, reported in
  `metadata.json` like every declared field, and it heads `content.md` as its level-one heading so the content
  document is self-identifying. It is not page content, so it is not filtered; a hostile document could place
  instructions in it, and, like an alternate description, this exposure is accepted and stated in the user guide.
- **Honest omission and degradation.** Every deliberately left-out or degraded piece of content is
  stated: page decorations, hidden characters, pages without a text layer, pages with OCR-layer text,
  and private-use characters as content-inventory counts for the document; flattened table cells (the
  Word backend's sentence), unmapped glyphs, and PdfKit's warning-or-worse issues (one note per code
  for the document) as notes. Every count and note names at most twenty pages. Each condition is
  stated once: an issue another note or count covers is skipped.
- **Count-from-source reporting.** Content inventory counts come from the same extraction walk that
  produced the markdown and images, so zero counts describe what was actually looked for rather than
  what a later heuristic inferred.

## Data Flow

1. The engine selects this backend for a PDF and calls `ExtractAsync` with the source, options,
   sink, and cancellation token.
2. `PdfDocumentExtractor` records the managed parser and the fact that page rendering is not
   provided by this extractor, then buffers the source and opens the document.
3. It registers the predefined CJK CMaps, selects the requested pages, reports document information
   and PDF document metadata, runs `PdfTextExtractor.Analyze` over the selected pages, and collects the
   figure text with `PdfTextExtractor.CollectFigureText`.
4. `PdfImageExtractor` walks the selected pages, counts every image found, describes an image a
   figure draws by the figure's text, writes each image it can through the sink, and emits a plain
   note when an attempted image step could not complete.
5. `PdfTextExtractor` renders the analyzed pages to markdown (with `PdfRegionWriter` writing tables
   and lists), emits page markers, places image links at their figures, records its notes, and returns
   the heading, paragraph, table, and list-item counts and the counts of what it left out on purpose
   from the same rendering pass.
6. `PdfDocumentExtractor` writes the markdown, then asks `PdfAnnotationExtractor` to read the same
   selected pages' annotations once, and reports the content inventory, including the comment
   counts, from the results already gathered.
7. It reports each remark as a review comment located by its page, passes PdfKit's issues to
   `PdfIssueNotes`, records a note when PdfKit had to repair the document, and returns
   `ExtractionOutcome.Produced`. Core writes
   `review-comments.md` only when at least one remark was reported.
8. If the parser faults while opening or reading the document, Core converts that fault into
   `ExtractionOutcome.Unreadable` and writes the standard summary and manifest layout.

## Design Constraints

- **Managed-only availability.** `ProbeAvailability()` always returns available because there is no
  native binary, external application, or environment probe to perform.
- **No page renderer in this package.** The managed PDF backend does not rasterize pages. A caller
  requesting rendered pages receives no rendered-page files from this package, and the system record
  states that plainly.
- **Reading order over paint order.** A page's raw letters are not an acceptable output because they
  follow content-stream paint order rather than human reading order.
- **Declared headings first, inferred headings conservatively.** Headings come from the levels a tagged
  document declares, and the structure always wins. An untagged page declares none, so its headings
  come from the levels PdfKit infers from the font statistics: a short line set clearly larger than
  the body text, or a bold body-sized line that introduces regular text, ranked by size and weight
  across the selected pages. PdfKit leaves the letters it marks hidden out of the body size, but it
  counts the letters whose visibility it leaves undetermined, which DocDown leaves out itself (text
  under a soft mask, or under a blend mode PdfKit cannot evaluate), so such filler in a small size
  would make visible body text look like headings; an inferred level is therefore kept only when the
  block also stands out from the body size of the letters DocDown writes, by PdfKit's own two rules
  (at least 1.15 times that size, or bold at that size over regular body text). Every level is
  clamped to markdown's six, and body text, a bold run-in label included, is never promoted, whatever
  hidden text the page carries; a missed heading is preferred to a false one.
- **The visible page, not page furniture.** `content.md` carries the text a reader sees: hidden text
  and page decorations (running headers, footers, page numbers, margin text, and `/Artifact` content)
  are left out and counted rather than written.
- **Structure where the PDF has it.** Tables and lists, tagged or detected from geometry, are written
  as markdown tables and lists where they are read, and never again as paragraphs; a figure's image
  link is placed where the figure is read and is tied to the figure by its drawing operation, never by
  position.
- **Page markers stay truthful.** A paragraph split by a column break is joined; one split by a page
  break is not, so every passage stays under the marker of the page it is on.
- **Cleaned, not rewritten, text.** Ligatures are expanded, line-end hyphenation removed, and the text
  normalized to NFC; compatibility characters such as superscripts are kept (NFKC would change
  meaning).
- **Truthful image naming.** The extension and media type always describe the bytes written. A
  `DCTDecode` image whose stored bytes are a JPEG file that faithfully represents the drawn image is
  written through unchanged; an image whose Flate data uses a PNG predictor, which PdfKit's export
  confirms is intact, and carries no mask or decode array a PNG cannot express, is written as a PNG
  whose image data is that stored data, unchanged, and labeled rewrapped to PNG — neither the
  document's own file nor a decode; a JPEG the page modifies when drawing it (a `/Decode` inversion, a
  non-device color space, a transparency mask, and the like), JPEG 2000, and every other encoding the
  decoder supports (including CMYK and YCCK JPEG data) are decoded to PNG, with any mask as the PNG's
  alpha channel. An image the decoder cannot deliver — including a JPEG coding it cannot read, which
  typical viewers cannot show either — is not written and is reported with a note naming its encoding (a standard
  filter by name, any other as an unrecognized filter) and the decoder's reason in DocDown's own words, never the
  decoder's text, which can repeat names the document chose; its stored bytes are never written under a name that
  would misrepresent them.
- **Notes are reserved for incomplete steps.** A note is emitted only when DocDown attempted a step
  and could not complete it. An image decoded or passed through successfully is counted as extracted
  and carries no extra note, and text left out on purpose or a page read from an OCR layer is counted
  in the inventory rather than noted.
- **Commentary is separated from content.** Reviewer annotations are reported through the
  review-comment channel and never written into `content.md`. A remark describes the document rather
  than belonging to it, and a reader who cannot tell the two apart cannot trust either.
