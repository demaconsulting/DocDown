## SharpFuzz

### Purpose

SharpFuzz is a pair of OTS items that let .NET code be fuzzed: the `SharpFuzz.CommandLine` dotnet tool (command
`sharpfuzz`), which instruments assemblies, and the `SharpFuzz` library, which runs a fuzz target inside the process
that the fuzzing driver starts. DocDown reads PDF and Office documents of any origin with its own code and with
third-party parsers; SharpFuzz lets a coverage-guided fuzzer (see *LibFuzzer*) see which branches of that code an
input reaches, so that the fuzzer can steer toward inputs that crash, hang, or exhaust the memory of an extraction.

### Features Used

- **Assembly instrumentation** (`dotnet sharpfuzz <assembly>`): rewrites an assembly in place so that it reports
  the branches it executes. It is applied to every DocDown assembly (including the tool, for its command-line
  parser) and to the third-party assemblies that parse documents: PdfKit, CanvasNet, the Open XML SDK, and
  `System.IO.Packaging`.
- **LibFuzzer entry point** (`SharpFuzz.Fuzzer.LibFuzzer.Run`): called once by the fuzz harness; it reads each
  generated input from the driver and passes it to the fuzz target as a span of bytes. An exception that escapes the
  target ends the process, which is how the driver recognizes a crash.

### Integration Pattern

The fuzz harness (`fuzz/DemaConsulting.DocDown.Fuzz`) is an executable outside the solution and outside the project
roots of `build.ps1`, so the build and the test runs never see it. It references the `SharpFuzz` package, pinned to an
exact version, and the DocDown projects; it reaches the internal command-line parser of the tool through
`InternalsVisibleTo`. The package reference is the only place where SharpFuzz appears in code: the fuzz targets
(`fuzz/DemaConsulting.DocDown.Fuzz/Targets`) are plain functions of a span of bytes, so they are also compiled into
`DemaConsulting.DocDown.Tool.Tests` and replayed there without SharpFuzz.

The `sharpfuzz` tool is pinned to the same version in `.config/dotnet-tools.json`. `fuzz/run-fuzz.ps1` publishes the
harness, copies the published folder, and instruments the copy:

1. The assemblies whose names start with `DemaConsulting.DocDown.`, `DemaConsulting.PdfKit.`,
   `DemaConsulting.CanvasNet`, or `DocumentFormat.OpenXml`, and `System.IO.Packaging.dll`, are instrumented; no other
   `System.*` assembly, `SharpFuzz*.dll`, or `dnlib.dll` is. **The assembly that holds the `LibFuzzer.Run` call must
   never be instrumented**: doing so crashes the process at start-up, and its name matches the DocDown prefix, so it is
   excluded by name. The code under test is therefore in separate assemblies, and the targets in the harness only call
   it.
2. The un-instrumented copy is kept for the replay mode, which needs no fuzzer.

Instrumented code fails with a `NullReferenceException` until `LibFuzzer.Run` has set up the shared coverage memory,
so the harness runs no instrumented code before the loop starts: the extraction engines of the document targets are
created on the first input. The project is built with `-p:TargetFrameworks=net10.0` because the DocDown projects
multi-target `net10.0` and `net11.0`, and a machine without the .NET 11 SDK cannot restore them otherwise. SharpFuzz
is a build-time and test-time tool of the repository only; it is never part of a DocDown package.
