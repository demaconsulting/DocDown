## PdfKit.Core

### Purpose

`DemaConsulting.PdfKit.Core` is the managed PDF parser `DemaConsulting.DocDown.Pdf` is built on, and the parser
`DemaConsulting.DocDown.Pdf.Rendering` opens a document with before handing it to `CanvasNet.Pdf`. It was chosen
because it is 100% managed with no native asset and no dependency of its own, ships real `net10.0` and `net11.0`
assets, repairs damaged files where it can, and is the parser `CanvasNet.Pdf` is itself built on, so the two
views of a file never disagree. Its license, `MIT AND BSD-3-Clause AND APAFML` (see *Licensing*), is compatible with
this repository's MIT license.

It provides document opening (with the empty-password attempt and repair), page access, the document information
dictionary, the list of images each page draws, the content interpreter that reports the graphics state and clip each
image is painted under, the lossless export of an image's stored data into an image file,
typed annotations, a raw-letter text extractor, and a document writer used to generate test fixtures.

### Features Used

- `PdfDocument.Open(ReadOnlyMemory<byte>, string?, PdfOpenOptions?)` (called with the buffered byte array),
  `PdfDocument.Dispose`, `IsRepaired`, `Issues`, `PageCount`, `DeclaredPageCount`, and `Pages`; on each
  `PdfIssue` its `Severity`, `Kind`, and `Code`, with `PdfErrorCodes.PagesNoneRecoverable` identifying a document
  from which no page could be recovered
- `PdfDocument.Info` (`Title`, `Author`, `Subject`, `Keywords`, `Creator`, `Producer`, and `Dictionary` for the raw
  `CreationDate` and `ModDate` strings, read with `PdfDictionary.Get<PdfString>` and `PdfString.ToText`)
- `PdfPage.Index`, `PdfPage.Dictionary`, and `PdfPage.ReadAnnotations()` (a `PdfReadResult` deconstructed into the
  annotations and their `PdfIssue` defects); `PdfAnnotation.Subtype`, `Contents`, `Title`, and `Index`;
  `PdfIssue.Context["annotationIndex"]` (the damaged entry's position, absent for the `/Annots` value itself); and
  `PdfArray`, `PdfDictionary`, and `PdfName` to read a damaged annotation entry's `/Subtype`
- The issue model of `PdfIssue`: `Kind` (`PdfIssueKind`), `Severity` (`PdfIssueSeverity`), `Code`,
  `PageIndex`, and `LimitName`, from `PdfDocument.Issues` and from the layout analysis; `PdfIssueNotes`
  aggregates them into one note per code and describes a damaged document's issues by code, and no DocDown note or
  failure explanation quotes `Message`
- `PdfHiddenReasons` (its `Definite` mask included), `PdfLetter` (`IsHidden`, `IsVisibilityUndetermined`,
  `HiddenReasons`, `Text`, `PointSize`, and `Quad`, the glyph box whose bottom edge runs along the baseline and whose
  side edge runs along the vertical axis, as `PdfQuadrilateral` corners), `PdfTextExtractionOptions` (every member,
  stated explicitly for the layout analysis, with `HiddenText = PdfHiddenTextHandling.Mark`, `MinimumVisibleFontSize` at
  DocDown's legible minimum, and `MinimumContrast` at DocDown's legible contrast), `PdfTextNormalizer.Normalize` with
  `PdfUnicodeNormalization.NFC`, and `PdfTextStatistics` (`PrivateUseCount` and `UnmappedGlyphCount`)
- PdfKit's hidden-text detection behind `PdfHiddenReasons`: `SameColorAsBackground` (colors compared in sRGB from
  DeviceGray, DeviceRGB, DeviceCMYK, CalGray, CalRGB, Lab, ICC-based, Indexed, Separation, and DeviceN spaces, against
  the solid fill under most of the glyph or the white page, a stroke ignored unless it covers more than half of the
  glyph, so white text crossed by a hairline is flagged), `LowContrast` (WCAG contrast ratio below `MinimumContrast`),
  `GlyphDrawsNothing` (a Type 3 glyph procedure, or an embedded TrueType or CFF glyph, that paints nothing), and
  `BelowMinimumSize` (the smaller of the vertical and horizontal em sizes, horizontal scaling `Tz` and the text matrix
  included, below the minimum); each reason is named in plain words
  in the content inventory. `IsHidden` covers the definite reasons only; a letter with only undetermined reasons is
  not hidden and is flagged `IsVisibilityUndetermined` instead: `SoftMasked` (a soft mask is in effect, which PdfKit
  does not evaluate), whose text `PdfTextExtractor` leaves out and counts as possibly hidden by a soft mask, and
  `BackdropUnknown` (near-white or near-black text over a backdrop PdfKit cannot see), whose text it keeps and never
  counts. `SameColorAsBackground` and `LowContrast` compare the text color composited over the background under
  the blend mode in effect (all sixteen standard modes, a blend-mode array by its first recognized name), so white
  text under `/BM /Multiply` or black text under Lighten, Screen, Difference, Exclusion, or ColorDodge on white is
  flagged; a mode PdfKit cannot evaluate (an unknown name, or a mode other than Normal over a backdrop it cannot see)
  gives `BlendModeUnevaluated`, another undetermined reason, whose text `PdfTextExtractor` leaves out and counts as
  possibly hidden by a blend mode. A transparency group drawn with a blend mode is not evaluated; that residual limit is
  recorded with the other detection limits in the `PdfTextExtractor` and system designs
