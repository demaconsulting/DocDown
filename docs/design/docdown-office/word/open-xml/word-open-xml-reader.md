## WordOpenXmlReader

![DemaConsulting.DocDown.Word Structure](WordView.svg)

### Purpose

`WordOpenXmlReader` reads a Word Open XML document into the backend-neutral `WordDocumentModel`.
Its single responsibility is the SDK-to-model translation: headings from styles and outline level,
ordered and bulleted lists from `numbering.xml`, genuine tables from `w:tbl`, images from blips and
from legacy objects, tracked changes as redline markup (or the accepted view on request), comments and footnotes, and
the `## Document Control`
section built once from headers and footers with page-numbering furniture detected structurally by
field instruction rather than by pattern-matching rendered text.

### Data Model

`WordOpenXmlReader` is an `internal sealed class` holding per-read state, so a fresh instance is
used per document. The important state is:

- **`_numbering`** — a map from numbering id to a level-to-ordered-flag map, built once at the
  start of `Read()` from `numbering.xml`.
- **`_footnotesById`** and **`_footnoteBodies`** — the indexed footnote definitions and the
  referenced-in-body-order accumulator used to build the rendered footnote section.
- **`_acceptTrackedChanges`** — the constructor option (`WordOpenXmlReader(bool acceptTrackedChanges)`,
  default false) that selects the accepted view.
- **`_markup`** — true for the current read when `WordRevisionScanner` found at least one tracked
  change and the accepted view was not requested. It is the only switch for redline mode: it gates
  the `{++ ++}` and `{-- --}` marking and the strike and underline convention, so a document with no
  tracked changes renders exactly as it did before redline support existed.
- **`_revision`** — the revision context of the walk (`None`, `Inserted`, `Deleted`), set by
  `WalkRevision()` while inside `w:ins`, `w:del`, `w:moveTo`, or `w:moveFrom`. Each inline records
  it, and `WordMarkdownWriter` groups consecutive same-revision inlines into one marker pair.
- **`_carryInlines`**, **`_carryImages`**, and **`_carryPageBreak`** — the content of a paragraph whose
  paragraph mark was deleted, carried into the next paragraph so the two merge, as they would when
  the change is accepted. This applies in both modes.
- **`_emptyTables`** — the count of authored tables that produced no visible cell content.
- **`_currentHeading`** — the nearest preceding heading text, used as a low-confidence image naming
  hint when the document offered no descriptive text, and as the section half of a comment's
  location hint.
- **`_commentAnchors`** and **`_openCommentRanges`** — the per-read anchor table keyed by comment
  id, and the list of comment ranges currently bracketing run text.
- **`SnippetMaxLength`** — the 60-character bound on a comment's quoted snippet, which keeps the
  location hint a pointer into the document rather than a second copy of it.
- **`OleCompoundFileSignature`** — the eight bytes `D0 CF 11 E0 A1 B1 1A E1` that front an OLE
  compound file. The reader checks these up front so it can raise a plain `WordExtractionException`
  for password-protected `.docx` containers.
- **`FurnitureFieldInstructions`** — the case-insensitive set `PAGE`, `NUMPAGES`,
  `SECTIONPAGES`, `SECTIONPAGESNUM`, matched against the first token of a field instruction so page
  furniture is recognized structurally.

### Key Methods

