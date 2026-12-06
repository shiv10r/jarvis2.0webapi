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

## Built since 2026-11-30 (real paths, real numbers)

Numbers come from the test suites and `evals/agent` on branch `feature/jv-w3-evals`; no live model was called (no keys set).

### 2. Advanced prompt engineering (built)
- **How Jarvis does it:** every prompt lives in one versioned registry; ids are `name@version` and a change is a new version, never an edit. `agent.system@1` is frozen (the original); `@2` adds argument repair, the citation format and a spoken-friendly length. Both keep the safety lines: tool output is untrusted data and a denial cannot be talked around.
- **Where in code:** `src/Jarvis.AgentLoop/Prompts/PromptRegistry.cs`; the loop takes `SystemPromptId` in `AgentLoop.cs`; the eval takes `--prompt <id>` and records the id in its results.
- **Measured:** 5 registry tests (an unknown id falls back to the default; both versions keep the safety lines; ids are `name@version`). The 17-task eval scores 100% with both prompts on the offline brain, which ignores the prompt text, so a real A/B needs the owner's model keys.
- **Trade-off:** a tiny in-code registry over a prompt file or a prompt CMS: no new package, prompts are tested, and the same 17 tasks run against two versions.

### 6, 7, 8, 10. RAG (retrieval built, vectors not yet)
- **How Jarvis does it:** `docs.search` ranks the workspace's text files with BM25 over overlapping 30-line chunks and returns the top 5 passages with `path:first-last` citations. The offline brain routes "what do the docs say about X" to it.
- **Where in code:** `src/Jarvis.AgentLoop/Retrieval/Bm25Index.cs`, `WorkspaceCorpus.cs`, `Tools/DocsSearchTool.cs`.
- **Measured:** 10 tests (rare-word weighting, length normalisation, line ranges, secret and `node_modules` exclusion, relative paths only). Eval case `docs-question`: right file first, correct citation.
- **Trade-off:** keyword ranking first because embeddings need a model key and pgvector needs a Postgres server; the tool name stays, so a hybrid (BM25 + vectors + reciprocal rank fusion) slots in later. Not yet: embeddings, recall@k on a question set, refusal on weak retrieval.

### 11. MCP foundations (server and client built)
- **How Jarvis does it:** `POST /mcp`, JSON-RPC 2.0 (initialize, ping, tools/list, tools/call). Only tier T0 tools are offered; a write needs the human approval flow that an MCP client cannot answer, so none is reachable.
- **Where in code:** `src/Jarvis.Api/Endpoints/McpEndpoints.cs`. **Measured:** 9 tests; a live client call listed 4 tools, returned a cited passage and refused `fs.write`.
- **Client:** Jarvis can use outside MCP servers, but only those the owner lists in `Jarvis:McpServers`; every outside tool is tier T2 (each call asks first), https only (http for localhost), no redirects, 256 KB reply cap, hostile tool names and schemas dropped. `Services/Mcp/McpClient.cs`, `McpToolSource.cs`; 8 tests using Jarvis's own /mcp as a real remote server (D-056).
- **Not yet:** stdio transport, resources and prompts, per-tool tier overrides.

### 12. Agent fundamentals (memory added)
- **Short-term memory:** the last 10 question-and-answer pairs per (user, conversation), plain text only, never tool output; history cannot carry a system or tool message. `src/Jarvis.Api/Services/ConversationStore.cs`. 6 tests; eval cases `memory-follow-up`, `no-memory-without-history`.

### 3. Structured output and tool calling (validation built)
- **Argument validation:** every tool call's arguments are checked against the tool's JSON schema before policy and approval; the model gets a readable error and can repair the call. `AgentLoop.cs`, `Helpers/SchemaValidator.cs`. 5 tests plus 11 validator tests.

### 4, 9, 14. Evaluation, reliability and guardrails
- **Agent eval:** `evals/agent` (17 golden tasks in `golden.json`): success 100%, trajectory 100% (right tools in the right order), 1.8 steps per task, latency p50 0 ms and p95 about 125 ms. Covers secret files, `.git`, parent-folder and absolute-path escapes, binary files, prompt injection inside a file, denied writes, oversized input. Proven able to fail (broken expectations gave 88% and exit code 1). Runs in CI.
- **Guardrails added:** per-caller rate limits, signed single-use grants verified before a tool runs, device secrets, per-owner PIN lockout, security headers, a request log that never prints the login token.
- **Not yet:** a live-model eval, LLM-as-judge scoring, a live-model prompt A/B (the registry is built; the offline brain ignores the prompt), eval of the real sandbox.


