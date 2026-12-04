---
title: PDF documents
summary: What is extracted from a PDF file, and what is not.
tags:
  - reference
order: 4
see-also:
  - page-images
  - output-layout
examples:
  - name: extract
    kind: command
    language: shell
    description: Extract the text and images of a PDF.
    content: '{{tool}} --input report.pdf --scratch report'
    expect: 'Extraction produced the output layout.'
  - name: first-page
    kind: command
    language: shell
    description: Extract and render page 1 only.
    content: '{{tool}} --input report.pdf --scratch report-p1 --pages --page-range 1-1'
    expect: 'Extraction produced the output layout.'
---
A .pdf file is read by the managed `pdf` backend (PdfPig). It extracts the
text, the embedded images, the annotations, and the metadata, and renders
pages on request:

```shell
{{tool}} --input report.pdf --scratch report
```

## Extracted

- Text: Every page in reading order, as Markdown paragraphs and headings in content.md.
- Embedded images: In images/, linked from the text. A JPEG or JPEG 2000 image is copied unchanged (.jpg, .jp2); other
  images are decoded to PNG. An image that cannot be decoded is listed as a note.
- Annotations: Reviewer comments, in review-comments.md, located by page, such as `Page 12`.
- Metadata: Title, author, dates, and the page count.
- Page images: With --pages, from the `pdf-rendering` backend (more in [[page-images]]).

## Page range

--page-range A-B limits the text, images, annotations, and page images to
those pages (example: [[#first-page]]). A range wider than the document
keeps the pages that exist.

## Limitations

There is no OCR. A scanned page has no text layer, so its text is missing
from content.md; render the page and view the PNG instead. An encrypted or
damaged file cannot be read: the tool prints why and exits 1.
