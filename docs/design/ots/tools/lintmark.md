## LintMark

This document describes the integration and usage design for the `LintMark` OTS software item.

### Purpose

LintMark (`DemaConsulting.LintMark`) lints and auto-fixes the Markdown files of the repository, so the
documentation compiled into the release documents keeps a consistent structure and formatting.

### Features Used

- Markdown linting against the rules in `.lintmark.yaml`
- In-place rewrite of fixable problems to the canonical form (`--fix`)
- Built-in self-validation suite (`--validate`)

### Integration Pattern

LintMark is consumed as a dotnet tool restored from the tool manifest. `lint.ps1` runs it and fails the lint
gate on any finding; `fix.ps1` runs it in fix mode on the changed Markdown files, or on the whole repository.
Tool qualification evidence is produced in the quality-checks job by
`dotnet lintmark --validate --results artifacts/lintmark-self-validation.trx`.
