# Frontend

React + TypeScript single-page chat for the grocery store SOP assistant. It calls the backend [`/api/ingest`](../backend/src/Api/Controllers/IngestController.cs) and [`/api/chat`](../backend/src/Api/Controllers/ChatController.cs) endpoints, renders assistant messages as Markdown, surfaces numbered citations, and shows which tools the model invoked.

For run instructions and design decisions see [`RUN_AND_DECISIONS.md`](../RUN_AND_DECISIONS.md) at the repo root.

## Features

- **Real ingest** with a status banner and a stats block showing `chunksCreated`, `recordsPersisted`, and the resolved `vectorStorePath` returned by the backend.
- **Markdown chat transcript** rendered with `react-markdown` + `remark-gfm`, so the model can use lists, code spans, and tables freely.
- **Clickable `[N]` citation badges** parsed out of the assistant's Markdown by a small custom remark plugin. Clicking a badge scrolls the corresponding entry in the citations panel into view and highlights it briefly.
- **Citations panel** showing the source heading path, similarity score, and snippet for each citation the model actually referenced.
- **Tools used panel** lists the tools invoked during the last response (`list_sop_sections`, `get_checklist`) with human-readable labels.
- **Sticky sidebar**: citations / tools / ingest panels follow the page as the chat transcript grows.
- **Keyboard send**: `Enter` sends, `Shift+Enter` inserts a newline, and `Ctrl/Cmd+Enter` also sends.
- **Empty-store hint**: if the assistant returns the *"I don't have that in the SOP."* fallback with no citations, the UI shows a yellow status hint suggesting an ingest run.

## Run locally

```bash
cd frontend
npm install
npm run dev
```

The Vite dev server defaults to **http://localhost:5173** and the UI calls the API at **http://localhost:5181**. Override the API base URL via [`.env.example`](.env.example) -> `.env.local`:

```bash
VITE_API_BASE_URL=http://localhost:5181
```

The ingest input is prefilled with `../../../../knowledge-base/Grocery_Store_SOP.md` to match the backend's default content-root-relative path.

## Project layout

- [`src/pages/ChatPage.tsx`](src/pages/ChatPage.tsx) - smart container for chat + ingest state, citation highlighting, and tool-call tracking.
- [`src/components/`](src/components/) - presentational components: `ChatTranscript`, `ChatComposer`, `CitationsPanel`, `IngestPanel`, `ToolsUsedPanel`, `StatusBanner`.
- [`src/services/apiClient.ts`](src/services/apiClient.ts) - typed fetch wrappers for `/api/health`, `/api/ingest`, `/api/chat`.
- [`src/types/chat.ts`](src/types/chat.ts) - shared TypeScript interfaces aligned with the backend DTOs.
- [`src/App.css`](src/App.css) - layout and component styles, including the sticky sidebar and citation highlight.
