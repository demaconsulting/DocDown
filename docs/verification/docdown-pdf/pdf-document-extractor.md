## PdfDocumentExtractor Verification Design

This document describes the unit-level verification strategy for `PdfDocumentExtractor`, the backend
the engine selects and invokes for a PDF.

### Verification Approach

`PdfDocumentExtractor` is verified through unit tests in `PdfDocumentExtractorTests.cs` in
`DemaConsulting.DocDown.Pdf.Tests`, with method names beginning with `PdfDocumentExtractor_`.

The unit is driven directly, outside the engine, against a shared `RecordingSink` and a small
stand-in extraction context. That combination keeps the verification focused on what the extractor
itself reports: document information, environment facts, markdown content, notes, and content
features.

The parser is not mocked. The tests open real generated PDFs so page selection, metadata reading,
image delegation, and text delegation are exercised against genuine parser behavior.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: PDFs generated at test time by `PdfFixtures`; no committed binaries and no network
  access
- **Filesystem**: none for extraction scenarios; the self-test scenario uses a per-test
  `TempScratch` work folder
- **Mocking**: the sink and extraction context are test doubles; the parser and delegated units are
  real
- **Isolation**: each test constructs its own extractor, sink, and source document

### Acceptance Criteria

Per IEC 62304 Section 5.5.2, a `PdfDocumentExtractor` unit test run passes when the documented identity, display name,
supported format, and priority are stable; when the availability probe is cheap, side-effect free, non-throwing, and
always available for the managed backend; when document information and PDF document metadata are reported from the
source document; when the text of a CID font that names a predefined CJK CMap and has no ToUnicode map is extracted;
when parser and page-rendering environment facts are recorded; when a requested page range restricts both the extraction
and the reviewer comments reported from it; when reviewer annotations are reported as review comments located by page
and an annotation-free document reports none; when the content inventory reports factual zero counts for text-free or
page-less inputs, including zero hidden characters omitted, counts a scanned page as a page without a text layer rather
than in a note, and counts tables and list items; when PdfKit's issues are reported as one aggregated note per code for
the whole document, and a repaired document's issues only in its repair note; when parser faults, including a missing
password, propagate for Core to convert into unreadable results, naming encryption only for an encryption refusal and
naming the unsupported feature for any other, while a document whose user password is empty is extracted like an
unencrypted one; when a document from which PdfKit reports no page could be recovered, repaired or intact, propagates as
a damage fault naming the loss and describing PdfKit's issues by code, while a valid document declaring no pages is
extracted with zero counts; when a document PdfKit repaired with pages recovered is extracted with a note stating the
repair and describing the damage by PdfKit's issue codes, never its messages, a repaired document declaring no pages is
extracted with zero counts and a note stating the repair and that it declares no pages, and an intact document gets no
such note; when an unreadable information dictionary leaves the extraction produced with the metadata absent and a note;
and when the self-test cases report a passing parse round trip and a skipped page-rendering case. Any hidden parser
fault, invented count, silent partial extraction, quoted PdfKit message, or I/O performed by the availability probe is a
failure.

### Test Scenarios

#### Declared descriptor matches the supported contract

**Test**: `PdfDocumentExtractor_Descriptor_DeclaredProperties_MatchTheSupportedContract`

Proves the extractor's identity, display name, supported format, and priority match the documented
surface. Evidence for `DocDownPdf-PdfDocumentExtractor-DescribesSupportedContract`.

#### The text of a predefined-CMap CJK font is extracted

**Test**: `PdfDocumentExtractor_ExtractAsync_CjkPredefinedCMapFont_ExtractsText`

A page whose Japanese line is drawn with a CID font that names `UniJIS-UCS2-H` and has no ToUnicode map is extracted
with that text in the content, no replacement character, and no note, which is possible only when the predefined
CMaps were available before the page was read. Evidence for `DocDownPdf-PdfDocumentExtractor-ReadsPredefinedCMapText`,
`DocDown-OTS-PdfKitCjk`, and `DocDown-OTS-PdfKitCjk-PredefinedCMaps`.

#### The availability probe is unconditional, cheap, and side-effect free

**Test**: `PdfDocumentExtractor_ProbeAvailability_ManagedOnlyBackend_ReportsAvailableWithoutIo`

Proves repeated probes stay within budget, report the backend available, do not throw, and do not
report rendered-page support. Evidence for `DocDownPdf-PdfDocumentExtractor-ProbeIsCheapAndSafe`.

#### Document metadata is reported from the document

**Test**: `PdfDocumentExtractor_ExtractAsync_DocumentWithMetadata_ReportsTitleAuthorAndPageCount`

