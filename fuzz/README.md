# DocDown Fuzz Testing

This folder holds the fuzz testing of DocDown: a harness with eight targets, the seed corpora, the libFuzzer
dictionaries, and `run-fuzz.ps1`, which builds, instruments, and runs them. The harness is deliberately outside
`DocDown.slnx` and outside the project roots of `build.ps1`, so the normal build and test runs never build it. What the
normal build does run is the replay of every committed seed
(`test/DemaConsulting.DocDown.Tool.Tests/Fuzz/FuzzCorpusReplayTests.cs`).

## Approach

DocDown reads documents that it does not control. A *target* is one real code path of DocDown driven by one input:

- A target returns normally when the input was handled through one of DocDown's documented outcomes: a `Produced`
  extraction (with any notes), an `Unreadable` extraction with an explanation, a command line rejected with an
  `ArgumentException`, or an unknown format.
- A target throws on any exception that escapes the code under test. `DocDownEngine.ExtractAsync` is documented to
  throw only for argument faults and cancellation and to return every adverse condition as a failure on the result,
  so an exception that escapes it for document content is a contract violation and a crash.
- A target throws `FuzzCrashException` when a result breaks the documented contract (an undefined outcome, a
  produced result with a failure, an unreadable result without an explanation, a missing `summary.txt` or
  `manifest.json`), and when the extraction wrote anything outside its scratch folder (path containment: every path of
  the result resolves inside the scratch folder and names a file, nothing else appears beside the input file, no link
  is created, and the input file is unchanged).
- A hang, an out-of-memory condition, and a stack overflow cannot be caught. They are found by the limits of the
  driver (`-timeout=30` seconds, `-rss_limit_mb=4096`, and the .NET heap limit `DOTNET_GCHeapHardLimit`, all set by
  `run-fuzz.ps1`, which the scheduled workflow runs). The replay tests in the normal build enforce a time deadline of
  30 seconds per seed (a hang fails the test and names the seed) but do not isolate memory exhaustion: that is caught
  by the libFuzzer runs, not by the normal test run.

One deviation from the plain "an escaping exception is a crash" rule: the engine converts every backend exception
into an `Unreadable` result, and the page-rendering pipeline converts a failed page into a note. An
`OutOfMemoryException` raised under the heap limit, or an `InsufficientExecutionStackException` raised by a recursion
guard close to a stack overflow, would therefore be contained too and never reach libFuzzer (whose memory limit
measures the driver, not the .NET child process). The document targets watch for both exception types with a
first-chance handler scoped to the execution (`Targets/ResourceGuard.cs`) and report them as a crash after the engine
returns. This is a harness-only check: DocDown's behavior is unchanged.

**SharpFuzz** instruments the assemblies under test (DocDown, PdfKit, CanvasNet, the Open XML SDK, and
`System.IO.Packaging`), so that **libFuzzer** (`libfuzzer-dotnet`) can mutate inputs toward new branches. The assembly
that holds the loop (`DemaConsulting.DocDown.Fuzz`) must never be instrumented: that crashes the process at start-up.
The target code is therefore in the harness and the code under test is in the instrumented libraries. Instrumented
code must not run before the loop starts (it fails with a `NullReferenceException` until the coverage memory is set
up), so the engines of the document targets are created on the first input.

## Targets

- `sniff`: `FormatSniffer.Detect` on arbitrary bytes. When the input contains a NUL byte, the bytes before it are the
  file name and the bytes after it the content; otherwise no name is given. The detection must not throw, must return
  a format, and must restore the stream position.
- `image-dimensions`: `ImageDimensions.TryRead` (the raster header reader of Core). It must not throw, must report a
  positive size when it succeeds, and must report zero for both dimensions when it does not.
- `pdf`, `docx`, `xlsx`, `pptx`, `vsdx`: the full engine on the input written to `input.<extension>` in a private
  folder under the temporary folder, extracting into a scratch folder beside it that is deleted afterwards. Each
  target registers only its own backend, plus its page renderer where rendering is cheap (PDF, PowerPoint, Visio),
  as the tool registers them. The rendering targets request page images at 36 DPI for the first four pages only; the
  page range also restricts the extraction, which bounds the cost of an execution. The Office targets (`docx`,
  `xlsx`, `pptx`, `vsdx`) first recompute the CRC-32 of every stored zip entry of the input
  (`Targets/ZipCrcRepair.cs`): the seeds are re-packed with stored entries so the XML is visible to the mutations,
  and a zip reader that validates the checksum would otherwise reject almost every mutation before the Open XML or
  Visio parser sees it. A damaged checksum is the zip library's concern and is not fuzzed.
- `cli`: `Context.Create` (the command-line parser of the tool) on the input decoded as UTF-8 and split on line feeds,
  one argument per line, then the projection onto extraction options. Every exact `--log` argument is replaced by
  `--results`, which takes one value the same way and opens nothing, so the fuzzer cannot create files. Handled by
  design: `ArgumentException`.

With `FUZZ_REPORT_CONTAINED=1`, the document targets also print, once per distinct first line, what a backend threw
for an `Unreadable` input, to feed the triage of third-party findings; the report never changes the verdict.

## Running

Run the script from any folder:

