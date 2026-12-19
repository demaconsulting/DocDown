## SbomMark

### Purpose

SbomMark (`DemaConsulting.SbomMark.MSBuild` and `DemaConsulting.SbomMark.Tool`) is chosen to give every DocDown NuGet
package its software bill of materials (SBOM): a CycloneDX 1.6 and an SPDX 2.3 document that describe the package, the
components it ships, and its files. Consumers can use them to inventory the dependencies of a package and to match them
against vulnerability and license data.

### Features Used

- Generation of the SBOMs during `dotnet pack`, embedded in each package at
  `_manifest/cyclonedx_1.6/manifest.cdx.json` and `_manifest/spdx_2.3/manifest.spdx.json`, one SBOM per package
  covering both target frameworks
- Pack-time conformance evaluation (`SbomMarkConformance`) against the NTIA 2021 minimum elements
- Reviewed license conclusions (`SbomMarkConclude` items) for the shipped third-party packages
- Published bundled projects (`SbomMarkPublishedProjects`) for the tool package
- Package verification (`sbommark verify`), which compares every file of a package with the files its SBOMs list and
  ensures that the SPDX and the CycloneDX SBOM agree
- Conformance checking of the CycloneDX and the SPDX SBOM of a package (`sbommark check --profile ntia-2021`, and
  `bsi-tr-03183-2` for information)
- Extraction of the SPDX SBOM of a package as a standalone file (`sbommark extract --format spdx`) for its
  conformance check
- The dependency report (`sbommark report`) included in the build notes
- Built-in self-validation suite (`--validate`)

### Integration Pattern

The MSBuild extension is a build-time package reference (`PrivateAssets="all"`) of each of the seven packable
projects, so it never becomes a dependency of a DocDown package. Like ApiMark it contributes no assembly to a package,
but its output ships: the SBOMs are part of every package. The projects set no SBOM identity or supplier properties:
the identity comes from the nuspec of each package and the supplier defaults to the package authors. Each project
sets `SbomMarkConformance` to `ntia-2021`, so that `dotnet pack` evaluates the same profile as the CI gate.

Each project lists, as `SbomMarkConclude` items, the reviewed concluded license of every third-party package in its
own restore graph, and only those: an item for a package outside the graph is a warning that the projects'
`TreatWarningsAsErrors` would turn into a failed pack. A review covers the pinned major version but not the
pre-releases of the next major version (for a pre-1.0 package, the pinned minor and its pre-releases) and records the
declared license it was based on, so a dependency update within the range keeps the conclusion and a changed declared
license withdraws it. The two warnings a routine update can raise, a version outside the reviewed range and a changed
declared license, are kept as warnings with `WarningsNotAsErrors`, so a dependency bump stays a visible warning in its
pull request rather than a failed build.
The project files are the source of the conclusions and their reasons.

The six libraries reference each other as ordinary NuGet dependencies, so their SBOMs need no further setting. The
`DemaConsulting.DocDown.Tool` package bundles all six libraries; it lists them in `SbomMarkPublishedProjects`, so that
each keeps its NuGet package identity and its own license in the tool's SBOM.

The `sbommark` command is also consumed as a dotnet tool restored from `.config/dotnet-tools.json`. The CI build job
runs `dotnet sbommark --validate --results artifacts/sbommark-self-validation-{os}.trx` before the build. After
`dotnet pack` it loops over the packages in `packages/*.nupkg` and, for each one, runs three commands:
`dotnet sbommark verify <package>`, which compares the package with its SBOMs and ensures that the SPDX and the
CycloneDX SBOM agree; `dotnet sbommark check <package> --profile ntia-2021`, which evaluates the CycloneDX SBOM of the
package; and `dotnet sbommark extract <package> --format spdx`, which writes the SPDX SBOM of the package as a
standalone file in a temporary folder (adding only the package hash and a new document namespace). After the loop it
asserts that there is one SPDX file per package and runs `dotnet sbommark check <file> --profile ntia-2021` on each,
which evaluates the SPDX SBOM. Every one of these commands fails the build on any finding. A further informational
step runs `dotnet sbommark check <package> --profile bsi-tr-03183-2` for each package and never fails the job. The
build job then runs
`dotnet fileassert --results artifacts/fileassert-sbommark-{os}.trx sbommark`, which asserts that every package
contains both SBOMs. The build-docs job downloads the packages of the Windows build and runs `dotnet sbommark report` on
the tool package, grouped by license and including transitive dependencies, writing `docs/build_notes/generated/sbom.md`
for the build notes. Each invocation is a single process call with no persistent state.
