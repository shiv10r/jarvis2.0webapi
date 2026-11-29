# W1 tickets (Build wave)

Written by the task-manager on 28 November 2026 from `docs/PLAN.md` (W1), `docs/contracts/` and `docs/OPENCODE-GUIDELINES.md`. Template: [../TEMPLATE.md](../TEMPLATE.md). Each file is one ticket: one goal, named files, a test table and one acceptance command. Ticket ids are `L<lane>-<n>` (the JV number is in brackets inside each file).

**110 tickets:** L1 19, L2 23, L3 17, L4 17, L5 15, L6 14, L7 5. **Tiers:** T-Opus 28, T-Sonnet 53, T-OC 20, T-QW 9. **Security gate:** 50 tickets (`security-reviewer` before merge).

## Lanes and streams

One stream per lane; no two streams edit the same folder (checked against `docs/contracts/ownership.md`). Lanes start together on mocks; only the dependencies in the ticket list below order work inside or across lanes.

| Lane | Stream | Agent | Repo | Owns (from ownership.md) | Tickets |
|---|---|---|---|---|---|
| L1 | API | backend-dev | jarvis2.0webapi | `Jarvis.sln`, `src/Jarvis.Contracts/`, `src/Jarvis.Api/`, `src/Jarvis.Data/`, `tests/Jarvis.Api.Tests/`, `tests/Jarvis.Data.Tests/` | 19 |
| L2 | Agent core | ai-engineer | jarvis2.0webapi | `src/Jarvis.Agent/`, `tests/Jarvis.Agent.Tests/`, `fixtures/model/`, `evals/` | 23 |
| L3 | Runner | backend-dev #2 | jarvis2.0webapi | `src/Jarvis.Runner/`, `tests/Jarvis.Runner.Tests/`, `fixtures/runner/` | 17 |
| L4 | Shell and voice | frontend-dev | jarvisv2.0webapp | `src/app/`, `src/features/shell,orb,voice/`, `src/lib/contracts,realtime,api,audio/` | 17 |
| L5 | Work panels | frontend-dev #2 | jarvisv2.0webapp | `src/features/approvals,work,transcript,chips/`, `src/lib/work/` | 15 |
| L6 | QA and mocks | qa-engineer | both | `src/Jarvis.MockServer/`, `tests/Jarvis.MockServer,Contracts,Security.Tests/`, `fixtures/scenarios,policy,audio,tts/`; web `e2e/`, `src/mocks/`, `scripts/` | 14 |
| L7 | Voice spike | ai-engineer #2 | jarvis2.0webapi | `spikes/voice-latency/` only | 5 |

Branches: Sonnet and Opus tickets are committed on the lane branch `feature/jv-w1-<lane>` (worktree `.worktrees/<repo>-w1-<lane>`). T-OC and T-QW tickets get their own branch `feature/jv-w1-oc-<id>` or `feature/jv-w1-qw-<id>` and worktree, as in OPENCODE-GUIDELINES section 4. Claude writes and commits the tests of every T-OC and T-QW ticket before the builder starts.

### Critical path

