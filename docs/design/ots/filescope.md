## FileScope

### Purpose

`DemaConsulting.FileScope` is the DEMA Consulting library `CanvasNet` depends on for confined file access. No DocDown
project references it directly and no DocDown code names any of its types: it is used only inside `CanvasNet` and
shipped transitively with every DocDown package that references `CanvasNet` — `DemaConsulting.DocDown.Pdf`,
`DemaConsulting.DocDown.Pdf.Rendering`, `DemaConsulting.DocDown.PowerPoint.Rendering`, and
`DemaConsulting.DocDown.Visio.Rendering` — and with the `DemaConsulting.DocDown.Tool` package, which bundles those
libraries and their dependencies. It is recorded as its own OTS item because it is part of what those packages
deliver to consumers. Its license, MIT (see *Licensing*), is the same as this repository's.

### Features Used

None, directly or through `CanvasNet`. Inside `CanvasNet`, only the core assembly's file-access namespace uses it:
the confined opening of files that a document *links to* — the images an SVG links to, the includes of other diagram
sources, and the data files a chart specification names — under a link policy that refuses hard links and fails
closed on network or unknown file systems. The PDF, PowerPoint, Visio, and chart renderers never use it, and the
font handling does not either.

DocDown hands `CanvasNet` only the bytes of a document already in memory and sets no file resolver or file-access
policy, so no DocDown path causes `CanvasNet` to open a file through FileScope. `CanvasNet` can also render a
document from memory through a FileScope resolver; DocDown does not use that API. What DocDown relies on is only that
the dependency resolves and loads wherever `CanvasNet` does.

### Integration Pattern

`DemaConsulting.FileScope` is not referenced by any DocDown project; NuGet resolves it through `CanvasNet`'s own
dependency, at the version `CanvasNet` declares or later. It is deliberately not referenced here: DocDown does not use
it, and `CanvasNet` declares the version it was built against, so the `CanvasNet` version decides it.

**Build integration.** The package carries build targets that add a list of banned file-system APIs to a consuming
project, but only when that project opts in. DocDown does not opt in, so the package has no effect on DocDown's build.

**Containment as a risk control.** No DocDown code names a FileScope type, so nothing can leak onto a public surface,
and because DocDown never supplies a file path to `CanvasNet`, a document cannot make DocDown read another file
through it.

**Native assets.** None. The package ships a managed library, no `runtimes/` folder, and has no dependencies of its
own. A library's own build output does not contain its NuGet dependencies, so the evidence is the inspection of the
shipped tool package (`DocDownTool_Package_CarriesNoNativeAssets`), which carries `DemaConsulting.FileScope.dll` in
each framework folder and is checked to carry nothing under `runtimes/`.

### Licensing

`DemaConsulting.FileScope` is published by DEMA Consulting under the MIT license, which its package declares. The
package contains no third-party code or data, so the concluded license is MIT. The same conclusion appears in the
SBOM that `CanvasNet` embeds.
