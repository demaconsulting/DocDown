## CanvasNet.Pdf

### Purpose

`DemaConsulting.CanvasNet.Pdf` is the managed PDF rasterization API `DemaConsulting.DocDown.Pdf.Rendering` is built on,
and the single-image decoder `DemaConsulting.DocDown.Pdf` decodes embedded images with. It was chosen because it turns a
PDF page into pixel data through a small managed API, is fully managed with no native asset, ships real `net10.0` and
`net11.0` assets, and is MIT licensed, compatible with this repository's MIT license. Replacing the previously used
PDFtoImage (PDFium/SkiaSharp) backend with `CanvasNet.Pdf` removed every native asset, runtime-identifier concern, and
native thread-safety constraint this package used to carry, without changing the page-rendering feature it provides.

### Features Used

In `DemaConsulting.DocDown.Pdf.Rendering`:

- `DemaConsulting.CanvasNet.Pdf.PdfDocument.Open(DemaConsulting.PdfKit.PdfDocument)` — wraps a document
  already opened with `PdfKit.Core`, without taking ownership of it (page indices are zero-based)
- `PdfDocument.Render(int pageIndex, float dpi)` — rasterizes one page directly at a requested DPI,
  returning a `DemaConsulting.CanvasNet.Canvas.Surface`; the page size is the rotation-adjusted crop
  box clipped to the media box, converted to pixels as `pixels = points * dpi / 72`
- `PdfDocument.GetPageInfo(int pageIndex)` — the page's displayed (rotation-adjusted, crop-box clipped)
  width and height in points, read before rendering so the DPI can be lowered for a page whose image would
  exceed the surface limit. For a page whose media box is missing, invalid, empty, or implausibly large it reports
  US Letter, and for a crop box that is empty or does not overlap the media box it reports the media box; `Render`
  uses the same size, so a page whose boxes declare no area as written is rendered as PDF readers show it. `Render`
  also fits a page over the surface limit by itself, a backstop to DocDown's own whole-DPI fit
- `PdfRenderLimitException` — the public type of an exhausted resource limit, which `Render` throws as the inner
  exception of an `InvalidDataException`; `PageRenderer.DescribeFailure` matches it by type to give the fault DocDown's
  fixed reason, and reads none of its message or `Code`

The page count comes from `PdfKit.Core` rather than from `PdfDocument.PageCount`, because `CanvasNet.Pdf` refuses a
document with no usable page (its stable `pdf-no-pages` code), whereas a valid zero-page document is an ordinary input
whose page count is zero.

In `DemaConsulting.DocDown.Pdf`:

- `PdfImageDecoder.Decode(PdfKit.PdfDocument, PdfKit.PdfPageImage, PdfImageDecodeOptions?, CancellationToken)`
  — decodes one image `PdfKit.Core` listed into a PNG, or returns a faithful JPEG's own bytes; called by
  `PdfImageExtractor` for every image it does not export losslessly, and by `PdfTextExtractor` for a candidate
  scanned-page image whose samples are not plain 8-bit gray or RGB, to judge whether it shows a page's content
- `PdfImageDecodeOptions` (`AllowJpegPassthrough`, `ApplyMasks`, `MaxPixels`) and `PdfImageDecodeResult` (`Status`,
  `Data`, `MediaType`, `Width`, `Height`, `ReasonCode`, `Reason`), with `PdfImageDecodeStatus.Passthrough` telling
  `PdfTextExtractor` that the data is a JPEG rather than a PNG. `PdfTextExtractor` decodes with JPEG passthrough
  allowed, masks not applied (an image with a mask never reaches the decode), and an explicit pixel budget equal to the
  default (8,192 by 8,192), and reads only `Status` and `Data`; an image without data does not qualify as a scan

No other `CanvasNet.Pdf` surface is used, and no type from it is named anywhere outside `PageRenderer.cs`,
`PdfImageExtractor.cs`, and `PdfTextExtractor.cs`.

### Integration Pattern

