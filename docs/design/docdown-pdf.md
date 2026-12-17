# DemaConsulting.DocDown.Pdf System Design

![DemaConsulting.DocDown.Pdf Structure](DocDownPdfView.svg)

`DemaConsulting.DocDown.Pdf` is the managed PDF extraction backend for DocDown. It reads document metadata, page
text, embedded images, and reviewer annotations from a PDF and writes the extracted facts through
`IExtractionSink`. Its reporting model is intentionally narrow: DocDown reports what it extracted
and where. Ordinary document absences become content-inventory counts, and attempted steps that
could not complete become short factual notes.

## Architecture

The system is flat: it has no subsystems. Five units divide the work.

- **PdfDocumentExtractor** is the backend the engine selects and invokes. It reports parser and
  page-rendering environment facts, buffers the source, opens the document, selects pages, reports
  document metadata, delegates image and text extraction, writes the markdown content, reports the
  content inventory, reports the reviewer comments the selected pages carry, notes a document PdfKit
  had to repair, and returns `ExtractionOutcome.Produced` on normal completion. Parser faults
  propagate to Core, which converts them to `ExtractionOutcome.Unreadable`; an unreadable document
  information dictionary costs only the metadata and is noted.
- **PdfTextExtractor** turns positioned glyphs into markdown in reading order through PdfKit's layout
  analysis, writes the headings a tagged document declares, emits page markers, places image links
  under the page they came from, counts the headings and paragraphs it wrote, and notes any page
  whose text a layout limit cut short.
- **PdfImageExtractor** lists the images each selected page draws, writes an image a PNG can carry
  losslessly as PdfKit's PNG export of its stored data (labeled rewrapped to PNG), decodes every other
  one through CanvasNet.Pdf's single-image decoder (a JPEG whose stored file faithfully represents the drawn image
  is passed through; every other image it can decode, including a JPEG the page modifies when drawing
  it and a CMYK or YCCK JPEG, becomes a PNG), counts every image found before any decision is taken,
  and emits plain notes for undecodable images and size-limit skips.
- **PdfAnnotationExtractor** reads the reviewer commentary a PDF carries as annotations, applies a
  documented list of annotation types that count as commentary, skips annotations carrying no text,
  resolves each remark's author from the annotation dictionary, and returns the author, body, and
  1-based page of every remark in document order.
- **PdfDocDownBuilderExtensions** is the registration seam. The single `AddPdf` call adds this
  backend to a `DocDownBuilder`.

### Reporting model

This package uses only two reporting mechanisms beyond the extracted artifacts themselves:

- **Content inventory** for counts the extractor knows exactly from the structures it walked,
  including zero when it genuinely looked for something and found none.
- **Extraction notes** for facts about an attempted extraction step that could not complete.

The package uses no third reporting channel beyond inventory and notes. A note states a fact about
the extraction step; it does not judge the document.

## External Interfaces

- **`IDocumentExtractor`** - inbound from the engine as a .NET interface. The probe stays cheap,
  side-effect free, and non-throwing.
- **`ISelfValidating`** - inbound from the engine as a .NET interface. Case enumeration is cheap,
  and work happens only when a case runs.
- **`IExtractionSink`** - outbound to Core as a .NET interface. It is the only output channel for
  content, images, metadata, and notes.
- **`DocDownBuilder`** - inbound from a host as a .NET extension surface. `AddPdf` is the only
  registration entry point.
- **Source document** - inbound as a PDF byte stream. A stream source is not guaranteed seekable.

Additional interface constraints:

- `ProbeAvailability` is unconditional because this backend is managed-only and environment
  independent.
- `IExtractionSink` owns naming, deduplication, and file layout. This package never constructs
  output paths.
- A stream-backed `DocumentSource` is buffered before parsing because the parser must seek within
  the PDF.

## Dependencies

- **DemaConsulting.DocDown.Core** - the extraction contract, sink interfaces, options, metadata model, note model,
  and output layout. See the *DemaConsulting.DocDown.Core System Design*.
- **PdfKit.Core** (OTS) - managed PDF parsing (with repair), page access, the document-information
  dictionary, annotations, the list of images each page draws, and the lossless export of a
  PNG-compatible image's stored data into a PNG file. See *PdfKit.Core* in the OTS integration design.
- **PdfKit.Layout** (OTS) - word, block, and reading-order analysis and the heading levels of tagged
  structure. See *PdfKit.Layout* in the OTS integration design.
- **PdfKit.CJK** (OTS) - the predefined CJK CMaps, registered explicitly so the text of a CID font that
  has no ToUnicode map can be read. See *PdfKit.CJK* in the OTS integration design.
- **CanvasNet.Pdf** (OTS) - `PdfImageDecoder`, which decodes one embedded image to a PNG or passes a
  faithful JPEG through. See *CanvasNet.Pdf* in the OTS integration design.
- **CanvasNet** (OTS) - the pixel and codec foundation of the image decoder. See *CanvasNet*.
- **System.Numerics.Tensors** (OTS, transitive) - shipped through CanvasNet. See
  *System.Numerics.Tensors*.

