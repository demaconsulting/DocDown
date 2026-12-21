## OfficePackageGuard

![DemaConsulting.DocDown.Office Structure](DocDownOfficeView.svg)

### Purpose

`OfficePackageGuard` decides, before anything parses an Office package, whether DocDown reads it at all and,
for a Word, Excel, or PowerPoint package, which parts and relationships the Open XML SDK may see. Its single
responsibility is keeping what cannot be read safely away from every parser.

A document type declaration (DTD) can define entities that read other files or expand without limit, so
DocDown refuses every DTD. The SDK and the package reader prohibit DTDs only in the entries they parse, and they
parse lazily, so a DTD in a part no reader loads would pass unnoticed, and the chart and Visio readers parse XML
themselves. The guard therefore reads every Zip entry first and refuses the package when any XML entry declares
a DTD. Deciding up front is also what lets the readers give the DTD explanation exactly when a DTD was found,
never for an unrelated failure.

A Zip container compresses repeated XML about a thousandfold, and the SDK materializes a part whole as an object
model several times larger than its XML, so a file of a few hundred kilobytes can exhaust memory before any text
limit applies. The guard counts each XML entry's decompressed size while it streams it and caps it.

The SDK builds its document object model by recursion, one stack frame per level of element nesting, and
DocDown's own walks over Word tables and revisions recurse the same way. A part nested deeply enough
exhausts the thread's stack. A stack overflow cannot be caught in .NET: it ends the process, and with it
every other extraction the host was running. The only defense is to measure the nesting before the SDK
loads the part and to refuse what is too deep.

The SDK also fails the whole relationship map of a part on first access when one of the part's relationships names a
part the package does not contain, so one dangling item in a damaged file costs the whole document. The guard removes
such relationships in the same pass. The three SDK-based readers share this unit so that they make the same decisions
in one place; the Visio reader shares its DTD refusal.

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
- **`MaxPartXmlBytes = 256 MiB`** — the most decompressed bytes one XML entry may hold and still be read. It is
  tied to the Excel reader's 16,000,000-character text budget, the same budget the PDF backend applies to one
  document's text: sixteen bytes of XML for every character of the budget, which covers three-byte UTF-8 text and
  the markup Excel wraps around each short cell value. A worksheet larger than that holds more than the reader
  could extract within its budget in all but contrived layouts, while real slides, headers, and charts are
  kilobytes and large real worksheets tens of megabytes. The cap bounds the XML the SDK materializes for one
  part; it does not make the SDK's memory proportional to the text, because the object model is several times
  the XML's size.
- **`MaxPackageXmlBytes = 1 GiB`** — the most decompressed bytes all the XML entries of a package may hold
  together: four parts at the per-part cap, room for a main part alongside its shared strings, styles, and
  further sheets, while bounding the XML the SDK may hold at once (it keeps every loaded part in memory until
  the package is closed). Each XML entry counts up to the per-part cap plus one byte, including entries that will
  be set aside, so the first pass itself decompresses at most this much plus one part. Binary entries (images,
  embedded files) do not count, because none is parsed as XML.
- **`MaxRewriteBytes = MaxPackageXmlBytes` (1 GiB)** — the most decompressed bytes the entries a set-aside rewrite
  keeps may hold together, binary entries included. The rewrite decompresses and compresses again every entry it
  keeps, so without a bound a small package with one deep part and one highly compressible binary entry (2 GiB of
  zeros compresses to about 2 MB) would force gigabytes of work and an in-memory copy as large. The package budget
  is reused because it already bounds what one package may decompress to for the SDK, and the copy, held in one
  in-memory buffer, must stay well within the 2 GiB a single .NET array can hold. Real documents that need a part
  set aside are damaged or crafted, and real media are far below a gigabyte; a package that needs no rewrite is
  unaffected, because the guard never decompresses its binary entries.
