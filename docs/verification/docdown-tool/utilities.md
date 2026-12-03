## Utilities Subsystem Verification Design

This document describes the verification strategy for the Utilities subsystem, which creates the
missing folder of an output file before the tool writes it.

### Verification Approach

The subsystem is verified through subsystem tests in `Utilities/UtilitiesTests.cs` in
`DemaConsulting.DocDown.Tool.Tests`, with method names beginning with `Utilities_`. The tests
run the workflow the tool's output-writing units follow — prepare the folder of an output file
through `PathHelpers`, then write the file — against the real file system, with nothing mocked. The
unit-level detail is verified by the `PathHelpers` unit tests; the callers' use of the subsystem is
verified by the `Context` and `Validation` unit tests and the system tests.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0, the frameworks the tool ships on
- **Filesystem**: a per-test `TempScratch` folder; a folder that cannot be created is made by using an
  existing file in that folder as the parent of the output path
- **Isolation**: each test owns its temporary folder; the tests do not touch the console, the current
  directory, or environment variables, so they run in parallel with other tests

### Acceptance Criteria

Per IEC 62304 §5.5.2, a Utilities subsystem test run passes when an output file can be written into
folders that did not exist before, and when an output path whose parent is an existing file raises an
I/O error before any file is written.

### Test Scenarios

#### An output file is written into a new folder

**Test**: `Utilities_OutputFileWorkflow_MissingFolder_CreatesFolderForFile`

Proves the folder of an output path two levels below a missing folder is created and the file is then
written and read back. Evidence for `DocDownTool-Utilities-OutputFolder`.

#### A folder that cannot be created is an I/O error

**Test**: `Utilities_OutputFileWorkflow_FolderIsFile_ThrowsIOException`

Proves an output path whose parent is an existing file raises an `IOException` and that no file is
written. Evidence for `DocDownTool-Utilities-OutputFolder`.
