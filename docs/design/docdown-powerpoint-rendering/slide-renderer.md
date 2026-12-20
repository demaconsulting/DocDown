## SlideRenderer

![DemaConsulting.DocDown.PowerPoint.Rendering Structure](DocDownPowerPointRenderingView.svg)

### Purpose

`SlideRenderer` is the single rasterization seam of this package. Its responsibility is to rasterize
one PPTX slide to a PNG through `DemaConsulting.CanvasNet.Pptx` — a fully managed PowerPoint
rendering stack — and `DemaConsulting.CanvasNet`'s `PngCodec` for the PNG encode.

Confining every CanvasNet.Pptx/CanvasNet call to this one unit is what keeps the rest of the package,
and the rest of DocDown, free of a dependency on either package's types.

### Data Model

`SlideRenderer` is an `internal static class` with no instance or shared mutable state: each call
opens its own `PptxDocument`, renders into its own `Surface`, and disposes both before returning.

### Key Methods

- **`Render(byte[] pptx, int slideIndexZeroBased, int dpi)`** — opens a `PptxDocument` over the
  supplied bytes, reads `SlideSize` (EMUs) and passes it in inches with the requested DPI and
  `Surface.MaxDimension` (8,192) to the shared pipeline's `FitDpi`, which returns the requested DPI or, for a
  slide that would otherwise be wider or taller than the surface limit, the largest whole DPI that fits
  (13.33 inches at 1200 DPI would be 16,000 pixels). It then renders the requested slide at that DPI through
  `PptxDocument.Render(int slideIndex, float dpi)`, which reads the slide's size in EMUs, scales by
  `dpi / 96`, and rounds to the nearest pixel, preserving the slide's aspect ratio. The resulting
  `Surface` is encoded to PNG bytes with `PngCodec.Save`, and a `RenderedPage` of the PNG bytes and the DPI
  used is returned. Rejects a null document up front. Any
  fault during open, render, or encode surfaces as a thrown exception the caller isolates per slide.
  The slide's graphics are drawn by the rasterizer with its default options: a picture that carries
  an SVG is drawn from that SVG through CanvasNet.Svg, even when its `a:blip` also names a raster
  fallback (as PowerPoint writes an inserted SVG), so the slide shows the vector picture the author
  inserted; a picture without an SVG is drawn from its raster image; and a native chart from the
  values cached in its chart part, through CanvasNet.Charts.
- **`GetSlideCount(byte[] pptx)`** — opens a `PptxDocument` over the supplied bytes and returns its
  `SlideCount`. Rejects a null document up front.
- **`DescribeFailure(Exception exception)`** — describes a fault `Render` threw by the stable token CanvasNet
  attaches to it: `PptxUnsupportedFeatureException.Feature` (an unsupported slide construct, for example
  `pptx-preset-geometry`), `ChartUnsupportedFeatureException.Feature` (an unsupported chart),
  `UnsupportedImageFeatureException.Feature` (an image feature the codecs do not decode), or
  `ImageSourceRefusedException.Code` (a refused image link), anywhere in the exception chain, outermost first.
  Returns `{ExceptionTypeName}: {token}`, or `null` when no exception carries a token that is a short
  lower-case identifier; the shared pipeline then uses its sanitized-message fallback. CanvasNet.Pptx's
  messages quote document values (a preset name, a graphic-frame URI), which is why the token is preferred.
  The chain walk and token check are the shared pipeline's `DescribeStableToken`.

### Error Handling

`Render` and `GetSlideCount` deliberately do not catch: they let any fault from opening, rendering, or
encoding propagate so the extractor can isolate it per slide and turn it into a plain note. That includes a slide
whose group shapes nest too deeply, which CanvasNet.Pptx refuses with an `InvalidDataException` rather than exhausting
the stack (see *CanvasNet.Pptx*), so a pathological slide fails as an exception for that slide alone.

### Dependencies

- **CanvasNet.Pptx** (OTS) — `PptxDocument.Open`, `SlideCount`, and `Render`, which rasterize the slide into a
  `Surface`, `SlideSize`, used to fit the DPI, and `PptxUnsupportedFeatureException.Feature`. See *CanvasNet.Pptx* under
  the OTS integration design.
- **CanvasNet.Charts** (OTS) — used internally by CanvasNet.Pptx to draw a slide's native charts from
  their cached data; this unit names only its `ChartUnsupportedFeatureException`, whose `Feature` token
  describes a chart the rasterizer refused. See *CanvasNet.Charts* under the OTS integration design.
- **CanvasNet.Svg** (OTS) — used internally by CanvasNet.Pptx to draw a picture's SVG, in preference
  to its raster fallback; this unit references it only so the dependency resolves, and names no type
  from it. See *CanvasNet.Svg* under the OTS integration design.
- **CanvasNet** (OTS) — `PngCodec.Save`, which encodes the rendered `Surface` to PNG bytes, and the
  `UnsupportedImageFeatureException.Feature` and `ImageSourceRefusedException.Code` tokens, and
  `Surface.MaxDimension`, the surface limit the DPI is fitted to. See
  *CanvasNet* under the OTS integration design.
- **PageRenderingPipeline** (linked source, `src/Shared/PageRendering/PageRenderingPipeline.cs`) —
  `DescribeStableToken`, the shared exception-chain walk and token check `DescribeFailure` delegates to, and
  `FitDpi` and `RenderedPage`, which `Render` uses to fit the DPI. See
  *PdfPageRenderingExtractor Design*, which describes the pipeline.
- **System.Numerics.Tensors** (OTS, transitive) — used internally by CanvasNet's pixel processing and
  shipped through CanvasNet; this unit names no type from it. See *System.Numerics.Tensors* under the
  OTS integration design.

### Callers

`PowerPointPageRenderingExtractor`, per slide during an extraction, during its slide-count lookup,
once during its self-test, and (through the pipeline) once per render fault to describe it. Nothing
outside this package calls it.
