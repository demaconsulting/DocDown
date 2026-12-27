# Project Overview

These values are the canonical source for project-wide placeholders used
throughout the repository.

- **project-name**: DocDown
- **organization**: DEMA Consulting
- **project-tagline**: Document extraction for LLM consumption
- **description**: DocDown is a family of .NET libraries and a command-line tool
  that extract useful information from documents of many types (PDF, Word, Excel,
  PowerPoint, Visio, HTML) into a scratch folder, in a predictable layout designed
  to be fed to multimodal AI agents. Every extraction, regardless of source format,
  produces the same five artifacts: `summary.txt` (a human- and LLM-readable
  write-up of what was extracted and where, including the absolute path to the
  scratch folder), `manifest.json` (its machine-readable twin), `metadata.json`
  (what the document asserts about itself — creator, dates, and the like — with
  per-field provenance), `content.md` (the textual content as markdown, linking to
  extracted images), and the `images/` and `pages/` resource folders. A sixth
  artifact, `review-comments.md`, is written conditionally — only when the source
  document actually carries reviewer comments or annotations. The output
  layout is invariant; the extracted content is best-effort and environment-dependent,
  and whatever could not be extracted is reported explicitly with a reason rather
  than silently omitted.
- **languages**: C#
- **technologies**: .NET (libraries: net10.0, net11.0; tool: net10.0, net11.0),
  DocumentFormat.OpenXml, PdfKit, CanvasNet
- **packages**: libraries `DemaConsulting.DocDown.Core`, `.Pdf`, `.Pdf.Rendering`, `.Office`,
  `.PowerPoint.Rendering`, `.Visio.Rendering`; tool `DemaConsulting.DocDown.Tool` → `docdown`
- **dotnet**: `net10.0;net11.0` for every package (tool `RollForward` `LatestMajor`); users need .NET 10 or later
- **tests**: `xunit.v3` on `Microsoft.Testing.Platform` (`global.json`), one `{Project}.Tests` per library plus
  `DemaConsulting.DocDown.TestSupport`; `{Subsystem}/{Unit}Tests.cs`, `{Subsystem}/{Subsystem}Tests.cs`,
  `{System}Tests.cs`, Tool `ProgramTests.cs`
- **naming**: `{System}-{Item}-{Feature}` (e.g., `DocDownCore-Output-...`), OTS `DocDown-OTS-{Tool}-{Feature}`;
  `{Class}_{Method}_{Scenario}_{Result}`
- **self-hosted-tool**: `dotnet run --project src/DemaConsulting.DocDown.Tool -c Release -f net10.0 --`; DocDown is
  not pinned in `.config/dotnet-tools.json`, and wherever shared files say `dotnet docdown` or that it is pinned, run
  this command instead (see the `docdown` skill)

# Project Structure

```text
├── docs/
│   ├── build_notes/
│   ├── code_quality/
│   ├── code_review_plan/
│   ├── code_review_report/
│   ├── design/
│   ├── requirements_doc/
│   ├── requirements_report/
│   ├── reqstream/
│   ├── sysml2/
│   ├── theme/
│   ├── user_guide/
│   └── verification/
├── src/
│   ├── DemaConsulting.DocDown.Core/
│   ├── DemaConsulting.DocDown.Pdf/
│   ├── DemaConsulting.DocDown.Pdf.Rendering/
│   ├── DemaConsulting.DocDown.Office/
│   ├── DemaConsulting.DocDown.PowerPoint.Rendering/
│   ├── DemaConsulting.DocDown.Visio.Rendering/
│   └── DemaConsulting.DocDown.Tool/
└── test/
    ├── DemaConsulting.DocDown.Core.Tests/
    ├── DemaConsulting.DocDown.Pdf.Tests/
    ├── DemaConsulting.DocDown.Pdf.Rendering.Tests/
    ├── DemaConsulting.DocDown.Office.Tests/
    ├── DemaConsulting.DocDown.PowerPoint.Rendering.Tests/
    ├── DemaConsulting.DocDown.Visio.Rendering.Tests/
    ├── DemaConsulting.DocDown.Tool.Tests/
    └── DemaConsulting.DocDown.TestSupport/
```

Additional libraries (`DemaConsulting.DocDown.Html`) are
planned; each is added under `src/` with a matching `test/` project as it is implemented.
Word, Excel, PowerPoint, and Visio support all live in `DemaConsulting.DocDown.Office`.

# Language and Spelling (ALL Agents)

Always use **US English** spelling in all output (code, comments, documentation,
commit messages, and reports).

# Reference Template

This repository follows a reference template for structure and file conventions.

- **template-url**: `https://github.com/demaconsulting/Agents/raw/refs/heads/template`
- **Repository map**: `{template-url}/repository-map.md`
- **Template files**: `{template-url}/{file-path}` for files described in the map; `AGENTS.md`, `.github/`, and
  `scripts/` come from the Agents release zip instead

# Codebase Navigation (ALL Agents)

