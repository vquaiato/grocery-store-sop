# Run instructions and decisions

This file holds **how to run the app locally** and **engineering decisions** for this submission. The repository `README.md` files are left as the original challenge or scaffold text.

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

## Decisions

### Where documentation lives

Run steps and design notes are maintained **here** so existing `README.md` files in the repo stay unchanged as challenge or scaffold copy.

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

The SOP file path is configured via `Challenge:SourceDocumentPath` in [`backend/src/Api/appsettings.json`](backend/src/Api/appsettings.json).

- If the configured path is **absolute**, the API reads it as-is.
- If the configured path is **relative**, the API resolves it relative to `IHostEnvironment.ContentRootPath` (the API project's content root) rather than the process working directory. This keeps the default scaffold value (`../../../../knowledge-base/Grocery_Store_SOP.md`) working even when the app is started from a different directory (or from tests/CI).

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

### Tool-calling scope (planned)

Tool definitions and function-calling are required by the challenge rubric, but the **concrete tool** is intentionally **deferred** until after ingest and RAG chat work, so we do not implement an example tool only because it appeared in the challenge README. The fallback if nothing better emerges is a retrieval-shaped tool (for example `search_sop_chunks`) so the model’s tool use is observable and useful.

### Tool-calling (implemented)

This submission implements **one** tool: `list_sop_sections`.

- **Why this tool**: it handles discovery-style prompts like “what can you help me with?” by presenting a grouped menu of SOP procedures, instead of forcing retrieval over chunk text for a non-specific question.
- **Why grouping**: a 6–8 item menu is easier to browse than the raw 17 top-level headings (or ~70 subsections) and helps the model guide the user to the right procedure area.
- **Why generated at ingest**: the groupings are created **once per ingest** (and persisted next to the vector store) so they automatically update if the SOP changes, without hard-coding a taxonomy into the codebase.
- **Free-text drill-in**: the tool accepts an optional `groupId` string. This can be a group id, a section number (like `\"7\"`), or free text like `\"stock\"`; resolution uses a deterministic matching order: id → section number → label/description substring → keyword match.
- **Chat round-trip**: when `UseTools=true`, chat allows the model to choose tool calls. If the model calls a tool, the API executes it, appends tool results as `ToolChatMessage` entries, and performs a second model call to produce the final answer. A small **iteration cap** prevents unbounded loops.
