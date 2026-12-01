# Pipeline state

Read first in every session. Flow: WORKFLOW.md, HANDOFF.md, OPENCODE-PLAN.md, REAL-MVP-PLAN.md, RUNNING.md. Updated 2026-12-02.

- **Autopilot:** blocked - everything left needs the owner (rule 15): say "deploy" for Render/Vercel (the merges are done; no PR is open); set GROQ_API_KEY / GEMINI_API_KEY; choose a Postgres host before the database wave; flip the Docker switch before the sandbox wave; list the outside MCP servers Jarvis may use. All planned code is built, merged to `devlop01` and promoted to `main`; CI is green.

## Where we are

- `devlop01` and `main` carry the MVP, the W2/W3 work and the W5 polish; there are no open PRs in either repo (checked 2026-12-02). Nothing is deployed.
- The local `feature/jv-mvp` branches were fast-forwarded to `origin/devlop01` (they were 97 web / 119 API commits behind), so the wave branch matches what shipped.
- **W1 UI takeover (2026-12-02):** the dispatcher produced nothing in three rounds for L5-7, L5-13 and L4-9, so Claude took them over. Built test-first and pushed: `feature/jv-w1-oc-l5-7` (changes panel + `parseDiff`, 7 tests), `feature/jv-w1-oc-l5-13` (stop/undo controls, 5 tests), `feature/jv-w1-oc-l4-9` (hands-free orb view, 4 tests). Not merged: the shipped W2/W3 UI supersedes the W1 drawer components, and the work drawer stays parked until the runner is wired (RUNNING.md: the runner exists but is not a sandbox and is not wired in).
- The API `h-*` helper branches are stale duplicates: `SchemaValidator`, `StepStateMachine`, `TranscriptFilter` and `UsageTracker` are already in `devlop01`. The `dm-*` demo branches are superseded by the real app. Do not merge either set.
- **Lite runner merged (2026-12-02):** `feature/jv-w1-l3-runner` (7 commits: path/process/output hardening and the 61-test escape + functional suite) was rebased onto `devlop01`, verified (solution builds with 0 warnings; escape 49/49, functional 12/12) and merged into the local `feature/jv-mvp` wave branch. It is still not wired in and not a sandbox (D-034): enabling it waits on the owner's Docker switch. The pending policy engine source is preserved on `feature/jv-w1-l2-policy` (compiles; L2-10/11/12 tests and the security review are still missing).
- **Contract gaps ported (2026-12-02):** the reviewed W0 additions (cancelled ending order, `tool.call` per-phase fields and lifecycle, `AllowedDevice`, preview payloads, TTS ack `kind`, `Completed.ok`) are in `agent-events.md` and `approvals-policy.md`; ADR 0006 records the tool-outcome-versus-step-status decision. The old worktree diff was not committed wholesale (it was based on an earlier contract revision).

## What the product does today

Type or speak a request. An agent loop (Groq, then Gemini, then an offline brain) calls safe read-only tools by itself, asks before anything that writes, validates every tool call's arguments against its schema, remembers the last 10 turns of a conversation, and streams every step live. It can search the workspace's documents and answer with citations. Finished runs survive a restart. Any MCP client can use its read-only tools at `/mcp`. Speech to text works in the browser's own engine, or by recording and uploading to the API (Groq Whisper).

## Evidence

- 2026-12-02: the three W1 branches pass their suites (7 / 5 / 4 tests) and the full web suite passed on their base (115 vitest + 196 node); the ticket acceptance command exits 0. No open PRs in either repo. The lite runner branch was rebased and merged into the wave branch: solution build 0 warnings, runner suite escape 49/49 and functional 12/12.
- 2026-11-30: API suite no failures; AgentLoop 110 tests; Providers 27; Live providers 20; MockServer 7. Web 79 vitest + 174 node tests; typecheck, build, limits ok.
- Agent eval: 17 golden tasks, success 100%, trajectory 100%, 1.8 steps per task, p95 about 125 ms (`evals/agent/results/latest.json`); proven able to fail.
- Real-browser checks (Playwright, `.cache/playwright`): gallery 36 screenshots (6 sizes x dark/light), memory 3/3, voice 4/4, live API 10/10.
- CI: the .NET suites never ran in CI before (D-054). A `dotnet-tests` job now runs them and the eval.

## Decisions logged this stretch

D-045 device secrets and PIN lockout, D-046 signed grants verified, D-047 delegation, D-048 rate limit and capped store, D-049 memory, D-050 headers and safe logging, D-051 document search, D-052 MCP server, D-053 speech to text, D-054 argument validation, eval and CI, D-055 prompt registry and the MockServer CI gap, D-056 MCP client, D-067 code.test is T3 and off by default, D-068 owner lifts the merge hold, D-069 W1 takeover and state refresh.

## Next (Claude lane)

1. Done (2026-12-02): prompt registry note added to FDE-TOPICS topic 2 (D-055); lite runner rebased, tested and merged into the wave branch; pending policy source committed and pushed on `feature/jv-w1-l2-policy`; contract gaps ported with ADR 0006.
2. Parked: work drawer (needs the runner wired; waits on the Docker/sandbox gate), device screenshots (owner), policy engine tests and security review (L2-10/11/12).
3. Everything else needs the owner (below).

## Needs the owner (rule 15 never delegates these)

- Say "deploy" when you want it live (Render and Vercel accounts and env vars are yours; the merges are done).
- `GROQ_API_KEY` / `GEMINI_API_KEY` as environment variables, for the first real model call and real transcription.
- A Postgres server (for example a free Supabase project) before the database and accounts wave; the Docker switch in `jv2-allow.json` before the sandbox wave.
- Decisions on which outside MCP servers Jarvis may use (Jarvis as an MCP client).
- The owner end-review list below, and the real iPhone/Android checks in `docs/OWNER-CHECKLIST.md`.

## OpenCode

Dispatcher stopped (file `tools/opencode/STOP`). The three W1 jobs above were taken over by Claude and pushed; the `h-*` helper work is already in `devlop01`. Re-queue only small one-file jobs.

## Owner end-review list (rule 15)

Decisions 1-6 defaults; the 21 approved packages (Playwright 1.65.1 installed in the web repo); @types packages missing (component typecheck); keys as environment variables; ownership gaps; `policy.json` owner-only; ECDSA grants; fonts and mode colours; hosting accounts; the permission rules added in `.claude/settings.local.json`.
