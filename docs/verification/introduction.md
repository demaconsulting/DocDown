# Introduction

This document provides the verification design for DocDown, a family of .NET libraries and a
command-line tool that extract useful information from documents of many types into a scratch
folder, in a predictable layout designed to be fed to multimodal AI agents.

## Purpose

The purpose of this document is to serve as the verification design entry point and document how
requirements will be tested across all software items in this repository, covering the
DemaConsulting.DocDown.Core, DemaConsulting.DocDown.Pdf, DemaConsulting.DocDown.Pdf.Rendering,
DemaConsulting.DocDown.Tool, DemaConsulting.DocDown.Office (with its Word, Excel, PowerPoint, and Visio
format subsystems), DemaConsulting.DocDown.PowerPoint.Rendering, and
DemaConsulting.DocDown.Visio.Rendering systems. This
documentation enables formal review by mapping every requirement to named test scenarios, supports
compliance auditing by providing clear traceability from requirements through verification design
to tests, and ensures test completeness can be assessed without reading implementation code.

This document is intended for:

- Software developers implementing and maintaining tests
- Code reviewers validating test completeness against requirements
- Compliance auditors tracing requirements through verification design to tests
- Quality assurance teams validating test coverage and scenario adequacy

## Scope

This document covers the verification design for the DocDown systems and their
constituent software items, specifically:

- **DemaConsulting.DocDown.Core (System)** — Shared abstractions and the implementation of the output contract,
  organized into three subsystems
- **Detection (Subsystem)** — Identifies a document's format and the evidence behind the
  identification
  - **FormatSniffer (Unit)** — Names a format from the file extension, falling back to a
    leading-byte content signature
- **Extraction (Subsystem)** — Registration, deterministic selection, and pipeline orchestration
  - **DocDownBuilder (Unit)** — Fluent builder that collects registrations and produces an engine
  - **ExtractorRegistry (Unit)** — Immutable snapshot of registered extractors with cached
    availability
  - **ExtractorSelector (Unit)** — Pure ranking function that chooses the best available extractor
    deterministically
  - **DocDownEngine (Unit)** — Public facade that orchestrates one extraction end to end
- **Output (Subsystem)** — The sole write path: scratch preparation, path containment, and artifact
  serialization
  - **ScratchFolder (Unit)** — Owns the output directory and the path-safety gate
  - **ExtractionSink (Unit)** — Allocates every path, writes bytes, and records notes and the
    content inventory
  - **ContentWriter (Unit)** — Finalizes `content.md` and any `parts/` files
  - **SummaryWriter (Unit)** — Serializes the human-readable `summary.txt`
  - **ManifestWriter (Unit)** — Serializes `manifest.json` from the recorded output, inventory,
    and notes
  - **ReviewCommentsWriter (Unit)** — Serializes `review-comments.md`, written only when the
    document carries reviewer comments
  - **ImageTextSelector (Unit)** — Chooses the most direct of the texts a document offered for an
    image
  - **EmbeddedImageWriter (Unit)** — Writes the resolved embedded images of the Open XML backends once
    each, within the caller's size limits
  - **ImageDimensions (Unit)** — Reads raster pixel size from image headers without decoding
  - **ImageLinkText (Unit)** — Produces the alt text of an inline image link
  - Supporting helpers with no verification document of their own — `MetadataWriter` and
    `PartResourceLinkRewriter` in Output, and `OpcMetadataMapper`, `SelfTestProbe`, and
    `DocumentSource` in Extraction — are verified through their owning subsystem's scenarios;
    all of them except `DocumentSource` also have their own test files
