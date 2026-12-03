## Utilities Subsystem

![DemaConsulting.DocDown.Tool Utilities Structure](UtilitiesView.svg)

The Utilities subsystem holds the helpers the other subsystems of the tool share. Today that is one
concern: preparing the folder of an output file before it is written, so that writing the `--log`
file or the `--results` file into a folder that does not exist yet works the way users expect, and a
folder that cannot be created fails the same way for every output.

## Architecture

The subsystem has one unit, **PathHelpers**, a static class with no state. It does not call any other
unit of the tool. Its callers are in the other subsystems: **Context** (Cli) calls it before opening
the log file, and **Validation** (SelfTest) calls it before writing the results file. Each caller
keeps its own error handling, so a folder that cannot be created is reported the way that caller
reports any other failure to open or write its file.

## External Interfaces

| Interface | Direction | Format | Constraints |
| --- | --- | --- | --- |
| `PathHelpers.CreateParentDirectory` | Inbound, from Context, Validation | .NET method | Path not null or blank |
| File system | Outbound | Folders | Creates missing folders of the path, never the file |

## Design Constraints

- **One place for output folders.** Every output file path the tool writes itself goes through
  `PathHelpers.CreateParentDirectory` first, so the behavior for a missing folder cannot differ
  between outputs.
- **Failures are the caller's to report.** The helper throws the framework's file-system exceptions
  unchanged; it does not print, log, or wrap them, because only the caller knows whether the failure
  is an argument-time error (the log file) or a run-time error reported through the context (the
  results file).

## Dependencies

There are no dependencies beyond the .NET base class library (`System.IO`). The subsystem references
no other subsystem, unit, OTS item, or shared package.
