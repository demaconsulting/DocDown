---
title: PowerPoint presentations
summary: What is extracted from a .pptx presentation, and how to render slides.
aliases:
  - pptx
  - slides
  - presentation
  - speaker-notes
tags:
  - reference
order: 7
see-also:
  - page-images
  - output-layout
examples:
  - name: extract
    kind: command
    language: shell
    description: Extract the text and images of every slide.
    content: '{{tool}} --input deck.pptx --scratch deck'
    expect: 'Extraction produced the output layout.'
  - name: slide-two
    kind: command
    language: shell
    description: Render slide 2 only; the text covers every slide.
    content: '{{tool}} --input deck.pptx --scratch deck-p2 --pages --page-range 2-2'
    expect: 'Extraction produced the output layout.'
---
A .pptx file, or a .pptm, .potx, .potm, .ppsx, or .ppsm variant, is read
by the managed `powerpoint-openxml` backend (Open XML SDK). It extracts the
slides with their speaker notes, and renders slide images on request:

```shell
{{tool}} --input deck.pptx --scratch deck
{{tool}} --input deck.pptx --scratch deck-pages --pages
```

## Extracted

- Slides: In order in content.md, one section per slide with its title and the text of every shape, grouped shape,
  SmartArt diagram, and table (one line per table row).
- Speaker notes: With their slide; summary.txt counts the sets of notes.
- Embedded images: In images/, linked from the slide that shows them. An image that several slides share is written
  once.
- Comments: Classic comments, in review-comments.md, located by slide.
- Metadata: Title, author, dates, and similar document properties.
- Slide images: With --pages, from the `powerpoint-rendering` backend, as pages/page0001.png for slide 1 (more in
  [[page-images]]).

## Slide range

--page-range A-B limits only the rendered slides (example: [[#slide-two]]);
content.md still holds every slide.

## Limitations

Modern comments, which newer versions of PowerPoint store in the
cloud-synced format, are not read; a note says how many there are. The
data of a chart is not extracted; view the chart in a slide image. Legacy
.ppt files must be converted to .pptx first. A slide that nests its XML
more than 256 levels deep is skipped, and a note says so. Its slide image
is still attempted, but a slide whose group shapes nest more deeply than
the renderer supports gets no image: a note says it could not be
rasterized and why. A part larger than 256 MiB of XML, other than the
presentation part, is skipped with a note. An item that links to a part
missing from the file is skipped with a note.
