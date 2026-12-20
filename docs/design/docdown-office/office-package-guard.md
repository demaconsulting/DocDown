## OfficePackageGuard

![DemaConsulting.DocDown.Office Structure](DocDownOfficeView.svg)

### Purpose

`OfficePackageGuard` decides, before the Open XML SDK loads a Word, Excel, or PowerPoint package, which
parts and relationships the SDK may see. Its single responsibility is keeping what the SDK cannot read safely
away from the SDK.

The SDK builds its document object model by recursion, one stack frame per level of element nesting, and
DocDown's own walks over Word tables and revisions recurse the same way. A part nested deeply enough
exhausts the thread's stack. A stack overflow cannot be caught in .NET: it ends the process, and with it
every other extraction the host was running. The only defense is to measure the nesting before the SDK
loads the part and to refuse what is too deep.

The SDK also fails the whole relationship map of a part on first access when one of the part's relationships names a
part the package does not contain, so one dangling item in a damaged file costs the whole document. The guard removes
such relationships in the same pass. Finally, when a reader's parse has already failed, the guard tells it whether a
document type declaration (DTD) is the reason, so the reader can explain DocDown's deliberate DTD refusal rather than
pass on the parser's advice to enable DTD processing. The three SDK-based readers share this unit so that they make the
same decisions in one place.

### Data Model

`OfficePackageGuard` is an `internal static class` with no state.

- **`MaxElementDepth = 256`** — the deepest element nesting a part may have and still be read, counting the
  root element as level 1. It is measured against the SDK version the readers use: loading a part overflowed
  a 1 MB thread stack at about 1,450 levels and a 512 KB stack at about 750 levels. 256 leaves a margin of
  more than five times on 1 MB and nearly three times on 512 KB, the smallest default secondary-thread stack
  among the supported platforms, with room for DocDown's own recursive walks. The deepest ordinary Office
  file seen nests 24 levels, so the limit is more than ten times real-document depth. A Word table inside a
  table adds three levels, so about 80 levels of nested tables are still read. The limit also bounds the
  SDK's super-linear processing time on very deep trees.
- **`PartRoles`** — a fixed table from the end of a part's content type to the role a note names it by:
  header, footer, footnotes, endnotes, comments, styles, numbering, worksheet, shared strings, slide, notes
  slide, slide layout, slide master, chart, and drawing. Any other part is an "other" part. The content type
  is fixed by the Open Packaging Conventions grammar, so the table never repeats text the document controls.
- **`PreparedPackage(byte[] Bytes, IReadOnlyList<string> Notes)`** — the result: the bytes the SDK may open
  and the notes describing anything set aside. When nothing was set aside, `Bytes` is the caller's own array
  and `Notes` is empty. It offers `OpenRead()`, a read-only stream over `Bytes`.
- **`XmlQualifiedRoot(string Prefix, string LocalName, string NamespaceUri)`** — the name of a part's root
  element, kept so an emptied part declares the root the SDK expects for its type.
- **`DeepPart(Uri Uri, string Role, XmlQualifiedRoot Root)`** (private) — one part to empty.
- **`DanglingRelationship(Uri? Source, string Id)`** (private) — one relationship to remove; a null source is
  the package itself.
- **`PackageSurvey(bool MainPartTooDeep, DeepParts, DanglingRelationships)`** (private) — what the read-only
  survey found the rewrite must change.

### Key Methods

- **`static byte[] ReadAllBytes(Stream stream)`** — reads a whole document stream from its first byte. A
  seekable stream is rewound first, matching the package reader, which addresses a Zip container by absolute
  position.
- **`static PreparedPackage Prepare(byte[] package, string documentNoun)`** — the whole decision:
  1. Opens the package read-only with `System.IO.Packaging`. A package that cannot be opened is returned
     unchanged, so the SDK reports its own error as before.
  2. Finds the main part: the target of the `officeDocument` package relationship, in the transitional or
     the Strict namespace.
  3. Measures every part whose content type names XML, skipping relationship parts, which the package reader
     parses itself with a streaming reader. Every part is measured, not only those a reader is known to load,
     so no audit of the SDK's access points can miss one.
  4. Lists the relationships of the package and of every part. An internal relationship whose target resolves
     to a part name the package does not contain is dangling. An external relationship, and a target that does
     not resolve to a part name, are left alone, so the SDK keeps its own behavior for them.
  5. When the main part is too deep, throws `InvalidDataException`: "The {noun}'s main part nests its XML
     more than 256 levels deep, beyond what DocDown reads safely, so the {noun} cannot be read." The noun is
     `document`, `workbook`, or `presentation`.
  6. When no part is too deep and no relationship dangles, returns the caller's bytes with no notes.
  7. Otherwise writes a copy of the package in which each too-deep part holds only an empty root element of
     the same prefix, local name, and namespace and each dangling relationship is deleted, and returns it with
     one note for the emptied parts, for example "1 header part was
     not read because its XML nests more than 256 levels deep, beyond what DocDown reads safely." The note
     lists the counts by role in the fixed table order, other parts last. A second note reports the removed
     relationships, for example "1 relationship in the package points to a part that is missing, so that item
     was skipped." It names neither the parts nor the relationship types. Once a relationship is gone, any
     reference to its id is undeclared, which every reader already skips.
