### ExtractionSink Verification Design

This document describes the unit-level verification strategy for `ExtractionSink`.

#### Verification Approach

`ExtractionSink` is verified in `ExtractionSinkTests.cs` over a real `ScratchFolder` and a real
`TempScratch` folder. The tests themselves play the backend role, which makes allocation,
deduplication, suppression, and reporting behavior observable without mocking the sink.

#### Test Environment

- **Framework**: xUnit v3 under the .NET SDK
- **Targets**: net10.0 and net11.0
- **Filesystem**: a real per-test `TempScratch` folder
- **Inputs**: byte streams, parts, notes, metadata, environment facts, and content features

#### Acceptance Criteria

Per IEC 62304 §5.5.2, `ExtractionSink` passes when it allocates dense relative paths for images and
parts, deduplicates identical image bytes, merges duplicate image referrers, names rendered page
files by source page number, suppresses disabled images without writing them, records notes,
metadata, environment facts, and looked-for zero-count features, records reviewer comments in report
order while refusing a comment with no body or no location, and keeps hostile preferred names
contained within the scratch folder.

#### Test Scenarios

##### Image paths are dense and use the correct extension

**Tests**: `ExtractionSink_AddImageAsync_ThreeDistinctImages_AllocatesDenseOrdinalPaths`,
`ExtractionSink_AddImageAsync_JpegMediaType_UsesJpgExtension`,
`ExtractionSink_AddImageAsync_VectorMediaType_UsesTrueExtension`

##### Identical image bytes are deduplicated and merge referrers

**Tests**: `ExtractionSink_AddImageAsync_IdenticalBytesTwice_DeduplicatesToOneFile`,
`ExtractionSink_AddImageAsync_DuplicateBytes_MergesReferrerSets`

##### Pages are named by source page number

**Test**: `ExtractionSink_AddPageAsync_PageNumber_NamesFileByDocumentPage`

##### Part paths ignore advisory ordinals and stay dense

**Test**: `ExtractionSink_AddContentPartAsync_ConflictingAdvisoryOrdinals_AllocatesDenseOrdinals`

##### Disabled images are suppressed and return no link

**Test**: `ExtractionSink_AddImageAsync_ImagesDisabled_SuppressesWritesAndReturnsEmptyPath`

##### Reports are recorded for later serialization

**Tests**: `ExtractionSink_Reports_RecordedForLaterSerialization`,
`ExtractionSink_ReportContentFeature_LookedForZero_IsReported`

##### Reviewer comments are recorded and invalid ones refused

**Tests**: `ExtractionSink_ReportReviewComment_Reported_RetainedInReportOrder`,
`ExtractionSink_ReportReviewComment_BlankBody_ThrowsArgumentException`,
`ExtractionSink_ReportReviewComment_BlankLocation_ThrowsArgumentException`,
`ExtractionSink_ReportReviewComment_NullComment_ThrowsArgumentNullException`

Proves reported comments are retained verbatim in the order the backend reported them, and that a
comment with nothing to say or nowhere to point is refused at the boundary where the defective caller
can still be identified rather than being rendered into a meaningless entry.

##### Invalid page numbers, features, and notes are refused

**Tests**: `ExtractionSink_AddPageAsync_ZeroPageNumber_ThrowsArgumentOutOfRange`,
`ExtractionSink_ReportContentFeature_InvalidFeature_Throws`,
`ExtractionSink_ReportNote_BlankMessage_ThrowsArgumentException`

Proves a zero page number, an invalid content feature, and a blank note are rejected at the boundary
with the documented exceptions rather than recorded.

##### Repeated feature labels accumulate and zero counts are dropped

**Test**: `ExtractionSink_ReportContentFeature_RepeatedLabels_AccumulateAndDropZeroCounts`

Proves repeated reports of one feature label accumulate into one counted entry and that a zero count is
dropped unless the backend marked the feature as looked for.

##### Hostile preferred names stay contained

**Test**: `ExtractionSink_AddImageAsync_HostilePreferredName_StaysContained`

##### Image transform provenance is recorded

**Tests**: `ExtractionSink_AddImageAsync_NoTransformReported_RecordsPassthrough`,
`ExtractionSink_AddImageAsync_DecodedToPngReported_RecordsTransform`,
`ExtractionSink_AddImageAsync_RewrappedToPngReported_RecordsTransform`

Proves an image added with no reported transform is recorded as a passthrough and a reported transform —
decoded to PNG or rewrapped to PNG — is preserved verbatim, the rewrapped image named for its PNG media type.

##### Image description and referrer metadata are recorded

**Test**: `ExtractionSink_AddImageAsync_DescriptionAndReferrers_AreRecorded`

Proves the description, its provenance, the source reference, the source pages, and the template flag
survive on the stored image record.
