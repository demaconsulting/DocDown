# DemaConsulting.DocDown.Tool Verification Design

This document describes the system-level verification strategy for `DemaConsulting.DocDown.Tool`, the `docdown`
command-line tool.

## Verification Approach

`DemaConsulting.DocDown.Tool` is verified through system-level integration tests in `DocDownToolTests.cs` and unit
tests per unit, all in `DemaConsulting.DocDown.Tool.Tests`, running on xUnit v3 against net10.0 and
net11.0. The tool is packaged for those two frameworks only, so the test project targets them alone; the
multi-framework matrix continues to apply to every library, where it carries meaning for consumers.

### The tool is driven in-process against a captured log

Every scenario runs the real tool through its own entry point — `Program.Run`, or `Program.Main` for
the exit-code and error paths — with `--silent --log <temp>`, and asserts on the captured log. This
is the same silence-plus-log mechanism the tool's own self-validation uses, so the tests exercise the
tool exactly as a scripted caller would rather than through a test-only seam. The document each
extraction consumes is a PDF generated at test time by PdfPig's document writer, so no binary fixture
is committed.

### The built-in help is run as a real process

The help scenarios run the built tool as a separate process, `dotnet DemaConsulting.DocDown.Tool.dll`
beside the test assembly, through the `Runner` helper, which merges standard output and standard
error into one combined output. The help examples are verified with the example runner of HelpCards.
It saves the source examples of each help card to a fresh scratch folder and calls a delegate for
each command example; the delegate copies the example input documents into that folder and runs the
built tool there with `Runner.RunInDirectory`, and the runner compares the exit code and the output
with the `exit` and `expect` values of the example.

### Extraction, backend inventory, and self-validation are all exercised end to end

The clean extraction scenario asserts the tool prints `Extraction produced the output layout.`, then
the absolute path to a `summary.txt` that exists on disk, and exits zero. The note-reporting scenario
asserts an extraction that records a note reports the short plain note count and preserves that note
in the summary and manifest. The unreadable-input scenario asserts the tool writes the engine's
explanation, not a stack trace, and exits non-zero. The self-validation scenarios run
`docdown --validate --results <file>` and re-parse the emitted TRX and JUnit files, confirming they
are well-formed, include the current Core self-tests, record the PDF page-rendering self-test as
not-executed, and surface the rendering backend's own self-test without reporting a failure.

## Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0, the frameworks the tool ships on
- **Filesystem**: a per-test `TempScratch` folder holds the generated input document and the
  extraction output
- **Inputs**: a PDF generated at test time; no committed binary fixtures and no network access. The
  help examples read the backends' self-validation probe documents, linked into
  `TestData/HelpExamples/` of the test output as `report.pdf`, `memo.docx`, `budget.xlsx`,
  `deck.pptx`, and `drawing.vsdx`, and two committed text files, `notes.txt` and `legacy.doc`
- **Mocking**: none; the tests drive the real tool, the real engine, and the real PDF backend
- **Isolation**: each test owns its temporary folder and its captured log, and cleans them on
  dispose. A folder that cannot be created is made by using an existing temporary file as the parent
  of the output path. The scenarios that assert on `--validate` output are the exception: they read
  one of three shared runs, since each assertion is about a run's output rather than about launching
  one.
- **Rendering**: these are the suite's only `--validate` runs through the real command line. Every
  render case they exercise is fully managed, so no Microsoft application is required or started.
  Unit-level assertions about `--validate` use a managed engine instead.
- **Concurrency**: the three `--validate` runs share a class fixture, so xUnit runs them one at a time
  within the class. The class captures the console, so it belongs to the `Console` collection, which
  runs with parallelization disabled. Every self-test case exercised is fully managed; there is no
  harness gate and no single-instance application to serialize.

## Acceptance Criteria

Per IEC 62304 §5.7.2, a system-level test run passes when:

- A generated PDF extracts cleanly, the tool reports that the output layout was produced, the tool
  prints an absolute `summary.txt` path that exists, and the process exits zero, on every operating
  system and runtime in the CI matrix.
- An extraction that records notes reports the note count in plain prose and preserves the note in
  the produced summary and manifest.
- An unreadable input writes the explanation for the unreadable outcome, with no stack trace, and
  exits non-zero.