```text
pwsh ./fuzz/run-fuzz.ps1 -Help
pwsh ./fuzz/run-fuzz.ps1 -Mode Replay -Target All      # the committed seeds and saved crashes, no fuzzer, any OS
pwsh ./fuzz/run-fuzz.ps1 -Target pdf -Duration 60      # one target for one minute
pwsh ./fuzz/run-fuzz.ps1 -Target All -Duration 600     # every target, ten minutes each
pwsh ./fuzz/run-fuzz.ps1 -Mode Build                   # only publish and instrument the harness
```

The script publishes the harness to `fuzz/bin/plain` with `-p:TargetFrameworks=net10.0` (mandatory: DocDown
multi-targets `net10.0` and `net11.0`, and a machine without the .NET 11 SDK cannot restore it otherwise; the property
is harmless on a machine that has it), instruments a copy in `fuzz/bin/instrumented`, downloads the pinned
`libfuzzer-dotnet` release into `fuzz/.tools` (the tag and the SHA-256 are in the script; a mismatch stops it), and
fuzzes each target with a working corpus under `fuzz/work/corpus/{target}` that starts from the committed seeds. Crash
artifacts are saved under `fuzz/work/crashes/{target}`, the log under `fuzz/work/{target}.log`. The exit code is 1 when
an artifact was saved, and the script prints the exact `replay` command for each.

The net10.0-only restore rewrites the restore state of the DocDown projects; the next `pwsh ./build.ps1` restores them
again, but a `dotnet build --no-restore` right after a fuzz build can fail.

Where to run it:

- **Linux and WSL**: supported with the Linux release of the driver. On WSL, clone the repository on the WSL file
  system, not under `/mnt/c`: that file system is very slow for the build and for the many small files of a fuzz run.
- **Windows**: supported with the Windows release of the driver; it needs the .NET 10 SDK or later.
- **GitHub Actions**: the scheduled workflow `.github/workflows/fuzz.yaml` runs the script for every target and uploads
  the artifacts.
- **macOS**: only `-Mode Replay` and `-Mode Build`; the driver has no macOS release.

The libFuzzer limits are fixed in the script: an input that runs for 30 seconds is a hang, and the .NET heap is capped
at 4 GiB so that a runaway allocation is an exception (a crash artifact) instead of a stalled machine. The longest
input is 256 KiB for the document targets and 64 KiB for the others.

## Without the script

The equivalent commands, for a machine where PowerShell is not available:

```text
dotnet tool restore
dotnet publish fuzz/DemaConsulting.DocDown.Fuzz -c Release -p:TargetFrameworks=net10.0 -o fuzz/bin/plain
cp -r fuzz/bin/plain fuzz/bin/instrumented
ls fuzz/bin/instrumented/*.dll \
  | grep -E '/(DemaConsulting\.(DocDown|PdfKit|CanvasNet)|DocumentFormat\.OpenXml|System\.IO\.Packaging)[^/]*\.dll$' \
  | grep -v '/DemaConsulting.DocDown.Fuzz.dll$' | xargs -n1 dotnet sharpfuzz
mkdir -p fuzz/work/corpus/pdf fuzz/work/crashes/pdf && cp fuzz/corpus/pdf/* fuzz/work/corpus/pdf/
DOCDOWN_FUZZ_TARGET=pdf DOTNET_GCHeapHardLimit=0x100000000 ./fuzz/.tools/libfuzzer-dotnet-ubuntu \
  -max_total_time=60 -timeout=30 -rss_limit_mb=4096 -max_len=262144 -dict=fuzz/dict/pdf.dict \
  -artifact_prefix=fuzz/work/crashes/pdf/ \
  --target_path=dotnet --target_arg=$PWD/fuzz/bin/instrumented/DemaConsulting.DocDown.Fuzz.dll \
  fuzz/work/corpus/pdf fuzz/corpus/pdf
dotnet fuzz/bin/plain/DemaConsulting.DocDown.Fuzz.dll replay pdf fuzz/work/crashes/pdf
```

## Triage of a finding

1. Reproduce it: `dotnet fuzz/bin/plain/DemaConsulting.DocDown.Fuzz.dll replay {target} {artifact}` (the script
   prints the command). The stack trace tells whether the defect is in DocDown or in a third-party library.
2. Minimize it: run libFuzzer with `-minimize_crash=1` on the artifact, or reduce it by hand.
3. Fix it (a DocDown defect), or contain it in DocDown at the backend boundary (a third-party defect), but only where
   the containment does not hide a real failure: the input then reads as `Unreadable` with an explanation, or as a
   note. Record a third-party defect with its minimized repro so it can be reported upstream.
4. Keep the minimized input as `fuzz/corpus/{target}/regression-{short-id}.seed` and add a named unit test. The seeds
   are binary: they are marked `binary` in `.gitattributes` so that line endings are never rewritten, and they must
   stay small and free of secrets.
5. Regenerate the starting seeds with `dotnet fuzz/bin/plain/DemaConsulting.DocDown.Fuzz.dll seed fuzz/corpus` (the
   seeds named `regression-*` and `found-*` are kept). The document seeds are built by the fixture builders of the test
   projects, linked into the harness, and the Office packages are re-packed with stored entries so their XML is
   visible to the mutations and the dictionaries.
