## PdfKit.CJK

### Purpose

`DemaConsulting.PdfKit.CJK` is the add-on that gives `PdfKit.Core` the predefined Chinese, Japanese, and Korean
CMaps PDF lists for CID-keyed fonts, and the CID to Unicode maps of the Adobe-Japan1, Adobe-GB1, Adobe-CNS1,
Adobe-Korea1, and Adobe-KR character collections. A CJK PDF often draws its text with a CID font that names a
predefined CMap (such as `UniJIS-UCS2-H`) and carries no ToUnicode map; without these resources such text has no
Unicode value and would be missing from `content.md`. It was chosen because it is the CJK companion of
`PdfKit.Core`, published with it by the same maintainer, is fully managed with no dependency beyond `PdfKit.Core`, and
ships real `net10.0` and `net11.0` assets.

### Features Used

- `PdfKitCjk.Register()`, which registers the package's CMap provider with `PdfKit.Core`. PdfKit documents a repeated
  registration as harmless.

Nothing else of the package is called: once the provider is registered, `PdfKit.Core`'s text extraction (and through
it `PdfKit.Layout`'s analysis) decodes a predefined-CMap CID font without further involvement from DocDown.

### Integration Pattern

`PdfKit.CJK` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.Pdf` package.
`PdfDocumentExtractor` calls `PdfKitCjk.Register()` at the start of every extraction and of its parse self-test,
before any page is read. `PdfKit.Core` would otherwise try to load the assembly by reflection the first time it
needs a predefined CMap; the explicit call keeps the CMaps available in a trimmed, single-file, or ahead-of-time
compiled host, where an assembly nothing references statically can be dropped.

**Versioning.** A plain (minimum) version, kept at the same version as `PdfKit.Core`, its only dependency, so every
restore sees a single `PdfKit.Core` version (see the project file). No exact pin is used.

**Containment as a risk control.** `PdfKit.CJK` types appear only in `PdfDocumentExtractor.cs` and in no public
signature; the reflection test that guards `PdfKit.Core` covers it.

**Native assets.** None. The CMap data is carried inside the managed assembly, which makes the shipped tool package
noticeably larger. The inspection of the shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`), which
carries it, checks nothing is under `runtimes/` and that the assembly is present.

**Rendering is out of scope.** `DemaConsulting.DocDown.Pdf.Rendering` neither references nor registers `PdfKit.CJK`.
How a predefined-CMap font renders in a page image is outside this item's scope: no DocDown requirement covers it,
no DocDown test verifies it, and DocDown does not rely on it.

### Licensing

`PdfKit.CJK` is published by DEMA Consulting (<https://github.com/demaconsulting/PdfKit>), and its concluded license is
`MIT AND BSD-3-Clause`. Its code is MIT. The CMap and ToUnicode mapping data it embeds comes from Adobe's open source
CMap and PDF mapping resources, which are BSD-3-Clause (`licenses/thirdparty/adobe-cmap-resources/LICENSE.md` and
`licenses/thirdparty/adobe-mapping-resources-pdf/LICENSE.txt`). Both licenses are permissive and require only that
the notices travel with the package.
