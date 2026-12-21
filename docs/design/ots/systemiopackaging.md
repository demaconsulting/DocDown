## System.IO.Packaging

### Purpose

`System.IO.Packaging` is the OPC (Open Packaging Conventions) container reader — the Zip-based
package format that Office documents physically are. `DemaConsulting.DocDown.Office` uses it in two ways. The Visio
backend calls it **directly**, opening a `.vsdx` with `Package.Open` and resolving each part it needs
by relationship, because the Open XML SDK does not read Visio drawings. `OfficePackageGuard` also calls it
**directly**, to measure every part of a Word, Excel, or PowerPoint package before the SDK loads it. The Word, Excel and
PowerPoint backends reach the same library **transitively** through the SDK, which projects a
strongly-typed DOM on top of the parts it exposes.

It is a separate OTS item from `DocumentFormat.OpenXml` because it is genuinely
independently-sourced: it is shipped as part of the .NET runtime component family with its own
versioning rather than as an implementation split of the
SDK. See the *DocumentFormat.OpenXml* OTS design for the sibling item that includes the SDK and
its `Framework` companion, and the rule (one OTS item per independently-sourced component) that
draws the boundary between the two.

### Features Used

Named directly by `VisioPackageReader` and `VisioImageReader`:

- `Package.Open(Stream, FileMode.Open, FileAccess.Read)` to open a `.vsdx` read-only
- `PackagePart` content type, URI, and stream access to read the pages and masters parts
- The `PackageRelationship` graph to locate each part from the package root and to resolve a
  page's image references

Named directly by `OfficePackageGuard`:

- `Package.Open(Stream, FileMode.Open, FileAccess.Read)` and `Package.GetParts()` to list every part of a
  Word, Excel, or PowerPoint package, and `PackagePart.GetStream(FileMode.Open, FileAccess.Read)` to stream each
  part through a measuring `XmlReader` without building a tree
- `Package.GetRelationshipsByType` and `PackUriHelper.ResolvePartUri` / `ComparePartUri` to identify the
  package's main part
- `PackagePart.GetRelationships`, `Package.PartExists`, and, on a copy opened with
  `Package.Open(Stream, FileMode.Open, FileAccess.ReadWrite)`, `DeleteRelationship`, to remove a relationship that
  names a part the package does not contain before the SDK sees it

The guard does not use `System.IO.Packaging` to empty a part it sets aside: the package's update mode loads a whole
entry into memory before replacing it, which an oversized part must never cost, so that copy is written entry by
entry with the runtime's own `System.IO.Compression`, which the guard also uses to read every raw Zip entry when it
looks for a DTD and counts decompressed sizes.

Reached transitively through the SDK for the other three formats:

- The Zip-based `Package` container that fronts the `.docx` file — opened read-only through the
  SDK's `WordprocessingDocument.Open`, which composes with `Package.Open`
- The `PackagePart` surface behind each `HeaderPart`, `FooterPart`, `ImagePart`,
  `NumberingDefinitionsPart`, `FootnotesPart`, and `WordprocessingCommentsPart` — content type,
  URI, and stream access
- The `PackageRelationship` graph that resolves an `r:embed` id to an image part (through the
  SDK's `OpenXmlPartContainer.GetPartById`) and enumerates each section's `w:sectPr` header and
  footer references

`InnerXml` is never materialized above this layer; each part is read as a stream and parsed by
the SDK on the way to the strongly-typed DOM, so `System.IO.Packaging`'s streaming access is what
keeps memory scaling with the document rather than with a serialized copy of it.

### Integration Pattern

**Direct runtime dependency.** `DemaConsulting.DocDown.Office` declares `System.IO.Packaging` as an explicit
package reference because its own source names the type. It would also arrive transitively through
`DocumentFormat.OpenXml` → `DocumentFormat.OpenXml.Framework` → `System.IO.Packaging`, but a library
whose code calls an API declares that API rather than inheriting it by accident.

**Version resolution.** The Office project declares a single `PackageReference` for every target framework, kept current
by Dependabot. See `src/DemaConsulting.DocDown.Office/DemaConsulting.DocDown.Office.csproj` for the current version.

**Native assets.** None. The Office package's build output contains no `runtimes/` folder and no
native binary of any origin; `System.IO.Packaging` is a fully managed component in every
resolution.

**Licensing.** MIT (Microsoft, .NET runtime family), compatible with this repository's MIT
license.

**Evidence.** The direct container behavior is exercised by the Visio package-reader tests, which
call into the packaging API through `VisioPackageReader` with no SDK involved:
`VisioPackageReader_Read_WashSystem_SurfacesPageName` and
`VisioPackageReader_Read_TwoPages_ReturnsPagesInOrder` both require the container to open and its
parts and relationships to resolve. `DocDownWord_Extract_GeneratedDocx_ProducesContractLayout` adds
transitive end-to-end proof through the SDK path. There is no dedicated OTS test project, and
coverage is not overclaimed: nothing beyond these read paths is asserted about
`System.IO.Packaging` itself.