- The registration chain the test builds registers exactly eight backends: PDF, PDF-rendering, Word,
  Visio, PowerPoint, Excel, PowerPoint-rendering, and Visio-rendering. The test lists the individual
  `Program.BuildEngine` itself, so the test verifies the chain the tool ships.
- `docdown --validate --results <file>.trx` and `--results <file>.xml` produce well-formed TRX and
  JUnit that re-parse, include `core.layout-invariance` and `core.manifest-schema`, and record the
  always-skipped page-rendering case as not-executed, distinct from a failure.
- The rendering backend's self-test case surfaces under `--validate` and is recorded without a
  failure outcome.
- `--list-backends` reports each backend as an identifier and display name line, a `formats:` line,
  and a `status:` line, with no capabilities line.
- The standard version and help commands print their expected output, and an unrecognized argument
  exits non-zero with a message and no stack trace.
- An option of the tool given where another option's value belongs is reported as a missing value
  with an `Error:` message and exit code 1.
- The log and results files are written into folders that did not exist, and a log or results folder
  that cannot be created is reported with an `Error:` message and exit code 1.
- The `help` command lists the topics with exit code 0, and exits with code 2 for an unknown topic.
- Every command example in the help cards gives the exit code and output that its card states.
- The tool project is configured to pack as a .NET tool with the command name `docdown`.
- Each of the four platform requirements is satisfied by a source-filtered result from the matching
  operating system or runtime.

## Test Scenarios

### A generated PDF extracts and prints the absolute summary path

**Test**: `DocDownTool_Extract_GeneratedPdf_PrintsAbsoluteSummaryPathAndExitsZero`

Proves the primary path: a generated PDF extracts cleanly, the tool reports that the output layout
was produced, the tool prints a fully qualified `summary.txt` path that exists on disk, and the
process exits zero. This is also the anchor for the platform requirements. Evidence for
`DocDownTool-Extraction` and, under source filters, the four `DocDownTool-Platform-*` requirements.

### A produced extraction reports recorded notes

**Test**: `DocDownTool_Extract_NoImages_ReportsRecordedNoteInSummaryAndManifest`

Proves an extraction that records a note still produces output, reports the plain note count, and
persists the note in both `summary.txt` and `manifest.json`. Evidence for
`DocDownTool-ExtractionNotes` and `DocDownTool-OptionMapping`.

### An unreadable input writes the explanation

**Test**: `DocDownTool_Extract_UnreadableInput_RendersStructuredFailureAndExitsNonZero`

Proves the tool writes the unreadable explanation for a missing document and exits non-zero, with no
stack trace reaching the output. Evidence for `DocDownTool-StructuredFailure`.

### The default engine registers the backends explicitly

**Test**: `DocDownTool_Build_DefaultEngine_RegistersBackendsExplicitly`

Proves the engine built by the internal `Program.BuildEngine` registers the expected eight-backend
set with no reflection, so a change to the tool's own chain is detected by this test. Evidence for
`DocDownTool-ExplicitRegistration`.

### Self-validation produces well-formed TRX and JUnit

**Tests**: `DocDownTool_Validate_ResultsTrx_ProducesWellFormedTrx`,
`DocDownTool_Validate_ResultsXml_ProducesWellFormedJUnit`

Prove `docdown --validate --results <file>` writes a results file that re-parses and carries the
current self-test union, including the current Core cases. These are also the transitive evidence for
the TestResults OTS item. Evidence for `DocDownTool-SelfValidation`.

### A skipped self-test is recorded as not-executed

**Test**: `DocDownTool_Validate_SkippedPdfRenderCase_RecordedAsNotExecuted`

Proves the always-skipped PDF page-rendering case is serialized as a not-executed outcome, distinct
from a failure — the property a traceability pipeline depends on. Also transitive evidence for the
TestResults OTS item. Evidence for `DocDownTool-SelfValidationSkipDistinct`.

### The rendering backend self-test is surfaced

**Test**: `DocDownTool_Validate_RenderingSelfTestCase_IsRecordedAndPasses`

Proves the rendering backend contributes its own self-test case under `--validate`, and that the case
is always recorded as passed, since CanvasNet.Pdf is always available. Evidence for
`DocDownTool-SelfValidation`.

### Registered backends are listed

**Test**: `DocDownTool_ListBackends_DefaultEngine_ListsPdfAvailable`

Proves `--list-backends` reports the registered-backends heading, omits a capabilities line, and
prints the expected identity, formats, and status lines for the PDF backend. Evidence for
`DocDownTool-BackendInventory`.

