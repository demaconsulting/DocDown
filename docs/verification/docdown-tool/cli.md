## Cli Subsystem Verification Design

This document describes the verification strategy for the Cli subsystem, which parses and validates
command-line arguments, projects the extraction flags onto the engine's options, routes output to
the console and an optional log, and answers the built-in `help` command.

### Verification Approach

The Cli subsystem has two units. `Context` is verified through unit tests in `Cli/ContextTests.cs` in
`DemaConsulting.DocDown.Tool.Tests`, with method names beginning with `Context_`. The tests construct
a `Context` directly from an argument array and assert on the parsed choices, the projected options,
the output routing, and the argument faults raised for malformed input. No engine is involved: the
subsystem performs no extraction, so its verification is entirely about parsing, validation, mapping,
and output. `HelpCommand` is verified through unit tests in `Cli/HelpCommandTests.cs`, which create a
help command with `HelpCommand.Create` so that it writes to in-memory writers instead of the console.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0, the frameworks the tool ships on
- **Filesystem**: temporary log files, opened and read with a shared handle to observe immediate
  flushing; standard output captured with `StringWriter` for the silence scenario
- **Isolation**: each test owns its arguments and any temporary log

### Acceptance Criteria

Per IEC 62304 §5.5.2, a Cli subsystem test run passes when output is suppressed on the console under
silence but still written to the log, and the log is written into a folder that did not exist; when
an error sets the exit code even under silence and a run with no error reports success; when the
supported extraction flags project onto the engine's options; when `--overwrite` accepts only `clean`
and `overwrite`; and when an unrecognized argument, an option name given as an option value, a
removed scratch-policy token, a malformed option value, and an out-of-range heading depth are each
rejected with an argument fault; and when the `help` command prints a requested topic from the
built-in help cards.

### Test Scenarios

The subsystem's behavior is verified by the `Context` and `HelpCommand` unit scenarios below.

#### Output routing under silence

**Test**: `Context_WriteLine_SilentMode_SuppressesConsoleButWritesLog`

Proves silence suppresses the console write while the log write still happens. Evidence for
`DocDownTool-Cli-Output`.

#### The log file is written into a folder that did not exist

**Test**: `Context_Create_LogFlag_MissingFolder_CreatesLogFile`

Proves the missing folder of the log file is created and the log receives the written line.
Evidence for `DocDownTool-Cli-Output`.

#### An error sets the exit code even under silence

**Test**: `Context_WriteError_SilentMode_StillSetsExitCodeOne`

Proves the error flag is set regardless of silence, so a silenced run that failed still exits
non-zero. Evidence for `DocDownTool-Cli-Output`.

#### Supported extraction flags are mapped

**Test**: `Context_BuildExtractionOptions_SupportedFlags_MapOntoOptions`

Proves the supported extraction flags project onto the engine's options. Evidence for
`DocDownTool-Cli-OptionMapping`. A second test,
`Context_BuildExtractionOptions_AcceptChangesFlag_MapsOntoOption`, proves `--accept-changes` sets the
accepted-view option and that it is off by default.

#### Scratch-folder policy tokens are constrained

**Tests**: `Context_BuildExtractionOptions_SupportedScratchPolicyToken_MapsToMode`,
`Context_Create_RemovedScratchPolicyToken_ThrowsArgumentException`

Prove `--overwrite` accepts only `clean` and `overwrite`, maps them to the supported modes, and
rejects the removed tokens. Evidence for `DocDownTool-Cli-OptionMapping`.

#### Argument validation

**Tests**: `Context_Create_UnknownArgument_ThrowsArgumentException`,
`Context_Create_OptionFollowedByOption_ThrowsArgumentException`

Prove an unrecognized argument is rejected with an argument fault, and that one of the tool's own
option names given where an option value belongs is rejected as a missing value. Evidence for
`DocDownTool-Cli-ArgumentValidation`.

#### The help command prints a requested topic

**Test**: `HelpCommand_TryRun_TopicRequested_PrintsTopic`

Proves the arguments `help command-line`, offered to `HelpCommand.TryRun`, are answered with the
command-line topic and exit code 0. Evidence for `DocDownTool-Cli-HelpTopics`.

The full per-scenario detail for each of these is given in the *Context Verification Design* and the
*HelpCommand Verification Design*.
