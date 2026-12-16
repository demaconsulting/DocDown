### ManifestWriter

![Output Structure](OutputView.svg)

#### Purpose

`ManifestWriter` serializes `manifest.json`, the machine-readable record of one extraction. Its
single responsibility is to project the in-memory extraction report and sink state into the stable
schema that downstream tools consume.

#### Data Model

`ManifestWriter` is a `static class` with no mutable state. It builds the immutable
`ExtractionManifest` DTO graph and serializes it through the source-generated `DocDownJsonContext`.
Every domain enum is projected to a fixed camelCase string before it reaches the DTO graph, so the
serialized object uses only strings, numbers, booleans, nulls, and lists. The emitted schema version
is stated once, as the `internal const string SchemaVersion`; it is internal rather than private so
the engine's `core.manifest-schema` self-test checks a written manifest against that one statement.

#### On-disk format

`manifest.json` is emitted with schema version `3.3`, `\n` line endings, and UTF-8 without a byte
order mark. The top-level shape contains:

- `schemaVersion`
- `tool`
- `scratchFolder`
- `extractedAtUtc`
- `status` (`produced` or `unreadable`)
- `source`
- `extractor`
- `document`
- `contentFeatures`
- `images`
- `pages`
- `parts`
- `reviewComments`
- `reviewCommentsPath`
- `notes`
- `failure`

The file contains only the schema 3.3 top-level fields listed above. Schema 3.0 dropped the
`environment` block, the `requestedOptions` echo, and every SHA-256 digest, because the manifest
describes the document that was extracted rather than the machine that ran the extraction or the
arguments the caller supplied; `summary.txt` keeps its Environment section. The selected extractor
shape is limited to identifier, display name, owning package, and priority. Notes are emitted as
plain strings in emission order. Schema 3.1 added `reviewComments` and `reviewCommentsPath`; the
minor version was raised rather than the major one because the change is purely additive, so a
consumer pinned to 3.0 still finds everything 3.0 promised. The `reviewComments` array is always
serialized, possibly empty, while `reviewCommentsPath` is null unless the conditional artifact was
actually written. Schema 3.2 added the optional `detail` member of a content feature (omitted when absent, used for
the authors and date range of tracked changes) and the `kind` member of a reviewer-comment entry (`comment` or
`revision`, because tracked changes are recorded alongside comments); both are additive, so a consumer pinned to 3.1
still finds everything 3.1 promised. Schema 3.3 added the `rewrappedToPng` value of an image's `transform`, for a
PNG whose image data is the document's own compressed data in a new PNG container. A new value of an existing field
is an addition too: `passthrough` and `decodedToPng` keep exactly the meaning 3.2 gave them, and raising the minor
version lets a consumer pinned to 3.2, which was promised only those two values, tell the manifests apart.

#### Key Methods

- **`WriteAsync(ScratchFolder folder, ExtractionSink sink, ExtractionReport report,
  ContentWriteResult? content, ReviewCommentsWriteResult? reviewComments,
  CancellationToken cancellationToken)`** — builds the DTO graph and writes the serialized JSON.
- **`BuildManifest`** — maps the report and sink state to the immutable DTO graph.
- **`BuildSource`**, **`BuildExtractor`**, **`BuildDocument`**, **`BuildContentFeatures`**,
  **`BuildImages`**, **`BuildPages`**, **`BuildParts`**, **`BuildReviewComments`**, **`BuildNotes`**,
  and **`BuildFailure`** — focused mapping helpers.
- **`FormatTimestamp`**, **`OutcomeString`**, **`BasisString`**, and **`TransformString`** —
  projection helpers for stable schema strings. `TransformString` maps `ImageTransform.Passthrough`
  to `passthrough`, `DecodedToPng` to `decodedToPng`, and `RewrappedToPng` to `rewrappedToPng`.

#### Error Handling

`WriteAsync` throws `ArgumentNullException` for null required collaborators. Serialization performs no
fallback inference: unknown enum values fail fast through the projection helpers rather than reaching
a consumer as undocumented output.

#### Dependencies

- **`ScratchFolder`** — deterministic contained text write.
- **`ExtractionManifest`** and **`DocDownJsonContext`** — manifest DTO graph and source-generated
  serializer context.
- **`ExtractionSink`** and **`ExtractionReport`** — recorded extraction state.
- `System.Text.Json` — in-box serializer.

#### Callers

`DocDownEngine` calls `ManifestWriter` after `ContentWriter` and `ReviewCommentsWriter`, and before
`MetadataWriter`.
