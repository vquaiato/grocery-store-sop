# Run instructions and decisions

This file holds **how to run the app locally** and **engineering decisions** for this submission. The top-level [`README.md`](README.md) is intentionally left as the original challenge brief; submission docs live here. The `README.md` files under [`backend/`](backend/README.md), [`frontend/`](frontend/README.md), and [`backend/src/Api/Data/`](backend/src/Api/Data/README.md) are kept up to date with what's actually implemented.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Node.js and npm (for the frontend)

## OpenAI API key (required for the API)

The Web API validates `OpenAI` options at startup (`ValidateOnStart`). The process **exits immediately** if:

- `OpenAI:ApiKey` is missing or still the placeholder value `YOUR_OPENAI_API_KEY`, or
- `OpenAI:ChatModel` or `OpenAI:EmbeddingModel` is empty.

Defaults for the model names live in [`backend/src/Api/appsettings.json`](backend/src/Api/appsettings.json). Override the key using either approach below (do not commit real keys).

### User secrets (recommended for local dev)

From the API project directory:

```bash
cd backend/src/Api
dotnet user-secrets init
dotnet user-secrets set "OpenAI:ApiKey" "YOUR_KEY_HERE"
```

See [Safe storage of app secrets in development in ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets) for details.

### Environment variables

Nested configuration uses double underscores. Example (Unix-style shell):

```bash
export OpenAI__ApiKey="YOUR_KEY_HERE"
```

Then start the API from the same shell.

## Run the backend

```bash
cd backend/src/Api
dotnet run
```

By default the HTTP profile listens on **http://localhost:5181** (see [`backend/src/Api/Properties/launchSettings.json`](backend/src/Api/Properties/launchSettings.json)).

Smoke-test:

```bash
curl -s http://localhost:5181/api/health
```

Optional: use the HTTP request samples in [`backend/src/Api/Api.http`](backend/src/Api/Api.http) if your editor supports them.

## Run the frontend

In a second terminal:

```bash
cd frontend
npm install
npm run dev
```

The Vite dev server typically runs on **http://localhost:5173**. The UI calls the API at **http://localhost:5181** unless you set `VITE_API_BASE_URL` (see [`frontend/.env.example`](frontend/.env.example)).

The chat UI is fully wired: the ingest panel triggers the real `/api/ingest` endpoint and shows chunk/record counts plus the resolved vector-store path; assistant replies are rendered as Markdown with clickable `[N]` citation badges that scroll/highlight the matching item in the citations panel; the tools the model invoked appear in a *Tools used* card in the sidebar.

## Decisions

### Where documentation lives

The top-level [`README.md`](README.md) is the original challenge brief and is intentionally left untouched. Submission-level run steps and design rationale live in this file. The `README.md` files inside [`backend/`](backend/README.md), [`frontend/`](frontend/README.md), and [`backend/src/Api/Data/`](backend/src/Api/Data/README.md) describe what's actually implemented in their respective folders.

### Services folder layout

Service classes under [`backend/src/Api/Services/`](backend/src/Api/Services/) are split into four role-based sub-folders, each mirrored as a sub-namespace (`Api.Services.<Folder>`):

- **`Ingestion/`** — reads, chunks, embeds, and persists the SOP and its derived sections catalog.
- **`Retrieval/`** — turns a user question into vector hits and runs the grounded chat round-trip (including tool calls).
- **`Tools/`** — function-calling tool registry and the SOP sections catalog the tools query against.
- **`Infrastructure/`** — vendor-isolation seams (`IEmbeddingService`, `IChatCompleter`, `IVectorStoreService`) and small utilities (`PathNormalization`, `VectorMath`).

Cross-folder dependencies flow Ingestion/Retrieval/Tools → Infrastructure (and Retrieval → Tools), never the reverse, which keeps Infrastructure as the only stable seam layer.

### Interfaces only when they earn their keep

The backend started with one interface per service (boilerplate-style). After the pipeline stabilized we did one cleanup pass with the rule:

> Add an interface only when at least one of these is true: there is a real second implementation, the interface isolates a `sealed`/hard-to-mock SDK type, or at least one test stubs it.

**Survived** (each pulls real weight in the test suite or as an SDK seam):

