# DemaConsulting.DocDown.Tool System Design

![DemaConsulting.DocDown.Tool Structure](DocDownToolView.svg)

`DemaConsulting.DocDown.Tool` is the `docdown` command-line tool. It is the first executable in the family: a thin,
honest shell over `DemaConsulting.DocDown.Core` and the registered extraction backends that turns a document into
the DocDown output layout from a terminal or a pipeline, and that validates itself on demand. It is
distributed as a RID-agnostic .NET tool invoked by the command name `docdown`.

## Architecture

The system has three subsystems and one direct unit, following the DEMA tool house pattern:

- **Program** *(direct unit)* is the entry point. It first offers the arguments to the built-in
  `help` command, then reads the parsed context, dispatches in a fixed priority order, prints the
  banner and help, builds the engine through explicit backend registration, runs an extraction and
  reports its outcome, exposes the auxiliary `--list-backends` command, and translates expected
  failures (argument, operation, file-system, bad-data, and scratch-folder errors, listed in one
  predicate, `Program.IsExpectedError`) into a clean, message-only exit code 1.
- **Cli** *(subsystem)* owns the command line. **Context** parses and validates the arguments,
  projects the extraction flags onto the engine's options, and routes every line the tool emits to
  the console and an optional `--log` file, suppressing the console under `--silent` while always
  recording an error. **HelpCommand** answers the `docdown help` command from the help cards
  embedded in the tool assembly, through the HelpCards OTS library.
- **SelfTest** *(subsystem)* drives `--validate`. **Validation** prints an environment header, runs
  the tool's own functionality in-process and the union of self-test cases every registered backend
  contributes, and writes the outcome as TRX or JUnit. **SelfTestAdapter** maps Core's
  dependency-free self-test records into the `DemaConsulting.TestResults` object model.
- **Utilities** *(subsystem)* holds the helpers shared by the other subsystems. **PathHelpers**
  creates the missing folder of an output file; `Context` calls it before opening the `--log` file
  and `Validation` before writing the `--results` file, so every output file of the tool gets its
  folder the same way.

### Why registration is explicit

The tool builds its engine with one visible registration chain, in `Program.BuildEngine`:
`new DocDownBuilder().AddPdf().AddPdfRendering().AddOffice().AddPowerPointRendering()
.AddVisioRendering().Build()`. `AddOffice` registers the Word, Excel, PowerPoint, and Visio Open XML
backends, so the chain registers eight backends in all: `pdf`, `pdf-rendering`, `word-openxml`,
`excel-openxml`, `powerpoint-openxml`, `visio-openxml`, `powerpoint-rendering`, and `visio-rendering`.
There is no reflection and no assembly scanning. That is the fact that keeps single-file publishing
viable: a reflection-discovered backend would be invisible to the trimmer and absent from a
single-file image. `Validation` receives the engine `Program` builds, so the self-test union reflects
exactly what the tool actually runs.

### The dependency boundary that keeps Core clean

`DemaConsulting.TestResults` enters the dependency graph only in this tool, in the `SelfTestAdapter`
unit. Core defines its self-test contract (`ISelfValidating`, `SelfTestCase`, `SelfTestResult`,
`SelfTestStatus`) as plain records with no NuGet dependency, so it keeps its zero-runtime-dependency
posture; the adapter that turns those records into a serializable results model lives
here, on the tool side of the boundary. Neither Core nor the extraction backends references
`DemaConsulting.TestResults`.

## External Interfaces

| Interface | Direction | Format | Constraints |
| --------- | --------- | ------ | ----------- |
| Command line | Inbound, from a user or pipeline | Arguments | DEMA vocabulary plus DocDown extraction flags |
| Help command | Inbound, from a user or pipeline | Arguments | `docdown help [topic]`; see *Help Command* |
| Standard output / error | Outbound | Text | See *Error reporting and `--silent`/`--log`*; an error sets exit code 1 |
| `--log` file | Outbound | Text | Opened with immediate flushing; a missing folder is created |
| `--results` file | Outbound | TRX or JUnit XML | Extension selects the serializer; a missing folder is created |
| `DocDownEngine` | Inbound, from Core | .NET API | Extraction, backend inventory, and self-test surfaces |
| `DocDownBuilder` chain | Inbound, from Core and backends | .NET API | Explicit registration only; no discovery |
| `DemaConsulting.TestResults` | Outbound, from the tool | .NET API | Referenced only here; MIT, zero deps |
| `DemaConsulting.HelpCards` | Outbound, from the tool | .NET API | Referenced only here; serves the help cards |

