## PdfDocumentExtractor

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

### Purpose

`PdfDocumentExtractor` orchestrates one PDF extraction. It reports the managed parser context,
buffers and opens the document, selects the pages to read, reports document information and PDF
document metadata, delegates image and text work, writes content-inventory counts, reports the
reviewer commentary the selected pages carry, and returns `ExtractionOutcome.Produced` when the
extraction completes normally.

It does not judge the document. Ordinary absences, such as a scanned page with no glyphs or a PDF
with no pages, are reported as factual counts rather than as failure-oriented machinery.

### Data Model

`PdfDocumentExtractor` is a `public sealed class` implementing `IDocumentExtractor` and
`ISelfValidating`. It holds no per-extraction state, so one registered instance can safely serve
concurrent extractions.

- **`Id`** (`string`) - `pdf`, the stable backend key used by selection and reporting.
- **`DisplayName`** (`string`) - `PDF (PdfKit)`, shown in summaries and backend listings.
- **`SupportedFormats`** - the PDF format only.
- **`Priority`** (`int`) - `0`, the neutral rank for this backend.
- **`InterestingPdfFields`** (`string[]`, private static readonly) - the document-information fields
  mapped into `metadata.json` when present or recorded as absent when blank.
- **`PdfInfoFields`** (`internal sealed record`) - the title, author, subject, keywords, creator,
  producer, and raw creation and modification date strings, as read from the document; `null` in
  place of the record when the information dictionary cannot be read.
- **`MaxDescribedIssueCodes`** (private `const int`, 5) - bounds how many PdfKit issue codes a
  damaged-document message or repair note describes; the number of further codes is stated.

The instance is immutable after construction. All run-specific facts live in local variables inside
`ExtractAsync`.

### Key Methods

- **`ExtractorAvailability ProbeAvailability()`** - returns
  `ExtractorAvailability.Available()` unconditionally. Precondition: none. Postcondition: performs
  no I/O, does not open the document, does not throw, and reports no rendered-page support.
- **`ValueTask<ExtractionOutcome> ExtractAsync(DocumentSource source, IExtractionContext context)`**
  - registers the predefined CJK CMaps (`RegisterCjkCMaps`), reports environment facts, buffers the source, opens the
  PDF through `OpenDocument`, selects the requested pages,
  reports document information and document metadata, runs the layout analysis
  (`PdfTextExtractor.Analyze`) and collects the figure text (`PdfTextExtractor.CollectFigureText`)
  before image extraction, so each image can be described by its figure's caption, then extracts images
  and renders the text, writes the markdown, reports the content inventory, reports the reviewer
  comments the selected pages carry, reports PdfKit's issues through `ReportIssueNotes`, records the
  repair note through `ReportRepairNote` as its last step (PdfKit can discover damage while content is
  read), and returns `ExtractionOutcome.Produced`. Preconditions: both arguments
  non-null. Postcondition: every output artifact is routed through the sink.
- **`IEnumerable<SelfTestCase> GetSelfTestCases()`** - returns two cheap-to-enumerate cases: a
  parse round trip that opens the embedded probe document with PdfKit and passes when its first page
  has at least one letter, and a page-rendering case that reports a skipped result with an
  explanation.
- **`OpenDocument`** (internal static) - opens the buffered bytes with `PdfKit.PdfDocument.Open`,
  which tries the empty password itself and repairs damaged structure where it can. A
  `PdfPasswordException`, or a `PdfUnsupportedFeatureException` whose `Code` is in PdfKit's
  `encryption` family (an unsupported security handler, algorithm version, or crypt filter method),
  is rethrown as an `InvalidDataException` whose message begins "The PDF is encrypted and could not
  be opened", with the parser's exception as the inner exception, so the explanation always names
  encryption. Any other `PdfUnsupportedFeatureException` (for example `filter.unsupported` for a
  stream filter PdfKit cannot decode) is rethrown as an `InvalidDataException` whose message begins
  "The PDF uses a feature the PDF reader does not support" and names the exception's `Feature` and
  `Code`, again with the parser's exception as the inner exception, so such a document is never
  reported as encrypted. A
  document that opens with no page and carries PdfKit's own report that no page could be recovered
  (`IsPageLoss`: an `Error`-severity issue coded `pages.none-recoverable`, which PdfKit records whether
  the page tree declared or listed pages none of which could be recovered or could not be read at
  all) is disposed and rejected with an `InvalidDataException` built
  by `DescribePageLoss`, so a truncated or broken file is unreadable rather than an empty extraction,
  whether or not PdfKit had to repair it. A valid document that declares no pages carries no such
  issue and is extracted with zero counts, and so is a file PdfKit had to repair that declares no
  pages and reports none lost, with the repair note, because nothing was declared or lost; a document
  with at least one page is returned and
  extracted as far as it was recovered, with the note `ReportRepairNote` records when it was
  repaired. A `PdfFormatException` propagates unchanged.
