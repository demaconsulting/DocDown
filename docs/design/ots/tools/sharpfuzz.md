## SharpFuzz

### Purpose

SharpFuzz is a pair of OTS items that let .NET code be fuzzed: the `SharpFuzz.CommandLine` dotnet tool (command
`sharpfuzz`), which instruments assemblies, and the `SharpFuzz` library, which runs a fuzz target inside the process
that the fuzzing driver starts. DocDown reads PDF and Office documents of any origin with its own code and with
third-party parsers; SharpFuzz lets a coverage-guided fuzzer (see *LibFuzzer*) see which branches of that code an
input reaches, so that the fuzzer can steer toward inputs that crash, hang, or exhaust the memory of an extraction.

### Features Used

- **Assembly instrumentation** (`dotnet sharpfuzz <assembly>`): rewrites an assembly in place so that it reports
  the branches it executes. It is applied to every DocDown assembly (including the tool, for its command-line
  parser) and to the third-party assemblies that parse documents: PdfKit, CanvasNet, the Open XML SDK, and
  `System.IO.Packaging`.
- **LibFuzzer entry point** (`SharpFuzz.Fuzzer.LibFuzzer.Run`): called once by the fuzz harness; it reads each
  generated input from the driver and passes it to the fuzz target as a span of bytes. An exception that escapes the
  target ends the process, which is how the driver recognizes a crash.

### Integration Pattern

The fuzz harness (`fuzz/DemaConsulting.DocDown.Fuzz`) is an executable outside the solution and outside the project
roots of `build.ps1`, so the build and the test runs never see it. It references the `SharpFuzz` package, at a plain
(minimum) version, and the DocDown projects; it reaches the internal command-line parser of the tool through
`InternalsVisibleTo`. The package reference is the only place where SharpFuzz appears in code: the fuzz targets
(`fuzz/DemaConsulting.DocDown.Fuzz/Targets`) are plain functions of a span of bytes, so they are also compiled into
`DemaConsulting.DocDown.Tool.Tests` and replayed there without SharpFuzz.

The `sharpfuzz` tool (`sharpfuzz.commandline`) is kept at the same version in `.config/dotnet-tools.json`; the single
NuGet Dependabot entry covers the repository root and the harness, and its one group bumps both together.
`fuzz/run-fuzz.ps1` publishes the
harness, copies the published folder, and instruments the copy:

1. The assemblies whose names start with `DemaConsulting.DocDown.`, `DemaConsulting.PdfKit.`,
   `DemaConsulting.CanvasNet`, or `DocumentFormat.OpenXml`, and `System.IO.Packaging.dll`, are instrumented; no other
   `System.*` assembly, `SharpFuzz*.dll`, or `dnlib.dll` is. **The assembly that holds the `LibFuzzer.Run` call must
   never be instrumented**: doing so crashes the process at start-up, and its name matches the DocDown prefix, so it is
   excluded by name. The code under test is therefore in separate assemblies, and the targets in the harness only call
   it.
2. The un-instrumented copy is kept for the replay mode, which needs no fuzzer.

Instrumented code fails with a `NullReferenceException` until `LibFuzzer.Run` has set up the shared coverage memory,
so the harness runs no instrumented code before the loop starts: the extraction engines of the document targets are
created on the first input. The project is built with `-p:TargetFrameworks=net10.0` because the DocDown projects
multi-target `net10.0` and `net11.0`, and a machine without the .NET 11 SDK cannot restore them otherwise. SharpFuzz
is a build-time and test-time tool of the repository only; it is never part of a DocDown package.

### Harness Design

The harness decides what counts as a defect, so its checks are part of this integration's design. `fuzz/README.md`
is the how-to (running, triage, findings) and points here for the design.

#### Targets

A target is one real DocDown code path driven by one input, registered by name in `FuzzTargets`; the name is
also the folder of its seeds under `fuzz/corpus`. Target names are matched case-sensitively by the harness, the
script, and the replay tests.

- `sniff`: `FormatSniffer.Detect` on arbitrary bytes; the bytes before a NUL byte, when there is one, are the file
  name. The detection must not throw, must return a format, and must restore the stream position.
- `image-dimensions`: `ImageDimensions.TryRead`. It must not throw, must report a positive size when it succeeds,
  and must report zero for both dimensions when it does not.
