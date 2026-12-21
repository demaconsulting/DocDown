# ![DocDown: PDF and Office documents as Markdown][hero]

[![GitHub forks](https://img.shields.io/github/forks/demaconsulting/DocDown?style=plastic)](https://github.com/demaconsulting/DocDown/network/members)
[![GitHub stars](https://img.shields.io/github/stars/demaconsulting/DocDown?style=plastic)](https://github.com/demaconsulting/DocDown/stargazers)
[![GitHub contributors](https://img.shields.io/github/contributors/demaconsulting/DocDown?style=plastic)](https://github.com/demaconsulting/DocDown/graphs/contributors)
[![License](https://img.shields.io/github/license/demaconsulting/DocDown?style=plastic)](https://github.com/demaconsulting/DocDown/blob/main/LICENSE)
[![Build](https://img.shields.io/github/actions/workflow/status/demaconsulting/DocDown/build_on_push.yaml)](https://github.com/demaconsulting/DocDown/actions/workflows/build_on_push.yaml)
[![Quality Gate](https://sonarcloud.io/api/project_badges/measure?project=demaconsulting_DocDown&metric=alert_status)](https://sonarcloud.io/dashboard?id=demaconsulting_DocDown)
[![Security](https://sonarcloud.io/api/project_badges/measure?project=demaconsulting_DocDown&metric=security_rating)](https://sonarcloud.io/dashboard?id=demaconsulting_DocDown)
[![NuGet](https://img.shields.io/nuget/v/DemaConsulting.DocDown.Core?style=plastic)](https://www.nuget.org/packages/DemaConsulting.DocDown.Core)

<!-- IMPORTANT: All links in this file must be absolute URLs.
     This file is distributed in packages and relative links will not resolve. -->

DocDown is a family of .NET libraries and a command-line tool that extract useful information from
documents (PDF, Word, Excel, PowerPoint, Visio) into a scratch folder, in a predictable layout
designed to be fed to multimodal AI agents. It reports what was read, what was counted, and any
plain-language notes about steps that could not be completed; it does not judge whether document
content is acceptable.

![DocDown architecture: your documents, the Core engine with format backends and optional page-rendering add-ons, and the scratch folder it writes][architecture]

## Features

DocDown provides:

- 📄 **Many Formats**: Reads PDF, Word, Excel, PowerPoint, and Visio documents
- 📦 **Invariant Layout**: Every document gives `summary.txt`, `manifest.json`, `content.md`, and more
- 🤖 **Agent-Ready Summary**: `summary.txt` tells a model what was extracted and where
- 🖼️ **Page Images**: Renders PDF pages, slides, and Visio pages on request, through add-on packages
- 💬 **Review Comments**: Writes `review-comments.md` only when the document has reviewer comments
- 📝 **Tracked Changes**: Keeps Word redlines as markup; `--accept-changes` shows the accepted view
- 🔍 **Honest Reporting**: Reports what it could not extract, with a reason, instead of omitting it
- 🔒 **Macro-Safe**: Reads macro-enabled Office files without running their macros
- 🧩 **Pluggable Backends**: Explicit, reflection-free registration; write your own on Core
- 💡 **Built-in Help**: `docdown help` topics with runnable examples, for people and AI agents
- 📖 **API Reference Included**: Each library package ships a Markdown API reference in its `api/` folder
- ✅ **Self-Validation**: `docdown --validate` runs qualification tests; `--results` saves TRX or JUnit
- 📋 **SBOMs**: Every package embeds CycloneDX and SPDX software bills of materials
- 🖥️ **Cross-Platform**: Fully managed; runs on Windows, Linux, and macOS
- 🛡️ **Continuous Compliance**: CI generates evidence using [Continuous Compliance][link-continuous-compliance]

## Installation

Requires .NET 10 or later.

```bash
dotnet tool install --global DemaConsulting.DocDown.Tool
```

To extract documents from your own application, add the format packages you read instead. Each brings
`DemaConsulting.DocDown.Core` with it; page images come from the optional `.Pdf.Rendering`,
`.PowerPoint.Rendering`, and `.Visio.Rendering` add-on packages:

```bash
dotnet add package DemaConsulting.DocDown.Pdf      # PDF
dotnet add package DemaConsulting.DocDown.Office   # Word, Excel, PowerPoint, and Visio
```

## Getting Started

```bash
# Extract a document into a scratch folder; the last line printed is the path to summary.txt
docdown --input report.pdf --scratch ./out

# Also render page images
docdown --input slides.pptx --scratch ./slides --pages

# List the help topics, then print one, with examples
docdown help
docdown help pdf
```

The tool exits `0` when the output layout was written, even if notes were recorded; `1` when the document
was unreadable, the scratch folder was refused, an argument was bad, a self-test failed, or a log or results
file could not be written; and `2` when `help` was given a wrong argument or an unknown topic.

## Library Quick Start

```csharp
using System;
using System.Threading;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Word;

var engine = new DocDownBuilder()
    .AddWord()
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

Console.WriteLine(result.SummaryPath);
return 0;
```

## API Reference

Each library NuGet package includes a Markdown API reference, generated by [ApiMark][link-apimark] from the XML
documentation comments; the `DemaConsulting.DocDown.Tool` package has no public API, so it has none. It is in
the `api/` folder at the root of the package: start at `api/api.md` (the index), open a namespace page for an
overview and a usage example, then follow the links to the type and member pages you need. After a restore,
the files are in the NuGet global-packages folder, for example
`~/.nuget/packages/<package-id>/<version>/api/api.md` (the package id in lowercase; run
`dotnet nuget locals global-packages --list` to find the folder), so an IDE or a coding agent can read them
without network access.

## Learn More

The [User Guide][link-guide] covers everything else:

- [Quick start for library and command-line users][link-guide-quick-start]
- [The output contract and scratch-folder layout][link-guide-output]
- [Installation and supported formats][link-guide-installation]
- [Extracting each format, and how a backend is chosen][link-guide-usage]
- [The command-line tool: options, exit codes, help, and self-validation][link-guide-tool]
- [Continuous compliance][link-guide-compliance]
- [Acknowledgments][link-guide-acknowledgments]

## Documentation

Generated documentation, attached to each release on the [DocDown releases page][link-releases], includes:

- **Build Notes**: Release information and changes, and the dependency report: the tool package's SBOM, with its
  components grouped by license
- **User Guide**: Comprehensive usage documentation
- **Code Quality Report**: CodeQL and SonarCloud analysis results
- **Requirements**: Functional and non-functional requirements
- **Verification**: Requirement-to-test mapping and verification evidence design

## Contributing

Contributions are welcome. See [CONTRIBUTING.md][link-contributing] for development setup, coding
standards, and the pull request process, and review our [Code of Conduct][link-code-of-conduct]. For bug
reports, feature requests, and questions, use [GitHub Issues][link-issues]. The extraction entry points are also
fuzz tested; see the [fuzz testing guide][link-fuzzing] for how to run the fuzzer and how to keep a finding as a
regression test.

## Security

For security concerns and vulnerability reporting, see our [Security Policy][link-security-policy].

## License

Copyright (c) DEMA Consulting. Licensed under the MIT License. See
[LICENSE](https://github.com/demaconsulting/DocDown/blob/main/LICENSE) for details.

By contributing to this project, you agree that your contributions will be licensed under the MIT License.

<!-- Image References -->
[hero]: https://raw.githubusercontent.com/demaconsulting/DocDown/main/docs/images/hero.png
[architecture]: https://raw.githubusercontent.com/demaconsulting/DocDown/main/docs/images/architecture.png

<!-- Link References -->
[link-continuous-compliance]: https://github.com/demaconsulting/ContinuousCompliance
[link-apimark]: https://github.com/demaconsulting/ApiMark
[link-releases]: https://github.com/demaconsulting/DocDown/releases
[link-contributing]: https://github.com/demaconsulting/DocDown/blob/main/CONTRIBUTING.md
[link-code-of-conduct]: https://github.com/demaconsulting/DocDown/blob/main/CODE_OF_CONDUCT.md
[link-issues]: https://github.com/demaconsulting/DocDown/issues
[link-fuzzing]: https://github.com/demaconsulting/DocDown/blob/main/fuzz/README.md
[link-security-policy]: https://github.com/demaconsulting/DocDown/blob/main/SECURITY.md
[link-guide]: https://github.com/demaconsulting/DocDown/blob/main/docs/user_guide/introduction.md
[link-guide-quick-start]: https://github.com/demaconsulting/DocDown/blob/main/docs/user_guide/introduction.md#quick-start
[link-guide-output]: https://github.com/demaconsulting/DocDown/blob/main/docs/user_guide/introduction.md#the-output-contract
[link-guide-installation]: https://github.com/demaconsulting/DocDown/blob/main/docs/user_guide/introduction.md#installation
[link-guide-usage]: https://github.com/demaconsulting/DocDown/blob/main/docs/user_guide/introduction.md#usage
[link-guide-tool]: https://github.com/demaconsulting/DocDown/blob/main/docs/user_guide/introduction.md#the-command-line-tool
[link-guide-compliance]: https://github.com/demaconsulting/DocDown/blob/main/docs/user_guide/introduction.md#continuous-compliance
[link-guide-acknowledgments]: https://github.com/demaconsulting/DocDown/blob/main/docs/user_guide/introduction.md#acknowledgments
