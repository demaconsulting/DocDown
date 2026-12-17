# DemaConsulting.DocDown.Pdf Verification Design

This document describes the system-level verification strategy for `DemaConsulting.DocDown.Pdf`, the managed PDF
extraction package.

## Verification Approach

`DemaConsulting.DocDown.Pdf` is verified through system-level integration tests in `DocDownPdfTests.cs` and unit
tests per unit, all in `DemaConsulting.DocDown.Pdf.Tests`, running on xUnit v3 across net10.0 and net11.0.

### Every extraction scenario checks the persisted contract artifacts

Each end-to-end extraction scenario asserts the persisted output artifacts that matter for this
backend: `content.md`, `manifest.json`, `summary.txt`, extracted image files when present, and the
standard folder layout. The tests compare those artifacts directly rather than inferring behavior
from internal calls, which keeps the system evidence at the same surface a consumer reads.

### Inventory and notes replace judgment-oriented reporting

The suite now treats ordinary document absences as inventory questions, not as failure signals. A
zero-page PDF is expected to report zero counted features. A scanned page with no glyphs is expected
to produce image-backed output without an extraction note. Plain notes are reserved for attempted
steps that could not complete, such as an undecodable image or an image skipped for a size
limit.

### Test fixtures are generated; the self-test probe and golden summaries are committed

Every PDF the suite's tests use is built at test time, either through PdfKit's document writer (text, two-column,
dense-page, JPEG, PNG, CMYK JPEG, tagged-structure, password-protected and empty-user-password, and review-annotated
fixtures) or by assembling bytes in code where the writer has no typed builder for a case or the case needs exact or
deliberately broken PDF syntax, such as public-key encrypted, unsupported-filter, damaged-annotation, broken page-tree,
JPEG 2000, JBIG2, inline-image, inverted-JPEG,
soft-masked-JPEG, Flate sample and PNG-predictor, truncated, and broken-information-dictionary fixtures; the malformed
fixture is a truncated writer output. No test input PDF is committed. Image payloads are held as base64 constants, and
the JPEG 2000 payload is a lossless codestream whose pixels are known, so a decoded PNG is checked by size and pixels
rather than by bytes (PNG bytes may differ between .NET runtimes). A rewrapped PNG is the exception: no codec produced
its image data, so that data is compared byte for byte with the stream the fixture stored. The committed binary is the
backend's self-test probe: a real PDF exported from Microsoft Word, embedded in the package so the self-test parses a
document PdfKit did not write. The suite also commits golden `summary.txt` files under `golden/` (see below), which are
text expectations rather than inputs.

### Text assertions are property-based; summaries are golden

Reading-order recovery and paragraph segmentation are heuristic, so the text scenarios assert
properties of the emitted markdown rather than exact golden files. Byte-exact comparison is used for
the determinism scenario, where repeated runs are expected to be identical, and for the golden
summary scenarios in `PdfGoldenTests.cs`, which compare the rendered `summary.txt` for a simple PDF,
an undecodable-image note, a page-rendering request note, an unreadable PDF behind an unsupported
security handler, and an
annotated PDF against committed files after normalizing machine-specific lines.

## Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Filesystem**: each system test owns a `TempScratch` folder for the generated input PDF and the
  extraction output
- **Inputs**: PDFs generated at test time, plus committed golden summary files; no network access
- **Mocking**: none for system tests; the real engine, real backend, and real parser are exercised
- **Determinism**: the run-varying timestamp line is normalized so repeated runs are byte-comparable
- **Isolation**: each test owns and disposes its own scratch folder

## Acceptance Criteria

Per IEC 62304 Section 5.7.2, a system-level `DemaConsulting.DocDown.Pdf` test run passes when:

- Normal extractions return `ExtractionOutcome.Produced`, and no unexpected exception reaches the
  caller. Encrypted documents that require a password or use a security handler the parser does not
  support, documents needing another feature the parser does not support (with that feature named
  rather than encryption blamed), and documents from which no page can be recovered, intact or
  repaired, return `ExtractionOutcome.Unreadable`; an encrypted document that opens with an empty user
  password returns `ExtractionOutcome.Produced` like an unencrypted one. A damaged document PdfKit
  repairs with at least one page recovered returns `ExtractionOutcome.Produced` from the recovered
  pages, with a note stating the repair; one that declares no pages returns
  `ExtractionOutcome.Produced` with zero counts and a note stating the repair and that it declares no
  pages.
