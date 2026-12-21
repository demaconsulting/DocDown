# Introduction

DocDown turns a document into a predictable scratch-folder layout that downstream agents and other
automation can consume. It reports extraction facts, counts, and plain-language notes about work it
could not complete; it does not make acceptability judgments about the document itself.

The figure below shows how the pieces fit together: the `docdown` tool, or your own application using the libraries,
registers backends with Core, which selects one for the document and writes the same scratch-folder layout
whatever the format.

![DocDown architecture: your documents, the Core engine with format backends and optional page-rendering add-ons, and the scratch folder it writes](../images/architecture.png)

## Purpose

This document explains how to install, use, and interpret DocDown's libraries and command-line
tool.

## Scope

This user guide covers:

- installation of the libraries and the command-line tool
- the output contract and scratch-folder layout
- basic library usage and backend registration
- supported formats and their current extraction behavior
- the `docdown` command-line tool and its public options
- self-validation with `--validate`

It describes the API and tool surface that ship today. It does not duplicate the generated API
reference distributed with the NuGet packages.

## References

- [REF-1] Continuous Compliance Methodology
  (<https://github.com/demaconsulting/ContinuousCompliance>)

## Terms used in this guide

Three words recur throughout this guide, and they name different things:

- **Backend** — the component that reads one document format, or renders its pages. It is the
  primary term used here: `docdown --list-backends` prints the registered backends, `summary.txt`
  names the selected one in its *Backend* section, and one format may be served by more than one
  backend, as PowerPoint and Visio each are by their managed backend and an optional rendering
  backend.
- **Format package** — the NuGet package that ships one or more backends for a format, such as
  `DemaConsulting.DocDown.Office`. You install format packages; DocDown selects a backend.
- **Extractor** — the spelling the API and the CLI use where a backend needs an identifier:
  `DocDownBuilder.AddExtractor`, `engine.Extractors`, `result.SelectedExtractor`, and the extractor
  id that breaks selection ties. Read it as the code-level name for a backend.

`DemaConsulting.DocDown.Core` holds the abstractions every backend implements. A format package
brings it along as a transitive dependency, so ordinary use never references Core directly; you
reference it yourself only when you are building a backend of your own.

# Quick Start

Two audiences, two short paths. Both produce the same output layout.

## Library consumer

Install the package for the format you read, register that one backend, extract, and branch on the
outcome:

```bash
dotnet add package DemaConsulting.DocDown.Office
```

```csharp
using System;
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Word;

var engine = new DocDownBuilder()
    .AddWord() // .docx - text, tables, images; no page images
    .Build();

var result = await engine.ExtractAsync(
    documentPath: "contracts/sample-agreement.docx",
    scratchFolder: "scratch/sample-agreement",
    options: null,
    cancellationToken: CancellationToken.None);

if (result.Outcome == ExtractionOutcome.Unreadable)
{
    Console.Error.WriteLine(result.Failure?.Explanation);
    return 1;
}

Console.WriteLine(result.SummaryPath);  // paste this summary.txt into the model context window

foreach (var note in result.Notes)
{
    Console.WriteLine($"Note: {note.Message}");
}

return 0;
```

Swap `AddWord()` for `AddExcel()`, `AddPdf()`, `AddPowerPoint()`, or `AddVisio()` — one call per
format you read. To register all four Office formats (Word, Excel, PowerPoint, and Visio) in one call,
use `AddOffice()` from the `DemaConsulting.DocDown.Office` namespace. Page images come from the
optional rendering packages through `AddPdfRendering()`, `AddPowerPointRendering()`, and
`AddVisioRendering()`. Nothing else changes.

## Command-line user

Install the tool, run it once, and read the three things it tells you — the outcome, the note count,
and the path to paste into a model:

```bash
dotnet tool install -g DemaConsulting.DocDown.Tool
docdown --input sample-agreement.docx --scratch ./out
```

```text
DocDown Tool version 0.0.0
Copyright (c) DEMA Consulting

Extraction produced the output layout.
1 note(s) recorded; see summary.txt for detail.
/home/user/project/out/summary.txt
```

```bash
echo $?   # 0
```

Unless `--silent` is given, the last line is the absolute path to `summary.txt`, and the notes line
appears only when notes were recorded. `--silent` suppresses all console output, including that
path, so a caller using it must already know where the scratch folder is. Exit codes are `0` when
the output layout was written, whether or not notes
were recorded, and `1` when the document was unreadable, the scratch folder was refused, or an
argument was bad. On exit `1` the failure explanation is printed on standard error in place of the
summary path:

```text
DocDown Tool version 0.0.0
Copyright (c) DEMA Consulting

No registered extractor supports the detected format.
Detected format: ppt (application/vnd.ms-powerpoint) - detected by file extension

DocDown does not support the legacy binary Office formats, so 'ppt' cannot be extracted by any
DocDown package; only the modern XML-based Office formats are supported.
```

## Outcomes in one paragraph

An extraction ends as `Produced` — the invariant output layout was written — or `Unreadable` — the
document or the scratch folder could not be read, and the failure explanation says why. A produced
extraction may still carry notes: short factual messages about a step DocDown attempted but could
not finish. Notes are not failures. The rest of this guide fills in the detail behind those two
outcomes.

# The Output Contract

When DocDown produces an extraction, it writes the same five artifacts under the scratch folder,
plus a sixth that appears only when the document carries reviewer comments:

```text
out/
├── summary.txt         # what was extracted and where - paste this into the model context window
├── manifest.json       # machine-readable twin of summary.txt
├── metadata.json       # what the document asserts about itself, with provenance
├── content.md          # textual content as markdown, linking into images/
├── review-comments.md  # reviewer comments - only when the document has any
├── images/             # extracted embedded images
└── pages/              # rendered page images, when requested and available
```

- **`summary.txt`** — the short human- and agent-readable summary of what was extracted and where,
  including the absolute scratch path. It opens with a plain-English gist and then records Scratch,
  Source, Detected, Extracted, Status, Backend, Environment, Document metadata, Layout, What WAS
  extracted, and Could not read. When an unreadable result is written to the layout, `summary.txt`
  also includes a Failure section. The Could not read section contains the recorded notes or the
  sentence `Nothing was left incomplete.` The Document metadata section shows the author and the
  modified date. The author comes only from a field the document records as its author: a PDF's
  author entry, or an Office document's creator property. A PDF's creator entry names the application
  that produced the file, so it is never shown as the author; it stays in `metadata.json` as
  `creator`. When the document records neither an author nor a modified date, the section says so.
- **`manifest.json`** — the machine-readable twin of `summary.txt`. Its schema version is `3.3`.
  It carries a `notes` string array, a `reviewComments` array, and preserves the content inventory,
  image provenance, and
  metadata-facing details. It describes the document that was extracted and nothing else: there is
  no `environment` block, no `requestedOptions` echo of the caller's own arguments, and no
  SHA-256 digests. `summary.txt` keeps its Environment section, which is where a reader looks to
  see which backend ran and what was available when a page image is missing.
- **`metadata.json`** — what the document asserts about itself, with per-field provenance and blank
  values omitted.
- **`content.md`** — the extracted textual content as markdown, linking to extracted images.
- **`review-comments.md`** — the reviewer comments and annotations the document carries, one entry
  per comment as `- **Author** (Location): Body`, in the order the document records them. This file
  is written **only** when the document actually has reviewer comments: an empty file would assert
  that a review happened and found nothing, which is a different claim from the document never
  having been commented on. When there are none, `summary.txt` says `not present - none were
  written` in its Layout block and `manifest.json` leaves `reviewCommentsPath` null, so you never
  have to guess whether a missing file means no review or a failed extraction. The `Location` is a
  single human-readable phrase composed by the backend that knows the format: Word uses
  `§Heading — "snippet…"`, Excel uses `Sheet1!B7`, PowerPoint uses `Slide 4`, and PDF uses
  `Page 12`. A comment the document leaves unattributed is reported as `**Unattributed**` rather
  than being dropped or given a guessed name. The `Body` is written with inline markdown characters
  escaped, so a remark containing `*` or `_` reads as the reviewer typed it rather than turning
  into emphasis; `manifest.json` records the same comment text exactly as the document holds it,
  without that escaping, because it is data rather than prose.

  Two scope limits are worth knowing. A Word comment whose only content is a picture or ink
  drawing cannot be rendered as text, so it is left out of the file and counted in an extraction
  note. And PowerPoint reads the classic comment grammar only: the newer persona-based "modern"
  comments are out of scope for now, and a deck carrying them says so in an extraction note naming
  how many there are, so you can tell such a deck from one nobody commented on.

  Word symbol characters (such as bullet dots and Wingdings tick boxes) are written to
  `content.md` as the matching Unicode character. A symbol DocDown cannot confidently map is
  written as the replacement character (U+FFFD), and an extraction note states how many there are.
- **`images/` and `pages/`** — extracted embedded images and optional rendered page images.

`summary.txt` is intentionally compact because it is the artifact a user pastes into an LLM context
window. There is no What was NOT extracted section, no Completeness section, and no Diagnostics
section.

DocDown reports extraction details in only two ways:

1. **Inventory counts** — what is present, including an explicit `0` for any feature the backend
   genuinely looked for. For example, a deck with no speaker notes still reports `0 sets of speaker
   notes`. What a backend leaves out on purpose, and facts about how a part of the document was read,
   are counts too: Word counts a table of contents it skipped, and PDF counts the hidden characters
   and page decorations it left out and the pages it found to be scanned.
2. **Plain-language notes** — short factual messages about a step DocDown attempted but could not
   complete. A note carries only a message and no extra classification or follow-up fields, and it
   never characterizes the document.

In the API, `result.Notes` is an `IReadOnlyList<ExtractionNote>`, and each `ExtractionNote` exposes
only `Message`.

Outcomes are simple:

- **`ExtractionOutcome.Produced`** — the invariant output layout was written.
- **`ExtractionOutcome.Unreadable`** — the document could not be read or the scratch folder was
  refused. The failure explanation states why, and the CLI exits `1`.

Page rendering follows the same reporting model:

- For a paginated format, if `--pages` was requested but no renderer is available, DocDown still
  writes the layout and records a plain note that pages were not rendered.
- For a non-paginated format such as an Excel workbook, a page request is honored with silence.

The scratch folder is an explicit boundary. DocDown writes fixed artifact names beneath that root
and refuses unsafe or unusable scratch targets rather than guessing at another location.

Backends are registered explicitly rather than discovered by reflection or assembly scanning, so
a host decides exactly which backends are available and the command-line tool can be published as a
single-file executable.

# Project Status

Seven packages are implemented and under active development:
`DemaConsulting.DocDown.Core`, which holds the shared abstractions and output contract;
`DemaConsulting.DocDown.Pdf`, which extracts PDFs; `DemaConsulting.DocDown.Pdf.Rendering`, an
optional add-on that rasterizes PDF pages to images; `DemaConsulting.DocDown.Office`, which extracts
Word documents, Excel workbooks, PowerPoint presentations and Visio drawings;
`DemaConsulting.DocDown.PowerPoint.Rendering`, an optional add-on that rasterizes PowerPoint slides
to images; `DemaConsulting.DocDown.Visio.Rendering`, an optional add-on that rasterizes Visio pages
to images; and `DemaConsulting.DocDown.Tool`, the
`docdown` command-line tool.

`DemaConsulting.DocDown.Pdf` is fully managed and ships no native assets: it reads PDFs through the
`DemaConsulting.PdfKit.Core`/`DemaConsulting.PdfKit.Layout` packages (with `DemaConsulting.PdfKit.CJK` for the
predefined Chinese, Japanese, and Korean character maps) and decodes embedded images through
`DemaConsulting.CanvasNet.Pdf`/`DemaConsulting.CanvasNet`, all of them fully managed.
`DemaConsulting.DocDown.Pdf.Rendering` is also fully
managed, depending on the `DemaConsulting.PdfKit.Core` package to open documents and the
`DemaConsulting.CanvasNet.Pdf`/`DemaConsulting.CanvasNet` packages for rasterization, so it carries
no native assets either and is runtime-identifier agnostic.

The Word and Excel backends are fully managed and read `.docx` and `.xlsx` on every platform
with no native dependency. The PowerPoint backend is fully managed on every platform and can also
rasterize slides through `DemaConsulting.DocDown.PowerPoint.Rendering`, which depends on the
`DemaConsulting.CanvasNet.Pptx`/`DemaConsulting.CanvasNet`/`DemaConsulting.CanvasNet.Charts`
and `DemaConsulting.CanvasNet.Svg`
packages and so carries no native assets either. The Visio backend is likewise fully managed on
every platform and can also rasterize pages through `DemaConsulting.DocDown.Visio.Rendering`, which
depends on the `DemaConsulting.CanvasNet.Vsdx`/`DemaConsulting.CanvasNet` packages and so carries no
native assets either.

DocDown does not support the legacy binary Office formats (`.doc`, `.xls`, `.ppt`, `.vsd`). It
recognizes them and says so plainly instead of reporting an unrecognized file.
`DemaConsulting.DocDown.Html` is
planned and not yet available.

# Continuous Compliance

DocDown follows the
[Continuous Compliance](https://github.com/demaconsulting/ContinuousCompliance) methodology, which
ensures compliance evidence is generated automatically on every CI run.

## Key Practices

- **Requirements Traceability**: Every requirement is linked to passing tests, and a trace matrix is
  generated on each release.
- **Linting Enforcement**: LintMark, TextLint, and YamlLint are enforced before any build
  proceeds.
- **Automated Audit Documentation**: Each release ships with generated requirements,
  justifications, trace matrices, and quality reports.
- **CodeQL and SonarCloud**: Security and quality analysis runs on every build.

# Installation

Install one format package per format you actually read. Each format package brings
`DemaConsulting.DocDown.Core` with it as a transitive dependency, so ordinary use never references
Core directly; install Core yourself only when you are building a backend of your own.

| Format | Package (all prefixed `DemaConsulting.DocDown.`) | Optional extra | Platform note |
| --- | --- | --- | --- |
| PDF `.pdf` | `Pdf` | `Pdf.Rendering` for page images | Fully managed; every platform |
| Word `.docx`+ | `Office` | — | Managed; every platform |
| Excel `.xlsx`+ | `Office` | — | Managed; a workbook is not paginated |
| PowerPoint `.pptx`+ | `Office` | `PowerPoint.Rendering` for slide images | Fully managed |
| Visio `.vsdx`+ | `Office` | `Visio.Rendering` for page images | Fully managed |
| Any format, from a shell | `Tool` | — | Global or local tool manifest install |
| Your own backend | `Core` | — | Abstractions only; extracts nothing itself |

## Supported and unsupported formats

| Format | Extensions | Package | Text, tables, images | Page images |
| --- | --- | --- | --- | --- |
| PDF | `.pdf` | `DemaConsulting.DocDown.Pdf` | Yes | With `DemaConsulting.DocDown.Pdf.Rendering` |
| Word | `.docx`+ | `DemaConsulting.DocDown.Office` | Yes | No |
| Excel | `.xlsx`+ | `DemaConsulting.DocDown.Office` | Yes | Not applicable; not paginated |
| PowerPoint | `.pptx`+ | `DemaConsulting.DocDown.Office` | Yes | With `DemaConsulting.DocDown.PowerPoint.Rendering` |
| Visio | `.vsdx`+ | `DemaConsulting.DocDown.Office` | Yes | With `DemaConsulting.DocDown.Visio.Rendering` |

The variants are the macro-enabled, template, and slide-show forms of each format, read exactly like the base
format. Detection is by file extension. When the extension is missing or unknown, DocDown checks the leading bytes
instead: a `%PDF-` header is read as a PDF, and a leading HTML doctype or root element is recognized as HTML. The
manifest then records `detectionBasis` as `contentSignature`. The main-part content type is not consulted, and an
embedded macro project is ignored, so macros are never executed:

- **Word:** `.docm`, `.dotx`, `.dotm`
- **Excel:** `.xlsm`, `.xltx`, `.xltm`
- **PowerPoint:** `.pptm`, `.potx`, `.potm`, `.ppsx`, `.ppsm`
- **Visio:** `.vsdm`, `.vstx`, `.vstm` (stencils `.vssx` and `.vssm` are not supported)

Formats DocDown recognizes but does not extract today:

| Format | Extensions | What happens |
| --- | --- | --- |
| Legacy binary Office | `.doc`, `.xls`, `.ppt`, `.vsd` | Recognized, then refused as unsupported (`Unreadable`) |
| HTML | `.html`, `.htm` | Recognized; `DemaConsulting.DocDown.Html` is planned and not yet available |
| Anything else | — | Reported as an unrecognized format rather than guessed at |

### Office documents with unsafe or damaged structure

Some Word, Excel, and PowerPoint files are built in a way DocDown will not read in full, because reading them
could harm the process doing the extraction. DocDown checks for this before it reads a document, and it always
says what it refused and why:

- **XML nested more than 256 levels deep.** The library DocDown reads these formats with handles each level of
  nesting with another step on the thread's stack, and a file nested deep enough would end the whole process,
  which no error handling can stop. Real documents nest a few dozen levels at most. When the document's main part
  (the body of a document, the workbook part, or the presentation part) nests deeper than 256 levels, the
  outcome is `Unreadable` and the explanation says the main part nests its XML more than 256 levels deep. When
  another part does, such as a header, a worksheet, or a slide, DocDown reads the rest of the document and adds a
  note such as "1 header part was not read because its XML nests more than 256 levels deep, beyond what DocDown
  reads safely." A skipped worksheet or slide keeps its place, with no content. Notes name parts by kind, never by
  their name inside the package. Visio drawings are read in a way that does not have this limit.
- **A link to a part that is missing.** A damaged or hand-edited file can declare a link, inside the package, to a
  part that was never written, such as a data connection or an image. DocDown skips that one item and reads the
  rest, with a note such as "1 relationship in the package points to a part that is missing, so that item was
  skipped." Removing the link means copying the whole package, so a document larger than 1 GiB that needs a link
  removed is `Unreadable` instead, with an explanation naming the limit.
- **A DTD (document type declaration).** A DTD can define entities that make a reader open other files or expand
  text without limit, so DocDown refuses, on purpose, for safety, every Word, Excel, PowerPoint, or Visio document
  in which any XML entry of the package carries one: any part, whether or not DocDown reads it, the list of content
  types, or any relationship entry. DocDown checks every entry before it reads anything, and never processes the
  DTD. The outcome is `Unreadable` and the explanation says that the document contains a DTD, which DocDown
  refuses for safety; that explanation is given only when a DTD was found. No option turns this off. Ordinary
  Office files never carry a DTD; one that does was usually made by another tool or edited by hand, so save it
  again from its application, or print it to PDF.
- **A part that decompresses to too much XML.** An Office file is a compressed package, and repeated XML
  compresses so well that a file of a few megabytes can hold hundreds of megabytes of it. DocDown measures each part
  of a Word, Excel, or PowerPoint document before reading it. When the package's XML adds up to more than 1 GiB, or
  the main part, a worksheet, or the package's list of content types or relationships is larger than 256 MiB, the
  outcome is `Unreadable` and the explanation names the limit. When another part is larger than 256 MiB, such as
  a comments part or a chart, DocDown reads the rest of the document and adds a note such as "1 comments part was
  not read because its XML decompresses to more than 256 MiB, beyond what DocDown reads safely." Real parts are far
  smaller: a slide or chart is kilobytes, and a large worksheet tens of megabytes.
- **A package built to make reading it costly.** Before it reads any part, DocDown checks the package's own list of
  entries (its central directory) and the start of every part. A Word, Excel, PowerPoint, or Visio document is
  `Unreadable`, with an explanation naming the limit, when its package declares more than 100,000 entries (real
  packages hold tens to a few thousand); when its list of entries is larger than 64 MiB, or the package's records
  place that list where it does not fit, so its size cannot be confirmed; or when reaching the first elements of all
  its parts together takes more than 128 MiB of reading, as when many parts each start with a long run of padding,
  because DocDown cannot then confirm that the document carries no DTD. Ordinary Office files are far within these
  limits.

## Installing the packages

Install the libraries using the .NET CLI. Reference only the format packages you read; each brings
`DemaConsulting.DocDown.Core` with it, so you do not add Core yourself unless you are building a
backend of your own:

```bash
dotnet add package DemaConsulting.DocDown.Pdf
```

To also rasterize PDF pages to images, add the optional rendering package. It depends on the fully
managed `DemaConsulting.PdfKit.Core` and `DemaConsulting.CanvasNet.Pdf`/`DemaConsulting.CanvasNet`
packages, so it carries no native assets and is runtime-identifier agnostic like the rest of the
library:

```bash
dotnet add package DemaConsulting.DocDown.Pdf.Rendering
```

To extract Word documents, Excel workbooks, PowerPoint presentations, or Visio drawings, add the
Office package. It ships all four format backends, reads every format on every platform with no native
dependency, and registers them together through `AddOffice()` (or one at a time through `AddWord()`,
`AddExcel()`, `AddPowerPoint()`, and `AddVisio()`). The legacy binary `.doc`, `.xls`, `.ppt`, and
`.vsd` formats are not supported by DocDown; each is recognized and refused with a plain explanation:

```bash
dotnet add package DemaConsulting.DocDown.Office
```

To also rasterize PowerPoint slides to images without depending on Windows or an installed
PowerPoint, add the optional rendering package. It depends on the fully managed
`DemaConsulting.CanvasNet.Pptx`/`DemaConsulting.CanvasNet`/`DemaConsulting.CanvasNet.Charts`
and `DemaConsulting.CanvasNet.Svg`
packages, so it carries no native assets and is runtime-identifier agnostic like the rest of the
library:

```bash
dotnet add package DemaConsulting.DocDown.PowerPoint.Rendering
```

To also rasterize Visio pages to images without depending on Windows or an installed Visio, add the
optional rendering package. It depends on the fully managed
`DemaConsulting.CanvasNet.Vsdx`/`DemaConsulting.CanvasNet` packages, so it carries no native assets
and is runtime-identifier agnostic like the rest of the library:

```bash
dotnet add package DemaConsulting.DocDown.Visio.Rendering
```

Install the command-line tool globally, or into a local tool manifest so the version travels with
the repository:

```bash
dotnet tool install -g DemaConsulting.DocDown.Tool          # global
dotnet tool install --local DemaConsulting.DocDown.Tool     # local tool manifest
```

The tool requires a **.NET 10 or later runtime**: it rolls forward to the newest major runtime installed
(`RollForward` `LatestMajor`). It is built only for supported runtimes because a tool is executed rather than
referenced, so end-of-support frameworks would add no reachable surface.
Every backend it carries, including PDF page rendering, PowerPoint slide rendering, and Visio page rendering, is
fully managed and runtime-identifier agnostic, so one package installs and runs on every platform with a
.NET 10 or later runtime. The libraries are unaffected — they support .NET 10 and later and are
platform-neutral, including the optional page renderers `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering`, so referencing them
never constrains your project to the tool's runtime.

Every package, the libraries and the tool, embeds a software bill of materials (SBOM) in both the CycloneDX and the
SPDX formats, listing the components it ships.

## API Documentation

Detailed API documentation for all public types and members is distributed in the `api/` folder of
the NuGet package. `api/api.md` indexes the namespaces, each namespace page lists its types, and
each type page carries the signature, the summary prose, and links to each member. Read only as far
down as the question requires.

The command-line tool package is the one exception: `DemaConsulting.DocDown.Tool` has no public
API. Its interface is the command line documented below, so it ships no `api/` folder.

# Usage

`DemaConsulting.DocDown.Core` provides the extraction engine and the abstractions that define the
output contract. It extracts nothing on its own: a host registers one or more format-specific
backends with it. `DemaConsulting.DocDown.Pdf` and `DemaConsulting.DocDown.Office` are
those backends, and each is registered by an explicit `Add…()` call.

Selection is deterministic. DocDown detects the document format, keeps the backends that both match
that format and are available in the current environment, prefers a backend that can render pages
when pages were requested and a renderer is available, and then breaks any remaining tie by backend
priority and extractor id.

## Extracting a PDF

Register the PDF backend, build an engine, and extract:

```csharp
using System;
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf;

var engine = new DocDownBuilder()
    .AddPdf()
    .Build();

var result = await engine.ExtractAsync(
    documentPath: @"C:\documents\report.pdf",
    scratchFolder: @"C:\scratch\report",
    cancellationToken: CancellationToken.None);

if (result.Outcome == ExtractionOutcome.Unreadable)
{
    Console.Error.WriteLine(result.Failure?.Explanation);
    return 1;
}

Console.WriteLine(result.Outcome);     // Produced
Console.WriteLine(result.SummaryPath); // the summary.txt to paste into an LLM context

foreach (var note in result.Notes)
{
    Console.WriteLine(note.Message);
}

return 0;
```

`AddPdf()` is the entire registration surface for the managed PDF backend. Registration is explicit
rather than reflection-based, so the set of backends in an engine is exactly the set your code asked
for.

## What the PDF package provides, and what it does not

`DemaConsulting.DocDown.Pdf` extracts:

- **Text** — in reading order, so a multi-column page reads the way a person would read it rather
  than the way it was painted. A paragraph that runs from one column into the next is joined into
  one paragraph; one that runs onto the next page is left split, so every passage stays under the
  marker of the page it is on. Ligatures such as "ﬁ" are expanded, a word hyphenated at a line end is
  joined, and the text is normalized (Unicode form C), keeping superscripts and similar characters.
  Chinese, Japanese, and Korean text drawn with a font that relies on a predefined character map is
  read too. The text is always the text of the glyphs the page draws: replacement text a PDF attaches
  to drawn glyphs (`/ActualText`) is never drawn, so DocDown never writes it.
- **Headings** — the headings a tagged PDF declares, at their declared level; a level deeper than
  six is written at level six, the deepest Markdown has. An untagged PDF declares no headings, so
  DocDown writes the ones its font sizes and weights set apart from the body text: a short line set
  clearly larger than the body text, or a bold line of body size that introduces a paragraph. The
  largest style is level one, the next level two, and so on, the same on every page of one
  extraction. The rule is conservative: body text is never made a heading, a bold label at the
  start of a paragraph stays in its paragraph, and a heading set in the body's own style is not
  found. Sizes are compared with the body text DocDown writes, so text left out as hidden or as
  possibly hidden cannot make visible body text a heading. On a page read from its tags, only the
  declared headings are used. An untagged heading that repeats the declared title appears twice,
  once as the title and once where the page draws it.
- **Tables** — written as Markdown tables where they are read, whether the PDF tags them or they are
  only drawn as a ruled grid or aligned columns. The first row is the header unless the PDF marks a
  header row; a caption is written on its own line just before the table. Markdown has no merged
  cell, so a merged cell's text is kept in its first cell, the others are left empty, and a note
  counts them. Tables are counted in the content inventory.
- **Lists** — written as Markdown lists: numbered lists as ordered lists with the document's own
  numbers, and bulleted ones as unordered lists. A lettered or roman list keeps each item's label,
  such as "a)", after a `-` marker rather than a second number (`- a) Prepare the agenda`); a list a
  tagged PDF nests is indented under its item. A table nested in a list item, or a table or list nested
  in a table cell, is written as plain text and counted in the flattened-cells note. List items are
  counted in the content inventory.
- **Embedded images** — written to `images/` and linked from `content.md` where the figure that
  draws them is read. When the figure has a caption or an alternate description, it becomes the
  link text, helps name the file, and is recorded as the image's description in `manifest.json`;
  the caption also stays in the text. A caption is read like any other visible text, so hidden text in
  it is left out. An alternate description (a tagged figure's `/Alt`) is never drawn on the page: it
  is the author's own description of the image, used as the Word backend uses a picture's
  description. DocDown does not filter it, so a document can put text there that no reader of the
  page sees; treat an image description from an untrusted PDF with the same care as its text.
- **Document metadata** — the title, author, and page count the document declares. The declared title
  also heads `content.md` as its first heading. Like an alternate description, it is never drawn on a
  page and DocDown does not filter it, so treat the title of an untrusted PDF with the same care as its
  text.

`content.md` holds the text a reader of the page sees, so some page content is deliberately left
out. Leaving it out is a choice, not a failure, so it is counted in the content inventory of
`summary.txt` and `manifest.json` rather than noted, and the text itself is never quoted:

- **Hidden text** — text painted white on white (also inside an outlined box or a table's borders or crossed by a
  line, and in any color the PDF reader can convert, such as Lab or spot colors), too faint against its background
  (such as 0.95 gray on white; light gray that you can read, such as a 0.85 gray watermark, is kept), clipped out of
  view, in a layer that is turned off, drawn invisibly, drawn with a font whose glyphs paint nothing, made the color of
  the page by a blend mode (such as white text under Multiply, or black text under Screen), drawn under a soft mask (a
  see-through mask that can hide it entirely and that DocDown does not evaluate) or under a blend mode DocDown cannot
  work out (an unknown one, or any blend mode other than Normal over a picture, a gradient, or a curved shape), smaller
  than 3 points (in height, measured straight across the line even when the text is slanted or sheared flat, or in
  width when it is squeezed by horizontal scaling), and the like, wherever it is: in a paragraph, a table cell or
  caption, a list item, or a figure caption. Hidden text is a known way to plant content a person never sees. It is
  counted as `hidden characters omitted`, by reason and page; the count is always stated, so
  `0 hidden characters omitted` tells you none was found. Text under a blend mode DocDown cannot work out is left out
  even when you can read it, and counted as `possibly hidden by a blend mode`; if that count appears, check the
  inventory and render the page images (`--pages`) to see the page as it is drawn. Letters squeezed together until
  each is drawn over most of the one before it, so that the line prints as a smudge, are left out the same way and
  counted as `glyphs drawn on top of each other`, also when it is one letter repeated; ordinary kerning, tight letter
  spacing, and text drawn twice a fraction of a point apart to look bold (written once) are kept. A drawn glyph
  whose font says it stands for more than four characters, such as a period that reads as a whole sentence, is left
  out the same way and counted as `glyph text longer than the glyph`; a real ligature such as "ffi" is kept. The one
  exception is the OCR text of a scanned page, which is that page's only text. Most producers draw it invisibly over
  the page image; some draw it under the page image, so the image covers it. It is kept only when the page
  is one image whose visible part covers at least 80 percent of the page (an image that is hidden, clipped to a small
  area, mostly off the page, or partly painted over does not count, or counts only for the part you can see) with
  almost no visible text (fewer than 20 visible letters, or at most 5 percent of the page's letters; letters DocDown
  leaves out itself, such as squeezed or flattened ones, are not visible text), and only where
  being drawn invisibly, or lying under that page image (drawn before it), is its only hidden reason. The image must
  also look like a genuine scan: a picture of at least 16 by 16 pixels (not a tiny image stretched over the page, and
  not a one-color stencil mask), fully opaque (no transparency mask, see-through paint, or blend mode), drawn whole
  (not clipped to a strip or around a hole, and not partly painted over), and showing real content rather than a
  blank or nearly uniform color, judged over every area of the picture so that scattered dots on a blank picture do
  not count as content. Such pages are
  counted as `pages with OCR-layer text`, with the number of characters kept. Invisible text on any other page, such
  as invisible instructions beside a visible paragraph, is left out and counted like any other hidden text, and so is
  text covered by anything other than the page image (an opaque box, a small picture, a page-sized image that is not a
  genuine scan, something drawn over a page image that was painted first, or something drawn over the text after the
  page image, however small), counted as `covered by something drawn over it`. Fully transparent text over a
  picture is also left out, counted as `fully transparent`, even when it is a scan's OCR text. A genuine scan whose
  page image fails one of these checks (a nearly blank scan, a tiny one, or one DocDown cannot decode) loses its OCR
  text the same way: it is left out and counted as hidden, never kept by mistake. Checking a page image decodes it,
  so each image is checked once per document, and the decoding for one document is limited to about 4.3 billion
  pixels (more than 500 pages scanned at 300 dpi); pages beyond that lose their OCR text the same safe way.
- **Page decorations** — running headers and footers, page numbers, margin text, and other page
  furniture the PDF marks or repeats on page after page, counted as `page decoration blocks omitted`.
- **Annotation appearances and form-field values** — not extracted yet. Text that exists only in how
  an annotation is drawn, including the values a reader sees in filled form fields, is not in
  `content.md` and is not counted; reviewer comments are reported in `review-comments.md` instead.

For example, a page with a short paragraph, a captioned table, and a white-on-white word produces:

```markdown
<!-- docdown:page 1 -->

The figures below come from the regional offices.

Table 1: Quarterly figures

| Region | Q1 | Q2 |
| --- | --- | --- |
| North | 10 | 12\|14 |
```

with `16 hidden characters omitted (same color as the background: 16; page 1)` on the Contains line of
`summary.txt`, and no note.

Hidden-text detection is a best-effort defense, not a guarantee: treat `content.md` from an untrusted
PDF as untrusted input. DocDown decides what is hidden from the page content, without rendering it,
so some text a reader cannot see is still written and not counted. The known limits are:

- text over a background the PDF reader cannot see, such as white text on a white picture, a
  gradient, a pattern, a curved or rotated shape, see-through paint, or a thick line drawn over most
  of each letter, whose color is not compared with what lies behind it (very light or very dark text
  there is kept, because that is ordinary text on pictures and diagrams);
- text that is faint but above the contrast limit, such as very small, very light text;
- fonts whose glyphs draw nothing in a font the PDF reader does not examine (the standard fonts,
  Type 1 fonts, and fonts that are not embedded), and fonts whose glyphs draw something other than
  the text they map to (a crafted character map within the four-character limit);
- text, or part of a scanned page's image, covered by something other than an opaque rectangle or
  picture (a curved, outlined, rotated, or see-through shape), or covered late on a page with very
  many drawing operations, and text inside the outline box of a curved clipping shape but outside the
  shape itself;
- text under an opaque box drawn after 64 or more page-sized pictures, which the PDF reader stops tracking, so it
  does not see the box covering the text;
- text under a white stencil mask (a one-color image mask), which the PDF reader does not treat as covering it;
- text inside a group of drawing operations that is drawn with a blend mode other than Normal, such
  as black text in a group drawn with the Screen blend mode on a white page, which shows white;
- letters squeezed together so that each overlaps up to half of the one before it, which can still be hard to read,
  overlapping punctuation, and letters the PDF reader places on different lines;
- text in a font that gives its glyphs no width, whose letters can be stacked on top of each other or slanted flat
  without DocDown being able to measure them;
- a figure's alternate description (`/Alt`) and the document's declared title (`/Title`), which are
  written as declared, as described above;
- a page crafted to look exactly like a scan with an OCR layer: one page-sized picture that passes every check above
  (at least 16 pixels a side, opaque, drawn whole, with varied content such as noise or any unrelated photo), with
  invisible text over it or text under it, and almost no visible text. DocDown cannot tell it from a genuine scan, so
  its text is kept and counted as `pages with OCR-layer text`; treat that count as a sign the page's text was not
  visible on the page. Up to 0.01 percent of the picture may be clipped away or painted over, a rounding allowance.

These limits are tracked with the PDF library. The same caution works the other way: text DocDown cannot judge
is sometimes left out although you can read it, most often text under a blend mode over a picture, a gradient, or a
curved shape, counted as `possibly hidden by a blend mode`. When the inventory lists text left out that you expected
to see, render the page images (`--pages`) and compare.

It does **not** render pages to images on its own. The package is fully managed and ships no native
assets, which is what lets it run anywhere .NET runs. If you request rendered pages without the
rendering package registered, extraction still produces the layout and a note explains that rendered
page images need the separate PDF page-rendering package.

## Rendering pages with DemaConsulting.DocDown.Pdf.Rendering

`DemaConsulting.DocDown.Pdf.Rendering` is that separate package. Register it alongside the managed
PDF backend and request rendered pages:

```csharp
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Rendering;

var engine = new DocDownBuilder()
    .AddPdf()
    .AddPdfRendering()
    .Build();

var options = new ExtractionOptions { RenderPages = true, PageRenderDpi = 150 };

var result = await engine.ExtractAsync(
    @"C:\documents\report.pdf",
    @"C:\scratch\report",
    options,
    CancellationToken.None);
```

A few things are worth knowing:

- **Selection is still automatic.** For a PDF, DocDown prefers the page-rendering backend only when
  pages were requested and a renderer is available. Otherwise the lighter managed backend runs.
- **`--dpi` (or `PageRenderDpi`) controls resolution.** A higher DPI produces a larger, more
  detailed page image and a larger file. The default is 150. No page image can be wider or taller
  than 8,192 pixels, so a page that would be (a poster-sized page, or an 11-inch page at 1200 DPI)
  is rendered at the largest DPI that fits instead of failing. The summary's inventory counts such
  pages as `pages rendered at reduced resolution`, naming them and the DPI used; this is not a note,
  because the page was still rendered.
- **Notes stay factual.** If a page cannot be rasterized, extraction still produces the layout and records a short note
  naming the page and the reason, such as
  `Page 4 could not be rasterized: the renderer could not read the page's data (InvalidDataException).` Pages that fail
  for the same reason share one note, which names at most 20 pages and then says how many more; at most five reasons get
  notes of their own, and the pages of any further reasons share one closing note. The reason is a fixed phrase DocDown
  chooses by the kind of failure, followed by the failure's type name when the renderer itself failed, such as
  `the renderer could not read the page's data (InvalidDataException)`. The renderer's message, feature token, or code
  is never included, so no text or name from the document is repeated in a note. A page whose color spaces refer to
  themselves, or nest more than eight levels deep, is not rendered at all, as a safeguard against crafted files; its
  note reads `Page 1 could not be rasterized: the page has a color space that refers to itself.` (or `… has color
  spaces nested more than 8 levels deep.`), and the other pages are still rendered. A page whose color-space
  resources are too many to check within a fixed bound is refused the same way (`… has more color-space resources
  than DocDown checks safely.`); real pages are far below it.
- **A page image shows the visible page.** A rendered page covers the page's crop box (the area a
  PDF viewer shows), limited to its media box, so printer's marks or bleed outside it are not drawn. A page whose
  media box is missing or empty is rendered at US Letter size, and a page whose crop box is empty or lies outside its
  media box at its media box, as PDF viewers show them.
- **Fully managed, like the rest of the library.** `DemaConsulting.DocDown.Pdf.Rendering` depends on the
  `DemaConsulting.PdfKit.Core` and `DemaConsulting.CanvasNet.Pdf`/`DemaConsulting.CanvasNet` packages,
  which carry no native assets,
  so a reference works the same way on every supported platform and there is no RID-specific
  single-file publish concern.

## Notes you may see while reading PDFs

The PDF backends tell you plainly what they could not complete. Each condition is one note for the
whole document, naming at most twenty pages and counting the rest (`pages 1, 2, …, 20, and 5 more
pages`), so a long document cannot flood the record. The annotation notes also name at most twenty pages, but
end the list with `and others` instead of a count:

- **Table cells were flattened.** A merged cell, or a table or list nested in a cell or a list item,
  cannot be represented in Markdown; one note counts the cells flattened, in the same words the Word
  backend uses.
- **Glyphs have no Unicode mapping.** A glyph whose font gives no text for it is written as the
  replacement character; one note counts these glyphs and names their pages, saying their text may be
  missing or wrong.
- **The PDF reader reported problems.** When the PDF reader had to skip or work around something —
  an operation it could not apply, a font it could not read fully, a stream it could not decode — one
  note per kind of problem states its count, the reader's code, and where it occurred, such as `The
  PDF reader reported 500 drawing operations it could not apply (content.unknown-operator) on page 1.`
  Problems another note already describes are not repeated, and the reader's own messages are never
  quoted, because they can echo text of the document.

Other facts about how the pages were read are counts on the Contains line rather than notes:

- **`pages without a text layer`** — pages that appear to be scanned images with no text. DocDown
  performs no OCR, so such a page has no text in `content.md`; its images are still extracted (and its
  page image rendered, with the rendering package).
- **`pages with OCR-layer text`** — scanned pages whose OCR text, drawn invisibly over the page image or
  under it, was kept (see above), such as `1 page with OCR-layer text (page 1; 79 OCR-layer characters kept as the
  page text, only as accurate as that OCR)`; the text is only as accurate as the OCR.
- **`hidden characters omitted`** and **`page decoration blocks omitted`** — what was left out on
  purpose (see above).
- **`private-use characters`** — characters with no standard meaning, which symbol fonts often use
  for bullets and icons; the text written for them may be wrong.
- **An image could not be decoded.** The remaining images are still extracted, and a note records
  the image-decoding failure: the encoding (a standard PDF filter such as `DCTDecode` by name, any other as
  `an unrecognized filter`), the reason in DocDown's own words (such as `unsupported image feature`), and each image by
  its page and number (`page 1 image 1`). A filter, color space, or other name the document chose is never repeated.
  An image whose color spaces refer to themselves, or nest more than eight levels deep, is never decoded, as a
  safeguard against crafted files; it is listed in the same note with the reason `a color space that refers to
  itself` or `color spaces nested more than 8 levels deep`, or `more color-space resources than DocDown checks
  safely` when its color spaces are too many to check within a fixed bound.
- **An image is too large to decode.** An embedded image of any width or height is decoded as long as
  its pixel count fits the decode budget. Without a dimension limit the budget is the image-decoding
  library's default of 67,108,864 pixels, a guard against a document that declares an
  enormous image; a larger image is not written, and a note names it with the reason `more than the decoding budget
  of 67108864 pixels`.
  Setting `MaxImageDimensionPx` (`--max-image-dim`) to N makes the budget N by N pixels, so it can
  raise the budget as well as lower it, up to the library's hard limit of 536,870,897 pixels for one
  image. A JPEG passed through unchanged is not affected, because it is not decoded.
- **You chose an image-size limit.** Images skipped because of `MaxImageBytes` or
  `MaxImageDimensionPx` are called out plainly, so a user-chosen limit is not confused with a read
  failure.
- **The PDF requires a password, needs an unsupported feature, or is damaged beyond repair.** The
  result is `Unreadable`, and the failure explanation says why the document could not be opened: it
  is encrypted and requires a password, or uses a security handler the PDF reader does not support;
  it uses another feature the PDF reader does not support (such as a compression filter it cannot
  decode), which the explanation names; or it is so damaged that no page could be recovered. DocDown
  never supplies a password, so an encrypted PDF with an empty user password, which a viewer opens
  without asking for one, is extracted like any other.
- **The PDF is damaged but repairable.** A truncated or partly corrupted file is repaired while it is
  read. The pages that could be recovered are extracted as usual, and a note says the document was
  repaired, how many pages were recovered, and what kinds of damage were found (by the reader's code),
  so a partial extraction is never
  mistaken for the whole document. A repaired document that declares no pages is reported with zero
  counts, like a valid empty PDF, and its note says it was repaired and declares no pages.
- **A page's text was cut short.** Text extraction reads at most a bounded number of letters per page
  (250,000) so a pathological page cannot exhaust the host. On a denser page the text read before the
  limit is still written, and one note counts and names the pages cut short.
- **The document information could not be read.** When the PDF's own title, author, and other
  properties cannot be parsed, they are reported as absent, a note says why, and the content is still
  extracted.
- **An annotation could not be read.** Readable comments are kept, and a note names the affected
  pages. It says reviewer comments may be missing only when the damaged annotation could have carried
  one; a damaged link, for example, is reported as not affecting any comment.

## Image provenance

Every image `manifest.json` lists records how it was produced:

- `passthrough` — the bytes are exactly what the document stored. A JPEG embedded in a PDF is
  usually already a complete JPEG file that shows exactly what the page draws, so it is copied out
  unchanged.
- `rewrappedToPng` — the document stored its image data in exactly the form a PNG file holds (a
  PDF image compressed with Flate and a PNG predictor, the way PDF writers usually store a PNG), so
  that data was copied unchanged into a new PNG file: nothing was decoded or re-encoded, and the
  image is lossless, but the PNG headers around the data are new. An image whose mask or color
  adjustment a PNG file cannot carry, or whose stored data is damaged, is decoded instead. This value
  was added in manifest schema 3.3.
- `decodedToPng` — the document stored compressed samples, or an image format many viewers cannot
  open such as JPEG 2000, so the image was decoded and re-encoded as PNG. A PDF JPEG that the page
  changes when drawing it (for example by inverting its colors, or by making parts of it transparent
  with a mask) is decoded too, because copying the stored file would show a picture the page does not,
  and so is a CMYK or YCCK JPEG, whose colors a typical viewer does not show as the page does. Any
  transparency becomes the PNG's alpha channel.

A PDF JPEG the image decoder can neither copy out nor decode — a JPEG coding other than baseline or
progressive (for example arithmetic-coded, 12-bit, or lossless), which typical viewers cannot open
either, or one drawn through a color space the decoder does not support — is not written, because
its stored file would not show what the page draws; a note names the reason. An image that cannot be
decoded at all (for example damaged data, or a JBIG2 halftone region) is not written either; a note names its
encoding and the reason. JBIG2 images, common in scanned black-and-white pages, are decoded to PNG.

The distinction matters if you need an extracted image to stand for the original: only a
`passthrough` image is byte-for-byte what the document contained, and a `rewrappedToPng` image
carries the document's compressed image data byte for byte inside a new PNG file.

Each image also records where it is referenced, so `images/` stays connected to the narrative in
`content.md`:

- `sourcePages` lists every 1-based page, slide, or worksheet that references the image, sorted and
  distinct.
- `sourcePage` is a convenience alias for the first entry of `sourcePages`, kept for a consumer that
  reads only the scalar.
- `referencedByTemplate` is `true` when the image is reached only through a template container — a
  PowerPoint slide layout or master, or a Visio master — rather than a specific page.

Together these give an honest three-way distinction: an image referenced by a page, referenced only
via a template, or a true orphan referenced by nothing. A template-referenced image is never given a
fabricated page.

## Extracting a Word document

The Word backend in `DemaConsulting.DocDown.Office` reads Word documents:

```csharp
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Word;

var engine = new DocDownBuilder()
    .AddWord() // .docx - text, tables, images; no page images
    .Build();

var result = await engine.ExtractAsync(
    documentPath: @"C:\documents\report.docx",
    scratchFolder: @"C:\scratch\report",
    cancellationToken: CancellationToken.None);
```

`AddWord()` registers the package's single Open XML backend. There is no second call and no second
backend: the result is the same fully managed, deterministic extraction on every platform.

## What the Word package provides, and what it does not

The Word backend extracts:

- **Text and structure** — headings, ordered and bulleted lists, inline emphasis, and links in
  document order.
- **Real tables** — a Word table becomes a genuine GitHub-Flavored-Markdown table. Where merged or
  nested cells cannot be represented honestly in markdown, the flattened result is accompanied by a
  note.
- **A Document Control section** — identifying data taken from headers and footers and collected once
  near the start of `content.md`.
- **Embedded images** — written to `images/` and linked from `content.md`, with their bytes passed
  through unchanged.
- **Document metadata** — the title and author the document declares, and the page count the
  producer recorded.
- **Embedded objects** — the preview picture of an embedded object (`w:object`, `w:pict`, or a
  picture inside `mc:AlternateContent`, typically an EMF or WMF) is extracted like any other image.
  The embedded payload itself (for example an OLE-embedded workbook) is not extracted.
- **Tracked changes** — shown as redline markup by default and always counted; see
  [Tracked changes](#tracked-changes-redline) below.

### Tracked changes (redline)

When a Word document contains tracked changes, the backend shows them as markup so that nothing is
silently flattened. This mode is chosen automatically; nothing needs to be requested.

| Markup | Meaning |
| --- | --- |
| `{++text++}` | Inserted text |
| `{--text--}` | Deleted text |
| `~~text~~` | Text with manual strikethrough formatting |
| `<del>text</del>` | Text with manual double-strikethrough formatting |
| `<u>text</u>` | Text with manual underline formatting |

A tracked move appears as a deletion at the source and an insertion at the destination. A deleted
paragraph mark merges the two paragraphs, as it would when the change is accepted. Text that is
itself inside a tracked insertion or deletion is not additionally marked for strike or underline,
because the revision markers already say what happened. Strike and underline markup is written only
for documents that contain tracked changes; a document without them produces exactly the same
`content.md` as before. A change that only alters formatting is counted and listed in
`review-comments.md`, but is not marked in `content.md`.

Every Word extraction reports the tracked-change count in `summary.txt` and `manifest.json`: the
number of changes, whether they are shown as markup or accepted, the number of distinct authors, and
the date range. A document with none reports `0 tracked changes`. Each change is also listed with its
author, date, and location in `review-comments.md`, which is then titled
`Review comments and tracked changes`; in `manifest.json` these entries carry `"kind": "revision"`.

The count includes revisions in headers, footers, and footnotes, and the detail text breaks it down,
for example `count includes headers, footers, and footnotes: body 6, headers and footers 1, footnotes 1`.
Each entry in `review-comments.md` has a location of the form
`Body: Alpha > Beta, paragraph 2 — "context"`: a part label (`Body`; the `Header` or `Footer` label that
`content.md` shows for that section, such as `Header` or `Footer (2)`; or `Footnote [^1]`, matching the
marker in `content.md`), the heading path as
rendered in `content.md` (or `before the first heading`), and the paragraph, table row and column, or
`(heading)` position with a short context snippet. Table row numbers match the table as rendered in
`content.md`: deleted rows count in the default markup view and are omitted from the numbering with
`--accept-changes`. No page numbers are used, because markdown has
none. The location follows the rendered view: a fully deleted heading is `(heading)` in markup mode.

Known limitations of locations: the paragraph number can be off by one for a paragraph merged into a
following heading, and it ignores images; and a footnote reference repeated in the body maps to the
marker of its first occurrence.

A Word table of contents is **deliberately omitted** from `content.md`: it repeats headings already
rendered, so emitting it would add noise. It is never silent. `summary.txt` and `manifest.json` report
`Contains 1 table of contents skipped (N entries not rendered in content.md; M tracked changes inside,
listed in review-comments.md)`, and tracked changes inside it are still counted and listed in
`review-comments.md` with a location such as `table of contents (omitted from content.md), entry 3`.
The `detail` field of content features that carries this is an additive manifest change, introduced in schema 3.2.

To get the accepted view instead (inserted text kept, deleted text dropped), pass
`--accept-changes` on the command line or set `ExtractionOptions.AcceptTrackedChanges` to `true`.
The changes are still counted and reported, and the summary says they are shown accepted.

### What is not provided

It does **not** render pages to images. If pages are requested for a Word document, extraction still
produces the layout and records a note that page rendering was not completed.

It also does **not** read a chart embedded in a Word document. The surrounding document text, tables,
and images are still extracted, and a note says how many charts the document embeds and that their
titles and plotted values are not in the extracted content.

## Extracting an Excel workbook

The Excel backend in `DemaConsulting.DocDown.Office` reads Excel workbooks:

```csharp
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Excel;

var engine = new DocDownBuilder()
    .AddExcel()
    .Build();

var result = await engine.ExtractAsync(
    documentPath: @"C:\documents\budget.xlsx",
    scratchFolder: @"C:\scratch\budget",
    cancellationToken: CancellationToken.None);
```

`AddExcel()` registers the package's single Open XML backend, `excel-openxml`. There is no second
backend, and that is deliberate rather than incidental: a workbook is not a paginated format, so
there is no rendering-oriented sibling to register.

## What the Excel package provides, and what it does not

The Excel backend extracts:

- **Every worksheet's cell values, verbatim and at full length** — nothing is truncated and nothing
  is summarized.
- **Formulas, preserved alongside the computed value** — a formula states the relationship, while
  the cached value records one evaluation of it.
- **A grid table for a dense rectangular region, in addition to the cell listing** — when populated
  cells form a table-shaped block, that block is also rendered as a markdown table so row and column
  relationships stay readable. The cell listing remains authoritative. A long or multi-line value can
  appear as `…` in the table while remaining intact in the listing, and merged ranges are stated
  plainly rather than forced into a misleading table shape.
- **Sheet identity** — each worksheet becomes its own content part carrying the sheet name, and each
  cell is cited by address.
- **Each chart's cached data series** — charts are written as data-bearing content parts, with the
  chart title, plot type, axis titles, series names, source ranges, and cached points.
- **Text on drawing shapes** — callouts, labels, and annotations floating over a worksheet are
  extracted under the worksheet that carries them.
- **Embedded images** — every picture embedded in a worksheet is written to `images/` with its true
  file extension and linked from the worksheet that shows it.
- **Document metadata** — the workbook's self-reported properties are written to `metadata.json`
  with provenance.

Excel does **not** render pages, because a workbook is not paginated. A `--pages` request is
honored with silence.

Three practical limits are still worth stating plainly:

- **A chart saved without cached values yields only its labels and source references.** The chart
  part says what was available, and a note can record that the plotted values were not present.
- **A chart table is bounded at 500 plotted points.** The content part says when that bound applies,
  so one very large chart does not crowd out the rest of the workbook.
- **A workbook's text is bounded at 16,000,000 characters.** A workbook stores text once in a shared table that any
  number of cells can refer to, so a small file can stand for gigabytes of text. DocDown takes at most 16,000,000
  characters of cell text from one workbook (the same limit it applies to the text of a PDF), counting every
  reference to a shared string at its full length, and decodes at most 16,000,000 characters and 1,048,576 items
  (Excel's row limit for one worksheet) from the shared-string table, so a value can also be left out because the
  table stopped loading first. The cells that fit are extracted in full, in sheet order; the rest are left out and
  one note gives their count, for example "11,985 cell values were not extracted because the workbook's text exceeds
  what DocDown reads from one workbook (16,000,000 characters of cell text, 16,000,000 characters of shared-string
  text, or 1,048,576 shared strings)." No value is ever cut short. Ordinary workbooks are far below these limits.

An encrypted, malformed, or truncated workbook becomes `Unreadable`, and the failure explanation
says the workbook could not be opened.

## Extracting a PowerPoint presentation

The PowerPoint backend in `DemaConsulting.DocDown.Office` reads PowerPoint presentations:

```csharp
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.PowerPoint;

var engine = new DocDownBuilder()
    .AddPowerPoint()
    .Build();

var options = new ExtractionOptions { RenderPages = true };

var result = await engine.ExtractAsync(
    @"C:\documents\deck.pptx",
    @"C:\scratch\deck",
    options,
    CancellationToken.None);
```

`AddPowerPoint()` registers the managed Open XML backend `powerpoint-openxml`, the guaranteed
content path on every platform. It always states plainly that it provides no rendered pages.
Rendered slide images are a separate, opt-in concern — see "Rendering slides with
DemaConsulting.DocDown.PowerPoint.Rendering" below.

## What the PowerPoint package provides, and what it does not

The PowerPoint backend extracts:

- **Every slide's text, in presentation order** — each slide becomes its own section, under its
  own heading, in a single `content.md`.
- **Each slide's title** — read from the slide itself rather than inferred from surrounding text.
- **Speaker notes** — recovered from the file, not from a rendering. The number of slides carrying
  notes is always explicit, so a deck that genuinely carries none still reports `0 sets of speaker
  notes`.
- **Embedded images** — written to `images/`, deduplicated where the same picture is reused, and
  linked inline from the slides that show them. `sourcePages` records every referring slide, and an
  image reached only through a layout or master is flagged `referencedByTemplate`.

The honest limits are straightforward:

- **This package never renders a slide to an image.** If pages were requested and only this
  package is registered, the managed extraction still runs and a note records that slide rendering
  was not completed; register `DemaConsulting.DocDown.PowerPoint.Rendering` to obtain rendered pages.
- **Metadata comes from the document properties.** `metadata.json` carries the deck's document
  properties, such as its title, author, and dates, and `summary.txt` shows the author and the modified
  date. Only the manifest's `document` block is partial: it gives the slide count and the first slide's
  title, but no author.

## Rendering slides with DemaConsulting.DocDown.PowerPoint.Rendering

`DemaConsulting.DocDown.PowerPoint.Rendering` is the fully managed, Windows-independent backend that
renders PowerPoint slides to images. Register it alongside the managed PowerPoint backend and
request rendered pages:

```csharp
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.PowerPoint;
using DemaConsulting.DocDown.PowerPoint.Rendering;

var engine = new DocDownBuilder()
    .AddPowerPoint()
    .AddPowerPointRendering()
    .Build();

var options = new ExtractionOptions { RenderPages = true, PageRenderDpi = 150 };

var result = await engine.ExtractAsync(
    @"C:\documents\deck.pptx",
    @"C:\scratch\deck",
    options,
    CancellationToken.None);
```

A few things are worth knowing:

- **Selection is still automatic.** DocDown prefers a backend that can render pages when pages were
  requested and one is available; the fully managed rendering backend wins that tie over the
  guaranteed-content-only `powerpoint-openxml` backend by priority.
- **`--dpi` (or `PageRenderDpi`) controls resolution.** A higher DPI produces a larger, more
  detailed slide image and a larger file. The default is 150. No slide image can be wider or taller
  than 8,192 pixels, so a slide that would be (a 13.33-inch widescreen slide above 614 DPI) is rendered at
  the largest DPI that fits instead of failing, and the inventory counts it as one of the
  `slides rendered at reduced resolution`.
- **Notes stay factual.** If a slide cannot be rasterized, extraction still produces the layout and
  records a short note naming the slide and the reason, such as `Slides 4 and 7 could not be
  rasterized: the renderer could not read the slide's data (InvalidDataException).` Slides that
  fail for the same reason share one note, which names at most 20 slides and then says how many more; at most five
  reasons get notes of their own, and the slides of any further reasons share one closing note. The reason is a fixed
  phrase DocDown chooses by the kind of failure; the renderer's message, feature token, or code is never included, so
  no text or name from the deck is repeated in a note. A failed slide count is recorded the same way and leaves the
  managed content untouched.
- **A slide with an element the renderer cannot draw is still rendered.** The renderer leaves that one element (for
  example an unsupported shape or a damaged picture) out and draws the rest of the slide, and DocDown writes the slide
  image and records a note so the image is not taken as complete, such as `Slides 1, 4, and 5 were rasterized with 3
  elements left out: the renderer does not support an element on the slide (PptxUnsupportedFeatureException).` These
  notes are grouped and bounded the same way, with the same fixed reasons.
- **Fully managed, like the rest of the library.** `DemaConsulting.DocDown.PowerPoint.Rendering` depends on the
  `DemaConsulting.CanvasNet.Pptx`/`DemaConsulting.CanvasNet`/`DemaConsulting.CanvasNet.Charts`
  and `DemaConsulting.CanvasNet.Svg`
  packages, which carry no native assets, so a reference works the same way on every supported
  platform and there is no RID-specific single-file publish concern.

## Extracting a Visio drawing

The Visio backend in `DemaConsulting.DocDown.Office` reads Visio drawings — both `.vsdx` and the macro-enabled `.vsdm`:

```csharp
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Visio;

var engine = new DocDownBuilder()
    .AddVisio()
    .Build();

var result = await engine.ExtractAsync(
    documentPath: @"C:\documents\schematic.vsdm",
    scratchFolder: @"C:\scratch\schematic",
    cancellationToken: CancellationToken.None);
```

As with PowerPoint, `AddVisio()` registers the managed Open Packaging backend `visio-openxml`,
which needs no Visio installation and always states plainly that it provides no rendered pages.
Rendered page images are a separate, opt-in concern — see "Rendering pages with
DemaConsulting.DocDown.Visio.Rendering" below.

## What the Visio package provides, and what it does not

The Visio backend extracts:

- **Page names and shape text**, in document order, for `.vsdx` and `.vsdm` alike.
- **Symbol-font glyphs recovered where the drawing proves what they are.** The backend corrects
  shape text only when the document's own font information proves the intended symbol.
- **Zero-information output suppressed, with counts stated plainly.** A bare callout number or a
  connector between two unnamed shapes is not promoted into a misleading narrative item.
- **Directed connector topology** — each page's connections are rendered as readable source-to-target
  relationships.
- **Honest endpoint labels** — labels come from the shape's own text when possible, otherwise from a
  clearly marked type-derived label or the shape id.
- **Embedded images** — pictures stored in `ForeignData` shapes are written to `images/` with their
  true file extension and linked from the page that shows them. `sourcePages` records each referring
  page, and images reached only through a master are flagged `referencedByTemplate`.

The honest limits are straightforward:

- **This package never renders a page to an image.** If pages were requested and only this
  package is registered, the managed extraction still runs and a note records that page rendering
  was not completed; register `DemaConsulting.DocDown.Visio.Rendering` to obtain rendered pages.
- **Metadata comes from the document properties.** `metadata.json` carries the drawing's document
  properties, such as its title, author, and dates, and `summary.txt` shows the author and the modified
  date. Only the manifest's `document` block is partial: it gives the page count, but no title or author.

## Rendering pages with DemaConsulting.DocDown.Visio.Rendering

`DemaConsulting.DocDown.Visio.Rendering` is the fully managed, Windows-independent backend that
renders Visio pages to images. Register it alongside the managed Visio backend and request
rendered pages:

```csharp
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Visio;
using DemaConsulting.DocDown.Visio.Rendering;

var engine = new DocDownBuilder()
    .AddVisio()
    .AddVisioRendering()
    .Build();

var options = new ExtractionOptions { RenderPages = true, PageRenderDpi = 150 };

var result = await engine.ExtractAsync(
    @"C:\documents\schematic.vsdm",
    @"C:\scratch\schematic",
    options,
    CancellationToken.None);
```

A few things are worth knowing:

- **Selection is still automatic.** DocDown prefers a backend that can render pages when pages were
  requested and one is available; the fully managed rendering backend wins that tie over the
  guaranteed-content-only `visio-openxml` backend by priority.
- **`--dpi` (or `PageRenderDpi`) controls resolution.** A higher DPI produces a larger, more
  detailed page image and a larger file. The default is 150. No page image can be wider or taller
  than 8,192 pixels, so a page that would be (a poster-sized page, or an 11-inch page at 1200 DPI)
  is rendered at the largest DPI that fits instead of failing. The summary's inventory counts such
  pages as `pages rendered at reduced resolution`, naming them and the DPI used; this is not a note,
  because the page was still rendered.
- **A failed page is not fatal to the whole extraction.** Other pages still render, and a note
  identifies the page that could not be rasterized and the reason, leaving the managed
  content untouched. Pages that fail for the same reason share one note; at most five reasons get notes of their
  own, and the pages of any further reasons share one closing note. As for PDF pages, the reason is a fixed phrase
  DocDown chooses by the kind of failure and never repeats a value, a name, or an identifier from the drawing.
- **Fully managed, like the rest of the library.** `DemaConsulting.DocDown.Visio.Rendering` depends
  on the `DemaConsulting.CanvasNet.Vsdx`/`DemaConsulting.CanvasNet` packages, which carry no native
  assets, so a reference works the same way on every supported platform and there is no
  RID-specific single-file publish concern.

## Backends and how one is chosen

A host that handles every format registers the full menu. Each line says what it buys, so a host
that reads only some formats deletes the lines it does not need:

```csharp
using System;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Excel;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Rendering;
using DemaConsulting.DocDown.PowerPoint;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DemaConsulting.DocDown.Visio;
using DemaConsulting.DocDown.Visio.Rendering;
using DemaConsulting.DocDown.Word;

var engine = new DocDownBuilder()
    .AddPdf()                 // .pdf  - text, embedded images, metadata
    .AddPdfRendering()        // .pdf  - page images (fully managed)
    .AddWord()                // .docx, .docm, .dotx, .dotm - text, tables, images; no page images
    .AddExcel()               // .xlsx, .xlsm, .xltx, .xltm - cells, formulas, charts; never rendered
    .AddPowerPoint()          // .pptx, .pptm, .potx, .potm, .ppsx, .ppsm - slide text and notes
    .AddPowerPointRendering() // .pptx, .pptm, .potx, .potm, .ppsx, .ppsm - slide images (fully managed)
    .AddVisio()               // .vsdx, .vsdm, .vstx, .vstm - shape text and connections
    .AddVisioRendering()      // .vsdx, .vsdm, .vstx, .vstm - page images (fully managed)
    .Build();

Console.WriteLine(engine.Extractors.Count); // 8
```

Register only the formats you need — each call is one visible edge to one package. PDF, PowerPoint,
and Visio page images are each produced by a fully managed rasterizer with no platform restriction;
register the matching `.Rendering` package to obtain them. Without it the managed backend still
extracts the text, and `summary.txt` records that pages were not rendered.

Across all the format packages, `docdown --list-backends` reports eight registered backends:

| Backend id | Formats | Role |
| ---------- | ------- | ---- |
| `pdf` | `pdf` | Managed PDF backend |
| `pdf-rendering` | `pdf` | PDF backend with page rendering |
| `word-openxml` | `docx`, `docm`, `dotx`, `dotm` | Managed Word backend |
| `excel-openxml` | `xlsx`, `xlsm`, `xltx`, `xltm` | Managed Excel backend |
| `powerpoint-openxml` | `pptx`, `pptm`, `potx`, `potm`, `ppsx`, `ppsm` | Managed PowerPoint backend |
| `visio-openxml` | `vsdx`, `vsdm`, `vstx`, `vstm` | Managed Visio backend |
| `powerpoint-rendering` | `pptx`, `pptm`, `potx`, `potm`, `ppsx`, `ppsm` | PowerPoint slide renderer (fully managed) |
| `visio-rendering` | `vsdx`, `vsdm`, `vstx`, `vstm` | Visio page renderer (fully managed) |

`--list-backends` prints the backends in this order, each in this shape under a `Registered backends:` line:

```text
Registered backends:
  <id> - <name>
    formats: ...
    status: available
```

If a backend is not usable in the current environment, the last line becomes
`status: unavailable (reason)`. There is no extra feature-summary line.

The engine chooses exactly one backend per document. Selection is a pure function of the detected
format, the backends registered in the host, their availability in the current environment, and the
page-rendering request:

1. Detect the document format.
2. Keep the registered backends that apply to that format.
3. Keep the ones available in the current environment.
4. If pages were requested and a renderer is available, prefer a backend that can render pages.
5. Break any remaining tie by priority and then extractor id.

The practical consequences are:

- **`powerpoint-rendering` and `visio-rendering` are both fully managed and have no environment
  dependency.** Each wins whenever pages are requested and it is registered, unconditionally, over
  the guaranteed-content-only `powerpoint-openxml` or `visio-openxml` backend.
- **A `.docx`, `.xlsx`, `.pptx`, `.vsdx`, or `.vsdm` is handled by a fully managed backend on every
  platform.** Page rendering is likewise a fully managed, every-platform add-on for all three
  renderable formats: PDFs, PowerPoint decks, and Visio drawings.
- **A `.doc`, `.xls`, `.ppt`, or `.vsd` is recognized as a legacy binary Office format and
  refused.** The failure explanation says so plainly.
- **When no backend matches, the failure explanation names the detected format.** For a well-known
  format it also names the format package that provides the backend, or states that legacy binary Office
  formats are unsupported.

# The Command-Line Tool

`docdown` drives the same engine from a shell or a pipeline. It registers its backends explicitly, so
it can be published as a single-file, trimmed executable.

## Extracting a document

```bash
docdown --input report.pdf --scratch ./out
```

When output is produced, the tool prints the absolute path to the produced `summary.txt` and exits
`0`:

```text
DocDown Tool version 0.0.0
Copyright (c) DEMA Consulting

Extraction produced the output layout.
2 note(s) recorded; see summary.txt for detail.
C:\work\out\summary.txt
```

The notes line appears only when notes were recorded. On an unreadable document or a bad argument,
the tool prints the failure explanation and exits `1`.

## Exit codes

- `0` — the extraction produced the output layout, even if notes were recorded.
- `1` — the extraction was unreadable, an argument was invalid, a self-test failed, or an output file
  could not be written.
- `2` — the `help` command was given a wrong argument or an unknown topic (see *Built-in help*).

An invalid argument is found before `--silent` and `--log` take effect, so its `Error:` message is always
printed on standard error, even with `--silent`, and is never written to the log. The same holds for a
`--log` file that cannot be opened. An option of the tool is never taken as the value of another option:
`docdown --log --silent` reports `Error: --log requires a filename argument`. Errors found later, such as
an unreadable document or a results file that cannot be written, follow `--silent` and `--log`: they are
hidden from the console by `--silent`, written to the log file by `--log`, and still give exit code `1`.

The folders of the `--log` and `--results` files are created when they do not exist, for example with
`--log artifacts/logs/docdown.log`.

## Options

The tool provides the standard DEMA command-line vocabulary plus DocDown's extraction options. Run
`docdown --help` for the authoritative list.

| Option | Meaning |
| --- | --- |
| `--input <file>` | Document to extract (required for extraction) |
| `--scratch <dir>` | Scratch folder to write the extraction into (required) |
| `--pages` / `--no-pages` | Request or disable rendered page images |
| `--page-range <a-b>` | Restrict extraction to a page range; `a` must not exceed `b` |
| `--dpi <#>` | Page render DPI (range 36-1200) |
| `--no-images` | Do not extract embedded images |
| `--max-image-dim <#>` | Skip images exceeding this pixel dimension; also sets a PDF's decode budget to its square |
| `--max-image-bytes <#>` | Skip images exceeding this byte size |
| `--accept-changes` | Word only: show the accepted view, not redline markup |
| `--overwrite <clean\|overwrite>` | Scratch folder policy (`clean` is the default) |
| `--list-backends` | List registered backends with formats and availability |
| `--validate` | Run self-validation |
| `--results <file>`, `--result <file>` | Write validation results to a `.trx` or `.xml` file |
| `-v`, `--version` | Display version information |
| `-?`, `-h`, `--help` | Display help |
| `--silent` | Suppress console output |
| `--log <file>` | Write output to a log file |
| `--depth <#>` | First heading level of the `--validate` report (1-6, default 1) |

## Built-in help

`docdown --help` prints the short list of options above. `docdown help` prints the help topics, which
explain each task with examples that you can run:

```bash
docdown help                          # list the topics
docdown help getting-started          # print one topic
docdown help pdf --example extract    # print one example of a topic
docdown help --search "tracked changes"
docdown help --json                   # any help answer as JSON, for scripts and AI agents
```

The topics cover getting started (including installation for CI), the command-line options, the output
layout, each document format (PDF, Word, Excel, PowerPoint, and Visio), page images, self-validation, and
troubleshooting. `help` must be the first argument; a file named `help` is still extracted with
`--input help`. `--silent` and `--log` do not apply to the help command, and no banner is printed. The help
command exits with `0`, or `2` for a wrong help argument or an unknown topic, as listed under *Exit codes*.

## Self-validation

`docdown --validate` runs the tool's own commands and the self-test cases every registered backend
contributes. It prints an environment header and per-test results and, when `--results` is given,
writes the outcome as TRX (`.trx`) or JUnit (`.xml`):

```bash
docdown --validate --results docdown-validate-windows.trx
```

If you use results files in a traceability pipeline, include the platform in the base file name so a
platform-filtered requirement can match it plainly, for example
`docdown-validate-windows.trx`, `docdown-validate-ubuntu.trx`, or
`docdown-validate-macos.trx`.

### What the cases cover

Each registered backend contributes its own cases. A case that cannot run in the current environment
is reported as `[SKIP]` with the reason, never as a failure, so `--validate` exits 0 on a machine
that legitimately cannot run it:

- `DocDownTool_Version` and `DocDownTool_Help` — the tool's own commands respond.
- `core.layout-invariance` and `core.manifest-schema` — every extraction writes the invariant output
  layout and a valid manifest.
- `pdf.parseRoundTrip`, `word.openxml.parseRoundTrip`, `visio.openxml.parseRoundTrip`,
  `powerpoint.openxml.parseRoundTrip`, and `excel.openxml.parseRoundTrip` — each managed backend
  reads an embedded document authored in the application whose format it reads.
- `pdf-rendering.renderRoundTrip` — the CanvasNet.Pdf rasterizer renders a page of an embedded PDF
  exported from Microsoft Word.
- `powerpoint-rendering.renderRoundTrip` — the CanvasNet.Pptx rasterizer renders a slide of an
  embedded PowerPoint presentation.
- `visio-rendering.renderRoundTrip` — the CanvasNet.Vsdx rasterizer renders a page of an embedded
  Visio drawing.
- `pdf.pageRendering`, `word.pageRendering`, `visio.pageRendering`, `powerpoint.pageRendering`, and
  `excel.pageRendering` — always skipped: these backends state that they do not render pages.

Every case reads a document embedded in the package and authored in the application whose format it
exercises, rather than one DocDown wrote for itself to read: a backend that synthesized its own
document could only prove a library agreed with itself, never that it can read what the application
emits.

# Acknowledgments

DocDown is built with the following open-source projects:

- [.NET](https://dotnet.microsoft.com/) - Cross-platform framework for building applications
- [DocumentFormat.OpenXml](https://github.com/dotnet/Open-XML-SDK) - Office Open XML parsing
- [PdfKit](https://github.com/demaconsulting/PdfKit) - Managed PDF parsing and layout analysis
- [CanvasNet](https://github.com/demaconsulting/CanvasNet) - Managed page rendering
- [DemaConsulting.TestResults](https://github.com/demaconsulting/TestResults) - TRX and JUnit XML test results library