- **`MaxPrologBytes = 1 MiB`** — the most decompressed bytes the first pass reads from an entry to decide what it
  is. Office writes a declaration of under a hundred bytes before the first element, so a real prolog is far below
  it. An entry still undecided at the bound (whitespace, comments, or declarations running on without reaching a
  first element or a DTD) fails closed: it refuses the package. It is neither taken for non-XML, which would let it
  escape both size caps and the depth measurement, nor read further for a DTD, which would make the bound
  meaningless.
- **`MaxPackageEntries = 100,000`** — the most Zip entries a package may list and still be read. Every entry
  costs the scan some work however small it is (a central directory record, a name, a stream to open), so without
  a bound a small file listing millions of tiny entries could drive unbounded work while staying under every byte
  cap. The count is first taken from what the end-of-central-directory records declare, before the central
  directory is listed (listing it reads every record into memory), and checked again on the listed entries before
  any entry is opened. Ordinary documents list tens of entries and very large workbooks or presentations a few
  thousand to some tens of thousands; 100,000 is above the 65,535 entries a Zip container can list without the
  Zip64 extension, so no package an ordinary Zip writer produces is refused.
- **`MaxCentralDirectoryBytes = 64 MiB`** — the largest central directory a package may hold. A central directory
  record is 46 bytes plus the entry's name and extra fields, so 100,000 entries with ordinary names take a few
  megabytes; the cap refuses a directory crafted to be read into memory for nothing. The size checked is measured
  from the layout (the record that follows the directory less the declared offset), not the declared size field,
  which the Zip reader ignores; a declared offset and size that do not fit before that record are refused too.
- **`MaxPackagePrologBytes = 128 MiB`** — the most decompressed bytes the first pass reads, across every entry, before
  each entry is decided. `MaxPrologBytes` bounds one entry, but 100,000 entries each padded to almost that bound would
  force tens of gigabytes of decompression; every byte read before an entry is decided is charged to this budget, and
  an entry still undecided once it is used up refuses the package. The first read of each entry is only
  `PrologFirstReadBytes` (512 bytes), which decides an Office prolog of under a hundred bytes, so 100,000 ordinary
  entries use under 50 MiB and no real package is refused. The first read too is cut to what the budget still allows,
  so the budget is exact; once fewer than `EncodingProbeBytes` (4, the length of a UTF-32 byte order mark) remain, too
  few to tell an entry's encoding, the next entry is not read at all and the package is refused as over the budget.
- **`ScanLimits(long PrologBudgetBytes, long CentralDirectoryCapBytes)`** (internal) — the two package-wide scan
  limits as one value, `ScanLimits.Default` holding the production ones, so internal overloads of `Prepare` and
  `ThrowIfDtdWithin` let unit tests prove them with small packages.
- **`MaxRootProbeBytes = MaxPrologBytes + 64 KiB`** — the most decompressed bytes read from an oversized secondary
  part to find the name of its root element. The first pass has already refused any entry whose first element
  does not begin within `MaxPrologBytes`, so the 64 KiB leave room for a root start tag's namespace declarations.
  A root that cannot be read within the bound refuses the package, because an oversized part can neither be
  emptied without its root's name nor reach the SDK.
- **`PartRoles`** — a fixed table from the end of a part's content type to the role a note names it by:
  header, footer, footnotes, endnotes, comments, styles, numbering, worksheet, shared strings, slide, notes
  slide, slide layout, slide master, chart, and drawing. Any other part is an "other" part. The content type
  is fixed by the Open Packaging Conventions grammar, so the table never repeats text the document controls.
- **`PreparedPackage(byte[] Buffer, int Length, IReadOnlyList<string> Notes)`** — the result: the package the SDK
  may open, as the first `Length` bytes of `Buffer`, and the notes describing anything set aside. When nothing was
  set aside, `Buffer` is the caller's own array, `Length` its length, and `Notes` is empty; after a rewrite,
  `Buffer` is the very buffer the copy was written into, which may be longer than the copy, so it is handed on
  without a trimmed copy. It offers `OpenRead()`, a read-only stream over the first `Length` bytes of `Buffer`.
- **`XmlQualifiedRoot(string Prefix, string LocalName, string NamespaceUri)`** — the name of a part's root
  element, kept so an emptied part declares the root the SDK expects for its type.
