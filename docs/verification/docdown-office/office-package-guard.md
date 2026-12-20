## OfficePackageGuard Verification Design

This document describes the unit-level verification strategy for `OfficePackageGuard`, the direct unit of the
Office system that measures a Word, Excel, or PowerPoint package before the Open XML SDK loads it.

### Verification Approach

`OfficePackageGuard` is verified through `OfficePackageGuardTests.cs` in `DemaConsulting.DocDown.Office.Tests`.
Each test builds a `.docx` in code with `TestData/DocxFixtures.cs`, whose deep parts are written as raw XML with
`TestData/OfficePackageEditor.cs` so the exact nesting depth is known, and calls `Prepare` directly. Nothing is
mocked: the guard's only collaborator is `System.IO.Packaging`, a documented dependency, and the tests use the
same library to read back a rewritten part. No Open XML SDK reader is involved, so each test observes exactly
the bytes and notes the guard hands on.

The behavior of the three readers that call the guard, and of the whole system, is verified in the reader,
subsystem, and system verification documents.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: WordprocessingML packages generated at test time, and bytes that are not a package
- **Filesystem**: none; every package is handled in memory
- **Mocking**: none
- **Isolation**: each test builds and prepares its own package

### Acceptance Criteria

Per IEC 62304 §5.5.2, an `OfficePackageGuard` test run passes when:

- an ordinary package, and a package that cannot be opened, come back as the very same bytes with no notes;
- a main part and a secondary part nested exactly 256 levels deep are both kept unchanged;
- a secondary part nested 257 levels deep is replaced by its empty root element in a rewritten copy, reported in
  one note by role and not by part name, and the copy needs no further change;
- a main part nested 257 levels deep raises `InvalidDataException` with an explanation that names the document
  noun and the limit;
- an internal relationship to a missing part is removed from a rewritten copy and counted in one note that names
  no part, while an external relationship is left alone; and
- a package with a DTD in one of its parts is identified, while an ordinary package and bytes that are not a
  package are not.

### Test Scenarios

#### An ordinary package is returned unchanged

**Test**: `OfficePackageGuard_Prepare_ShallowPackage_ReturnsPackageUnchangedWithoutNotes`

Proves a document with a header, a table, and an image comes back as the same array with no notes, so ordinary
documents read exactly as before. Evidence for `DocDownOffice-OfficePackageGuard-LimitsNestingDepth`.

#### The limit is inclusive

**Test**: `OfficePackageGuard_Prepare_PartAtDepthLimit_IsKept`

Proves a main part and a header part nested exactly 256 levels deep are both returned unchanged with no notes.
This is the boundary value below the refusal. Evidence for `DocDownOffice-OfficePackageGuard-LimitsNestingDepth`.

#### A secondary part one level past the limit is emptied and reported by role

**Test**: `OfficePackageGuard_Prepare_SecondaryPartBeyondDepthLimit_BlanksPartAndReturnsRoleNote`

Proves a header part nested 257 levels deep yields one note, "1 header part was not read because its XML nests
more than 256 levels deep, beyond what DocDown reads safely.", that does not name the part. The rewritten header
holds only its `w:hdr` root, and preparing the copy again reports nothing. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsNestingDepth`.

#### A main part one level past the limit refuses the package

**Test**: `OfficePackageGuard_Prepare_MainPartBeyondDepthLimit_ThrowsInvalidDataException`

Proves a main part nested 257 levels deep raises `InvalidDataException` with the exact explanation for the noun
passed in. Evidence for `DocDownOffice-OfficePackageGuard-LimitsNestingDepth`.

#### Bytes that are not a package are handed on unchanged

**Test**: `OfficePackageGuard_Prepare_NonPackageBytes_ReturnsPackageUnchanged`

Proves bytes that are not a Zip package come back as the same array with no notes, so the SDK reports its usual
error rather than one the guard invented. This is the error path of the measurement. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsNestingDepth`.

#### A relationship to a missing part is removed and counted

**Test**: `OfficePackageGuard_Prepare_RelationshipToMissingPart_RemovesItAndReturnsNote`

Proves a document whose main part declares an image relationship to a part the package does not contain yields
one note, "1 relationship in the package points to a part that is missing, so that item was skipped.", that does
not name the part; the relationship is present in the input and absent from the rewritten copy, and preparing the
copy again reports nothing. Evidence for `DocDownOffice-OfficePackageGuard-RemovesDanglingRelationships`.

#### An external relationship is left alone

**Test**: `OfficePackageGuard_Prepare_ExternalRelationship_IsKept`

Proves a document whose main part declares an external hyperlink, whose target is never a part of the package,
comes back as the same array with no notes. Evidence for
`DocDownOffice-OfficePackageGuard-RemovesDanglingRelationships`.

#### A document type declaration is identified

**Test**: `OfficePackageGuard_ContainsDtd_PartWithDoctype_ReturnsTrue`

Proves a document whose main part opens with a DTD is identified as carrying one. Evidence for
`DocDownOffice-OfficePackageGuard-IdentifiesDtd`.

#### An ordinary package or a non-package is not mistaken for a DTD

**Test**: `OfficePackageGuard_ContainsDtd_NoDoctype_ReturnsFalse`

Proves an ordinary document, and bytes that are not a package, are not identified as carrying a DTD, so another
fault is never relabeled as a DTD refusal. Evidence for `DocDownOffice-OfficePackageGuard-IdentifiesDtd`.
