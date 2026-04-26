# Backend

Controller-based **.NET 10 Web API** that implements a small RAG pipeline over [`knowledge-base/Grocery_Store_SOP.md`](../knowledge-base/Grocery_Store_SOP.md): ingest -> chunk -> embed -> JSON vector store -> retrieval -> grounded chat with tool-calling.

For run instructions, OpenAI key setup, and design decisions see [`RUN_AND_DECISIONS.md`](../RUN_AND_DECISIONS.md) at the repo root. This README focuses on what the project actually contains.

## Endpoints

All endpoints are under `/api`.

### `GET /api/health`

Liveness probe. Returns `{ status, time, app }`.

### `POST /api/ingest`

Runs (or skips) the ingest pipeline. Implemented in [`Controllers/IngestController.cs`](src/Api/Controllers/IngestController.cs) over [`Services/Ingestion/SopIngestService.cs`](src/Api/Services/Ingestion/SopIngestService.cs).

Request body ([`Contracts/IngestRequest.cs`](src/Api/Contracts/IngestRequest.cs)):

```json
{
  "sourcePath": "optional override; falls back to Challenge:SourceDocumentPath",
  "forceReingest": false
}
```

Response body ([`Contracts/IngestResponse.cs`](src/Api/Contracts/IngestResponse.cs)) includes `chunksCreated`, `recordsPersisted`, `vectorStorePath`, and a `message`. Calls are idempotent: a side-car `<vector-store>.meta.json` stores a SHA-256 hash of the source document and re-ingest is skipped when the hash and the existing store still match.

### `POST /api/chat`

Retrieval-augmented chat. Implemented in [`Controllers/ChatController.cs`](src/Api/Controllers/ChatController.cs) over [`Services/Retrieval/OpenAIRetrievalChatService.cs`](src/Api/Services/Retrieval/OpenAIRetrievalChatService.cs).

Request body ([`Contracts/ChatRequest.cs`](src/Api/Contracts/ChatRequest.cs)):

```json
{
  "conversationId": "optional",
  "messages": [
    { "role": "user", "content": "what's the closing checklist?" }
  ],
  "useTools": true
}
```

Response body ([`Contracts/ChatResponse.cs`](src/Api/Contracts/ChatResponse.cs)) returns the assistant message, the **citations the model actually referenced** via numbered `[N]` markers, and the names of any tools the model invoked (`toolCalls[]`).

## Project layout

- [`src/Api/Controllers/`](src/Api/Controllers/) - thin controllers for `health`, `ingest`, `chat`.
- [`src/Api/Services/Ingestion/`](src/Api/Services/Ingestion/) - reads, chunks, embeds, and persists the SOP plus the LLM-generated section catalog.
- [`src/Api/Services/Retrieval/`](src/Api/Services/Retrieval/) - cosine-similarity retrieval and the grounded chat round-trip (including tool calls).
- [`src/Api/Services/Tools/`](src/Api/Services/Tools/) - function-calling tool registry and the SOP sections catalog the tools query against.
- [`src/Api/Services/Infrastructure/`](src/Api/Services/Infrastructure/) - vendor-isolation seams (`IEmbeddingService`, `IChatCompleter`, `IVectorStoreService`) and small utilities (`PathNormalization`, `VectorMath`).
- [`src/Api/Models/`](src/Api/Models/) - internal records (`TextChunk`, `VectorRecord`, `VectorSearchMatch`, `SopGroup`).
- [`src/Api/Configuration/`](src/Api/Configuration/) - typed options (`OpenAIOptions`) bound from configuration with `ValidateOnStart`.
- [`src/Api/Contracts/`](src/Api/Contracts/) - DTOs for the public API surface.
- [`src/Api/Data/`](src/Api/Data/) - on-disk artifacts produced by ingest. See [`src/Api/Data/README.md`](src/Api/Data/README.md).

## Services

The pipeline is wired up in [`src/Api/Program.cs`](src/Api/Program.cs).

- [`SopIngestService`](src/Api/Services/Ingestion/SopIngestService.cs) - orchestrates read -> chunk -> embed -> persist, with hash-based idempotency.
- [`FileSopDocumentReader`](src/Api/Services/Ingestion/FileSopDocumentReader.cs) - reads the SOP from disk; tolerates `../`-overshoot in configured paths.
- [`MarkdownChunkingService`](src/Api/Services/Ingestion/MarkdownChunkingService.cs) - heading-aware chunker with size cap, overlap, and TOC skipping; preserves the H1/H2/Hn path on each chunk.
- [`OpenAIEmbeddingService`](src/Api/Services/Infrastructure/OpenAIEmbeddingService.cs) - batches calls to the configured embedding model.
- [`FileVectorStoreService`](src/Api/Services/Infrastructure/FileVectorStoreService.cs) - in-memory vector store persisted as a JSON array, written atomically.
- [`RetrievalService`](src/Api/Services/Retrieval/RetrievalService.cs) - cosine-similarity top-K plus a pre-formatted context block keyed by numbered citation markers.
- [`OpenAIRetrievalChatService`](src/Api/Services/Retrieval/OpenAIRetrievalChatService.cs) - injects the retrieval context, runs the OpenAI tool-calling round-trip, and parses `[N]` markers back into the citation list returned to the UI.
- [`OpenAIChatCompleter`](src/Api/Services/Infrastructure/OpenAIChatCompleter.cs) - thin seam over `ChatClient` so the chat round-trip can be unit-tested with stubs.
- [`SopToolRegistry`](src/Api/Services/Tools/SopToolRegistry.cs) - declares and executes the function-calling tools.
- [`SopSectionsCatalog`](src/Api/Services/Tools/SopSectionsCatalog.cs) / [`SopSectionsGenerator`](src/Api/Services/Ingestion/SopSectionsGenerator.cs) - load and produce the LLM-generated SOP section groupings used by `list_sop_sections`.
- [`PathNormalization`](src/Api/Services/Infrastructure/PathNormalization.cs) - converts backslashes in configured paths to forward slashes so the same configuration works on Windows and Unix.
- [`VectorMath`](src/Api/Services/Infrastructure/VectorMath.cs) - cosine similarity helper.

## Tools (function-calling)

Two tools are exposed to the chat model:

- **`list_sop_sections`** - returns a grouped menu of SOP procedures for discovery prompts. Optional `groupId` accepts a group id, a section number like `"7"`, or free text like `"stock"`.
- **`get_checklist`** - returns the opening / closing / receiving checklist as ordered, deduplicated items grouped by phase (e.g., *"At Opening Time"*).

See the *Tool-calling (implemented)* section in [`RUN_AND_DECISIONS.md`](../RUN_AND_DECISIONS.md) for the rationale and the round-trip flow.

## Local artifacts

Ingest writes three files under [`src/Api/Data/`](src/Api/Data/):

- `vector-store.json` - chunks plus their embeddings.
- `vector-store.meta.json` - source document hash for idempotent re-ingest.
- `vector-store.sections.json` - LLM-generated section groupings consumed by `list_sop_sections`.

All three patterns are gitignored. See [`src/Api/Data/README.md`](src/Api/Data/README.md) for details.

## Tests

xUnit tests under [`tests/Api.Tests/`](tests/Api.Tests/) cover chunking, embedding, the vector store, retrieval, ingest, the sections generator/catalog, the tool registry, the retrieval chat service, and the health/ingest endpoints. Run them with:

```bash
cd backend
dotnet test
```
