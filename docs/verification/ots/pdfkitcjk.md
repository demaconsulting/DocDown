## PdfKit.CJK Verification

This document provides the verification evidence for the PdfKit.CJK OTS software item. Requirements for this OTS
item are defined in the PdfKit.CJK OTS Software Requirements document.

### Required Functionality

PdfKit.CJK supplies `PdfKit.Core` with the predefined CJK CMaps and the CID to Unicode maps of the Adobe CJK
character collections. Once registered, it must let PdfKit read the text of a CID-keyed font that names a predefined
CJK CMap and carries no ToUnicode map, and it must ship as a managed assembly with no native asset.

### Verification Approach

**PdfKit.CJK is verified by the DocDown tests that extract text through it, in the `DemaConsulting.DocDown.Pdf` test
suite.** The fixture is built at test time with PdfKit's writer: a page whose Japanese line is drawn with a `Type0`
font over a `CIDFontType0` descendant of the Adobe-Japan1 collection, encoded with the predefined CMap
`UniJIS-UCS2-H`, with no embedded font program and no ToUnicode map. Only the CMap and the collection's CID to
Unicode map can turn its codes into text, so text in the output is direct evidence of the registered resources. No
OTS-specific test is written. The no-native-asset property is evidenced by the inspection of the shipped tool package
(`DocDownTool_Package_CarriesNoNativeAssets`, FileAssert, `packages` tag), which asserts the assembly is present and
nothing is under `runtimes/`.

### Test Environment

The evidence is produced by the standard `DemaConsulting.DocDown.Pdf` test run: xUnit v3 under the .NET SDK,
targeting net10.0 and net11.0, across the CI operating-system matrix, with every fixture generated at test time.

### Test Scenarios

#### Managed CMap provider

**Tests**: `PdfDocumentExtractor_ExtractAsync_CjkPredefinedCMapFont_ExtractsText`,
`DocDownTool_Package_CarriesNoNativeAssets`

The first proves a full extraction, which registers the provider, reads the Japanese text; the second proves the
shipped tool package carries the assembly and no native asset. Evidence for `DocDown-OTS-PdfKitCjk`.

#### Predefined CJK CMaps decode a font without a ToUnicode map

**Tests**: `PdfDocumentExtractor_ExtractAsync_CjkPredefinedCMapFont_ExtractsText`,
`DocDownPdf_Extract_CjkPredefinedCMapText_ExtractsText`

The Japanese line reaches the content at the unit level and `content.md` at the system level, with no replacement
character and no note, so every glyph was given its Unicode text. Evidence for
`DocDown-OTS-PdfKitCjk-PredefinedCMaps`.