- **DemaConsulting.DocDown.Pdf (System)** — PDF text, embedded-image, reviewer-annotation, and
  document-metadata extraction; flat, with no subsystems
  - **PdfDocumentExtractor (Unit)** — The backend the engine selects: availability, metadata,
    delegation, the content inventory, and notes
  - **PdfTextExtractor (Unit)** — Renders the layout analysis of the pages into markdown in reading
    order — headings, paragraphs, tables, lists, image links at their figures, and page markers —
    leaving hidden text and page decorations out with notes
  - **PdfRegionWriter (Unit)** — Writes a table region as a markdown table and a list region as a
    markdown list
  - **PdfIssueNotes (Unit)** — Turns the problems the PDF reader recorded into notes aggregated per
    page and per code
  - **PdfImageExtractor (Unit)** — Writes the embedded images, labeling how each was produced and
    accounting for every one it could not deliver
  - **PdfAnnotationExtractor (Unit)** — Reads the reviewer commentary a PDF carries as annotations
  - **PdfDocDownBuilderExtensions (Unit)** — The reflection-free registration seam
- **DemaConsulting.DocDown.Pdf.Rendering (System)** — Optional PDF page rendering (rasterization); flat, with no
  subsystems, and fully managed like the rest of DocDown
  - **PdfPageRenderingExtractor (Unit)** — The page-rendering backend selected when rendering is
    requested: delegates the managed aspects, rasterizes pages, and records notes for
    pages it cannot render
  - **PageRenderer (Unit)** — The single rasterization seam: opens the document with PdfKit, wraps it
    for CanvasNet.Pdf per call, and rasterizes one page to a PNG
  - **PdfRenderingDocDownBuilderExtensions (Unit)** — The reflection-free registration seam, free of
    any CanvasNet or PdfKit type
- **DemaConsulting.DocDown.Tool (System)** — The `docdown` command-line tool; three subsystems and one direct unit
  - **Program (Unit, direct)** — The entry point: priority-ordered dispatch, banner and help,
    explicit engine registration, extraction and reporting, and the auxiliary commands
  - **Cli (Subsystem)** — Command-line parsing, validation, option mapping, and output routing
    - **Context (Unit)** — The parsed arguments and the silence-aware console and log channels
    - **HelpCommand (Unit)** — Answers the `docdown help` command from the embedded help cards
  - **SelfTest (Subsystem)** — The `--validate` self-validation
    - **Validation (Unit)** — The validation driver: environment header, in-process command checks,
      the backend self-test union, and TRX/JUnit output
    - **SelfTestAdapter (Unit)** — Maps Core's dependency-free self-test records into the TestResults
      model
  - **Utilities (Subsystem)** — Helpers shared by the other subsystems
    - **PathHelpers (Unit)** — Creates the missing folder of an output file before it is written
