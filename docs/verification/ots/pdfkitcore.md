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
page tree no page could be recovered; and signal an encrypted document it cannot open, a feature it
does not support (with a code that tells the two apart), and a repair it had to make, rather than returning corrupt
content silently.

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
`DeviceCMYK` dictionary is decoded through the document it came from); that an image with an encoding nothing can decode
(JBIG2) is still listed — two found, one written — rather than dropped; and that an inline image written in the content
stream (`BI` ... `ID` ... `EI`) is listed and its samples delivered, decoding to the known checkerboard. Evidence for
`DocDown-OTS-PdfKitCore-ImageListing`.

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

#### Damaged-data refusal

**Tests**: `PdfImageExtractor_Extract_FlatePredictorImageWithTruncatedData_ReportsUndecodableNotWritten`,
`PdfImageExtractor_Extract_FlatePredictorImageWithBadChecksum_DecodesToPngNotRewrapped`,
`PdfImageExtractor_Extract_FlatePredictorImageWithoutChecksum_DecodesToPngNotRewrapped`,
`PdfImageExtractor_Extract_FlatePredictorImageWithBadRowFilter_ReportsUndecodableNotRewrapped`,
`PdfImageExtractor_Extract_FlatePredictorImageWithExtraRow_DecodesToPngNotRewrapped`

DocDown does not inspect the data of a PNG PdfKit.Core exports, so each of these tests is downstream evidence that the
export refused it. The PNG-predictor fixtures carry a stream that has lost its second half, one whose Adler-32 checksum
is wrong, one that stops before its checksum, one with a row tagged with the undefined filter type 7, and an intact
stream that inflates to one row more than the image declares. In every case no PNG carrying the stored stream is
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
`PdfDocumentExtractor_ExtractAsync_EmptyUserPasswordDocument_ExtractsContent`,
`PdfDocumentExtractor_ExtractAsync_UnsupportedFeatureDocument_PropagatesFeatureFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_RepairedDocumentWithPages_ExtractsRecoveredPagesWithRepairNote`,
`PdfDocumentExtractor_ExtractAsync_IntactDocument_RecordsNoRepairNote`,
`DocDownPdf_Extract_TruncatedPdf_ExtractsRecoveredPagesWithRepairNote`

The first two prove the parser raises a typed exception — a `PdfException` for a security handler it does not
implement, a `PdfPasswordException` for an AES-256 file, written by the parser's own writer under the standard
handler, whose user password is not empty — which the extractor keeps as the inner exception of its encryption
explanation. DocDown never supplies a password, so the parser's failed attempt with the empty password is the only
wrong-password case; no other is claimed. The third proves the parser opens a file of the same kind whose user password
is empty without one being supplied, so its page and text are extracted. The fourth proves an unencrypted document
whose catalog sits behind a stream filter the parser does not implement raises a `PdfUnsupportedFeatureException` with
the `filter.unsupported` code, not an `encryption` code, which the extractor keeps as the inner exception of an
explanation naming the filter. The fifth and seventh prove a two-page file cut off after its first page is repaired
with that page recovered and a page-tree issue recorded, which the extractor turns into a produced extraction of the
recovered page with a note quoting the issue, at the unit and system level; the sixth proves an intact file is not
reported as repaired. Evidence for `DocDown-OTS-PdfKitCore-ProtectedDocuments`.

#### Unrecoverable page tree

**Tests**: `PdfDocumentExtractor_ExtractAsync_MalformedDocument_PropagatesParserFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_UnrecoverablePageTree_PropagatesDamageFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_TruncatedBeforePageTree_PropagatesDamageFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_ZeroPageDocument_ReportsZeroCountInventoryWithoutThrowing`

DocDown rejects a document that opened with no page only when PdfKit.Core reports, as an `Error`-severity issue with a
stable code, that no page could be recovered, so each rejection is downstream evidence of that report. The first test
proves it for a file truncated after its header, which the parser repairs and whose page tree declares a page it cannot
recover; the second for an intact file, needing no repair, whose page tree declares two pages and lists none, so the
report does not depend on the repair; and the third for a file cut off before its page tree object, which the parser
repairs without finding any page tree. Each becomes an unreadable result naming the loss. The fourth proves the
distinction: a valid document that declares no pages carries no such report and is extracted with zero counts.
Evidence for `DocDown-OTS-PdfKitCore-UnrecoverablePages`.

#### The shipped package carries no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package carries `DemaConsulting.PdfKit.Core.dll` in each framework folder and nothing under
`runtimes/`. Evidence for `DocDown-OTS-PdfKitCore`.
