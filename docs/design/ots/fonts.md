## Fonts

### Purpose

`DemaConsulting.Fonts` and its six data packages — `DemaConsulting.Fonts.Liberation`, `.Montserrat`, `.NotoSans`,
`.NotoMath`, `.NotoSymbols`, and `.NotoEmoji` — are the DEMA Consulting font foundation that `CanvasNet` draws all of
its text with. The core package holds no font data: it describes font faces, selects them (by family and weight, with
the CSS nearest-weight matching rules, and a deterministic fallback chain), the face that draws a character, and the
resolution of a family list, and can find the fonts installed on the machine. The data packages embed the fonts
themselves — Liberation, Montserrat, Noto Sans (Regular, Bold, Italic, and Bold Italic), Noto Sans Math, Noto Sans
Symbols, Noto Sans Symbols 2, and Noto Emoji — each with its license text and provenance document. No DocDown project
references any of them directly and no DocDown code names any of their types: they ship transitively with every DocDown
package that references `CanvasNet` — `DemaConsulting.DocDown.Pdf`, `DemaConsulting.DocDown.Pdf.Rendering`,
`DemaConsulting.DocDown.PowerPoint.Rendering`, and `DemaConsulting.DocDown.Visio.Rendering` — and with the
`DemaConsulting.DocDown.Tool` package, which bundles those libraries and their dependencies. The seven packages are
recorded as **one** OTS item because they are one component by design: the data packages are of no use without the core
package, `CanvasNet` declares all seven together, and they are versioned and verified together. `CanvasNet` bundles no
font itself: the fonts come from these packages, which is what they cost in the dependency graph and not a change in
what DocDown does.

### Features Used

None, directly. Through `CanvasNet`, the rasterized PDF pages, PowerPoint slides, and Visio drawings draw their text
with these fonts: the standard PDF fonts (Helvetica, Times, Courier, and their relatives) and the fonts a document
names but does not embed are drawn with the Liberation faces of the same design, and a character that the first face
does not have is drawn from the next face of a fixed chain — Liberation, Noto Sans, Noto Sans Math, Noto Sans Symbols,
Noto Sans Symbols 2, and Noto Emoji, in that order, with Montserrat as the last fallback stage — so a mathematical,
symbol, or emoji character shows as a glyph and not as an empty box. Since `CanvasNet` 0.4.2 the text of an SVG, a
Vega-Lite chart, or a Mermaid diagram selects its face by weight, so bold and italic text is drawn with the bold and
italic faces (Noto Sans now has all four) and not with a regular face. The chain depends only on the packages, never on
the machine. `CanvasNet` also matches the name of a font that a document names but does not embed against the fonts
installed on the machine, through the system-font catalog of the core package; fonts that the document embeds are used
as they are.

DocDown never selects a font and never asks `CanvasNet` for one. What DocDown relies on is that the dependency
resolves and loads wherever `CanvasNet` does, that its fonts draw the text of a rasterized page, and that a rendered
page does not depend on the fonts installed on the machine that renders it. The rendered pages are images that DocDown
writes and describes; they are never compared with a document's own fonts.

### Integration Pattern

None of the seven packages is referenced by a DocDown project; NuGet resolves them through `CanvasNet`'s own
dependencies, at the versions `CanvasNet` declares. They are deliberately not referenced here: DocDown does not use
them, and `CanvasNet` declares the versions it was built against, so the `CanvasNet` version decides them. The licenses
are concluded in each package that ships them (`SbomMarkConclude` items guarded by the declared license, reviewed
2026-12-25), so a version that stops declaring that license is reviewed again.

**Build integration.** The packages add nothing to a consuming build.

**Containment as a risk control.** No DocDown code names a Fonts type, so nothing can leak onto a public surface, and
DocDown never supplies a font name or a font file to `CanvasNet` beyond what a document itself names or embeds.

**Shared state.** `CanvasNet` parses each bundled font once into a process-wide cache that is bounded, thread-safe, and
least-recently-used; this is the one shared mutable state of the rendering path, and the concurrent-render tests of the
rendering packages are its regression guard (see *CanvasNet*).

**Native assets.** None. The packages ship managed assemblies that embed the font files as resources, no `runtimes/`
folder, and the core package depends on nothing. A library's own build output does not contain its NuGet dependencies,
so the evidence is the inspection of the shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`), which
carries `DemaConsulting.Fonts.dll` and the six data assemblies in each framework folder and is checked to carry nothing
under `runtimes/`.

### Licensing

`DemaConsulting.Fonts` is published by DEMA Consulting under the MIT license, which its package declares, and holds no
font data, so its concluded license is MIT. The data packages each declare the license of the fonts they embed and carry
that license text (`licenses/thirdparty/OFL.txt`) and a provenance document: `DemaConsulting.Fonts.Liberation` declares
`OFL-1.1-RFN` — the Liberation fonts under the SIL Open Font License 1.1 with the Reserved Font Name "Liberation" — and
the four Noto packages and the Montserrat package declare `OFL-1.1-no-RFN` — the Noto and Montserrat fonts under the SIL
Open Font License 1.1 without a Reserved Font Name. With the MIT wrapper code of each package, the concluded licenses
are `MIT AND OFL-1.1-RFN` for Liberation and `MIT AND OFL-1.1-no-RFN` for each Noto package and for Montserrat, as the
packages' own SBOMs conclude and as `CanvasNet` and PrintMark conclude them. OFL-1.1 is a weak copyleft license scoped
to the fonts: they may be bundled, embedded, and redistributed with any software, including software under another
license, provided that their copyright notice and license travel with them, that they are not sold on their own, and
that a modified font stays under OFL-1.1 and does not use a Reserved
Font Name. DocDown ships the fonts unmodified, inside the data packages, so it meets these conditions by shipping the
packages as published; the license text and the SBOM entries travel with every DocDown package that depends on them, and
the SBOM of the tool package lists them with their reviewed concluded licenses.