- PdfKit's occlusion marking and drawing locations: `PdfHiddenReasons.Occluded` (a later opaque rectangle or image
  without a mask or alpha whose axis-aligned bounds contain the glyph's box), with `PdfLetter.DisplayBounds` and
  `PdfLetter.Location` (`PdfContentLocation.Scope` and `GetPath()`, the text-showing operation). PdfKit does not
  report what covers a glyph, so `PdfTextExtractor` compares a covered letter's drawing path with a cover image's
  (`PdfPageImage.Location`) and its display bounds with the image's to keep an OCR layer drawn under a scanned page's
  image; the two paths come from the same interpreter run and order the page's operations as it runs them. PdfKit
  combines at most 64 covers for one glyph or image and does not treat a stencil image mask as a cover; both residual
  limits are recorded with the other detection limits in the `PdfTextExtractor` and system designs
- `PdfImageExtractor.Extract(PdfPage, PdfImageExtractionOptions?, CancellationToken)`, and on each
  `PdfPageImage`: `Width`, `Height`, `Filters`, and `Location` (`PdfContentLocation.GetPath()`, the drawing
  operation that painted the image, which keys the image to the layout figure that reports the same location);
  `DisplayBounds`, `IsHidden`, and `VisibleFraction` (the share of the bounds inside the clip and the crop box that no
  later opaque rectangle or image covers), which `PdfTextExtractor` reads, with `PdfPage.DisplayWidth`
  and `DisplayHeight`, to measure the visible part of the image over or under a possible OCR layer;
  the listed image and its document are handed to
  `CanvasNet.Pdf`'s image decoder, which reads the image's dictionary and stored data through them
- For a page that may keep an OCR layer, `PdfTextExtractor` judges whether its page-sized image looks like a genuine
  scan from more of each `PdfPageImage`: `IsImageMask`, `SoftMask`, `Mask`, and `SMaskInData` (the image's own stencil
  flag and masks), `Quad` (its outline on the page, as `PdfQuadrilateral` corners), `BitsPerComponent`, `DecodeArray`,
  and `ColorSpace.Family` (`PdfColorSpaceFamily.DeviceGray` and `DeviceRgb`), and `Decode()`, whose
  `PdfStreamDecodeResult` (`IsComplete`, `Data`) gives an 8-bit gray or RGB image's samples with the general-purpose
  filters undone (a `PdfException` from it means the image is not judged)
- The content interpreter and device model, to learn the graphics state and clip each image is painted under, which
  the image listing does not carry: `PdfContentInterpreter(PdfContentDevice).Run(PdfPage, …, CancellationToken)`
  with default options, a `PdfContentDevice` subclass (`CoverPaintRecorder`) overriding `BeginContent` and
  `EndContent` (`PdfContentScopeEvent.InvokingState`, the state a form or group is drawn in), `Clip` (`PdfClipEvent`
  with `Kind`, `PdfClipKind.Text`, and `Path`, a `PdfPath` whose `Segments` carry `Kind` (`PdfPathSegmentKind`
  `Rectangle`, `MoveTo`, `LineTo`, `ClosePath`) and `Point1` to `Point4`), `SaveState` and `RestoreState`
  (`PdfStateEvent.IsStored` and `IsApplied`), `PaintImage` (`PdfImageEvent.Location` and `State`), `PaintPath`,
  `PaintShading`, and `ReportIssue`; on `PdfGraphicsState`, `FillAlpha`, `RawSoftMask`, and `RawBlendMode` (read as a
  `PdfName` or a `PdfArray` of names); and `PdfImageExtractor(PdfPage)` with `GetResult()`, the same extractor
  `PdfImageExtractor.Extract` runs, to which the device passes every event it listens to unchanged so the listing is
  identical. Each paint is paired with the listed image by content order and equal drawing paths; this relies on the
  interpreter reporting the state, clip, save, and restore events faithfully and in the order the extractor lists the
  images
