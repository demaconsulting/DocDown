## CanvasNet

### Purpose

`DemaConsulting.CanvasNet` is the managed canvas and codec library `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering` use to encode a
rasterized page or slide as PNG, and on which `DemaConsulting.DocDown.Pdf`'s embedded-image decoder produces its
PNGs. It provides a
mutable, span-based 32-bit RGBA pixel buffer (`Surface`) and codecs for common image formats; these
packages use only the `Surface` type `CanvasNet.Pdf`/`CanvasNet.Pptx`/`CanvasNet.Vsdx` return and the
`PngCodec` they save through. It was chosen because it is fully managed with no native asset, its
license (MIT for its code, SIL Open Font License 1.1 for the fonts it bundles; see *Licensing*) is compatible with this
repository's MIT license, and it is the library `CanvasNet.Pdf`,
`CanvasNet.Pptx`, and `CanvasNet.Vsdx`
themselves rasterize onto, so using it directly for PNG encoding keeps the whole rasterization path
— decode, draw, and encode — on one dependency rather than introducing a second, unrelated
image-encoding library.

`DemaConsulting.DocDown.Pdf` also references `CanvasNet` directly, pinned in lockstep with `CanvasNet.Pdf`,
because `CanvasNet.Pdf`'s single-image decoder is built on it: the decoder produces the PNG files of
decoded embedded images. That package names no `CanvasNet` type itself. `CanvasNet` depends on the
Microsoft `System.Numerics.Tensors` package, which ships transitively with every package that references
it (see *System.Numerics.Tensors*).

### Related items, not one

`CanvasNet`, `CanvasNet.Pdf`, `CanvasNet.Pptx`, `CanvasNet.Vsdx`, `CanvasNet.Charts`, and `CanvasNet.Svg` are
recorded as **separate** OTS items, not one,
even though all six are published by the same maintainer (DEMA Consulting) and pinned to the same
exact version. The governing rule is *one OTS item per independently-sourced component*, and unlike
`DocumentFormat.OpenXml` and its `Framework` companion — which are one component with an
implementation seam, never referenced independently — `CanvasNet` is a general-purpose, standalone
canvas and codec library with its own purpose (bitmap I/O for BMP, PNG, TIFF, JPEG, and GIF) that
`DemaConsulting.DocDown.Pdf.Rendering`, `DemaConsulting.DocDown.PowerPoint.Rendering`, and
`DemaConsulting.DocDown.Visio.Rendering` each reference **directly** for
`PngCodec.Save`, not merely transitively through `CanvasNet.Pdf`, `CanvasNet.Pptx`, or
`CanvasNet.Vsdx`. Packages that
are each referenced directly, for genuinely different features, are recorded as separate items even
when they ship from the same maintainer in lockstep.

### Features Used

- `DemaConsulting.CanvasNet.Canvas.Surface` — the pixel buffer type `CanvasNet.Pdf.Render`,
  `CanvasNet.Pptx.PptxDocument.Render`, and `CanvasNet.Vsdx.VsdxDocument.Render` return, passed
  through unmodified to the codec
- `DemaConsulting.CanvasNet.Codecs.PngCodec.Save(Surface, Stream, PngColorType)` — encodes a surface
  as PNG bytes, the final step that turns a rasterized page or slide into the file these packages
  write
- `DemaConsulting.CanvasNet.Canvas.Surface.MaxDimension` — the largest width and height a surface can have
  (8,192 pixels); the three page-rendering packages' renderers fit each page's or slide's DPI to it before
  rendering, so a large page is rendered at reduced resolution instead of failing
- `DemaConsulting.CanvasNet.Codecs.UnsupportedImageFeatureException.Feature` and
  `DemaConsulting.CanvasNet.ImageSources.ImageSourceRefusedException.Code` — short, stable tokens the three
  page-rendering packages' renderers name as the reason a page or slide could not be rasterized, in place of a
  message that may quote document values

