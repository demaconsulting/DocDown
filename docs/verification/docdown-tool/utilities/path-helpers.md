### PathHelpers Verification Design

This document describes the unit-level verification strategy for `PathHelpers`, which creates the
missing folder of an output file.

### Verification Approach

`PathHelpers` is verified through unit tests in `Utilities/PathHelpersTests.cs` in
`DemaConsulting.DocDown.Tool.Tests`, with method names beginning with `PathHelpers_`. The unit has no
dependencies to mock: each test calls `CreateParentDirectory` directly against the real file system
and asserts on the folders and files that exist afterwards, or on the exception raised.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0, the frameworks the tool ships on
- **Filesystem**: a per-test `TempScratch` folder; a folder that cannot be created is made by using an
  existing file in that folder as the parent of the path
- **Isolation**: each test owns its temporary folder; the tests do not touch the console, the current
  directory, or environment variables, so they run in parallel with other tests

### Acceptance Criteria

Per IEC 62304 §5.5.2, a `PathHelpers` unit test run passes when every missing folder of a path is
created without creating the file; when an existing folder and its files are left unchanged; when a
folder that cannot be created raises an `IOException`; and when a null path raises
`ArgumentNullException` and an empty or blank path raises `ArgumentException`.

### Test Scenarios

#### Missing folders are created

**Test**: `PathHelpers_CreateParentDirectory_MissingFolder_CreatesFolder`

Proves both missing folder levels of `missing/sub/output.log` are created and the file itself is not.
Evidence for `DocDownTool-PathHelpers-OutputFolder`.

#### An existing folder is left as it is

**Test**: `PathHelpers_CreateParentDirectory_ExistingFolder_KeepsContents`

Proves a file already in the folder keeps its content. Evidence for
`DocDownTool-PathHelpers-OutputFolder`.

#### A folder that cannot be created is an I/O error

**Test**: `PathHelpers_CreateParentDirectory_FolderIsFile_ThrowsIOException`

Proves a path whose parent is an existing file raises an `IOException`. Evidence for
`DocDownTool-PathHelpers-OutputFolder`.

#### A path that names no file is rejected

**Tests**: `PathHelpers_CreateParentDirectory_NullPath_ThrowsArgumentNullException`,
`PathHelpers_CreateParentDirectory_EmptyPath_ThrowsArgumentException`

Prove a null path raises `ArgumentNullException`, and an empty or blank path raises
`ArgumentException`. Evidence for `DocDownTool-PathHelpers-OutputFolder`.
