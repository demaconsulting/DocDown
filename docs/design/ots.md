# OTS Integration Design

This document describes the overall Off-The-Shelf (OTS) integration strategy for this repository.

## Overview

`DemaConsulting.DocDown.Core` itself has zero runtime NuGet dependencies — every subsystem is implemented
exclusively against the .NET Base Class Library (`System.Text.Json`, used for manifest serialization,
is in-box on the supported frameworks). Most OTS items listed below are build-time and
quality-pipeline tools, not runtime library dependencies: each provides one stage of the
documentation, requirements-traceability, testing, and quality-reporting pipeline invoked by
`build.ps1`, `lint.ps1`, and the `.github/workflows/build.yaml` CI workflow, and none of them is
linked into, or shipped with, a compiled NuGet package.

ApiMark is a partial exception worth stating precisely. It is a build-time tool like the others —
referenced with `PrivateAssets="All"`, contributing no assembly and no dependency to any package —
but unlike the others its *output* ships: the Markdown API reference it generates is packed into
the `api/` folder of each library's NuGet package. It is the tool that is absent from the shipped
artifact, not its product.

SbomMark is a similar partial exception. Its MSBuild extension is referenced with `PrivateAssets="all"` and
contributes no assembly and no dependency to any package, but the CycloneDX and SPDX SBOMs it generates are embedded
in the `_manifest/` folder of every package.

**PdfKit, the CanvasNet family, the Open XML SDK, TestResults, and HelpCards are the exceptions, and deliberately so.**
PdfKit (`PdfKit.Core`, `PdfKit.Layout`, and the `PdfKit.CJK` CMap add-on) is the runtime PDF parser and layout analysis
that `DemaConsulting.DocDown.Pdf` depends on and that therefore flows to consumers of that package, together with
CanvasNet.Pdf's single-image decoder and CanvasNet; CanvasNet.Pdf, CanvasNet.Pptx, CanvasNet.Vsdx, and CanvasNet (with
CanvasNet.Charts and CanvasNet.Svg, which CanvasNet.Pptx draws slide charts and SVG pictures with, and PdfKit.Core,
which the PDF renderer opens documents with) are the fully managed runtime libraries the optional rendering packages
(`DemaConsulting.DocDown.Pdf.Rendering`, `DemaConsulting.DocDown.PowerPoint.Rendering`, and
`DemaConsulting.DocDown.Visio.Rendering`) depend on to rasterize pages; System.Numerics.Tensors, FileScope, and the
Fonts packages (`DemaConsulting.Fonts` and its five font data packages) are shipped transitively with every package that
references CanvasNet; the Open XML SDK (`DocumentFormat.OpenXml`, with its transitive
`DocumentFormat.OpenXml.Framework`) is the fully managed runtime library `DemaConsulting.DocDown.Office` depends on to
read an Office document, alongside `System.IO.Packaging`, which it references directly to open an OPC container;
`TestResults` is a runtime library that `DemaConsulting.DocDown.Tool` uses to serialize its `--validate` results. That
difference changes what their integration designs must record — for PdfKit an exact version pin, the frameworks it
publishes assets for, the containment that keeps its types off a public API, and the absence of native assets; for the
CanvasNet family the exact version pin and the same public-surface containment, and the confirmed absence of native
assets in their own dependency graph; for the Open XML SDK an exact version pin for restore determinism, and the fact
that it and its Framework companion are one independently-sourced component carrying no native asset; for TestResults
the one-directional dependency boundary that keeps it out of Core and Pdf — and it changes how they are verified: not
from a pipeline stage completing, but from the tests that exercise them on every run. Each is referenced only by the
packages that need it, so `DemaConsulting.DocDown.Core` keeps its zero-runtime-NuGet-dependency posture, and
`DemaConsulting.DocDown.Pdf`, `DemaConsulting.DocDown.Pdf.Rendering`, and `DemaConsulting.DocDown.Office` all stay fully
managed and runtime-identifier agnostic. HelpCards is, like TestResults, a fully managed runtime library of
`DemaConsulting.DocDown.Tool` only: it serves the built-in `help` command from the help cards embedded in the tool
assembly, and the tool's help tests verify it on every run.

## OTS Categories

OTS items fall into two categories:

- **Runtime OTS items** are linked into a package and ship with it. They are modeled in
  `docs/sysml2/model/ots.sysml` as parts of the system that ships them, with a `dependency` from each unit
  that uses them, and their documents are in `ots/`.
