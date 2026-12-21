## OfficePackageGuard Verification Design

This document describes the unit-level verification strategy for `OfficePackageGuard`, the direct unit of the
Office system that inspects an Office package before anything parses it: it refuses a DTD in any XML entry,
caps decompressed size, and measures nesting before the Open XML SDK loads a Word, Excel, or PowerPoint package.

### Verification Approach

`OfficePackageGuard` is verified through `OfficePackageGuardTests.cs` in `DemaConsulting.DocDown.Office.Tests`.
Each test builds a package in code with the format fixtures (`DocxFixtures.cs`, `XlsxFixtures.cs`,
`VsdxFixtures.cs`), whose deep parts, DTDs, and raw Zip entries are written with `TestData/OfficePackageEditor.cs`
so the exact nesting depth, encoding, and entry are known, or builds a single-entry Zip container in the test, and
calls `Prepare`, `ContainsDtd`, or `ThrowIfDtd` directly. The size-cap tests pass small caps through the guard's
internal `Prepare` overload, so a few kilobytes stand for the hundreds of megabytes the production caps allow; the
production caps themselves are proven at system level. Nothing is mocked: the guard's collaborators are
`System.IO.Packaging` and `System.IO.Compression`, documented dependencies, and the tests use the same libraries to
read back a rewritten part. No Open XML SDK reader is involved, so each test observes exactly the bytes, notes, and
refusals the guard hands on.

The behavior of the three readers that call the guard, and of the whole system, is verified in the reader,
subsystem, and system verification documents.

### Test Environment

- **Framework**: xUnit v3 under the .NET SDK, targeting net10.0 and net11.0
- **Inputs**: Word, Excel, and Visio packages generated at test time, single-entry Zip containers in several text
  encodings, and bytes that are not a package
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
- a DTD is identified in any Zip entry that is XML by its content, including a part no reader loads, the
  relationships entry, and the content types entry, in UTF-8 with or without a byte order mark, UTF-16 in either
  byte order, and UTF-32, after an XML declaration, a comment, and a processing instruction, and even when the root
  element uses the DTD's entity in an attribute; while an ordinary package, bytes that are not a package, a
  declaration inside a comment or after the root element starts, and a binary entry that merely contains the text
  are not;
- `Prepare` refuses a DTD in a part no reader loads, and in a part nested too deeply, with exactly the DTD
  explanation and no inner parser error, and `ThrowIfDtd` refuses a drawing with a DTD in its relationships entry
  and passes an ordinary drawing;
- a part exactly at the per-part size cap is kept unchanged, and one byte over it is emptied and reported in one
  note by role naming the cap;
- a main part, a worksheet, or the content types entry over the per-part cap, or XML over the package cap,
  raises `InvalidDataException` with an explanation naming what was too large and the cap;
- an entry still undecided after the 1 MiB prolog bound, whether it starts with whitespace or with a comment
  hiding a DTD, refuses the package through both `Prepare` and `ThrowIfDtd` with exactly the undecided-prolog
  explanation and no inner parser error;
- a part whose first element follows 20 KB of whitespace is still measured for depth: a deep header is emptied
  and a deep main part refuses the package;