### Help Command

`docdown help` prints the topic index, a `Help topics (docdown help <topic>):` header followed by one
`id  description` row per topic, and `docdown help <topic>` prints a topic card with its
examples; HelpCards adds `--example`, `--search`, and `--json`. The command returns exit code 0 for
success, 2 for a wrong help argument or an unknown topic, and 70 for a defective card catalog.
`help` must be the first argument: it is answered before the options are parsed, so `--silent` and
`--log` do not apply and no banner is printed, and a file named `help` is still extracted with
`--input help`.

### Error reporting and `--silent`/`--log`

This is the one statement of how errors meet `--silent` and `--log`; the help cards and the user
guide repeat it. Argument errors (an unknown option, an option without its value or with another
option of the tool in its place, a malformed value, and a missing `--input` or `--scratch`) and a
`--log` file that cannot be opened are found before the context exists, or outside it, so they are
always printed to standard error as `Error: {message}` and never logged. Every error found after the
context exists — an unreadable document, a failed self-test, a results file that cannot be written —
is reported through `Context.WriteError`: `--silent` hides it from the console, `--log` records it,
and the exit code is 1 either way. Any other expected failure that escapes to `Program.Main` (see
`Program.IsExpectedError`, for example a scratch path too long for the files the engine writes) is
printed to standard error like an argument error, with exit code 1.

Each output file the tool writes itself — the `--log` file and the `--results` file — has its
folder created first through `PathHelpers.CreateParentDirectory`. A folder that cannot be created is
reported like any other failure to open or write that file: the log file as an argument-time error,
the results file through `Context.WriteError`.

## Dependencies

- **DemaConsulting.DocDown.Core** — the engine, extraction options and results, the backend inventory surface, and
  the self-test seam. See the *DemaConsulting.DocDown.Core System Design*.
- **DemaConsulting.DocDown.Pdf** — the managed PDF extraction backend, added through `AddPdf`. See the
  *DemaConsulting.DocDown.Pdf System Design*.
- **DemaConsulting.DocDown.Pdf.Rendering** — the optional page-rendering backend, added through
  `AddPdfRendering`. It depends on the fully-managed `DemaConsulting.CanvasNet.Pdf`/
  `DemaConsulting.CanvasNet` packages and carries no native assets. See the
  *DemaConsulting.DocDown.Pdf.Rendering System Design*.
- **DemaConsulting.DocDown.Office** — the Office extraction backends (Word, Excel, PowerPoint, and
  Visio), added together through `AddOffice`. See the *DemaConsulting.DocDown.Office System Design*.
- **DemaConsulting.DocDown.PowerPoint.Rendering** — the PowerPoint page-rendering backend, added
  through `AddPowerPointRendering`. See the *DemaConsulting.DocDown.PowerPoint.Rendering System
  Design*.
- **DemaConsulting.DocDown.Visio.Rendering** — the Visio page-rendering backend, added through
  `AddVisioRendering`. See the *DemaConsulting.DocDown.Visio.Rendering System Design*.
- **DemaConsulting.TestResults** (OTS) — the test-results object model and the TRX/JUnit
  serializers, referenced only by this tool. See *TestResults* under the OTS integration design.
- **DemaConsulting.HelpCards** (OTS) — loads, validates, and serves the built-in help cards for the
  `help` command, referenced only by this tool. See *HelpCards* under the OTS integration design.

Every backend reachable from the tool is fully managed and runtime-identifier agnostic, so the
packaged `.nupkg` carries no native assets at all: `PackAsTool` places every tool asset under the
literal `any` platform folder (`tools/<tfm>/any/…`), and one package installs on every supported
RID from one `dotnet tool install`. This RID-agnostic property is proven against the produced
package artifact by `DocDownTool_Package_IsRidAgnosticDotNetTool`, and the absence of any native
asset is proven by `DocDownTool_Package_CarriesNoNativeAssets`, not merely asserted from project
metadata.

### Packaged footprint

- **Supported .NET runtimes only.** A tool is executed, never referenced, so the package is built for
  `net10.0` and `net11.0` only, with `RollForward=LatestMajor` carrying it onto later hosts.
  Installing the tool therefore requires a .NET 10 or later runtime. The libraries keep their
  `net10.0;net11.0` matrix, so this constrains only the command line.
