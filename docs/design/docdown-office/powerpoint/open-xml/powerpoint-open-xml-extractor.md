### PowerPointOpenXmlExtractor

![DemaConsulting.DocDown.PowerPoint Structure](PowerPointView.svg)

### Purpose

`PowerPointOpenXmlExtractor` is the managed PowerPoint backend the engine selects and invokes for a
`.pptx` content extraction. Its single responsibility is orchestration: it exposes the selection
surface the engine uses, answers the availability probe unconditionally, records the environment facts,
buffers and opens the deck, hands the stream to `PowerPointOpenXmlReader`, and delegates every output
artifact to `PowerPointContentEmitter`. It writes no bytes itself and constructs no output path,
because Core's sink is the only output channel.

### Data Model

`PowerPointOpenXmlExtractor` is a `public sealed class` implementing `IDocumentExtractor` and
`ISelfValidating`. It holds no per-extraction state, so one registered instance safely serves every
extraction.

- **`Id`** (`string`) — `powerpoint-openxml`; the stable key for selection, caller override, and
  manifest use.
- **`DisplayName`** (`string`) — `PowerPoint (Open XML SDK)`.
- **`SupportedFormats`** — `Pptx` plus the macro-enabled, template, and slide-show variants (`Pptm`, `Potx`, `Potm`,
  `Ppsx`, `Ppsm`). The legacy binary `.ppt` format is not supported by DocDown.
- **`PageRenderingApplicable`** — `true`; the backend participates in `.pptx` extraction requests
  even though rendered pages are not provided by this implementation.
- **`Priority`** (`int`) — `10`; higher than the PowerPoint.Rendering backend (`5`), so the managed backend is
  the default for normal content extraction.

### Key Methods

- **`ExtractorAvailability ProbeAvailability()`** — returns `Available()` unconditionally, performing
  no I/O. Postcondition: the available result leaves rendered-page support false. There is nothing to
  probe: the Open XML SDK is a managed assembly shipped inside this subsystem.
- **`ValueTask<ExtractionOutcome> ExtractAsync(DocumentSource source, IExtractionContext context)`** —
  reports two environment facts (`powerpoint.backend = Open XML SDK (managed)` and
  `powerpoint.pageRendering = not provided by this extractor`), buffers the source through
  `ReadSourceAsync`, opens a read-only `MemoryStream` over the buffered bytes, calls
  `PowerPointOpenXmlReader.Read` to produce a `PowerPointDeckModel`, delegates to
  `PowerPointContentEmitter.EmitAsync`, and returns `Produced` when extraction completes.
  Preconditions: both arguments non-null.
- **`IEnumerable<SelfTestCase> GetSelfTestCases()`** — returns two cases:
  - `powerpoint.openxml.parseRoundTrip`, which reads the embedded deck authored in Microsoft PowerPoint
    and passes when the model carries at least one
    slide. Embedding a probe PowerPoint itself authored is what makes the case prove this deployment
    can read what the real application emits, rather than that a library agrees with itself.
  - `powerpoint.pageRendering`, which reports a reasoned skip because the managed backend does not
    render slide images; rendering is provided by the optional `DemaConsulting.DocDown.PowerPoint.Rendering`
    package. A behavior this backend does not provide must not be reported as a pass or a
    failure.
- **`ReadSourceAsync`** (private) — copies the source into memory, because a stream-backed
  `DocumentSource` is not guaranteed seekable and the SDK's package reader must seek.
- **`RunParseRoundTrip`** (private) — the round-trip case body. It reads the embedded deck named by
  `ProbeResourceName`, a real `.pptx` authored in Microsoft PowerPoint; the case catches every
  exception and reports it as a failed result rather than
  throwing.

### Error Handling

Null arguments are rejected with `ArgumentNullException`. The reader translates a package it cannot
open or a missing presentation part into a `PowerPointExtractionException`; every other fault
propagates to Core, which converts it into an `Unreadable` result with the full output layout still
written. `OperationCanceledException` propagates. The self-test cases are the one exception to this
rule: a case reports every fault as a failed result rather than throwing.

### Dependencies

- **DemaConsulting.DocDown.Core** — `IDocumentExtractor`, `ISelfValidating`, `IExtractionSink`,
  `IExtractionContext`, `DocumentSource`, `ExtractionOptions`, `ExtractorAvailability`,
  `ExtractionOutcome`, `SelfTestCase`, `SelfTestResult`, `DocumentFormat`, and `EnvironmentFact`.
- **DocumentFormat.OpenXml** (OTS) — the managed reader this backend is built on.
- **`SelfTestProbe`** (Core) — loads the embedded probe deck the self-test reads.
- **PowerPointOpenXmlReader** — the SDK-to-model translation.
- **PowerPointContentEmitter** — the shared model-to-sink emission.

### Callers

The engine resolves and invokes this unit after selection. `PowerPointDocDownBuilderExtensions`
constructs it, through a factory, when a host builds an engine. The PowerPoint.Rendering package's
`PowerPointPageRenderingExtractor` also constructs and runs it by delegation.
