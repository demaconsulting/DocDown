## Program Verification Design

This document describes the unit-level verification strategy for `Program`, the tool's entry point and
priority-ordered dispatcher.

### Verification Approach

`Program` is verified through unit tests in `ProgramTests.cs` in `DemaConsulting.DocDown.Tool.Tests`,
with method names beginning with `Program_`. The unit is driven through its own public surface —
`Program.Run` for the dispatch and command paths, and `Program.Main` for the exit-code and
error-handling paths — with `--silent --log` capturing the output the tests assert on. The engine and
the PDF backend are real, not mocked, so the extraction and list-backends paths exercise the same code
the shipped tool runs.

The `catch (Exception)` re-throw in `Main` is a defensive branch for exceptions `IsExpectedError`
rejects: no ordinary input reaches it, and it carries no requirement of its own. It is documented
here rather than tested, consistent with the standard's allowance for defensive code without a linked
requirement; the classification that decides which path an exception takes is tested directly.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0, the frameworks the tool ships on
- **Inputs**: a PDF generated at test time; standard output and error captured with `StringWriter`
  for the `Main` paths
- **Isolation**: each test owns its temporary folder and captured log; a blocked log folder is made by
  using an existing temporary file as the parent of the log path. `ProgramTests` and `ContextTests`
  replace the process-wide console output, so both belong to the `Console` test collection, which
  disables parallelization, and never run at the same time as any other test

### Acceptance Criteria

Per IEC 62304 §5.5.2, a `Program` unit test run passes when the version and help commands print their
expected output; when dispatch is priority-ordered so a higher-priority flag wins; when an extraction
prints `Extraction produced the output layout.` and the absolute summary path; when an unreadable
input writes the failure explanation; when a missing required option and an unrecognized argument are
treated as expected errors with exit code 1, an `Error:` message without a parameter-name suffix, and
no stack trace; when a log file that cannot be opened and a scratch folder the engine refuses while
writing its output are likewise expected errors; when `IsExpectedError` accepts exactly the expected
failure types; and when `--list-backends` reports the PDF backend as an
identifier and display name line followed by `formats:` and `status:` lines, with no capabilities
line; and when `Main` answers the `help` command before the options are parsed and the usage
information ends with the pointer to the help command.

### Test Scenarios

#### The version command prints the informational version

**Test**: `Program_Run_VersionFlag_WritesInformationalVersion`

Proves the version query prints the assembly's informational version. Evidence for
`DocDownTool-Program-Version`.

#### The help command prints usage and options

**Test**: `Program_Run_HelpFlag_WritesUsageAndOptions`

Proves the help text names the usage line, the options heading, at least the `--input` option, and
the `docdown help [topic]` usage line, and that it ends with the pointer to the help command, so the
interface and the help topics are discoverable. Evidence for `DocDownTool-Program-Help` and
`DocDownTool-Program-HelpFooter`.

#### The help command is answered before the options are parsed

**Test**: `Program_Main_HelpVerb_PrintsHelpIndex`

Proves `Program.Main`, invoked with `["help"]`, which is not an option, prints the help topic index
(the `Help topics (docdown help <topic>):` header and one `id  description` row per root topic) and
no banner to the captured console output and returns 0. Evidence for
`DocDownTool-Program-HelpCommand`.

#### Dispatch is priority-ordered

**Test**: `Program_Run_PriorityOrder_VersionBeatsOtherCommands`

Proves that with version, help, and validate all requested, only the version prints — neither the help
text nor the banner appears — so a flag combination has a deterministic outcome. Evidence for
`DocDownTool-Program-PriorityDispatch`.

#### A produced extraction prints the summary path

**Test**: `Program_Run_Extraction_PrintsAbsoluteSummaryPath`

Proves the extraction reports that the output layout was produced, then prints a line that is a fully
qualified path ending in `summary.txt`, that the named file exists on disk, and that it lies under the
scratch folder the run targeted; the process exits zero. The asserted path is read from the tool's
output, not recomputed. Evidence for `DocDownTool-Program-Extraction`.

#### An unreadable input writes the explanation

**Test**: `Program_Run_UnreadableInput_RendersStructuredFailure`

Proves a missing document writes the engine's explanation and exits non-zero without throwing.
Evidence for `DocDownTool-Program-StructuredFailure`.

#### A missing required option is an expected error

**Tests**: `Program_Run_MissingInput_ThrowsArgumentException`,
`Program_Run_MissingScratch_ThrowsArgumentException`

Prove an extraction with no `--input`, and one with no `--scratch`, each raise an argument fault.
Evidence for `DocDownTool-Program-RequiredOptions`.

#### Explicit registration

**Test**: `DocDownTool_Build_DefaultEngine_RegistersBackendsExplicitly`

The engine registers the expected eight-backend set through the explicit builder seams. The test
calls the internal `Program.BuildEngine`, so it exercises the tool's own chain and cannot drift
from it. Evidence for
`DocDownTool-Program-ExplicitRegistration` (shared with the system-level scenario).

#### Expected errors exit non-zero without a stack trace

**Tests**: `Program_Main_UnknownArgument_WritesErrorAndReturnsOneWithoutStackTrace`,
`Program_Main_LogOpenFailure_ReturnsOneWithoutStackTrace`,
`Program_Main_UnknownArgument_ReportsErrorWithoutParameterName`,
`Program_Main_ScratchPathTooLongForOutput_ReportsErrorAndReturnsOne`

Prove end to end through `Program.Main` that an unrecognized argument (printed as
`Error: Unsupported argument '...'` with no `(Parameter` suffix), a log path whose parent is an
existing file (`Error: Failed to open log file ...`), and a scratch path short enough to be prepared
but too long for the manifest and summary file names (a `ScratchFolderException` from Core, printed
as `Error: The allocated path exceeds ...`) each make `Main` return 1 with an `Error:` message on
standard error and no stack trace or `Unexpected error`. Evidence for
`DocDownTool-Program-ExpectedErrors`.

#### The expected-failure classification

**Tests**: `Program_IsExpectedError_ExpectedFailure_ReturnsTrue`,
`Program_IsExpectedError_UnexpectedFailure_ReturnsFalse`

Prove `IsExpectedError` accepts `ArgumentException`, `InvalidOperationException`, `IOException` and
its subclasses (`FileNotFoundException`, `DirectoryNotFoundException`, `PathTooLongException`),
`UnauthorizedAccessException`, `FormatException`, `InvalidDataException`, and
`ScratchFolderException`, and rejects `NullReferenceException`, `NotSupportedException`,
`KeyNotFoundException`, and `OperationCanceledException`, which keep the unexpected-error path. The
end-to-end tests above cover the argument, operation, and scratch-folder failures; no DocDown input
raises a bare `IOException`, `UnauthorizedAccessException`, `FormatException`, or
`InvalidDataException` at the entry point, so those types are verified by this classification only.
Evidence for `DocDownTool-Program-ExpectedErrors`.

#### Registered backends are listed

**Test**: `Program_Run_ListBackends_ListsPdf`

Proves `--list-backends` names the registered-backends heading, omits a capabilities line, and prints
the expected identity, formats, and status lines for the PDF backend. Evidence for
`DocDownTool-Program-BackendInventory`.