`CanvasNet.Pdf` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.Pdf.Rendering` package and
of the `DemaConsulting.DocDown.Pdf` package, and flows to consumers, like `PdfKit.Core`. In the rendering package
its usage is confined to `PageRenderer`: a stateless, per-call open-render-dispose sequence (open with
`PdfKit.Core`, wrap, render, dispose both) with no retained configuration and no process-level state of
this package's own. In the base package its usage is confined to `PdfImageExtractor`, one decode call per
listed image against the document the extraction already opened, and `PdfTextExtractor`, at most one decode call per
candidate scanned-page image that passed every cheaper check, against the same document.

**Behavior relied on.** `CanvasNet.Pdf` sizes a page by its crop box clipped to its media box,
parses damaged files leniently, and fails closed — throws — for a document it cannot open, a wrong or
missing password, an exhausted resource limit, or a document with no usable page. `PageRenderer`'s
caller isolates each such fault as a plain note. When painting a page it draws a stencil mask in the
current fill color, draws inline images, and converts CMYK to RGB the same way the image decoder does.

The image decoder never throws for content; every image it cannot deliver is reported with a stable
reason code (for example `unsupported-filter`, `unsupported-jpeg`, `invalid-image-data`,
`invalid-compressed-data`, or `image-too-large`) and a plain-language reason. `PdfImageExtractor` states the stable
code in its note in DocDown's own words (its `ReasonPhrases` table, or the decoding budget for `image-too-large`) and
never quotes the plain-language reason, which can name values the document chose, such as a color space, a filter,
or a function. The decoder
passes a JPEG through only when it judges the stored file faithful to the drawn image, and decodes
any other JPEG it can to PNG — for example one with a `/Decode` inversion, one with a soft,
explicit, or color-key mask (which becomes the PNG's alpha channel), and CMYK, YCCK, or
RGB-component data (reported as the `cmyk-to-rgb` conversion). It also decodes CCITT Group 3 (one-
and two-dimensional) and Group 4 data, and JBIG2 data (generic, symbol dictionary, text, and
refinement regions, with shared `/JBIG2Globals` segments). JPEG data that is not baseline or progressive 8-bit Huffman
(arithmetic-coded, 12-bit, lossless, hierarchical) is reported with the reason code
`unsupported-jpeg`, a JBIG2 feature beyond those regions (a pattern dictionary or halftone region) with
`unsupported-jbig2`, and malformed JBIG2 data with `invalid-image-data`; `PdfImageExtractor` reports each as
undecodable and writes nothing for it.

A decode is limited by its pixel count, never by its width or height alone. `MaxPixels` left unset
selects the default budget of 67,108,864 pixels per image or mask; a value raises or lowers it, up to
a hard cap of 536,870,897 pixels that no value raises. The declared size is checked before any data
is read, so an oversized image costs no decode work. A passed-through JPEG is not subject to the
budget.

**Version pinning.** The package reference is pinned to an exact version rather than a floating
minimum, for the same reason `DemaConsulting.DocDown.Pdf` pins PdfKit — a floating reference could pick up a
breaking change between builds. Both packages pin the same version, because the tool references them
together and two different exact pins would fail restore.

**Thread-safety.** `CanvasNet.Pdf` does not document its thread-safety either way. Rather than
serializing calls behind a process-wide lock as the previous PDFium-based backend did, `PageRenderer`
opens an independent `PdfDocument` and renders to an independent `Surface` per call, with no field or
static mutable state of its own, so there is nothing a lock would need to protect for concurrent
callers using distinct instances. The one accepted residual shared state — `CanvasNet`'s process-wide cache of the
parsed bundled fonts, a bounded, thread-safe, least-recently-used cache whose entries each parse their font once — is
recorded as a risk control measure in the system design document rather than mitigated here.

**Containment as a risk control.** `CanvasNet.Pdf` types appear in exactly three source files — `PageRenderer.cs`,
`PdfImageExtractor.cs`, and `PdfTextExtractor.cs` — and in no public signature of either package. A reflection test
over the package's exported
types fails the build if any `CanvasNet.Pdf` type reaches the public surface, so a host can reference the registration
seam without those types entering its own compilation.

**Native assets.** None. Unlike the native-carrying package this one replaces, `CanvasNet.Pdf` and its dependencies —
`CanvasNet`, `PdfKit.Core`, `System.Numerics.Tensors`, `DemaConsulting.FileScope`, and the `DemaConsulting.Fonts`
packages — are fully managed. `DemaConsulting.DocDown.Pdf.Rendering`'s published output contains no `runtimes/` folder
and no `.dll`, `.so`, or `.dylib` native binary, and the package declares no `<RuntimeIdentifier>`. The inspection of
the shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`), which carries `CanvasNet.Pdf` and its
dependencies, checks it carries nothing under `runtimes/`.

### Licensing

`CanvasNet.Pdf` is MIT, published by DEMA Consulting. Its dependencies come from the same maintainer: `CanvasNet` is
`MIT` since 0.4.0, which moved the fonts into the `DemaConsulting.Fonts` packages — see *CanvasNet* and *Fonts* — and
`PdfKit.Core` is `MIT AND BSD-3-Clause AND APAFML`, because it embeds Adobe glyph and font-metric data — see
*PdfKit.Core*. The only copyleft terms in the graph are the font-scoped terms of OFL-1.1 of the Fonts packages, which
allow the fonts to be redistributed with any software and require only that a modified font stays under OFL-1.1.
