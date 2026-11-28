# Pipeline state

Read first in every session; updated at the end of every step. Flow: `WORKFLOW.md`, `HANDOFF.md`, `OPENCODE-PLAN.md`. Lessons: `lessons.md`. Updated 2026-11-28 14:40 IST.

## Done (verified by Claude, on own feature branches, nothing merged, no PRs)
- Web helpers built by OpenCode and verified: stripAnsi (L5-6), dry-run summary (L5-14), formatBytes/Duration (L5-15, 14 tests), run reducer (L5-11, 12 tests), backend wake (L4-6, 5 tests), fixtures-sync (L6-10), gallery index (L6-14). All pushed.
- Mock server: 7/7 tests, pushed (`feature/jv-w1-l6-mockserver`). Fixtures 15 scenarios, API skeleton 7/7, mock provider 27/27, contracts + tools contract, 109 tickets, CI both repos, design preview, 5 P0 functions.
- Safety check 2026-11-28: `main` and `devlop01` untouched in both repos; guard, owner switch and settings unchanged; OpenCode config has default permissions only.

## Needs Claude review before anything counts
- Runner (`feature/jv-w1-l3-runner`, 4 local commits ahead, not pushed): OpenCode committed delete-by-handle, write-handle check and job limits. Still NOT a sandbox (D-034); git-secrets finding failed its job (needs-claude). Security-reviewer pass required.
- REST routes (`feature/jv-w1-l1-routes`, committed locally): approvals, PIN and device files need a personal review.
- Policy engine (uncommitted folder in `.worktrees/jarvis2.0webapi-w1-l2-policy`), contract gaps (2 files uncommitted).

## Pending
- W1: about 92 of 109 tickets. About 45 are React or web-package work blocked on "approve deps"; about 50 are security-gated (Claude); the rest are small OpenCode jobs.
- Owner gates: "approve deps" (decisions 1-6, packages), ownership gaps, policy.json owner-only, ECDSA, fonts and mode colours, hosting accounts.
- Dispatcher: stopped by STOP file; restart with `tools/opencode/run-dispatcher.bat` after queueing more small jobs.
