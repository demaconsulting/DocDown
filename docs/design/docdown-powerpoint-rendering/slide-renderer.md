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

- **`Render(byte[] pptx, int slideIndexZeroBased, int dpi)`** — opens a `PptxDocument` over the supplied bytes, reads
  `SlideSize` (EMUs) and passes it in inches with the requested DPI and `Surface.MaxDimension` (8,192) to the shared
  pipeline's `FitDpi`, which returns the requested DPI or, for a slide that would otherwise be wider or taller than the
  surface limit, the largest whole DPI that fits (13.33 inches at 1200 DPI would be 16,000 pixels). It then renders the
  requested slide at that DPI through `PptxDocument.Render(int slideIndex, float dpi, PptxRenderOptions options)`, which
  reads the slide's size in EMUs, scales by `dpi / 96`, and rounds to the nearest pixel, preserving the slide's aspect
  ratio. The resulting `Surface` is encoded to PNG bytes with `PngCodec.Save`, and a `RenderedPage` of the PNG bytes,
  the DPI used, and the omissions is returned. The options leave CanvasNet.Pptx in its default tolerant mode, in which
  an element it cannot draw (an unsupported feature or malformed data) is left out and the rest of the slide is drawn,
  and set `OnElementSkipped` to a callback that adds `DescribeOmission` of each report's exception to a list owned by
  this call; the report whose `Feature` is `pptx-svg-picture-fallback` (a picture drawn from its raster fallback) is
  ignored, because that picture is still drawn. Rejects a null document up front. Any fault that costs the whole slide
  during open, render, or encode surfaces as a thrown exception the caller isolates per slide. The slide's graphics are
  drawn by the rasterizer with its default options: a picture that carries an SVG is drawn from that SVG through
  CanvasNet.Svg, even when its `a:blip` also names a raster fallback (as PowerPoint writes an inserted SVG), so the
  slide shows the vector picture the author inserted; a picture without an SVG is drawn from its raster image; and a
  native chart from the values cached in its chart part, through CanvasNet.Charts.
- **`GetSlideCount(byte[] pptx)`** — opens a `PptxDocument` over the supplied bytes and returns its
  `SlideCount`. Rejects a null document up front.
- **`DescribeFailure(Exception exception)`** — describes a fault `Render` threw by a fixed phrase for one of the
  rasterizer's own exception types, anywhere in the exception chain, outermost first:
  `PptxUnsupportedFeatureException` (an unsupported slide construct) reads `the renderer does not support an element
  on the slide`, and `ChartUnsupportedFeatureException` (an unsupported chart) reads `the renderer does not support a
  chart on the slide`. Returns `{phrase} ({ExceptionTypeName})`, such as
  `the renderer does not support an element on the slide (PptxUnsupportedFeatureException)`, or `null` for any other
  type, including CanvasNet's shared image exceptions, which the shared pipeline describes itself. No message,
  `Feature` token, or code the exception carries is ever read: CanvasNet.Pptx's messages quote document values (a
  preset name, a graphic-frame URI), and a token can repeat them too. The chain walk is the shared pipeline's
  `DescribeByType`.
- **`DescribeOmission(Exception exception)`** — describes the exception CanvasNet.Pptx reported for a left-out element
  by a fixed phrase for its type, through the same `DescribeByType` walk: `PptxUnsupportedFeatureException` reads
  `the renderer does not support an element on the slide`, `ChartUnsupportedFeatureException` `the renderer does not
  support a chart on the slide`, CanvasNet's `UnsupportedImageFeatureException` `the renderer does not support an
  image on the slide`, and malformed data (`InvalidDataException`, `FormatException`, `EndOfStreamException`,
  `XmlException`) `the renderer could not read an element's data`, each followed by ` ({ExceptionTypeName})`; any
  other type reads `the renderer could not draw an element ({ExceptionTypeName})`. It never returns null, so every
  omission is counted, and it never reads the element's name, the report's `Feature` code, or the message.

### Error Handling

`Render` and `GetSlideCount` deliberately do not catch: they let any fault from opening, rendering, or
encoding propagate so the extractor can isolate it per slide and turn it into a plain note. That includes a slide
whose group shapes nest too deeply, which CanvasNet.Pptx refuses with an `InvalidDataException` rather than exhausting
the stack (see *CanvasNet.Pptx*), so a pathological slide fails as an exception for that slide alone.

### Dependencies

- **CanvasNet.Pptx** (OTS) — `PptxDocument.Open`, `SlideCount`, and `Render`, which rasterize the slide into a
  `Surface`, `SlideSize`, used to fit the DPI, `PptxRenderOptions.OnElementSkipped` and `PptxSkippedElement`, which
  report each left-out element, and the `PptxUnsupportedFeatureException` type. See *CanvasNet.Pptx*
  under the OTS integration design.
- **CanvasNet.Charts** (OTS) — used internally by CanvasNet.Pptx to draw a slide's native charts from
  their cached data; this unit names only its `ChartUnsupportedFeatureException` type, which identifies a chart the
  rasterizer refused. See *CanvasNet.Charts* under the OTS integration design.
- **CanvasNet.Svg** (OTS) — used internally by CanvasNet.Pptx to draw a picture's SVG, in preference
  to its raster fallback; this unit references it only so the dependency resolves, and names no type
  from it. See *CanvasNet.Svg* under the OTS integration design.
- **CanvasNet** (OTS) — `PngCodec.Save`, which encodes the rendered `Surface` to PNG bytes, and
  `Surface.MaxDimension`, the surface limit the DPI is fitted to. See
  *CanvasNet* under the OTS integration design.
- **PageRenderingPipeline** (linked source, `src/Shared/PageRendering/PageRenderingPipeline.cs`) —
  `DescribeByType`, the shared exception-chain walk `DescribeFailure` delegates to, and
  `FitDpi` and `RenderedPage`, which `Render` uses to fit the DPI and to return the omissions. See
  *PdfPageRenderingExtractor Design*, which describes the pipeline.
- **System.Numerics.Tensors** (OTS, transitive) — used internally by CanvasNet's pixel processing and
  shipped through CanvasNet; this unit names no type from it. See *System.Numerics.Tensors* under the
  OTS integration design.
- **FileScope** (OTS, transitive) — shipped through CanvasNet, whose opening of linked files is built on it;
  this unit names no type from it and hands CanvasNet only in-memory bytes, so it never causes a file
  access through it. See *FileScope* under the OTS integration design.
- **Fonts** (OTS, transitive) — the Liberation, Noto, and Montserrat font packages CanvasNet draws the text of a
  rendered slide with, shipped through CanvasNet; this unit names no type from them and never selects a font. See
  *Fonts* under the OTS integration design.

### Callers

`PowerPointPageRenderingExtractor`, per slide during an extraction, during its slide-count lookup,
once during its self-test, and (through the pipeline) once per render fault to describe it. Nothing
outside this package calls it.
