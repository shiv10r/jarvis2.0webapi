# OpenCode assignment plan (continuous)

Goal: OpenCode is never idle and never stuck. It gets only small jobs, many at a time, each judged by a script. Claude plans, guards and reviews. Written 2026-11-28 (D-036). Tools: `tools/opencode/` (`queue.mjs`, `dispatch.mjs`, `oc.mjs`, `dotnet-gate.mjs`).

## 1. What a job looks like (why it does not get stuck)
- One goal, at most 3 files, one acceptance command, about 150 changed lines. A job that needs more is split before it is queued (the mock server was one big job: 40 minutes, no commit; now 4 jobs of one failing test each).
- The prompt is self-contained: ticket inline, no reads outside the worktree (those are auto-rejected and end the session), no template lookups.
- The builder writes the tests first from the ticket's test table (`--with-tests`); the gate fails if it wrote fewer tests than table rows, edited files outside the ticket, touched forbidden paths, or left a file over 300 lines or a secret.
- 3 rounds: a failed gate is sent back into the same OpenCode session with the exact output. After 3, the job is `needs-claude`.

## 2. How work reaches OpenCode (no human steps)
1. Add `{ tk: 'L5-6' }` (ticket id) or a `promptText` micro-job to `tools/opencode/queue.mjs`.
2. The dispatcher creates the branch and worktree, writes the prompt, runs OpenCode, runs the gate, commits and pushes passing non-sensitive work, and records status in `tools/opencode/status.txt`.
3. Parallelism: up to 3 sessions (`OC_PARALLEL`), light node-only jobs start at 0.6 GB free memory, .NET jobs at 1.5 GB; never two sessions on one folder.
4. Claude reads only finished jobs: `git diff` skim for `done`, real review for `awaiting-claude-review`, a fix or a split for `needs-claude`.

## 3. Who gets what
| Work | Owner | Notes |
|---|---|---|
| Pure functions and helpers (TypeScript, node --test), formatters, reducers, parsers | **OpenCode, light, parallel** | L5-6, L5-14, L5-15, L5-11, L4-6 queued now |
| Mock server, plain REST routes, in-memory stores, fixtures, scripts, gallery, sync | **OpenCode, one micro-job per failing test** | Mock server: 4 micro-jobs queued |
| React components (orb, captions, mode pills, panels) | OpenCode **after "approve deps"** | Needs react, vite, vitest |
| C# helpers with a test table (chunker, state machine, usage tracker, validator, stack detector) | OpenCode | Acceptance rewritten to console tests (`dotnet-gate.mjs`); xunit not approved |
| Router and mock eval cases, scenario packets | OpenCode (Qwen only if memory is free) | Claude curates |
| Contracts, acceptance tests for gated code, policy engine, runner, auth, approvals, grants, redaction, T2/T3 tools, packages, `.claude/`, `AGENTS.md`, `docs/contracts` | **Claude** | Never sent to OpenCode, except fix rounds that Claude reviews |
| Runner fixes (6 findings, D-034) | OpenCode in small jobs, then **Claude review** | `sensitive: true`; never auto-committed |

## 4. Keeping the queue full
Whenever fewer than 4 jobs are pending, Claude adds the next non-gated tickets from `docs/tickets/W1/README.md` (order: lane L5, L4, L2, L3, L1 non-gated). Next batch after the first five: L5-5, L5-7, L5-8, L5-9, L5-13, L4-9, L4-10, L4-13 (need packages), then the C# helpers L3-12, L2-15, L2-3, L2-5, L3-17, L2-18 (need a console-test acceptance each).

## 5. Measuring
`status.txt` (per job round and tokens), `OPENCODE-LOG.txt` per worktree, `token-ledger.md` (paid vs free). A job counts as OpenCode work only if it passed the gate unaided or in at most 2 fix rounds.
