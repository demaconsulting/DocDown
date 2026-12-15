## PdfKit.Core Verification

This document provides the verification evidence for the PdfKit.Core OTS software item. Requirements
for this OTS item are defined in the PdfKit.Core OTS Software Requirements document.

### Required Functionality

PdfKit.Core is the managed PDF parser `DemaConsulting.DocDown.Pdf` is built on and that
`DemaConsulting.DocDown.Pdf.Rendering` opens documents with. It must parse PDF documents and give access to their
pages without native binaries; list the images each page draws, image XObjects and inline images alike, with their
dimensions, filters, and stored data; read annotations with their subtype, contents, and author while reporting
unreadable entries rather than failing; expose the document information dictionary and page count and signal a
dictionary it cannot load; and signal an encrypted document it cannot open, a feature it does not support (with a code
that tells the two apart), and a repair it had to make, rather than returning corrupt content silently.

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
PdfKit.Core's own writer, or assembled object by object where the writer has no typed builder for a case or the case
needs exact or deliberately broken syntax (encryption, an unsupported object-stream filter, review annotations,
inline and JPEG 2000 images, JBIG2, a truncated file, a broken information dictionary) — so the evidence depends on no
committed binary and no network access.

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
`PdfImageExtractor_Extract_UnsupportedJpeg_WritesOriginalBytesWithNote`,
`PdfImageExtractor_Extract_FlateWrappedUnsupportedJpeg_WritesUnwrappedJpegWithNote`,
`PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt`,
`PdfImageExtractor_Extract_InlineImage_ListsAndDecodesToPng`

Together these prove the parser lists every drawn image with its declared dimensions (8 by 8) and its filter chain;
that the stored JPEG bytes it exposes for the fallback are byte-identical to the embedded CMYK JPEG, including after it
undoes a Flate layer in front of the JPEG; that an image with an encoding nothing can decode (JBIG2) is still listed —
two found, one written — rather than dropped; and that an inline image written in the content stream (`BI` ... `ID` ...
`EI`) is listed and its samples delivered, decoding to the known checkerboard. Evidence for
`DocDown-OTS-PdfKitCore-ImageListing`.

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
`PdfDocumentExtractor_ExtractAsync_MalformedDocument_PropagatesParserFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_RepairedDocumentWithPages_ExtractsRecoveredPagesWithRepairNote`,
`PdfDocumentExtractor_ExtractAsync_IntactDocument_RecordsNoRepairNote`,
`DocDownPdf_Extract_TruncatedPdf_ExtractsRecoveredPagesWithRepairNote`

The first two prove the parser raises a typed exception — a `PdfException` for a security handler it does not
implement, a `PdfPasswordException` for the standard handler with an unknown password — which the extractor keeps as
the inner exception of its encryption explanation. The third proves an unencrypted document whose catalog sits behind
a stream filter the parser does not implement raises a `PdfUnsupportedFeatureException` with the `filter.unsupported`
code, not an `encryption` code, which the extractor keeps as the inner exception of an explanation naming the filter.
The fourth proves a truncated file with no recoverable page is reported as repaired with no page, which the extractor
turns into an unreadable result. The fifth and seventh prove a
two-page file cut off after its first page is repaired with that page recovered and a page-tree issue recorded, which
the extractor turns into a produced extraction of the recovered page with a note quoting the issue, at the unit and
system level; the sixth proves an intact file is not reported as repaired. Evidence for
`DocDown-OTS-PdfKitCore-ProtectedDocuments`.

#### The shipped package carries no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package carries `DemaConsulting.PdfKit.Core.dll` in each framework folder and nothing under
`runtimes/`. Evidence for `DocDown-OTS-PdfKitCore`.
