### PathHelpers

![DemaConsulting.DocDown.Tool Utilities Structure](UtilitiesView.svg)

#### Purpose

`PathHelpers` creates the missing folder of an output file before the file is written. Its single
responsibility is to make writing an output file into a new folder work the same way for every output
the tool writes itself: the `--log` file and the `--results` file.

#### Data Model

`PathHelpers` is an `internal static class` with no fields and no state.

#### Key Methods

- **`void CreateParentDirectory(string filePath)`** — rejects a null, empty, or blank path with
  `ArgumentException.ThrowIfNullOrWhiteSpace`, because such a path names no file and so has no folder
  to create. It then resolves the path to its full form with `Path.GetFullPath` (relative paths are
  relative to the current directory), takes its folder with `Path.GetDirectoryName`, returns when
  there is none (a root path), and otherwise calls `Directory.CreateDirectory`, which creates every
  missing folder on the path and leaves an existing folder and its contents as they are.
  - *Preconditions*: `filePath` is not null, empty, or only white space.
  - *Postconditions*: the folder of `filePath` exists; the file itself is not created or changed.

#### Error Handling

`PathHelpers` handles no error locally; every failure propagates to the caller unchanged:

- `ArgumentNullException` for a null path, and `ArgumentException` for an empty, blank, or malformed
  path.
- `IOException` when the folder cannot be created, for example because a file has the folder's name.
- `UnauthorizedAccessException` when the caller may not create the folder, and
  `NotSupportedException` for a path format the platform does not support.

The callers map these to the tool's error reporting: `Context` wraps them as an
`InvalidOperationException` naming the log file, and `Validation` reports them through
`Context.WriteError` as `Error: Failed to write results file: ...`. Either way the run exits with
code 1.

#### Dependencies

None beyond the .NET base class library (`System.IO.Path` and `System.IO.Directory`).

#### Callers

- **Context** (Cli) — before opening the `--log` file.
- **Validation** (SelfTest) — before writing the `--results` file.