- [`IEmbeddingService`](backend/src/Api/Services/Infrastructure/IEmbeddingService.cs) — wraps OpenAI's `EmbeddingClient`; stubbed by `RetrievalServiceTests`, `SopIngestServiceTests`, `IngestEndpointTests`.
- [`IChatCompleter`](backend/src/Api/Services/Infrastructure/IChatCompleter.cs) — wraps OpenAI's `ChatClient`; stubbed by `OpenAIRetrievalChatServiceTests`, `SopSectionsGeneratorTests`, `IngestEndpointTests`.
- [`IVectorStoreService`](backend/src/Api/Services/Infrastructure/IVectorStoreService.cs) — file-IO seam; stubbed by `RetrievalServiceTests`, `SopToolRegistryTests`.
- [`IRetrievalService`](backend/src/Api/Services/Retrieval/IRetrievalService.cs) — composition seam used to test the chat round-trip without real embeddings; stubbed by `OpenAIRetrievalChatServiceTests`.
- [`IToolRegistryService`](backend/src/Api/Services/Tools/IToolRegistryService.cs) — stubbed by `OpenAIRetrievalChatServiceTests`.
- [`ISopSectionsCatalog`](backend/src/Api/Services/Tools/ISopSectionsCatalog.cs) — stubbed by `SopSectionsCatalogTests` and `SopToolRegistryTests`.

**Removed** (one impl, one consumer, no test stubs):

- `IIngestService` → `IngestController` depends on `SopIngestService` directly. `IngestResult` moved to [`SopIngestService.cs`](backend/src/Api/Services/Ingestion/SopIngestService.cs) at namespace level.
- `IRetrievalChatService` → `ChatController` depends on `OpenAIRetrievalChatService` directly.
- `IChunkingService` → `SopIngestService` depends on `MarkdownChunkingService` directly. `PlaceholderChunkingService` (a leftover scaffold class that just threw `NotImplementedException`) was deleted in the same pass.
- `ISopDocumentReader` → `SopIngestService` depends on `FileSopDocumentReader` directly.

The cleanup needed zero test-source edits — the existing tests already constructed these classes concretely.

### OpenAI configuration and startup behavior

- Use the official **OpenAI .NET SDK** (`OpenAI` NuGet package) with strongly typed options in [`backend/src/Api/Configuration/OpenAIOptions.cs`](backend/src/Api/Configuration/OpenAIOptions.cs).
- **Fail fast** on bad configuration instead of registering a fake API key or limping until the first API call fails.

### Embeddings versus chat models

- **Embeddings** turn text into vectors for similarity search (retrieval over SOP chunks).
- **Chat** generates the natural-language answer given conversation and retrieved context.

Both are configured under `OpenAI` because the challenge uses two different model roles even though only one vendor is involved.

### Dependency injection: `OpenAIClient`, `ChatClient`, and `EmbeddingClient`

[`backend/src/Api/Program.cs`](backend/src/Api/Program.cs) registers one `OpenAIClient` plus pre-built `ChatClient` and `EmbeddingClient` singletons bound to the configured model names. That keeps call sites simple (inject `ChatClient` or `EmbeddingClient` directly). An alternative is a single `OpenAIClient` registration and `GetChatClient` / `GetEmbeddingClient` at each use site; functionally equivalent.

### SOP source path resolution

The SOP file path is configured via `Challenge:SourceDocumentPath` in [`backend/src/Api/appsettings.json`](backend/src/Api/appsettings.json), and the `/api/ingest` request can override it per-call via `SourcePath`.