- **`IsPageLoss`** (private) - true for an `Error`-severity `PdfIssue` whose `Code` is
  `PdfErrorCodes.PagesNoneRecoverable`. PdfKit records this one code whenever no page could be
  recovered from a document that is not empty on purpose, including a file cut off before its page
  tree object, which loses the tree itself and has no declared count; PdfKit then records
  `page.access-failure` alongside it. The stable code, never the message prose, identifies the issue.
- **`DescribePageLoss`** (private) - the explanation for such a document, built before it is
  disposed: `The PDF is damaged: {its page tree declares N page(s), but }no page could be recovered
  from it{, even after its cross-reference data was rebuilt}{ (PdfKit's issues, by code)}.` The declared-count
  clause appears only when `DeclaredPageCount` is greater than zero, so the reader can tell pages were
  lost rather than that the document was empty; the rebuilt clause appears only when `IsRepaired`.
- **`ReportRepairNote`** (private) - when PdfKit reports `IsRepaired`, records one plain note: the PDF
  is damaged and had to be repaired to be read; then, for a document with pages, the number of pages
  recovered ("1 page was recovered" or "N pages were recovered") and that content the repair could not
  recover is not included, or, for a document with no page, that it declares no pages, so there was no
  page content to recover; and PdfKit's issues described by code in parentheses. A repaired document reaching
  this method with no page declares none, because `OpenDocument` has already rejected one that lost
  every page, so its note never counts zero recovered pages. The extraction stays `Produced`, because
  the recovered content is real. Nothing is recorded for an intact document.
- **`DescribeIssues`** (private) - describes `PdfDocument.Issues` for the failure message and the repair
  note through `PdfIssueNotes.DescribeByCode`: one fixed phrase per PdfKit code with its count and the code
  in parentheses (`1 defect in the document's page tree (pages.none-recoverable)`), bounded to
  `MaxDescribedIssueCodes` (five) codes with the number of further codes stated; empty when PdfKit recorded
  none. PdfKit's messages are never quoted, because a message can echo bytes of the damaged document,
  including text a reader never sees.
- **`RegisterCjkCMaps`** (private) - calls `PdfKitCjk.Register()` so a CID font that names a predefined CJK CMap
  and has no ToUnicode map is decoded. `PdfKit.Core` would otherwise load the add-on by reflection the first time it
  needs a predefined CMap, which a trimmed, single-file, or ahead-of-time compiled host can defeat; PdfKit documents a
  repeated registration as harmless, so it is called at the start of every extraction and of the parse self-test,
  with no once-only guard.
- **`ReadSourceAsync`** (private) - buffers the source into memory so stream-backed and file-backed
  sources behave the same way to the parser.
- **`SelectPages`** (private) - filters the document's pages by the requested inclusive page range
  (page number = `PdfPage.Index + 1`). A range wider than the document yields the pages that exist.
- **`ReadInfo`** (private) - reads the document-information fields into a `PdfInfoFields` record free
  of PdfKit types: the text fields from `PdfDocument.Info`, and the raw `CreationDate` and `ModDate`
  strings from its dictionary, so `TryParsePdfDate` keeps deciding which dates are reported. When
  PdfKit cannot load the information dictionary (`PdfFormatException`), it records a plain note
  quoting the reason and returns `null`, so the title, author, and every other declared property are
  reported as absent and the extraction continues.
- **`ReportDocumentInfo`** (private) - records title, author, total page count, and selected part
  count. Blank metadata values are normalized to absent rather than reported as empty strings.
- **`BuildDocumentMetadata`** (internal static) - maps the `PdfInfoFields` read from the PDF document-information
  dictionary to the `DocumentMetadata` written to `metadata.json`, with provenance
  `MetadataProvenance.PdfDocumentInformation`. Populated `title`, `author`, `subject`, `keywords`, `creator`, and
  `producer` values are recorded trimmed; `created` and `modified` are recorded as ISO-8601 UTC. Of the
  `InterestingPdfFields`, those that produced no populated field are listed as absent. A missing information dictionary
  yields no fields and all four interesting fields absent. Pure and side-effect free; it is internal so unit tests can
  reach it directly.
- **`TryParsePdfDate`** (internal static) - parses a PDF `D:` date string (optional `D:` prefix) into
  `yyyy-MM-ddTHH:mm:ssZ`. Only the four-digit year is mandatory; month and day default to 1 and
  time fields to 0. An optional trailing `Z` or signed `+`/`-` offset (hours with optional minutes)
  is applied to convert to UTC. A present but non-numeric or half field, an unexpected offset
  character, an out-of-range offset, or an impossible date fails the parse so the date field is
  omitted rather than guessed. Pure.
