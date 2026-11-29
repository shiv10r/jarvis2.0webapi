# FDE topics in Jarvis 2.0

Each forward deployed engineer topic maps to a real Jarvis feature, a place in the code, a number we measure, and interview notes. The docs-writer fills "Where in code" and "Measured" with real paths and numbers as stages finish.

| # | Topic | Jarvis feature | Stage | Measured |
|---|---|---|---|---|
| 1 | LLM fundamentals | Model router: per-task model choice, context budget, temperature, token/cost/latency per call | S1 | Cost and latency per task type |
| 2 | Advanced prompt engineering | Versioned prompt registry: system, role, few-shot, delimited tool output, A/B in evals | S1 | Pass rate per prompt version |
| 3 | Structured output and tool calling | JSON-schema tool registry, provider-neutral tool calls (Claude, Gemini, OpenAI-compatible), validation with one repair retry | S1–S2 | Valid-output rate, repair rate |
| 4 | LLM evaluation, reliability and guardrails | Golden command set, LLM-as-judge rubric, CI eval gate; guardrails: input/output filters, PII redaction, risk tiers, timeouts, fallbacks, circuit breaker | S2, S5 | Eval pass %, blocked-attack %, fallback rate |
| 5 | End-to-end LLM application | The product: voice, API, agent, sandbox, UI, traces, deploy | S1–S3 | Speech-to-first-word latency, task success % |
| 6 | RAG architecture | Ingest, chunk, embed, store, retrieve, rerank, answer with citations; refuse when retrieval is weak | S4 | Answer faithfulness |
| 7 | Chunking and embeddings | Three strategies compared: fixed with overlap, recursive by headings, code-aware by function | S4 | Recall@k per strategy |
| 8 | Vector search | pgvector HNSW, cosine, hybrid with Postgres full-text and reciprocal rank fusion, project filters | S4 | Recall@k, p95 query time |
| 9 | RAG quality evaluation | Recall@k, MRR, faithfulness, answer relevance, refusal on unanswerable questions | S5 | All four, tracked per change |
| 10 | RAG applications | "Ask my projects", "Ask my resume" (interview prep), docs Q&A with citations | S4 | Task success on a question set |
| 11 | MCP foundations | Jarvis as an MCP server (run in sandbox, search projects, list runs) and as an MCP client for outside servers | S6 | Tools callable from Claude Desktop/Code |
| 12 | Agent fundamentals | Plan, act, observe loop; tools; short-term run state and long-term memory; step and budget limits; stop | S2 | Steps per task, loop-limit hits |
| 13 | Workflow orchestration | "Build an app" as a state machine: planner, coder, tester, reviewer; retries; human approval steps; resumable runs | S3, S6 | Completion %, resume success |
| 14 | Agent quality and output | Trajectory eval (right tools, right order), reviewer agent scores diffs, tests pass, cost and latency per task | S5 | Trajectory score, success %, cost/task |

## Topic notes

Each topic gets a section in this shape:

### N. Topic name
- **What it is:** two sentences.
- **How Jarvis does it:** feature and design choice.
- **Where in code:** paths, filled in as built.
- **Measured:** numbers, filled in as built.
- **Interview questions:** three likely questions, each with a short answer grounded in this code.
- **Trade-offs:** what was chosen over what, and why.

The owner's FDE Tracker in Notion (Weeks 1 and 2: model selection, prompt engineering, RAG architecture, chunking and embeddings, vector search, RAG evaluation) is background; Jarvis turns those exercises into one product.

## Built so far (real paths, real numbers, 2026-11-29)

Only topics that exist in code are listed. Everything is on `feature/jv-mvp-milestone` in both repos. Numbers come from the test suites on that branch, not from live model runs (no keys set yet).

### 12. Agent fundamentals (built)
- **How Jarvis does it:** a plan, act, observe loop. The model proposes tool calls, a policy function decides each one (allow, ask a human, deny), results go back to the model as untrusted data, and the loop stops on a plain answer, the step limit or a stop request.
- **Where in code:** `src/Jarvis.AgentLoop/AgentLoop.cs`, `Types.cs`, `Tools/`.
- **Measured:** 39 tests, including: tool output wrapped as data; an exception's message never reaches the model (only its type); output truncated at 8,000 characters; step limit stops a runaway loop; cancellation reaches a loop that is waiting for a human.
- **Trade-off:** one small loop with typed events beat a framework: every step is testable with a scripted fake model and no network.

### 3. Structured output and tool calling (partly built)
- **Where in code:** `src/Jarvis.Providers/Models.cs` (`ToolSpec`, `ToolCall`), `src/Jarvis.Providers.Live/GroqProvider.cs` (OpenAI-style streamed tool calls rebuilt from fragments), `GeminiProvider.cs` (function calls), `src/Jarvis.AgentLoop/Tools/`.
- **Measured:** 14 provider tests with a fake HTTP handler. Tools in the contract: 31 (`docs/contracts/tools*.md`); built: fs.read, fs.list, fs.search (T0) and fs.write (T2).
- **Not yet:** JSON-schema validation of model output (ticket L2-5).

### 1. LLM fundamentals: model routing and failover (built)
- **Where in code:** `src/Jarvis.Providers/ProviderRouter.cs` (ordered failover, first-token deadline 8 s, circuit breaker opens after 3 failures for 30 s), `Mock/MockProvider.cs`, `src/Jarvis.Providers.Live/ProviderRegistry.cs` (Groq, then Gemini, then the offline brain, chosen by key name).
- **Measured:** 27 router and mock tests (a provider that hangs and ignores cancellation fails over in under 2 s) plus 14 live-provider tests.
- **Trade-off:** the live providers sit in a separate assembly so the mock assembly can be proven to reference no HTTP type at all (a test asserts it).

### 4. Reliability and guardrails (partly built)
- **Where in code:** `src/Jarvis.AgentLoop/Tools/Workspace.cs` (path jail), `src/Jarvis.AgentLoop/Grants/` (ECDSA P-256 single-use grants), `src/Jarvis.Api/Services/ApprovalStore.cs` and `Endpoints/ApprovalEndpoints.cs` (nonce, proof method per approval kind, atomic decide, PIN lockout), web `src/lib/redact.ts` (PII redaction).
- **Measured:** the jail refuses `..`, absolute and drive paths, Windows device names and trailing dots, secret file names, `.git` and a real junction pointing outside (read and write); 50 parallel uses of one grant give exactly 1 winner; a wrong nonce cannot approve or cancel; redaction handles 100,000-character input in under 10 ms after a security review found a 17-23 second slowdown (fixed). Two independent security reviews found and fixed: PIN bypass by tap proof, caller identity taken from headers, double approval, PIN lockout reset, idempotency scope.
- **Not yet:** the sandbox escape suite for a real sandbox (the runner is not one), eval-based guardrail scoring.

### 5. End-to-end LLM application (built, local)
- **Where in code:** API `src/Jarvis.Api/` (runs, live events over SignalR, approvals, stop), web `src/features/run/RunView.tsx`, `src/lib/realtime/hubClient.ts`, installable PWA in `public/`.
- **Measured:** API 131 tests, web 66 vitest and 164 node tests, 10 end-to-end checks against the live API (`scripts/e2e-real.mjs` in the web repo).
- **Not yet:** latency numbers (speech to first word) and task success on a golden set; both need a live model.
