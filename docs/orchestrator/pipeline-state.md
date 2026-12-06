# Pipeline state

Read first in every session. Flow: WORKFLOW.md, HANDOFF.md, REAL-MVP-PLAN.md, RUNNING.md, OWNER-CHECKLIST.md. Updated 2026-12-04.

- **Autopilot:** blocked - waves W7 to W9 are merged into `devlop01`. Two things are needed from the owner: (1) a go-ahead to spend more tokens on the three unstarted plan items (context budget, code-aware chunking, rerank; they need nothing else), after the owner raised token use; (2) the owner-gated items below (sandbox switch, database and package install, live model runs, GitHub token, deploy, phone checks).
- **Yardstick:** `docs/PLAN.md`, reviewed in `docs/findings/plan-vs-reality.md` (about 45 to 50% of the original plan on 2026-12-02).
- **Integration:** one `feature/jv-w7-<topic>` branch per item, merged locally into `feature/jv-mvp`.

## Where we are

- `devlop01` and `main` carry the MVP, W2/W3 and the W5 polish. Nothing is deployed.
- Merged into `devlop01` on 2026-12-05 (API #14, web #16): lite runner (not wired), project view, workflow engine and Build mode, undo, usage and model-per-role, long-term memory, LLM-as-judge, retrieval service with `docs.search` over it, CI jobs for runner and Python tests.
- The policy engine source is on `feature/jv-w1-l2-policy`, without tests L2-10/11/12 or a security review; nothing calls it.

## W7 progress

| Item | State |
|---|---|
| Workflow engine, plan approval, retry/resume, Build UI | done |
| Undo for file writes | done |
| Retry on busy models, cost and latency per call and role, model per role | done |
| Long-term memory; LLM-as-judge (not run live) | done |
| Retrieval: 3 chunking strategies, hybrid search, citations, refusal, retrieval eval | done on the standard library, in memory |
| Usage and memory screens | done |
| Security and code review of W7, screenshot gallery, milestone PRs | done and merged |
| Policy engine: rule file and tests (not wired) | done and merged |
| Local git tools (off by default) | done and merged |
| UI polish | done and merged |
| Runner wired to the agent | blocked: needs the sandbox container switch (the lite runner is not a sandbox) |
| Opening pull requests from Jarvis | needs a GitHub token (owner) |

## Needs the owner (an approval of recommendations does not provide these)

- Deploy: hosting accounts, dashboard secrets, and an edit to `CLAUDE.md` rules 4 and 15.
- Postgres with pgvector, and an OK to install the approved Python packages from a committed requirements file.
- One OK for live model calls (judge calibration, workflow completion rate, faithfulness).
- Docker switch in `.claude/jv2-allow.json`.
- Outside MCP servers to allow; a GitHub token for pull requests from Jarvis.
- Real iPhone and Android checks (`docs/OWNER-CHECKLIST.md`).

## OpenCode

The dispatcher's micro-jobs write nothing. Direct `opencode run` with a full prompt in its own worktree works (2026-12-02). Verify its output by running the tests.