- **`ReportIssueNotes`** (private) - passes PdfKit's issues to `PdfIssueNotes.Report`: the layout
  analysis's issues (every analyzed page and the document's structure), and the issues
  `PdfDocument.Issues` recorded while opening the document unless the document was repaired, because
  the repair note already describes those; an issue both sources hold is passed once. The context it
  supplies names the pages the truncation note covers and whether the unreadable-information note was
  recorded, so `PdfIssueNotes` reports neither again.
- **`ReportContentFeatures`** (private) - records the `pages`, `headings`, `paragraphs`, `tables`, `list items`, and,
  when honestly known, `inline images` content features from the same extraction pass that produced the markdown and
  images, together with `comments` and `distinct comment authors` counted from the annotations already read. Reviewer
  commentary leaves `content.md` entirely for `review-comments.md`, so the inventory is the only place the summary says
  a PDF carries any at all; both counts are declared looked for, so a zero still states that the extraction inspected
  them. The vocabulary matches what the Word, Excel, and PowerPoint backends report; `tables` and `list items` use the
  Word backend's labels and, like Word's, are not declared looked for, so a zero stays out of the summary. After the
  list items come the text extractor's `PageFeatures`: `hidden characters omitted` (always, zero included), and, when
  not zero, `page decoration blocks omitted`, `pages without a text layer`, `pages with OCR-layer text`, and
  `private-use characters`, each with a short detail naming the pages, as the Word backend reports a skipped table of
  contents. They are counts rather than notes because each records something DocDown did on purpose or a fact about a
  page, not a step it could not complete. No change to the serialized shape is involved: the inventory is an open
  list of label, count, and detail.
- **`ReportReviewComments`** (private) - reports each remark `PdfAnnotationExtractor` read through
  `IExtractionSink.ReportReviewComment`, formatting its
  location as `Page {n}`. The location wording lives here rather than in the annotation extractor
  because how a comment's position is phrased is a presentation decision; for a PDF the honest unit
  of position is the page, since an annotation's rectangle locates it on the sheet rather than within
  the prose. Driving comments and content from the same page selection is what makes it impossible
  for a comment to arrive from a page the output does not contain. `ExtractAsync` calls
  `PdfAnnotationExtractor.Extract` **once**, before the inventory, and passes that one result to
  both this method and `ReportContentFeatures`, so the counts and the reported comments can never
  describe two different walks of the same pages.

### Error Handling

Null `source` or `context` arguments are rejected with `ArgumentNullException` as caller errors.
Parser faults, including encrypted documents that require a password or use a security handler
PdfKit does not support, documents that need another unsupported feature, and malformed documents,
propagate for Core to convert into `ExtractionOutcome.Unreadable` with the standard layout still
written; an encrypted document that opens with the empty user password raises no fault and is
extracted like any other. `OpenDocument`
only rewords encryption and unsupported-feature faults and turns a document from which PdfKit reports
no page could be recovered into one. Two defects are handled
locally rather than propagated, each with a plain note: a repaired document that yielded pages or
declares none (`ReportRepairNote`), and an information dictionary PdfKit cannot load (`ReadInfo`), which costs
only the metadata.
`OperationCanceledException` also propagates, as the contract requires.

The self-test cases are the exception to the throw-through rule. Each case converts faults into a
`SelfTestResult` because a self-test is a health signal, not an extraction call.

### Dependencies

- **PdfImageExtractor**, **PdfTextExtractor**, **PdfAnnotationExtractor**, and **PdfIssueNotes** - the
  delegated unit work.
- **PdfKit.Layout** (OTS) - `PdfLayoutDocument`, the analysis whose issues are reported.
- **PdfKit.CJK** (OTS) - `PdfKitCjk.Register()`, the explicit registration of the predefined CJK CMaps.
- **PdfKit.Core** (OTS) - document opening and repair, page access, the PDF document-information
  dictionary, the parser exceptions, and the raw-letter text extraction the self-test uses.
- **DemaConsulting.DocDown.Core** - `IDocumentExtractor`, `ISelfValidating`, `IExtractionContext`,
  `IExtractionSink`, `DocumentInfo`, `DocumentMetadata`, `ContentFeature`, `DocumentComment`, and
  `PageRange`.

### Callers

The DocDown engine resolves and invokes this unit after selection. `PdfDocDownBuilderExtensions`
registers it with a `DocDownBuilder`. See *PdfDocDownBuilderExtensions Design*.
