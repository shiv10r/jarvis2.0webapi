# Pipeline state

Read first in every session. Flow: WORKFLOW.md, HANDOFF.md, OPENCODE-PLAN.md, REAL-MVP-PLAN.md, RUNNING.md. Updated 2026-11-30.

- **Autopilot:** blocked - all planned work that does not need the owner is built, reviewed, merged and on main. Needs the owner (rule 15): say "deploy" (and set the env vars in the host dashboards); set GROQ_API_KEY / GEMINI_API_KEY for the first real model call; choose a Postgres host before the database and accounts wave; flip the Docker switch in jv2-allow.json before the sandbox wave.

## Where we are

The MVP milestone is merged into `devlop01` (API PR #1, web PR #1). `devlop01` was promoted to `main` (API #2, web #2 merged). Everything since is on feature branches in open PRs, waiting for the owner's "merge" (rule 4):

Everything is merged. `main` and `devlop01` hold the same code (2026-11-30 09:20 UTC):

- API: PRs #1 and #5 (milestones), #7 (review fixes) into `devlop01`, then #6 (release) into `main`. Web: PRs #1, #5, #7 into `devlop01`, then #6 into `main`.
- Nothing is deployed. Render has no Jarvis service yet. Deploy is not covered by the standing merge approval.

## What the product does today

Type or speak a request. An agent loop (Groq, then Gemini, then an offline brain) calls safe read-only tools by itself, asks before anything that writes, validates every tool call's arguments against its schema, remembers the last 10 turns of a conversation, and streams every step live. It can search the workspace's documents and answer with citations. Finished runs survive a restart. Any MCP client can use its read-only tools at `/mcp`. Speech to text works in the browser's own engine, or by recording and uploading to the API (Groq Whisper).

## Evidence (2026-11-30)

- API suite no failures; AgentLoop 110 tests; Providers 27; Live providers 20; MockServer 7. Web 79 vitest + 174 node tests; typecheck, build, limits ok.
- Agent eval: 17 golden tasks, success 100%, trajectory 100%, 1.8 steps per task, p95 about 125 ms (`evals/agent/results/latest.json`); proven able to fail.
- Real-browser checks (Playwright, `.cache/playwright`): gallery 36 screenshots (6 sizes x dark/light), memory 3/3, voice 4/4, live API 10/10.
- CI: the .NET suites never ran in CI before (D-054). A `dotnet-tests` job now runs them and the eval.

## Decisions logged this stretch

D-045 device secrets and PIN lockout, D-046 signed grants verified, D-047 delegation, D-048 rate limit and capped store, D-049 memory, D-050 headers and safe logging, D-051 document search, D-052 MCP server, D-053 speech to text, D-054 argument validation, eval and CI, D-055 prompt registry and the MockServer CI gap, D-056 MCP client.

## Next (Claude lane)

1. Done: CI is green on the merged PRs; was: CI is green on API PR #5 (ci and dotnet-tests) and web PR #5. The new dotnet-tests job found and fixed one gap (MockServer tests missing from the solution).
2. Prompt registry is built (D-055); a live A/B needs model keys.
3. FDE-TOPICS.md and STATUS.md are updated; add the prompt registry note to topic 2.
4. Parked: work drawer (needs the runner), device screenshots (owner).

## Needs the owner (rule 15 never delegates these)

- Say "merge" for each open PR by number, then "deploy" if you want it live (hosting accounts and env vars are yours).
- `GROQ_API_KEY` / `GEMINI_API_KEY` as environment variables, for the first real model call and real transcription.
- A Postgres server (for example a free Supabase project) before the database and accounts wave; the Docker switch in `jv2-allow.json` before the sandbox wave.
- Decisions on which outside MCP servers Jarvis may use (Jarvis as an MCP client).

## OpenCode

Dispatcher stopped (file `tools/opencode/STOP`). It produced no file changes in the 2026-11-30 run; Claude took over every job. Re-queue only small one-file jobs.

## Owner end-review list (rule 15)

Decisions 1-6 defaults; the 21 approved packages (Playwright 1.65.1 installed in the web repo); @types packages missing (component typecheck); keys as environment variables; ownership gaps; `policy.json` owner-only; ECDSA grants; fonts and mode colours; hosting accounts; the permission rules added in `.claude/settings.local.json`.
