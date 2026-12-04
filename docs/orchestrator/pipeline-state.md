# Pipeline state

Read first in every session. Flow: WORKFLOW.md, HANDOFF.md, REAL-MVP-PLAN.md, RUNNING.md, OWNER-CHECKLIST.md. Updated 2026-12-04.

- **Autopilot:** on. On 2026-12-04 the owner approved all recommended changes and asked to complete everything pending without stopping.
- **Yardstick:** `docs/PLAN.md`, reviewed in `docs/findings/plan-vs-reality.md` (about 45 to 50% of the original plan on 2026-12-02).
- **Integration branch:** `feature/jv-w7-integrate` (both repos), merged locally into `feature/jv-mvp`.

## Where we are

- `devlop01` and `main` carry the MVP, W2/W3 and the W5 polish. Nothing is deployed.
- Not yet on `main`: lite runner and its tests, contract gaps with ADR 0006, workspace files API and Project page, coverage tests, natural voice work.
- The lite runner is merged into the wave branch. It is not a sandbox and is not wired to the agent.
- The policy engine source is on `feature/jv-w1-l2-policy`, without tests L2-10/11/12 or a security review.

## Wave W7: close the gaps (recommended order)

1. Workflow engine: planner, coder, tester, reviewer, retries, approval steps (topic 13).
2. Undo: snapshot before each automatic write.
3. Runner wired to the agent, after a security review. Policy engine tests and review.
4. RAG: chunking (3 strategies), embeddings, hybrid search with RRF, citations, RAG eval (topics 6 to 10). Built against in-memory stores and the mock provider first.
5. LLM-as-judge, cost and latency per call and per task, per-task model choice, long-term memory, reviewer agent.
6. Retry with wait on 429, fewer repeat approvals, UI polish.

## Needs the owner (an approval of recommendations does not provide these)

- Deploy: hosting accounts, dashboard secrets, and an edit to `CLAUDE.md` rules 4 and 15.
- Postgres with pgvector (for example a Supabase project) and the Python packages for `ai-service/` if not in `approved-deps.md`.
- Docker switch in `.claude/jv2-allow.json`.
- Outside MCP servers to allow; a GitHub token for pull requests from Jarvis.
- Real iPhone and Android checks (`docs/OWNER-CHECKLIST.md`).

## OpenCode

The dispatcher's micro-jobs write nothing. Direct `opencode run` with a full prompt in its own worktree works (2026-12-02). Verify its output by running the tests.
