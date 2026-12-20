## SharpFuzz Verification

This document provides the verification evidence for the SharpFuzz OTS software item. Requirements for this OTS item
are defined in the SharpFuzz OTS Software Requirements document.

### Required Functionality

SharpFuzz instruments the DocDown assemblies and the third-party document-parsing assemblies so that a coverage-guided
fuzzer can see which branches an input reaches, and its library connects the fuzz targets of the harness to the fuzzing
driver.

### Verification Approach

SharpFuzz has no self-validation, and the instrumentation and the fuzzing run only in the scheduled fuzz campaign, which
is not part of the build and has no pass or fail result that a requirement can name. The evidence that the build records
is therefore indirect but complete in what it can claim: the fuzz targets are the code that SharpFuzz instruments and
drives, and the corpus replay tests (`Fuzz/FuzzCorpusReplayTests.cs` in `DemaConsulting.DocDown.Tool.Tests`) compile the
same target source files into the test project and run every committed seed through its target, on every build and on
every supported runtime. A seed that exposes a defect, a target that was renamed or removed, a corpus folder that no
target reads, or a target without a seed fails the build. Each seed runs on a background task with a deadline of 30
seconds, so a target that hangs fails the test and names the seed instead of hanging the run, and a file in a corpus
folder that is not a seed fails the build instead of being skipped. Eight harness self-tests prove that the checks the
targets add to DocDown's own containment can fire: a file written beside the scratch folder and a file written in the
per-process folder of the sandbox, an out-of-memory exception and a stack-exhaustion exception that the code under test
contained, a defect-class exception that a backend threw and the engine contained (and a malformed-input exception that
is accepted), the judgment of the exception policy over chains of inner exceptions and throwers, a log file named on a
fuzzed command line, and the checksum repair that lets a mutated Office part reach its parser. Memory exhaustion is not
isolated in the normal test
run: the libFuzzer runs catch it (`run-fuzz.ps1` passes `-rss_limit_mb` and `-timeout` to the driver and caps the .NET
heap).

The scheduled campaign adds supplementary evidence that is not part of the trace matrix: the workflow instruments the
assemblies with the pinned `sharpfuzz` tool, runs each target with LibFuzzer, and records the log (executions, the
coverage features that grew) and any crash artifacts. A campaign in which the coverage features of a target do not
grow shows that the instrumentation is not effective, which is investigated before the campaign result is accepted.

**Limitation**: the scheduled workflow does not run in a pull request and is not linked to a requirement. If it were
disabled, the build would still replay the corpora and pass; a reviewer must therefore check that the workflow has run
recently when this item is reviewed.

### Test Scenarios

#### FuzzCorpus_Replay_Cli_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/cli` is run through the command-line target (`Context.Create` on the input
split into one argument per line, with `--log` replaced by `--results`, then `BuildExtractionOptions`).

**Expected**: The command line is parsed, or rejected with an `ArgumentException`; no other exception escapes and the
parsed options project without an exception.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Replay_Docx_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/docx` is run through the Word target (the engine with the Word backend,
extracting the seed written to `input.docx` into a private scratch folder).

**Expected**: The extraction returns `Produced` without a failure or `Unreadable` with an explanation; no exception
escapes; `summary.txt` and `manifest.json` exist; every path of the result names a file inside the scratch folder;
nothing is written elsewhere in the per-process folder of the sandbox and the input is unchanged; no out-of-memory or
stack-exhaustion exception is contained; and an exception that the backend threw and the engine contained is on the
allow-list of malformed-input exceptions (or the list of known upstream defects), including the regression seeds of the
corpus.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Replay_ImageDimensions_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/image-dimensions` is run through the raster header target
(`ImageDimensions.TryRead`).

**Expected**: No exception escapes; a successful read reports a positive width and height, and a failed read reports
zero for both (including the regression seed `regression-bmp-zero-width.seed`).

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Replay_Pdf_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/pdf` is run through the PDF target (the engine with the PDF backend and its
page renderer, page images at 36 DPI for the first four pages).

**Expected**: As for the Word target.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Replay_Pptx_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/pptx` is run through the PowerPoint target (the engine with the PowerPoint
backend and its slide renderer, page images at 36 DPI for the first four slides).

