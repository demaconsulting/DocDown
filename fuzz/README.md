# DocDown Fuzz Testing

This folder holds the fuzz testing of DocDown: a harness with eight targets, the seed corpora, the libFuzzer
dictionaries, and `run-fuzz.ps1`, which builds, instruments, and runs them. The harness is deliberately outside
`DocDown.slnx` and outside the project roots of `build.ps1`, so the normal build and test runs never build it. What the
normal build does run is the replay of every committed seed
(`test/DemaConsulting.DocDown.Tool.Tests/Fuzz/FuzzCorpusReplayTests.cs`).

## Design

The design of the harness lives in the reviewed design document `docs/design/ots/tools/sharpfuzz.md` (section
*Harness Design*): the targets, the exception policy and its allow-list of malformed-input exceptions, the
resource guard, the sandbox, the libFuzzer limits, and the checksum repair of the Office targets. In short:

- **SharpFuzz** instruments the assemblies under test (DocDown, PdfKit, CanvasNet, the Open XML SDK, and
  `System.IO.Packaging`) so that **libFuzzer** (`libfuzzer-dotnet`) can mutate inputs toward new branches. The
  assembly that holds the loop (`DemaConsulting.DocDown.Fuzz`) is never instrumented.
- A target throws, and libFuzzer records a crash, when an exception escapes the code under test, when a result
  breaks the documented contract or writes outside its sandbox, when the engine contained resource exhaustion, or
  when the engine contained a backend exception that is not on the reviewed allow-list (a
  `NullReferenceException` in a backend is a crash, not an unreadable document).
- The sandbox check sees a write outside the scratch folder within the per-process temporary folder
  (`{temp}/docdown-fuzz/{process id}`) and any output path the engine reports. It does not watch the rest of the
  file system: a write to any other absolute path is guarded by DocDown's own path containment (`ExtractionSink`
  and `ScratchFolder`) and its unit tests, not by the harness.
- The targets are `sniff`, `image-dimensions`, `pdf`, `docx`, `xlsx`, `pptx`, `vsdx`, and `cli`.

With `FUZZ_REPORT_CONTAINED=1`, the document targets also print, once per distinct exception type and first line,
what a backend threw and the code that threw it, to feed the triage; the report never changes the verdict.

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
   note. A contained exception that is a genuine malformed-input report of a library may instead be added to the
   allow-list of the exception policy, with its reason in the design document; a third-party defect stays a crash
   unless a narrow entry is added to the policy's list of known upstream defects, together with a regression seed.
   Record a third-party defect with its minimized repro so it can be reported upstream.
4. Keep the minimized input as `fuzz/corpus/{target}/regression-{short-id}.seed` (the extension must be `.seed`: the
   replay tests fail on any other file in a corpus folder) and add a named unit test. The seeds are binary: they are
   marked `binary` in `.gitattributes` so that line endings are never rewritten, and they must stay small and free of
   secrets. An Office crash input is saved by libFuzzer *before* the checksum repair of the Office targets, so its
   stored entries may carry stale CRC-32 values: the replay through the target repairs it automatically, but a unit
   test that opens the saved bytes directly must apply the same repair first (`ZipCrcRepair.Repair`) or rebuild the
   document with the fixture builders, as the existing regression tests do.
5. Regenerate the starting seeds with `dotnet fuzz/bin/plain/DemaConsulting.DocDown.Fuzz.dll seed fuzz/corpus` (the
   seeds named `regression-*` and `found-*` are kept). The document seeds are built by the fixture builders of the test
   projects, linked into the harness, and the Office packages are re-packed with stored entries so their XML is
   visible to the mutations and the dictionaries.

## Findings

Every finding is kept: its minimized input is a `regression-*.seed` that the replay tests run, and for a DocDown
defect a named unit test asserts the corrected behavior. No issue was filed unless the entry says so.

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

- **Harness effectiveness: contained backend exceptions** (not a defect of DocDown). The engine contains every
  backend exception as an `Unreadable` result, so the first campaign could not see a defect in a backend. The document
  targets now judge the contained exception against the reviewed allow-list of the exception policy. Replaying the
  working corpora of the first campaign under the policy found the next three findings at once.
- **DocDown, Word, Excel, and PowerPoint readers** (fixed, one commit per backend). A relationship id that the part
  does not declare (a dangling `r:embed`, a header reference, a sheet, or a slide) reached
  `OpenXmlPartContainer.GetPartById`, whose `ArgumentOutOfRangeException` made the whole document unreadable; the
  Word image reader was documented to return no reference instead. The readers now look the id up with
  `TryGetPartById` and skip the item. Repros: `docx/regression-undeclared-image-relationship.seed`,
  `docx/regression-undeclared-header-relationship.seed`, `xlsx/regression-undeclared-image-relationship.seed`,
  `xlsx/regression-undeclared-sheet-relationship.seed`, `pptx/regression-undeclared-image-relationship.seed`,
  `pptx/regression-undeclared-slide-relationship.seed` (each a committed seed with one relationship id renamed to
  `rIdUndeclared`); tests: `WordOpenXmlImageReader_Resolve_UndeclaredRelationshipId_ReturnsNull`,
  `WordOpenXmlReader_Read_UndeclaredHeaderRelationship_SkipsHeaderAndReadsBody`,
  `ExcelOpenXmlReader_Read_UndeclaredImageRelationship_SkipsImage`,
  `ExcelOpenXmlReader_Read_UndeclaredSheetRelationship_ReadsEmptySheet`,
  `PowerPointOpenXmlReader_Read_UndeclaredSlideRelationship_SkipsSlide`, and
  `PowerPointOpenXmlReader_Read_UndeclaredImageRelationship_SkipsImage`.