- **DemaConsulting.DocDown.Office (System)** — Word, Excel, PowerPoint, and Visio extraction, registered together
  by `AddOffice()` or one format at a time; four format subsystems
  - **Word (Subsystem)** — Word text, real tables, embedded-image, reviewer-comment, document-control, and
    document-metadata extraction; two child subsystems and one direct unit
    - **WordDocDownBuilderExtensions (Unit, direct)** — The reflection-free registration seam for the
      Word backend
    - **Markdown (Subsystem)** — The reader-neutral document model and its projection onto markdown
      - **WordMarkdownWriter (Unit)** — Renders the model to a markdown flow: headings, lists, inline
        formatting, images, comments, footnotes, and the Document Control section
      - **WordTableWriter (Unit)** — Renders a table model as a GFM table, counting every flattened
        cell
      - **WordContentEmitter (Unit)** — The model-to-sink emission path
    - **OpenXml (Subsystem)** — The managed backend that reads a `.docx` through the Open XML SDK
      - **WordOpenXmlExtractor (Unit)** — The managed backend the engine selects and invokes,
        including page-rendering absence
      - **WordOpenXmlReader (Unit)** — Turns the Open XML DOM into the backend-neutral model
      - **WordOpenXmlImageReader (Unit)** — Yields each embedded image's bytes with passthrough
        provenance
      - **WordRevisionScanner (Unit)** — Finds every tracked change with its author, date, and
        location
      - **WordSymbolMap (Unit)** — Maps a symbol-font character (`w:sym`) to verified Unicode
  - **Excel (Subsystem)** — Workbook worksheet, cell-value (verbatim), formula, chart, drawing
    annotation, embedded-image, and document-metadata extraction; deliberately never renders; two
    child subsystems and one direct unit
    - **ExcelDocDownBuilderExtensions (Unit, direct)** — The reflection-free registration seam for the
      Excel backend
    - **Markdown (Subsystem)** — The projection of the workbook model onto markdown
      - **ExcelContentEmitter (Unit)** — The model-to-sink emission path: sheet and chart parts,
        the verbatim listing, the additive grid table, inventory counts, and notes
      - **ExcelChartWriter (Unit)** — Renders a chart's cached data series as a bounded table
    - **OpenXml (Subsystem)** — The managed backend that reads an `.xlsx` through the Open XML SDK
      - **ExcelOpenXmlExtractor (Unit)** — The managed backend the engine selects and invokes,
        including page-rendering non-applicability
      - **ExcelOpenXmlReader (Unit)** — Turns the spreadsheet package into the backend-neutral model
      - **ExcelOpenXmlImageReader (Unit)** — Yields each embedded image's bytes and worksheet
        association
      - **ExcelChartReader (Unit)** — Recovers each chart's cached data series
      - **ExcelDrawingTextReader (Unit)** — Recovers the text of the drawing shapes over a worksheet
  - **PowerPoint (Subsystem)** — Slide text, slide-title, speaker-notes, slide-order, embedded-image,
    and document-metadata extraction; rendered slide images are a separate, opt-in concern delivered by
    the `DemaConsulting.DocDown.PowerPoint.Rendering` system; two child subsystems (Markdown, OpenXml)
    and one direct unit
    - **PowerPointDocDownBuilderExtensions (Unit, direct)** — The reflection-free registration seam for
      the PowerPoint backend
    - **Markdown (Subsystem)** — The projection of the deck model onto markdown
      - **PowerPointContentEmitter (Unit)** — The model-to-sink emission path: per-slide title,
        text, speaker notes, inventory counts, and notes
    - **OpenXml (Subsystem)** — The guaranteed managed backend that reads a `.pptx` through the Open XML
      SDK
      - **PowerPointOpenXmlExtractor (Unit)** — The managed backend the engine selects and invokes,
        including the not-provided rendering fact
      - **PowerPointOpenXmlReader (Unit)** — Turns the presentation package into the backend-neutral
        model
      - **PowerPointOpenXmlImageReader (Unit)** — Yields each embedded image's bytes and slide
        association
  - **Visio (Subsystem)** — Page-name, shape-text, and directed-connector-topology extraction, plus
    embedded-image and document-metadata extraction; rendered page images are a separate, opt-in
    concern delivered by the `DemaConsulting.DocDown.Visio.Rendering` system; two child subsystems
    (Markdown, OpenXml) and one direct unit
    - **VisioDocDownBuilderExtensions (Unit, direct)** — The reflection-free registration seam for the
      Visio backend
    - **Markdown (Subsystem)** — The projection of the drawing model onto markdown
      - **VisioContentEmitter (Unit)** — The model-to-sink emission path: per-page name, shape
        text, directed topology, inventory counts, and notes
      - **VisioShapeLabeler (Unit)** — Decides how each topology endpoint is named from what the
        drawing says about it
    - **OpenXml (Subsystem)** — The guaranteed managed backend that reads a `.vsdx`/`.vsdm` through
      `System.IO.Packaging`
      - **VisioOpenXmlExtractor (Unit)** — The managed backend the engine selects and invokes,
        including the not-provided rendering fact
      - **VisioPackageReader (Unit)** — Turns the Visio package into the backend-neutral model,
        resolving page names, shape text, and the directed topology
      - **VisioImageReader (Unit)** — Yields each embedded image's bytes and page association
- **DemaConsulting.DocDown.PowerPoint.Rendering (System)** — Optional PowerPoint slide rendering
  (rasterization); flat, with no subsystems, and fully managed
  - **PowerPointPageRenderingExtractor (Unit)** — The slide-rendering backend selected when rendering is
    requested: delegates the managed aspects, rasterizes slides, and records notes for slides it cannot
    render
  - **SlideRenderer (Unit)** — The single rasterization seam over CanvasNet.Pptx
  - **PowerPointRenderingDocDownBuilderExtensions (Unit)** — The reflection-free registration seam, free
    of any CanvasNet type
