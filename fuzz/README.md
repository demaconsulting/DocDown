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

## Findings

Every finding is kept: its minimized input is a `regression-*.seed` that the replay tests run, and a named unit test
asserts the corrected behavior. No issue was filed unless the entry says so.

- **DocDown, `ImageDimensions.TryRead`** (fixed). Found by the `image-dimensions` target within the first hundred
  executions. The reader is documented to report zero for both dimensions when it returns `false`, but a BMP header
  with a zero width and a non-zero height returned `false` with the absolute value of the stored height (and a header
  with a minimum-integer height kept the width it had read). The only production caller ignores the values on
  failure, so no extraction output changed. Minimized input: `42 4D`, 20 zero bytes, `FE FF FF FF` (26 bytes; width 0,
  height -2). Repro: `image-dimensions/regression-bmp-zero-width.seed`; test:
  `ImageDimensions_TryRead_BmpZeroWidth_ReturnsFalseWithZeroSize`.
- **Harness effectiveness** (not a defect of DocDown). The first runs of the Office targets showed that a mutation of
  the XML of a stored seed was mostly rejected by the CRC-32 check of the zip reader (the harness rolls forward to the
  newest installed runtime), so those targets explored the checksum check instead of the parsers. The Office targets
  now repair the checksums of stored entries first (`Targets/ZipCrcRepair.cs`); the covered feature set of each
  Office target grew by 8 to 14 percent in the next run.

Third-party libraries (PdfKit, CanvasNet, the Open XML SDK, `System.IO.Packaging`, .NET): no finding. No input made
an exception escape the engine, wrote outside the scratch folder, hung, ran out of memory, or exhausted the stack.

## Campaign results

The first local campaign ran on a Windows workstation (28 logical processors) with the Windows release of the driver,
every library under test instrumented by SharpFuzz, four or five targets in parallel as separate processes, from the
committed seeds. A later run of a target continues from the working corpus of the earlier one. The `cov:` counter of
libFuzzer is the counter of the driver itself (2 in every run); the size of the covered feature set is `ft:`. A target
counts as clean when it ran for the whole time without an artifact.

| Target | Run | Executions | Exec/s | ft | Corpus | Result |
| :----- | :-- | ---: | ---: | ---: | :----- | :----- |
| image-dimensions | smoke | 77 | n/a | 80 | - | the finding above |
| image-dimensions | 4 min, after the fix | 2,629,252 | 10,909 | 322 | 122 / 43 KB | clean |
| sniff | 4 min | 3,066,811 | 12,725 | 115 | 25 / 626 B | clean |
| cli | 4 min | 2,204,751 | 9,148 | 796 | 170 / 17 KB | clean |
| pdf | 4 min | 2,762 | 11 | 40,367 | 571 / 660 KB | clean |
| pdf | 5 min | 4,126 | 13 | 43,036 | 647 / 727 KB | clean |
| docx | 4 min | 5,494 | 22 | 16,809 | 82 / 357 KB | clean |
| docx | 5 min | 8,292 | 27 | 17,292 | 106 / 413 KB | clean |
| docx | 4 min, checksum repair | 6,675 | 27 | 19,401 | 210 / 977 KB | clean |
| xlsx | 4 min | 5,193 | 21 | 15,548 | 84 / 346 KB | clean |
| xlsx | 5 min | 7,584 | 25 | 15,964 | 104 / 404 KB | clean |
| xlsx | 4 min, checksum repair | 6,606 | 27 | 17,213 | 183 / 747 KB | clean |
| pptx | 4 min | 5,317 | 22 | 15,023 | 106 / 503 KB | clean |
| pptx | 5 min | 7,447 | 24 | 15,187 | 122 / 622 KB | clean |
| pptx | 4 min, checksum repair | 6,590 | 27 | 17,240 | 205 / 1,059 KB | clean |
| vsdx | 4 min | 7,229 | 29 | 5,838 | 97 / 317 KB | clean |
| vsdx | 5 min | 7,999 | 26 | 6,103 | 102 / 319 KB | clean |
| vsdx | 4 min, checksum repair | 7,093 | 29 | 6,785 | 165 / 533 KB | clean |

What the numbers say. The small targets (`sniff`, `image-dimensions`, `cli`) run thousands of executions a second
and saturate within minutes: the code they reach is small. The document targets run the whole engine per execution
(writing the input, the layout, and for PDF, PowerPoint, and Visio the page images to disk), so they run tens of
executions a second; their feature sets were still growing at the end of every run, and the weekly workflow, ten
minutes per target on Linux, adds depth over time. The campaign added no `found-*` seed: the committed seeds already
reach what the short runs found.