Every one of these is fully managed and carries no native asset. The package does not rasterize
pages: page rasterization lives in the separate `DemaConsulting.DocDown.Pdf.Rendering` package.

## Risk Control Measures

- **Parser containment.** PdfKit and CanvasNet types appear only in the units that read PDF
  structures or decode images and do not reach the public API surface; a reflection test fails the
  build if one does.
- **Provenance segregation.** `PdfImageExtractor` chooses the bytes, media type, and transform hint
  together so the manifest cannot describe an image differently from how it was produced.
- **Failure containment.** Encrypted PDFs that require a password or use a security handler PdfKit does not support,
  PDFs that need another unsupported feature, and malformed PDFs propagate as parser faults for Core to convert into
  unreadable outcomes with the standard output layout still written; an encrypted PDF that opens with the empty user
  password is extracted like any other. PdfKit's encryption exceptions are wrapped so the explanation names encryption;
  any other feature PdfKit does not support is wrapped so the explanation names that feature instead, never encryption;
  and a damaged file from which PdfKit reports that no page could be recovered, whether or not it had to repair the
  file, is rejected the same way rather than reported as an empty document. A repaired file that yields pages is
  extracted as far as it was recovered, and a plain note states the repair, the pages recovered, and PdfKit's issues, so
  the partial output never passes as the whole document; a repaired file that declares no pages is extracted with zero
  counts, and its note states the repair and that it declares no pages. Two defects are contained rather than
  propagated: annotation reading is guarded per page, so a damaged comment cannot cost a reader a document whose text
  and images were perfectly readable, and an unreadable document information dictionary costs only the metadata, with a
  note.
- **Truncation disclosure.** PdfKit's layout analysis bounds the letters it reads per page; a page
  it cut short keeps the text found before the limit and is named in a plain note.
- **Count-from-source reporting.** Content inventory counts come from the same extraction walk that
  produced the markdown and images, so zero counts describe what was actually looked for rather than
  what a later heuristic inferred.

## Data Flow

1. The engine selects this backend for a PDF and calls `ExtractAsync` with the source, options,
   sink, and cancellation token.
2. `PdfDocumentExtractor` records the managed parser and the fact that page rendering is not
   provided by this extractor, then buffers the source and opens the document.
3. It selects the requested pages, reports document information and PDF document metadata, and asks
   `PdfImageExtractor` to walk the selected pages for embedded images.
4. `PdfImageExtractor` counts every image found, writes each image it can through the sink, and
   emits a plain note when an attempted image step could not complete.
5. `PdfTextExtractor` renders the selected pages to markdown, emits page markers, places image
   links, and returns the heading and paragraph counts from the same rendering pass.
6. `PdfDocumentExtractor` writes the markdown, then asks `PdfAnnotationExtractor` to read the same
   selected pages' annotations once, and reports the content inventory, including the comment
   counts, from the results already gathered.
7. It reports each remark as a review comment located by its page, records a note when PdfKit had
   to repair the document, and returns `ExtractionOutcome.Produced`. Core writes
   `review-comments.md` only when at least one remark was reported.
8. If the parser faults while opening or reading the document, Core converts that fault into
   `ExtractionOutcome.Unreadable` and writes the standard summary and manifest layout.

## Design Constraints

- **Managed-only availability.** `ProbeAvailability()` always returns available because there is no
  native binary, external application, or environment probe to perform.
- **No page renderer in this package.** The managed PDF backend does not rasterize pages. A caller
  requesting rendered pages receives no rendered-page files from this package, and the system record
  states that plainly.
- **Reading order over paint order.** A page's raw letters are not an acceptable output because they
  follow content-stream paint order rather than human reading order.
- **Declared headings only.** Headings come from the levels a tagged document declares; an untagged
  page yields paragraphs only, never a heading guessed from appearance.
- **Truthful image naming.** The extension and media type always describe the bytes written. A
  `DCTDecode` image whose stored bytes are a JPEG file that faithfully represents the drawn image is
  written through unchanged; an image whose Flate data uses a PNG predictor, which PdfKit's export
  confirms is intact, and carries no mask or decode array a PNG cannot express, is written as a PNG
  whose image data is that stored data, unchanged, and labeled rewrapped to PNG — neither the
  document's own file nor a decode; a JPEG the page modifies when drawing it (a `/Decode` inversion, a
  non-device color space, a transparency mask, and the like), JPEG 2000, and every other encoding the
  decoder supports (including CMYK and YCCK JPEG data) are decoded to PNG, with any mask as the PNG's
  alpha channel. An image the decoder cannot deliver — including a JPEG coding it cannot read, which
  typical viewers cannot show either — is not written and is reported with a note naming the
  decoder's reason; its stored bytes are never written under a name that would misrepresent them.
- **Notes are reserved for incomplete steps.** A note is emitted only when DocDown attempted a step
  and could not complete it. An image decoded or passed through successfully is counted as extracted
  and carries no extra note.
- **Commentary is separated from content.** Reviewer annotations are reported through the
  review-comment channel and never written into `content.md`. A remark describes the document rather
  than belonging to it, and a reader who cannot tell the two apart cannot trust either.