### The standard version and help commands

**Tests**: `DocDownTool_Version_PrintsInformationalVersion`, `DocDownTool_Help_PrintsUsageAndOptions`

Prove the standard DEMA version and help output. Evidence for `DocDownTool-StandardFlags`.

### An unrecognized argument exits non-zero without a stack trace

**Test**: `DocDownTool_BadArgument_WritesErrorAndExitsNonZero`

Proves an unrecognized argument makes `Program.Main` return 1 with an error message and no stack
trace. Evidence for `DocDownTool-ExpectedErrors`.

### An option name is not taken as an option value

**Test**: `DocDownTool_LogFlag_FollowedByOption_ReportsMissingValue`

Proves `docdown --log --silent`, run through `Program.Main`, prints
`Error: --log requires a filename argument` on standard error (with no parameter-name suffix, and
even though `--silent` is present, because argument errors are found before the context exists),
writes nothing to standard output, and returns 1. Evidence for `DocDownTool-ExpectedErrors`.

### Output files are written into folders that did not exist

**Test**: `DocDownTool_OutputFiles_MissingFolder_CreatesFolders`

Proves `docdown --silent --log <missing>/nested/docdown.log --version`, run through `Program.Main`,
creates the log folder and writes the version into the log, and that the shared JUnit validation run
wrote its results file into a folder that did not exist before the run. Evidence for
`DocDownTool-OutputFolder`.

### A log folder that cannot be created is an error

**Test**: `DocDownTool_LogFlag_FolderCannotBeCreated_ReportsError`

Proves a log path whose parent is an existing file makes `Program.Main` print
`Error: Failed to open log file ...` on standard error and return 1, with no stack trace. Evidence for
`DocDownTool-OutputFolder` and `DocDownTool-ExpectedErrors`.

### A results folder that cannot be created is an error

**Test**: `DocDownTool_ResultsFlag_FolderCannotBeCreated_ReportsError`

Proves a `--validate --results` path whose parent is an existing file, run through `Program.Run`
with `--silent --log`, records `Error: Failed to write results file:` in the log, writes no results
file, and exits 1 — an error found after the context exists, so `--log` records it. Evidence for
`DocDownTool-OutputFolder`.

### The help command lists the help topics

**Test**: `DocDownTool_HelpTopics_HelpVerb_ListsTopics`

Proves the `help` command, passed as the sole argument to the built tool, prints the `Help topics
(docdown help <topic>):` header followed by one `id  description` row for every root topic, prints no
banner, and exits with code 0. Evidence for `DocDownTool-HelpTopics` and the HelpCards OTS item.

### An unknown help topic is a usage error

**Test**: `DocDownTool_HelpTopics_UnknownTopic_ReturnsUsageError`

Proves the arguments `help no-such-topic` make the built tool exit with code 2 and name the topic in
its output. Evidence for `DocDownTool-HelpUnknownTopic`.

### Every help example gives the result its card states

**Test**: `DocDownTool_HelpExamples_AllCommandExamples_GiveStatedResults`

Builds the catalog that the tool ships and runs every command example of every card against the built
tool in a scratch folder; each run gives the exit code and output fragment that its card states, and at
least one command example exists. Evidence for `DocDownTool-HelpExamples` and the HelpCards OTS item.

### The produced package is a RID-agnostic .NET tool named docdown

**Test**: `DocDownTool_Package_IsRidAgnosticDotNetTool` (FileAssert, `packages` tag)

Inspects the `.nupkg` the build just produced, rather than the project's source metadata. Proves the
package is **runtime-identifier-agnostic**: the tool's assets sit under the literal `any` platform
folder (`tools/net10.0/any/…` and `tools/net11.0/any/…`, exactly two framework folders), and a
`DotnetToolSettings.xml` declares `Command Name="docdown"`. Evidence for `DocDownTool-Packaging`.

### The produced package carries no native assets

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Inspects the produced `.nupkg`, asserting nothing exists under `runtimes/`. Every backend reachable
from the tool, including the PDF page-rendering backend's `DemaConsulting.CanvasNet.Pdf`/
`DemaConsulting.CanvasNet` dependency, is fully managed, so the package should carry no native asset
at all. The check asserts against the packed artifact rather than the project file, for the same
reason as the RID-agnosticism test above: the claim is about what ships. Evidence for
`DocDownTool-PackagedFootprint`.
