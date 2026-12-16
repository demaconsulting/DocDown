## PdfKit.Core

### Purpose

`DemaConsulting.PdfKit.Core` is the managed PDF parser `DemaConsulting.DocDown.Pdf` is built on, and the parser
`DemaConsulting.DocDown.Pdf.Rendering` opens a document with before handing it to `CanvasNet.Pdf`. It was chosen
because it is 100% managed with no native asset and no dependency of its own, ships real `net10.0` and `net11.0`
assets, repairs damaged files where it can, and is the parser `CanvasNet.Pdf` is itself built on, so the two
views of a file never disagree. It is MIT licensed, compatible with this repository's MIT license.

It provides document opening (with the empty-password attempt and repair), page access, the document information
dictionary, the list of images each page draws, the lossless export of an image's stored data into an image file,
typed annotations, a raw-letter text extractor, and a document writer used to generate test fixtures.

### Features Used

- `PdfDocument.Open(ReadOnlyMemory<byte>, string?, PdfOpenOptions?)` (called with the buffered byte array),
  `PdfDocument.Dispose`, `IsRepaired`, `Issues`, `PageCount`, and `Pages`
- `PdfDocument.Info` (`Title`, `Author`, `Subject`, `Keywords`, `Creator`, `Producer`, and `Dictionary` for the raw
  `CreationDate` and `ModDate` strings, read with `PdfDictionary.Get<PdfString>` and `PdfString.ToText`)
- `PdfPage.Index`, `PdfPage.Dictionary`, and `PdfPage.ReadAnnotations()` (a `PdfReadResult` deconstructed into the
  annotations and their `PdfIssue` defects); `PdfAnnotation.Subtype`, `Contents`, `Title`, and `Index`;
  `PdfIssue.Context["annotationIndex"]` (the damaged entry's position, absent for the `/Annots` value itself); and
  `PdfArray`, `PdfDictionary`, and `PdfName` to read a damaged annotation entry's `/Subtype`
- `PdfImageExtractor.Extract(PdfPage, PdfImageExtractionOptions?, CancellationToken)`, and on each
  `PdfPageImage`: `Width`, `Height`, and `Filters`; the listed image and its document are handed to
  `CanvasNet.Pdf`'s image decoder, which reads the image's dictionary and stored data through them
- `PdfPageImage.TryExportFile(out PdfExportedImage?, out string?)` and the `PdfExportedImage` it returns
  (`Data` and `MediaType`): only an `image/png` result is used — the PNG container PdfKit writes around Flate
  data with a PNG predictor, the data itself unchanged as the `IDAT` — and a JPEG, JPEG 2000, or TIFF result, or a
  refusal with an `export.*` code (soft mask, stencil or color-key mask a PNG cannot express, non-default decode
  array, unsupported color space or bit depth, data that needs decoding), sends the image to the decoder instead
- `PdfTextExtractor.Extract(PdfPage, PdfTextExtractionOptions?, CancellationToken)` — used only by the self-test to
  count the letters of the probe document's first page
- The exceptions `PdfException` (with its stable `Code`), `PdfFormatException`, `PdfPasswordException`, and
  `PdfUnsupportedFeatureException` (with its `Feature`), and the `PdfErrorCodes` encryption family
- `PdfDocument.Create`, `AddPage`, `PdfPage.MediaBox`/`CropBox`, `PdfContentBuilder`, `PdfImage.FromJpeg`/`FromPng`,
  `StructureBuilder`, and `ToArray` — used only to generate test fixtures, never on an extraction path

### Integration Pattern

`PdfKit.Core` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.Pdf` and
`DemaConsulting.DocDown.Pdf.Rendering` packages and flows to consumers. Its usage is a stateless open-read-dispose
sequence per extraction: a document is opened from a buffered byte array, read, and disposed within a single
`ExtractAsync` call (or a single `PageRenderer` call). There is no global initialization, no configuration object
retained between calls, and no process-level state.

**Version pinning.** The package reference is pinned to an exact version (see the project file) rather than a floating
minimum, because PdfKit is pre-1.0 and its public API may change on any pre-release. The pinned version is also the
version `CanvasNet.Pdf` itself depends on, so a restore sees one version.

**Lossless image export.** `TryExportFile` never throws for malformed data; it either returns a file whose
compressed data is byte-identical to the stream, or refuses with a stable reason. It does not detect damage inside
the compressed data (PdfKit documents this): a truncated stream and a stream with a wrong zlib checksum are both
exported as a damaged PNG, the first shown damaged by viewers and the second rejected by strict PNG readers. So
`PdfImageExtractor` accepts an exported PNG only after inflating its image data itself, with the .NET `ZLibStream`,
and finding exactly the rows its header declares, valid row filter types, and a matching Adler-32 checksum at the end
of the stream; any other result sends the image to the decoder, which recovers or reports it. An opt-in validation of
the compressed data in `TryExportFile`, covering truncation and checksum damage alike, would make that check
unnecessary; it is an upstream enhancement candidate, not a defect, and is requested as PdfKit issue #51.

**Failure mapping.** `PdfDocumentExtractor` maps the outcomes that mean "this PDF cannot be read" onto exceptions Core
turns into an unreadable result: a password exception, or an unsupported-feature exception whose `Code` is in the
`encryption` family (`encryption.unsupported-handler`, `encryption.unsupported-version`,
`encryption.unsupported-method`), is wrapped in an `InvalidDataException` whose message names encryption; any other
unsupported-feature exception (for example `filter.unsupported`) is wrapped in one whose message names the feature
and the code instead, never encryption; and a document that had to be repaired and yielded no page is
rejected as damaged. A repaired document that yielded pages is extracted, and `IsRepaired`, `PageCount`, and `Issues`
become a plain note stating the repair. A `PdfFormatException` from `PdfDocument.Info` (an information dictionary
that cannot be loaded) costs only the metadata and becomes a plain note. Annotation reading never throws for
malformed data; the skipped entries are reported as issues and become a plain note.

**Containment as a risk control.** PdfKit types appear only in `PdfDocumentExtractor.cs`, `PdfTextExtractor.cs`,
`PdfImageExtractor.cs`, `PdfAnnotationExtractor.cs`, and `PageRenderer.cs`, and in no public signature of either
package. Reflection tests over the packages' exported types fail the build if any PdfKit type reaches the public
surface.

**Native assets.** None. `PdfKit.Core`'s package contains no `runtimes/` folder and no unmanaged binary. A library's
own build output does not contain its NuGet dependencies, so the absence is asserted against the shipped tool
package instead (`DocDownTool_Package_CarriesNoNativeAssets`), which carries `DemaConsulting.PdfKit.Core.dll` in each
framework folder and is checked to carry nothing under `runtimes/`. The optional `DemaConsulting.PdfKit.CJK` package
is not referenced.

### Licensing

`PdfKit.Core` is MIT, published by DEMA Consulting (<https://github.com/demaconsulting/PdfKit>). It has no runtime
dependency of its own.
