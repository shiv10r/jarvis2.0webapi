# Pipeline state

- **Autopilot:** on (CLAUDE.md rule 0; Stop hook .claude/hooks/autopilot.mjs). Standing merge approval for v2.0 per rule 4 (D-033).
- **2026-11-30 status:** MVP milestone is MERGED to main (PR #1, #2 in both repos). Open: W2 PR #3 (into devlop01) and W3 PR #4 (stacked on #3) in both repos; CI green on #3. code-reviewer and security-reviewer passes on #3 are running; merge #3 only after both are clean (rule 4), then retarget and merge #4. OpenCode (rule 16): 10 easy helper jobs queued on feature/jv-oc-helpers, dispatcher running.

Read first in every session. Flow: WORKFLOW.md, HANDOFF.md, OPENCODE-PLAN.md, REAL-MVP-PLAN.md, RUNNING.md. Updated 2026-11-29.

## Where we are
The MVP milestone is assembled, verified and in review.
- **PRs (owner merges, nothing else may):** API https://github.com/shiv10r/jarvis2.0webapi/pull/1 and web https://github.com/shiv10r/jarvisv2.0webapp/pull/1, both `feature/jv-mvp-milestone` into `devlop01`. CI green, mergeable, clean.
- **Evidence:** API 131 tests (Api 44, AgentLoop 39, Providers 27, Live providers 14, MockServer 7), 0 build warnings, limits ok. Web 66 vitest + 164 node tests, build, typecheck (library layer), limits ok, e2e 10/10.
- **Independent security review of the sensitive code I wrote** (agent loop, tools, grants, caller identity, approval integration): running; verdict goes into D-044 before the owner is told it is safe to merge.

## What the product does today
Type or speak a request; an agent loop (Groq, then Gemini, then an offline brain) calls safe read-only tools by itself and asks for approval before anything that writes; every step streams live; replies are spoken by the browser; installable PWA; owner-token login. See RUNNING.md.

## OpenCode
Dispatcher STOPPED (file tools/opencode/STOP). It delivered: 5 pure helpers, fixtures sync, gallery, mock server fixes, plan steps, transcript view, terminal panel. It produced nothing on chips, markdown answers, tablet and desktop layouts, voice playback queue, work drawer, and four pure C# helpers; those are parked. Restart with `tools/opencode/run-dispatcher.bat` after removing STOP, and only with small one-file jobs (see OPENCODE-PLAN.md and lessons).

## Next (Claude lane)
1. Apply the security review's findings; re-run suites; update the PRs.
2. Runner: write-race and spawn-race fixes (it fails closed on missing caps now); stays off until real isolation exists.
3. Parked UI: layouts, chips, work drawer, voice playback queue; device screenshots (owner).
4. A real model call once the owner sets GROQ_API_KEY or GEMINI_API_KEY.
5. Database and accounts (later wave).

## Owner end-review list (rule 15)
Decisions 1-6 defaults; the 21 approved packages; @types packages missing (component typecheck); keys as environment variables; ownership gaps; policy.json owner-only; ECDSA grants; fonts and mode colours; hosting accounts; the two PRs ("merge" per PR number); deploy.
