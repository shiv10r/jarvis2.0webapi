# Original plan vs what exists (honest review, 2026-12-02)

> **Update 2026-12-05 (after waves W7 and W8).** The tables below are the 2026-12-02 picture and are kept for history. "Built" here means tested with scripted or offline models; several items have not been measured with a live model.
>
> | FDE topic | Now |
> |---|---|
> | 1 LLM fundamentals, 2 prompts, 3 tool calling, 11 MCP, 12 agent basics | built (1: no context budget; 12: includes long-term memory) |
> | 4 evaluation and guardrails, 13 workflow, 14 agent quality | built; judge, completion rate and cost per task not measured live |
> | 6 RAG architecture | built, in memory |
> | 7 chunking and embeddings | partial: 3 strategies; embeddings are feature hashing, not a learned model |
> | 8 vector search | partial: cosine plus rank fusion; no pgvector |
> | 9 RAG evaluation | partial: recall, MRR, refusal on a small invented corpus; no faithfulness |
> | 10 RAG applications | partial: document questions with citations; "ask my resume" not built |
> | 5 end-to-end application | partial: not deployed, not checked on a phone |
>
> Also built since: undo, usage screen, local git tools (off by default), policy engine rules and tests (not wired). Still not built: runner wiring and sandbox, Postgres, pull requests, deploy.

Source: `docs/PLAN.md` (architecture table, safety tiers, stages S0 to S7) and `docs/FDE-TOPICS.md` (14 interview topics). Checked against the code on `main` plus the branches pushed today.

**Why earlier percentages were wrong:** they were measured against the shrunk "real MVP" (D-037: chat, read tools, approvals, a web page, no new packages), not against this plan. That MVP is about 90% done. Against the original plan the product is about **45 to 50%** done (estimate). RAG, the Python service, Postgres, the workflow engine, the runner and undo were dropped from the MVP definition and were never reported as missing. They should have been.

## Architecture parts (PLAN section 2)

| Part | Planned | State |
|---|---|---|
| Web app | React 19, TS, Vite, PWA | **Done**, plain styling (polish not started) |
| API | .NET 10, SignalR, auth, audit | **Done** (owner token, device secrets, PIN lockout, audit log) |
| Agent core | provider router, prompt registry, JSON-schema tools, guardrails, agent loop | **Done** (router is failover only; no per-task model choice) |
| Agent core | **workflow engine** (planner, coder, tester, reviewer) | **NOT built** |
| Runner | worker on the owner PC, pairing, lite sandbox, later Docker | **NOT on main.** `src/Jarvis.Runner` is an empty project. A runner exists in an unmerged worktree (`jarvis2.0webapi-w1-l3-runner`), marked "NOT a sandbox", not wired to the agent. Pairing codes and the paired-computers panel exist, but nothing connects |
| Data | in-memory, then Supabase Postgres + pgvector, RLS | in-memory plus optional JSONL files. `src/Jarvis.Data` is empty. **Postgres NOT built** (needs the owner's Supabase) |
| RAG service | Python 3.12, FastAPI, pgvector, hybrid search, citations | **NOT built.** No Python in the repo, no `ai-service/`. Only keyword search (BM25) in C# |
| MCP | server and client | **Done** (inside the API project; `src/Jarvis.Mcp` is empty) |
| Evals | agent, RAG, guardrail evals | agent golden set (17 tasks) with a CI gate **done**; RAG eval, LLM-as-judge, cost and latency dashboard **NOT built** |

## Safety tiers (PLAN section 3)

| Rule | State |
|---|---|
| T0 read automatic | done |
| T1 write in sandbox automatic, **snapshot per step for undo** | automatic writes of plain web files are done; **undo and snapshots NOT built** (the word "undone" exists only as a step state) |
| T2 effects with voice "confirm" and on-screen card | done |
| T3 host actions blocked, PIN allows one | done; the test runner is T3 and off by default |
| Lite sandbox with 20 escape tests | the path jail and its tests are done; the sandbox for running commands is not wired |
| Docker sandbox | **NOT built** (needs the owner's Docker switch) |

## The 14 FDE topics

| # | Topic | State |
|---|---|---|
| 1 | LLM fundamentals (router, per-task model, context budget, cost and latency per call) | partial: failover and usage records; no per-task choice, no dashboard |
| 2 | Prompt engineering (versioned registry, A/B) | done (3 versions); a live A/B needs a longer model run |
| 3 | Structured output and tool calling (schemas, one repair retry) | done |
| 4 | Evaluation, reliability, guardrails | partial: golden set, CI gate, redaction, tiers, breaker, fallbacks; **no LLM-as-judge** |
| 5 | End-to-end LLM application | mostly: local and working; **not deployed**, not checked on a phone |
| 6 | RAG architecture | **NOT built** |
| 7 | Chunking and embeddings (3 strategies compared) | **NOT built** |
| 8 | Vector search (pgvector, hybrid, RRF) | **NOT built** |
| 9 | RAG quality evaluation | **NOT built** |
| 10 | RAG applications ("Ask my projects", "Ask my resume") | **NOT built** |
| 11 | MCP foundations | done |
| 12 | Agent fundamentals (loop, step limits, memory, stop) | mostly: loop, limits, stop, 10-turn memory; **no long-term memory** |
| 13 | Workflow orchestration (state machine, retries, resumable runs) | **NOT built** |
| 14 | Agent quality (trajectory eval, reviewer agent, cost per task) | partial: trajectory score on the golden set; no reviewer agent, no cost per task |

Count: 5 done or mostly done (2, 3, 11, 12, 5), 4 partial (1, 4, 14, and 5 until deployed), **6 not built (6, 7, 8, 9, 10, 13)**.

## Other planned things that are missing

- Code mode on an existing repo: run tests, fix, **open a pull request**: a test runner exists (off by default); no git tools, no PR tool, no fix loop.
- Confirm **and undo** per step; live preview done locally only; staging deploy not done.
- Cost and latency dashboard; OWASP LLM review; device matrix on real phones; demo and Notion pages.
- Stretch (planned as stretch): wake word, local speech on the runner, Tauri shell.

## Recommended order (needs the owner where marked)

1. Finish the end-to-end replay of the owner's sessions and the UI polish (in progress).
2. **Workflow engine** (planner, coder, tester, reviewer, retries, approval steps): topic 13 and the "build an app" promise.
3. **Undo** (snapshot before each automatic write) and wire the runner (needs the existing runner work reviewed and merged).
4. **RAG**: Python service, three chunking strategies, embeddings, hybrid search with citations. Needs the owner's Supabase project (or a local Postgres with pgvector).
5. Evals: LLM-as-judge, RAG eval (recall@k, MRR, faithfulness, refusal), cost per task, dashboard.
6. Docker sandbox (needs the owner's Docker switch), then hardening, phones, deploy (needs the owner).
