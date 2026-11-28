# Pipeline state

Read first in every session; updated at the end of every step. Flow: `docs/WORKFLOW.md`. Lessons: `lessons.md`.

- **Wave:** W0 done except owner gates; W1 backend started without packages (2026-11-28).
- **Done and pushed (own branches, not merged, no PRs yet):** contracts + fixes (`feature/jv-w0-contract-fixes`), tools contract (`feature/jv-w0-tools`), 109 W1 tickets (`feature/jv-w0-tickets`), CI for both repos (`feature/jv-w0-ci`, reviewed and fixed), router eval seed (`feature/jv-w0-evals`, Qwen drafts curated), design + preview (web `feature/jv-mvp`), P0 pilot branches (P0-3 and P0-5 security reviewed; P0-5 fixed and pushed).
- **Running (cap 4):** API skeleton `feature/jv-w1-l1-skeleton`; policy engine `feature/jv-w1-l2-policy` (security gate); lite sandbox runner `feature/jv-w1-l3-runner` (security gate, escape suite 49/49 green, three high review findings still open, uncommitted); scenario fixtures + validator `feature/jv-w1-l6-fixtures`.
- **Queued:** mock model provider (`feature/jv-w1-l2-providers`, worktree exists), then Qwen queue from `docs/tickets/W1/README.md` (likely shrinks: Qwen 3B passed 1 of 5).
- **Open gates (owner):** (a) type "approve deps" or "all defaults" for decisions 1-6 and packages: blocks the web app (React, Vite, SignalR client), xunit, Playwright. (b) ownership gaps in the W1 README: `src/features/auth/` for L4, test file for policy fixtures, `evals/` project. (c) architect's questions: owner-only `policy.json`, ECDSA grants (recommended yes). (d) design choices: fonts, mode colours. (e) merge: one PR per lane, owner says "merge" per PR number.
- **Next:** close the runner's three high security findings or get owner acceptance of them as lite-sandbox limitations; security-review the policy engine; merge finished feature branches into `feature/jv-mvp` locally; then the next lane tickets.
