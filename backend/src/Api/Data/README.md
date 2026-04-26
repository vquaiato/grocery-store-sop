# Data folder

Local artifacts produced by the ingest pipeline. The base file path is configured via `Challenge:VectorStoreJsonPath` in [`../appsettings.json`](../appsettings.json) and defaults to `Data/vector-store.json` (resolved relative to the API project content root).

## Files

- **`vector-store.json`** - the chunks plus their embeddings. Written atomically (temp file + `File.Replace` / `File.Move`) by [`FileVectorStoreService`](../Services/FileVectorStoreService.cs) so a crashed ingest never leaves a half-written store on disk. Loaded into memory at startup and on each `LoadAsync` call.
- **`vector-store.meta.json`** - SHA-256 hash of the source SOP content, used by [`SopIngestService`](../Services/SopIngestService.cs) to skip re-ingest when nothing has changed. If `forceReingest` is true or the hash differs from the current document, the pipeline runs again.
- **`vector-store.sections.json`** - LLM-generated SOP section groupings produced once per ingest by [`SopSectionsGenerator`](../Services/SopSectionsGenerator.cs) and consumed by the `list_sop_sections` tool via [`SopSectionsCatalog`](../Services/SopSectionsCatalog.cs). Refreshes automatically when the SOP changes.

## Operational notes

- All three patterns are gitignored at the repo root (`*vector-store*.json`, `*vector-store*.meta.json`, `*vector-store*.sections.json`).
- The folder is committed (this README), but the artifacts inside it are intentionally not.
- Safe to delete any of the three files at any time; the next ingest will recreate them. Deleting only `vector-store.meta.json` forces a full re-ingest on the next call without changing the source document.