No other `CanvasNet` surface is called from DocDown code: no BMP, TIFF, JPEG, GIF, or SVG codec, and no
drawing or compositing API, because these packages only ever encode a page or slide `CanvasNet.Pdf`,
`CanvasNet.Pptx`, or `CanvasNet.Vsdx` already rasterized. `DemaConsulting.DocDown.Pdf` calls no `CanvasNet`
member itself, but relies on it all the same: `CanvasNet.Pdf`'s `PdfImageDecoder` decodes an embedded
image into a `CanvasNet` `Surface` and encodes it with `CanvasNet`'s PNG codec, so every decoded embedded
image is produced by `CanvasNet`.

### Integration Pattern

`CanvasNet` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering` packages. Its usage is
confined to `PageRenderer` (in both the Pdf.Rendering and Visio.Rendering packages) and
`SlideRenderer` (in PowerPoint.Rendering): one call to `PngCodec.Save` per rendered page or slide,
with no retained configuration and no process-level state of any of these packages' own.

**Version pinning.** The package reference is pinned to an exact version rather than a floating
minimum, for the same reproducibility reason `DemaConsulting.DocDown.Pdf` pins PdfKit, and additionally because
`CanvasNet.Pdf`/`CanvasNet.Pptx`/`CanvasNet.Vsdx`'s own `Surface` and `CanvasNet`'s `PngCodec` must
agree on the same
pixel-buffer layout — a floating reference on any of these packages independently could desynchronize
the set.

**Containment as a risk control.** `CanvasNet` types appear in exactly one source file per package —
`PageRenderer.cs` in `DemaConsulting.DocDown.Pdf.Rendering`,
`SlideRenderer.cs` in `DemaConsulting.DocDown.PowerPoint.Rendering`, and
`PageRenderer.cs` in `DemaConsulting.DocDown.Visio.Rendering` —
and in no public signature of any of these packages. A reflection test over each package's exported types
fails the build if `Surface`, `PngCodec`, or any other `CanvasNet` type reaches the public surface,
so a host can reference the registration seam without those types entering its own compilation.

**Native assets.** None. `CanvasNet` is fully managed: its own only dependency is
`System.Numerics.Tensors`, and none of them ship a `runtimes/` asset. Neither
`DemaConsulting.DocDown.Pdf.Rendering`'s, `DemaConsulting.DocDown.PowerPoint.Rendering`'s, nor
`DemaConsulting.DocDown.Visio.Rendering`'s published output contains a native binary of any kind; the inspection of
the shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`), which carries every CanvasNet assembly,
checks it carries nothing under `runtimes/`.

### Licensing

`CanvasNet` is published by DEMA Consulting, the same maintainer as DocDown itself, and its concluded license is
`MIT AND OFL-1.1-RFN AND OFL-1.1-no-RFN`. Its code is MIT, the license this repository uses. It also bundles fonts:
the Liberation fonts under the SIL Open Font License 1.1 with the Reserved Font Name "Liberation"
(`licenses/LiberationFonts-OFL.txt`), and the Noto fonts under the SIL Open Font License 1.1 without a Reserved Font
Name (`licenses/NotoFonts-OFL.txt`). OFL-1.1 is a weak copyleft license scoped to the fonts: they may be bundled,
embedded, and redistributed with any software, including software under another license, provided that their
copyright notice and license travel with them, that they are not sold on their own, and that a modified font stays
under OFL-1.1 and does not use a Reserved Font Name. DocDown ships the fonts unmodified, inside `CanvasNet`, so it
meets these conditions by shipping the package as published. Its one dependency, `System.Numerics.Tensors`, is
`MIT AND BSD-3-Clause` from Microsoft — see *System.Numerics.Tensors*. See also *CanvasNet.Vsdx*, which
`DemaConsulting.DocDown.Visio.Rendering` depends on alongside `CanvasNet`.
