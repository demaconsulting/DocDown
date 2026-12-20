---
title: Word documents
summary: What is extracted from a .docx file, including tracked changes and comments.
aliases:
  - docx
  - tracked-changes
  - redline
tags:
  - reference
order: 5
see-also:
  - output-layout
  - troubleshooting
examples:
  - name: extract
    kind: command
    language: shell
    description: Extract a Word document with its tracked changes.
    content: '{{tool}} --input memo.docx --scratch memo'
    expect: 'Extraction produced the output layout.'
  - name: accepted
    kind: command
    language: shell
    description: Show the text with every tracked change accepted.
    content: '{{tool}} --input memo.docx --scratch memo-accepted --accept-changes'
    expect: 'Extraction produced the output layout.'
  - name: no-pages
    kind: command
    language: shell
    description: Word pages are not rendered; the run records a note.
    content: '{{tool}} --input memo.docx --scratch memo-pages --pages'
    expect: '1 note(s) recorded'
---
A .docx file, or a .docm, .dotx, or .dotm variant, is read by the managed
`word-openxml` backend (Open XML SDK). It writes the text and tables to
content.md, with tracked changes marked inline, and the comments to
review-comments.md:

```shell
{{tool}} --input memo.docx --scratch memo
{{tool}} --input memo.docx --scratch memo-accepted --accept-changes
```

## Extracted

- Text: With headings, lists, emphasis, and links, in content.md.
- Tables: As Markdown tables. Merged or nested cells are flattened, and a note says how many.
- Headers and footers: In a `## Document Control` section after the title.
- Footnotes: As `[^n]` references and a `## Footnotes` section.
- Embedded images: In images/, linked from the text.
- Comments: In review-comments.md, one entry each with its author and location.
- Tracked changes: Inline as `{++inserted++}` and `{--deleted--}`, counted in summary.txt and listed in
  review-comments.md. A change of formatting only is listed but not marked in the text.
- Metadata: Title, author, dates, and similar document properties.

## Tracked changes

Add --accept-changes to read the text as if every change was accepted
(example: [[#accepted]]).

## Left out on purpose

A table of contents repeats the headings, so it is omitted from content.md
and counted in summary.txt instead.

## Limitations

There are no page images for Word documents: --pages records a note
instead (example: [[#no-pages]]). Convert the document to PDF to render
its pages. Embedded charts are not read; a note says how many there are.
--page-range does not apply to Word documents, which have no fixed pages.
A document whose body nests its XML more than 256 levels deep is not
read; any other part nested that deep (a header, footer, footnotes,
endnotes, comments, styles, or numbering part, or any other part) is
skipped, and a note says so. The same holds for a part larger than 256 MiB
of XML. An item that links to a part missing from the file is skipped
with a note.