- **OTS tools** build, test, document, and check the repository but never ship. They are the parts of the
  `Toolchain` in `docs/sysml2/model/tools.sysml`, and their documents are in `ots/tools/`:

![OTS Tools](ToolchainView.svg)

## Runtime OTS Items

| OTS Item | System | Purpose |
| :--- | :--- | :--- |
| CanvasNet | Pdf; Pdf, PowerPoint, Visio rendering | Managed canvas/codec library: PNG encoding and decoding |
| CanvasNet.Charts | PowerPoint rendering | Draws a slide's native charts inside CanvasNet.Pptx; never called |
| CanvasNet.Pdf | Pdf; Pdf rendering | Managed embedded-image decoder and PDF rasterization API |
| CanvasNet.Pptx | PowerPoint rendering | Fully managed PowerPoint rasterization API |
| CanvasNet.Svg | PowerPoint rendering | Draws a slide's SVG pictures (preferred over any raster fallback) |
| CanvasNet.Vsdx | Visio rendering | Fully managed Visio rasterization API |
| FileScope | Pdf; all rendering | Confined file access CanvasNet opens linked files with; transitive, never invoked |
| Fonts | Pdf; all rendering | Liberation and Noto fonts CanvasNet draws text with (six packages); transitive |
| HelpCards | Tool | Built-in help library: serves `docdown help` from embedded cards |
| Open XML SDK | Office | Reads Word, Excel, and PowerPoint documents |
| PdfKit.CJK | Pdf | Predefined CJK CMaps for CID fonts without a ToUnicode map |
| PdfKit.Core | Pdf; Pdf rendering | Parses PDFs: pages, metadata, annotations, images |
| PdfKit.Layout | Pdf | Reading order, headings, hidden text, tables, lists, figures, and decorations |
| System.IO.Packaging | Office | Opens an Office document's OPC container |
| System.Numerics.Tensors | Pdf; all rendering | Vector math CanvasNet uses; transitive, never called |
| TestResults | Tool | Serializes docdown self-validation results to TRX and JUnit |

## OTS Tools

| OTS Tool | Purpose |
| :--- | :--- |
| ApiMark | Generates the packaged gradual-disclosure Markdown API reference |
| BuildMark | Generates build-notes documentation from GitHub Actions metadata |
| CanvasNet Tool | Renders document diagrams through the Pandoc filter; draws the hero image |
| FileAssert | Validates generated documents and packages against acceptance criteria |
| LibFuzzer | Generates the inputs of the fuzz campaign and saves every input that crashes, hangs, or exhausts memory |
| LintMark | Lints and auto-fixes Markdown files |
| Pandoc | Converts Markdown documentation to HTML |
| ReqStream | Enforces requirements-to-test traceability |
| ReviewMark | Enforces file review coverage and currency |
| SarifMark | Converts CodeQL SARIF results into a markdown report |
| SbomMark | Embeds and verifies the CycloneDX and SPDX SBOMs of every package; checks CycloneDX and SPDX conformance |
| SharpFuzz | Instruments the assemblies under test for the fuzz campaign and connects the fuzz targets to LibFuzzer |
| SonarMark | Generates a SonarCloud quality report |
| SonarScanner | Submits the static analysis and coverage of the build to SonarCloud |
| SysML2Tools | Validates the SysML2 architecture model and renders its views to SVG |
| TextLint | Spell-checks documentation, configuration, and source files |
| VersionMark | Captures and publishes tool-version information |
| WeasyPrint | Converts HTML documentation to PDF |
| xUnit | Discovers and executes unit and integration tests |
| YamlLint | Lints and auto-fixes YAML files |

SharpFuzz and LibFuzzer are invoked by `fuzz/run-fuzz.ps1` and the scheduled `.github/workflows/fuzz.yaml`
workflow rather than by the build: SharpFuzz is a dotnet tool pinned in `.config/dotnet-tools.json` together with
the exact `SharpFuzz` package version of the fuzz harness, and LibFuzzer is a downloaded release executable,
pinned by release tag and SHA-256 in `fuzz/run-fuzz.ps1` and bumped together with its design and verification
documents.

Each runtime item's design document (`docs/design/ots/{ots-name}.md`) and each tool's design document
(`docs/design/ots/tools/{tool-name}.md`) records its Purpose, Features Used, and Integration Pattern. Their
requirements and verification evidence are recorded in the matching `docs/reqstream/ots/` and
`docs/verification/ots/` files (under `tools/` for the tools).