When working with source code, design, or requirements artifacts, query the SysML2
architecture model under `docs/sysml2/` first (see the `sysml2tools-query` skill) to
understand software structure, purpose, and relationships. Fall back to
`docs/design/introduction.md` for the human-facing narrative, folder layout, and
companion artifact locations, and use it as the primary map when the model doesn't
yet cover something.

# Key Configuration Files

- **`.config/dotnet-tools.json`** - Local tool manifest for Continuous Compliance tools. DocDown itself is not
  pinned: run the tool built from this repository's source
  (`dotnet run --project src/DemaConsulting.DocDown.Tool -c Release -f net10.0 -- help`; see the `docdown` skill)
- **`.editorconfig`** - Code formatting rules
- **`.clang-format`** - C/C++ formatting (if applicable)
- **`.textlint.yaml`** - Spell-check configuration and technical term dictionary (TextLint)
- **`.lintmark.yaml`** - Markdown formatting rules (LintMark)
- **`.yamllint.yaml`** - YAML lint rules (`dotnet yamllint`; see `dotnet yamllint help`)
- **`.reviewmark.yaml`** - File review definitions and tracking
- **`nuget.config`** - NuGet package sources (if .NET)
- **`requirements.yaml`** - Root requirements file with includes
- **`docs/sysml2/`** - SysML2 architecture model; authoritative source for software structure
- **`fix.ps1`** - Applies the auto-fixers (dotnet format, LintMark, YAML); a fixer run always exits 0.
  Requires a scope; see `pwsh ./fix.ps1 -Help`.
- **`build.ps1`** - Builds the solution and runs the tests. Requires a scope (`-All` is the full build);
  see `pwsh ./build.ps1 -Help`.
- **`lint.ps1`** - Runs the lint checks (`-All` is the CI merge gate). Requires a scope; see
  `pwsh ./lint.ps1 -Help`.
- **`AGENT-NOTES.md`** - Facts agents discovered in this repository; the orchestrator agent alone manages its entries
  (template-sync may only create the file or restore missing section headings).
- **`scripts/ProjectScripts.psm1`** - PowerShell module with the scoping logic the three scripts share.
  Delivered by the Agents release zip and shared verbatim across repositories: never edit it here
  (see *Project Scripts*).

# Standards Application (ALL Agents Must Follow)

Before any work, read and apply the relevant standards from `.github/standards/` per this matrix:

- **Any code**: `coding-principles.md`
- **C# code**: `coding-principles.md`, `csharp-language.md`
- **Any tests**: `testing-principles.md`
- **C# tests**: `testing-principles.md`, `csharp-testing.md`
- **Requirements**: `requirements-principles.md`, `software-items.md`, `reqstream-usage.md`
- **Design docs**: `software-items.md`, `design-documentation.md`, `technical-documentation.md`
- **Verification docs**: `software-items.md`, `verification-documentation.md`, `technical-documentation.md`
- **Review configuration**: `software-items.md`, `reviewmark-usage.md`
- **Software structure**: `sysml2-modeling.md`
- **Any documentation**: `technical-documentation.md`
- **Diagrams in documentation**: `diagram-documentation.md` (and the `canvasnet` skill for tooling)
- **Reading PDF or Office documents**: the `docdown` skill
- **Producing or restyling PDF documents** (`printmark.yaml`, themes, cover, TOC, PM diagnostics): the `printmark` skill
  (and `technical-documentation.md` for the document structure)
- **Project scripts** (changing `build.ps1`, `lint.ps1`, `fix.ps1`, or `scripts/`): `project-scripts.md`

Load only the standards your task needs.

# Agent Delegation Guidelines

Handle simple tasks directly; delegate to specialized agents only for:

- **Pre-PR lint cleanup** (fix all lint issues before pull request) → Call the lint-fix agent
- **Scoped fixes with no new user-visible behavior** (PR review comments, doc
  corrections, known bug fixes with defined root cause) → Call the developer agent
- **Light quality checking** (basic validation) → Call the quality agent
- **Any change introducing new user-visible behavior** (features, enhancements,
  new commands or options) → Call the implementation agent
- **Formal bug resolution** (complex debugging, unknown root cause) → Call the implementation agent
- **Formal reviews** (compliance verification, detailed analysis) → Call the formal-review agent
- **Structural audit**: (repository layout vs. template) → Call the template-sync agent
- **Implementation planning only** (review a plan before committing to implementation) → Call the planning agent

# Agent Reporting (Specialized Agents Must Follow)

Specialized agents MUST generate a completion report:

1. Save to `.agent-logs/{agent-name}-{subject}-{unique-id}.md`
   where `{subject}` is a kebab-case task summary (max 5 words) and
   `{unique-id}` is a short unique suffix (e.g., 8-char hex or timestamp)
2. Start with `**Result**: (SUCCEEDED|FAILED|INCOMPLETE)` as the first metadata field
3. Include the agent-specific report sections defined in each agent's prompt
4. Return the summary to the caller, naming any surprise that cost effort (tool quirk, false positive, or a gap in
   the agents or standards) so the orchestrator can record it

Result semantics for orchestrator decision-making:

