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
A .pdf file is read by the managed `pdf` backend (PdfKit). It extracts the
text, the embedded images, the annotations, and the metadata, and renders
pages on request:

```shell
{{tool}} --input report.pdf --scratch report
```

## Extracted

- Text: Every page in reading order, as Markdown paragraphs in content.md, with ligatures expanded,
  line-end hyphens joined, and a paragraph split by a column break joined. Chinese, Japanese, and
  Korean text is read too.
- Headings: The headings a tagged PDF declares. In an untagged PDF, short lines set larger than the
  visible body text, or bold lines that introduce a paragraph, ranked by size; body text is never a
  heading, whatever hidden text the page carries.
- Tables: As Markdown tables, tagged or drawn as a grid; the caption goes on the line before.
- Lists: As Markdown lists, numbered or bulleted, keeping labels such as "a)" without a second number.
- Embedded images: In images/, linked from the text. A JPEG image is copied unchanged (.jpg) when the
  file shows exactly what the page draws; an image stored the way a PNG file stores it is copied
  losslessly into a PNG; JPEG 2000, CMYK JPEG, other images, and a JPEG the page changes (for example
  inverts or makes partly transparent) are decoded to PNG, keeping any transparency. An image that
  cannot be decoded is listed as a note. A figure's alternate description or caption becomes the image's
  link text.
- Annotations: Reviewer comments, in review-comments.md, located by page, such as `Page 12`.
- Metadata: Title, author, dates, and the page count.
- Page images: With --pages, from the `pdf-rendering` backend (more in [[page-images]]).

## Left out on purpose, and counted

The "Contains" line of summary.txt counts what was left out on purpose; the text itself is never shown.

- Hidden text: White on white (also inside an outlined box or table border, crossed by a line, and
  in Lab or spot colors), too faint against its background (light but readable gray is kept),
  clipped, in a layer that is off, drawn invisibly, drawn with glyphs that paint nothing, made the
  color of the page by a blend mode, drawn under a soft mask or a blend mode DocDown cannot work
  out (an unknown one, or any but Normal over a picture, gradient, or curved shape), or smaller
  than 3 points (in height across the line, even when sheared flat, or in width when squeezed),
  counted as hidden characters omitted, by reason. Readable text under such a blend mode is left
  out too, counted as possibly hidden by a blend mode: use --pages to see the page as drawn.
  Letters squeezed until each covers most of the one before it are counted as glyphs drawn on top
  of each other; normal kerning is kept. A glyph whose font maps it to more than four characters
  (a period that reads as a sentence) is counted as glyph text longer than the glyph. The
  OCR text of a page that is one scanned image with almost no visible text, drawn invisibly or
  under the image, is kept and counted as pages with OCR-layer text if the image looks like a real
  scan.
- Page decorations: Running headers, footers, page numbers, and margin text, counted as page
  decoration blocks omitted.
- Annotation appearances and form-field values: Not extracted yet, and not counted.

The same line counts pages without a text layer and private-use characters. Notes say when table
cells were flattened (merged or nested), when glyphs have no Unicode mapping, and when the PDF reader
reported problems (one note per code, with the pages).

## Page range

--page-range A-B limits the text, images, annotations, and page images to
those pages (example: [[#first-page]]). A range wider than the document
keeps the pages that exist.

## Limitations

Hidden-text detection is a best-effort defense: treat content.md from an
untrusted PDF as untrusted input. Text a reader cannot see may still be
written when it sits on a picture, gradient, pattern, curved or rotated
shape, see-through paint, or a thick line over most of a letter rather than
a solid fill, is faint but above the contrast limit, uses a standard,
Type 1, or non-embedded font whose glyphs draw nothing or a font whose
glyphs differ from their mapped text, is covered by a shape other than an
opaque rectangle or picture, only after a page's first 4,096 drawing
operations or 64 page-sized pictures, or by a white image mask, sits
outside a curved clipping shape but inside its outline box, is inside a
group drawn with a blend mode other than Normal, has letters that overlap
up to half of the letter before them, or uses a font that gives its glyphs
no width. A figure's alternate description and the declared title are
written as declared. A crafted fake scan keeps its hidden text. These
limits are tracked with the PDF library.

There is no OCR. A scanned page without an OCR text layer has no text in
content.md, and summary.txt counts it as a page without a text layer; render
the page and view the PNG instead.

A file that needs a password, uses a security handler or another PDF
feature the reader does not support, or is so damaged that no page can be
recovered cannot be read: the tool prints why and exits 1. An encrypted
file that opens without a password is extracted as usual. A damaged file
that can be repaired is extracted from the pages recovered, with a note
saying so.

An embedded image of any shape is decoded within a pixel budget: about 67
million pixels by default, or N x N with --max-image-dim N; a larger one is
not written and is listed as a note. A JPEG copied unchanged is not affected.