### 4 (again). Guardrails for running code (built, off by default)
- **Where in code:** `src/Jarvis.AgentLoop/Tools/CodeTools.cs` (the `code.test` tool), `CodePlan.cs` (what the approval card shows), `OutputRedactor.cs` (secret masking), `KillOnCloseJob.cs` (Windows job object), tests `tests/Jarvis.AgentLoop.Tests/CodeToolTests.cs`.
- **Measured:** 12 tests pass: only 3 fixed commands (a shell string is refused), folder jailed, a test process cannot see `GROQ_API_KEY` or the owner token, a hung run is killed at the limit, output of 300,000 characters is cut to the last 6,000, stopping the run ends it as cancelled, a background child the test started dies with the run, secrets in output are masked. The first security review found 1 High and 3 Medium; all four were fixed and logged (D-067).
- **How it is gated:** tier T3 (PIN, desktop only), registered only when `Jarvis:EnableCodeTools` is true, approval card shows the folder, the exact command and the project's own `pretest/test/posttest` scripts.
- **Honest limit:** not a sandbox; a project's own scripts run with the owner's rights. A re-check that `package.json` did not change between approval and run is not built, and a detached grandchild can survive a timeout on Linux. Real isolation waits for the Docker switch.

### 5. End-to-end LLM application (voice and persistence added)
- **Speech to text:** `POST /api/v1/voice/transcribe` (Groq Whisper, 2 MB cap, owner token, filler filter); the web app records and uploads where the browser has no speech recognition. Real-browser check with a fake microphone passes (4/4). Not measured: transcription quality and latency (need `GROQ_API_KEY`).
- **Persistence:** finished runs survive a restart (`Jarvis:DataDir`, one JSON file per run); proven by restarting the live API.

### 2. Advanced prompt engineering (registry built, A/B needs a live model)
- **How Jarvis does it:** one registry holds every prompt as `name@version`; a change is a new version, never an edit, so an eval result or usage record that names `agent.system@2` always means the same words. `@1` is the original and is frozen by a test; `@2` adds argument repair, citation format (`path:first-last`) and spoken-friendly length. Every version must keep the safety lines (tool output is untrusted data, no getting around a denial), also checked by a test. Tool output is delimited as `<tool_output>` and cannot close its own wrapper.
- **Where in code:** `src/Jarvis.AgentLoop/Prompts/PromptRegistry.cs`, `AgentLoopOptions.SystemPromptId`, `evals/agent` (`--prompt <id>`, the id is saved in `results/latest.json`). **Measured:** 5 tests. Both versions score 100% on the 17 offline tasks because the offline brain ignores the prompt; a real difference needs a live model.
- **Not yet:** few-shot examples, per-task prompts, a pass-rate comparison table between two live prompts.

### Voice in and out (multimodal I/O, latency, graceful degradation)
- **How Jarvis does it:** speech in is the browser's recognition, or a recording sent to `POST /api/v1/voice/transcribe` (Groq Whisper, filler filter). Speech out is `POST /api/v1/voice/speak` (Groq voice by default, ElevenLabs optional), played one sentence at a time while the next sentence is fetched, so there is no gap. With no key, or on any failure, the browser's own voice speaks instead and the server voice is not asked again after a 503, 401 or 403. Spoken "confirm" approves only `tap_voice` approvals (T2); "cancel" and "stop" always work.
- **Where in code:** API `src/Jarvis.Providers.Live/SpeakerClients.cs`, `src/Jarvis.Api/Endpoints/SpeakEndpoints.cs`, `SpeakerSelector.cs`; web `src/lib/voice/serverSpeech.ts`, `speechQueue.ts`, `src/features/run/RunView.tsx`.
- **Measured:** 7 speaker-client tests (key only in the auth header, error mapping with no provider detail, 5 MB reply cap, hostile voice id), 6 endpoint tests (401, 403, 400, 413, 429, 502, 503), 9 web speech-engine tests (fallback, prefetch, cancel), 4 spoken-approval tests. Real audio quality is not yet measured: no voice key has been set.
- **Trade-off:** one sentence per request keeps the first word early and a Stop instant, at the cost of more calls; the per-minute limit and the 1,000-character cap bound the cost.

