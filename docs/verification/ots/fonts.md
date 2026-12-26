## Fonts Verification

This document provides the verification evidence for the Fonts OTS software item (`DemaConsulting.Fonts` and the data
packages `DemaConsulting.Fonts.Liberation`, `.Montserrat`, `.NotoSans`, `.NotoMath`, `.NotoSymbols`, and `.NotoEmoji`).
Requirements for this OTS item are defined in the Fonts OTS Software Requirements document.

### Required Functionality

The Fonts packages are the font foundation CanvasNet draws all of its text with. No DocDown code calls them, and DocDown
never selects a font; DocDown relies only on them resolving and loading wherever CanvasNet does, on their fonts inking
the text of a rasterized page without any font installed on the machine, on them shipping as managed assemblies with no
native asset, and on them carrying the font licenses that the SBOM of each package concludes.

### Verification Approach

**Fonts is verified by the DocDown tests that render text through CanvasNet, and by the inspection of the shipped tool
package.** There is no direct call site, so the functional evidence is that every CanvasNet path DocDown uses runs and
produces a valid page image with the dependencies resolved, and that one page that names a standard font without
embedding it is inked where its text was placed and nowhere else. That test reads the rendered pixels back, so a
renderer that drew no glyphs (a missing font assembly, or a font that failed to load) fails it. The packaging evidence
is a check over the packed tool package, which carries the seven assemblies in each framework folder, and over its SBOM,
which lists the packages with the license conclusions reviewed in this repository. The behavior of the packages
themselves (font selection, glyph fallback, coverage) is verified by the Fonts and CanvasNet repositories. No
OTS-specific test is written.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering` test runs — xUnit v3 under
the .NET SDK, targeting net10.0 and net11.0, across the CI operating-system matrix — and by the FileAssert package and
SBOM checks run against the packed tool package. The rendered text does not depend on the machine's fonts, so the
results are the same on every operating system of the matrix.

### Test Scenarios

#### CanvasNet runs with the dependencies resolved and draws text from them

**Tests**: `PageRenderer_Render_StandardFontText_DrawsGlyphsFromBundledFonts`,
`DocDownPdfRendering_Render_GeneratedPdf_ProducesValidPngPages`,
`SlideRenderer_Render_SingleSlide_ReturnsValidPng`,
`DocDownPowerPointRendering_Render_ProbePresentation_ProducesValidPngPages`,
`DocDownVisioRendering_Render_ProbeDrawing_ProducesValidPngPages`

The first renders an A4 page with two lines of Helvetica text, which the PDF does not embed, at 72 DPI and counts the
dark pixels: there are more than 200 where the text lines are and none in the lower half of the page. The others render
a page, a slide, or a drawing through CanvasNet with the dependencies resolved and check for a valid page image of the
expected size. Evidence for `DocDown-OTS-Fonts`.

#### The shipped package carries them and no native asset

**Test**: `DocDownTool_Package_CarriesNoNativeAssets` (FileAssert, `packages` tag)

Checks the packed tool package carries `DemaConsulting.Fonts.dll` and the six data assemblies
(`DemaConsulting.Fonts.Liberation.dll`, `.Montserrat.dll`, `.NotoSans.dll`, `.NotoMath.dll`, `.NotoSymbols.dll`, and
`.NotoEmoji.dll`) in each framework folder and nothing under `runtimes/`. Evidence for `DocDown-OTS-Fonts`.

#### The SBOM concludes the font licenses

**Test**: `DocDownTool_Package_SbomConcludesFontLicenses` (FileAssert, `sbommark` tag)

Checks the CycloneDX SBOM embedded in the packed tool package lists the six data packages by name, lists the core
`DemaConsulting.Fonts` package by its exact component name with its declared and its reviewed concluded license MIT
(so a data package whose name starts with the same text cannot satisfy it), lists the `DemaConsulting.Fonts.Montserrat`
component with its declared `OFL-1.1-no-RFN` and its reviewed concluded MIT and `OFL-1.1-no-RFN` (so another package
that carries the same license ids cannot satisfy it), and carries the concluded licenses
`OFL-1.1-RFN` (Liberation) and `OFL-1.1-no-RFN` (the Noto and Montserrat packages). A package that no longer declares
the reviewed license is not concluded by the pack, which reports SBM3049 instead, so a changed license is not silently
carried. Evidence for `DocDown-OTS-Fonts`.