- Text drawn in an order other than reading order (two columns painted interleaved) is written in
  reading order, and a page cut short by a text-extraction limit keeps its text so far and is named
  in a note.
- Chinese, Japanese, or Korean text drawn with a CID font that names a predefined CJK CMap and has no
  ToUnicode map is written to the content document.
- An unreadable document information dictionary leaves the content extracted, the metadata absent,
  and a note explaining why.
- Every extraction scenario writes the standard layout the consumer expects.
- The content document preserves page order, page boundaries, and inline image links where images
  were written.
- The manifest records truthful image media types and transform provenance for every written image;
  a JPEG whose stored file is not faithful to the drawn image is written as a decoded PNG.
- A valid document that declares no pages reports zero counted content features rather than an
  explanatory note.
- A scanned document with no glyphs still produces useful output, with a note that the page appears
  to be a scanned image with no text layer and that DocDown performs no OCR; an OCR layer is kept as
  the page's text with a note saying so.
- Hidden text is absent from every artifact and counted by reason in one note per page; page
  decorations are absent and counted in one note; PdfKit's issues are aggregated into one note per
  page; private-use characters and unmapped glyphs are counted per page.
- Tables and lists are written as markdown tables and lists, with flattened table cells noted; a
  figure's image is described by its caption; a paragraph split by a column break is joined and one
  split by a page break is not; ligatures are expanded and text normalized to NFC.
- An undecodable image and a size-limited image each produce a plain factual note naming what
  happened; a JPEG whose JPEG data the decoder does not support is written as its original bytes with a
  note saying so.
- A document carrying reviewer annotations writes `review-comments.md`; a document with none writes
  no such artifact.
- The golden summaries for representative scenarios match the committed files after normalizing
  machine-specific lines.
- A page-rendering request against the managed PDF backend produces no rendered pages and states the
  limitation plainly.
- Source-filtered platform requirements are evidenced by the matching CI source and do not accept a
  result from another platform or runtime.
- Two runs over the same document in the same environment produce byte-identical artifacts.

## Test Scenarios

### Contract layout is produced for a text PDF

**Test**: `DocDownPdf_Extract_SimpleTextPdf_ProducesContractLayout`

Proves a clean extraction: produced outcome, no failure, no notes, readable text in `content.md`,
and the standard artifact layout. This is also the anchor for the platform requirements. Evidence
for `DocDownPdf-Registration` and `DocDownPdf-TextContent`.

### Page count and all pages' text are reported

**Test**: `DocDownPdf_Extract_MultiPagePdf_ReportsPageCountAndAllText`

Proves the manifest records the real page count and the content document carries every page's text in
reading order. Evidence for `DocDownPdf-DocumentMetadata` and `DocDownPdf-TextContent`.

### Two columns drawn out of order are written in reading order

**Test**: `DocDownPdf_Extract_TwoColumnPdfDrawnOutOfOrder_WritesColumnsInReadingOrder`

Proves a page whose content stream paints the two columns interleaved, right column first, is
written as the whole left column then the whole right column, each top to bottom. Paint-order output
would start with the right column and alternate, so this scenario can only pass when reading order
is recovered. Evidence for `DocDownPdf-TextContent`.

### CJK text of a predefined-CMap font without a ToUnicode map is extracted

**Test**: `DocDownPdf_Extract_CjkPredefinedCMapText_ExtractsText`

Proves a page whose Japanese line is drawn with a CID font that names `UniJIS-UCS2-H` and carries no ToUnicode map
is written to `content.md` with that text and no note. Evidence for `DocDownPdf-CjkText`.

### A page cut short by a text-extraction limit is named in a note

**Test**: `DocDownPdf_Extract_PageBeyondLetterLimit_ReportsTruncatedPageNote`

Proves a page carrying more letters than the layout analysis reads still delivers the text found
before the limit, and that a single note names the page and says its text was cut short. Evidence
for `DocDownPdf-TruncatedPageTextUsesNote`.

### An unreadable information dictionary costs only the metadata

**Test**: `DocDownPdf_Extract_UnreadableInformation_ExtractsContentWithMetadataAbsent`

Proves a document whose information dictionary cannot be parsed is still extracted, reports no title,
and carries a note saying the dictionary could not be read. Evidence for
`DocDownPdf-UnreadableMetadataUsesNote`.