- **SUCCEEDED**: Work completed and all quality gates applicable to that agent's scope met
- **FAILED**: Work could not be completed or quality gates not met
- **INCOMPLETE**: Work cannot proceed without information only the user can
  provide (implementation, planning, and template-sync agents)

# Formatting (After Making Changes)

After making changes, run the auto-fix pass. It **always exits 0**; do not respond to its output.

```pwsh
pwsh ./fix.ps1 -Changed   # during development: only the fixers for the changed file types
pwsh ./fix.ps1 -All       # everything; run before the pull request
```

Full lint compliance is a **pre-PR step**: invoke the lint-fix agent once before the pull request.

## CI Quality Tools

CI runs `lint.ps1 -All` which checks: lintmark, textlint, yamllint, dotnet format,
reqstream, versionmark, reviewmark, and sysml2tools.

# Efficient Validation (ALL Agents)

Full `build.ps1 -All` and `lint.ps1 -All` runs can take many minutes: run them once, not after every edit.

- **While iterating**, use `-Changed` (or `build.ps1 -Project`, `lint.ps1`/`fix.ps1 -Check`) so only
  the affected work runs; add `-DryRun` to see the selection without running anything
- **Before handing back**, run the full gates your agent requires once (`build.ps1 -All`,
  `lint.ps1 -All`); re-run them only if you change files after they pass
- **Documentation-only changes** need no build
- Scripts and DEMA tools are self-describing: run a script with no arguments (e.g. `pwsh ./build.ps1`) for its
  options, and `dotnet <tool> --help` / `dotnet <tool> help <topic>` before reading tool source; never guess
  (`pwsh ./<script> -Help` prints the same usage)
- Never report a targeted check as the full gate - state which full gates ran in your report

# Scoped Validation (ALL Agents Must Follow)

The solution has seven source projects and eight test projects, so scope matters here. `-DryRun` also tells you
which test projects a change affects.

- **Documentation-only changes** (`docs/`, `README.md`, agent files) need no build or test run
  (`build.ps1 -Changed` reports nothing to build); run `pwsh ./fix.ps1 -Changed` and `pwsh ./lint.ps1 -Changed`,
  then `pwsh ./lint.ps1 -All` before the pull request.
- **Changes that affect everything** (solution file, project files, `global.json`, `.editorconfig`, package
  or build configuration, `build.ps1`, `scripts/ProjectScripts.psm1`) make `build.ps1 -Changed` fall back to
  the full build.
- **Keep `$RuntimeReads` in `build.ps1` in step.** Repository files that tests read at run time through the
  repository root (the library sources the API-example coverage test scans) select their test projects through
  that map; update it when a test starts reading another repository file.

# Scope Discipline (ALL Agents Must Follow)

- Never read, lint, or modify files in a `generated/` folder (build outputs)
- Modify only files the task requires; list them before changing anything and justify any file outside that list
- No speculative refactoring or drive-by fixes: report pre-existing issues in files you are not modifying

# Right-Sized Work (ALL Agents)

Work in steps, one pull request each unless the user combines them. A step is one coherent capability that can be tried,
reviewed and accepted alone (never a layer, file, or chore), built and verified in one agent pass: typically a few
hundred to a few thousand changed lines including tests and docs; at most one subsystem of new design. Merge steps
whose process (planning, gates, review) outlasts their work or that are not usable alone; split only steps too big for
one pass or mixing independent capabilities. A YAML linter is 2-4 steps (parser + rule engine + first rules + CLI;
remaining rules; fix/format mode; config compatibility and docs), not 20; a multi-user GUI operating system is dozens.

# Protected Configuration Files

Modify these only when the task requires it, preserving the design intent documented in their header comments:

- `.reviewmark.yaml`, `.textlint.yaml`, `.editorconfig`
- `.lintmark.yaml`, `.yamllint.yaml`
- `requirements.yaml`

# Project Scripts

`build.ps1`, `lint.ps1`, and `fix.ps1` belong to the project: extend them as it grows. Add project-specific
steps, update tool versions, and add optional parameters that focus a run (for example one library in a
multi-library repository, or headless tests without GUI automation). Two rules keep them trustworthy:

- No arguments must still print the usage and exit 1, and `-All` must still do the script's full job (CI and the
  agents rely on that); slow or environment-dependent test tiers may be opt-in switches of `build.ps1`.
- Never remove or weaken a check to make lint or tests pass.

The shared scoping logic lives in `scripts/ProjectScripts.psm1`, delivered by the Agents release zip (extracted into the
repository root; source of truth: `src/scripts/ProjectScripts.psm1` in the Agents repository) and byte-identical to
that copy: never edit it in a repository. Repository-specific behavior belongs in the scripts' `[PROJECT-SPECIFIC]`
blocks (here the `$RuntimeReads` map in `build.ps1`). See `project-scripts.md`.

# Continuous Compliance Overview

This repository follows the [Continuous Compliance](https://github.com/demaconsulting/ContinuousCompliance)
approach. Tools: **ReqStream** (requirements traceability), **ReviewMark** (file review enforcement),
**BuildMark** (tool versions), **VersionMark** (version tracking).
