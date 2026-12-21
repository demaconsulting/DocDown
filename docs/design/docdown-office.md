# DemaConsulting.DocDown.Office System Design

`DemaConsulting.DocDown.Office` is the Microsoft Office extraction system for the DocDown output contract. It reads
Word documents, Excel workbooks, PowerPoint presentations, and Visio drawings, and writes what it
finds through the `IExtractionSink` the engine supplies. It is a separately distributed NuGet package
that a host registers explicitly alongside `DemaConsulting.DocDown.Core`.

## Why one package

Word, Excel, PowerPoint, and Visio were four packages, four test projects, and four registration
calls for what is, to a consumer, one decision: whether this host reads Microsoft Office documents.
They share a dependency, a release cadence, and an audience. Splitting them bought a consumer nothing
but four references to keep in step.

`AddOffice()` registers every backend in one call. The per-format methods remain: a service that only
ever sees spreadsheets can call `AddExcel()` and register one backend rather than four. That
granularity costs nothing to keep and would be real capability to lose.

The namespaces did not move. `DemaConsulting.DocDown.Word`, `DemaConsulting.DocDown.Excel`,
`DemaConsulting.DocDown.PowerPoint`, and
`DemaConsulting.DocDown.Visio` still exist and still hold the same types. One assembly containing four namespaces is
ordinary; renaming them would have been churn that served the packaging rather than the caller.

## Architecture

The system has four format subsystems. Each also reads its macro-enabled, template, and slide-show
Open XML variants (`.docm`/`.dotx`/`.dotm`, `.xlsm`/`.xltx`/`.xltm`, `.pptm`/`.potx`/`.potm`/`.ppsx`/`.ppsm`,
`.vstx`/`.vstm`) through the same backend as the base format; the variants differ only in the content type of
the main package part.

- **Word** — a managed Open XML SDK backend for `.docx`. See the *DemaConsulting.DocDown.Office Word Subsystem
  Design*.
- **Excel** — a managed Open XML SDK backend for `.xlsx`, including cached chart data and drawing
  annotations. See the *DemaConsulting.DocDown.Office Excel Subsystem Design*.
- **PowerPoint** — a managed Open XML SDK backend for `.pptx`. Page rendering is served by the
  separate, fully managed `DemaConsulting.DocDown.PowerPoint.Rendering` package rather than by a backend in this
  package. See the *DemaConsulting.DocDown.Office PowerPoint Subsystem Design*.
- **Visio** — a managed Open Packaging backend for `.vsdx` and `.vsdm`. Page rendering is served by
  the separate, fully managed `DemaConsulting.DocDown.Visio.Rendering` package rather than by a backend in this
  package. See the *DemaConsulting.DocDown.Visio Subsystem Design*.

The system also has two direct units. `OfficePackageGuard` is shared by the Word, Excel, and PowerPoint readers:
before anything parses a package, it reads every Zip entry, refuses the document when any XML entry declares a DTD
or when the package's XML is larger than its size caps, and keeps any part nested more than 256 levels deep, or
larger than 256 MiB, away from the Open XML SDK, refusing the document when that part is its main part (or, for
size, a worksheet) and emptying the part otherwise. In the same pass it removes every relationship that names a
part the package does not contain, which the SDK would otherwise treat as a failure of the whole document. The
Visio reader uses the guard's DTD refusal alone: it parses with LINQ to XML, which reads iteratively, and it checks
that a part exists before it opens it. See the *OfficePackageGuard* design. `OfficeDocDownBuilderExtensions` is
the registration seam described under *External Interfaces*.

Legacy binary formats — `.doc`, `.xls`, `.ppt`, and `.vsd` — are not supported and are reported as
unreadable rather than routed to a backend that cannot read them.

## External Interfaces

The package's entire consumer surface is its registration methods. `AddOffice` registers all four
backends; `AddWord`, `AddExcel`, `AddPowerPoint`, and `AddVisio` register one format's backend each.
Every other type is internal. No Open XML SDK type appears on the registration surface, so a host can
reference it without the SDK's types entering its compilation.

## Dependencies

- **DemaConsulting.DocDown.Core** — the output contract, the extractor abstractions, and the writers.
- **DocumentFormat.OpenXml** (OTS) — the managed Open XML SDK the Word, Excel, and PowerPoint readers
  are built on.
- **System.IO.Packaging** (OTS) — the OPC package reader the Visio backend uses directly, because a
  Visio part is not WordprocessingML, SpreadsheetML, or PresentationML and the SDK models none of
  them. `OfficePackageGuard` also uses it directly, to measure each part of a Word, Excel, or PowerPoint
  package and to remove a relationship to a missing part in a rewritten copy. The guard reads the raw Zip
  container, and empties a set-aside part, with the runtime's own `System.IO.Compression`.

