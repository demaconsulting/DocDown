---
title: Command-line options
summary: Every option, the order in which a run handles them, and the exit codes.
aliases:
  - options
  - flags
  - usage
  - exit-codes
tags:
  - reference
order: 2
see-also:
  - output-layout
  - page-images
  - troubleshooting
examples:
  - name: usage
    kind: command
    language: shell
    description: Print the short usage text. It ends with a pointer to this help.
    content: '{{tool}} --help'
    expect: "Run '{{tool}} help' for topics and examples."
  - name: silent-log
    kind: command
    language: shell
    description: Extract without console output; keep it in a log.
    content: '{{tool}} --silent --log docdown.log --input report.pdf --scratch report'
  - name: unknown-option
    kind: command
    language: shell
    description: An unknown option is an error, even with --silent. Exits 1.
    content: '{{tool}} --silent --pages-range 1-2'
    exit: 1
    expect: "Error: Unsupported argument '--pages-range'"
  - name: missing-scratch
    kind: command
    language: shell
    description: An extraction needs --scratch as well. Exits 1.
    content: '{{tool}} --input report.pdf'
    exit: 1
    expect: 'Error: --scratch is required for extraction'
  - name: option-as-value
    kind: command
    language: shell
    description: An option is not taken as the value of another option. Exits 1.
    content: '{{tool}} --log --silent'
    exit: 1
    expect: 'Error: --log requires a filename argument'
  - name: backends
    kind: command
    language: shell
    description: List the backends and whether each is available.
    content: '{{tool}} --list-backends'
    expect: 'visio-rendering - Visio pages (CanvasNet.Vsdx)'
---
Every operation is an option, and the usual run extracts one document into
a scratch folder. The only command is `{{tool}} help`. Common runs:

```shell
{{tool}} --input report.pdf --scratch report
{{tool}} --input deck.pptx --scratch deck --pages
{{tool}} --list-backends
```

Options start with `--` (or one character after `-`) and may be given in
any order. An option given twice keeps its last value.

## Options

- --input FILE: The document to extract.
- --scratch DIR: The folder to write the extraction into (more in [[output-layout]]).
- --pages: Also render page images as PNG files (more in [[page-images]]).
- --no-pages: Do not render page images (the default).
- --page-range A-B: Only pages A to B, with 1 <= A <= B.
- --dpi N: Page image resolution, 36 to 1200; default 150.
- --no-images: Do not write the embedded images.
- --max-image-dim N: Skip images wider or taller than N pixels. For a PDF it also sets
  the decode budget to N x N pixels; without it, a PDF image of more than about 67 million
  pixels is not decoded and is listed as a note. A JPEG copied unchanged is not affected
  by the pixel budget.
- --max-image-bytes N: Skip images larger than N bytes.
- --accept-changes: Show Word tracked changes as accepted text.
- --overwrite MODE: Scratch folder policy, clean (default) or overwrite.
- --list-backends: List the backends and their availability.
- -v, --version: Print only the version.
- -?, -h, --help: Print the short usage text.
- --silent: Hide console output. Errors still set exit code 1.
- --log FILE: Also write the output to a file. A missing folder is created.
- --validate: Run the self-tests (more in [[self-validation]]).
- --results FILE: Write self-test results as .trx or .xml. A missing folder is created.
- --depth N: First heading level of the self-test report, 1 to 6.

--result is another name for --results. A skipped image is listed as a note
in summary.txt.

## Order

--version, when all arguments are valid, prints only the version and skips
everything else. Otherwise the tool prints a banner and then handles the
first of --help, --list-backends, --validate, or an extraction, which needs
both --input and --scratch. An extraction with --silent and --log writes
everything to the log file only (example: [[#silent-log]]).

## Errors

These print `Error: ...` and exit 1:

- An unknown option (example: [[#unknown-option]]).
- An option without its value, or with another option in its place (example: [[#option-as-value]]).
- A number out of range, or a bad --page-range or --overwrite value.
- A missing --input or --scratch (example: [[#missing-scratch]]).
- A --log file that cannot be opened.

These errors are found outside --silent and --log, so they are always
printed and never logged. Errors found later, such as a document that
cannot be read or a results file that cannot be written, follow --silent
and --log: --silent hides them, --log records them, and they exit 1 either
way.

## Exit codes

- 0: The output layout was written, even when summary.txt lists notes on what could not be read.
- 1: The document could not be read, the scratch folder was refused, an argument was wrong, a self-test failed, or the
  results file could not be written.
- 2: A wrong `help` argument or an unknown help topic.

## Help

`help` is a command, not an option, and must be the first argument.
--silent and --log do not apply to it. A file named help is still
extracted with `--input help`.
