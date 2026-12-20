## LibFuzzer Verification

This document provides the verification evidence for the LibFuzzer OTS software item. Requirements for this OTS item
are defined in the LibFuzzer OTS Software Requirements document.

### Required Functionality

LibFuzzer reports any input that crashes, hangs, or exhausts the memory of a fuzz target, and saves it as a file that
reproduces the defect.

### Verification Approach

LibFuzzer has no self-validation and runs only in the scheduled fuzz campaign, which is not part of the build. The
campaign was shown to find defects: within seconds of its first run it saved an input that broke the documented
contract of the raster header reader, as a `crash-{hash}` file that the harness replays without the driver (see
`fuzz/README.md`). A campaign result cannot be named by a requirement.

The evidence that the build records is the replay of seeds of exactly this form. A saved crash artifact is a plain file
of bytes that the harness replays with `replay {target} {file}`; after the defect is fixed, the minimized file is
committed as `fuzz/corpus/{target}/regression-{id}.seed`. The corpus replay tests run every committed seed, including
every regression seed, through its target on every build, so the build proves that every input that LibFuzzer once saved
for a defect is still handled, and that the artifacts of the driver are in the form that the replay accepts.

**Limitation**: the replay tests do not run the driver, so they do not prove that the driver still detects a crash. That
evidence is the scheduled workflow, which is not part of the trace matrix and does not run in a pull request. The
replay tests enforce a time deadline of 30 seconds per seed, so a seed that makes a target hang fails the test with the
seed named instead of hanging the run; they do not isolate memory exhaustion, which is caught by the libFuzzer runs
(`run-fuzz.ps1` passes `-timeout` and `-rss_limit_mb` to the driver and caps the .NET heap).

### Test Scenarios

The scenarios are the corpus replay tests that also verify SharpFuzz; each replays every seed of one target.

#### FuzzCorpus_Replay_Cli_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/cli` is replayed through its target.

**Expected**: Every seed is handled; a seed that exposed a defect would fail the test and name the seed.

**Requirement coverage**: `DocDown-OTS-LibFuzzer-CrashDetection`.

#### FuzzCorpus_Replay_Docx_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/docx` is replayed through its target.

**Expected**: As for the command-line corpus.

**Requirement coverage**: `DocDown-OTS-LibFuzzer-CrashDetection`.

#### FuzzCorpus_Replay_ImageDimensions_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/image-dimensions` is replayed through its target.

**Expected**: As for the command-line corpus.

**Requirement coverage**: `DocDown-OTS-LibFuzzer-CrashDetection`.

#### FuzzCorpus_Replay_Pdf_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/pdf` is replayed through its target.

**Expected**: As for the command-line corpus.

**Requirement coverage**: `DocDown-OTS-LibFuzzer-CrashDetection`.

#### FuzzCorpus_Replay_Pptx_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/pptx` is replayed through its target.

**Expected**: As for the command-line corpus.

**Requirement coverage**: `DocDown-OTS-LibFuzzer-CrashDetection`.

#### FuzzCorpus_Replay_Sniff_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/sniff` is replayed through its target.

**Expected**: As for the command-line corpus.

**Requirement coverage**: `DocDown-OTS-LibFuzzer-CrashDetection`.

#### FuzzCorpus_Replay_Vsdx_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/vsdx` is replayed through its target.

**Expected**: As for the command-line corpus.

**Requirement coverage**: `DocDown-OTS-LibFuzzer-CrashDetection`.

#### FuzzCorpus_Replay_Xlsx_EveryInputIsHandled

**Scenario**: Every seed of `fuzz/corpus/xlsx` is replayed through its target.

**Expected**: As for the command-line corpus.

**Requirement coverage**: `DocDown-OTS-LibFuzzer-CrashDetection`.

### Requirements Coverage

- **`DocDown-OTS-LibFuzzer-CrashDetection`**: FuzzCorpus_Replay_Cli_EveryInputIsHandled,
  FuzzCorpus_Replay_Docx_EveryInputIsHandled, FuzzCorpus_Replay_ImageDimensions_EveryInputIsHandled,
  FuzzCorpus_Replay_Pdf_EveryInputIsHandled, FuzzCorpus_Replay_Pptx_EveryInputIsHandled,
  FuzzCorpus_Replay_Sniff_EveryInputIsHandled, FuzzCorpus_Replay_Vsdx_EveryInputIsHandled,
  FuzzCorpus_Replay_Xlsx_EveryInputIsHandled

### Acceptance Criteria

- The eight scenarios above pass on every supported runtime, and the requirement
  `DocDown-OTS-LibFuzzer-CrashDetection` is linked to them in the ReqStream trace matrix.
- `pwsh ./fuzz/run-fuzz.ps1 -Target {target} -Duration 60` runs the driver, and a crash that it finds is saved as a
  file that `replay` reproduces (the supplementary evidence above).