- **`WordDocumentModel Read(Stream docx)`** — validates the stream, checks the OLE signature, buffers the
  package, and runs the private `ReadPackage()` on it. `ReadPackage()` has
  `OfficePackageGuard.Prepare()` inspect the package before the SDK parses any of it (see *OfficePackageGuard*),
  which refuses a DTD in any XML entry and caps decompressed size and nesting depth, opens the prepared bytes
  read-only through `WordprocessingDocument.Open()`, rebuilds numbering and footnote
  indices, walks every top-level body element via `AppendBodyElement()`, then builds document
  control and comments. Returns a model carrying the body, document-control content, comments with
  their resolved location hints,
  footnotes, title and author from `docProps/core.xml`, producer page count from `docProps/app.xml`,
  metadata, the counts observed during the walk, and the revisions `WordRevisionScanner` found
  (the model's `Revisions`, `TrackedChangeCount`, and `RevisionsAccepted`), plus the guard's notes as the
  model's `PackageNotes`. The guard runs before the SDK builds any DOM because the SDK, and this reader's own
  table and revision walks, load a part by recursion: a body nested past the guard's 256-level limit would
  overflow the stack, which cannot be caught.
- **`AppendBodyElement()`** (private) — dispatches on the body element. A paragraph becomes a
  heading, list item, paragraph, image, or page break through `AppendParagraph()`; a table
  becomes a `Table` block through `BuildTable()`, or increments `_emptyTables` when no visible
  content survived.
- **`AppendParagraph()`** and **`WalkContainer()`** (private) — the recursive workhorses. They
  collect styled text, hyperlinks, tracked changes, footnote references, page breaks, field
  results, and drawings. In redline mode inserted and deleted runs are stamped with their revision
  (deleted text is read from `w:delText` and deleted field instructions from `w:delInstrText`, which
  is never rendered); a move is stamped as a deletion at `w:moveFrom` and an insertion at
  `w:moveTo`. In the accepted view deleted content is dropped. Table rows and cells marked inserted
  or deleted are stamped in redline mode and, when deleted, dropped in the accepted view.
  Strike (`w:strike`), double strike (`w:dstrike`), and underline (`w:u`) are captured on the inline
  only in redline mode and only outside a tracked change, and are rendered as `~~`, `<del>`, and
  `<u>`. They also track
  comment anchors: `w:commentRangeStart` and `w:commentRangeEnd` open and close a bracketed range
  by `w:id`, and a `w:commentReference` inside a run marks a point anchor for its id. While a range
  is open, run text is appended to that comment's anchor snippet.
- **`ProcessRun()`** symbol handling (private) — a `w:sym` run child is resolved through
  `WordSymbolMap.Resolve()` and its text is appended to the run like ordinary text (and to open
  comment anchors), so bullets and tick boxes survive in table cells, headers, footnotes, comments,
  hyperlinks, and tracked insertions and deletions, all of which share this walk. It is skipped
  wherever ordinary text is skipped, such as a page-number field result. A symbol that resolves to
  the placeholder is added to `_unmappedSymbols`, a reference-identity set cleared in `Read()`,
  because a paragraph can be walked more than once and each source symbol must be counted once; the
  model carries its size as `UnmappedSymbolCount`.
- **`OpenCommentRange()`**, **`CloseCommentRange()`**, **`NoteCommentAnchor()`**, and
  **`AppendAnchoredText()`** (private) — maintain the anchor table keyed by comment id. Each entry
  records the value of `_currentHeading` at the moment the anchor was first seen, so a later
  re-anchoring cannot overwrite the section a comment was attached to, and accumulates anchored run
  text up to one character past the snippet bound so truncation stays detectable.
- **`FormatCommentLocation()`** and the nested **`CommentAnchor`** type (private) — turn an anchor
  into the display hint. The snippet collapses whitespace runs to single spaces and is ellipsized
  at 60 characters. The hint is `§{Heading} — "{Snippet}"` when both parts are available, degrades
  to `§{Heading}` or `"{Snippet}"` when only one is, and is `null` when the document anchored the
  comment nowhere.
- **`BuildComments()`** (private) — resolves every comment's location hint from the anchor table
  *before* rendering any comment body, because rendering a body walks it through the same container
  walk and any markers it contains must not pollute a later comment's anchor. Each `w:comment` is
  then paired with its author, rendered inlines, and resolved location. A comment whose inlines
  reduce to no text is **dropped**, because it says nothing — the same rule the Excel, PowerPoint,
  and PDF readers apply, so the model-level invariant "no comment without text" holds for every
  format. A schema-valid `w:comment` carrying no runs arises in practice from a reviewer inserting a
  comment without typing and from a comment whose runs are all tracked deletions, and admitting one
  would both attribute an empty remark to a named person and, because Core rejects a blank comment
  body by contract, abort the entire extraction. A dropped comment whose only content was a picture
  or ink is counted in `CommentsWithUnreadableContent` rather than passing silently, because the
  reviewer did leave a remark this backend cannot render; a wholly empty comment is not counted,
  because nothing was lost and a note would assert a shortfall that did not occur.
- **`CollectObjectImages()`** and **`CollectAlternateContentImages()`** (private) — extract the
  preview picture of a `w:object` or `w:pict` (the `r:id` of its VML `v:imagedata`) and of an
  `mc:AlternateContent` run child, taking the first choice or else the fallback so one picture is not
  extracted twice. The branch is read as plain XML because the SDK leaves those elements untyped, through an
  `XmlReader` that prohibits DTDs and has no resolver, like every other XML path in the package.
  Only the preview image is extracted, typically EMF or WMF; the embedded OLE payload is not.
  Relationships resolve against the containing part, so previews in headers, footers, and
  footnotes are extracted like those in the body. These elements were previously ignored, which silently
  dropped the picture.
- **`CollectImage()`**, **`GatherImageTextCandidates()`**, and **`FindAdjacentCaption()`**
  (private) — choose each image's naming and description text. They prefer authored descriptions
  and titles, then caption text, then object names, then the nearest heading, and they
  deliberately ignore the auto-generated drawing name.
- **`BuildTable()`** (private) — walks rows, records whether Word marked the first row a header,
  preserves alignment by emitting empty continuation cells for merges, and counts merged and nested
  cells so the emitter can later state when markdown could not preserve the full table structure.
- **`BuildCellContent()`** and **`FlattenNestedTable()`** (private) — flatten nested table content
  into text joined with an escaped pipe separator and spaces for line breaks, so the outer grid remains
  renderable.
- **`BuildDocumentControl()`** (private) — collects header and footer parts from every `w:sectPr`,
  renders each with page furniture stripped, deduplicates identical rendered content across
  sections, and labels the surviving sections for markdown rendering. The duplicate key combines the
  rendered text with a SHA-256 fingerprint of any images, so headers with the same text but different
  images stay distinct.
- **`IsFurnitureInstruction()`** (private) — trims the instruction, splits on whitespace, and
  matches the first token against the furniture set. This is the authoritative signal for
  page-numbering furniture.
- **`ThrowIfPasswordProtected()`** (private) — reads eight bytes, rewinds, and raises
  `WordExtractionException` when they equal the OLE signature.

### Error Handling

A null stream is rejected with `ArgumentNullException`. A password-protected `.docx` surfaces as
`WordExtractionException` with a clear message. A missing `MainDocumentPart` surfaces as `WordExtractionException` for
the same reason. A section that references a header or footer through a relationship id the main part does not declare
is malformed; that reference is skipped and the rest of the document is read. A relationship to a part the package does
not contain is removed by the guard before the SDK opens the package, so the reference that used it becomes such an
undeclared id and the guard's note says so. A main document part nested past the guard's limit surfaces as the guard's
`InvalidDataException`, which explains the refusal, and so does a main part or package over the guard's
decompressed-size caps; any other part (a header, footer, footnotes, endnotes, comments, styles, or numbering part, or
any other part) nested past the limit or over the per-part cap reaches the SDK only as an empty part, so it reads as
empty and the guard's note says so. A DTD in any XML entry of the package, including a part the reader never loads,
surfaces as the guard's `InvalidDataException` carrying `DtdRefusalMessage()` for the document, decided before the SDK
parses anything, so the parser's advice to enable DTD processing never reaches the user and no other failure is ever
explained as a DTD. Other faults propagate to Core, which renders them as unreadable output. The reader translates only
what it can recognize better than the SDK; it never swallows adverse conditions and never rewrites the document's
content to hide them.

### Dependencies

- **DocumentFormat.OpenXml** (OTS) — `WordprocessingDocument`, `MainDocumentPart`, `HeaderPart`,
  `FooterPart`, `ImagePart`, the `Wordprocessing` namespace, and the drawing namespaces for blips
  and picture metadata. See the *DocumentFormat.OpenXml* OTS design.
- **Core image-text selection types** — the shared image-text policy the reader feeds through
  `WordOpenXmlImageReader`.
- **`WordOpenXmlImageReader`** — blip resolution and image-text selection.
- **`WordRevisionScanner`** — finds the tracked changes before the walk decides whether to render markup.
- **`WordDocumentModel` and the Markdown subsystem record types** — the model this unit populates.
- **`WordExtractionException`** — the exception type it raises for encrypted or main-part-less packages.
- **`OfficePackageGuard`** — a direct unit of the Office system, outside this subsystem: inspects the
  package before the SDK opens it, refusing a DTD and what exceeds its limits, and supplies the bytes to open
  and the package notes. The reader's unit
  tests exercise it through `Read()`, as a documented dependency. See *OfficePackageGuard*.

### Callers

`WordOpenXmlExtractor.ExtractAsync()` uses this unit for every extraction, passing
`ExtractionOptions.AcceptTrackedChanges`, and the same class's
parse round-trip self-test case uses it against the embedded probe document. Tests construct
additional instances directly through `InternalsVisibleTo`.