- If the path is **absolute**, the API reads it as-is.
- If the path is **relative**, the API resolves it relative to `IHostEnvironment.ContentRootPath` (the API project's content root) rather than the process working directory. This keeps the default scaffold value (`../../../../knowledge-base/Grocery_Store_SOP.md`) working even when the app is started from a different directory or from tests/CI.
- **`../` overshoot fallback**: if the resolved path doesn't exist, [`FileSopDocumentReader.ResolveAbsolutePath`](backend/src/Api/Services/Ingestion/FileSopDocumentReader.cs) iteratively strips one leading `../` segment at a time and retries. The default `../../../../knowledge-base/...` value is calibrated for `dotnet run` from the bin output directory; the fallback makes it work from `backend/src/Api/` and the repo root too, without requiring callers to know the exact depth.

### Ingest idempotency

`POST /api/ingest` is designed to be safe to call multiple times.

- The service computes a **SHA-256 hash** of the source document content.
- It writes a side-car metadata file next to the vector store JSON: `<vector-store-path>.meta.json`.
- If `ForceReingest=false` and the side-car hash matches the current document **and** the vector store already has records, ingest is skipped and the existing store is reused.
- If `ForceReingest=true` or the hash changed (document edited) or the store is empty, the pipeline re-runs (read → chunk → embed → save).

### Retrieval formatting and empty-store behavior

The retrieval helper (`IRetrievalService`) returns:

- A list of top-K matches (with score + metadata), and
- A **pre-formatted context block** that the chat prompt can inject directly.

**Citations** use numbered markers like `[1]`, `[2]`, … because they are:

- Easier for the model to reproduce verbatim,
- Easy to render in the UI, and
- Decoupled from longer source paths/IDs.

If the vector store is empty (i.e. ingest hasn’t been run yet), retrieval returns an **empty result** and emits a structured **info log**. In a production setting, this should also emit a custom metric (e.g. `retrieval_empty_total`) so engineers can alert on it, rather than surfacing user-facing errors that could drive support pressure.

### Chat (RAG) shape

`POST /api/chat` is implemented as a **retrieval-augmented chat**:

- The retrieval query is the **latest user message only** (not a rewritten multi-turn summary).
- The chat prompt injects the retrieval `ContextBlock` and instructs the model to answer **strictly from SOP context**, emitting numbered citation markers like `[1]`, `[2]` inline.
- The API response returns **only** the citations the model actually referenced via `[N]` markers (the UI is not responsible for deciding which citations apply).

If retrieval returns no context (e.g. ingest hasn’t been run yet), chat still responds but is instructed to say: **“I don't have that in the SOP.”** and returns no citations.

Future evolution: improve retrieval for multi-turn conversations by (a) buffering quick successive messages in an X-second window and (b) using a cheap LLM call to rewrite the buffered history into a standalone retrieval query.

### Tool-calling (implemented)

This submission implements **two** tools, registered in [`backend/src/Api/Services/Tools/SopToolRegistry.cs`](backend/src/Api/Services/Tools/SopToolRegistry.cs) and exposed to the model via OpenAI function-calling.

#### `list_sop_sections`

Handles discovery-style prompts like *"what can you help me with?"* or *"list procedures"*.

- **Why grouped**: a 6–8 item menu is easier to browse than the raw 17 top-level headings (or ~70 subsections) and helps the model guide the user to the right procedure area.
- **Why generated at ingest**: the groupings are produced **once per ingest** by [`SopSectionsGenerator`](backend/src/Api/Services/Ingestion/SopSectionsGenerator.cs) using a small LLM call, and persisted next to the vector store as `vector-store.sections.json`. They automatically refresh if the SOP changes, without hard-coding a taxonomy.
- **Free-text drill-in**: the tool accepts an optional `groupId` string. It can be a group id, a section number like `"7"`, or free text like `"stock"`. [`SopSectionsCatalog.Resolve`](backend/src/Api/Services/Tools/SopSectionsCatalog.cs) walks a deterministic matching order: id → section number → label/description substring → keyword match. When a group is resolved, the response includes its label, description, and list of section headings; otherwise the response repeats the menu so the model can re-prompt.

#### `get_checklist`

Returns a structured checklist (opening / closing / receiving) reconstructed from the corresponding SOP section.

- **Why a dedicated tool**: checklists are exact, ordered, repeatable. Going through normal RAG over chunk text risks the model skipping or paraphrasing items. `get_checklist` parses `- [ ]` items directly out of the relevant chunks and returns them grouped by phase (e.g., *"At Opening Time"*, *"At Close"*).
- **Inputs**: `checklistType` (id or alias such as `opening`, `start-of-day`, `closing`, `delivery`) and an optional `phase` filter. Aliases live in `SopToolRegistry.ChecklistSpecs`.
- **Output shape**: the tool returns the checklist label, source section, and an ordered list of phases, each with `item_count` and numbered `items`. If the checklist isn't recognized or the store hasn't been ingested, the response includes the available `checklist_types` so the model can ask a clarifying question.
- **Deduplication**: the same SOP section can be split across multiple chunks, so the parser deduplicates items per `(checklistType, phase, normalized text)` to avoid repeats across chunk boundaries.

#### Chat round-trip

When `UseTools=true` (default), [`OpenAIRetrievalChatService`](backend/src/Api/Services/Retrieval/OpenAIRetrievalChatService.cs) lets the model choose tool calls via `ChatToolChoice.CreateAutoChoice()`. If the model calls a tool, the API executes it, appends results as `ToolChatMessage` entries, and performs another model call to produce the final answer. A small **iteration cap** (default 3) prevents unbounded loops. The names of the tools the model actually invoked are returned in `ChatResponse.ToolCalls` for the UI to display.

### Frontend UX decisions

A handful of small choices in the React app deserve explicit notes:

- **Markdown rendering**: assistant messages are rendered with `react-markdown` + `remark-gfm` so the model can use lists, code spans, and tables freely. The chat composer textarea remains plain text. See [`frontend/src/components/ChatTranscript.tsx`](frontend/src/components/ChatTranscript.tsx).
- **Citation badges**: a small custom `remark` plugin (in `ChatTranscript.tsx`) rewrites `[N]` markers in the assistant's Markdown into `citation://N` links, which are then rendered as clickable `.citation-badge` buttons. Clicking a badge scrolls the matching `<li>` in the citations panel into view and applies a highlight class for ~1.5s. This makes the grounding both visible and navigable, while keeping the response shape simple — the API still returns numbered `Citations[]` and the UI never has to guess which citations apply.
- **Sticky sidebar**: the citations / tools / ingest sidebar uses `position: sticky` so it follows the page as the chat transcript grows. The earlier scroll-the-transcript-only layout was easier to implement but lost context when scrolling back through long answers.
- **Keyboard send**: pressing **Enter** sends the message; **Shift+Enter** inserts a newline. **Ctrl/Cmd+Enter** is also accepted for muscle memory from other chat tools. See [`frontend/src/components/ChatComposer.tsx`](frontend/src/components/ChatComposer.tsx).
- **Real ingest stats**: the ingest panel surfaces `ChunksCreated`, `RecordsPersisted`, and the resolved `VectorStorePath` returned by the backend, instead of a generic success toast.
- **Empty-store hint**: if the assistant returns the *"I don't have that in the SOP."* fallback with no citations, the UI shows a yellow status hint suggesting the user run ingest, rather than letting the message look like a content failure.

### Configuration path normalization

`Challenge:VectorStoreJsonPath` and similar config values store **relative paths with forward slashes** in [`backend/src/Api/appsettings.json`](backend/src/Api/appsettings.json) (for example, `"Data/vector-store.json"`). Earlier iterations used `"Data\\vector-store.json"`, which on macOS/Linux was treated as a literal filename containing a backslash — the artifact ended up named `Data\vector-store.json` directly under `backend/src/Api/` instead of inside the `Data/` folder.

The fix is two layers:

- **Source of truth**: `appsettings.json` uses forward slashes, which .NET handles correctly on Windows too.
- **Defensive normalization**: every call site that reads a configured path goes through [`PathNormalization.NormalizeConfiguredPath`](backend/src/Api/Services/Infrastructure/PathNormalization.cs), which replaces any `\` with `/` before path resolution. This keeps the system tolerant of values pasted in from environment variables or other config sources without requiring contributors to remember the rule.

We deliberately did **not** swap to `Path.DirectorySeparatorChar` here. That property is OS-specific and would produce different artifact paths on Windows vs Unix; we want the configured path to mean the same thing everywhere, and only the in-process resolved absolute path to be OS-specific (which `Path.GetFullPath` handles for us).

### Next for production

If this POC graduated to a real internal tool, the priorities would be:

1. **Real vector store**: replace the local JSON store with pgvector / Qdrant / Azure AI Search, and add a hybrid (BM25 + vector) retriever. The current cosine-only search is good enough for ~70 chunks but degrades on broader corpora and short keyword queries.
2. **Multi-turn retrieval rewrite**: buffer rapid successive user messages in a small time window, and use a cheap LLM call to rewrite the buffered turns into a standalone retrieval query. Today the retrieval query is the latest user message only, which can miss context like *"and what about closing?"* after a question about opening.
3. **Eval harness**: a fixed set of SOP questions with expected sections / citations / tool calls, run on every PR. Without it, regressions in chunking, prompts, or tool descriptions are invisible until users notice.
4. **Observability**: structured logs are already in place; add metrics (`retrieval_empty_total`, `tool_calls_total{name}`, `chat_latency_ms`, `embedding_tokens_total`) and OpenTelemetry traces around the chat round-trip so tool-calling loops and slow embeddings are debuggable.
5. **Auth + rate limiting + per-tenant isolation**: the current API has no auth at all, which is fine for a POC but blocking for any deployment. A multi-store deployment would also need per-store vector partitions.
6. **Document lifecycle**: support multiple SOP documents, scheduled re-ingest on source change (or a signed ingest webhook from a CMS), and a UI affordance to surface the last ingest timestamp + source hash.