- **DemaConsulting.DocDown.Visio.Rendering (System)** — Optional Visio page rendering (rasterization); flat, with no
  subsystems, and fully managed
  - **VisioPageRenderingExtractor (Unit)** — The page-rendering backend selected when rendering is requested
  - **PageRenderer (Unit)** — The single rasterization seam over CanvasNet.Vsdx
  - **VisioRenderingDocDownBuilderExtensions (Unit)** — The reflection-free registration seam

Across these systems, an extraction either writes the invariant layout (`Produced`) or it does not
(`Unreadable`). Verification therefore checks two reporting surfaces inside produced output: the
content inventory, including deliberate zeros for looked-for content, and short notes about steps
DocDown attempted but could not complete.

The following runtime OTS items, shipped with the packages, are also covered:

- **CanvasNet** — fully-managed canvas and codec library, verified by transitive evidence from the
  Pdf image tests and the Pdf, PowerPoint, and Visio rendering test suites rather than from a pipeline stage
- **CanvasNet.Charts** — fully-managed chart-rendering library used internally by CanvasNet.Pptx,
  verified by transitive evidence from the DemaConsulting.DocDown.PowerPoint.Rendering render tests
  rather than from a pipeline stage
- **CanvasNet.Pdf** — fully-managed PDF rasterization API and single-image decoder, verified by
  transitive evidence from the DemaConsulting.DocDown.Pdf.Rendering render tests and the
  DemaConsulting.DocDown.Pdf image tests rather than from a pipeline stage
- **CanvasNet.Pptx** — fully-managed PowerPoint rasterization API, verified by transitive evidence from the
  DemaConsulting.DocDown.PowerPoint.Rendering render tests rather than from a pipeline stage
- **CanvasNet.Svg** — fully-managed SVG rendering library CanvasNet.Pptx draws SVG-only slide pictures
  with, verified by transitive evidence from the DemaConsulting.DocDown.PowerPoint.Rendering render tests
  rather than from a pipeline stage
- **CanvasNet.Vsdx** — fully-managed Visio rasterization API, verified by transitive evidence from the
  DemaConsulting.DocDown.Visio.Rendering render tests rather than from a pipeline stage
- **FileScope** — confined file-access library CanvasNet depends on, verified by transitive evidence from
  the CanvasNet decode and render tests and the inspection of the shipped tool package
- **Fonts** — the font packages CanvasNet draws text with, verified by transitive evidence from the page, slide, and
  drawing render tests and the inspection of the shipped tool package and its SBOM
- **HelpCards** — built-in help library, verified by integration evidence from the
  DemaConsulting.DocDown.Tool help tests
- **Open XML SDK** — managed Open XML reader/writer, verified by transitive evidence from the
  DemaConsulting.DocDown.Office Word, Excel, and PowerPoint extraction tests rather than from a pipeline
  stage
- **PdfKit.Core** — managed PDF parser, verified by transitive evidence from the DemaConsulting.DocDown.Pdf and
  DemaConsulting.DocDown.Pdf.Rendering test suites rather than from a pipeline stage
- **PdfKit.Layout** — managed PDF layout analysis, verified by transitive evidence from the
  DemaConsulting.DocDown.Pdf text-extraction tests rather than from a pipeline stage
- **PdfKit.CJK** — predefined CJK CMaps for PdfKit, verified by transitive evidence from the
  DemaConsulting.DocDown.Pdf CJK text-extraction tests and the inspection of the shipped tool package
- **System.IO.Packaging** — managed OPC container reader, verified by direct evidence from the
  DemaConsulting.DocDown.Office Visio package-reader and Word extraction tests
- **System.Numerics.Tensors** — Microsoft vector-math library CanvasNet depends on, verified by
  transitive evidence from the CanvasNet decode and render tests and the inspection of the shipped tool package