- **`static bool ContainsDtd(byte[] package)`** — reads the Zip container directly, so `[Content_Types].xml`
  and the relationship entries are covered as well as the parts, and inspects every `.xml` and `.rels` entry up
  to its root element: first with DTDs prohibited and, only when that fails, again with the DTD skipped unparsed
  and no resolver. A DTD is present exactly when the second read reaches the root and the first did not, so no DTD
  is ever processed. Bytes that are not a readable Zip container carry no identifiable DTD. A reader calls it only
  after reading has failed, so ordinary documents pay nothing for it.
- **`static string DtdRefusalMessage(string documentNoun)`** — the one explanation every reader uses: "The {noun}
  contains a DTD (a document type declaration). DocDown refuses DTDs for safety, because they can define
  entities that read other files or expand without limit, so it does not read this {noun}." It names no part.
- **`static bool ExceedsDepthLimit(Stream xml, out XmlQualifiedRoot? root)`** — streams one part through an
  `XmlReader`, which keeps only the current element path, and returns at the first element deeper than the
  limit, so measuring can neither recurse nor read the rest of a deep part. Its reader skips a document type
  declaration rather than refusing it (`DtdProcessing.Ignore`, no resolver), so measuring never changes how
  a document with a DTD is treated: the SDK still refuses those itself.

Preconditions: a non-null package and a non-blank noun. Postconditions: no part of the returned bytes nests
deeper than the limit, unless the guard could not open or measure the package or that part; no internal
relationship of the returned bytes names a missing part, unless the guard could not read it or write the copy;
and the input array is never modified.

### Error Handling

- **Main part too deep** — `InvalidDataException`, which Core reports as an unreadable document with the
  message as its explanation.
- **A too-deep secondary part that cannot be set aside** — when writing the copy fails, `InvalidDataException`
  with the same kind of explanation and the fault as its inner exception. A too-deep part never reaches the SDK.
- **Dangling relationships that cannot be removed** — when writing the copy fails and no part is too deep, the
  original bytes are handed on with no notes, so the SDK reports the missing part exactly as it did before.
- **A source whose relationships cannot be read, or a target that is not a part name** — left alone, and the
  other sources are still surveyed.
- **A package that cannot be opened or listed** — handed on unchanged. The SDK opens and lists it the same way,
  meets the same fault, and reports it as it always has.
- **A part that cannot be read or is not well-formed** — treated as within the limit, and the other parts are
  still measured, so a damaged secondary part cannot hide a deep main part. The SDK parses the same bytes in the
  same order and fails at the same point, before it could reach any nesting the measurement did not see.
- **A main-part relationship whose target is not a part name** — no main part is assumed, so a too-deep part is
  emptied rather than refused; either way it never reaches the SDK.
- **DTD detection over a damaged container** — any fault while reading the container or an entry means no DTD
  is identified, so the reader's original error stands unchanged.
- Null or blank arguments are rejected with `ArgumentNullException` or `ArgumentException`.

### Dependencies

- **System.IO.Packaging** (OTS) — `Package.Open` read-only to list and stream the parts, and read-write on a copy to
  replace a part's content and delete a relationship; `GetRelationships` and `PartExists` to find a relationship whose
  target part is missing; `PackUriHelper` to resolve and compare part names. See the *System.IO.Packaging* OTS design.
- **System.Xml** (.NET runtime) — `XmlReader` to measure a part without building a tree and to look for a DTD
  without processing it, and `XmlWriter` to write an empty root element.
- **System.IO.Compression** (.NET runtime) — `ZipArchive` to read every entry of the container, including the
  content types and relationship entries, when looking for a DTD.

### Callers

`WordOpenXmlReader.Read()`, `ExcelOpenXmlReader.Read()`, and `PowerPointOpenXmlReader.Read()` call `ReadAllBytes()` and
`Prepare()` right after their own pre-checks, call `ContainsDtd()` and `DtdRefusalMessage()` only when reading has
failed, open the SDK on `PreparedPackage.OpenRead()`, and carry `PreparedPackage.Notes` on their models as
`PackageNotes`, which the matching content emitter reports as extraction notes. The Visio backend does not call it: it
parses with LINQ to XML, which reads iteratively and does not exhaust the stack on deep nesting (see
*VisioPackageReader*).