- `pdf`, `docx`, `xlsx`, `pptx`, `vsdx`: the full extraction engine on the input written to `input.<extension>` in
  a private sandbox (below). Each target registers only its own backend, plus its page renderer where rendering is
  cheap (PDF, PowerPoint, Visio), constructed exactly as the builder extensions of the tool construct them, and
  each wrapped in an observing decorator (below). The rendering targets request page images at 36 DPI for the
  first four pages; the page range also restricts the extraction, which bounds the cost of an execution.
- `cli`: `Context.Create`, the command-line parser of the tool, on the input decoded as UTF-8 and split on line
  feeds, then the projection onto extraction options. A command line rejected with an `ArgumentException` is
  handled by design. Every exact `--log` argument is replaced by `--results`, which takes one value the same way and
  opens nothing, so the fuzzer cannot create files.

#### Exception Policy

A target returns normally when the input was handled through one of DocDown's documented outcomes, and throws
otherwise; libFuzzer records the throw as a crash and the replay reports it.

- Any exception that escapes the code under test is a crash. `DocDownEngine.ExtractAsync` is documented to throw
  only for argument faults and cancellation.
- A result that breaks the documented contract throws `FuzzCrashException`: an undefined outcome, a produced result
  with a failure, an unreadable result without an explanation, a missing `summary.txt` or `manifest.json`, or any
  output outside the scratch folder.
- The engine contains every exception a backend throws as an `Unreadable` result, by design, and records only prose.
  To keep defects in DocDown's backends visible, each backend of a document target is wrapped in
  `ObservedExtractor`, a decorator over the public `IDocumentExtractor` contract: it records the exception that
  escapes the backend, with whether cancellation was requested, in an `AsyncLocal` scope of the execution, and
  rethrows it unchanged, so the engine behaves exactly as without it. No internal hook and no change to DocDown
  is needed. After the engine returns, `ExceptionPolicy` judges the recorded exception, and the target throws
  `FuzzCrashException` (carrying the exception) unless the policy accepts it.

`ExceptionPolicy` is an allow-list of malformed-input exceptions, decided by exception type and, for the entries
qualified by the code that raised the exception, by the *thrower*: the method of the first frame of the exception's
own stack trace outside `System.Private.CoreLib`, whose throw helpers and collections raise exceptions on behalf of
their caller. The message is never read. The contained exception must be accepted, and so must every exception in
its chain of inner exceptions, so a malformed-input exception that wraps a defect is a crash; `AggregateException`
and `TargetInvocationException` only carry other exceptions, so what they carry is judged instead. An entry that is
qualified by its thrower stops matching when the library moves the throw, which makes the input a crash again for
review rather than silently widening the list. `OperationCanceledException` is accepted only when cancellation was
requested, which the harness never does.

The accepted exceptions, each with the code that may throw it and the reason:

- `XmlException`, from any thrower: a part that is not well-formed XML.
- `InvalidDataException`, from any thrower: damaged compressed or archive data, and DocDown's own report of a PDF
  it cannot open.
- `FileFormatException`, from any thrower: `System.IO.Packaging`'s report of a damaged package.
- `OpenXmlPackageException`, `InvalidMCContentException`, and `NamespaceNotUnderstandException`, from any thrower:
  the Open XML SDK's reports of a package or a markup compatibility declaration it cannot accept.
- `PdfException` and its derived types, from any thrower: PdfKit's reports of a malformed, encrypted, unsupported,
  or license-restricted document.
- `WordExtractionException`, `ExcelExtractionException`, `PowerPointExtractionException`, and
  `VisioExtractionException`, from any thrower: the Office backends' own reports of a document they cannot read.
- `InvalidOperationException` thrown by the Open XML SDK's `OpenXmlPart`: the report that a relationship targets a
  part the package does not contain.
- `ArgumentException` thrown by `System.IO.Packaging`'s `ContentType` or `PackUriHelper`: a content type or a part
  name in the package that breaks the packaging grammar.
- `NotSupportedException` thrown by `System.IO.Compression`: a zip entry encrypted with a method the zip reader does
  not support.
- `FormatException` and `OverflowException` thrown by an Open XML SDK simple value type (`OpenXmlSimpleType`), and
  `FormatException` thrown by `XmlConvert`, which some of those types parse with: a typed attribute whose text is not
  a valid value of its schema type. Such a document is schema-invalid, and reporting it as unreadable is the
  documented outcome.
- `ArgumentException` or `NotSupportedException` thrown by the XML reader, as the inner exception of an
  `XmlException`: an encoding named in an XML declaration that .NET does not know or does not support.