Proves the title, author, and page count recorded on the sink come from the source document.
Evidence for `DocDownPdf-PdfDocumentExtractor-ReportsDocumentInfo` and `DocDown-OTS-PdfKitCore-DocumentMetadata`.

#### Self-reported metadata is mapped with provenance

**Tests**: `PdfDocumentExtractor_ExtractAsync_DocumentWithMetadata_ReportsDocumentMetadata`,
`PdfDocumentExtractor_BuildDocumentMetadata_NoInformation_ReportsFieldsAbsent`

Prove the declared title and author reach the self-reported metadata attributed to the PDF document
information, and that a document with no information dictionary reports nothing and lists the interesting
fields as absent. Evidence for `DocDownPdf-PdfDocumentExtractor-ReportsDocumentMetadata`; the first is also evidence
for `DocDown-OTS-PdfKitCore-DocumentMetadata`.

#### PDF date strings are parsed to ISO-8601 UTC or omitted

**Tests**: `PdfDocumentExtractor_TryParsePdfDate_WellFormed_ParsesToIsoUtc` and
`PdfDocumentExtractor_TryParsePdfDate_Malformed_ReturnsFalse` (in `PdfDateParsingTests.cs`)

Prove well-formed PDF `D:` dates, including defaulted fields and UTC offsets, normalize to ISO-8601 UTC
and that malformed or impossible dates fail the parse so the metadata field is omitted rather than
guessed. Evidence for `DocDownPdf-PdfDocumentExtractor-ReportsDocumentMetadata`.

#### Parser and page-rendering environment facts are recorded

**Test**: `PdfDocumentExtractor_ExtractAsync_AnyDocument_ReportsEnvironmentFacts`

Proves the environment facts name the managed parser and state plainly that page rendering is not
provided by this extractor. Evidence for `DocDownPdf-PdfDocumentExtractor-ReportsEnvironmentFacts`.

#### A requested page range restricts the extraction

**Test**: `PdfDocumentExtractor_ExtractAsync_PageRange_ExtractsOnlyTheRequestedPages`

Proves only the requested pages appear in the content and the recorded part count matches the slice
actually extracted. Evidence for `DocDownPdf-PdfDocumentExtractor-HonorsPageRange`.

#### Reviewer annotations are reported as review comments located by page

**Test**: `PdfDocumentExtractor_ExtractAsync_AnnotatedDocument_ReportsReviewComments`

Proves every commentary annotation with non-blank text that the annotated fixture carries reaches
the sink through the review-comment channel, each located as `Page {n}`. The location wording is
asserted here, not at the annotation extractor, because this unit owns it. Evidence for
`DocDownPdf-PdfDocumentExtractor-ReportsReviewComments`.

#### A page range restricts reviewer comments along with the content

**Test**: `PdfDocumentExtractor_ExtractAsync_PageRange_RestrictsReviewComments`

Proves comments and content are driven from the same page selection, so a comment can never arrive
from a page the output does not contain. Evidence for
`DocDownPdf-PdfDocumentExtractor-ReportsReviewComments` and
`DocDownPdf-PdfDocumentExtractor-HonorsPageRange`.

#### A document with no annotations reports no review comments

**Test**: `PdfDocumentExtractor_ExtractAsync_DocumentWithoutAnnotations_ReportsNoReviewComments`

Proves nothing is reported for an uncommented document, which is what leaves Core with no reason to
write a review artifact. Evidence for `DocDownPdf-PdfDocumentExtractor-ReportsReviewComments`.

#### Text-free and page-less documents report zero-count inventory

**Tests**: `PdfDocumentExtractor_ExtractAsync_NoTextLayer_WritesImageBackedContentAndCountsPageWithoutTextLayer`,
`PdfDocumentExtractor_ExtractAsync_ZeroPageDocument_ReportsZeroCountInventoryWithoutThrowing`

Proves the extractor reports content-feature counts from the extraction walk itself, including zero
headings, paragraphs, tables, list items, and hidden characters omitted for a scanned page, which records no note and
is counted instead as one of the `pages without a text layer` with the detail `page 1; likely scanned, and DocDown
performs no OCR`, and all-zero counts, `hidden characters omitted` among them, for a zero-page document. Evidence for
`DocDownPdf-PdfDocumentExtractor-ReportsContentInventory`; the zero-page document is also evidence for
`DocDown-OTS-PdfKitCore-UnrecoverablePages`.

#### Tables and list items are inventoried

**Test**: `PdfDocumentExtractor_ExtractAsync_TablesAndLists_InventoriesTablesAndListItems`

