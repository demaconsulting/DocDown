## PdfKit.Core Verification

This document provides the verification evidence for the PdfKit.Core OTS software item. Requirements
for this OTS item are defined in the PdfKit.Core OTS Software Requirements document.

### Required Functionality

PdfKit.Core is the managed PDF parser `DemaConsulting.DocDown.Pdf` is built on and that
`DemaConsulting.DocDown.Pdf.Rendering` opens documents with. It must parse PDF documents and give access to their
pages without native binaries, list the images each page draws with their dimensions, filters, and stored data,
read annotations with their subtype, contents, and author while reporting unreadable entries rather than failing,
expose the document information dictionary and page count, and signal an encrypted document it cannot open or a
repair it had to make rather than returning corrupt content silently.

### Verification Approach

**PdfKit.Core is verified by transitive evidence from the `DemaConsulting.DocDown.Pdf` and
`DemaConsulting.DocDown.Pdf.Rendering` test suites.** This is a deliberate choice rather than an omission. Per the
software-items standard, a dedicated OTS test project is required only *if no other verification evidence is
available*. That is not the case here: PdfKit.Core is a runtime library on the critical path of every PDF
extraction, and the tests named below each parse a real PDF end to end, on both target frameworks, across the CI
operating-system matrix. A dedicated `test/OtsSoftwareTests/` project would re-test the same library paths against
synthetic inputs at one remove from the behavior that matters, so none is created.

Tests that execute none of the parser's code are deliberately **not** claimed: the
`PdfDocDownBuilderExtensions_*` registration tests and the public-surface reflection test. The
`DocDownPdf_Package_BuildOutput_ContainsNoNativeAssets` packaging test is evidence of how the parser is packaged,
not of its behavior, and is cited for the System.Numerics.Tensors item rather than here.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf` and `DemaConsulting.DocDown.Pdf.Rendering`
test runs: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0, across the CI operating-system matrix. Every
fixture is a PDF generated at test time — by PdfKit.Core's own writer, or assembled object by object where the
writer cannot express a case (encryption, review annotations, JPEG 2000, JBIG2) — so the evidence depends on no
committed binary and no network access.

### Test Scenarios

#### Parsing and page access

**Tests**: `DocDownPdf_Extract_SimpleTextPdf_ProducesContractLayout`,
`PageRenderer_GetPageCount_MultiPageDocument_ReturnsPageCount`

The first proves the parser opens a document and delivers its pages to a full extraction. The second proves the
rendering package's page count, read from PdfKit.Core, matches the document. Evidence for `DocDown-OTS-PdfKitCore`.

#### Image listing

**Tests**: `PdfImageExtractor_AddImage_DctImage_SetsPassthroughTransformHint`,
`PdfImageExtractor_AddImage_AnyImage_PopulatesHintProvenanceFields`,
`PdfImageExtractor_Extract_UnsupportedJpeg_WritesOriginalBytesWithNote`,
`PdfImageExtractor_Extract_UndecodableEncoding_ReportsPlainNoteAndWritesNothingForIt`

Together these prove the parser lists every drawn image with its declared dimensions (8 by 8) and its filter, that
the stored JPEG bytes it exposes for the fallback are byte-identical to the embedded CMYK JPEG, and that an image
with an encoding nothing can decode (JBIG2) is still listed — two found, one written — rather than dropped. Evidence
for `DocDown-OTS-PdfKitCore-ImageListing`.

#### Annotations

**Tests**: `PdfAnnotationExtractor_Extract_NamedAnnotation_ReportsBodyAuthorAndPage`,
`PdfAnnotationExtractor_Extract_HexadecimalAuthorString_ReportsDecodedAuthor`,
`PdfAnnotationExtractor_Extract_LinkAnnotationWithContent_IsExcludedByType`,
`PdfAnnotationExtractor_Extract_DamagedAnnotationReference_KeepsOtherPagesComments`,
`PdfAnnotationExtractor_Extract_UnreadableAnnotation_RecordsNoteNamingPage`

These prove the parser reports each annotation's contents, its author from a literal or a hexadecimal `/T` string,
and its subtype (so a `Link` can be excluded by type), and that a dangling annotation reference or a malformed
rectangle is reported as an issue rather than thrown, so only the damaged page is named in a note. Evidence for
`DocDown-OTS-PdfKitCore-Annotations`.

#### Document information and page count

**Tests**: `PdfDocumentExtractor_ExtractAsync_DocumentWithMetadata_ReportsTitleAuthorAndPageCount`,
`PdfDocumentExtractor_ExtractAsync_DocumentWithMetadata_ReportsDocumentMetadata`,
`DocDownPdf_Extract_MultiPagePdf_ReportsPageCountAndAllText`

A title, author, other declared properties, and page count that match what the fixture declared are direct
evidence the parser exposed them. Evidence for `DocDown-OTS-PdfKitCore-DocumentMetadata`.

#### Protected and damaged documents are signaled

**Tests**: `PdfDocumentExtractor_ExtractAsync_EncryptedDocument_PropagatesParserFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_MalformedDocument_PropagatesParserFaultForCore`

The first proves the parser raises a typed `PdfException` for a document behind a security handler it does not
implement; the extractor's explanation keeps it as the inner exception. The second proves a truncated file is
reported as repaired with no recoverable page, which the extractor turns into an unreadable result rather than an
empty extraction. Evidence for `DocDown-OTS-PdfKitCore-ProtectedDocuments`.