- **`SetAsidePart(string? EntryName, string Role, XmlQualifiedRoot Root, SetAsideReason Reason)`** (private) — one
  part to empty, by its Zip entry, and whether it was too deep or too large.
- **`DanglingRelationship(Uri? Source, string Id)`** (private) — one relationship to remove; a null source is
  the package itself.
- **`EntryScan`** and **`PackageSurvey`** (private) — what the Zip-entry pass and the package survey found: a
  refusal, if any, the entries that are XML by their content (the single classification the depth measurement
  uses), and the parts and relationships the rewrite must change.
- **`PrologScanner`** (private) — reads an entry's characters up to its first element and decides whether the
  entry is XML and whether it declares a DTD, holding only a few counters.

### Key Methods

- **`static byte[] ReadAllBytes(Stream stream)`** — reads a whole document stream from its first byte. A
  seekable stream is rewound first, matching the package reader, which addresses a Zip container by absolute
  position. When the stream is a read-only `MemoryStream` that exposes its buffer and spans the whole of it, as
  the extractors hand the readers, that buffer is returned as it is rather than copied, so only one full copy of
  the package is alive while it is read; the guard never writes to it. A writable stream is always copied.
- **`static PreparedPackage Prepare(byte[] package, string documentNoun)`** — the whole decision, with the
  production caps (an internal overload takes the caps, so unit tests can prove them with small packages):
  1. Reads the end-of-central-directory record and, when a Zip64 locator immediately precedes it and points at a Zip64
     record inside the package, the Zip64 record (`TryReadDeclaredDirectory`; the field offsets are named constants
     citing sections 4.3.12 to 4.3.16 of the Zip specification). The record is searched for backward from the end over
     at most its 22 bytes plus a 65,535-byte comment, as the Zip reader searches for it, but a comment can hold the
     record's signature or even a whole 22-byte record, so each signature met is only a candidate (`TryMeasureRecord`):
     the first, from the last backward, whose comment length reaches exactly to the end of the package and whose every
     declared directory fits before the record that follows it and, unless it declares no entries and no bytes, starts
     with a central-directory header signature (`PK\x01\x02`) at its declared offset, is the record. A candidate whose
     classic fields defer to a Zip64 record behind a locator that leads to none does not validate; a locator that leads
     nowhere in front of a classic record whose fields do not defer is ignored, as the Zip reader ignores it. A package
     with a signature but no candidate that validates is refused as a misplaced directory (below); one with no signature
     at all is left to the package reader. Because .NET's Zip reader takes the last signature without validating it, the
     count that record declares is kept alongside the validated record's, so a record carried in a comment cannot make
     the reader list more entries than the check allowed. It keeps the larger declared entry count. It does not trust
     the declared directory size, which the Zip reader ignores (the reader reads directory records from the declared
     offset for as long as they follow one another): the directory's extent is measured from the layout, as the position
     of the record that follows the directory (the Zip64 record when there is one, else the classic record) less the
     declared offset, for each record's offset. When a Zip64 record is present, a classic field holding 0xFFFF or
     0xFFFFFFFF defers to the Zip64 field (Zip specification 4.4.1.4). It then refuses, before the directory is listed,
     a container that declares more than `MaxPackageEntries` entries ("The {noun}'s package declares more than 100,000
     entries, beyond what DocDown reads safely, so the {noun} cannot be read."); one whose declared offset, or offset
     plus declared size, lies past the record that follows the directory, so a size understated to pass the cap or
     overstated past the package is never believed ("The {noun}'s package declares a list of entries (its central
     directory) that does not fit before the record that ends it, so DocDown cannot confirm safely how large that list
     is and does not read this {noun}."); and one whose measured extent is over `MaxCentralDirectoryBytes` ("The
     {noun}'s package has a list of entries (its central directory) larger than 64 MiB, beyond what DocDown reads
     safely, so the {noun} cannot be read."). Directory records the reader could still take from past the following
     record lie within the trailing records and the comment, at most about 64 KiB, which the cap's margin absorbs. It
     then lists the entries and refuses a container that lists more than `MaxPackageEntries`, as a backstop, before any
     entry is opened. A container that declares fewer entries than its directory holds is bounded by the Zip reader
     itself: .NET's `ZipArchive` throws as soon as it has listed one entry more than declared, so it lists at most the
     declared count plus one; the scan then leaves the container to the package reader, which fails on it the same way
     and reports it unreadable. The guard depends on that behavior of `System.IO.Compression`. Then reads every entry of
     the Zip container directly with `System.IO.Compression`, before anything parses one, so `[Content_Types].xml`, the
     relationship entries, the document properties, and parts no reader loads are all covered. An entry is XML when its
     content says so: after an optional UTF-8, UTF-16, or UTF-32 byte order mark (or the byte pattern of a UTF-16 or
     UTF-32 `<` without one) and whitespace, it starts with `<`. Its name and content type play no part. For each XML
     entry the prolog is read as characters, skipping the XML declaration, processing instructions, comments, and
     whitespace, up to the first element; a `<!DOCTYPE` met on the way is a DTD. No XML parser runs, so no DTD is ever
     processed. The first read of an entry takes at most `PrologFirstReadBytes`; an entry still undecided is read on in
     16 KiB blocks for at most `MaxPrologBytes` in all, and every byte read before the entry is decided is charged to
     `MaxPackagePrologBytes`. An entry still undecided at `MaxPrologBytes` is recorded as undecided, and one still
     undecided when the budget is used up stops the scan as over the budget. The rest of an XML entry is then counted,
     stopping one byte past `MaxPartXmlBytes`. An entry with neither compressed nor decompressed bytes is skipped
     without being opened, since it holds nothing to parse, and one pair of scratch buffers, rented once from the shared
     array pool, serves every entry, so the scan's allocations do not grow with the number of entries. A bytes array
     that is not a readable Zip container is left to the SDK.
  2. Refuses, in this order, with `InvalidDataException`: a DTD in any XML entry, with `DtdRefusalMessage`, an
     entry undecided at `MaxPrologBytes`, with `UndecidedPrologMessage`, or the prolog budget used up, with
     `PrologBudgetMessage` ("Reaching the first elements of the {noun}'s parts takes more than 128 MiB of reading in
     total, so DocDown cannot confirm safely that it declares no DTD and does not read this {noun}."; it names what was
     charged, the bytes read before each part was decided, which includes each part's whole first read, not only
     padding), whichever the scan meets first; XML
     entries that together exceed `MaxPackageXmlBytes` ("The {noun}'s XML decompresses to more than 1 GiB in
     total, beyond what DocDown reads safely, so the {noun} cannot be read."); and a content types or
     relationship entry over `MaxPartXmlBytes`, which cannot be set aside ("The {noun}'s package structure
     (its content types or relationships) decompresses to more than 256 MiB of XML, ..."). The noun is
     `document`, `workbook`, or `presentation`. The scan stops at the first DTD or undecided entry, so the DTD
     explanation is given whenever a DTD was found before anything the scan could not decide.
  3. Opens the package read-only with `System.IO.Packaging` and finds the main part: the target of the
     `officeDocument` package relationship, in the transitional or the Strict namespace. A package that cannot be
     opened is returned unchanged, so the SDK reports its own error as before.
  4. For every part other than a relationship part: an oversized part refuses the package when it is the main
     part ("The {noun}'s main part decompresses to more than 256 MiB of XML, ...") or a worksheet ("A worksheet
     of the {noun} decompresses to more than 256 MiB of XML, ..."), because a worksheet's sheet data is the
     workbook's content, and read as empty it would show a complete-looking workbook whose cells-left-out note
     understates the loss; any other oversized part is set aside by size, keeping the name of its root element,
     which is read from at most the part's first `MaxRootProbeBytes`; a root that cannot be read within that bound
     refuses the package ("The {noun} has a part whose XML decompresses to more than 256 MiB and whose root element
     DocDown cannot read within its first 1,114,112 bytes, ..."). Every other part the step 1 scan classified as
     XML, and any part the scan never saw as an entry of its own, is measured for depth: the scan is the single
     source of that classification, so leading whitespace cannot hide a part from the measurement. A too-deep main
     part refuses the package ("The {noun}'s main part nests its XML more
     than 256 levels deep, beyond what DocDown reads safely, so the {noun} cannot be read."), and any other
     too-deep part is set aside by depth. Every part is examined, not only those a reader is known to load, so no
     audit of the SDK's access points can miss one.
  5. Lists the relationships of the package and of every part. An internal relationship whose target resolves
     to a part name the package does not contain is dangling. An external relationship, and a target that does
     not resolve to a part name, are left alone, so the SDK keeps its own behavior for them.
  6. When nothing is set aside and no relationship dangles, returns the caller's bytes with no notes. When only
     relationships dangle, the rewrite copies the whole package, images included, so a package larger than
     `MaxRewriteBytes` is refused before that copy is made ("The {noun} has relationships to missing parts that
     DocDown must remove, but the {noun} is larger than 1 GiB, beyond what DocDown rewrites safely, so the {noun}
     cannot be read."). The copy holds the package's own bytes, so its size is the package's length. Editing only
     the relationship entry, without copying the others, was rejected: local headers, data descriptors, Zip64
     fields, and central-directory offsets make raw Zip surgery far riskier than the bound.
  7. Otherwise writes a copy in which each set-aside part holds only an empty root element of the same prefix,
     local name, and namespace, entry by entry at the Zip level: every kept entry is streamed from the original
     and each set-aside entry is written afresh, so an oversized part is never decompressed again (the package
     reader's update mode would load a whole entry into memory before replacing it). Every kept entry, binary
     entries included, is decompressed and compressed again (at `CompressionLevel.Fastest`, since the copy only
     lives in memory for the SDK), so the work is bounded by `MaxRewriteBytes` twice: the sizes the kept entries
     declare are summed before anything is written, and the bytes actually decompressed are counted while
     streaming, because a declared size can lie. Either over the budget refuses the package ("The {noun} has a part
     DocDown must set aside, but the rest of the {noun} decompresses to more than 1 GiB, beyond what DocDown
     rewrites safely, so the {noun} cannot be read."). How a runtime reads an entry whose declared size is false
     differs between .NET versions (some read a stored entry to its compressed length, some stop at the declared
     size, some fault), so the guard relies on none of them: before anything is written, a kept entry whose
     compressed size exceeds its declared size by more than a thousandth of it plus 1 KiB, more than Deflate's
     worst-case expansion of any honest entry, fails the rewrite; while streaming, the guard counts each kept
     entry's decompressed bytes itself and fails the rewrite as soon as they pass the size the entry declares. A
     failed rewrite refuses the package (see Error Handling). A runtime that stops at the declared size hands on
     no more than was declared and budgeted. The copy is written into one growing `MemoryStream` that starts at
     64 KiB (or the original's length, when smaller) and grows only as kept entries, each counted against the
     budget before it is written, are copied into it, so a rewrite refused for its budget, or one that replaces a
     large part with an empty one, never holds a buffer as large as the original; a rewrite that only removes
     dangling relationships copies the original whole, so its buffer starts at the original's length. Each
     dangling relationship is then deleted through `System.IO.Packaging` in that same stream, in place.
     The stream's own buffer (`GetBuffer()`) and length are handed on, never a `ToArray()` copy, and the guard
     keeps no reference to the original once the copy is written, so apart from the caller's array one copy of
     the package is alive. Not rewriting at all, by giving the SDK a part-filtering `Package` or stream that
     substitutes the empty root on the fly, was considered and rejected: it would have to reimplement the
     package reader's part, content type, and relationship handling behind the SDK's back, a far larger surface
     to get wrong than one bounded copy. The result carries one note per reason, for example "1
     header part was not read because its XML nests more than 256 levels deep, beyond what DocDown reads
     safely." or "1 comments part was not read because its XML decompresses to more than 256 MiB, beyond what
     DocDown reads safely." Each lists the counts by role in the fixed table order, other parts last. A further
     note reports the removed relationships, for example "1 relationship in the package points to a part that is
     missing, so that item was skipped." It names neither the parts nor the relationship types. Once a
     relationship is gone, any reference to its id is undeclared, which every reader already skips.
- **`static void ThrowIfDtd(byte[] package, string documentNoun)`** — the DTD refusal alone, for the Visio
  reader: runs step 1's scan without counting sizes and throws `InvalidDataException` with `DtdRefusalMessage`
  for a DTD, or with `UndecidedPrologMessage` for an entry undecided at `MaxPrologBytes`, so the Visio path fails
  closed exactly as `Prepare` does; a container over `MaxPackageEntries` or `MaxCentralDirectoryBytes`, and prologs
  over `MaxPackagePrologBytes`, are refused the same way. The internal `ThrowIfDtdWithin` takes the scan limits.
- **`static bool ContainsDtd(byte[] package)`** — step 1's DTD check on its own: whether any Zip entry is XML by
  its content and declares a DTD before its first element. It reads each entry only as far as its first element
  (at most `MaxPrologBytes` of prolog); an undecided entry is not reported by it, but `ThrowIfDtd` and `Prepare`
  refuse one. Bytes that are not a readable Zip container carry no identifiable DTD.
- **`static string DtdRefusalMessage(string documentNoun)`** — the one explanation every reader uses: "The {noun}
  contains a DTD (a document type declaration). DocDown refuses DTDs for safety, because they can define
  entities that read other files or expand without limit, so it does not read this {noun}." It names no part.
- **`static string UndecidedPrologMessage(string documentNoun)`** — the explanation for an entry undecided at the
  bound: "The {noun} has a part that starts with more than 1 MiB of whitespace, comments, or declarations before
  its first element, so DocDown cannot confirm safely that it declares no DTD and does not read this {noun}." It
  names no part.
- **`static bool ExceedsDepthLimit(Stream xml, out XmlQualifiedRoot? root)`** — streams one part through an
  `XmlReader`, which keeps only the current element path, and returns at the first element deeper than the
  limit, so measuring can neither recurse nor read the rest of a deep part. Its reader prohibits DTDs and has no
  resolver; a package reaches it only after step 1 found no DTD.

Preconditions: a non-null package and a non-blank noun. Postconditions: no XML entry of the package declares a
DTD; no part of the returned bytes nests deeper than the depth limit or exceeds the per-part size cap, and its
XML does not exceed the package cap, unless the guard could not open or read the package or that part; no
internal relationship of the returned bytes names a missing part, unless the guard could not read it or write
the copy; and the input array is never modified.

### Error Handling

- **A DTD in any XML entry** — `InvalidDataException` with `DtdRefusalMessage`, decided before anything parses
  the package. Core reports it as an unreadable document with the message as its explanation. No other failure
  carries this message.
- **A container declaring or listing more than `MaxPackageEntries` entries** — `InvalidDataException` naming the
  limit, from the declared count before the central directory is listed, or from the listed count before any entry
  is opened.
- **A central directory over `MaxCentralDirectoryBytes`** (measured from the layout) — `InvalidDataException` naming
  the cap, before the directory is listed.
- **A declared central directory that does not fit before the record that follows it** (no end-of-central-directory
  candidate validates) — `InvalidDataException` explaining that its size cannot be confirmed, before the directory is
  listed; a declared size is never believed against the layout, and a fake record in a comment is passed over for the
  genuine record before it rather than refused.
- **A container declaring fewer entries than it holds** — not refused by the guard: .NET's `ZipArchive` throws once
  it has listed one entry more than declared, so the scan leaves the container to the package reader, which fails on
  it the same way, and Core reports the document unreadable.
- **Prologs over `MaxPackagePrologBytes`** — `InvalidDataException` with `PrologBudgetMessage`: the entry still
  undecided cannot be shown to be free of a DTD within the budget, and an entry met once fewer bytes remain than
  telling its encoding takes is not read at all.
- **A relationship-only rewrite of a package over `MaxRewriteBytes`** — `InvalidDataException` naming the budget,
  before the copy is made.
- **An entry undecided at `MaxPrologBytes`** — `InvalidDataException` with `UndecidedPrologMessage`: the entry
  cannot be shown to be free of a DTD within the bound, so it fails closed rather than being guessed at.
- **XML over the package cap, or a structure entry, the main part, or a worksheet over the per-part cap** —
  `InvalidDataException` naming the cap.
- **Main part too deep** — `InvalidDataException` naming the depth limit.
- **A set-aside rewrite over `MaxRewriteBytes`** — `InvalidDataException` naming the budget, whether the kept
  entries' declared sizes or the bytes actually decompressed exceed it. No part of the copy reaches the SDK.
- **A set-aside part that cannot be set aside** — when writing the copy fails, `InvalidDataException` naming the
  depth limit (or, when no part was too deep, the size cap) with the fault as its inner exception. A kept entry
  whose compressed data is larger than its declared size allows, or that decompresses to more than it declares,
  fails the copy this way on every runtime. A set-aside
  part never reaches the SDK.
- **Dangling relationships that cannot be removed** — when writing the copy fails and nothing is set aside, the
  original bytes are handed on with no notes, so the SDK reports the missing part exactly as it did before.
- **A source whose relationships cannot be read, or a target that is not a part name** — left alone, and the
  other sources are still surveyed.
- **A container that is not a readable Zip, or a package that cannot be opened or listed** — handed on
  unchanged. The SDK opens and lists it the same way, meets the same fault, and reports it as it always has.
- **An entry that faults while decompressing** — contributes what was read before the fault: the package reader
  meets the same fault at the same point, before it could parse anything further.
- **A part that cannot be read or is not well-formed** — treated as within the depth limit, and the other parts
  are still measured, so a damaged secondary part cannot hide a deep main part. The SDK parses the same bytes in
  the same order and fails at the same point, before it could reach any nesting the measurement did not see. An
  oversized part whose root element cannot be read within `MaxRootProbeBytes`, for any reason, refuses the
  package with `InvalidDataException`, because such a part must neither reach the SDK nor be handed on unchanged.
- **A main-part relationship whose target is not a part name** — no main part is assumed, so a too-deep or
  oversized part is emptied rather than refused; either way it never reaches the SDK.
- Null or blank arguments are rejected with `ArgumentNullException` or `ArgumentException`.

### Dependencies

- **System.IO.Packaging** (OTS) — `Package.Open` read-only to list and stream the parts, and read-write on a copy to
  delete a relationship in place; `GetRelationships` and `PartExists` to find a relationship whose target part is
  missing; `PackUriHelper` to resolve and compare part names. See the *System.IO.Packaging* OTS design.
- **System.IO.Compression** (.NET runtime) — `ZipArchive` to read every entry of the container, including the
  content types and relationship entries, and to write the copy in which a set-aside part is emptied.
- **System.Text** (.NET runtime) — the UTF-8, UTF-16, and UTF-32 decoders the prolog scan reads characters with.
- **System.Xml** (.NET runtime) — `XmlReader` to measure a part's depth and read a root element's name without
  building a tree, and `XmlWriter` to write an empty root element.

### Callers

`WordOpenXmlReader.Read()`, `ExcelOpenXmlReader.Read()`, and `PowerPointOpenXmlReader.Read()` call `ReadAllBytes()` and
`Prepare()` right after their own pre-checks, before the SDK opens anything, open the SDK on
`PreparedPackage.OpenRead()`, and carry `PreparedPackage.Notes` on their models as `PackageNotes`, which the matching
content emitter reports as extraction notes. Their extractors hand them a read-only stream that exposes the array the
source was buffered into, so `ReadAllBytes()` reuses that array. They never inspect a parser error for a DTD: the
guard has already decided. `VisioPackageReader.Read()` calls `ReadAllBytes()` and `ThrowIfDtd()` before
`System.IO.Packaging` opens the drawing, and its extractor hands it an exposed buffer the same way. It needs neither
the depth guard nor the size caps: it parses with LINQ to XML, which reads iteratively and
does not exhaust the stack on deep nesting (see *VisioPackageReader*).
