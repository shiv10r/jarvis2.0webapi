# Jarvis 2.0 status

`/start` runs the first stage that is not done. The task-manager updates this file at the end of each stage.

| Stage | Status | Branch | Notes |
|---|---|---|---|
| W0 Kickoff | blocked | feature/jv-mvp | Needs decisions 1–6 in open-decisions.md (incl. package approval) |
| W1 Build (7 lanes) | todo | feature/jv-mvp | Lanes on `feature/jv-w1-<lane>` worktrees |
| W2 Integrate → MVP | todo | feature/jv-mvp | Needs hosting (gate 4); owner review 1 |
| W3 Tracks A–F | todo | feature/jv-w3-<track> | T-A needs Supabase (gate 5); T-E needs Docker and Ollama switches (gates 6, 7) |
| W4 Harden and launch | todo | feature/jv-w4 | |

Stage names S0–S7 in older docs map to waves: S0 = W0; S1 + runner part of S2 = W1; rest of S2 + Code-mode MVP = W2; S3 Build mode, S4, S5, S6 = W3 tracks; S7 = W4.

## Log

- 2026-11-27: Repos cloned into `jarvisv2.0`, `devlop01` created, agent team and `/start` set up, plan v4 written.
- 2026-11-27: Voice design added to PLAN.md §4 and open decisions #17–21; orchestrator decision log started in `docs/orchestrator/`; guard hook tightened; S0 marked blocked on decisions 1–6.
- 2026-11-27: 16 open decisions listed in [open-decisions.md](open-decisions.md), waiting for the owner.
- 2026-11-30: MVP milestone and the release to `main` merged (API #1, #2; web #1, #2). W2 and W3 work (device secrets, signed grants, persistence, memory, document search, MCP server, speech to text, argument validation, agent eval, real CI) is in API PR #5 and web PRs #3, #4, waiting for the owner's merge. Nothing is deployed. See [orchestrator/pipeline-state.md](orchestrator/pipeline-state.md).
- 2026-12-05: W8 merged (API #15, web #17): local git tools (off by default), policy engine rules and 84 tests (not wired), UI polish.
- 2026-12-05: W7 (gap closing against the original plan): workflow engine and Build mode, undo, long-term memory, usage and model per role, LLM-as-judge, retrieval service with hybrid search and its evaluation, usage and memory screens. Not built: wiring the runner, Postgres/pgvector, learned embeddings, git and pull request tools, deploy.
- 2026-12-01: W5 polish and the run-tests tool, all on feature branches (merges held until the owner says, D-065): History, Audit, Settings and paired computers screens with galleries; a banner when an approval waits on another page; PIN and count approvals; `code.test` (T3, off by default, security-reviewed, D-067). Owner checklist: `docs/OWNER-CHECKLIST.md`.
