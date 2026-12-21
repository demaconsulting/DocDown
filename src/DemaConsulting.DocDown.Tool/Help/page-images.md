---
title: Page images
summary: Render pages, slides, and drawings to PNG files that you can view.
aliases:
  - pages
  - rendering
  - render
  - dpi
  - page-range
tags:
  - reference
order: 9
see-also:
  - pdf
  - powerpoint
  - visio
examples:
  - name: render
    kind: command
    language: shell
    description: Render every page of a PDF.
    content: '{{tool}} --input report.pdf --scratch report-pages --pages'
    expect: 'Extraction produced the output layout.'
  - name: high-dpi
    kind: command
    language: shell
    description: Render slides at 200 DPI for small text.
    content: '{{tool}} --input deck.pptx --scratch deck-hires --pages --dpi 200'
    expect: 'Extraction produced the output layout.'
  - name: dpi-out-of-range
    kind: command
    language: shell
    description: A resolution outside 36 to 1200 is an error. Exits 1.
    content: '{{tool}} --input report.pdf --scratch r --pages --dpi 20'
    exit: 1
    expect: 'Error: --dpi requires an integer between 36 and 1200'
---
Text extraction misses what is drawn: diagrams, charts, scanned pages, the
layout of a slide, and complex tables. Page images show it. They are off
by default; add --pages to write one PNG file per page of a PDF, slide of
a presentation, or page of a drawing to pages/ as page0001.png,
page0002.png, and so on, numbered by the page of the document:

```shell
{{tool}} --input report.pdf --scratch report-pages --pages
{{tool}} --input deck.pptx --scratch deck-hires --pages --dpi 200
```

## Formats

- PDF pages: Rendered by the `pdf-rendering` backend.
- PowerPoint slides: Rendered by the `powerpoint-rendering` backend.
- Visio pages: Rendered by the `visio-rendering` backend.
- Word documents: No fixed pages; --pages records a note instead.
- Excel workbooks: No pages; --pages writes nothing for them.

`{{tool}} --list-backends` shows the rendering backends.

## Resolution

--dpi N sets the resolution, from 36 to 1200; the default is 150. Raise it
for small print (example: [[#high-dpi]]); larger images cost more to read.
A value outside that range is an error (example: [[#dpi-out-of-range]]).

No image can be wider or taller than 8,192 pixels. A page that would be
(a poster, or a letter page at 1200 DPI) is rendered at the largest DPI
that fits, and summary.txt counts it under pages rendered at reduced
resolution, with the pages and the DPI used.

## Page range

--page-range A-B, with 1 <= A <= B, renders only those pages. For a PDF it
also limits the text; for PowerPoint and Visio the text still covers every
page. Pages beyond the end are ignored.

A page that cannot be rendered is listed as a note in summary.txt, with
the reason after a colon, and the other pages are still written. Pages
that fail for one reason share one note, for example:

```text
Slides 4 and 7 could not be rasterized: the renderer could not read
the slide's data (InvalidDataException).
```

The reason is a fixed phrase DocDown chooses by the kind of failure,
followed by the failure's type name; it never repeats the renderer's
message or any value, name, or identifier from the document. At most
five reasons get a note of their own; the pages of any further reasons
share one last note.

A slide with an element the renderer cannot draw (an unsupported shape,
a damaged picture) is still written without that element, and a note
says so, for example:

```text
Slides 1, 4, and 5 were rasterized with 3 elements left out: the
renderer does not support an element on the slide
(PptxUnsupportedFeatureException).
```
