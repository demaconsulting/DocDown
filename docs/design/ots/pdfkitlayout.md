## PdfKit.Layout

### Purpose

`DemaConsulting.PdfKit.Layout` is the managed layout analysis `DemaConsulting.DocDown.Pdf`'s text extractor renders
page text from. It groups a page's positioned letters into words, lines, and blocks and orders the blocks as a reader
would read them — from the document's tagged structure when that structure is usable, and from the page geometry
otherwise — and it carries the heading levels a tagged document declares through to the blocks. It was chosen because
it is the layout companion of `PdfKit.Core`, is fully managed with no dependency beyond `PdfKit.Core`, ships real
`net10.0` and `net11.0` assets, and is MIT licensed.

### Features Used

- `PdfLayoutAnalyzer.Analyze(PdfDocument, PdfLayoutOptions?, CancellationToken)`
- `PdfLayoutOptions` with `PageIndexes`, `RegionDetection` (`Tagged`), `HonorArtifacts` (`false`),
  `IncludeImages` (`false`), and `Text`: a `PdfTextExtractionOptions` (from `PdfKit.Core`) with `HiddenText`
  (`Include`) and `AnnotationAppearances` (`None`), every other text option at its default, so no Unicode
  normalization or ligature expansion
- `PdfLayoutDocument.Pages`; `PdfLayoutPage.PageIndex`, `Blocks`, `Decorations`, and `IsTruncated` (a page whose
  letters the analysis cut short at its 250 000-letter bound or a limit of `PdfKit.Core`'s text extraction, which
  `PdfTextExtractor` names in a plain note)
- `PdfLayoutBlock.Text`, `HeadingLevel`, and `StructureType`; `PdfLayoutDecoration.Kind` and `Text`

The options are pinned explicitly so that DocDown's content contract is stated in DocDown's code rather than inherited
from a library default: hidden text and `/Artifact` content stay in the body and header, footer, and page-number
decorations are still written to the page, as before. Font-statistics headings are not used, so an untagged page
never gains a heading.

### Integration Pattern

`PdfKit.Layout` is referenced as a real runtime dependency of the `DemaConsulting.DocDown.Pdf` package. It is called
once per extraction, over the selected pages of the already-open `PdfKit.Core` document, inside
`PdfTextExtractor`. It holds no state between calls.

**Version pinning.** Pinned to the same exact version as `PdfKit.Core` (see the project file), for the same reason.

**Containment as a risk control.** `PdfKit.Layout` types appear only in `PdfTextExtractor.cs` and in no public
signature; the same reflection test that guards `PdfKit.Core` covers it.

**Native assets.** None. `PdfKit.Layout` is fully managed, and its only dependency is `PdfKit.Core`. The inspection of
the shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`), which carries it, checks nothing is under
`runtimes/`.

### Licensing

`PdfKit.Layout` is MIT, published by DEMA Consulting (<https://github.com/demaconsulting/PdfKit>) — the same license
and maintainer as `PdfKit.Core`.