- an oversized secondary part whose root cannot be read safely (a comment past the prolog bound before a DTD, a
  DTD after a shorter comment, or a root start tag longer than the root probe's bound) refuses the package,
  while one with a 100 KB comment before its root is still emptied and reported;
- a set-aside rewrite whose kept entries decompress to exactly the rewrite budget empties the part and keeps a binary
  entry byte-for-byte, while one byte less of budget, or a binary entry declaring 2 GiB of zeros under the production
  1 GiB budget, raises `InvalidDataException` with the rewrite-budget explanation; a stored entry that understates
  its size is refused with the explanation that the part could not be set aside on every runtime, and a compressed
  entry that understates its size is refused or contributes no more than its declared size to the rewrite;
- a container of 100,000 entries is scanned in full, past its empty entries, to a DTD in its last entry, while one of
  100,001 entries is refused by `Prepare` and `ThrowIfDtd` with the entry-limit explanation; and
- `ReadAllBytes` returns the very array behind a read-only stream that exposes its whole buffer, and an equal copy
  for a hidden or writable stream.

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
`DocDownOffice-OfficePackageGuard-RefusesDtd`.

#### An ordinary package or a non-package is not mistaken for a DTD

**Test**: `OfficePackageGuard_ContainsDtd_NoDoctype_ReturnsFalse`

Proves an ordinary document, and bytes that are not a package, are not identified as carrying a DTD, so another
fault is never relabeled as a DTD refusal. Evidence for `DocDownOffice-OfficePackageGuard-RefusesDtd`.

#### A DTD is found in any entry, whatever its name

**Test**: `OfficePackageGuard_ContainsDtd_DtdInAnyEntry_ReturnsTrue`

Proves a DTD is found in a web settings part no reader ever loads, in the package relationships entry, and in the
content types entry, none of which a parser-failure check would ever see. Evidence for
`DocDownOffice-OfficePackageGuard-RefusesDtd`.

#### An entry is XML by its content, in any supported encoding

**Test**: `OfficePackageGuard_ContainsDtd_EncodedEntryWithPrologBeforeDtd_ReturnsTrue`

Proves an entry named `custom/data.bin`, encoded as UTF-8 with and without a byte order mark, UTF-16 little- and
big-endian, and UTF-32, whose DTD follows an XML declaration, a comment containing dashes, and a processing
instruction, and whose root element uses the DTD's entity in an attribute, is identified as carrying a DTD. These are
the boundary cases of the content sniffing and of the prolog scan. Evidence for
`DocDownOffice-OfficePackageGuard-RefusesDtd`.

#### Text that only resembles a DTD is not one

**Test**: `OfficePackageGuard_ContainsDtd_DoctypeTextOutsideProlog_ReturnsFalse`

Proves a declaration inside a comment, an escaped declaration after the root element starts, and a binary entry
that merely contains the text are not identified as DTDs, so the refusal never fires on content alone. Evidence for
`DocDownOffice-OfficePackageGuard-RefusesDtd`.

#### A DTD refuses the package before anything parses it

**Test**: `OfficePackageGuard_Prepare_DtdInAnyPart_ThrowsDtdRefusal`

Proves `Prepare` raises `InvalidDataException` with exactly `DtdRefusalMessage("document")`, and no inner exception,
for a DTD in a web settings part and for a DTD in a header nested past the depth limit, which would otherwise only
be set aside. Evidence for `DocDownOffice-OfficePackageGuard-RefusesDtd`.

#### The Visio refusal throws for a DTD and passes a drawing without one

**Test**: `OfficePackageGuard_ThrowIfDtd_DtdInEntry_ThrowsDtdRefusalElsePasses`

Proves `ThrowIfDtd` raises `InvalidDataException` with `DtdRefusalMessage("drawing")` for a drawing whose
relationships entry carries a DTD, and returns normally for an ordinary drawing. Evidence for
`DocDownOffice-OfficePackageGuard-RefusesDtd`.

#### The size cap is inclusive, and a part over it is emptied and reported by role

**Test**: `OfficePackageGuard_Prepare_SecondaryPartAroundSizeCap_KeptAtCapBlankedAbove`

Proves a document whose header is its largest XML entry comes back unchanged when the per-part cap equals the
header's decompressed size, and, with the cap one byte lower, comes back with the header emptied to its `w:hdr` root
and one note, "1 header part was not read because its XML decompresses to more than {cap} bytes, beyond what DocDown
reads safely.". This is the boundary value on both sides. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsDecompressedSize`.

#### An oversized main part, worksheet, structure entry, or package is refused

**Test**: `OfficePackageGuard_Prepare_EssentialXmlBeyondSizeCap_ThrowsInvalidDataException`

Proves a main part and a worksheet over a 16,384-byte cap, the content types entry over a 64-byte cap, and XML over
a 1,024-byte package cap each raise `InvalidDataException` with the explanation for what was too large, naming the
cap. Evidence for `DocDownOffice-OfficePackageGuard-LimitsDecompressedSize`.

#### A prolog still undecided at the bound refuses the package

**Test**: `OfficePackageGuard_Prepare_PrologUndecidedAtBound_ThrowsUndecidedPrologRefusal`

Proves a header that starts with 1 MiB of whitespace, and one that starts with a comment longer than 1 MiB followed
by a DTD, each make `Prepare` raise `InvalidDataException` with exactly `UndecidedPrologMessage("document")` and no
inner exception, even though the header also nests past the depth limit. Whitespace would otherwise have been taken
for a non-XML entry, escaping the size caps and the depth measurement. Evidence for
`DocDownOffice-OfficePackageGuard-RefusesUndecidedProlog`.

#### The Visio refusal also fails closed on an undecided prolog

**Test**: `OfficePackageGuard_ThrowIfDtd_DtdAfterCommentPastBound_ThrowsUndecidedPrologRefusal`

Proves `ThrowIfDtd` raises `InvalidDataException` with `UndecidedPrologMessage("drawing")` for an entry whose DTD
follows a comment longer than the prolog bound. Evidence for `DocDownOffice-OfficePackageGuard-RefusesUndecidedProlog`.

#### Long leading whitespace does not hide a part from the depth measurement

**Test**: `OfficePackageGuard_Prepare_DeepPartAfterLongWhitespace_IsMeasured`

Proves a header and a main part that each start with 20 KB of whitespace, more than one read buffer, and nest past
the limit are measured: the header is emptied with the depth note and the main part refuses the document. Evidence
for `DocDownOffice-OfficePackageGuard-LimitsNestingDepth`.

#### An oversized part whose root cannot be read safely refuses the package

**Test**: `OfficePackageGuard_Prepare_OversizedPartWithUnsafeRoot_ThrowsInvalidDataException`

Proves a header over a 16,384-byte cap raises `InvalidDataException` when it starts with a comment past the prolog
bound followed by a DTD (the undecided-prolog explanation), when a DTD follows a 100 KB comment (the DTD
explanation), and when its root start tag is longer than the root probe's bound (the explanation that the root
cannot be read), so an oversized part is never handed on unchanged. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsDecompressedSize`.

#### An oversized part with a comment before its root is still emptied

**Test**: `OfficePackageGuard_Prepare_OversizedPartWithShortCommentBeforeRoot_BlanksPart`

Proves a header over a 16,384-byte cap with a 100 KB comment before its root is emptied to its `w:hdr` root and
reported in one note naming the cap, so the bounded root probe refuses only what it cannot read. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsDecompressedSize`.