No native asset ships in this package. Every backend is fully managed, so the package stays
runtime-identifier agnostic end to end.

## Risk Control Measures

- **Explicit registration.** Backends are registered from one explicit chain, with no reflection or
  assembly scanning, so single-file publishing cannot silently drop one and the active backend set
  stays a decision rather than an accident of deployment.
- **Self-tests read what the applications write.** Each backend's self-test extracts a document
  authored in the application whose format it reads, embedded in the package. A backend that
  synthesized its own document could only ever prove a library agreed with itself.
- **Nesting depth is refused before the SDK loads it.** The SDK and the Word reader's own walks load a part
  by recursion, and a stack overflow cannot be caught: one crafted or damaged document would end the host
  process. `OfficePackageGuard` measures every XML part with a streaming reader first, and no part nested more
  than 256 levels deep reaches the SDK. The main part makes the document unreadable with a plain explanation;
  any other part is emptied and reported in a note by role, never by part name, because part names are text the
  document controls.
- **A missing part costs only its own item.** A relationship that names a part the package does not contain is
  removed by `OfficePackageGuard` before the SDK loads the package, because the SDK would otherwise fail every
  relationship of the part that declares it. The item is skipped and a note gives the count, without naming the
  part.
- **Any DTD refuses the document, before anything parses it.** A DTD can define entities that read other files
  or expand without limit. The Open XML SDK and the package reader prohibit DTDs only in the entries they parse,
  and parse lazily, so a DTD in a part no reader loads would otherwise pass, and the chart and Visio readers parse
  XML themselves. `OfficePackageGuard` therefore reads every Zip entry of a Word, Excel, PowerPoint, or Visio
  package first, recognizes an XML entry by its content (after an optional byte order mark and whitespace it
  starts with `<`) rather than its name, and refuses the document when any declares a DTD, finding it without
  processing it. The explanation says the document contains a DTD, which DocDown refuses for safety, and is given
  exactly when a DTD was found, never for another failure. Every XML loader DocDown writes itself also prohibits
  DTDs and sets no resolver, so none would expand an entity even on its own.
- **Decompressed size is capped before the SDK loads it.** A Zip container compresses repeated XML about a
  thousandfold, and the SDK materializes a part whole, so a small file can exhaust memory before any text limit
  applies. `OfficePackageGuard` counts each XML entry's decompressed size while streaming it: a Word, Excel, or
  PowerPoint package whose XML exceeds 1 GiB in total, or whose main part, a worksheet, or a structure entry
  exceeds 256 MiB, is unreadable with a plain explanation, and any other part over 256 MiB is emptied and
  reported in a note by role.
- **The guard's own work is bounded across the package.** The number of Zip entries (100,000) is checked from what
  the container declares, and the size of the central directory (64 MiB) from where the container's records place
  it (a declared size that does not fit that layout is refused, never believed), before its directory is read into
  memory;
  the prolog bytes the DTD check reads are bounded across all entries (128 MiB), not only per entry; and a rewrite
  that only removes dangling relationships, which copies the whole package, is bounded by the same 1 GiB budget as a
  set-aside rewrite. Each refuses the package with a plain explanation.

## Data Flow

The engine selects a backend, and the backend reads the document into a format-specific model, emits
markdown through the sink, and writes any embedded images.

## Error Handling

`AddOffice`, like each per-format registration method, throws `ArgumentNullException` when the builder
is `null`; it has no other failure mode, because registration only records a backend. A document that
cannot be read — a legacy binary format, a corrupt package, or a protected file — is not an error of
this package: the selected backend reports it as an unreadable extraction through the engine, and the
engine reports it as an outcome rather than throwing.

## Design Constraints

- The package reports what a document contains and where the extracted pieces are. It does not grade,
  score, or classify that content.
- An absence the reader looked for is reported as a count, including zero. It is never reported as a
  verdict about the document.
- No part nested more than 256 levels deep is loaded by the Open XML SDK. The limit is a named constant,
  `OfficePackageGuard.MaxElementDepth`, chosen with a margin of several times below the depth that exhausts a
  default thread stack and more than ten times above the depth of ordinary documents.
- No XML entry larger than 256 MiB, and no package whose XML exceeds 1 GiB in total, is loaded by the Open XML
  SDK. The caps are named constants, `OfficePackageGuard.MaxPartXmlBytes` and
  `OfficePackageGuard.MaxPackageXmlBytes`, tied to the 16,000,000-character text budget (sixteen bytes of XML for
  every character it allows) and to four parts at the per-part cap.