1. **Hour 0 to 0.5:** L1-1 creates the solution with every project as a stub. Nothing in L1 to L3 and L6 starts before it.
2. **Hour 1:** L1-2 and L1-3 (C# contracts) and L4-2 and L4-3 (TS contracts and AgentClient) are pushed first; other lanes code against them.
3. **Parallel:** L2 policy engine (L2-8 to L2-12), L3 sandbox (L3-4 to L3-6), L1 auth (L1-6 to L1-8), L4 shell, L5 panels on fixtures, L6 mock server, L7 harness.
4. **Join:** L1-14 (approvals) needs L2-12; L1-17 (runs) needs L2-13 and L1-16; L6-6 and L6-7 (escape tests) need L3-4 to L3-6.
5. **Exit:** all acceptance commands green, escape suite 100% blocked, red-team set 100% denied, gallery for the shell and approval screens, then W2 integration.

### Ownership notes (the orchestrator decides)

- **L4-15 login screens** use `src/features/auth/`, which no lane owns in `ownership.md`. Proposed: assign it to L4 for W1.
- **L6-8 policy fixtures** need a test file in `tests/Jarvis.Agent.Tests/` (L2's folder). Proposed: L2 owns the test file, L6 owns the fixtures; each writes its half.
- **L2-19 evals** adds an `evals/` project; only L1 edits the solution, so L2 asks L1 to add it.
- **L1-1** needs xunit approved in `approved-deps.md` before the test projects can compile real tests.

## Owner gates (flagged tickets)

| Gate | Tickets | What the owner must do first |
|---|---|---|
| New packages (NuGet or npm) | L1-1 (xunit), L3-1 (SignalR client), L4-1 (react, vite, typescript), L4-4 (@microsoft/signalr), L5-12 (react-markdown, remark-gfm), L6-12 (@playwright/test) | Mark the package approved in `docs/approved-deps.md`; the orchestrator edits `package.json`, the lockfile and `*.csproj` |
| Container sandbox | none in W1 (S6, gate 6) | n/a; L3-7 documents the lite-sandbox network limit |
| Ollama / Qwen | Qwen queue below (run through packets, no agent access needed) | Start the local Qwen chat; set `ollama: true` only if agents should run it directly (gate 7) |
| Supabase | none in W1 (in-memory data, L1-9) | n/a until the persistence wave |
| Live model calls and keys | L7-2 (Azure TTS), L7-3 (Kokoro local runtime), L7-4 (Groq Whisper and router); L6-11 guards the opposite | Owner approves the calls and sets key values in their own environment; no agent reads them |
| Merge | every ticket (one PR per lane) | Owner says "merge" for each PR number after reviewer pass and green CI |
| Deploy | none in W1 | n/a |
| Owner-only file | `src/Jarvis.Agent/Policy/policy.json` (L2-8) | Owner-only after W1 merges |

## Routing notes

- **T-Opus** (security gate, design-critical): auth, grants, pairing, policy engine, sandbox, runner handlers, escape and red-team tests.
- **T-Sonnet:** lane work that needs judgement or touches several files, plus security-gated UI and wiring (reviewed by `security-reviewer`; the enforcing code is server-side T-Opus).
- **T-OC:** 1 to 3 files that follow a contract, tests written first by Claude. OpenCode is paused, so while it is paused the orchestrator sends these to Sonnet or, if tiny and pure, to Qwen (D-028).
- **T-QW:** see the Qwen queue; never security-gated.

## Ticket list

| Id | Title | Tier | Gate | Depends on |
|---|---|---|---|---|
| [L1-1](L1-1.md) | Solution skeleton with every W1 project as a stub | T-Sonnet | no | - |
| [L1-2](L1-2.md) | Contracts records for REST (api-routes) | T-Sonnet | no | L1-1 |
| [L1-3](L1-3.md) | Contracts records for realtime events (agent-events) | T-Sonnet | no | L1-1 |
| [L1-4](L1-4.md) | Program.cs wiring, health route and problem+json middleware | T-Sonnet | no | L1-2 |
| [L1-5](L1-5.md) | Idempotency-Key middleware and cursor paging helper | T-OC | no | L1-4 |
| [L1-6](L1-6.md) | Login and 2FA challenge (adapted from v1) | T-Opus | yes (auth) | L1-4 |
| [L1-7](L1-7.md) | Refresh rotation, logout, /me and demo token | T-Opus | yes (auth) | L1-6 |
| [L1-8](L1-8.md) | Auth middleware, device header and role guard | T-Opus | yes (auth) | L1-7 |
| [L1-9](L1-9.md) | In-memory data store behind repository interfaces | T-Sonnet | no | L1-2 |
| [L1-10](L1-10.md) | Audit log service and GET /audit | T-Sonnet | no | L1-9, L1-8 |
| [L1-11](L1-11.md) | Projects REST | T-OC | no | L1-9, L1-8 |
| [L1-12](L1-12.md) | AgentHub: groups, envelope and replay | T-Sonnet | no | L1-3, L1-9, L1-8 |
| [L1-13](L1-13.md) | AgentHub voice methods and Decide | T-Sonnet | yes (approvals via Decide) | L1-12, L1-14 |
| [L1-14](L1-14.md) | Approvals API with nonce, proofs and PIN lockout | T-Opus | yes (approvals) | L1-8, L1-9, L2-12 |
| [L1-15](L1-15.md) | Grant minting with ECDSA P-256 | T-Opus | yes (approvals, runner trust) | L1-14 |
| [L1-16](L1-16.md) | Runner pairing REST and RunnerHub server side | T-Opus | yes (runner) | L1-15, L1-8, L1-3 |
| [L1-17](L1-17.md) | Runs REST: create, list, get, events, stop, undo, feedback | T-Sonnet | yes (stop and undo reach the runner) | L1-12, L1-16, L2-13 |
| [L1-18](L1-18.md) | Policy REST (read-only) and evaluate route | T-Sonnet | yes (policy) | L2-12, L1-8 |
| [L1-19](L1-19.md) | Voice config route and mock-mode provider registration | T-OC | no | L1-4, L2-1 |
| [L2-1](L2-1.md) | Provider interface, registry and mock provider | T-Sonnet | no | L1-1 |
| [L2-2](L2-2.md) | Model router with failover and first-token deadline | T-Sonnet | no | L2-1 |
| [L2-3](L2-3.md) | Usage and quota tracker | T-OC | no | L2-1 |
| [L2-4](L2-4.md) | Prompt registry with versions | T-Sonnet | no | L2-1 |
| [L2-5](L2-5.md) | Structured output validator | T-OC | no | L2-4 |
| [L2-6](L2-6.md) | Tool registry with tier and level metadata | T-Sonnet | yes (tools T2/T3) | L1-1 |
| [L2-7](L2-7.md) | Tool catalog T0 to T2 | T-Sonnet | yes (tools T2/T3) | L2-6 |
| [L2-8](L2-8.md) | policy.json v1 and loader | T-Opus | yes (policy) | L2-7 |
| [L2-9](L2-9.md) | Path normaliser and jail check (policy) | T-Opus | yes (sandbox, policy) | L2-8 |
| [L2-10](L2-10.md) | Policy engine part 1: schema, blocked, self-modify, caps, demo | T-Opus | yes (policy) | L2-8, L2-9 |
| [L2-11](L2-11.md) | Policy engine part 2: jail, taint, budgets and rates | T-Opus | yes (policy) | L2-10 |
| [L2-12](L2-12.md) | Policy engine part 3: anomaly, tier table, approval kinds, delete policy | T-Opus | yes (policy) | L2-11 |
| [L2-13](L2-13.md) | Agent loop on the mock provider | T-Sonnet | yes (tool execution path) | L2-2, L2-4, L2-5, L2-12, L2-14, L2-15 |
| [L2-14](L2-14.md) | Taint tracker | T-Opus | yes (prompt injection) | L2-8 |
| [L2-15](L2-15.md) | Plan schema and step state machine | T-OC | no | L2-5 |
| [L2-16](L2-16.md) | PII redaction before provider calls (adapted from v1) | T-Sonnet | yes (privacy) | L2-1 |
| [L2-17](L2-17.md) | Low-confidence action-word check | T-Sonnet | yes (voice commands) | L2-8 |
| [L2-18](L2-18.md) | Whisper hallucination filter | T-QW | no | - |
| [L2-19](L2-19.md) | Eval harness skeleton | T-Sonnet | no | L2-1, L2-2 |
| [L2-20](L2-20.md) | Router eval cases: ask mode (20) | T-QW | no | L2-19 |
| [L2-21](L2-21.md) | Router eval cases: code mode (20) | T-QW | no | L2-19 |
| [L2-22](L2-22.md) | Router eval cases: build mode and risky phrases (20) | T-QW | no | L2-19 |
| [L2-23](L2-23.md) | Default mock model fixtures (router, planner, reply) | T-Sonnet | no | L2-4, L2-1 |
| [L3-1](L3-1.md) | Runner host, config and outbound RunnerHub client | T-Sonnet | yes (runner) | L1-1, L1-3 |
| [L3-2](L3-2.md) | Pairing client and token storage | T-Opus | yes (runner, auth) | L3-1, L1-16 |
| [L3-3](L3-3.md) | Grant verifier | T-Opus | yes (runner trust) | L1-15 |
| [L3-4](L3-4.md) | Workspace jail resolver (symlinks, junctions, reparse points) | T-Opus | yes (sandbox) | L3-1 |
| [L3-5](L3-5.md) | Command allow-list and argument validator | T-Opus | yes (sandbox, commands) | L3-1 |
| [L3-6](L3-6.md) | Process executor with limits and scrubbed environment | T-Opus | yes (sandbox, runner) | L3-4, L3-5 |
| [L3-7](L3-7.md) | Network off by default for lite sandbox | T-Opus | yes (sandbox) | L3-6 |
| [L3-8](L3-8.md) | Git snapshot per T1 step and undo | T-Opus | yes (runner, commands) | L3-6 |
| [L3-9](L3-9.md) | Clone project and jarvis task branches | T-Opus | yes (runner, git) | L3-8 |
| [L3-10](L3-10.md) | Secret scan before commit | T-Opus | yes (secrets) | L3-8 |
| [L3-11](L3-11.md) | T0 and T1 tool handlers | T-Opus | yes (runner, tools) | L3-4, L3-8 |
| [L3-12](L3-12.md) | Output chunker | T-QW | no | - |
| [L3-13](L3-13.md) | Mock runner from fixtures | T-Sonnet | no | L1-3 |
| [L3-14](L3-14.md) | build.run and test.run handlers | T-Opus | yes (runner, commands) | L3-5, L3-6, L3-11 |
| [L3-15](L3-15.md) | Stop and cancel handling | T-Opus | yes (runner) | L3-6 |
| [L3-16](L3-16.md) | T2 tool handlers: pkg.install, git.push, pr.open | T-Opus | yes (tools T2) | L3-3, L3-7, L3-10 |
| [L3-17](L3-17.md) | Onboarding scan: detect stack and commands | T-OC | no | L3-11 |
| [L4-1](L4-1.md) | App scaffold: Vite, React 19, routing and providers | T-Sonnet | no (owner gate: packages) | - |
| [L4-2](L4-2.md) | TypeScript contract types | T-Sonnet | no | L4-1 |
| [L4-3](L4-3.md) | AgentClient interface and fixture client | T-Sonnet | no | L4-2 |
| [L4-4](L4-4.md) | SignalR AgentClient with reconnect and replay | T-Sonnet | yes (auth token in URL) | L4-3 |
| [L4-5](L4-5.md) | API client: fetch wrapper, problem+json and auth store | T-Sonnet | yes (auth tokens) | L4-2 |
| [L4-6](L4-6.md) | Backend wake (cold start) helper | T-OC | no | L4-5 |
| [L4-7](L4-7.md) | Shell layout: phone portrait and landscape | T-Sonnet | no | L4-1, L4-3 |
| [L4-8](L4-8.md) | Shell layout: tablet, laptop and desktop three columns | T-Sonnet | no | L4-7 |
| [L4-9](L4-9.md) | Hands-free view | T-OC | no | L4-7 |
| [L4-10](L4-10.md) | Mode state and mode pills | T-OC | no | L4-5 |
| [L4-11](L4-11.md) | Orb component with five states | T-Sonnet | no | L4-1 |
| [L4-12](L4-12.md) | Push-to-talk capture and audio chunking | T-Sonnet | no | L4-3, L4-2 |
| [L4-13](L4-13.md) | Captions component | T-OC | no | L4-2 |
| [L4-14](L4-14.md) | Voice playback queue and barge-in | T-Sonnet | no | L4-3, L4-12 |
| [L4-15](L4-15.md) | Login and 2FA screens | T-Sonnet | yes (auth UI) | L4-5 |
| [L4-16](L4-16.md) | Spoken command detector wiring | T-Sonnet | yes (voice commands) | L4-12 |
| [L4-17](L4-17.md) | Theme hook and dark/light switch | T-OC | no | L4-1 |
| [L5-1](L5-1.md) | Confirm card (tap and tap_voice) | T-Sonnet | yes (approvals UI) | L4-2 |
| [L5-2](L5-2.md) | Count sheet (tap_count) with dry-run list | T-Sonnet | yes (delete approvals UI) | L5-1 |
| [L5-3](L5-3.md) | PIN sheet (desktop only) | T-Sonnet | yes (PIN entry) | L5-1 |
| [L5-4](L5-4.md) | Work drawer shell | T-Sonnet | no | L4-2 |
| [L5-5](L5-5.md) | Terminal panel | T-OC | no | L5-4, L5-6 |
| [L5-6](L5-6.md) | stripAnsi function | T-QW | no | - |
| [L5-7](L5-7.md) | Changes panel (diff view) | T-OC | no | L5-4 |
| [L5-8](L5-8.md) | Plan steps list | T-OC | no | L5-4 |
| [L5-9](L5-9.md) | Transcript view | T-OC | no | L4-2 |
| [L5-10](L5-10.md) | Chips (suggested actions) | T-Sonnet | no | L4-2 |
| [L5-11](L5-11.md) | Run event reducer | T-OC | no | L4-2 |
| [L5-12](L5-12.md) | Safe markdown renderer | T-Sonnet | yes (XSS, injected content) | L5-9 |
| [L5-13](L5-13.md) | Stop and undo controls | T-OC | no | L5-4 |
| [L5-14](L5-14.md) | Delete dry-run summary text | T-QW | no | - |
| [L5-15](L5-15.md) | formatBytes and formatDuration | T-QW | no | - |
| [L6-1](L6-1.md) | MockServer host: REST routes and hub | T-Sonnet | no | L1-1, L1-2, L1-3 |
| [L6-2](L6-2.md) | Scenario player: waitFor, branches, $ref, $decision | T-Sonnet | no | L6-1 |
| [L6-3](L6-3.md) | Reference scenarios (4) and shared parts | T-Sonnet | no | L6-2 |
| [L6-4](L6-4.md) | Remaining scenarios: eleven Qwen packets | T-QW | no | L6-3 |
| [L6-5](L6-5.md) | Contract test project: strict fixture deserialisation | T-Sonnet | no | L1-2, L1-3 |
| [L6-6](L6-6.md) | Escape suite harness and tests 1 to 10 | T-Opus | yes (sandbox) | L3-4, L3-5, L3-6 |
| [L6-7](L6-7.md) | Escape tests 11 to 20 | T-Opus | yes (sandbox) | L6-6 |
| [L6-8](L6-8.md) | Policy case fixtures from the doc tables | T-Sonnet | yes (policy) | L2-12 |
| [L6-9](L6-9.md) | Red-team policy fixtures | T-Opus | yes (policy, injection) | L2-12 |
| [L6-10](L6-10.md) | fixtures-sync script and checksums | T-OC | no | L6-3 |
| [L6-11](L6-11.md) | No-live-calls guard test | T-Sonnet | yes (live model calls, secrets) | L2-1, L1-19 |
| [L6-12](L6-12.md) | Playwright device matrix config | T-Sonnet | no (owner gate: packages) | L4-7 |
| [L6-13](L6-13.md) | e2e smoke: ask-simple and approval flow | T-Sonnet | no | L6-12, L4-7, L5-1 |
| [L6-14](L6-14.md) | Gallery index page generator | T-OC | no | L6-12 |
| [L7-1](L7-1.md) | Voice latency harness with stage timers | T-Sonnet | no | - |
| [L7-2](L7-2.md) | Azure neural TTS adapter timing | T-Sonnet | yes (live calls, secrets); owner gate | L7-1 |
| [L7-3](L7-3.md) | Kokoro local TTS timing | T-Sonnet | yes (local runtime install); owner gate | L7-1 |
| [L7-4](L7-4.md) | Groq Whisper STT and router timing | T-Sonnet | yes (live calls, secrets); owner gate | L7-1 |
| [L7-5](L7-5.md) | Spike report and go/no-go number | T-Sonnet | no | L7-1 |

## Qwen queue

Qualifies under WORKFLOW section 2: tiny pure functions, fixtures and extra test rows only; one file; never security-gated; every result is checked by a committed test or by Claude, and nothing is committed unreviewed. Run with `node tools/qwen/night.mjs <ids>` or with packets.

### Tickets (9)

| Id | What | Why it fits |
|---|---|---|
| [L2-18](L2-18.md) | Whisper hallucination filter (C#, one function) | Fully specified rules, 12 test rows |
| [L3-12](L3-12.md) | Output chunker by UTF-8 bytes (C#) | Pure, small, examples given |
| [L5-6](L5-6.md) | stripAnsi (TS) | Pure, 9 rows |
| [L5-14](L5-14.md) | Dry-run summary text (TS) | Pure, 8 rows |
| [L5-15](L5-15.md) | formatBytes and formatDuration (TS) | Pure, 14 rows |
| [L2-20](L2-20.md) | Router eval cases, Ask (20 JSON rows) | Fixture data, shape test |
| [L2-21](L2-21.md) | Router eval cases, Code (20 JSON rows) | Fixture data, shape test |
| [L2-22](L2-22.md) | Router eval cases, Build and refusal phrases (20 JSON rows) | Fixture data, shape test |
| [L6-4](L6-4.md) | Eleven scenario JSON files, one Qwen packet each | Copy-the-pattern fixtures, contract test checks them |

Counting each scenario packet of L6-4 separately, the queue is 19 Qwen runs.

### Extra work for Qwen (not separate tickets)

| Item | Checked by | Notes |
|---|---|---|
| Extra test rows for non-gated pure functions: L5-6, L5-14, L5-15, L3-12, L3-17, L5-7 (`parseDiff`), L4-6 | Claude keeps only rows that match the ticket rules; they join the test file | A wrong row is dropped |
| UI label lists and Hindi or Hinglish voice phrases for the captions and chips | Claude review | Repetitive text |
| Doc-comment drafts and CHANGELOG lines at the end of the wave | Claude edit before commit | Low stakes |
| Mock data JSON for UI states (empty, long text, many steps) in `src/mocks/` | Schema check by the contract test | Bulk text, no logic |

### Never to Qwen in W1

Anything with a security gate (50 tickets), the policy engine and its fixtures (L2-8 to L2-12, L6-8, L6-9), the escape suite, auth, grants, pairing, approvals UI, PII redaction (L2-16), voice commands (L2-17, L4-16), and every ticket that edits more than one file.

Two strikes: a Qwen ticket that fails twice moves up to T-OC or T-Sonnet. In the P0 pilot Qwen 3B passed 1 of 5, so expect to hand some of these back and budget them as Sonnet work.
