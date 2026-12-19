## SbomMark Verification

This document provides the verification evidence for the SbomMark OTS software item. Requirements for this OTS item
are defined in the SbomMark OTS Software Requirements document.

### Required Functionality

SbomMark embeds a CycloneDX 1.6 and an SPDX 2.3 SBOM in every DocDown package during `dotnet pack`. Its `sbommark`
command verifies that the SBOMs describe the files of each package and agree with each other, checks the CycloneDX and
the SPDX SBOM of each package against a conformance profile, and reports the components that the tool package ships.

### Verification Approach

SbomMark is verified by three complementary layers of evidence. First, the CI build job runs
`dotnet sbommark --validate --results artifacts/sbommark-self-validation-{os}.trx`, exercising SbomMark's built-in
self-validation suite and recording the results for ReqStream.

Second, after `dotnet pack` the CI build job loops over the packages in `packages/*.nupkg` and, for each package it
just built, runs `dotnet sbommark verify <package>` and `dotnet sbommark check <package> --profile ntia-2021`. `verify`
compares the files of the package with the files its SBOMs list and ensures that the SPDX and the CycloneDX SBOM agree.
`check` evaluates the CycloneDX SBOM of the package against the profile. The job also runs
`dotnet sbommark extract <package> --format spdx`, which writes the SPDX SBOM of the package as a standalone file,
asserts that there is one such file per package, and runs `dotnet sbommark check <file> --profile ntia-2021` on each,
so the SPDX SBOM is checked against the profile on its own. Every command exits with an error on any finding, so a
package whose SBOMs do not match its files or each other, or whose CycloneDX or SPDX SBOM lacks an NTIA 2021 minimum
element, fails the build. An informational step also runs `dotnet sbommark check <package> --profile bsi-tr-03183-2`
for each package; it reports the BSI TR-03183-2 status and never fails the job.

Third, the CI build job runs `dotnet fileassert --results artifacts/fileassert-sbommark-{os}.trx sbommark`, which
asserts that every package the release publishes is present and contains exactly one CycloneDX 1.6 and one SPDX 2.3
SBOM at their standard paths. The build-docs job's dependency report, checked by the build-notes FileAssert tests,
adds pipeline evidence that `sbommark report` reads the tool package.

### Test Scenarios

#### SbomMarkTool_GenerateBothFormats

**Scenario**: SbomMark self-validation generates the SBOMs of a package.

**Expected**: Writes both a CycloneDX and an SPDX document, and both load.

**Requirement coverage**: `DocDown-OTS-SbomMark-Generate`.

#### SbomMark_PackageSboms

**Scenario**: After `dotnet pack`, FileAssert checks the entries of every DocDown package in `packages/`.

**Expected**: Every package the release publishes is present, and each contains one
`_manifest/cyclonedx_1.6/manifest.cdx.json` entry that names CycloneDX and one `_manifest/spdx_2.3/manifest.spdx.json`
entry that names SPDX-2.3, and none carries the SPDX 2.2 manifest of the replaced generator.

**Requirement coverage**: `DocDown-OTS-SbomMark-Embed`.

#### SbomMarkTool_VerifyPackage

**Scenario**: SbomMark self-validation verifies a package against its embedded SBOMs.

**Expected**: Reports that the package matches its SBOMs, and fails after the package is changed.

**Requirement coverage**: `DocDown-OTS-SbomMark-Verify`.

#### SbomMarkTool_VerifyDetectsModifiedFile

**Scenario**: SbomMark self-validation verifies a package in which a file listed in its SBOMs was modified.

**Expected**: `verify` reports the modified file and exits with an error.

**Requirement coverage**: `DocDown-OTS-SbomMark-Verify`.

#### SbomMarkTool_VerifyDetectsRemovedFile

**Scenario**: SbomMark self-validation verifies a package from which a file listed in its SBOMs was removed.

**Expected**: `verify` reports the missing file and exits with an error.

**Requirement coverage**: `DocDown-OTS-SbomMark-Verify`.

#### SbomMarkTool_CheckFailsOnFinding

**Scenario**: SbomMark self-validation checks an SBOM against a license policy that denies the license of the package.

**Expected**: `check` reports the finding and exits with 1, so a check with a finding fails its CI step.

**Requirement coverage**: `DocDown-OTS-SbomMark-Check`.

#### SbomMarkTool_CheckPassesCleanDocument

**Scenario**: SbomMark self-validation checks an SBOM that has no finding.

**Expected**: `check` reports no finding and exits with 0, so a conforming package passes its CI step.

**Requirement coverage**: `DocDown-OTS-SbomMark-Check`.

#### SbomMarkTool_ReportDependencies

**Scenario**: SbomMark self-validation writes the dependency report of a package.

**Expected**: The report names the dependency of the package.

**Requirement coverage**: `DocDown-OTS-SbomMark-Report`.

### Requirements Coverage

- **`DocDown-OTS-SbomMark-Generate`**: SbomMarkTool_GenerateBothFormats
- **`DocDown-OTS-SbomMark-Embed`**: SbomMark_PackageSboms
- **`DocDown-OTS-SbomMark-Verify`**: SbomMarkTool_VerifyPackage, SbomMarkTool_VerifyDetectsModifiedFile,
  SbomMarkTool_VerifyDetectsRemovedFile
- **`DocDown-OTS-SbomMark-Check`**: SbomMarkTool_CheckFailsOnFinding, SbomMarkTool_CheckPassesCleanDocument
- **`DocDown-OTS-SbomMark-Report`**: SbomMarkTool_ReportDependencies