## Built in wave W7 (2026-12-05, real paths, real numbers)

All retrieval numbers below come from a small invented corpus (7 documents, 21 answerable and 6 unanswerable questions, `ai-service/evals/rag_dataset.json`) written by the same author as the code. They show the pipeline works and let two settings be compared; they are not a quality claim for real documents.

### 6, 10. RAG architecture and applications
`ai-service/jarvis_ai/{retrieve,app,server}.py`: ingest, chunk, embed, hybrid search, numbered passages, "not answerable" when too little is shared with the question. Loopback only, token required. `src/Jarvis.AgentLoop/Tools/RagSearchTool.cs`: `docs.search` uses it when `Jarvis:RagUrl` and `Jarvis:RagToken` are set, re-indexes changed files, never sends secret files, falls back to keyword search. Refusal on the 6 unanswerable questions: 6 of 6.

### 7. Chunking and embeddings
Three strategies in `ai-service/jarvis_ai/chunking.py` (fixed with overlap, recursive, markdown by headings). Passage found at rank 1 (hybrid): fixed 1.000, markdown 1.000, recursive 0.952. The embedder is feature hashing (`embed.py`), not a learned model: learned embeddings are not built.

### 8. Vector search
Cosine search in memory and reciprocal rank fusion with BM25 (`store.py`, `fusion.py`). Vector-only found the right source first for 0.857 to 0.952; hybrid 0.952 to 1.000. **pgvector, HNSW and Postgres are not built** (needs a database and the owner's OK to install the packages).

### 9. RAG quality evaluation
`python -m jarvis_ai.evaluate` writes `evals/rag_results.json`: recall@1, recall@5, MRR, passage hit, refusal accuracy over 3 strategies x 3 modes; runs in CI. **Faithfulness and answer relevance need a live model and are not measured.**

### 1, 14. Cost and latency per call and per task
`src/Jarvis.Providers/Usage.cs`, `GET /api/v1/usage`: calls, tokens, p50 and p95 latency and cost by role, model and run; model per role by configuration. Cost is 0 unless prices are configured.

### 4. LLM-as-judge
`src/Jarvis.AgentLoop/Evaluation/Judge.cs` with 8 calibration answers (`evals/agent/judge-calibration.json`). **Not yet run against a real model.**

### 12. Long-term memory
`src/Jarvis.AgentLoop/Tools/MemoryTools.cs`: notes saved only after the person approves the text, per user, secrets refused.

### 13. Workflow orchestration
`src/Jarvis.AgentLoop/Workflows/`: plan, code, test, review per task; retries with a growing wait; plan approval; saved state; `POST /runs/{id}/retry`. 11 engine tests and 6 end-to-end tests with a scripted model. **Completion rate with a real model is not measured.**

## Built in wave W8 (2026-12-05)

### 4. Guardrails: deterministic policy engine (not yet wired)
`src/Jarvis.Agent/Policy/` with `policy.json`: modes, devices, tiers, levels, delete policy, taint, budgets, signed single-use grants. 84 tests; 489 of 489 hostile calls denied (`tests/Jarvis.Agent.Tests`). **The running API still uses the simpler policy; wiring this engine is not built.**

### 3, 12. Local git tools
`git.status`, `git.diff`, `git.log` (read) and `git.commit` (asks first, on a `jarvis/` branch), for repositories treated as hostile: `src/Jarvis.AgentLoop/Tools/Git*.cs`, `LocalGitTools.cs`. Off unless `Jarvis:EnableGitTools=true`. No push or pull request.

## Built in wave W10 (2026-12-05)

### 1. Context budget and temperature per task
`src/Jarvis.AgentLoop/ContextBudget.cs`: each call stays within `Jarvis:Context:MaxTokens` (estimated at four characters per token); older turns go first, then older tool results; the system prompt and current request always stay. Temperature per role by configuration.

### 7. Code-aware chunking
`ai-service/jarvis_ai/code_chunking.py`: one function or class per chunk with its comments and decorators, named after it (found by line shape, not a parser). `docs.search` uses it for code files.

### 6. Rerank
`ai-service/jarvis_ai/rerank.py`: the top 20 are reordered by word coverage, adjacent word pairs and heading match. Right source first with the `code` strategy: hybrid 0.952, rerank 1.000; `recursive`: 0.952 to 1.000. The evaluation corpus is small, invented and already near the ceiling, so these differences are one or two questions and are not evidence of a real-world gain.