- `PdfPageImage.TryExportFile(out PdfExportedImage?, out string?, CancellationToken)` and the `PdfExportedImage` it
  returns
  (`Data` and `MediaType`): only an `image/png` result is used — the PNG container PdfKit writes around Flate
  data with a PNG predictor, the data itself unchanged as the `IDAT` — and a JPEG, JPEG 2000, or TIFF result, or a
  refusal with an `export.*` code (soft mask, stencil or color-key mask a PNG cannot express, non-default decode
  array, unsupported color space or bit depth, data that needs decoding, and damaged data:
  `PdfErrorCodes.ExportCorruptData` and `PdfErrorCodes.ExportLengthMismatch`), sends the image to the decoder instead
- The object model, for DocDown's own color-space check before an image or a page is handed to CanvasNet:
  `PdfPageImage.Dictionary`, `RawColorSpace`, `SoftMask`, and `Resources`; `PdfDocument.Pages`, `PdfPage.Resources`
  and `Dictionary`; `PdfDocument.Resolve` (the document as `IPdfObjectResolver`); and `PdfDictionary.Get`,
  `PdfArray`, `PdfStream.Dictionary`, `PdfName.Value`, and `PdfReference.Id`. DocDown walks the color-space chain
  itself, with its own on-path set and step limit, so it relies only on PdfKit returning the stored values with their
  references intact and resolving a reference on request — never on PdfKit following the chain. PdfKit's typed
  `PdfPageImage.ColorSpace` already stops a self-containing chain, but no public reader of an arbitrary page color
  space exists, so the object model is what both checks read
- `PdfTextExtractor.Extract(PdfPage, PdfTextExtractionOptions?, CancellationToken)` — used only by the self-test to
  count the letters of the probe document's first page
- The exceptions `PdfException` (with its stable `Code`), `PdfFormatException`, `PdfPasswordException`, and
  `PdfUnsupportedFeatureException` (with its `Feature`), and the `PdfErrorCodes` encryption family
- `PdfDocument.Create`, `AddPage`, `PdfPage.MediaBox`/`CropBox`, `PdfContentBuilder`, `PdfImage.FromJpeg`/`FromPng`,
  `StructureBuilder` (with `SetCellSpan` and `ListNumbering`), `AddObject`, `Catalog`, `PdfPage.Resources`,
  `PdfPage.SetContent`, and `ToArray`, including `PdfSaveOptions.Encryption` with `PdfEncryptionOptions.Aes256`; the
  typed annotation builders `PdfPage.AddTextAnnotation`, `AddFreeTextAnnotation`, `AddHighlightAnnotation`, and
  `AddLinkAnnotation` with `PdfMarkupAnnotationOptions`, `PdfTextAnnotationOptions`, and
  `PdfFreeTextAnnotationOptions`; and `PdfDocument.Resolve`, `PdfAnnotation.Dictionary`, and
  `PdfString(…, PdfStringFormat.Hexadecimal)` for the entries those builders do not write — used only to generate test
  fixtures, never on an extraction path

### Integration Pattern