Proves a document with one ruled table reports one table and no list item, a document with two ruled tables on one
page and a document with a ruled table on each of two pages each report two tables, and a document with two lists of
three items reports six list items and no table, under the Word backend's `tables` and `list items` labels. Evidence
for `DocDownPdf-PdfDocumentExtractor-ReportsContentInventory`.

#### PdfKit's issues are reported once, as aggregated notes

**Tests**: `PdfDocumentExtractor_ExtractAsync_RepeatedContentIssue_ReportsOneAggregatedNote`,
`PdfDocumentExtractor_ExtractAsync_RepairedDocument_LeavesItsIssuesToTheRepairNote`

Proves a page whose content uses an unknown operator 500 times yields the one note `The PDF reader reported 500
drawing operations it could not apply (content.unknown-operator) on page 1.`, and that a document PdfKit repaired
yields only the repair note, which already describes its issues. Evidence for
`DocDownPdf-PdfDocumentExtractor-ReportsParserIssues`, `DocDown-OTS-PdfKitCore-IssueModel`, and
`DocDown-OTS-PdfKitLayout-Issues`.

#### Comments and their authors are inventoried from a single annotation pass

**Test**: `PdfDocumentExtractor_ExtractAsync_AnnotatedDocument_InventoriesComments`

Proves an annotated document reports `comments` and `distinct comment authors` as looked-for content
features whose counts agree exactly with the review comments the same extraction reported. Reviewer
commentary leaves `content.md` entirely, so the inventory is the only place the summary says a PDF
carries any. Asserting the counts against the reported comments rather than against a literal is
what pins the single-pass arrangement: the annotations are read once and that one result feeds both
the inventory and the comments, so the two can never describe different walks of the same pages.
Evidence for `DocDownPdf-PdfDocumentExtractor-ReportsContentInventory`.

#### Parser faults propagate with their explanation intact

**Tests**: `PdfDocumentExtractor_ExtractAsync_MalformedDocument_PropagatesParserFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_EncryptedDocument_PropagatesParserFaultForCore`

Proves the extractor does not suppress parser faults before Core can convert them: the fault of a
document encrypted under a security handler the parser does not implement surfaces with an
explanation naming encryption and the parser's `PdfException` kept as
the inner exception, and a truncated document the parser repaired without recovering any page surfaces
as an `InvalidDataException` naming the damage and that no page could be recovered, describing the
parser's issues inside one sentence without doubled punctuation, rather than as an empty extraction. Evidence for
`DocDownPdf-PdfDocumentExtractor-MapsParserFailures`, `DocDown-OTS-PdfKitCore-ProtectedDocuments`, and
`DocDown-OTS-PdfKitCore-UnrecoverablePages`.

#### A document whose page tree yields no page surfaces as a damage fault

**Tests**: `PdfDocumentExtractor_ExtractAsync_UnrecoverablePageTree_PropagatesDamageFaultForCore`,
`PdfDocumentExtractor_ExtractAsync_TruncatedBeforePageTree_PropagatesDamageFaultForCore`

The first fixture is an intact file, needing no repair, whose page tree declares two pages and lists
only a string; PdfKit reports that no page could be recovered. The second is a file cut off where its
page tree object begins, which PdfKit repairs without finding any page tree and reports that no
page could be recovered, alongside that it cannot reach any page. Prove both surface as an
`InvalidDataException` naming the damage and that no
page could be recovered, rather than as an empty extraction: the first states that the page tree
declares 2 pages and describes PdfKit's issues by code, naming `pages.none-recoverable` in parentheses without
doubled punctuation, so the decision does not depend on the repair flag; the second states that the cross-reference
data was rebuilt and claims no declared count. Together with the zero-page scenario, which stays produced with zero
counts, they prove the extractor follows PdfKit's own page-loss report. Evidence for
`DocDownPdf-PdfDocumentExtractor-MapsParserFailures` and `DocDown-OTS-PdfKitCore-UnrecoverablePages`; the first is
also evidence for `DocDownPdf-PdfDocumentExtractor-DescribesDamageByCode`.

#### A password-protected document surfaces as an encryption fault

**Test**: `PdfDocumentExtractor_ExtractAsync_PasswordProtectedDocument_PropagatesEncryptionFaultForCore`

The fixture is written by PdfKit's own writer with AES-256 encryption under the standard security
handler, which PdfKit implements, and a user password the extractor does not have. Proves PdfKit's
`PdfPasswordException` is wrapped in an `InvalidDataException` whose message names encryption, with
the parser's exception kept as the inner exception. There is no separate wrong-password scenario:
DocDown never supplies a password, so PdfKit's failed attempt with the empty password is the only way
a password can be wrong, and it is this scenario. Evidence for
`DocDownPdf-PdfDocumentExtractor-MapsParserFailures` and `DocDown-OTS-PdfKitCore-ProtectedDocuments`.