- **No native assets.** Every dependency in the tool's graph, including the PDF page-rendering
  backend's `DemaConsulting.CanvasNet.Pdf`/`DemaConsulting.CanvasNet` packages, is fully managed, so
  there is nothing under `runtimes/` to trim or allow-list. This is enforced against the produced
  artifact by `DocDownTool_Package_CarriesNoNativeAssets`, so a future dependency that reintroduces
  a native asset fails the build rather than quietly inflating the package.

## Risk Control Measures

- **Reflection-free registration.** The engine is built from one explicit registration chain, so
  single-file publishing cannot silently drop a backend and the active backend set stays a decision
  the code states rather than a deployment accident.
- **Outcome reporting stays factual.** An unreadable document is reported by the engine as data, and
  the tool writes the failure explanation verbatim to standard error and exits non-zero; a produced
  extraction is reported as produced, with an optional note count and the summary path. The tool does
  not add a separate acceptability verdict.
- **The summary path is printed only when output exists.** `summary.txt` is printed only for a
  produced extraction, which keeps the success handle aligned with an output layout that was actually
  written.
- **Expected faults do not surface as defects.** Argument, operation, file-system, bad-data, and
  scratch-folder failures (`Program.IsExpectedError`) are caught and reduced to an `Error:` message
  and exit code 1; any other exception is re-thrown after being written to standard error, so a
  genuine defect is still recorded by the runtime.
- **The dependency boundary is one-directional.** `DemaConsulting.TestResults` is referenced only by
  this tool, keeping Core and the extraction backends free of it.

## Data Flow

1. `Main` offers the arguments to `HelpCommand.Default.TryRun`. When the first argument is `help`,
   the help command builds the card catalog, writes its answer to the console, and `Main` returns
   its exit code without creating a `Context`.
2. Otherwise `Main` builds a `Context` from the arguments — which parses and validates them and
   opens the log, creating its folder when missing — then calls `Run` and returns the context's exit
   code. An expected failure that escapes (see `Program.IsExpectedError`) is written to standard
   error as `Error: {message}` with exit code 1; any other exception is written as
   `Unexpected error: {message}` and re-thrown.
3. `Run` dispatches in priority order: version, then the banner and help, then `--list-backends`,
   then `--validate`, then extraction — executing only the highest-priority match.
4. For `--list-backends`, `Program` builds the engine, reads `GetBackends()`, and prints each
   backend as an identifier and display name line, a `formats:` line, and a `status:` line.
5. For an extraction, `Program` builds the engine, asks `Context` for the mapped options, and runs
   `ExtractAsync`. On `ExtractionOutcome.Unreadable` it writes `Failure.Explanation` to standard
   error and exits non-zero. On `ExtractionOutcome.Produced` it prints `Extraction produced the
   output layout.`, optionally prints the note count, then prints the absolute path to
   `summary.txt`.
6. For `--validate`, `Program` builds the engine and passes it to `Validation.Run(context, engine)`,
   which prints the header, runs the tool's own version and help checks
   in-process against a captured log, runs the engine's self-test union, maps each result through
   `SelfTestAdapter`, prints per-test lines, and writes the TRX or JUnit file when requested,
   creating its folder when missing.

## Design Constraints

- **The result-file name is load-bearing.** A traceability pipeline filters test results by a
  case-insensitive substring match against the result file's base name, so a `--validate` TRX must
  be named to contain the platform token a platform requirement filters on — for example
  `docdown-validate-windows.trx`. This is a property of how the emitted file is consumed, recorded
  here and in the verification design.
- **A skipped self-test satisfies nothing.** A skip is emitted as a not-executed outcome, distinct
  from a failure. It produces no false failure, but because a traceability pipeline does not count a
  not-executed result as executed evidence, a requirement whose only linked result is a skip is
  reported unsatisfied. Emitting skips is correct and safe; it is not a substitute for a real run.
- **No option is invented that the engine cannot honor.** Every extraction flag maps onto a real
  `ExtractionOptions` member, so the command line never promises behavior the library does not
  provide.
- **The scratch-folder surface is intentionally narrow.** `--overwrite` accepts only `clean` and
  `overwrite`, matching the two scratch-folder policies the engine now exposes.
- **Output folders are created in one place.** Every output file path the tool writes itself is
  passed to `PathHelpers.CreateParentDirectory` before the file is written, so a missing folder is
  created the same way for every output. The scratch folder is prepared by the engine, not the tool.
- **Option names are never option values.** An option that takes a value rejects any of the tool's
  own option names in its place, so `--log --silent` reports a missing value instead of creating a
  file named `--silent`; other values that start with `-` are still accepted.