- **TestResults** — test-results serialization library, verified by transitive evidence from the
  DemaConsulting.DocDown.Tool `--validate` tests

The following OTS tools, which build, test, and document the repository but never ship, are also covered:

- **ApiMark** — build-time API reference generator, verified by its self-validation suite
- **BuildMark** — build-notes documentation tool
- **CanvasNet Tool** — authoring-time drawing tool for the README hero image, verified by its self-validation suite and
  the hero banner check
- **FileAssert** — document assertion tool
- **LibFuzzer** — coverage-guided fuzzing driver, verified by the corpus replay tests, which replay seeds of the form
  it saves for a crashing, hanging, or memory-hungry input
- **LintMark** — Markdown lint and auto-fix tool, verified by its self-validation suite
- **PrintMark** — Markdown-to-PDF document compiler, verified by FileAssert checks of every compiled document
- **ReqStream** — requirements traceability tool
- **ReviewMark** — file review enforcement tool
- **SarifMark** — SARIF report conversion tool
- **SbomMark** — SBOM generation and checking tool, verified by its self-validation suite and a FileAssert check of
  every package
- **SharpFuzz** — instruments .NET assemblies for coverage-guided fuzzing, verified by the corpus replay tests, which
  run the fuzz targets it instruments
- **SonarMark** — SonarCloud quality report tool
- **SonarScanner** — SonarCloud analysis submission tool, verified by a FileAssert check of its report-task file
- **SysML2Tools** — architecture model lint and diagram rendering tool
- **TextLint** — spell-checking tool, verified by its self-validation suite
- **VersionMark** — tool-version documentation tool
- **xUnit** — unit-testing framework
- **YamlLint** — YAML lint and auto-fix tool, verified by its self-validation suite

This verification documentation covers the same software items as the design documentation.

Version applicability: This verification design applies to all versions of DocDown.

The following topics are explicitly excluded from this verification documentation:

- The remaining format-specific extraction library (HTML), which is
  planned but not yet implemented
- Build pipeline and CI/CD process testing
- Infrastructure and hosting environment testing
- Test projects and test infrastructure, including the shared `DemaConsulting.DocDown.TestSupport` project

## Companion Artifact Structure

Each software item covered by this document has corresponding artifacts in parallel directory
trees. In-house items have artifacts in these parallel locations:

- Requirements: `docs/reqstream/{system}/.../{item}.yaml` (kebab-case)
- Design docs: `docs/design/{system}/.../{item}.md` (kebab-case)
- Verification design: `docs/verification/{system}/.../{item}.md` (kebab-case)
- Source code: `src/{System}/.../{Item}.cs` (PascalCase for C#)
- Tests: `test/{System}.Tests/.../{Item}Tests.cs` (PascalCase for C#)

Runtime OTS items have parallel artifacts in:

- Requirements: `docs/reqstream/ots/{ots-name}.yaml` (kebab-case)
- Verification: `docs/verification/ots/{ots-name}.md` (kebab-case)

OTS tools have parallel artifacts in:

- Requirements: `docs/reqstream/ots/tools/{tool-name}.yaml` (kebab-case)
- Verification: `docs/verification/ots/tools/{tool-name}.md` (kebab-case)

Review-sets: defined in `.reviewmark.yaml`

The fuzz harness (`fuzz/`) is not a software item. Its targets are the test code of the SharpFuzz and LibFuzzer OTS
tools, and its committed seed corpora (`fuzz/corpus/{target}/*.seed`) are replayed on every build by
`test/DemaConsulting.DocDown.Tool.Tests/Fuzz/FuzzCorpusReplayTests.cs`. The scheduled fuzz campaign is not a test
tier of the trace matrix: it has no pass or fail result that a requirement can name, and its logs and crash artifacts
are supplementary evidence (see `fuzz/README.md`).

## References

- DocDown User Guide — the compiled User Guide document for this repository.
- DocDown Repository — the DocDown source repository hosted on GitHub.
