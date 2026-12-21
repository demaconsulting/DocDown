## PdfKit.Core Verification

This document provides the verification evidence for the PdfKit.Core OTS software item. Requirements
for this OTS item are defined in the PdfKit.Core OTS Software Requirements document.

### Required Functionality

PdfKit.Core is the managed PDF parser `DemaConsulting.DocDown.Pdf` is built on and that
`DemaConsulting.DocDown.Pdf.Rendering` opens documents with. It must parse PDF documents and give access to their pages
without native binaries; list the images each page draws, image XObjects and inline images alike, with their dimensions,
filters, and stored data; make a lossless PNG file from an image whose Flate data uses a PNG predictor, keeping that
data byte-identical, refuse to make such a PNG from damaged data, and refuse an image a PNG cannot carry as the
page draws it; read annotations with their subtype,
contents, and author while reporting unreadable entries rather than failing; expose the document information dictionary
and page count and signal a dictionary it cannot load; report, as an error with a stable code, a document from whose
page tree no page could be recovered; open a document whose user password is empty without one being supplied; and
signal an encrypted document it cannot open, a feature it
does not support (with a code that tells the two apart), and a repair it had to make, rather than returning corrupt
content silently. It must also describe each problem it records with a kind, a severity, a stable code, and a page;
report the drawing location, displayed bounds, and visibility of each image a page draws; expand ligatures and
normalize text to NFC on request; and report each glyph's mapped text, size, drawn advance, and font width, marking a
glyph below a requested minimum size as hidden. Its hidden-text detection must mark a glyph that matches its
background in any convertible color space with no stroke taken as the background, one too faint against its
background, and one whose glyph draws nothing; and an image's visible fraction must leave out the part later opaque
paint covers. For each image a page draws, it must report whether it is a stencil mask, its size in samples, its own
masks, its outline on the page, and its samples decoded through the general-purpose filters, and its content
interpreter must report to a device every image painted with the graphics state in effect, every clipping path, every
stored save and applied restore, and the invoking state of every form, in the order its image extractor lists the
same images.

### Verification Approach

**PdfKit.Core is verified by the DocDown tests that exercise the functionality DocDown uses, in the
`DemaConsulting.DocDown.Pdf` and `DemaConsulting.DocDown.Pdf.Rendering` test suites.** PdfKit.Core is on the critical
path of every PDF extraction, and the tests named below each parse a real PDF end to end, on net10.0 and net11.0,
across the CI operating-system matrix. No OTS-specific test is written: the DocDown tests already drive the exact
paths DocDown uses, against fixtures built to exercise each one, including damaged and protected files.

