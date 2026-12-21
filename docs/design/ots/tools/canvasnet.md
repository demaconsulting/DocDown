## CanvasNet Tool

This document describes the integration and usage design for the `CanvasNet` tool OTS software item. The
CanvasNet libraries shipped by the rendering packages are separate runtime OTS items.

### Purpose

The CanvasNet tool (`DemaConsulting.CanvasNet.Tool`) draws diagrams and images for the documentation. It renders
the diagram blocks of the Markdown documents during the Pandoc conversion and draws the README hero image.

### Features Used

- Pandoc filter: `docs/filters/canvasnet.lua` starts `canvasnet pandoc-filter` once per document to render
  diagram blocks into the HTML. The filter starts the tool only for a document with a block or local picture the
  tool draws, or with TeX math, which it converts to MathML for the tool to draw unless the document's metadata sets
  `canvasnet-math: false`; the documentation currently contains no TeX math. The filter is written by the tool
  itself (`canvasnet pandoc-filter --write-shim docs/filters/canvasnet.lua`), is never edited by hand, and is
  written again whenever the tool's pin changes
- Rendering: `docs/images/render-hero.ps1` renders `docs/images/hero.svg` to PNG
- Image comparison: `docs/images/render-hero.ps1` compares the committed PNG with a fresh drawing
- Built-in self-validation suite (`--validate`)

### Integration Pattern

The CanvasNet tool is consumed as a dotnet tool restored from the tool manifest. Every document definition
lists `docs/filters/canvasnet.lua` as a Pandoc filter, so each Pandoc step of the build-docs job uses it. The
build-docs job runs `dotnet canvasnet --validate --results artifacts/canvasnet-self-validation.trx` before
the first document is compiled and stores the results as OTS evidence.
