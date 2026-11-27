# Jarvis 2.0 plan (v4)

Updated 27 November 2026. Owner approves; the orchestrator runs it with `/start`. Status lives in [STATUS.md](STATUS.md); FDE coverage in [FDE-TOPICS.md](FDE-TOPICS.md).

## 1. Product

Jarvis 2.0 is a voice-first AI agent. You speak a task ("build me a todo app with a dark theme", "run the tests and tell me what failed", "what did I build for auth last month?"). It plans the task, does it inside a sandbox on your computer, and reports back by voice and on screen. The phone works as a remote control; Windows and Linux run the runner.

It doubles as the owner's portfolio for **forward deployed engineer** roles: every FDE topic (LLM fundamentals, prompting, structured output and tool calling, evaluation and guardrails, RAG, vector search, MCP, agents, workflows, agent quality) is a working, measured feature with interview notes.

## 2. Architecture

```mermaid
flowchart LR
  PH[Phone PWA] --> FE[React web app<br/>Vercel + Netlify]
  DS[Desktop PWA] --> FE
  FE --> API[.NET 10 API on Render<br/>REST + SignalR AgentHub]
  API --> AG[Agent core<br/>router, prompts, tools,<br/>guardrails, workflows]
  AG --> LLM[Groq, Gemini, Claude<br/>local Qwen later]
  AG --> RAG[Python RAG service<br/>chunking, embeddings,<br/>hybrid search]
  RAG --> DB[(Supabase Postgres<br/>+ pgvector)]
  API --> DB
  MCP[Jarvis MCP server<br/>+ MCP client] --- AG
  RUN[Runner on owner PC] -- outbound SignalR --> API
  RUN --> SBX[[Sandbox<br/>lite jail, then Docker]]
```

| Part | Tech | Repo folder |
|---|---|---|
| Web app | React 19, TypeScript, Vite, CSS Modules + DESIGN.md tokens, SignalR client, PWA | `jarvisv2.0webapp/src` |
| API | .NET 10 minimal APIs, SignalR, auth (adapted from v1), audit log | `src/Jarvis.Api` |
| Agent core | Provider registry and router, prompt registry, JSON-schema tools, guardrails, agent loop, workflow engine | `src/Jarvis.Agent` |
| Runner | .NET 10 worker, pairing, lite sandbox, later Docker | `src/Jarvis.Runner` |
| Data | In-memory (MVP), then Supabase Postgres + pgvector with migrations and RLS | `src/Jarvis.Data` |
| RAG service | Python 3.12, FastAPI, pgvector, hybrid search, citations | `ai-service/` |
| MCP | MCP server exposing Jarvis tools; MCP client for outside servers | `src/Jarvis.Mcp` |
| Evals | Agent, RAG and guardrail evals on mocks and fixtures | `evals/` |

## 3. Safety tiers

| Tier | Examples | Rule |
|---|---|---|
| T0 read | read files, search, git status | Automatic |
| T1 write in sandbox | edit files, build, test | Automatic, snapshot per step for undo |
| T2 effects | install in sandbox, network, start a server, git push | Voice "confirm" + on-screen card |
| T3 host | outside the sandbox, settings, credentials | Blocked; owner PIN allows one action |

Tool output and retrieved text are data, never instructions. "Jarvis, stop" kills a run. Every tool call is audited.

## 4. Timeline (recalculated for the parallel agent team)

Up to 6 developer agents run at once in separate worktrees, after the architect fixes contracts and folder ownership. Times are wall-clock estimates, not commitments.

| Stage | What ships | Agents in parallel | When (estimate) |
|---|---|---|---|
| **S0 Kickoff** | Approvals check, contracts, tickets, CI, DESIGN.md tokens, solution and app skeletons | architect, task-manager, devops, ui-ux-designer | Fri 27 Nov, 1 h |
| **S1 Core** | API, auth, AgentHub; model router with structured output and tool calling; prompt registry; app shell; push-to-talk voice; test harness | backend-dev, ai-engineer, frontend-dev, ui-ux-designer, qa-engineer, devops | Fri 27 Nov, 4 h |
| **S2 Agent and sandbox** | Agent loop, tiers, confirm and undo, kill switch, runner + lite sandbox, guardrails, eval set v1, escape tests | backend-dev, ai-engineer, frontend-dev, qa-engineer, security-reviewer | Fri night to Sat early, 3 h |
| **S3 Build by voice, MVP ship** | Workflow engine (planner, coder, tester, reviewer), live preview, gallery, PR, staging deploy | ai-engineer, backend-dev, frontend-dev, qa-engineer, devops, docs-writer | **Sat 28 Nov by noon: MVP** |
| **S4 RAG** | Python service, 3 chunking strategies, embeddings, pgvector hybrid search with citations, "Ask my projects" and "Ask my resume" | ai-engineer, backend-dev, frontend-dev, devops | Sat 28 Nov afternoon |
| **S5 Evals and reliability** | RAG eval (recall@k, MRR, faithfulness, refusal), agent trajectory eval, LLM-as-judge, CI eval gate, guardrail tests, cost and latency dashboard | ai-engineer, qa-engineer, frontend-dev | Sat 28 Nov evening |
| **S6 MCP and real sandbox** | Jarvis MCP server and client, Docker sandbox, local Qwen, resumable workflows in Postgres | ai-engineer, backend-dev, devops, security-reviewer | Sun 29 Nov morning |
| **S7 Hardening and launch** | OWASP LLM review, device matrix, FDE interview notes, Notion, demo, production release | security-reviewer, qa-engineer, docs-writer, devops, ui-ux-designer | **Sun 29 Nov evening: full product** |

Was 26 to 31 days (first plan), then 7.5 days, then two weekends. Moved to stretch (next weekend if not done): wake word, local speech on the runner, Tauri desktop shell, polished demo video.

What the dates need: package approval before S0; hosting by S3; Supabase by S4; Docker and Ollama switches by S6; two 20-minute owner reviews a day; a 10-minute real-phone check per UI stage.

## 5. Owner gates and blockers

| # | Item | Needed by | State |
|---|---|---|---|
| 1 | Clone repos into `jarvisv2.0` | S0 | Done |
| 2 | Approve packages in [approved-deps.md](approved-deps.md) | S0 | Waiting |
| 3 | Caches inside `jarvisv2.0/.cache` | S0 | Done (`.claude/settings.json` env) |
| 4 | New Vercel, Netlify and Render services; owner adds API keys | S3 | Waiting |
| 5 | New Supabase project with pgvector | S4 | Waiting |
| 6 | Docker allowed (root AGENTS.md + `.claude/jv2-allow.json`) | S6 | Waiting |
| 7 | Ollama (local Qwen) allowed, same way | S6 | Waiting |
| 8 | Merge and deploy | each PR | Owner says "merge" / "deploy" |

## 6. Delivery rules

Branch from the latest `origin/devlop01`; MVP stages share `feature/jv-mvp`, later stages use `feature/jv-<stage>`; agents use `feature/jv-<stage>-<agent>` in worktrees and are merged locally after review. One PR per repo at the MVP and at the full product. Tests and evals never spend paid tokens.