- **DocDown, Word, Excel, and PowerPoint readers: deep XML nesting** (fixed). Found by a smoke run over real-world
  documents, not by the fuzzer: a Word document whose body nests tables about 5,000 deep ended the process with a
  stack overflow inside the recursive element loading of the Open XML SDK, which no handler can catch. Excel and
  PowerPoint parts reach the same loader. The readers now have `OfficePackageGuard` measure every XML part with a
  streaming reader before the SDK loads the package: a main part nested more than 256 levels deep is refused as
  `Unreadable` with an explanation, and any other such part is emptied and reported in a note. Repro:
  `docx/regression-deep-table-nesting.seed` (a synthetic document of 1,000 nested tables, about 3,000 levels, built
  for this purpose; the original document is not committed). Tests:
  `WordOpenXmlReader_Read_DeeplyNestedBody_ThrowsInvalidDataException` and
  `DocDownWord_Extract_DeeplyNestedTables_IsUnreadableWithExplanation`.
- **`System.IO.Packaging`, core properties** (third-party; not filed). A core-properties part with an element in the
  Dublin Core namespace that the parser does not know (`<dc:unknown>`) throws `ArgumentOutOfRangeException` from the
  internal `PackageXmlStringTable.CheckIdRange` instead of an `XmlException`. The engine contains it as an
  `Unreadable` result. Accepted as a known upstream defect by a narrow entry of the exception policy; repro:
  `docx/regression-core-properties-id-range.seed` (`clean.seed` with `dc:title` renamed).
- **`System.IO.Packaging`, content types** (third-party; not filed). A `[Content_Types].xml` with two `Override`
  elements for the same part name throws `ArgumentException` ("An item with the same key has already been added")
  from `ZipPackage.ContentTypeHelper.ProcessOverrideTagAttributes` instead of a `FileFormatException`; the Open XML SDK
  wraps it in an `OpenXmlPackageException`. The engine contains it as an `Unreadable` result. Accepted as a known
  upstream defect; repro: `vsdx/regression-duplicate-content-type-override.seed`.
- **Policy decisions** (not defects). A typed Open XML attribute whose text is not a valid value of its schema type
  (for example `<p:ph type="undefined"/>`) throws `FormatException` from the SDK when it is read; the document is
  schema-invalid and reporting it as unreadable is the documented outcome, so the exception is on the allow-list
  (repro: `pptx/regression-undefined-placeholder-type.seed`). The same holds for an XML declaration that names an
  encoding .NET does not support (UTF-7).

No input made an exception escape the engine, wrote outside the sandbox, hung, ran out of memory, or exhausted the
stack.

## Campaign results

The local campaigns ran on a Windows workstation (28 logical processors) with the Windows release of the driver,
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
| pdf | 6 min, exception policy | 6,770 | 19 | 45,069 | 775 / 865 KB | clean |
| docx | 6 min, exception policy | 13,036 | 36 | 19,759 | 262 / 1,263 KB | clean |
| xlsx | 6 min, exception policy | 12,990 | 36 | 17,657 | 228 / 924 KB | clean |
| pptx | 6 min, exception policy | 3,413 | 38 | 17,326 | 197 / 1,002 KB | `FormatException` (now allowed) |
| vsdx | 6 min, exception policy | 13,380 | 37 | 6,921 | 176 / 573 KB | clean |
| pdf | 6 min, final policy | 3,438 | 9 | 46,095 | 747 / 826 KB | clean |
| docx | 6 min, final policy | 6,826 | 19 | 19,932 | 250 / 1,178 KB | clean |
| xlsx | 6 min, final policy | 5,415 | 15 | 17,884 | 212 / 865 KB | clean |
| pptx | 6 min, final policy | 6,458 | 18 | 17,427 | 209 / 1,028 KB | clean |
| vsdx | 6 min, final policy | 6,515 | 18 | 6,931 | 170 / 570 KB | clean |
| pdf | 10 min, final policy | 5,813 | 10 | 46,810 | 834 / 923 KB | clean |
| docx | 10 min, final policy | 11,567 | 19 | 20,026 | 282 / 1,332 KB | clean |
| xlsx | 10 min, final policy | 8,662 | 14 | 18,012 | 245 / 991 KB | clean |
| pptx | 10 min, final policy | 11,027 | 18 | 17,692 | 269 / 1,357 KB | clean |
| vsdx | 10 min, final policy | 11,057 | 18 | 7,002 | 188 / 642 KB | clean |

What the numbers say. The small targets (`sniff`, `image-dimensions`, `cli`) run thousands of executions a second
and saturate within minutes: the code they reach is small. The document targets run the whole engine per execution
(writing the input, the layout, and for PDF, PowerPoint, and Visio the page images to disk), so they run tens of
executions a second; their feature sets were still growing at the end of every run, and the weekly workflow, ten
minutes per target on Linux, adds depth over time. The campaign added no `found-*` seed: the committed seeds already
reach what the short runs found. The runs marked *exception policy* used the first policy, without the entry for
schema-invalid typed attributes, which is why the PowerPoint run stopped early; the runs marked *final policy* used
the committed policy, with the five document targets running at once (so each ran at about half the rate it reaches
alone).
