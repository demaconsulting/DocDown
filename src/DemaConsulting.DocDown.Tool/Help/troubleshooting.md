---
title: Troubleshooting
summary: What to do when an extraction fails or leaves something out.
aliases:
  - errors
  - problems
  - unreadable
tags:
  - troubleshooting
order: 11
see-also:
  - command-line
  - output-layout
examples:
  - name: missing-file
    kind: command
    language: shell
    description: A document that does not exist. Exits 1.
    content: '{{tool}} --input missing.pdf --scratch missing'
    exit: 1
    expect: 'could not be read'
  - name: text-file
    kind: command
    language: shell
    description: A plain text file has no extractor. Exits 1.
    content: '{{tool}} --input notes.txt --scratch notes'
    exit: 1
    expect: "No registered extractor supports 'text'"
  - name: legacy-format
    kind: command
    language: shell
    description: A legacy .doc file is refused. Exits 1.
    content: '{{tool}} --input legacy.doc --scratch legacy'
    exit: 1
    expect: 'legacy binary Office formats'
  - name: busy-folder
    kind: command
    language: shell
    description: A folder with other files is refused. Exits 1.
    content: '{{tool}} --input report.pdf --scratch .'
    exit: 1
    expect: 'is not a recognizable DocDown folder'
  - name: no-input
    kind: command
    language: shell
    description: Without options the tool needs --input. Exits 1.
    content: '{{tool}}'
    exit: 1
    expect: '--input is required for extraction'
---
Find the exit code or the message you see, then apply the fix below it.

## Exit code 1

The run failed, and the reason replaces the path of summary.txt in the
output. For a failed extraction it is printed on standard error; with
--silent it goes only to the --log file. The usual causes:

- The document could not be read: It does not exist, it needs a password, or it is damaged. Check the path, and
  remove the password or repair the file (example: [[#missing-file]]).
- No extractor for the format: Plain text, Markdown, and CSV files need no tool; read them directly (example:
  [[#text-file]]).
- An Office document nested too deeply: Its main part nests its XML more than 256 levels deep, which DocDown refuses so
  the process cannot crash. Save it again from its application, or print it to PDF.
- An Office document with a DTD: Some part of it, read or not, contains a DTD (a document type declaration),
  which DocDown refuses for safety; no option turns this off. Save it again from its application, or print it to
  PDF.
- An Office document too large to read safely: A worksheet, its main part, or its XML as a whole decompresses to
  more than DocDown reads safely (256 MiB per part, 1 GiB in total). Split the document, or save the data as CSV.
- A legacy format: .doc, .xls, .ppt, and .vsd must be saved as .docx, .xlsx, .pptx, or .vsdx first, or printed to PDF
  (example: [[#legacy-format]]).
- The scratch folder was refused: It holds files that an earlier extraction did not write. Use a new folder (example:
  [[#busy-folder]]).
- An argument is wrong: The message starts with `Error:` and is printed even with --silent (example: [[#no-input]]; more
  in [[command-line]]).
- An output file cannot be written: The --log or --results folder cannot be created, for example because a file has its
  name. The message starts with `Error:`.

A refused scratch folder names `ScratchFolderMode.Overwrite`, which is
--overwrite overwrite on the command line; use that only for a folder you
mean to empty.

## Exit code 0 with notes

Output was written, but a line such as `1 note(s) recorded` means that
something could not be extracted. Read the Could not read section of
summary.txt: each note says what DocDown tried and could not complete, and
why, such as a chart that is not read, an image over a size limit, a page
that could not be rendered (with the renderer's reason), an Office part nested too deeply to read
safely, an Office item that links to a missing part, or a problem the PDF
reader reported.

## Text is missing

There is no OCR. Text in a scanned page, a picture, or a drawing is only
visible in a page image; render it with --pages and view the PNG (more in
[[page-images]]). A scanned PDF page's own OCR text is kept when the page is
one image with almost no visible text, whether that text is drawn invisibly
over the image or under it, and the image looks like a genuine scan (more in
[[pdf]]).

Some text is left out on purpose, with no note: in a PDF, hidden text and
page decorations such as running headers, footers, and page numbers. The
"Contains" line of summary.txt counts them (for example `42 hidden
characters omitted`), but never shows the text.

## Too much output

For a large PDF, extract only the pages you need with --page-range A-B.