### A stored JPEG round-trips byte-identically as a passthrough

**Test**: `DocDownPdf_Extract_DctImage_RoundTripsByteIdenticalAsPassthrough`

Proves the written file is the exact JPEG embedded in the fixture and that the manifest records the
truthful media type and passthrough transform. Evidence for `DocDownPdf-EmbeddedImages` and
`DocDownPdf-ImageProvenance`.

### A compressed-sample image is labeled as decoded to PNG

**Test**: `DocDownPdf_Extract_FlateSampleImage_IsLabeledDecodedToPng`

Proves an image stored as Flate data without a PNG predictor is written as PNG and labeled as a
decode-and-re-encode rather than as a passthrough. Evidence for `DocDownPdf-EmbeddedImages` and
`DocDownPdf-ImageProvenance`.

### A PNG-predictor image is written losslessly and labeled as rewrapped

**Test**: `DocDownPdf_Extract_FlatePredictorImage_WritesLosslessPngLabeledRewrapped`

Runs the full engine over a document whose 8-by-8 RGB image is Flate data with a PNG predictor.
Proves exactly one `.png` is written to `images/`, that its concatenated `IDAT` data is
byte-identical to the stream the fixture computed from the known pixels (independently of PdfKit and
of DocDown), that it decodes to those pixels, that the manifest records it with media type
`image/png` and transform `rewrappedToPng`, and that the run is produced with no note. Evidence for
`DocDownPdf-LosslessPngImages` and `DocDownPdf-ImageProvenance`.

### An undecodable image becomes a plain note naming the encoding

**Test**: `DocDownPdf_Extract_UndecodableImage_ReportsPlainNoteNamingEncoding`

Proves a mixed document still produces its decodable image, reports the undecodable image with a
one-sentence note naming the encoding, the decoder's reason, and the `n of m` count, and records the
same note in the persisted artifacts. Evidence for `DocDownPdf-UndecodableImagesUseNotes`.

### A JPEG 2000 image is decoded to PNG with no note

**Test**: `DocDownPdf_Extract_Jpeg2000Image_IsDecodedToPng`

Proves the JPEG 2000 image is written as a `.png` (no `.jp2` is written), labeled `decodedToPng` with
media type `image/png` in the manifest, counted as extracted, and not accompanied by a note because
that extraction step completed successfully, while the JPEG beside it is still written as `.jpg`.
Evidence for `DocDownPdf-EmbeddedImages` and `DocDownPdf-ImageProvenance`.

### A CMYK JPEG is decoded to PNG

**Test**: `DocDownPdf_Extract_CmykJpeg_IsDecodedToPngWithoutNote`

Proves a CMYK JPEG is written as a `.png` that is not the embedded JPEG's bytes, labeled
`decodedToPng` with media type `image/png` in the manifest, with the run produced and no note.
Evidence for `DocDownPdf-ImagesKeepSourceEncoding`.

### An embedded JPEG is written in the document's own encoding

**Test**: `DocDownPdf_Extract_JpegImage_WritesDocumentsOwnEncoding`

Proves the written image remains truthfully typed, is written in the encoding the document stored it
in, and needs no note because nothing was attempted that could not complete. Evidence for
`DocDownPdf-ImagesKeepSourceEncoding`.

### A JPEG the page draws differently from its stored file is decoded to PNG

**Test**: `DocDownPdf_Extract_NonFaithfulJpeg_IsDecodedToPng`

Proves a JPEG whose image dictionary inverts its colors through a `/Decode` array is written as a
`.png`, labeled `decodedToPng` with media type `image/png`, with no note: the stored JPEG file is not
the image the page shows, so passing it through would misrepresent it. Evidence for
`DocDownPdf-ImagesKeepSourceEncoding`.

### A size-limit skip is reported as its own note

**Test**: `DocDownPdf_Extract_ImageOverSizeLimit_ReportsSeparateSkipNote`

Proves a caller-supplied size limit produces a distinct note and does not masquerade as a decode
failure. Evidence for `DocDownPdf-ImageSizeLimitsUseNotes`.

### Disabled images are suppressed with a note and no dangling links

**Test**: `DocDownPdf_Extract_ImagesDisabled_SuppressesImagesWithNote`

Proves deliberate image suppression leaves no written images, records the suppression plainly, and
keeps `content.md` free of links to missing files. Evidence for `DocDownPdf-ImageSuppressionUsesNote`.

