# DemaConsulting.DocDown.Office Verification Design

This document describes the system-level verification strategy for `DemaConsulting.DocDown.Office`, the Microsoft
Office extraction package.

## Verification Approach

`DemaConsulting.DocDown.Office` is verified through the per-format system tests described in the Word, Excel,
PowerPoint, and Visio subsystem verification documents, plus the system-level tests in
`DemaConsulting.DocDown.Office.Tests`, running on xUnit v3 across net10.0 and net11.0.

Three properties belong to the system rather than to any one format, and are verified here.

### Registration is asserted as an exact set

`AddOffice()` stands in for four separate calls, so it is only safe if it registers what those four
calls register. The test asserts the **whole set** of extractor identifiers, not that particular ones are
present. That direction matters: an exact set fails when a backend is silently dropped from the chain
as readily as when one is silently added, and a merge of four packages into one is exactly the change
that could drop one unnoticed.

One of the surviving per-format calls is verified directly. `AddExcel()` alone must register one
backend, not four — that granularity is the stated reason those methods were kept, and an untested
reason is a weak one. `AddWord()`, `AddPowerPoint()`, and `AddVisio()` follow the identical shape and
are not separately asserted here.

### The probe documents are asserted against the shipped assembly

Each backend's self-test reads a document embedded in the package. If a probe were dropped from the
package, every self-test for that format would fail at once and report the environment as broken when
only the packaging was. The tests load each probe from the assembly's own manifest and check it is
non-empty and begins with the Zip local file header that every Open XML package starts with.

This is a packaging assertion, not a content one: it answers whether the file shipped, not what is
inside it. What is inside it is answered by the self-tests that extract it.

### Containment is asserted across every SDK-based format

A part the Open XML SDK cannot load safely must be refused the same way whichever format carries it, so
`OfficeContainmentTests` runs the real engine with every Office backend registered over a `.docx`, an `.xlsx`,
and a `.pptx`, as a theory with one case per format. The fixtures nest a few hundred levels: past the 256-level
limit, but well short of the depth that would exhaust the test thread's stack, so a regression fails an assertion
rather than ending the test run. The unit that makes the decision, `OfficePackageGuard`, is verified on its own
in the *OfficePackageGuard Verification Design*.

## Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: the probe documents embedded in the package, authored in Microsoft Word, Excel,
  PowerPoint, and Visio and scrubbed of author metadata
- **Mocking**: none at this level; the registration tests build the real engine

## Acceptance Criteria

- `AddOffice()` registers exactly the four backends the package ships.
- `AddOffice()` returns the same builder, so registration chains.
- A null builder is rejected rather than silently ignored.
- `AddExcel()` alone registers exactly one backend.
- All four probe documents load from the shipped assembly, are non-empty, and begin with the Zip
  local file header.
- A Word, Excel, or PowerPoint document whose main part nests more than 256 levels deep is unreadable with an
  explanation naming the nesting, and the output layout is still written.
- A Word header, Excel worksheet, or PowerPoint slide that nests that deep is reported in one note by role,
  and the rest of the document is produced.
- A Word, Excel, or PowerPoint document that declares a relationship to a missing part is produced with one note
  counting the skipped relationship.
- A Word, Excel, or PowerPoint document that carries a DTD is unreadable with an explanation that says it contains
  a DTD, which DocDown refuses for safety.

## Test Scenarios

### One call registers every Office backend

**Test**: `AddOffice_OnBuilder_RegistersEveryOfficeBackend`

Builds an engine through `AddOffice()` and asserts the set of extractor identifiers is
exactly `excel-openxml`, `powerpoint-openxml`, `visio-openxml`, and
`word-openxml`. The identifiers are sorted before comparison, so this fixes membership, not
registration order. Evidence for `DocDownOffice-Registration`.

### Registration chains and rejects a null builder

**Tests**: `AddOffice_ReturnsSameBuilderForChaining`, `AddOffice_NullBuilder_Throws`

Proves the method returns its argument so calls compose, and that a null builder raises
`ArgumentNullException` rather than being ignored. Evidence for `DocDownOffice-Registration`.

### A single format registers a single backend

**Test**: `AddExcel_Alone_RegistersOnlyTheExcelBackend`

Proves the per-format calls still register one format's backend on their own, so a host that reads
only spreadsheets carries one backend rather than four. Evidence for `DocDownOffice-Registration`.

### The package carries its probe documents

**Test**: `Probe_EmbeddedResource_LoadsAsAnOpenPackage`

Loads each of the four embedded probes from the shipped assembly and asserts it is non-empty and
begins with the Zip signature. Evidence for `DocDownOffice-SelfTestProbes`.

### A main part nested too deeply is unreadable in every format

**Test**: `OfficeContainment_DeeplyNestedMainPart_IsUnreadableWithExplanation`

Extracts a document whose body nests a hundred tables, a workbook whose workbook part nests 301 levels, and a
deck whose presentation part nests 301 levels, and proves each is unreadable with an explanation that names the
main part and the 256-level limit, with the output layout still written. Evidence for
`DocDownOffice-DeepNestingRefused`.

### A secondary part nested too deeply is skipped with a note in every format

**Test**: `OfficeContainment_DeeplyNestedSecondaryPart_IsProducedWithNote`

Extracts a document with a deep header, a workbook with a deep worksheet, and a deck with a deep slide, and
proves each is produced with the one note naming the part by role and the limit, and with text from a part that
was not set aside present in the output. Evidence for `DocDownOffice-DeepNestingRefused`.

### A relationship to a missing part is skipped with a note in every format

**Test**: `OfficeContainment_RelationshipToMissingPart_IsProducedWithNote`

Extracts a document, a workbook, and a deck whose main part declares a relationship to a part the package does
not contain, the shape of a damaged real-world workbook that names a missing `connections.xml`, and proves each
is produced with the one note counting the skipped relationship, and with its ordinary content present in the
output. Evidence for `DocDownOffice-MissingPartRelationshipsSkipped`.

### A document with a DTD is unreadable with a DTD explanation in every format

**Test**: `OfficeContainment_DocumentWithDtd_IsUnreadableWithDtdExplanation`

Extracts a document, a workbook, and a deck whose main part opens with a document type declaration and proves
each is unreadable with an explanation that says it contains a DTD, which DocDown refuses for safety, and that
the parser's advice naming its `DtdProcessing` setting does not appear. Evidence for
`DocDownOffice-DtdRefusalExplained`.
