### ManifestWriter Verification Design

This document describes the unit-level verification strategy for `ManifestWriter`.

#### Verification Approach

`ManifestWriter` is verified in `ManifestWriterTests.cs` by driving a real `ExtractionSink` over a
real `ScratchFolder`, then parsing the written `manifest.json` back. The writer's behavior is the
exact schema it emits, so the real file is the verification target.

#### Test Environment

- **Framework**: xUnit v3 under the .NET SDK
- **Targets**: net10.0 and net11.0
- **Filesystem**: a real per-test `TempScratch` folder and `ScratchFolder`
- **Mocking**: N/A - the real writer and real sink are exercised

#### Acceptance Criteria

Per IEC 62304 §5.5.2, `ManifestWriter` passes when it declares schema version 3.3, serializes feature details and
review-entry kinds, records the tool,
selected backend, scratch path, and status, emits notes in order, serializes the recorded reviewer
comments and claims the review-comments artifact only when one was written, records the reduced
extractor shape, omits the removed top-level keys, the environment block, the requested-options echo,
and every integrity digest, writes deterministic no-BOM JSON, projects image transforms to the
manifest vocabulary, and records per-image referrers, template flags, and descriptions.

#### Test Scenarios

##### The schema version is declared as 3.3

**Test**: `ManifestWriter_WriteAsync_AnyRun_DeclaresSchemaVersionThreePointThree`

##### A feature detail and the kind of each review entry are serialized

**Test**: `ManifestWriter_WriteAsync_FeatureDetailAndRevisionKind_AreSerialized`

Proves a content feature's optional `detail` is written only when present, and that a reviewer
comment is recorded with kind `comment` while a tracked change is recorded with kind `revision`.

##### Reviewer comments are serialized and the artifact path is claimed honestly

**Tests**: `ManifestWriter_WriteAsync_NoReviewComments_SerializesEmptyArrayAndNullPath`,
`ManifestWriter_WriteAsync_ReviewCommentsReported_SerializesCommentsInOrderAndClaimsPath`

Proves the `reviewComments` array is always present — so a consumer never has to distinguish "no
comments" from "field missing" — while `reviewCommentsPath` is claimed only when a file exists behind
it.

##### A produced run records tool, backend, scratch folder, and status

**Test**: `ManifestWriter_WriteAsync_ProducedRun_RecordsToolBackendScratchAndStatus`

##### An unreadable run records failure and unreadable status

**Test**: `ManifestWriter_WriteAsync_UnreadableRun_RecordsFailureAndUnreadableStatus`

##### Notes are serialized in emission order

**Test**: `ManifestWriter_WriteAsync_NotesReported_SerializesMessagesInOrder`

##### The caller's requested options are not echoed back

**Test**: `ManifestWriter_WriteAsync_ProducedRun_OmitsRequestedOptions`

##### The environment block is absent

**Test**: `ManifestWriter_WriteAsync_ProducedRun_OmitsEnvironment`

##### No integrity digest is recorded for the source, an image, or a page

**Test**: `ManifestWriter_WriteAsync_ProducedRun_OmitsDigests`

##### Removed top-level keys stay absent

**Test**: `ManifestWriter_WriteAsync_ProducedRun_OmitsRemovedTopLevelKeys`

##### The selected extractor uses the reduced shape

**Test**: `ManifestWriter_WriteAsync_SelectedExtractor_SerializesReducedExtractorShape`

##### Serialization is deterministic and writes no BOM

**Test**: `ManifestWriter_WriteAsync_SameContentTwice_ProducesByteIdenticalNoBomJson`

##### Image transforms are projected to camelCase strings

**Tests**: `ManifestWriter_WriteAsync_DecodedToPngImage_SerializesCamelCaseTransform`,
`ManifestWriter_WriteAsync_RewrappedToPngImage_SerializesCamelCaseTransform`,
`ManifestWriter_WriteAsync_AnyImageTransform_SerializesItsManifestValue`

The first two prove a decoded-and-re-encoded image is serialized as `decodedToPng` and an image whose compressed data
was carried unchanged into a PNG container as `rewrappedToPng`, with media type `image/png`. The theory runs once for
every member of `ImageTransform`, read from the enum itself, passthrough included, and proves each reaches the manifest
as its own documented value (`passthrough`, `decodedToPng`, `rewrappedToPng`), so a transform added without a manifest
value fails it. Evidence for `DocDownCore-Output-ManifestWriter-ImageTransformProjected`.

##### Image metadata carries referrers, template flags, and descriptions

**Test**: `ManifestWriter_WriteAsync_ImageMetadata_SerializesReferrersTemplateAndDescription`

The same test pins the published field names: the referrer array is written as `sourcePages`, the
scalar alias `sourcePage` repeats its first entry, and a template-only image is flagged
`referencedByTemplate`. Evidence for `DocDownCore-Output-ManifestWriter-ImageReferrerFields` as well
as `DocDownCore-Output-ManifestWriter-ImageDescriptionSerialized`.
