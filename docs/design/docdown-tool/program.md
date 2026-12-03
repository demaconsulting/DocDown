## Program

![DemaConsulting.DocDown.Tool Structure](DocDownToolView.svg)

### Purpose

`Program` is the tool's entry point and the direct unit of the `DemaConsulting.DocDown.Tool` system. Its
responsibility is orchestration: hand the `help` command to `HelpCommand`, read the parsed context,
dispatch in a fixed priority order, print the banner and help, build the engine through the explicit
registration seam, run an extraction and report its outcome, expose the `--list-backends` auxiliary
command, and translate expected failures into a clean, message-only exit code 1.

### Data Model

`Program` is an `internal static class`. It holds no state beyond the reflected `Version` property,
which reads the assembly's `AssemblyInformationalVersionAttribute` on each access.

### Key Methods

- **`int Main(string[] args)`** — first calls `HelpCommand.Default.TryRun(args, out exitCode)`. The
  `help` command is not an option, so `Context.Create` would reject it; when the help command
  answers, `Main` returns its exit code (0, 2 for a wrong help argument or an unknown topic, or 70
  for a defective card catalog) without creating a `Context`. Otherwise it builds a `Context`, runs
  the logic, and returns the context's exit code. It catches every exception `IsExpectedError`
  accepts as an expected error — writing `Error: {message}` to standard error and returning 1 with
  no stack trace — and re-throws any other exception after writing `Unexpected error: {message}` to
  standard error, so a genuine defect is still recorded by the runtime.
- **`bool IsExpectedError(Exception ex)`** (internal, so tests can verify the classification) — the
  one predicate that lists the expected failures: `ArgumentException` (bad arguments, a missing
  `--input` or `--scratch`, a malformed path), `InvalidOperationException` (a log file that cannot be
  opened), `IOException` and its subclasses and `UnauthorizedAccessException` (file-system failures),
  `FormatException` and `InvalidDataException` (bad data), and Core's `ScratchFolderException` (a
  scratch folder the engine refuses while writing the manifest or summary, for example a path too
  long for those file names). The tool parses no JSON or XML itself and uses no network, so no parser
  or HTTP exception is listed; a change that adds one adds it here. Stateless and thread-safe.
- **`void Run(Context context)`** — the priority-ordered dispatch. It executes only the
  highest-priority match: version, then the banner and help, then `--list-backends`, then
  `--validate`, then extraction. This makes the outcome of any flag combination deterministic.
- **`PrintHelp`** (private) — writes the usage synopsis, `docdown [options]` and
  `docdown help [topic]`, and the option list, and ends with `HelpCommand.Default.Footer`, the
  pointer to the help command.
- **`RunExtraction`** (private) — requires `--input` and `--scratch`, rejecting a missing one with an
  argument fault; builds the engine through the explicit registration chain; asks the context for the
  mapped options; runs `ExtractAsync`; and reports. On `ExtractionOutcome.Unreadable` it writes the
  failure explanation to standard error and sets a non-zero exit; on `ExtractionOutcome.Produced` it
  prints `Extraction produced the output layout.`, optionally prints the note count, and then prints
  the absolute path to `summary.txt`, computed with `Path.GetFullPath` so it is always fully
  qualified.
- **`RunListBackends`** (private) — prints each registered backend's identifier and display name,
  supported formats, and availability from `DocDownEngine.GetBackends()`, which returns an
  `IReadOnlyList<ExtractorCandidate>`.
- **`BuildEngine`** (internal, so tests can exercise the shipped chain) —
  `new DocDownBuilder().AddPdf().AddPdfRendering().AddOffice().AddPowerPointRendering()
  .AddVisioRendering().Build()`, which registers eight backends (`AddOffice` adds the Word, Excel,
  PowerPoint, and Visio Open XML backends); the one explicit, reflection-free registration chain
  the whole tool uses. `RunExtraction`, `RunListBackends`, and the `--validate` path (which passes
  the engine to `Validation.Run(Context, DocDownEngine)`) all obtain their engine here.

### Error Handling

The expected failures are the ones `IsExpectedError` lists: argument faults (a missing required
option, an unrecognized flag, an option name in place of a value, a malformed value), operation
faults (a log file that cannot be opened, including its folder), file-system and bad-data failures,
and a scratch folder the engine refuses after preparation. `Main` reduces each to `Error: {message}`
on standard error and exit code 1. These are printed whether or not `--silent` is given and are not
logged, as the system design's *Error reporting and `--silent`/`--log`* describes. Every other
adverse extraction condition is returned by the engine as data, so the extraction path does not
throw for a bad document; it writes the explanation instead. The `catch (Exception)` re-throw is a
defensive branch for a genuinely unexpected fault, so a real defect is surfaced rather than
swallowed.

### Dependencies

- **Context** — the parsed arguments and the output routing. See *Context Design*.
- **HelpCommand** — `Main` offers the arguments to `HelpCommand.Default.TryRun` before the options
  are parsed, and `PrintHelp` writes `HelpCommand.Default.Footer`. See *HelpCommand*.
- **Validation** — the `--validate` driver. See *Validation Design*.
- **DemaConsulting.DocDown.Core** — `DocDownBuilder`, `DocDownEngine`, `ExtractionOptions`, `ExtractionResult`,
  `ExtractionOutcome`, `ExtractorCandidate`, and `ScratchFolderException`.
- **DemaConsulting.DocDown.Pdf**, **DemaConsulting.DocDown.Pdf.Rendering**,
  **DemaConsulting.DocDown.Office**, **DemaConsulting.DocDown.PowerPoint.Rendering**, and
  **DemaConsulting.DocDown.Visio.Rendering** — the explicit backend registration seams.

### Callers

`Program.Main` is the process entry point invoked by the .NET tool host. `Program.Run` is also
invoked in-process by `Validation` to exercise the tool's own commands during self-validation.
