# Real MVP plan (no new packages)

Decided 2026-11-28 (D-037). Owner: "I want a real product MVP; you do all the things; keys I will do at the end." The exact package approval ("approve deps") was not given, so the MVP is built on a stack that needs none. React stays an optional later upgrade.

## Definition of done (real MVP)
You open the web app on your phone or laptop, type or speak a task, a real model (Groq, Gemini as backup) plans it, safe read-only steps run, anything that writes or runs code asks for your approval first, and the answer comes back on screen and by voice. Login with a personal token. Keys are set as environment variables by the owner at the end; every test runs on mocks.

## Stack
- API: .NET 10 minimal API and SignalR from the shared framework. Model calls use plain `HttpClient` (Groq and Gemini REST), no SDK packages.
- Web: plain ES modules and CSS tokens, installable PWA (manifest + service worker), speech through the browser (SpeechRecognition and speechSynthesis).
- Tests: console test projects with plain asserts and `node --test`.

## Work packages (OpenCode unless marked Claude)
| # | Package | Who |
|---|---|---|
| 1 | Demo web client against the mock server (frames, reducer, ui, shell, hub, app, smoke) | OpenCode, running |
| 2 | Groq provider (HTTP, streaming) with a fake HTTP handler in tests | OpenCode |
| 3 | Gemini provider (HTTP, streaming) with a fake HTTP handler in tests | OpenCode |
| 4 | Provider registry from environment variable names (mock when a key is absent) and a no-live-calls test | OpenCode, Claude reviews |
| 5 | Agent loop: route, plan, tool call, repeat, final reply; mock-testable | Claude |
| 6 | Read-only tools (read, list, search) behind the policy engine | OpenCode, Claude reviews |
| 7 | Policy engine finish and security review | Claude |
| 8 | Real API runs endpoint wired to the agent loop and SignalR events (replaces the mock) | OpenCode, Claude reviews |
| 9 | Personal-token login and device header | Claude |
| 10 | Web client switched from the mock to the real API, PWA manifest and service worker | OpenCode |
| 11 | Write and run tools only behind a confirmation card (T2); runner stays "not a sandbox" until Docker | Claude |
| 12 | Hosting: build only protected branches (devops), then deploy when the owner says "deploy" | owner gate |

## Order
2, 3, 4, 6 and 10 run in parallel with 5 and 7. Then 8, then 9, then 11. The owner sets `GROQ_API_KEY` and `GEMINI_API_KEY` at the end and tries one live run.

## Honest limits
No Docker sandbox yet, so code execution always needs confirmation. Free-tier model limits apply. Live calls only after the owner sets the keys and says so.

## Parallel lanes, join points and takeover (so nobody waits)

Two lanes run at the same time. At fixed join points Claude takes the finished OpenCode output and builds on it; if a job is late, Claude takes it over.

| Lane | Claude (critical path, sensitive) | OpenCode (bulk, small jobs) |
|---|---|---|
| A. Model and agent | Agent loop (done, 11/11), then tool registry with the policy adapter | Groq, Gemini, provider registry |
| B. Safety | Real token and device validation, ECDSA single-use grants, policy engine finish, re-review of route fixes | Route fixes: PIN method, atomic decide, lockout, idempotency |
| C. API | Wire the agent loop into the runs endpoint and SignalR events | Remaining plain routes, tests |
| D. Web | Browser test of the demo, then switch it from mock to real | Demo client pieces, PWA manifest and service worker |

**Join points (integration branches, local merges only):**
1. **J1, providers in:** when pv-registry is done, bring the provider branch into the agent-loop branch; run one scripted end-to-end test through the real registry on mocks.
2. **J2, demo client in:** when dm-smoke is done, merge the dm-* branches into `feature/jv-w1-demo-mvp`, run the smoke test and the browser check.
3. **J3, real API:** `feature/jv-w1-real-api` = skeleton + fixed routes + providers + agent loop + my auth and grants; the runs endpoint calls the loop.
4. **J4, web to real:** point the web client at the real API with the mock still selectable; one real scenario end to end (owner keys set).

**While waiting, Claude always has a lane item:** in order A (tool registry), B (auth and grants), C (API wiring). No idle waiting.

**Takeover rule:** if an OpenCode job has not finished within two 12-minute rounds, or is `needs-claude`, Claude takes it over right away, finishes it inline, and marks the job closed so the dispatcher skips it. The takeover is recorded in the token ledger so the free/paid split stays honest. Claude never waits for a stalled job.
