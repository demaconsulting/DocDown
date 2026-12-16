## PdfAnnotationExtractor Verification Design

This document describes the unit-level verification strategy for `PdfAnnotationExtractor`, which
reads the reviewer commentary a PDF carries as annotations and returns each remark's author, text,
and page.

### Verification Approach

`PdfAnnotationExtractor` is verified through unit tests in `PdfAnnotationExtractorTests.cs` in
`DemaConsulting.DocDown.Pdf.Tests`, with method names beginning with `PdfAnnotationExtractor_`.

The unit is driven directly against pages opened from generated fixtures, so the inclusion decision
is inspected where it is made rather than inferred from the rendered `review-comments.md`. The
inclusion rule has two independent halves — the annotation-type list and the requirement that an
annotation carry text — and neither subsumes the other, so the scenarios isolate them: a `Link` that
carries text is excluded by type alone, and a `Highlight` with no text is excluded by content alone
while a `Highlight` with text is kept.

The parser is not mocked. The behavior under test depends on real annotation dictionaries and on how
PdfKit decodes a PDF string, so the tests exercise the actual parser output the production code
consumes. That matters most for the author lookup, where accepting both a literal and a hexadecimal
string is only meaningfully proved against values the parser really decoded.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: pages from PDFs generated at test time by `PdfFixtures`, including a two-page
  annotated document and a document whose annotation reference is damaged
- **Filesystem**: none; the fixtures are assembled in memory and the sink records in memory
- **Mocking**: the sink is a test double; the parser is real
- **Isolation**: each test opens its own document and constructs its own sink

The well-formed annotated fixtures (the two-page annotated document, the duplicating popup, and the
padded remark) are written by PdfKit's typed review-annotation builders, as a real producer writes
them, with fixed names and creation dates so their bytes are stable. The few entries those builders do
not write — a hexadecimal author string, a link's author, and a popup's copy of its parent's text —
are set on the written annotation's dictionary. The damaged fixtures (a dangling annotation reference,
a damaged entry beside a readable note, and a raw malformed dictionary) are assembled byte by byte,
because PdfKit's writer does not produce deliberately broken syntax. No binary PDF is committed, so
the exact content of every annotation is readable in the same file the assertions live beside.

### Acceptance Criteria

Per IEC 62304 Section 5.5.2, a `PdfAnnotationExtractor` unit test run passes when a commentary
annotation's text, author, and 1-based page all reach the result; when an author recorded as a
hexadecimal string is decoded to the same text a literal string would give; when an annotation that
records no author yields no author rather than a placeholder; when an annotation whose type is
outside the documented commentary list is excluded even though it carries text; when an annotation
inside that list is excluded if its text is empty and included if it is not; when comments arrive in
page order; when a document carrying no annotations yields neither comments nor a note; when damage
to one page's annotation structures costs only the damaged annotation, so readable comments on the
same and other pages are kept; when a damaged annotation that could carry a comment is named in a
note saying comments may be missing, while a damaged annotation of a type that carries none is named
in a note saying no comment was affected; and when null arguments are rejected. Any fabricated
author, any comment emitted for an excluded type, any empty comment, any misattributed page, and any
note claiming a lost comment for a damaged link is a failure.

### Test Scenarios

#### A commentary annotation's text, author, and page are reported

**Test**: `PdfAnnotationExtractor_Extract_NamedAnnotation_ReportsBodyAuthorAndPage`

Proves a named sticky note arrives with its remark verbatim, attributed to the person who wrote it
and the page it sits on. Evidence for `DocDownPdf-PdfAnnotationExtractor-ExtractsAnnotationText`,
`DocDownPdf-PdfAnnotationExtractor-ResolvesAuthor`, and
`DocDownPdf-PdfAnnotationExtractor-ReportsPageNumber`.

#### A padded body is reported verbatim rather than trimmed

**Test**: `PdfAnnotationExtractor_Extract_PaddedBody_ReportsBodyVerbatim`

Proves a remark's leading and trailing spaces survive into the result unchanged: the blankness check
rejects a whitespace-only body without trimming a body that is merely padded, so `manifest.json`
carries the text exactly as the document records it, the same promise every other backend keeps.
Evidence for `DocDownPdf-PdfAnnotationExtractor-ExtractsAnnotationText`.

#### An annotation with no author yields no author

**Test**: `PdfAnnotationExtractor_Extract_AnnotationWithoutTitleEntry_ReportsNullAuthor`

Proves an annotation carrying no `/T` entry keeps its remark but invents no name for its writer.
Evidence for `DocDownPdf-PdfAnnotationExtractor-ReportsAbsentAuthorAsUnattributed`.

#### A hexadecimal author string is decoded

**Test**: `PdfAnnotationExtractor_Extract_HexadecimalAuthorString_ReportsDecodedAuthor`

Proves an author stored as a hexadecimal string is read as text rather than rendered as its digits
or dropped. Evidence for `DocDownPdf-PdfAnnotationExtractor-ResolvesAuthor`.

#### A non-commentary annotation is excluded despite carrying text

**Test**: `PdfAnnotationExtractor_Extract_LinkAnnotationWithContent_IsExcludedByType`

Proves a `Link` whose text would pass the content rule is still excluded, so its absence can only be
explained by the type decision. Evidence for
`DocDownPdf-PdfAnnotationExtractor-AppliesCommentaryTypeList`.

#### A markup annotation is excluded when blank and included when it carries a remark

