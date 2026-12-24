# OTS Verification Evidence

This document describes the overall Off-The-Shelf (OTS) verification strategy for this repository.

## Overview

Every OTS item used to build and verify this repository is verified through a combination of
self-validation CLI flags (where the tool provides a `--validate` or equivalent self-test mode)
and pipeline-evidence-based verification (where a passing CI pipeline run, having produced and
validated the expected output at each stage, constitutes proof that the tool executed correctly).

**PdfKit, the CanvasNet family, the Open XML SDK, TestResults, and HelpCards are verified differently, and deliberately
so.** None is a pipeline stage. PdfKit.Core, PdfKit.Layout, and PdfKit.CJK are runtime libraries on the critical path of
every `DemaConsulting.DocDown.Pdf` extraction, so their evidence is transitive from the extraction test suite.
CanvasNet.Pdf, CanvasNet.Pptx, CanvasNet.Vsdx, and CanvasNet are on the critical path of every rendered page (and
CanvasNet.Pdf and CanvasNet of every decoded embedded image), so their evidence is transitive from the Pdf extraction
and the Pdf, PowerPoint, and Visio rendering test suites, each of which names the exact tests that exercise them;
CanvasNet.Charts, CanvasNet.Svg, System.Numerics.Tensors, FileScope, and Fonts are never called and are evidenced by the
end-to-end tests of the packages that ship them. The Open XML SDK is on the critical path of every Word, Excel and
PowerPoint extraction, so its evidence is transitive from those extraction tests, which name the exact tests that
exercise it. `System.IO.Packaging` is referenced and called directly by `DemaConsulting.DocDown.Office` to open an OPC
container — it is how the Visio backend reads a `.vsdx` without the SDK at all — so its evidence comes from the Visio
package-reader tests as well as the Word suite. TestResults is the library `DemaConsulting.DocDown.Tool` uses to
serialize its `--validate` results, so its evidence is transitive from the tool's own serialization tests. HelpCards
serves the tool's built-in `help` command, so its evidence comes from the tool's help tests, which run the real package
against the shipped cards. A dedicated OTS test project is required only where no other evidence is available, which is
not the case for any of them; the reasoning is set out in full in each item's verification document.

Each runtime item's verification document (`docs/verification/ots/{ots-name}.md`) and each tool's
verification document (`docs/verification/ots/tools/{tool-name}.md`) records the detailed approach and named
test scenarios. OTS tools are verified by the evidence they produce in CI: their self-validation results
(`--validate --results`), FileAssert checks of their output, or, for xUnit, the test run itself.

SharpFuzz and LibFuzzer have no self-validation and run in the scheduled fuzz campaign, not in the build, so the
evidence that the build records is the replay of the committed seed corpora through the fuzz targets by the xUnit
tests in `Fuzz/FuzzCorpusReplayTests.cs` of `DemaConsulting.DocDown.Tool.Tests`. A seed is the same kind of file
that LibFuzzer saves for a crashing input, and the targets are the code that SharpFuzz instruments, so the replay
shows on every build that the harness, the targets, and the inputs they share are intact. The campaign itself (the
logs and crash artifacts of the scheduled fuzz workflow) is supplementary evidence outside the trace matrix.

## Runtime OTS Items

| OTS Item | Verification Approach |
| :------------------ | :-------------------------------------------------------------------------------------- |
| CanvasNet | Transitive: Pdf image tests; Pdf, PowerPoint, Visio rendering tests; tool package inspection |
| CanvasNet.Charts | Transitive: PowerPoint tests of a chart slide's pixels; tool package inspection |
| CanvasNet.Pdf | Transitive: Pdf.Rendering render tests and Pdf image tests; tool package inspection |
| CanvasNet.Pptx | Transitive: PowerPoint rendering tests, with graphics slides; tool package inspection |
| CanvasNet.Svg | Transitive: PowerPoint tests of SVG-only and SVG-with-fallback pictures; tool package inspection |
| CanvasNet.Vsdx | Transitive: Visio rendering tests; tool package inspection |
| FileScope | Transitive: CanvasNet decode and render tests; tool package inspection |
| Fonts | Transitive: page, slide, and drawing render tests; tool package and SBOM inspection |
| HelpCards | Integration evidence from the DemaConsulting.DocDown.Tool help tests |
| Open XML SDK | Transitive evidence from the Word, Excel and PowerPoint test suites |
| PdfKit.CJK | Transitive: Pdf CJK text-extraction tests; tool package inspection |
| PdfKit.Core | Transitive: Pdf tests and Pdf.Rendering page-count tests; tool package inspection |
| PdfKit.Layout | Transitive: Pdf text-extraction tests; tool package inspection |
| System.IO.Packaging | Direct evidence from the Visio package-reader and Word extraction tests |
| System.Numerics.Tensors | Transitive: CanvasNet decode and render tests; tool package inspection |
| TestResults | Transitive evidence from the DemaConsulting.DocDown.Tool --validate tests |

## OTS Tools

| OTS Tool | Verification Approach |
| :--- | :--- |
| ApiMark | Self-validation CLI suite: the named ApiMark_DotNetGeneration test |
| BuildMark | Self-validation CLI suite plus pipeline evidence via build-notes document |
| CanvasNet Tool | Self-validation CLI suite (`canvasnet --validate`) in the build-docs job |
| FileAssert | Self-validation CLI suite plus transitive evidence from document assertions |
| LibFuzzer | Corpus replay tests (seeds of the form the driver saves); scheduled campaign as supplementary evidence |
| LintMark | Self-validation CLI suite (`lintmark --validate`) in the quality-checks job |
| Pandoc | Pipeline evidence: FileAssert assertions on each generated HTML document |
| ReqStream | Self-validation CLI suite plus pipeline evidence via --enforce traceability |
| ReviewMark | Self-validation CLI suite plus pipeline evidence via review plan/report |
| SarifMark | Self-validation CLI suite plus pipeline evidence via SARIF markdown report |
| SbomMark | Self-validation CLI suite plus `verify`/`check` gates and a FileAssert SBOM check on every package |
| SharpFuzz | Corpus replay tests of the fuzz targets it instruments; scheduled campaign as supplementary evidence |
| SonarMark | Self-validation CLI suite plus pipeline evidence via SonarCloud report |
| SonarScanner | FileAssert check that `report-task.txt` records the submitted analysis task |
| SysML2Tools | Self-validation CLI suite plus FileAssert assertions on every rendered view SVG |
| TextLint | Self-validation CLI suite (`textlint --validate`) in the quality-checks job |
| VersionMark | Self-validation CLI suite plus pipeline evidence via version data |
| WeasyPrint | Pipeline evidence: FileAssert assertions on each generated PDF document |
| xUnit | Self-validation via discovery, execution, and TRX reporting of tests |
| YamlLint | Self-validation CLI suite (`yamllint --validate`) in the quality-checks job |