#### A document whose user password is empty is extracted

**Test**: `PdfDocumentExtractor_ExtractAsync_EmptyUserPasswordDocument_ExtractsContent`

The fixture is written by PdfKit's own writer with AES-256 encryption, an empty user password, and an
owner password. PdfKit opens such a document with the empty password itself. Proves the extraction is
produced with its one page reported and its text written, and that no note mentions encryption.
Evidence for `DocDownPdf-PdfDocumentExtractor-ExtractsEmptyUserPasswordDocument` and
`DocDown-OTS-PdfKitCore-EmptyUserPassword`.

#### An unsupported feature other than encryption is named, not called encryption

**Test**: `PdfDocumentExtractor_ExtractAsync_UnsupportedFeatureDocument_PropagatesFeatureFaultForCore`

The fixture is unencrypted; its catalog sits in an object stream compressed with `/UnknownDecode`,
which PdfKit refuses with a `PdfUnsupportedFeatureException` carrying the `filter.unsupported` code —
the same exception type it uses for an unsupported security handler. Proves the fault surfaces as an
`InvalidDataException` whose message says the feature is not supported and names the filter and
PdfKit's code, does not mention encryption, and keeps PdfKit's exception as the inner exception.
Evidence for `DocDownPdf-PdfDocumentExtractor-MapsParserFailures` and `DocDown-OTS-PdfKitCore-ProtectedDocuments`.

#### A repaired document is extracted from its recovered pages with a note

**Tests**: `PdfDocumentExtractor_ExtractAsync_RepairedDocumentWithPages_ExtractsRecoveredPagesWithRepairNote`,
`PdfDocumentExtractor_ExtractAsync_IntactDocument_RecordsNoRepairNote`

The first fixture is a two-page document cut off after its first page. Proves the outcome is
`Produced`, the reported page count is the one recovered page, its text is written and the lost
page's is not, and one note says the document was damaged and repaired, that one page was recovered,
and describes the page-tree damage in parentheses by PdfKit's issue code and a fixed phrase; it also proves the note
names the code of an issue PdfKit recorded and contains none of PdfKit's messages. The second proves an intact
document records no repair note. Evidence for `DocDownPdf-PdfDocumentExtractor-NotesRepairedDocument` and
`DocDown-OTS-PdfKitCore-ProtectedDocuments`; the first is also evidence for
`DocDownPdf-PdfDocumentExtractor-DescribesDamageByCode` and `DocDown-OTS-PdfKitCore-IssueModel`.

#### A repaired document that declares no pages is extracted with zero counts and a note

**Test**: `PdfDocumentExtractor_ExtractAsync_RepairedZeroPageDocument_ReportsZeroCountsWithRepairNote`

The fixture's page tree is valid and empty, but the file is cut where its cross-reference table
begins, so PdfKit must rebuild its structure; it records the repair and no page loss. Proves the
outcome is `Produced` with a page count of zero, no page marker in the content, and every content
feature counted zero, and that the one note says the document was damaged and had to be repaired and
declares no pages, without counting recovered pages or saying content is not included. Evidence for
`DocDownPdf-PdfDocumentExtractor-NotesRepairedEmptyDocument`, `DocDown-OTS-PdfKitCore-ProtectedDocuments`, and
`DocDown-OTS-PdfKitCore-UnrecoverablePages`.

#### An unreadable information dictionary costs only the metadata

**Test**: `PdfDocumentExtractor_ExtractAsync_UnreadableInformation_ReportsMetadataAbsentWithNote`

The fixture's `/Info` dictionary is cut off mid-entry. Proves the outcome is `Produced` with the
page's text written, no title or author is reported, the metadata lists title, author, subject, and
keywords as absent, and one note says the information dictionary could not be read. Evidence for
`DocDownPdf-PdfDocumentExtractor-ContainsUnreadableInformation` and `DocDown-OTS-PdfKitCore-DocumentMetadata`.

#### Self-test cases run and report honestly

**Test**: `PdfDocumentExtractor_GetSelfTestCases_DeployedBackend_ReturnsParseAndRenderingCases`

Proves the extractor contributes both documented self-test cases and that the page-rendering case is
reported as skipped rather than as failed. Evidence for
`DocDownPdf-PdfDocumentExtractor-ContributesSelfTests`.

#### A null context is rejected

**Test**: `PdfDocumentExtractor_ExtractAsync_NullContext_ThrowsArgumentNullException`

Proves the extraction context is mandatory. This scenario verifies argument validation only and is evidence for no
requirement.
