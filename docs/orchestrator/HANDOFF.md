# Handoff: how to continue (for the next orchestrator session or model)

Written 2026-11-28 by the Opus orchestrator before the owner switched to Sonnet. Read this, then `pipeline-state.md`, `lessons.md` and the newest entries of `decisions.md`.

## 1. How work runs now (the loop)

1. **Claude plans and guards:** contracts, acceptance tests, sensitive code (policy, runner, auth, approvals, grants, redaction, secrets, packages), reviews. Nothing else.
2. **OpenCode builds, driven by a script, not by the owner:** `node tools/opencode/dispatch.mjs` (or double-click `tools/opencode/run-dispatcher.bat` so it survives a Claude session ending). It reads `tools/opencode/queue.json`, runs headless OpenCode sessions (`OC_PARALLEL`, default 2, but use **1** on this 16 GB machine: three sessions left 0.4 GB free), and when a session stops it runs the next step itself: free scope check (`oc.mjs check` when the job has a `ticket`), then the job's acceptance command. Pass: commits leftovers and pushes the feature branch (never main/devlop01). Fail: sends the failure back into the same OpenCode session, up to 3 rounds, then `needs-claude`. Jobs marked `sensitive` stop at `awaiting-claude-review` and are never committed by the script.
3. **Status without tokens:** `tools/opencode/status.txt` (one line per job), `tools/opencode/state.json` (resumable), `<worktree>/OPENCODE-LOG.txt` (what OpenCode said and each gate result).
4. **Claude checks only finished jobs:** for `done` read the diff briefly; for `awaiting-claude-review` do a real review (security-reviewer agent only for security-gated code); for `needs-claude` fix it or split the ticket.
5. **Adding work:** create a worktree and branch (`git -C <repo> worktree add ../.worktrees/<repo>-<id> -b feature/jv-<wave>-oc-<id> <base>`), write `OPENCODE-PROMPT.txt` there (allowed files, forbidden list, exact task, acceptance command; `node tools/opencode/oc.mjs prompt <ticket.md> <worktree>` builds it from a ticket), append a job to `queue.json`, start the dispatcher. Never paste prompts by hand and never wait for the owner to type "commit".

Do not: run more than 3 Claude agents at once; launch an agent for work a script or OpenCode can do; send a security-gated ticket to OpenCode unless it is a fix round followed by Claude review; detach OpenCode with `( ... &)` in bash (it failed with `uv_spawn`; use the dispatcher or `run_in_background`).

## 2. What is running right now

Dispatcher started 2026-11-28 08:59 IST with three jobs:
- `w1-l6-mockserver` (mock server replaying the 15 scenarios; worktree has partial uncommitted work from an earlier run).
- `w1-l1-routes` (finish the REST routes; 15 uncommitted files from an agent that died on the usage limit).
- `w1-l3-runner-fixes` (sensitive: six open findings from D-034; will stop at `awaiting-claude-review`).
If the Claude session ended, restart with `tools/opencode/run-dispatcher.bat`; finished jobs are skipped.

## 3. Next steps, in order

1. When the dispatcher reports: review `awaiting-claude-review` (runner fixes) against the six items in `.worktrees/jarvis2.0webapi-w1-l3-runner/REPORT.md` "Update 2"; each fix must have a test that fails before and passes after. Runner stays NOT a sandbox (D-034).
2. Routes: read the approval, PIN and device files personally before merging (sensitive part of an otherwise OpenCode job).
3. Policy engine (`.worktrees/jarvis2.0webapi-w1-l2-policy`, uncommitted, sensitive): Claude finishes it inline, then security-reviewer.
4. Contract gaps (`.worktrees/jarvis2.0webapi-w0-contract-gaps`, 2 files edited, uncommitted): Claude finishes the 10-item list from the fixtures and tickets agents, plus "running agent-written code is T2" (D-034) and the provider choices recorded in the providers report.
5. Merge verified feature branches into `feature/jv-mvp` locally (skeleton, providers, fixtures, mock server, routes, contract fixes, tools contract, tickets, CI, evals, orchestrator docs). One big PR per repo per milestone only (CLAUDE.md rule 12); the owner says "merge".
6. Queue the next OpenCode jobs from `docs/tickets/W1/README.md` (branch `feature/jv-w0-tickets`): non-gated T-OC and T-Sonnet tickets first (L1-5, L1-9, L1-10, L1-11, L1-19, L6-2, L6-5, L6-10, L6-14). Their acceptance commands use `dotnet test` (xunit), which is not approved: rewrite acceptance to the console test projects until the owner approves packages.

## 4. Owner gates still open

- "approve deps" or "all defaults" for decisions 1–6 and the package list: blocks the web app (React, Vite, SignalR client), xunit and Playwright. The auto-mode check correctly refused to treat "all set, proceed" as approval.
- Ownership gaps (auth folder for L4, policy fixtures test location, evals project): recommended answers in the W1 README.
- Architect questions: owner-only `policy.json` after W1, ECDSA grants (recommended yes to both). Design: fonts, mode colours.
- Hosting accounts (decision 7) before devops sets "no deploy from feature branches".

## 5. Numbers to keep honest

- Overall progress: about 8 to 10% (W0 about 85%, W1 about 9%). No runnable app yet; only the static preview `jarvisv2.0webapp/docs/screens/preview.html`.
- Paid Claude subagent tokens so far: about 952k measured, plus unknown for the 5 agents that died and this orchestrator. See `token-ledger.md`.
- Qwen 3B: 1 of 5 pilot tickets, 26 of 63 phrases kept, cannot load while builds run. Use only for one tiny pure function.
- OpenCode: works and is free; its "done" claims have been wrong twice (runner), so the gate and review always decide.