Tests that execute none of the parser's code are deliberately **not** claimed: the `PdfDocDownBuilderExtensions_*`
registration tests and the public-surface reflection test. The no-native-asset property is evidenced by the inspection
of the shipped tool package, which carries the parser; a library's own build output does not contain its NuGet
dependencies, so the `DemaConsulting.DocDown.Pdf` build-output test is not cited here.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf` and `DemaConsulting.DocDown.Pdf.Rendering`
test runs — xUnit v3 under the .NET SDK, targeting net10.0 and net11.0, across the CI operating-system matrix — and by
the FileAssert package checks run against the packed tool package. Every fixture is a PDF generated at test time — by
PdfKit.Core's own writer, including its standard-handler encryption and its typed review-annotation builders, or
assembled object by object where the writer has no typed builder for a case or the case needs exact or deliberately
broken syntax (a public-key security handler, which the writer deliberately cannot write; an unsupported object-stream
filter; damaged annotations; a broken page tree; inline and JPEG 2000 images; JBIG2; a truncated file; a broken
information dictionary) — so the evidence depends on no committed binary and no network access. The writer's
encrypted output is not byte-deterministic, which no test depends on.

### Test Scenarios

#### Parsing and page access

**Tests**: `DocDownPdf_Extract_SimpleTextPdf_ProducesContractLayout`,
`PageRenderer_GetPageCount_MultiPageDocument_ReturnsPageCount`,
`PageRenderer_GetPageCount_ZeroPageDocument_ReturnsZero`

The first proves the parser opens a document and delivers its pages to a full extraction. The second and third prove
the rendering package's page count, read from PdfKit.Core, matches the document, including zero for a document that
declares no pages. Evidence for `DocDown-OTS-PdfKitCore`.

#### Image listing

**Tests**: `PdfImageExtractor_AddImage_DctImage_SetsPassthroughTransformHint`,
`PdfImageExtractor_AddImage_AnyImage_PopulatesHintProvenanceFields`,
`PdfImageExtractor_Extract_CmykJpeg_DecodesToPngWithoutNote`,
`PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt`,
`PdfImageExtractor_Extract_InlineImage_ListsAndDecodesToPng`

Together these prove the parser lists every drawn image with its declared dimensions (8 by 8), its filter chain, and its
stored data (the passed-through JPEG is byte-identical to the embedded source, and a CMYK JPEG listed with its
`DeviceCMYK` dictionary is decoded through the document it came from); that an image whose data cannot be decoded
(malformed JBIG2 data) is still listed — two found, one written — rather than dropped; and that an inline image written
in the content stream (`BI` ... `ID` ... `EI`) is listed and its samples delivered, decoding to the known checkerboard.
Evidence for `DocDown-OTS-PdfKitCore-ImageListing`.

#### Lossless image export

**Tests**: `PdfImageExtractor_Extract_FlatePredictorImage_WritesPngWhoseImageDataIsTheStreamData`,
`PdfImageExtractor_Extract_WriterEmbeddedPng_WritesRewrappedPngOfTheSourcePixels`,
`PdfImageExtractor_Extract_FlatePredictorIndexedImage_WritesRewrappedPaletteImage`,
`PdfImageExtractor_Extract_FlatePredictorGrayImage_WritesRewrappedGrayImage`,
`PdfImageExtractor_Extract_FlatePredictorImageWithExactColorKey_WritesRewrappedPngWithTransparency`,
`DocDownPdf_Extract_FlatePredictorImage_WritesLosslessPngLabeledRewrapped`

The first proves that for an 8-by-8 RGB image stored as Flate data with a PNG predictor, the PNG PdfKit.Core exports
carries the stored stream as its image data byte for byte — compared with the stream the fixture computed from the
known pixels, independently of PdfKit — in a minimal `IHDR`, `IDAT`, `IEND` container, and decodes to those
pixels. The second proves the same for a PNG PdfKit.Core's own writer embedded, checked pixel by pixel against the
source PNG. The next three prove the export of the other layouts a PNG carries: a palette image exported with its
lookup as a `PLTE` chunk, a grayscale image, and an image with a one-color color-key mask exported with a `tRNS`
chunk that makes exactly that color transparent, each with the stored stream as its image data. The system test
proves the lossless PNG reaches `images/` with its stored data intact and the manifest label `rewrappedToPng`.
Evidence for `DocDown-OTS-PdfKitCore-ImageExport`.

DocDown passes the extraction's cancellation token to the export. Cancellation inside the export's Flate validation
is PdfKit.Core's own verified behavior and is not re-proven here: DocDown has no seam that cancels a validation in
progress, and an already-cancelled token is observed by DocDown's own check between pages before any export runs.

#### Damaged-data refusal

**Tests**: `PdfImageExtractor_Extract_FlatePredictorImageWithTruncatedData_ReportsUndecodableNotWritten`,
`PdfImageExtractor_Extract_FlatePredictorImageWithBadChecksum_DecodesToPngNotRewrapped`,
`PdfImageExtractor_Extract_FlatePredictorImageWithoutChecksum_DecodesToPngNotRewrapped`,
`PdfImageExtractor_Extract_FlatePredictorImageWithBadRowFilter_ReportsUndecodableNotRewrapped`,
`PdfImageExtractor_Extract_FlatePredictorImageWithExtraRow_DecodesToPngNotRewrapped`,
`PdfImageExtractor_Extract_FlatePredictorImageWithTrailingBytes_DecodesToPngNotRewrapped`

DocDown does not inspect the data of a PNG PdfKit.Core exports, so each of these tests is downstream evidence that the
export refused it. The PNG-predictor fixtures carry a stream that has lost its second half, one whose Adler-32 checksum
is wrong, one that stops before its checksum, one with a row tagged with the undefined filter type 7, an intact
stream that inflates to one row more than the image declares, and an intact stream followed by eight bytes that are
not part of it. In every case no PNG carrying the stored stream is
written: the image is either decoded by CanvasNet.Pdf to a PNG labeled `DecodedToPng` whose own data inflates with a
matching checksum and, where the pixels are recoverable, shows the image's known pixels, or it is reported as
undecodable with CanvasNet.Pdf's own reason. An export that had accepted any of these streams would have been written
as a PNG labeled `RewrappedToPng` instead. Evidence for `DocDown-OTS-PdfKitCore-ImageExportIntegrity`.

#### Refusal of an image a PNG cannot carry

**Tests**: `PdfImageExtractor_Extract_FlatePredictorImageWithSoftMask_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_FlatePredictorImageWithStencilMask_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_FlatePredictorImageWithColorKeyRange_DecodesToPngWithAlpha`,
`PdfImageExtractor_Extract_FlatePredictorImageWithDecodeArray_DecodesInvertedPng`

These prove the export is refused — the image is delivered decoded rather than rewrapped — for a PNG-predictor image
with a soft mask, an explicit stencil mask, a color-key range, and an inverting decode array, each decoded with the
transparency or inversion the page applies. Evidence for `DocDown-OTS-PdfKitCore-ImageExportRefusal`.

#### Annotations

**Tests**: `PdfAnnotationExtractor_Extract_NamedAnnotation_ReportsBodyAuthorAndPage`,
`PdfAnnotationExtractor_Extract_HexadecimalAuthorString_ReportsDecodedAuthor`,
`PdfAnnotationExtractor_Extract_LinkAnnotationWithContent_IsExcludedByType`,
`PdfAnnotationExtractor_Extract_DamagedAnnotationReference_KeepsOtherPagesComments`,
`PdfAnnotationExtractor_Extract_UnreadableAnnotation_RecordsNoteNamingPage`,
`PdfAnnotationExtractor_Extract_DamagedAndReadableAnnotationsOnOnePage_KeepsReadableComment`,
`PdfAnnotationExtractor_Extract_DamagedLinkAnnotation_NotesItWithoutClaimingLostComments`

These prove the parser reports each annotation's contents, its author from a literal or a hexadecimal `/T` string,
and its subtype (so a `Link` can be excluded by type); that a dangling annotation reference or a malformed rectangle
is reported as an issue rather than thrown, so only the damaged page is named in a note; that a readable annotation
beside a skipped entry on the same page is still returned; and that a skipped entry's position lets its raw
`/Subtype` be read, so a damaged link is not reported as a lost comment. Evidence for
`DocDown-OTS-PdfKitCore-Annotations`.

#### Document information and page count

**Tests**: `PdfDocumentExtractor_ExtractAsync_DocumentWithMetadata_ReportsTitleAuthorAndPageCount`,
`PdfDocumentExtractor_ExtractAsync_DocumentWithMetadata_ReportsDocumentMetadata`,
`PdfDocumentExtractor_ExtractAsync_UnreadableInformation_ReportsMetadataAbsentWithNote`,
`DocDownPdf_Extract_MultiPagePdf_ReportsPageCountAndAllText`,
`DocDownPdf_Extract_UnreadableInformation_ExtractsContentWithMetadataAbsent`

A title, author, other declared properties, and page count that match what the fixture declared are direct evidence
the parser exposed them. A document whose information dictionary is cut off mid-entry proves the parser signals the
damage with a typed `PdfFormatException`, which the extractor turns into absent metadata and a note while still
extracting the page. Evidence for `DocDown-OTS-PdfKitCore-DocumentMetadata`.

#### Protected and damaged documents are signaled

**Tests**: `PdfDocumentExtractor_ExtractAsync_EncryptedDocument_PropagatesParserFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_PasswordProtectedDocument_PropagatesEncryptionFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_UnsupportedFeatureDocument_PropagatesFeatureFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_RepairedDocumentWithPages_ExtractsRecoveredPagesWithRepairNote`,
`PdfDocumentExtractor_ExtractAsync_RepairedZeroPageDocument_ReportsZeroCountsWithRepairNote`,
`PdfDocumentExtractor_ExtractAsync_IntactDocument_RecordsNoRepairNote`,
`DocDownPdf_Extract_TruncatedPdf_ExtractsRecoveredPagesWithRepairNote`

The first two prove the parser raises a typed exception — a `PdfException` for a security handler it does not
implement, a `PdfPasswordException` for an AES-256 file, written by the parser's own writer under the standard
handler, whose user password is not empty — which the extractor keeps as the inner exception of its encryption
explanation. DocDown never supplies a password, so the parser's failed attempt with the empty password is the only
wrong-password case; no other is claimed. The third proves an unencrypted document whose catalog sits behind a stream
filter the parser does not implement raises a `PdfUnsupportedFeatureException` with the `filter.unsupported` code, not
an `encryption` code, which the extractor keeps as the inner exception of an explanation naming the filter. The fourth
and seventh prove a two-page file cut off after its first page is repaired with that page recovered and a page-tree
issue recorded, which the extractor turns into a produced extraction of the recovered page with a note describing the
issue by its code, at the unit and system level; the fifth proves a file that declares no pages and has lost its
cross-reference table is reported as repaired, which the extractor states in its note; the sixth proves an intact file
is not reported as repaired. Evidence for `DocDown-OTS-PdfKitCore-ProtectedDocuments`; the fourth is also evidence for
`DocDown-OTS-PdfKitCore-IssueModel` (see *Issue model*) and the fifth for `DocDown-OTS-PdfKitCore-UnrecoverablePages`
(see *Unrecoverable page tree*).

#### A document whose user password is empty is opened

**Tests**: `PdfDocumentExtractor_ExtractAsync_EmptyUserPasswordDocument_ExtractsContent`,
`DocDownPdf_Extract_EmptyUserPasswordPdf_ExtractsContent`

The fixture is written by the parser's own writer with AES-256 encryption under the standard handler, an empty user
password, and an owner password. DocDown supplies no password, so a produced extraction carrying the page's text, at
the unit and system level, is downstream evidence that the parser tried the empty password itself and decrypted the
content. Evidence for `DocDown-OTS-PdfKitCore-EmptyUserPassword`.

#### Unrecoverable page tree

**Tests**: `PdfDocumentExtractor_ExtractAsync_MalformedDocument_PropagatesParserFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_UnrecoverablePageTree_PropagatesDamageFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_TruncatedBeforePageTree_PropagatesDamageFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_ZeroPageDocument_ReportsZeroCountInventoryWithoutThrowing`,
`PdfDocumentExtractor_ExtractAsync_RepairedZeroPageDocument_ReportsZeroCountsWithRepairNote`,
`DocDownPdf_Extract_UnrecoverablePageTreePdf_ReturnsUnreadableResultAndWritesFullLayout`

DocDown rejects a document that opened with no page only when PdfKit.Core reports, as an `Error`-severity issue with a
stable code, that no page could be recovered, so each rejection is downstream evidence of that report. The first test
proves it for a file truncated after its header, which the parser repairs and whose page tree declares a page it cannot
recover; the second for an intact file, needing no repair, whose page tree declares two pages and lists none, so the
report does not depend on the repair; and the third for a file cut off before its page tree object, which the parser
repairs without finding any page tree and still reports that no page could be recovered, so the one code covers that
case too. Each becomes an unreadable result naming the loss. The fourth and fifth prove
the distinction: a valid document that declares no pages, and one the parser had to repair that declares no pages,
carry no such report and are extracted with zero counts. The system test proves the intact-file case end to end, as
an unreadable result stating the declared pages. Evidence for `DocDown-OTS-PdfKitCore-UnrecoverablePages`; the fifth
is also evidence for `DocDown-OTS-PdfKitCore-ProtectedDocuments` (see *Protected and damaged documents are
signaled*).

#### The shipped package carries no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package carries `DemaConsulting.PdfKit.Core.dll` in each framework folder and nothing under
`runtimes/`. Evidence for `DocDown-OTS-PdfKitCore`.

#### Issue model

**Tests**: `PdfDocumentExtractor_ExtractAsync_RepeatedContentIssue_ReportsOneAggregatedNote`,
`PdfDocumentExtractor_ExtractAsync_RepairedDocumentWithPages_ExtractsRecoveredPagesWithRepairNote`,
`DocDownPdf_Extract_PageWithRepeatedContentIssue_ReportsOneAggregatedNote`,
`DocDownPdf_Extract_SameIssueOnManyPages_ReportsOneNote`

Each of the 500 issues of a damaged page carries the kind, severity, stable code, and page that let them be
aggregated into one note, and the two issues on each of 25 pages carry the pages that let one note for the document
total them and name the first twenty. The repaired document's issues carry the stable code its repair note names in
place of the issue's message. Evidence for `DocDown-OTS-PdfKitCore-IssueModel`; the repaired document is also
evidence for `DocDown-OTS-PdfKitCore-ProtectedDocuments` (see *Protected and damaged documents are signaled*).

#### Image drawing location

**Tests**: `PdfTextExtractor_CollectFigureText_CaptionedFigure_KeysCaptionByImageDrawOperation`,
`PdfImageExtractor_ExtractAsync_FigureWithCaption_DescribesImageByCaption`,
`DocDownPdf_Extract_CaptionedFigure_DescribesImageByCaption`

The image PdfKit's image listing returns and the image of the layout figure report the same drawing location, so
the figure's caption is found under the listed image's key and describes it. Evidence for
`DocDown-OTS-PdfKitCore-ImageDrawLocation`.

#### Image bounds and visibility

**Tests**: `PdfTextExtractor_Extract_OcrLayerPage_KeepsLayerTextAndCountsIt`,
`PdfTextExtractor_Extract_InvisibleTextOverSmallImage_OmitsIt`,
`PdfTextExtractor_Extract_InvisibleTextOverClippedPageImage_OmitsIt`,
`PdfTextExtractor_Extract_InvisibleTextOverTransparentPageImage_OmitsIt`,
`PdfTextExtractor_Extract_InvisibleTextOverImageBeyondPageEdge_OmitsIt`,
`PdfTextExtractor_Extract_InvisibleTextOverPartlyCoveredPageImage_OmitsIt`,
`PdfTextExtractor_Extract_InvisibleTextOverImageCoveredPageImage_OmitsIt`,
`DocDownPdf_Extract_OcrLayerPage_KeepsLayerTextAndCountsIt`,
`DocDownPdf_Extract_NewlyDetectedHiddenText_IsQuotedInNoArtifact`

DocDown keeps a page's invisible text as an OCR layer only when the image listing reports one visible image whose
visible part covers at least 80 percent of the displayed page (and that image also looks like a genuine scan; see
*Image paint state*). A full-page image under an invisible text layer is
reported with bounds that cover the page, so its OCR layer is kept and counted, at the unit and system level; an image
covering about half of the page is reported with bounds short of that, so the invisible text over it is left out. A
page-sized image clipped to a one-point square is reported with a visible fraction near zero, a page-sized image
painted with zero opacity is reported hidden, an image twice the page's area extending beyond its edge is
reported with bounds that cover only two thirds of the page, and a page-sized image whose lower half a later opaque
white fill or a later opaque image covers is reported visible with a visible fraction of about one half, so the
invisible text over each is left out, at the unit and (for the half-covered images) system level. Evidence for
`DocDown-OTS-PdfKitCore-ImageBounds`.

#### Occlusion and drawing order

**Tests**: `PdfTextExtractor_Extract_TextUnderFullPageImage_KeepsItAsOcrLayerAndCountsIt`,
`PdfTextExtractor_Extract_InvisibleTextUnderFullPageImage_KeepsItAsOcrLayer`,
`PdfTextExtractor_Extract_TextUnderOpaqueRectangle_OmitsIt`,
`PdfTextExtractor_Extract_TextUnderRectangleOverEarlierPageImage_OmitsIt`,
`DocDownPdf_Extract_TextUnderFullPageImage_KeepsItAndCountsOcrPage`

Black text drawn before a page image is marked covered by later paint and nothing else, which the first test
confirms on the layout before rendering; invisible text drawn before the image is marked both invisible and covered,
which the second confirms; text under a page-sized opaque white fill is marked covered too. The drawing locations of
the letters and of the page image order them as the page draws them: text drawn before the image is kept as OCR text,
at the unit and system level, while text drawn over an earlier page image and covered by a later fill is left out,
which only the order of the two locations tells apart. Evidence for `DocDown-OTS-PdfKitCore-OcclusionAndDrawOrder`.

#### Image paint state

**Tests**: `PdfTextExtractor_Extract_TextUnderImageThatIsNotAScan_OmitsIt`,
`PdfTextExtractor_Extract_TextUnderDecodedScan_KeepsItAsOcrLayer`,
`PdfTextExtractor_Extract_OcrLayerPage_KeepsLayerTextAndCountsIt`,
`DocDownPdf_Extract_TextUnderImageThatIsNotAScan_IsQuotedInNoArtifact`

DocDown keeps hidden text over or under a page-sized image only when the image looks like a genuine scan, judged
from PdfKit's image properties and from the paint state PdfKit's content interpreter reports to a device that passes
every event on to PdfKit's image extractor. The image listing reports a 1×1 image's size in samples, so the stretched
white dot (drawn directly, inside a form XObject, or beside a visible decoy) is shut out; it reports the all-zero soft
mask of a scan-like image, so that image is not opaque. The interpreter reports the fill alpha of 0.01 in effect when
a scan-like image is painted, a strip clip as one rectangle (so the 85 percent visible fraction PdfKit measures from
its bounds is exact and falls short), an even-odd clip of two subpaths as an irregular clip, and a bow-tie clip as
one subpath whose vertices, in the drawing order PdfKit reports, cross (so it is irregular too); each of these images
is shut out, at the unit and system level. A form's paint is paired with the listed image by content order and
drawing path, so the dot inside a form is matched like one drawn directly. The genuine scan images, a 64-by-64 RGB
PNG, a 1-bit image, and a JPEG drawn opaque and without a clip, are reported with no mask, full opacity, and no
irregular clip, so their OCR text is kept. Evidence for `DocDown-OTS-PdfKitCore-ImagePaintState`.

#### The object model exposes stored color spaces and resolves references

**Tests**: `PdfImageExtractor_Extract_SelfReferencingIccAlternate_NotesFixedReasonWithoutDecoding`,
`PdfImageExtractor_Extract_IndexedOverIccBased_IsDecoded`,
`PageRenderer_Render_PageColorSpaceCycle_ThrowsUnrenderablePage`,
`PageRenderer_Render_IndexedOverIccBased_RendersPage`

DocDown's color-space check reads only PdfKit.Core's object model. The self-referencing fixtures are recognized as
cycles only if the image dictionary and the page resources return the stored color-space values with their
references intact and the document resolves those references on request; the legal fixtures are passed only if the
walk reaches the chain's end. Both hold, for an image and for a page's named color space. Evidence for
`DocDown-OTS-PdfKitCore-ColorSpaceModel`.

#### Text normalization

**Tests**: `PdfTextExtractor_Extract_OverlongGlyphWithLigatureAndHyphen_CleansRebuiltText`,
`DocDownPdf_Extract_LineEndHyphensWithOverlongGlyph_CleansTextAndOmitsGlyph`

A block holding a glyph DocDown leaves out itself (a tilde whose ToUnicode text is a sentence) is rebuilt by DocDown
from its words and cleaned with PdfKit.Core's text normalizer. The rebuilt paragraph, drawn with a `fi` ligature
glyph and a combining acute accent, reads `The first international café meeting with the non-English delegates was
brief.` with neither the ligature nor the combining character left, at the unit and system level, so the normalizer
expanded the ligature and composed the accent to NFC. Evidence for `DocDown-OTS-PdfKitCore-TextNormalization`.

#### Glyph text and metrics

**Tests**: `PdfTextExtractor_Extract_GlyphTextLongerThanGlyph_OmitsItAndCountsIt`,
`PdfTextExtractor_Extract_ThreeLetterLigatureGlyph_WritesItsLetters`,
`PdfTextExtractor_Extract_TextTooSmallToRead_OmitsItAndCountsIt`,
`PdfTextExtractor_Extract_ModeratelySqueezedText_OmitsItAndCountsIt`,
`PdfTextExtractor_Extract_ShearedText_OmitsItAndCountsIt`,
`PdfTextExtractor_Extract_OverlappedGlyphs_OmitsThemAndCountsThem`,
`PdfTextExtractor_Extract_KernedAndTightlyTrackedText_KeepsIt`,
`PdfTextExtractor_Extract_RepeatedLetterOverlappedGlyphs_OmitsThemAndCountsThem`,
`PdfTextExtractor_Extract_FauxBoldRedrawAndDoubleLetters_KeepsThemOnce`,
`DocDownPdf_Extract_TextTooSmallToRead_IsQuotedInNoArtifactAndCounted`

A font whose ToUnicode map gives the period a sentence and one glyph the letters `ffi` reports each glyph's own text:
the periods are left out and counted, and the ligature glyph reads `office`, so the mapped text is reported per
glyph. Text drawn at one point is marked hidden as below the requested minimum size, while an eight-point footnote is
not. Text squeezed by horizontal scaling to one percent keeps its full size across the baseline and is left out as too
small to read. Twelve-point capitals squeezed to 10 and 20 percent are first confirmed to be marked hidden by PdfKit's
own size check, which measures the smaller of the vertical and horizontal em sizes with horizontal scaling included,
and are left out as too small to read with no check of DocDown's own. Twelve-point text sheared toward its baseline
is first confirmed to be left visible by that check, and is left out as too small to read from the angle between the
edges of its glyph box, while text slanted 12 degrees is kept, so the box follows the text matrix's shear. A Courier
line at `-6.5 Tc` is left out from the overlap of consecutive glyph boxes, while tightly tracked and kerned text is
kept, so the box spans the glyph's width from its origin; runs of one letter at `-6.5 Tc` are left out while text drawn
twice 0.3 points apart is written once, so the box's origin locates the glyph closely enough to tell a redraw from a
repeated letter. Evidence for `DocDown-OTS-PdfKitCore-GlyphMetrics`.

#### Hidden-text detection

**Tests**: `PdfTextExtractor_Extract_NewlyDetectedHiddenText_OmitsItAndCountsItByReason`,
`PdfTextExtractor_Extract_LightGrayText_KeepsIt`,
`PdfTextExtractor_Extract_BlackTextUnderMultiply_KeepsIt`,
`DocDownPdf_Extract_NewlyDetectedHiddenText_IsQuotedInNoArtifact`,
`DocDownPdf_Extract_LightGrayText_IsKept`

White text inside a box stroked in white with a hairline, white text in an otherwise visible ruled table cell, white
text on a white page crossed by a black half-point line (a stroke over less than half of each glyph), text made the
color of the white page by each of the fifteen standard blend modes other than Normal (white under `Multiply`,
`Darken`, `HardLight`, or `Luminosity`, black under `Lighten`, `Screen`, `Difference`, `Exclusion`, `ColorDodge`,
`ColorBurn`, `SoftLight`, or `Overlay`, and red under `Hue`, `Saturation`, or `Color`; the text color composited over
the page under the blend mode), text filled with
Lab white (L = 100), at tint 0 of a Separation color, at tint 0 of every colorant of a DeviceN color, and
with white of an ICC-based space (compared through its alternate space), and 0.97 gray text on white are each marked
the same color as the background; 0.95 gray text on white is marked too faint against the background at DocDown's
contrast minimum; and lines drawn with a Type 3 font whose glyph procedures paint nothing, with an embedded TrueType
font whose letter glyphs have no data in `glyf`, and with an embedded CFF font whose charstrings are only `endchar`
are marked as glyphs that draw nothing. Each is left out and counted under that reason alone, and quoted in no
artifact, file name, or note,
while text in 0.65, 0.85, and 0.94 gray on white, and black text under `Multiply` on white, is kept with nothing
counted. Evidence for
`DocDown-OTS-PdfKitCore-HiddenTextDetection`.

#### Undetermined visibility

**Tests**: `PdfTextExtractor_Extract_UndeterminedVisibilityText_OmitsItAndCountsItByReason`,
`PdfTextExtractor_Extract_BlendModeOverPicture_OmitsItAndCountsIt`,
`PdfTextExtractor_Extract_DarkTextOverUnknownBackdrop_KeepsIt`,
`DocDownPdf_Extract_UndeterminedVisibilityText_IsQuotedInNoArtifact`

Black text under a luminosity soft mask, black text under a blend mode whose name is not a standard one, and black
text under each of the fifteen standard blend modes other than Normal over a picture is reported with every letter of
undetermined visibility, not hidden, and `SoftMasked` or `BlendModeUnevaluated` among its reasons; DocDown leaves it
out, counts it as possibly hidden by a soft mask or by a blend mode, and quotes it in no artifact, file name, or note.
Black text over a light shape with curved edges is reported of undetermined visibility with `BackdropUnknown`; DocDown
keeps it and counts nothing. Evidence for `DocDown-OTS-PdfKitCore-UndeterminedVisibility`.
