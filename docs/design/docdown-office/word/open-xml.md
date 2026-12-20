## OpenXml Subsystem

![DemaConsulting.DocDown.Word Structure](WordView.svg)

### Overview

The OpenXml subsystem is the managed Word extraction backend. It reads a `.docx` package through
the Open XML SDK, populates the shared `WordDocumentModel`, and hands the model to
`WordContentEmitter`, which routes every byte and report through the sink. The subsystem is fully
managed, carries no native asset, and is deployable anywhere the .NET runtime is.

The subsystem exists because two responsibilities are cleanly separable: the extractor the engine
selects and probes (`WordOpenXmlExtractor`), and the SDK-to-model translation whose surface is
substantial and whose scope is bounded (`WordOpenXmlReader`, with `WordOpenXmlImageReader`
and `WordRevisionScanner` factored out: image resolution is scoped to an `OpenXmlPartContainer` rather than to
the document as a whole, and revision scanning is a separate read-only pass).

### Interfaces

| Interface | Direction | Format | Constraints |
| --------- | --------- | ------ | ----------- |
| `IDocumentExtractor` | Inbound, from the engine | .NET interface | Cheap no-I/O availability probe |
| `ISelfValidating` | Inbound, from the engine | .NET interface | Enumeration is cheap; case bodies do the work |
| `DocumentSource` | Inbound, from Core | .NET record | Buffered before opening because a stream source may not seek |
| `IExtractionSink` | Outbound, via `WordContentEmitter` | .NET interface | The only output channel |
| `WordDocumentModel` | Outbound, from the reader | .NET record | The pivot between reading and rendering |
| `WordprocessingDocument` | Internal | Open XML SDK | Opened read-only |

### Design

**The extractor descriptor.** `WordOpenXmlExtractor` declares `Id = "word-openxml"`,
`DisplayName = "Word (Open XML SDK)"`, `SupportedFormats = [Docx]`, and `Priority = 10`.
`ProbeAvailability()` returns `ExtractorAvailability.Available()` unconditionally, with no I/O:
the SDK is a managed assembly shipped inside this subsystem, so if the type can be constructed the
extractor can run.

**The extraction path.** `ExtractAsync()` reports two environment facts,
`word.backend = Open XML SDK (managed)` and
`word.pageRendering = not provided by this extractor`, buffers the source into memory, opens a
read-only `MemoryStream`, builds a fresh `WordOpenXmlReader`, and hands the resulting model to
`WordContentEmitter`. Normal completion returns `ExtractionOutcome.Produced`.

**The self-test set.** Two cases are exposed: `word.openxml.parseRoundTrip`, which reads the embedded document authored
in Microsoft Word, and passes
when the body contains content; and `word.pageRendering`, which reports a skip with a reason
because this subsystem does not attempt page rendering.

**The reader.** `WordOpenXmlReader` opens the package read-only, walks the body once, and produces
the model. It handles styled paragraphs (`Heading 1` through `Heading 9`, `Title`, and
`w:outlineLvl`), ordered and bulleted lists from `numbering.xml`, genuine tables built from
`w:tbl`, embedded images from `a:blip` and from legacy objects (`w:object`, `w:pict`,
`mc:AlternateContent`), tracked changes as redline markup (or the accepted view on request), comment content
through the comments part, and footnotes as inline references with trailing bodies. It also reads
metadata from the core and extended properties.

**The document-control build.** `BuildDocumentControl()` is the reader's headline correctness
step. It collects header and footer parts from every `w:sectPr`, renders each through the same
block walker as the body, strips page-numbering furniture by examining the field instruction's
first token, and deduplicates identical rendered content across sections. Empty and furniture-only
parts are omitted from the rendered section instead of being surfaced as content.

**The revision scanner.** `WordRevisionScanner` makes a read-only pass over the body, headers,
footers, and footnotes and returns every tracked change with its kind, author, date, location, and a
short snippet. The reader uses the result to decide whether to render redline markup, and the
emitter reports the count, distinct authors, and date range, with a count per part (body, headers and
footers, footnotes) stating that the total includes headers, footers, and footnotes. Every change
carries a location of part, heading path, and position.

**The table-of-contents detector.** `WordTocDetector` identifies the paragraphs of a generated table
of contents. The reader omits them from `content.md` (they only repeat headings already rendered, so
emitting them would add noise), the scanner flags tracked changes inside them, and the emitter reports
a "tables of contents skipped" content feature with the entry count and the tracked changes inside.
Block content controls that are not a table of contents are now read through rather than dropped.

**The symbol map.** `WordSymbolMap` translates a `w:sym` (a symbol font and a font code point) into
verified Unicode, so bullets, tick boxes, and similar glyphs stay visible in `content.md`. The reader
and the revision scanner both use it, so snippets agree with the rendered text. Anything it cannot
confirm becomes U+FFFD and is counted for an extraction note.

**The image reader.** `WordOpenXmlImageReader` resolves a drawing's `r:embed` relationship within its containing part,
returning a `WordImageRef` that carries the complete part bytes, content type, selected name or description text, and
source URI. A relationship id that its part does not declare, or that does not resolve to an image part, yields `null`.
It builds no image hint: the passthrough `ImageHint` is built by `WordContentEmitter.HintFor()` when the emitter adds
the image through the sink.

**Adverse cases.** The subsystem deliberately translates only the conditions it can name more
clearly than the SDK. The OLE compound-file signature that fronts a password-protected `.docx`
becomes a plain `WordExtractionException`, as does a package with no main document part. Other faults
such as malformed packages, truncated
parts, or relationships to parts missing from the package propagate to Core, which renders them as
unreadable output. A relationship id that a part does not declare at all (a dangling image or header
reference) is skipped locally, because it costs only the item it names.
Translating everything locally would duplicate Core's failure machinery and discard the SDK's own
explanation.

**The exception type.** `WordExtractionException` is a public sealed exception (declared in
`WordOpenXmlReader.cs`) with the standard three constructors. It is the one type this subsystem
raises intentionally, and it is public so Core and hosts can recognize it by type; only the reader
throws it.

**Self-containment.** No Open XML SDK type reaches the host-facing surface. The extractor is public
because a host registers it indirectly, but its public members name Core types only. The reader and
image reader stay internal and are exposed to tests through `InternalsVisibleTo`;
`WordExtractionException` is the other public type.
