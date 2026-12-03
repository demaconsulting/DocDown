### Context

![DemaConsulting.DocDown.Tool Structure](DocDownToolView.svg)

#### Purpose

`Context` owns the parsed command-line arguments and every channel the tool writes to. Its single
responsibility is the boundary between the raw argument vector and the rest of the tool: it produces
a validated set of choices, an `ExtractionOptions` projection of the extraction flags, and a pair of
output methods whose behavior `--silent` and `--log` control.

#### Data Model

`Context` is an `internal sealed class` implementing `IDisposable`, with a private constructor and a
static `Create` factory. Parsing is delegated to a nested `private sealed class ArgumentParser`.
The parsed choices are exposed as `private init` properties:

- The DEMA vocabulary — `Version`, `Help`, `Silent`, `Validate`, `ResultsFile`, and `HeadingDepth`
  (default 1) — plus `ListBackends` for the auxiliary command.
- The extraction flags — `Input`, `Scratch`, `RenderPages`, `IncludeEmbeddedImages` (default true),
  `Pages`, `Dpi`, `MaxImageDimensionPx`, `MaxImageBytes`,
  `AcceptTrackedChanges` (the `--accept-changes` flag, default false), and `ScratchMode`. The optional ones are
  nullable so an unset flag can be told apart from a flag set
  to its default.
- `ExitCode` returns 1 when any error has been reported, and 0 otherwise.

The log writer is a private `StreamWriter?` opened by `Create` when `--log` is given.

#### Key Methods

- **`static Context Create(string[] args)`** — validates the argument array, runs the nested parser,
  copies the parsed values into a new instance, and opens the log file if one was requested, first
  creating the log file's folder through `PathHelpers.CreateParentDirectory` when it is missing. An
  unrecognized or malformed argument surfaces as an `ArgumentException`; a log folder that cannot be
  created or a log file that cannot be opened surfaces as an `InvalidOperationException`.
- **`ExtractionOptions BuildExtractionOptions()`** — projects the parsed extraction flags onto a
  fresh options instance, writing only the options the caller set. `--overwrite` accepts only the
  `clean` and `overwrite` tokens, mapping them directly to the current scratch-folder modes.
- **`void WriteLine(string message)`** — writes to standard output unless `Silent`, and always to the
  log when one is open.
- **`void WriteError(string message)`** — sets the error flag unconditionally, writes to standard
  error unless `Silent`, and always to the log when one is open.
- **`ArgumentParser.ParseArgument`** (nested, private) — a `switch` over the argument, with
  `GetRequiredStringArgument`, `GetRequiredIntArgument(min, max)`, and `GetRequiredLongArgument(min,
  max)` helpers, and token parsers for the page range and the scratch policy,
  each throwing an argument fault on a malformed value, including a page range whose first page
  exceeds its last. The default case rejects an unsupported argument. `GetRequiredStringArgument`,
  which the other helpers call, treats a value that is one of the tool's own option names (the
  private `KnownOptions` set, kept in step with the `switch`) as a missing value, so `--log --silent`
  reports `--log requires a filename argument`; any other value, including one that starts with `-`,
  is accepted.

#### Error Handling

All argument and value validation happens at `Create` time and surfaces as `ArgumentException`, so a
bad command line fails before any work begins. Every argument fault is thrown without a parameter
name, so its message names the problem and has no `(Parameter '...')` suffix when `Program.Main`
prints it. A page range must have its first page no greater than its last page. A log folder that
cannot be created, or a log file that cannot be opened (`IOException`,
`UnauthorizedAccessException`, `ArgumentException` for a malformed path, `NotSupportedException`, or
`SecurityException`), is wrapped as an `InvalidOperationException` naming the log file. Both are
expected errors that `Program.Main` reduces to `Error: {message}` and exit code 1; they are found
before the context exists, so they are always printed and never logged. `Dispose` closes the log
writer.

#### Dependencies

- **DemaConsulting.DocDown.Core** — `ExtractionOptions` and the option value types the flags map onto: `PageRange`,
  and `ScratchFolderMode`.
- **PathHelpers** (Utilities) — `CreateParentDirectory` creates the folder of the log file. See
  *PathHelpers Design*.

#### Callers

`Program.Main` constructs a `Context` per invocation. `Validation` constructs additional contexts to
run the tool's own commands in-process with `--silent --log` during self-validation.
