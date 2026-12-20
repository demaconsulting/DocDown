---
title: Excel workbooks
summary: What is extracted from an .xlsx workbook, sheet by sheet.
aliases:
  - xlsx
  - workbook
  - spreadsheet
tags:
  - reference
order: 6
see-also:
  - output-layout
examples:
  - name: extract
    kind: command
    language: shell
    description: Extract every worksheet of a workbook.
    content: '{{tool}} --input budget.xlsx --scratch budget'
    expect: 'Extraction produced the output layout.'
---
An .xlsx workbook, or an .xlsm, .xltx, or .xltm variant, is read by the
managed `excel-openxml` backend (Open XML SDK). content.md links to one
part per worksheet, and one per chart, in parts/:

```shell
{{tool}} --input budget.xlsx --scratch budget
```

When you report a value, cite the worksheet and the cell address.

## Extracted

- Cells: Each worksheet part lists every populated cell with its address and its value, written in full. A cell with a
  formula shows the formula and its cached value; the tool does not calculate.
- Grid table: A dense rectangular region is also shown as a Markdown table for easy reading. A long value appears there
  as `…`; the cell listing below it is the full record.
- Charts: With their title and cached series values, up to 500 points per chart.
- Text in shapes.
- Embedded images: In images/.
- Comments: Both classic notes and threaded comments, in review-comments.md, located as `Sheet1!B7`.
- Metadata: Author, dates, and similar document properties.

## Limitations

A workbook has no pages: --pages renders nothing and --page-range does not
apply. Values are what the file last saved, so a workbook that was never
recalculated can hold stale results. A worksheet that nests its XML more
than 256 levels deep is skipped, and a note says so. An item that links to
a part missing from the file, such as a data connection, is skipped with a
note. At most 16,000,000 characters of cell text are read from one
workbook, and at most 16,000,000 characters and 1,048,576 items from its
shared-string table; cells beyond either are left out whole, and a note
gives their count. A workbook whose worksheet is larger than
256 MiB of XML is not read; another part that large, such as a comments
part or a chart, is skipped with a note.