### A scanned PDF produces image-backed output with a scanned-page note

**Test**: `DocDownPdf_Extract_ScannedPdfWithNoTextLayer_ProducesImageBackedOutputWithScannedPageNote`

Proves a page with no glyphs still yields its page marker and extracted image, invents no body text, and carries one
note, also written to `summary.txt`, that the page appears to be a scanned image with no text layer and that DocDown
performs no OCR. Evidence for `DocDownPdf-ScannedPagesUseNote`.

### Hidden text is left out, counted by reason, and quoted nowhere

**Tests**: `DocDownPdf_Extract_WhiteOnWhiteText_OmitsItAndNotesCountByReason`,
`DocDownPdf_Extract_HiddenText_IsQuotedInNoArtifact`

Proves a white word inside a visible line and a wholly white line are absent from `content.md` while the visible
words survive, with one note counting 42 characters as the same color as the background; and that the hidden token
of a white-on-white, a clipped, and a hidden-layer fixture appears in no Markdown, text, or JSON file of the scratch
folder and in no note. Evidence for `DocDownPdf-HiddenTextOmittedWithNote`.

### An OCR layer is kept with a note

**Test**: `DocDownPdf_Extract_OcrLayerPage_KeepsLayerTextWithNote`

Proves the invisible text layer over a full-page image is written to `content.md` and one note says it comes from
an OCR layer whose accuracy depends on that OCR. Evidence for `DocDownPdf-OcrLayerTextKeptWithNote`.

### Parser issues become one aggregated note

**Test**: `DocDownPdf_Extract_PageWithRepeatedContentIssue_ReportsOneAggregatedNote`

Proves a page whose content uses an undefined operator 500 times is extracted with its text and exactly one note
counting the 500 issues with PdfKit's code. Evidence for `DocDownPdf-ParserIssuesUseNotes`.

### Tables are written as markdown tables

**Tests**: `DocDownPdf_Extract_TaggedTableWithMergedCells_RendersMarkdownTableWithFlattenedNote`,
`DocDownPdf_Extract_UntaggedRuledTable_RendersMarkdownTable`

Proves a tagged, captioned table with a row span, a column span, and a pipe is written caption first as the exact
markdown table, with the Word backend's flattened-cells note counting two cells and the table in the manifest's
inventory; and that an untagged table drawn as a ruled grid is written as a markdown table between its paragraphs
with no note. Evidence for `DocDownPdf-Tables` and `DocDownPdf-MergedTableCellsUseNote`.

### Lists are written as markdown lists

**Test**: `DocDownPdf_Extract_TaggedAndUntaggedLists_RendersMarkdownLists`

Proves a tagged lettered list keeps `a)` and `b)` and nests its bulleted list, a tagged decimal list uses markdown
numbers, and untagged numbered and bulleted lists are written as ordered and unordered lists. Evidence for
`DocDownPdf-Lists`.

### A captioned figure's image is described by its caption

**Test**: `DocDownPdf_Extract_CaptionedFigure_DescribesImageByCaption`

Proves the figure's image link carries the caption as its text and comes before the caption, which is still written
as text, and that the manifest records the caption as the image's description with source `caption`. Evidence for
`DocDownPdf-FigureCaptions`.

### Page decorations are left out with one note

**Test**: `DocDownPdf_Extract_RunningHeaderAndFooter_OmitsThemWithOneNote`

Proves four pages' running header and footer are absent from `content.md` while the body is written, with one note
counting eight decoration blocks. Evidence for `DocDownPdf-DecorationsOmittedWithNote`.

### Paragraphs are joined across a column break but not a page break

**Tests**: `DocDownPdf_Extract_TwoColumnContinuation_JoinsParagraph`,
`DocDownPdf_Extract_PageBreakContinuation_KeepsPartsOnTheirPages`

Proves the two parts of a paragraph split by a column break meet with one space, and that the page-two marker
separates the two parts of a paragraph split by a page break. Evidence for `DocDownPdf-ParagraphContinuation`.

### Text is cleaned to NFC

**Test**: `DocDownPdf_Extract_LigatureText_ExpandsLigaturesAndNormalizesToNfc`

Proves a ligature glyph, a combining accent, and a superscript two are written as `find the café in room 4²`.
Evidence for `DocDownPdf-TextCleanup`.