`PdfKit.Core` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.Pdf` and
`DemaConsulting.DocDown.Pdf.Rendering` packages and flows to consumers. Its usage is a stateless open-read-dispose
sequence per extraction: a document is opened from a buffered byte array, read, and disposed within a single
`ExtractAsync` call (or a single `PageRenderer` call). There is no global initialization, no configuration object
retained between calls, and no process-level state.

**Version pinning.** The package reference is pinned to an exact version (see the project file) rather than a floating
minimum, because PdfKit is pre-1.0 and a minor version may change its public API. The pinned version is the version
`CanvasNet.Pdf` itself depends on (checked whenever either pin moves), so a restore sees one version.

**Lossless image export.** `TryExportFile` never throws for malformed data; it either returns a file whose
compressed data is byte-identical to the stream, or refuses with a stable reason. For a PNG export it validates the
Flate data itself, inflating it once within its decoded-size limit: it refuses data that is truncated or otherwise
invalid, lacks or fails its Adler-32 checksum, has bytes after its end, or carries a row whose filter type is above 4
(`export.corrupt-data`), and data that inflates cleanly to a length other than the image's rows need
(`export.length-mismatch`). `PdfImageExtractor` relies on that refusal and does not inspect the exported data: like
every other refusal, it sends the image to the decoder, which recovers or reports it, so a PNG viewers would show
damaged, or strict PNG readers would reject, is never written. PdfKit's own export limit admits images beyond the
decoder's pixel budget, so `PdfImageExtractor` still applies that budget before it exports. The validation observes
the extraction's cancellation token, on entry and at least once for every megabyte it inflates, and reports
cancellation by throwing `OperationCanceledException`, never as a refusal; the budget still bounds the data it
inflates. JPEG, JPEG 2000, and CCITT
exports are not validated, which does not matter here because `PdfImageExtractor` discards them.

**Failure mapping.** `PdfDocumentExtractor` maps the outcomes that mean "this PDF cannot be read" onto exceptions Core
turns into an unreadable result. PdfKit tries the empty password itself, so an encrypted document whose user password is
empty opens and is extracted like any other; only one that requires a password or uses a security handler PdfKit does
not support raises an exception. A password exception, or an unsupported-feature exception whose `Code` is in the
`encryption` family (`encryption.unsupported-handler`, `encryption.unsupported-version`,
`encryption.unsupported-method`), is wrapped in an `InvalidDataException` whose message names encryption; any other
unsupported-feature exception (for example `filter.unsupported`) is wrapped in one whose message names the feature and
the code instead, never encryption; and a document that opened with no page and carries PdfKit's own `Error`-severity
report that no page could be recovered — `pages.none-recoverable`, which PdfKit records whenever no page could be
recovered from a document that is not empty on purpose, whether the page tree declared or listed pages or could not be
read at all — is rejected as damaged,
with `DeclaredPageCount` stated when the tree declared pages. That report, not the repair flag, is what tells a lost
page tree from a document that declares no pages: an intact file can declare pages it cannot deliver, and a valid
document that declares none carries no such issue and is extracted with zero counts. A repaired document that yielded
pages is extracted, and `IsRepaired`, `PageCount`, and `Issues` become a plain note stating the repair; a repaired
document that declares no pages carries no such issue either, and is extracted with zero counts and a note stating the
repair and that it declares no pages. A `PdfFormatException` from `PdfDocument.Info` (an information dictionary that
cannot be loaded) costs only the metadata and becomes a plain note. Annotation reading never throws for malformed data;
the skipped entries are reported as issues and become a plain note.

**Containment as a risk control.** PdfKit types appear only in `PdfDocumentExtractor.cs`, `PdfTextExtractor.cs`,
`PdfImageExtractor.cs`, `PdfAnnotationExtractor.cs`, `PdfIssueNotes.cs`, and `PageRenderer.cs`, and in no public
signature of either package. Reflection tests over the packages' exported types fail the build if any PdfKit type
reaches the public surface.

**Native assets.** None. `PdfKit.Core`'s package contains no `runtimes/` folder and no unmanaged binary. A library's
own build output does not contain its NuGet dependencies, so the absence is asserted against the shipped tool
package instead (`DocDownTool_Package_CarriesNoNativeAssets`), which carries `DemaConsulting.PdfKit.Core.dll` in each
framework folder and is checked to carry nothing under `runtimes/`. `DemaConsulting.PdfKit.CJK`, which
`DemaConsulting.DocDown.Pdf` references for the predefined CJK CMaps, is fully managed as well — its package carries
only managed assemblies and no `runtimes/` folder (see *PdfKit.CJK*).

### Licensing

`PdfKit.Core` is published by DEMA Consulting (<https://github.com/demaconsulting/PdfKit>), and its concluded license is
`MIT AND BSD-3-Clause AND APAFML`. Its code is MIT. It embeds the Adobe Glyph List, which is BSD-3-Clause
(`licenses/thirdparty/adobe-glyph-list/`), and the Adobe font metrics of the 14 standard PDF fonts, which are under the
Adobe notice in `licenses/thirdparty/adobe-core14-afm/MustRead.html`, the SPDX `APAFML` license. All three are
permissive: they require only that the notices travel with the package. It has no runtime dependency of its own.