**Expected**: As for the Word target.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Replay_Sniff_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/sniff` is run through the format detection target (`FormatSniffer.Detect`, with
the bytes before a NUL as the file name).

**Expected**: No exception escapes, a format is returned, and the stream position is restored.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Replay_Vsdx_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/vsdx` is run through the Visio target (the engine with the Visio backend and
its page renderer, page images at 36 DPI for the first four pages).

**Expected**: As for the Word target.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Replay_Xlsx_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/xlsx` is run through the Excel target (the engine with the Excel backend).

**Expected**: As for the Word target.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Seeds_EveryTarget_HasAtLeastOneSeed

**Scenario**: The seed files of every registered target are counted.

**Expected**: Every target has at least one seed, so that no replay passes over nothing.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Seeds_EveryCorpusFile_HasSeedExtension

**Scenario**: Every file under `fuzz/corpus` is listed.

**Expected**: Every file has the extension `.seed` (compared case-sensitively), so a regression input committed under
another name, such as the `crash-*` name libFuzzer gives it, cannot be skipped by the replay.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Registry_EveryTarget_IsRegistered

**Scenario**: The corpus folders under `fuzz/corpus` are compared with the registered target names.

**Expected**: The two lists are equal and not empty.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Deadline_HangingTarget_IsReportedAsFailure

**Scenario**: The replay mechanism runs a fake target that never returns, with a 200 ms deadline, then a target that
returns at once and a target that throws.

**Expected**: The hang is reported as a failure that names the seed and the deadline (`did not finish within 0.2 seconds
(a hang)`); the quick target is a success; the throwing target is reported with its exception type and message.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Sandbox_FileOutsideScratch_IsReportedAsCrash

**Scenario**: A PDF seed is extracted into a fuzz sandbox, the containment check passes, and a file is then written
beside the scratch folder.

**Expected**: The containment check reports a crash that names the stray file.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Sandbox_FileInProcessFolder_IsReportedAsCrash

**Scenario**: A PDF seed is extracted into a fuzz sandbox, the containment check passes, and a file is then written in
the per-process folder, three levels above the scratch folder.

**Expected**: The containment check reports a crash that names the stray file.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_ResourceGuard_ContainedOutOfMemory_IsReportedAsCrash

**Scenario**: The resource guard observes an action that catches a real `OutOfMemoryException` (an array longer than
.NET allows), and an action that catches an ordinary exception.

**Expected**: The first is reported as `OutOfMemoryException`; the second is not reported.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_ResourceGuard_ContainedStackExhaustion_IsReportedAsCrash

**Scenario**: The resource guard observes an action that throws and catches an `InsufficientExecutionStackException`,
the exception a recursion guard raises close to a stack overflow, thrown directly so the test process never comes near
a real overflow.

**Expected**: The exception is reported as `InsufficientExecutionStackException`, and it is classified as fatal to a
replay.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_ExceptionPolicy_ContainedDefectException_IsReportedAsCrash

**Scenario**: Two document targets for plain text run on the real engine with a test backend that throws a
`NullReferenceException` and an `InvalidDataException`; the engine contains both as unreadable results.

**Expected**: The first target reports a crash that carries the `NullReferenceException` and names its type; the second
returns normally, because the malformed-input exception is on the allow-list.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_ExceptionPolicy_InnerExceptionsAndThrower_AreJudged

**Scenario**: The exception policy judges an allowed chain (`InvalidDataException` over `XmlException`), a defect
wrapped in an allowed exception, an `AggregateException` that holds a defect, an `ArgumentException` raised by
`System.IO.Packaging`'s part-name check and one raised by the test, an `InvalidOperationException` raised by
`System.IO.Packaging`, and a cancellation with and without a request.

**Expected**: Only the allowed chain, the packaging part-name exception, and the requested cancellation are documented
outcomes; a defect anywhere in a chain, an exception from a thrower the list does not name, and an unrequested
cancellation are crashes.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_Cli_LogOption_WritesNoFile

**Scenario**: The command-line target parses `--silent --log <file>` with the file in a folder that does not exist.

**Expected**: Neither the folder nor the file is created, and the argument list holds `--results` in place of `--log`.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_ZipCrcRepair_EditedStoredEntry_GetsItsChecksum

**Scenario**: One byte of the text of the stored Word seed `clean.seed` is changed, which leaves its recorded CRC-32
stale, and the checksum repair of the Office targets is applied.

**Expected**: Every entry of the repaired package records the CRC-32 that the .NET zip writer computes for its content,
so a mutation of the XML reaches the Open XML or Visio parser instead of failing the checksum.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_ZipCrcRepair_InputShorterThanEndRecord_IsReturnedUnchanged

**Scenario**: The checksum repair is applied to every input from 0 to 21 bytes long (shorter than the 22-byte end of
central directory record), each filled with the end record signature.

**Expected**: Each input is returned as an equal copy, without an exception.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_ZipCrcRepair_TruncatedCentralDirectory_ReturnsTheBytes

**Scenario**: A one-entry stored package with a stale checksum has its central directory cut to every shorter length,
keeping the end record, which still points at the directory and claims one entry; the checksum repair is applied to
each.

**Expected**: Each package is returned without an exception as a copy of the same length that differs from the input at
most in the two checksum fields of the entry.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

#### FuzzCorpus_ZipCrcRepair_BogusOffsets_AreReturnedUnchanged

**Scenario**: A one-entry stored package with a stale checksum, which the repair does change, is damaged six ways: the
directory offset far past the end and at the last bytes, the local header offset far past the end and at the last
bytes, a local name length that runs past the end, and an entry size that runs past the end; the checksum repair is
applied to each.

**Expected**: Each damaged package is returned unchanged, without an exception.

**Requirement coverage**: `DocDown-OTS-SharpFuzz-Instrumentation`.

### Requirements Coverage

- **`DocDown-OTS-SharpFuzz-Instrumentation`**: FuzzCorpus_Replay_Cli_EveryInputIsHandled,
  FuzzCorpus_Replay_Docx_EveryInputIsHandled, FuzzCorpus_Replay_ImageDimensions_EveryInputIsHandled,
  FuzzCorpus_Replay_Pdf_EveryInputIsHandled, FuzzCorpus_Replay_Pptx_EveryInputIsHandled,
  FuzzCorpus_Replay_Sniff_EveryInputIsHandled, FuzzCorpus_Replay_Vsdx_EveryInputIsHandled,
  FuzzCorpus_Replay_Xlsx_EveryInputIsHandled, FuzzCorpus_Seeds_EveryTarget_HasAtLeastOneSeed,
  FuzzCorpus_Seeds_EveryCorpusFile_HasSeedExtension, FuzzCorpus_Registry_EveryTarget_IsRegistered,
  FuzzCorpus_Deadline_HangingTarget_IsReportedAsFailure, FuzzCorpus_Sandbox_FileOutsideScratch_IsReportedAsCrash,
  FuzzCorpus_Sandbox_FileInProcessFolder_IsReportedAsCrash,
  FuzzCorpus_ResourceGuard_ContainedOutOfMemory_IsReportedAsCrash,
  FuzzCorpus_ResourceGuard_ContainedStackExhaustion_IsReportedAsCrash,
  FuzzCorpus_ExceptionPolicy_ContainedDefectException_IsReportedAsCrash,
  FuzzCorpus_ExceptionPolicy_InnerExceptionsAndThrower_AreJudged, FuzzCorpus_Cli_LogOption_WritesNoFile,
  FuzzCorpus_ZipCrcRepair_EditedStoredEntry_GetsItsChecksum,
  FuzzCorpus_ZipCrcRepair_InputShorterThanEndRecord_IsReturnedUnchanged,
  FuzzCorpus_ZipCrcRepair_TruncatedCentralDirectory_ReturnsTheBytes,
  FuzzCorpus_ZipCrcRepair_BogusOffsets_AreReturnedUnchanged

### Acceptance Criteria

- The twenty-three scenarios above pass on every supported runtime, and the requirement
  `DocDown-OTS-SharpFuzz-Instrumentation` is linked to them in the ReqStream trace matrix.
- `pwsh ./fuzz/run-fuzz.ps1 -Mode Build` publishes and instruments the harness without error, and a campaign run of
  every target shows coverage features that grow (the supplementary evidence above).