### Line-end hyphens are removed from broken words and kept in compounds

**Tests**: `DocDownPdf_Extract_LineEndHyphens_JoinsBrokenWordsAndKeepsCompounds`,
`DocDownPdf_Extract_LineEndHyphensWithHiddenWord_CleansTextAndOmitsHiddenWord`

Proves a paragraph whose lines end `inter-` before `national` and `non-` before `English` reaches `content.md`
as one paragraph reading `international` and `non-English`, and that the same kind of paragraph with one white
word, a ligature glyph, and a combining accent reaches `content.md` equally cleaned, without the hidden word and with
one note counting its eight characters. Evidence for `DocDownPdf-TextCleanup`.

### Unreadable glyphs are noted per page

**Test**: `DocDownPdf_Extract_PrivateUseAndUnmappedGlyphs_ReportPageNotes`

Proves a page with private-use characters and a page with unmapped glyphs each get exactly one note counting them,
with no parser-issue note repeating the condition. Evidence for `DocDownPdf-UnreadableGlyphsUseNote`.

### A page-rendering request produces a plain note and no rendered pages

**Test**: `DocDownPdf_Extract_PagesRequested_ProducesPlainNoteAndNoRenderedPages`

Proves the managed PDF backend writes no rendered-page files and records the limitation with a plain
note rather than with any judgment about the document. Evidence for
`DocDownPdf-PageRenderingRequestUsesNote`.

### A document behind an unsupported security handler returns an unreadable result with the full layout written

**Test**: `DocDownPdf_Extract_EncryptedPdf_ReturnsUnreadableResultAndWritesFullLayout`

Proves a PDF encrypted under a public-key security handler the parser does not implement becomes a structured
unreadable result, carries an explanation naming encryption and the parser's own reason, and still writes the standard
layout. Evidence for `DocDownPdf-ProtectedDocument`.

### A document that requires a password returns an unreadable result naming encryption

**Test**: `DocDownPdf_Extract_PasswordProtectedPdf_ReturnsUnreadableResultNamingEncryption`

Proves a PDF written by PdfKit with AES-256 encryption under the standard security handler, whose user password is
not empty, becomes a structured unreadable result whose explanation names encryption, and still writes the standard
layout. DocDown never supplies a password, so this is the case of every PDF that requires one. Evidence for
`DocDownPdf-ProtectedDocument`.

### A document that opens with an empty user password is extracted

**Test**: `DocDownPdf_Extract_EmptyUserPasswordPdf_ExtractsContent`

Proves a PDF written by PdfKit with AES-256 encryption, an empty user password, and an owner password is a produced
extraction with no failure, its page text written to `content.md`, no note mentioning encryption, and the standard
layout. Evidence for `DocDownPdf-EmptyUserPasswordDocument`.

### A document needing an unsupported feature returns an unreadable result naming it

**Test**: `DocDownPdf_Extract_UnsupportedFeaturePdf_ReturnsUnreadableResultNamingFeature`

Proves an unencrypted PDF whose catalog sits in an object stream compressed with a filter the parser
does not implement becomes a structured unreadable result whose explanation says the feature is not
supported and names the filter, does not claim the document is encrypted, and still writes the
standard layout. Evidence for `DocDownPdf-UnsupportedFeatureDocument`.

### A malformed document returns an unreadable result with the full layout written

**Test**: `DocDownPdf_Extract_MalformedPdf_ReturnsUnreadableResultAndWritesFullLayout`

Proves a malformed (truncated) PDF, which the parser repairs without recovering any page, becomes a
structured unreadable result with explanatory text and the standard layout. Evidence for `DocDownPdf-MalformedDocument`.

### An intact document whose page tree yields no page returns an unreadable result

**Test**: `DocDownPdf_Extract_UnrecoverablePageTreePdf_ReturnsUnreadableResultAndWritesFullLayout`

Proves a PDF with a complete cross-reference table, so needing no repair, whose page tree declares two pages and lists
nothing that is a page, becomes a structured unreadable result rather than an empty extraction, with an explanation
stating that the page tree declares two pages and that no page could be recovered, and still writes the standard
layout. Evidence for `DocDownPdf-MalformedDocument`.

### A truncated document with a recoverable page is extracted with a repair note

**Test**: `DocDownPdf_Extract_TruncatedPdf_ExtractsRecoveredPagesWithRepairNote`

