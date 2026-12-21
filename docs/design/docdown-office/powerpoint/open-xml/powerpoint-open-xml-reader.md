### PowerPointOpenXmlReader

![DemaConsulting.DocDown.PowerPoint Structure](PowerPointView.svg)

### Purpose

`PowerPointOpenXmlReader` is the one place that touches the Open XML object model. Its single
responsibility is translation: it turns a `.pptx` package into the backend-neutral
`PowerPointDeckModel`, preserving slide order and extracting each slide's title, body text, and
speaker notes, which never appear in any render. It performs no filesystem I/O; the caller hands it a
seekable stream.

### Data Model

`PowerPointOpenXmlReader` is an `internal static class`. It holds no state and is safe to reuse. It
reads into `PowerPointDeckModel` — the slides in presentation order, the deduplicated images, and the
deck metadata — where each `PowerPointSlideModel` carries its 1-based ordinal, its title or null, its
body text lines, its speaker notes or null, the images it references, and the reviewer comments
attached to it. Each `PowerPointCommentModel` carries the resolved author name (or `null` when the
deck names nobody for it) and the comment text taken whole.

### Stated scope limitation: modern persona comments

PowerPoint has two comment grammars. The **legacy** grammar stores a slide's comments in
`ppt/comments/comment<n>.xml`, exposed as `SlidePart.SlideCommentsPart`, and names each comment's
author by an identifier resolved through the presentation's `commentAuthors.xml`
(`PresentationPart.CommentAuthorsPart`). This reader reads that grammar.

The **modern** grammar — the persona-based, cloud-synced comments that current PowerPoint writes — is
deliberately **not** read. This is a scope choice, not a tooling limit, and the distinction matters
because an earlier revision of this document claimed the opposite. The referenced `DocumentFormat.OpenXml`
version, the SDK this subsystem is built on, *does* expose both the part and its grammar: `SlidePart.commentParts`
yields `PowerPointCommentPart`, whose `CommentList` is typed over the
`DocumentFormat.OpenXml.Office2021.PowerPoint.Comment` namespace. Nothing here needs raw relationship
access or guesswork about an unversioned grammar.

What is not read is the modern **author model**. A modern comment names its author through a separate
persona and author list rather than through the presentation's `commentAuthors.xml`, and that
resolution could not be validated here against a deck a genuine PowerPoint wrote. Reading the
comments without it would mean attributing a reviewer's words on unverified reasoning, which is a
worse outcome than stating the boundary.

So the boundary is **reported at runtime rather than only here**. `CountModernComments` counts the
modern comments each slide carries — a count only, with no text and no author read — and
`PowerPointContentEmitter` turns a non-zero total into an extraction note naming how many comments
sit on how many slides. The consequence is therefore: **a deck whose comments were all authored as
modern persona comments contributes no comments to `review-comments.md`, and says so plainly in
`summary.txt` and `manifest.json`.** A user who finds `review-comments.md` absent for a deck they
know carries remarks reads the note, not a fault. The same statement appears in the reader's own XML
documentation so it is visible at the call site.

### Shape text coverage

`ReadSlide` walks the slide's shape tree in tree order through `CollectShapeText`. Plain shapes contribute
their paragraphs, group shapes (`P.GroupShape`) are walked recursively, and graphic frames contribute the
rows of a table (each row becomes one line, with its non-empty cells joined by a pipe separator) and the
paragraphs of a SmartArt diagram's data part. A line break (`a:br`) inside a paragraph reads as a single
space, and field text (`a:fld`) is carried as its text, so neither joins words together or disappears.
Charts and other graphic-frame content are not read as text.

### Key Methods

- **`PowerPointDeckModel Read(Stream stream)`** — buffers the package and runs the private `ReadPackage` on it.
  `ReadPackage` has `OfficePackageGuard.Prepare()` inspect the package before the SDK parses any of it (see
  *OfficePackageGuard*), which refuses a DTD in any XML entry and caps decompressed size, and measures nesting
  because the SDK loads a part by recursion and a part nested past the
  guard's 256-level limit would overflow the stack, which cannot be caught; opens the prepared bytes read-only, walks
  the presentation's `SlideIdList` to order the slide parts by presentation order and assign 1-based ordinals, resolves
  the embedded images through `PowerPointOpenXmlImageReader`, loads the presentation's comment-author list, reads each
  slide, counts the modern comments each slide carries, and maps the OPC core properties to deck metadata, carrying the
  guard's notes as the model's `PackageNotes`. Precondition: `stream` is non-null, readable, and seekable. Throws
  `PowerPointExtractionException` when the package cannot be opened or carries no presentation part.
