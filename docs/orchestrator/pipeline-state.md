# Pipeline state

Read first in every session. Flow: WORKFLOW.md, HANDOFF.md, OPENCODE-PLAN.md, REAL-MVP-PLAN.md, RUNNING.md, OWNER-CHECKLIST.md. Updated 2026-12-01.

- **Autopilot:** blocked - deploy needs the owner: (1) edit `CLAUDE.md` rule 4 ("Deploy is not covered"), rule 15 ("Never delegated: deploying") and rule 0 clause (b) so deploy is allowed; (2) create the Render and Vercel accounts and enter the secrets in their dashboards (`docs/OWNER-CHECKLIST.md`); (3) set `GROQ_API_KEY` (and optionally `GEMINI_API_KEY`) in the API repo `.env` (git ignores it); (4) check once on a real iPhone and Android phone. Everything else in the MVP is built, reviewed, tested and on `main`.

## Where we are

- API and web `main` contain the whole W5 milestone (API #12 and #13, web #14 and #15, merged 2026-12-01 under rule 4 and D-068; CI green, code reviews clean). No PR is open. Nothing is deployed.
- Open feature branches with small work not yet merged: `feature/jv-w5-runlocal` (API, `scripts/run-local.ps1` launcher and this file). OpenCode helper branches exist in the web repo (`feature/jv-oc-helpers`, pure helper functions, not needed for the MVP).

## What the product does today

Type or speak a request in the web app. An agent loop (Groq, then Gemini, then an offline brain) calls safe read-only tools by itself, asks before anything that writes, remembers the last 10 turns, and streams every step live. History, Audit, Settings and paired computers screens exist; PIN and count approvals work; a banner shows when an approval waits on another page; any MCP client can use the read-only tools at `/mcp`. `code.test` (run dotnet, npm or node tests) exists but is off by default, tier T3 (PIN, desktop, Owner mode), Windows only, three security-reviewer passes (D-067, D-068).

## Not built, on purpose or waiting

- The web app offers only Ask mode, so `code.test` (Owner mode) cannot be reached from the screen yet; it needs a mode switch and a deliberate owner decision.
- Opening a GitHub pull request from Jarvis (needs a GitHub token, the owner decides).
- Real sandbox (Docker switch in `jv2-allow.json`), Postgres and accounts (owner picks the host), outside MCP servers (owner chooses which).
- Not seen on a real phone yet; the device screenshot galleries are from a desktop browser.

## Evidence (2026-12-01)

- Web: 134 vitest, 285 node tests, build and 300-line check clean. API: Jarvis.Api.Tests 31/31, Jarvis.AgentLoop.Tests all passed (18 code.test tests), real-API script 10/10, CI green on all four PRs.
- Galleries: 30 History/Audit/Settings/Runners screens and 32 approval-card shots (dark and light, five sizes), reviewed by eye.

## Decisions logged this stretch

D-064 merge log, D-065 merge hold (lifted by D-068), D-066 W5 polish, D-067 `code.test` T3 and off by default, D-068 owner lifts the merge hold and security gate status.

## OpenCode

Dispatcher runs (one only); its small helper jobs mostly report "no changes made" and none are needed for the MVP. Claude verifies any output by running its tests before use.