Proves a two-page PDF cut off after its first page is extracted from the page PdfKit's repair
recovered — its text is present and the lost page's text is not — as a produced result carrying a
note that says the document was repaired, states the number of pages recovered, and quotes PdfKit's
page-tree issue. Evidence for `DocDownPdf-RepairedDocumentUsesNote`.

### A repaired document that declares no pages reports zero-count inventory with a repair note

**Test**: `DocDownPdf_Extract_RepairedZeroPagePdf_ProducesZeroCountInventoryWithRepairNote`

Proves a PDF whose page tree is valid and empty but whose cross-reference table and trailer are gone, so the parser
must repair it, stays produced, records zero counts for pages, headings, paragraphs, and inline images, and carries
exactly one note, which says the document was repaired and declares no pages and does not count recovered pages.
Evidence for `DocDownPdf-RepairedEmptyDocumentUsesNote`.

### A page-less document reports zero-count inventory

**Test**: `DocDownPdf_Extract_ZeroPagePdf_ProducesZeroCountInventory`

Proves a valid zero-page PDF stays produced, carries no extraction note, and records zero counts for
pages, headings, paragraphs, and inline images. Evidence for
`DocDownPdf-EmptyDocumentReportsZeroCountInventory`.

### A requested page range restricts the extraction

**Test**: `DocDownPdf_Extract_PageRangeRequested_RestrictsToRange`

Proves only the requested page's content appears in `content.md`. Evidence for `DocDownPdf-PageRange`.

### Repeated extraction is byte-identical

**Test**: `DocDownPdf_Extract_SameDocumentTwice_ProducesByteIdenticalArtifacts`

Proves every artifact produced by one run matches the second run byte for byte. Evidence for
`DocDownPdf-Determinism`.

### An annotated document writes the review-comments artifact

**Test**: `DocDownPdf_Extract_AnnotatedPdf_WritesReviewCommentsArtifact`

Proves a PDF carrying reviewer annotations produces `review-comments.md` through the full engine.

### A document without annotations writes no review-comments artifact

**Test**: `DocDownPdf_Extract_PdfWithoutAnnotations_WritesNoReviewCommentsArtifact`

Proves an uncommented PDF produces no `review-comments.md`. This is supporting evidence for the
annotation requirements.

### Golden summaries match for representative scenarios

**Tests**:

- `PdfGolden_Simple_MatchesCommittedGolden`
- `PdfGolden_UndecodableImageNote_MatchesCommittedGolden`
- `PdfGolden_RenderPagesNote_MatchesCommittedGolden`
- `PdfGolden_UnreadableEncrypted_MatchesCommittedGolden`
- `PdfGolden_Annotated_MatchesCommittedGolden`

Prove the rendered `summary.txt` for each scenario matches its committed golden file byte for byte
after the timestamp, scratch path, source path, and host-environment lines are replaced with
placeholders. These are supporting evidence; no requirement is linked to them.

### Every outcome writes the standard layout

**Test**: `DocDownPdf_Extract_AnyOutcome_WritesStandardLayout`

Proves the standard layout exists across clean, note-bearing, zero-page, and unreadable scenarios.
This is supporting evidence for the system's persisted contract behavior.

### No PDF-parser or image-decoder type reaches the public API

**Test**: `DocDownPdf_PublicApi_AllPublicMembers_ExposeNoPdfKitOrCanvasNetTypes`

Proves no PdfKit or CanvasNet type, by assembly or namespace, leaks onto the public API surface. Evidence for
`DocDownPdf-ContainedDependency`.

### The package ships no native assets

**Tests**: `DocDownPdf_Package_BuildOutput_ContainsNoNativeAssets` (xUnit),
`DocDownPdf_Package_ContainsNoNativeAssets` (FileAssert, `packages` tag)

Proves both the build output and the packed artifact remain managed-only. The build-output check is
a unit test because it reads the compiler's output, which the test run already produced; the package
check runs against the `.nupkg` the build produced, because packing is a build activity rather than
something a test should perform. Evidence for `DocDownPdf-ManagedOnly`.

### Self-validation cases are exposed and run

**Test**: `DocDownPdf_SelfValidation_RegisteredEngine_ReportsPdfCases`

Proves the backend contributes its parse round-trip case and its page-rendering skip case to the
registered engine. Evidence for `DocDownPdf-SelfValidation`.