- **`ReadSlide`** (private) — reads one slide: the title from the first title placeholder, the text of every
  other shape, table, group shape, and SmartArt diagram as body lines (through `CollectShapeText`), the
  speaker notes, and the reviewer comments; returns the slide model with its ordinal and image references.
- **`CollectShapeText`** / **`ReadGraphicFrameText`** (private) — walk a shape tree or group shape in tree
  order, recursing into group shapes, reading table rows and SmartArt node paragraphs from graphic frames.
- **`LoadCommentAuthors`** (private) — reads `PresentationPart.CommentAuthorsPart` into a map of
  author identifier to display name, up front, so every comment resolves its author without
  re-walking the package. A deck with no comment-authors part yields an empty map.
- **`CountModernComments`** (private) — counts the modern comments a slide carries through
  `SlidePart.commentParts` and `PowerPointCommentPart.CommentList`, reading neither their text nor
  their authors. The deck-level total and the number of slides carrying them travel on the model as
  `ModernCommentCount` and `ModernCommentSlideCount`, so the emitter can state their presence
  without this reader having to decide how it is phrased.
- **`ReadComments`** (private) — reads `SlidePart.SlideCommentsPart` in declared order, resolving each
  comment's author identifier against that map. An identifier the list does not name yields no
  attribution rather than a bare number. A comment with no text is dropped because it says nothing. A
  slide with no comments part yields no comments rather than an error. Modern persona comments are not
  read; see the stated scope limitation above.
- **`ReadNotes`** (private) — reads the speaker notes from the notes slide's body placeholder only, so
  slide-number and date furniture on the notes slide do not contaminate the narration; returns null
  when the slide has no notes.
- **`ReadShapeParagraphs`** / **`ReadParagraph`** (private) — concatenate each paragraph's text runs and
  field text into one line, read a line break as a space, and drop blank paragraphs.
- **`IsTitle`** / **`IsBody`** / **`PlaceholderType`** (private) — classify a shape by its
  placeholder type, separating the title placeholder from the body shapes and identifying the notes
  body placeholder.

### Error Handling

An `OpenXmlPackageException` or `FileFormatException` from opening the package, and a missing presentation part, are
wrapped in a `PowerPointExtractionException` with a message that names the likely cause. A slide whose relationship id
the presentation does not declare is malformed and is skipped, like a slide id that names a part other than a slide, so
the other slides are still read. A presentation part nested past the guard's limit surfaces as the guard's
`InvalidDataException`, which explains the refusal, and so does a presentation part or package over the guard's
decompressed-size caps; a slide or other part nested past the limit or over the per-part cap reaches the SDK only as an
empty part, so a slide reads as a slide with no title or text, keeping its place, and the guard's note says so. A
relationship to a part the package does not contain is removed by the guard before the SDK opens the package, so the
item that used it is skipped like an undeclared id, and the guard's note says so. A DTD in any XML entry of the package,
a relationship entry included, surfaces as the guard's `InvalidDataException` carrying `DtdRefusalMessage()` for the
presentation, decided before the SDK parses anything, so the parser's advice to enable DTD processing never reaches the
user and no other failure is ever explained as a DTD. Every other fault propagates to Core. `ArgumentNullException`
guards a null stream. The reader never truncates or reorders content: a run-split line is rejoined, but nothing is
dropped except genuinely blank paragraphs and notes-slide furniture.

### Dependencies

- **DemaConsulting.DocDown.Core** — `EmbeddedImage`, `DocumentMetadata`, `OpcCoreProperties`, `OpcMetadataMapper`,
  and the model types the reader populates.
- **DocumentFormat.OpenXml** (OTS) — `PresentationDocument`, `PresentationPart`, `SlidePart`,
  `NotesSlidePart`, `CommentAuthorsPart`, `SlideCommentsPart`, `PowerPointCommentPart` and the
  `DocumentFormat.OpenXml.Office2021.PowerPoint.Comment` types used to count modern comments, and
  the Presentation and Drawing element types.
- **PowerPointOpenXmlImageReader** — resolves the deck's embedded images and per-slide references.
- **OfficePackageGuard** — a direct unit of the Office system, outside this subsystem: inspects the package
  before the SDK opens it, refusing a DTD and what exceeds its limits, and supplies the bytes to open and the
  package notes. The reader's unit tests exercise
  it through `Read`, as a documented dependency. See *OfficePackageGuard*.

### Callers

`PowerPointOpenXmlExtractor.ExtractAsync` calls `Read` after buffering the source. The self-test
round-trip case and the PowerPoint.Rendering package's delegated managed run reach it through the same
extractor.