#### The rewrite budget is inclusive, and a rewrite over it refuses the package

**Test**: `OfficePackageGuard_Prepare_SetAsideAroundRewriteBudget_RewritesAtBudgetRefusesAbove`

Proves a document with a header nested past the depth limit and a 64 KiB binary entry is rewritten when the rewrite
budget equals the declared decompressed size of every entry but the header: the header is emptied to its `w:hdr`
root with the depth note, and the binary entry reads back byte-for-byte. With the budget one byte lower the
document raises `InvalidDataException` with "The document has a part DocDown must set aside, but the rest of the
document decompresses to more than {budget} bytes, beyond what DocDown rewrites safely, so the document cannot be
read.". This is the boundary value on both sides. Evidence for
`DocDownOffice-OfficePackageGuard-BoundsSetAsideRewrite`.

#### A huge compressible binary entry refuses a set-aside rewrite up front

**Test**: `OfficePackageGuard_Prepare_DeepPartWithHugeCompressibleBinaryEntry_ThrowsRewriteBudgetRefusal`

Proves a document with a header nested past the depth limit and a binary entry of 2 GiB of zeros, compressed to
about 2 MB, raises `InvalidDataException` with the rewrite-budget explanation naming 1 GiB, and no inner exception,
under the production caps. The entry's declared size is over the budget, so the rewrite stops before decompressing
it; only the outcome is asserted. This is the pull-request review's reproduction of unbounded rewrite work. Evidence
for `DocDownOffice-OfficePackageGuard-BoundsSetAsideRewrite`.

#### A declared size that lies is refused the same way on every runtime

**Test**: `OfficePackageGuard_Prepare_SetAsideWithUnderstatedEntrySize_IsRefused`

Proves a document with a header nested past the depth limit and a stored entry of 4 MiB whose local header and
central directory both declare 1 KiB, so the declared sizes are within a 1 MiB budget, is refused with
`InvalidDataException` whose message is the explanation that the part could not be set aside and whose inner
exception is an `InvalidDataException`. .NET runtimes differ in how they read such an entry (some read all 4 MiB,
some stop at the declared 1 KiB, some fault), and an earlier form of this test that relied on the runtime's reading
failed on a later .NET 10 patch; the guard now compares the entry's compressed size with its declared size from the
container's own records before anything is decompressed, so the outcome is the same on every runtime. This is the
error path of the declared-size check. Evidence for `DocDownOffice-OfficePackageGuard-BoundsSetAsideRewrite`.

#### A compressed entry that understates its size never adds more than it declared

**Test**: `OfficePackageGuard_Prepare_SetAsideWithUnderstatedCompressedEntry_NeverCopiesMoreThanDeclared`