**Tests**: `PdfAnnotationExtractor_Extract_HighlightWithoutContent_IsExcluded`,
`PdfAnnotationExtractor_Extract_HighlightWithContent_IsIncluded`

Prove the content rule, not the type, decides between two annotations of the same included type.
Evidence for `DocDownPdf-PdfAnnotationExtractor-SkipsEmptyAnnotations` and
`DocDownPdf-PdfAnnotationExtractor-AppliesCommentaryTypeList`.

#### An empty popup does not duplicate its parent's remark

**Test**: `PdfAnnotationExtractor_Extract_EmptyPopup_IsExcluded`

Proves a popup window carrying no text of its own contributes no comment, which is what keeps a
reader's remark from appearing twice. Evidence for
`DocDownPdf-PdfAnnotationExtractor-SkipsEmptyAnnotations`.

#### A popup repeating its parent's text produces both entries

**Test**: `PdfAnnotationExtractor_Extract_PopupDuplicatingParent_ReportsBothEntries`

Characterizes the stated limit of the blankness rule: a `Popup` whose `/Contents` repeats its
parent's text is not blank, so both entries are reported and the remark appears twice. The rule
removes the common duplicate — producers overwhelmingly leave the popup's text empty — and does not
attempt to recognize a repeated one, because comparing bodies across annotations would silently drop
a reviewer's genuine second remark that happened to say the same thing. Pinning the behavior here
makes the boundary a decided one rather than an untested corner, and makes any future change to it
visible. Evidence for `DocDownPdf-PdfAnnotationExtractor-SkipsEmptyAnnotations`.

#### Comments are attributed to the right page

**Test**: `PdfAnnotationExtractor_Extract_MultiPageDocument_AttributesCommentsToTheirPages`

Proves the second page's remark is reported against page two and no other. Evidence for
`DocDownPdf-PdfAnnotationExtractor-ReportsPageNumber`.

#### Comments arrive in document order

**Test**: `PdfAnnotationExtractor_Extract_MultiPageDocument_PreservesDocumentOrder`

Proves page numbers never decrease as the results are walked, so the review artifact reads as a
journey through the document. Evidence for
`DocDownPdf-PdfAnnotationExtractor-PreservesDocumentOrder`.

#### A document with no annotations reports nothing at all

**Tests**: `PdfAnnotationExtractor_Extract_DocumentWithoutAnnotations_ReportsNothing`,
`PdfAnnotationExtractor_Extract_ReadableAnnotations_RaisesNoNote`

Prove an uncommented document yields no comments and, crucially, no note, because an ordinary
absence is not an incomplete step. Evidence for
`DocDownPdf-PdfAnnotationExtractor-ReportsNothingWhenAbsent`.

#### Damage to one page's annotations costs only that page

**Test**: `PdfAnnotationExtractor_Extract_DamagedAnnotationReference_KeepsOtherPagesComments`

Proves a page whose `/Annots` entry points at a non-existent object does not cost the reader the
comments on other pages, nor the document's text, and that the damaged page — and only that page — is
named in the note, because PdfKit reports the dangling entry as an issue. The same guard also covers
the conversion step (judging each annotation's type, content, and author), so a fault raised while
converting one annotation is contained exactly like a fault raised while reading the page's
annotation list. Evidence for
`DocDownPdf-PdfAnnotationExtractor-ContainsUnreadableAnnotations`.

#### An unreadable annotation is named in a note

**Test**: `PdfAnnotationExtractor_Extract_UnreadableAnnotation_RecordsNoteNamingPage`

Proves a page whose annotation dictionary the parser cannot read (a rectangle holding non-numeric entries, which PdfKit
skips and reports as an issue) yields no invented comment and records exactly one note stating how many pages could not
be read and which. Together with the scenario above, this covers both the containment and the note halves of
`DocDownPdf-PdfAnnotationExtractor-ContainsUnreadableAnnotations`.

#### A readable comment survives on the same page as a damaged annotation

**Test**: `PdfAnnotationExtractor_Extract_DamagedAndReadableAnnotationsOnOnePage_KeepsReadableComment`

Proves a page whose `/Annots` array lists a dangling reference and then an ordinary sticky note
keeps that note's body, author, and page, and is still named in the note because the skipped entry
could have been a comment. Evidence for `DocDownPdf-PdfAnnotationExtractor-ContainsUnreadableAnnotations`.

#### A damaged link is not reported as a lost comment

**Test**: `PdfAnnotationExtractor_Extract_DamagedLinkAnnotation_NotesItWithoutClaimingLostComments`

Proves a `Link` annotation with no rectangle, which PdfKit skips, yields no comment and exactly one
note that names the page, says annotations carrying no reviewer commentary could not be fully read,
and says no reviewer comment was affected — never that comments are missing. Evidence for
`DocDownPdf-PdfAnnotationExtractor-ContainsUnreadableAnnotations`.

#### Null arguments are rejected

**Tests**: `PdfAnnotationExtractor_Extract_NullDocument_ThrowsArgumentNullException`,
`PdfAnnotationExtractor_Extract_NullPages_ThrowsArgumentNullException`,
`PdfAnnotationExtractor_Extract_NullSink_ThrowsArgumentNullException`

Prove a missing document, page list, or sink is refused at the boundary rather than reported as an
empty result. Evidence for `DocDownPdf-PdfAnnotationExtractor-RejectsNullArguments`.
