## Output Subsystem

![Output Structure](OutputView.svg)

The Output subsystem is the sole write path for an extraction. It prepares the scratch folder,
allocates every output path, writes content and resources, and serializes the human- and
machine-readable reports. It does not judge document acceptability: it records only what was written
and which attempted extraction steps could not be completed.

### Overview

Output turns the extractor's emitted content into a predictable on-disk layout while preserving two
properties:

- **Path safety** — every path derived from document content stays contained, rejects reserved device
  names, and respects the total-path-length bound.
- **Honest reporting** — content features describe what the extracted content contains, including a
  deliberate zero for a looked-for feature; notes describe only attempted extraction steps that could
  not be completed.

The subsystem contains ten documented units:

- **ScratchFolder** — owns the output directory and enforces path safety. See *ScratchFolder Design*.
- **ExtractionSink** — concrete `IExtractionSink`; allocates paths, writes images and pages, buffers
  content and parts, and records notes and content features. See *ExtractionSink Design*.
- **ContentWriter** — finalizes `content.md` and any `parts/` files. See *ContentWriter Design*.
- **ReviewCommentsWriter** — finalizes `review-comments.md`, and only when the document carries
  reviewer comments. See *ReviewCommentsWriter Design*.
- **SummaryWriter** — serializes the human-readable `summary.txt`. See *SummaryWriter Design*.
- **ManifestWriter** — serializes `manifest.json`. See *ManifestWriter Design*.
- **ImageTextSelector** — shared image-text ranking policy used by backends when they derive image
  labels. See *ImageTextSelector Design*.
- **EmbeddedImageWriter** — shared sink-write pipeline of the Open XML backends: content deduplication, size
  limits, merged referrers, and the accounting each backend turns into notes. See *EmbeddedImageWriter Design*.
- **ImageDimensions** — reads raster pixel size from PNG, JPEG, GIF, and BMP headers without decoding. See
  *ImageDimensions Design*.
- **ImageLinkText** — produces the honest, link-safe alt text of an inline image link. See *ImageLinkText Design*.

`MetadataWriter`, `ArtifactInventory`, and `PartResourceLinkRewriter` are helper types documented inline
here. `MetadataWriter` always writes `metadata.json`; `ArtifactInventory` defines which files a prior
manifest accounts for so `ScratchFolder` can clean only proven DocDown output.

### Interfaces

The subsystem exposes:

- **`IExtractionSink`** — the write-only surface handed to a backend: `AddImageAsync`,
  `AddPageAsync`, `WriteContentAsync`, `AddContentPartAsync`, `ReportDocumentInfo`,
  `ReportDocumentMetadata`, `ReportContentFeature`, `ReportNote`, `ReportReviewComment`, and
  `ReportEnvironmentFact`.
- **`ScratchFolder`** — `Prepare`, `Combine`, `EnsureSubfolder`, `SafePathCombine`, `Slugify`,
  `IsReservedDeviceName`, and `ValidateTotalPathLength`.

The engine drives `ContentWriter`, `ReviewCommentsWriter`, `MetadataWriter`, `ManifestWriter`, and
`SummaryWriter`; extractors touch only `IExtractionSink`.

### Design

`ScratchFolder` resolves the requested output directory and enforces the path-safety policy for every
later allocation. `CleanIfDocDownFolder` is the default reuse mode: it deletes only the files a
manifest written for that same folder accounts for, using `ArtifactInventory`, and refuses whenever
anything about that proof fails. `Overwrite` is the explicit mode for unconditional replacement.

`ExtractionSink` writes binary files to paths validated by `ScratchFolder.Combine`, deduplicates
identical images by
content key, allocates page and part paths in Core, and records the extractor's document info,
self-reported metadata, content features, notes, review comments, and environment facts.

`ContentWriter` decides the shape of `content.md`: a single flow, or an index over part files.
`ReviewCommentsWriter` writes `review-comments.md` only when the document carries reviewer comments,
so the file's absence states that no review was found rather than an empty file asserting an empty
review. `MetadataWriter` always writes `metadata.json`, omitting blank metadata fields while
preserving authored values and their provenance. `ManifestWriter` emits schema version `3.3`, which
records the tool, scratch folder, source, selected extractor, document metadata,
content features, image/page/part inventories, reviewer comments, notes, and any unreadable failure.
`SummaryWriter` emits the fixed plain-text sections: title and gist, header, optional failure,
backend, environment, document metadata, layout, what was extracted, and the `Could not read` notes
block.

#### Supporting types

The subsystem defines the following supporting types inline because they do not need separate unit
chapters:

- **`ExtractionNote`** — one plain-language fact about an attempted extraction step that could not be
  completed.
- **`ContentFeature`** — counted structural feature of the extracted content, including the
  `LookedFor` zero-count case.
- **`ImageHint`**, **`ImageTransform`**, **`ImageTextCandidate`**, **`ImageTextConfidence`**,
  **`ImageTextSource`**, and **`SelectedImageText`** — the image naming and provenance model.
  `ImageTransform` is the closed set of ways bytes reach `images/`: `Passthrough` (the document's own
  bytes), `RewrappedToPng` (the document's compressed image data unchanged in a new PNG container), and
  `DecodedToPng` (decoded and re-encoded as PNG).
- **`ContentPart`** and **`ContentPartKind`** — buffered content part identity.
- **`ExtractionEnvironment`** and **`EnvironmentFact`** — runtime context for the run.
- **`MetadataWriter`** — static helper that writes `metadata.json` with per-field provenance.
- **`ArtifactInventory`** — internal static helper used by `ScratchFolder` to decide which prior files
  may be deleted safely.
- **`EmbeddedImage`** and **`EmbeddedImageWriteResult`** — the image reference and accounting types of
  `EmbeddedImageWriter`, documented in *EmbeddedImageWriter Design*. `ImageHint` is declared in the same
  source file.
- **`PartResourceLinkRewriter`** — internal pure helper used by `ContentWriter` to rewrite
  root-relative `images/` and `pages/` link targets so they resolve from a part file under `parts/`.
  See *ContentWriter Design*.
- **`ExtractionManifest`** and **`DocDownJsonContext`** — the manifest DTO graph and source-generated
  JSON context.
- **`ScratchFolderException`** — typed refusal returned when a folder or path is unsafe.