The policy also holds a separate, shorter list of *known upstream defects*: exceptions that a third-party library
raises on malformed input where a malformed-input exception is due. Each entry is as narrow as its thrower allows,
is kept by a `regression-*.seed` that replays it, and is removed when the library is fixed. The engine contains each
of them as an `Unreadable` result, so a user sees a clean explanation.

The known upstream defects:

- `ArgumentOutOfRangeException` thrown by `System.IO.Packaging`'s internal `PackageXmlStringTable`: the
  core-properties parser looks an element it does not know up in its name table without a range check. Kept by
  `docx/regression-core-properties-id-range.seed`.
- `ArgumentException` thrown by `System.IO.Packaging`'s internal `ZipPackage.ContentTypeHelper`: a
  `[Content_Types].xml` that names one part in two `Override` elements reaches an unchecked dictionary insertion.
  Kept by `vsdx/regression-duplicate-content-type-override.seed`.
Not observed: the fault-isolation points inside the backends, where a failure costs one item rather than the
document (a page that cannot be rendered, an annotation that cannot be read), record a note and continue. The
harness sees only the exception that reaches the engine; an exception contained at such a point is not judged,
except for resource exhaustion (below).

With `FUZZ_REPORT_CONTAINED=1`, a document target also writes, once per distinct exception type and first message
line, what a backend threw and its thrower. This is a triage aid; it never changes the verdict.

#### Resource Exhaustion

A hang, an out-of-memory condition, and a stack overflow cannot be caught. They are found by the limits of the
driver, all set by `run-fuzz.ps1`: an input that runs for 30 seconds is a hang, the resident memory limit is
4096 MB, and the .NET heap is capped (`DOTNET_GCHeapHardLimit`, 4 GiB) so that a runaway allocation becomes an
`OutOfMemoryException` instead of a stalled machine. The longest input is 256 KiB for the document targets and
64 KiB for the others. Because the engine and the page-rendering pipeline contain an `OutOfMemoryException` or an
`InsufficientExecutionStackException` like any other exception, `ResourceGuard` watches for both types with a
first-chance handler scoped to the execution (an `AsyncLocal` scope, so a concurrent extraction is never seen) and
the target reports them as a crash after the engine returns. The replay tests enforce a deadline of 30 seconds per
seed; they do not isolate memory exhaustion, which the libFuzzer runs catch.

#### Sandbox

Each execution of a document target has a private folder, `{temp}/docdown-fuzz/{process id}/{execution}/box`, that
holds the input file and the scratch folder, which does not exist when the extraction starts. After the extraction,
`FuzzSandbox` checks containment: every path of the result resolves inside the scratch folder and names a file;
nothing exists in the whole per-process folder other than the input file, the scratch folder, and the folders of
other live executions (the replay tests may run several at once); nothing in the scratch folder is a link; and the
input file is unchanged. The scope of this check is deliberately narrow: the harness detects a write outside the
scratch folder within the per-process folder, and any output path the engine reports. It does not watch the rest of
the file system, so a write to any other absolute path that the result does not report is not detected by the
harness. Writes elsewhere are guarded by DocDown's path-containment design instead (every output goes through
`ExtractionSink` and `ScratchFolder`, which reject a path that escapes the scratch folder) and by the unit tests of
those types. The execution folder is deleted afterwards, best effort; a folder that cannot be deleted is
remembered and not reported later. The per-process folder is removed when the harness first uses it (a folder left
by an earlier process with the same id) and when the process exits normally.

#### Checksum Repair

The Office seeds are re-packed with stored (uncompressed) zip entries so that their XML is visible to the mutations
and the dictionaries. A zip reader that validates the CRC-32 of an entry would reject almost every mutation of the
XML before the Open XML or Visio parser sees it, so the Office targets recompute the CRC-32 of every stored entry of
the input first (`ZipCrcRepair`); deflated entries and every other byte are left untouched, and a damaged checksum
is the zip library's concern and is not fuzzed. The repair accepts any bytes and never throws: an input shorter than
the 22-byte end of central directory record is returned unchanged before any search, and every offset and length
read from the input (the directory offset, each central and local header, the name and extra field lengths, and the
entry size) is bounded against the input before it is used, so an entry it cannot follow is left as it is.
libFuzzer saves a crash input as it generated it, before this
repair; replaying it through the target (the replay mode or the replay tests) applies the same repair
automatically, and a unit test that reads a saved input directly must apply `ZipCrcRepair.Repair` first.