Proves a document with a header nested past the depth limit and a Deflate entry of 1 MiB of zeros, whose
compressed data (about 1 KiB) is consistent with its declared 1 KiB, is either refused with the explanation that the
part could not be set aside, or rewritten with no more than 1 KiB in that entry. Only the guard's own count of the
decompressed bytes can catch such an entry; whichever way the runtime reads it, the rewrite never holds more than
the declared, budgeted size. Evidence for `DocDownOffice-OfficePackageGuard-BoundsSetAsideRewrite`.

#### The entry limit is inclusive, and a container over it is refused before any entry is read

**Test**: `OfficePackageGuard_Prepare_EntriesAroundEntryBudget_ScansAtBudgetRefusesAbove`

Proves a container of exactly 100,000 entries, all empty but the last, which declares a DTD, is refused by `Prepare`
with the DTD explanation, so the scan reads past every empty entry to the last; and that a container of 100,001 such
entries is refused by `Prepare` ("The document's package declares more than 100,000 entries, beyond what DocDown
reads safely, so the document cannot be read.") and by `ThrowIfDtd` (the same for a drawing) before the DTD could be
found.
This is the boundary value on both sides. Evidence for `DocDownOffice-OfficePackageGuard-LimitsEntryCount`.

#### A Zip64 record declaring too many entries is refused before the directory is listed

**Test**: `OfficePackageGuard_Prepare_Zip64RecordDeclaringTooManyEntries_RefusesBeforeListing`

Builds a one-entry container, inserts a Zip64 end-of-central-directory record and locator declaring 100,001 entries,
and sets the classic record's counts to 0xFFFF so a reader defers to the Zip64 record. Proves `Prepare` and
`ThrowIfDtd` both refuse it with the entry-count explanation. Listing the entries would fail on the mismatch and
leave the container to the package reader without a refusal, so only the declared count can refuse it. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsEntryCount`.

#### A central directory over the cap is refused, and one at the cap is scanned

**Test**: `OfficePackageGuard_Prepare_CentralDirectoryBeyondCap_RefusesBeforeListing`

Proves a one-entry container passes the DTD check with the cap set to its central-directory size and is refused by
`Prepare` with the cap one byte below, with the explanation naming the cap ("The document's package has a list of
entries (its central directory) larger than ..."). Evidence for
`DocDownOffice-OfficePackageGuard-LimitsCentralDirectorySize`.

#### A wrongly declared central-directory size cannot pass the cap

**Tests**: `OfficePackageGuard_ThrowIfDtd_CentralDirectorySizeUnderstated_ThrowsCentralDirectoryRefusal`,
`OfficePackageGuard_ThrowIfDtd_CentralDirectorySizeOverstated_ThrowsMisplacedDirectoryRefusal`,
`OfficePackageGuard_Prepare_HonestSmallCentralDirectory_HandsPackageOnUnchanged`

Prove that a three-entry container whose real directory exceeds a 50-byte cap, with its declared size set to 10, is
refused with the central-directory explanation naming the 50-byte cap, because the extent is measured from the
layout; that the same container declaring 0xFFFFFFF0 bytes, or its own length plus one, is refused with "The
drawing's package declares a list of entries (its central directory) that does not fit before the record that ends
it, ..." rather than exempted as damage; and that a clean document, whose small directory is declared honestly, is
handed on unchanged with no note under the production limits. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsCentralDirectorySize`.

#### The end records are read at their edges and fail closed

**Tests**: `OfficePackageGuard_ThrowIfDtd_RecordBehindLongestComment_IsStillChecked`,
`OfficePackageGuard_ThrowIfDtd_Zip64LocatorBadSignatureOrOutOfRange_IgnoresZip64Record`,
`OfficePackageGuard_ThrowIfDtd_SaturatedZip64Declarations_FailClosed`,
`OfficePackageGuard_ThrowIfDtd_SaturatedClassicSizeWithZip64Record_DefersToZip64`,
`OfficePackageGuard_ThrowIfDtd_EntryCountUnderstated_ZipReaderRefusesToList`

Prove that an end-of-central-directory record behind a 65,535-byte comment, the far edge of the search window, is
still found, so a directory over a 50-byte cap is refused; that a Zip64 record declaring 100,001 entries refuses its
container through a good locator, but is ignored through a locator whose signature is wrong or whose record position
is out of range (the classic record then declares the real count and the container passes); that a Zip64 record
declaring 2^64 − 1 entries is refused by the entry count and one declaring a directory of 2^64 − 1 bytes is refused
as not fitting, so saturated values fail closed; that a classic size field of 0xFFFFFFFF deferring to an honest Zip64
record is not taken for a size; and that a container of three entries, the last declaring a DTD, whose record
declares only one entry raises no refusal of the guard's own while .NET's `ZipArchive` throws
`InvalidDataException` on listing it, pinning the runtime behavior the guard depends on to bound an understated count.
Evidence for `DocDownOffice-OfficePackageGuard-LimitsEntryCount` and
`DocDownOffice-OfficePackageGuard-LimitsCentralDirectorySize`.

#### A fake record in the Zip comment is passed over, and a broken record fails closed

**Tests**: `OfficePackageGuard_Prepare_CommentHoldingFakeEndRecord_HandsPackageOnUnchanged`,
`OfficePackageGuard_ThrowIfDtd_CommentRecordDeclaringTooManyEntries_RefusesByItsCount`,
`OfficePackageGuard_ThrowIfDtd_BrokenEndRecord_ThrowsMisplacedDirectoryRefusal`

Prove that a clean document whose Zip comment holds a copy of its end-of-central-directory record with a directory
size of 0xFFFFFFF0, once in the middle of the comment and once as its last 22 bytes, is handed on unchanged with no
note by `Prepare` and passes `ThrowIfDtd`: the fake, whose directory does not fit, is passed over for the genuine
record, which validates. Prove that a fake record ending the comment, behind a Zip64 record and locator also in the
comment declaring 100,001 entries, refuses its one-entry container with the entry-count explanation although the
genuine record validates, because the Zip reader takes that last record. Prove that a three-entry container whose only
record points its directory at offset 0 (a local header, not a directory header), and one followed by four bytes its
comment length does not cover, are both refused with the misplaced-directory explanation. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsCentralDirectorySize` and `DocDownOffice-OfficePackageGuard-LimitsEntryCount`.

#### The prolog budget bounds the scan across entries, and charges ordinary entries only their first read

**Tests**: `OfficePackageGuard_Prepare_PrologsAroundAggregateBudget_ScansWithinBudgetRefusesBeyond`,
`OfficePackageGuard_ThrowIfDtd_PrologsBeyondAggregateBudget_ThrowsPrologBudgetRefusal`,
`OfficePackageGuard_Prepare_ManyOrdinaryEntries_StayWithinPrologBudget`,
`OfficePackageGuard_ThrowIfDtd_FirstReadBeyondRemainingBudget_ThrowsPrologBudgetRefusal`,
`OfficePackageGuard_ThrowIfDtd_BudgetBelowEncodingProbe_ThrowsPrologBudgetRefusal`

Prove that a document whose header starts with 50,000 spaces is read unchanged within a 1 MiB prolog budget and
refused with `PrologBudgetMessage` within a 40,000-byte one; that three entries each starting with 40,000 spaces pass
`ThrowIfDtdWithin` within a 200,000-byte budget and are refused within a 100,000-byte one, although each prolog is
within the per-entry bound; and that 1,000 entries of over 4,000 bytes each, with ordinary prologs, pass within a
budget of 512 bytes per entry, so only the bytes read before an entry is decided are charged. Prove that the first
read is cut to the budget left: one entry whose first element follows 400 spaces, decided within an uncut 512-byte
first read, is refused within a 300-byte budget and read within a 600-byte one; and that a four-byte entry is refused
within a three-byte budget, too few bytes to tell its encoding, and read within a four-byte one. Evidence for
`DocDownOffice-OfficePackageGuard-LimitsPrologScan`.

#### A relationship-only rewrite is bounded by the rewrite budget

**Test**: `OfficePackageGuard_Prepare_RelationshipOnlyRewriteAroundBudget_RewritesAtBudgetRefusesAbove`

Proves a document whose only needed change is removing a relationship to a missing part is rewritten, with its note,
when the rewrite budget equals the package's length, and refused with an explanation naming the budget when the
budget is one byte smaller. Evidence for `DocDownOffice-OfficePackageGuard-BoundsRelationshipRewrite`.

#### The package buffer is reused rather than copied

**Test**: `OfficePackageGuard_ReadAllBytes_ExposedReadOnlyStream_ReusesBufferElseCopies`

Proves `ReadAllBytes` returns the same array a read-only, publicly visible stream wraps, and an equal but distinct
array for a stream that hides its buffer and for a writable one, so only one full copy of a package is alive while
a reader inspects it and a caller's later write cannot change what is read. A design property with no requirement
of its own.
