# Approved dependencies

The root `AGENTS.md` says no external code is installed without the owner's approval. Agents install only packages marked **approved** here, from lockfiles. The guard hook blocks ad-hoc installs.

**State: approved under CLAUDE.md rule 15 (owner delegated 2026-11-28: "claude can do recommended state in current repo, dont wait for approval, will review at the end"; confirmed "you were correct"). Owner reviews at the end.**

## Web app (`jarvisv2.0webapp`, npm)

| Package | Why | Stage | State |
|---|---|---|---|
| react, react-dom (19) | UI | S0 | approved |
| typescript (5.9) | Types | S0 | approved |
| vite (8), @vitejs/plugin-react | Build and dev server | S0 | approved |
| @microsoft/signalr | Real-time agent stream | S1 | approved |
| react-markdown, remark-gfm | Render agent replies and citations | S1 | approved |
| vitest, jsdom | Unit tests | S1 | approved |
| @playwright/test (+ Chromium download into `.cache/playwright`) | Device-matrix tests and screenshots | S1 | approved |

All except vitest, jsdom and Playwright are the same packages Jarvis v1 uses.

## API (`jarvis2.0webapi`, NuGet)

| Package | Why | Stage | State |
|---|---|---|---|
| Microsoft.AspNetCore.OpenApi | API description for contract tests | S1 | approved |
| Microsoft.AspNetCore.SignalR.Client | Runner connects to the API | S2 | approved |
| xunit, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk | Tests | S1 | approved |
| Npgsql | Postgres access (same as v1) | S4 | approved |
| ModelContextProtocol (official C# SDK) | MCP server and client | S6 | approved |

## RAG service (`ai-service/`, pip, Python 3.12)

| Package | Why | Stage | State |
|---|---|---|---|
| fastapi, uvicorn | Service | S4 | approved |
| pydantic | Typed requests and structured output | S4 | approved |
| psycopg[binary], pgvector | Postgres + vector search | S4 | approved |
| httpx | Calls to embedding providers | S4 | approved |
| pytest | Tests | S4 | approved |

Embeddings come from an API (Gemini) or local Ollama once allowed, so no large ML packages are needed.

## Voice samples tool (`jarvisv2.0/tools/voice-samples/`, pip, local only)

Approved by the owner on 2026-11-27 ("Local Kokoro"), for making the design page's voice clips and trying Kokoro as the free local voice (#19). Installed into `jarvisv2.0/.cache/venv-tts`; never shipped.

| Package / file | Why | State |
|---|---|---|
| kokoro-onnx (brings onnxruntime, espeak-ng loader, numpy) | Local neural text to speech | approved |
| soundfile | Write WAV files | approved |
| Kokoro v1.0 model + voices file (one-time download from the kokoro-onnx GitHub release into `.cache/kokoro/`) | Model weights | approved |

## CI (GitHub Actions)

| Action | Why | State |
|---|---|---|
| actions/checkout, actions/setup-node, actions/setup-dotnet, actions/setup-python (pinned major versions) | Standard CI setup | approved |
