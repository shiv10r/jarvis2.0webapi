# Folder ownership

One owner per folder per wave, so parallel agents never edit the same files. The architect may reassign a folder for a wave here or in that wave's ticket file. If you need a change in a folder you do not own, stop and report it to the orchestrator; the owner of that folder makes it.

Read-only for everyone: `docs/contracts/` (except the architect), `fixtures/` (except the listed owner), and all of v1.

## Always (every wave)

| Path | Owner |
|---|---|
| `docs/contracts/`, `docs/decisions/` | architect |
| `docs/tickets/`, `docs/STATUS.md` | task-manager |
| `docs/orchestrator/`, `docs/PLAN.md`, `docs/open-decisions.md`, `docs/approved-deps.md` | orchestrator |
| other `docs/`, `README.md`, `CHANGELOG.md` (both repos) | docs-writer |
| `.github/`, `Dockerfile`, `render.yaml`, `.env.example`, `docs/DEPLOY.md` (API); `.github/`, `vercel.json`, `netlify.toml`, `public/sw.js`, `.env.example` (web) | devops |
| web `package.json`, `package-lock.json`; API `*.csproj` package references | orchestrator only (approved packages) |
| `src/Jarvis.Agent/Policy/policy.json` | ai-engineer writes the first version in W1; after W1 merges, owner-only (self-improvement may never touch it) |

## W1 lanes: jarvis2.0webapi

| Lane | Agent | Owns |
|---|---|---|
| L1 API | backend-dev | `Jarvis.sln`, `Directory.Build.props`, `src/Jarvis.Contracts/`, `src/Jarvis.Api/`, `src/Jarvis.Data/`, `tests/Jarvis.Api.Tests/`, `tests/Jarvis.Data.Tests/` |
| L2 Agent core | ai-engineer | `src/Jarvis.Agent/` (router, prompt and tool registry, `Policy/`, agent loop, `Providers/Mock/`), `tests/Jarvis.Agent.Tests/`, `fixtures/model/`, `evals/` |
| L3 Runner | backend-dev #2 | `src/Jarvis.Runner/` (pairing, lite sandbox, snapshot/undo, clone and branches, `Mock/`), `tests/Jarvis.Runner.Tests/`, `fixtures/runner/` |
| L6 QA and mocks | qa-engineer | `src/Jarvis.MockServer/`, `tests/Jarvis.MockServer.Tests/`, `tests/Jarvis.Contracts.Tests/`, `tests/Jarvis.Security.Tests/` (escape suite), `fixtures/scenarios/`, `fixtures/policy/`, `fixtures/audio/`, `fixtures/tts/`, `fixtures/*.sha256` |
| L7 Voice spike | ai-engineer #2 (spike instance) | `spikes/voice-latency/` only; never shipped, never referenced by `src/` |
| (later) | ai-engineer | `src/Jarvis.Mcp/` (W3 T-E), `ai-service/` (W3 T-A) |

Rules for the solution file: L1 creates `Jarvis.sln` and `Directory.Build.props` in its first 30 minutes with **every** W1 project already added as an empty stub (Contracts, Api, Data, Agent, Runner, MockServer, Mcp, and each tests project above). After that no lane edits the solution; a missing project is requested from L1.

Rules for `src/Jarvis.Contracts/`: L1 writes the C# records for `api-routes.md` and `agent-events.md` first (hour 1) and pushes them before any other API code. Other lanes reference the project but never edit it. Changes go architect (doc) → L1 (records) → L6 (fixtures).

Project references allowed (no cycles): `Api → Contracts, Data, Agent`; `Agent → Contracts`; `Runner → Contracts`; `MockServer → Contracts`; `Data → Contracts`. The Runner never references Api or Agent.

## W1 lanes: jarvisv2.0webapp

| Lane | Agent | Owns |
|---|---|---|
| L4 Shell and voice | frontend-dev | `src/app/` (including `App.tsx`, routing, providers), `src/features/shell/`, `src/features/orb/`, `src/features/voice/` (push-to-talk, captions, playback, barge-in), `src/lib/contracts/` (TS types for the contracts), `src/lib/realtime/` (SignalR client and `fixtureClient.ts`), `src/lib/api/`, `src/lib/audio/` |
| L5 Work panels | frontend-dev #2 | `src/features/approvals/` (confirm card, count sheet, PIN sheet), `src/features/work/` (work drawer, terminal, changes, plan steps), `src/features/transcript/`, `src/features/chips/`, `src/lib/work/` |
| Design | ui-ux-designer | `DESIGN.md`, `src/design/` (tokens, reset, shared primitives), `docs/screens/` |
| L6 QA | qa-engineer | `e2e/`, `src/mocks/` (synced fixtures), `scripts/fixtures-sync.mjs` |

How L4 and L5 meet without sharing files:
- L4 owns the app shell and mounts L5 components. L5 exports each panel from `src/features/<name>/index.ts` with props typed only by `src/lib/contracts/` types (for example `ApprovalRequested`, `ToolCallEvent`, `RunnerOutput`).
- L5 reads events through the `AgentClient` interface from `src/lib/realtime/` (`subscribe(runId, handler)`, `decide(approvalId, body)`, `stop(runId)`); it never imports the SignalR package directly.
- L4 publishes `src/lib/contracts/` and the `AgentClient` interface in its first hour. Until then L5 codes against the fixture JSON in `src/mocks/fixtures/`.
- Each component has its own CSS Module next to it; global CSS stays in `src/design/` (tokens and reset only).

## W0 (this wave)

| Agent | Writes only |
|---|---|
| architect | `docs/contracts/`, `docs/decisions/` |
| task-manager | `docs/tickets/W1/`, `docs/STATUS.md` |
| devops | CI files in both repos |
| ui-ux-designer | `DESIGN.md`, `src/design/`, `docs/screens/` |

## Shared-folder check

No path appears under two owners in the same wave. `fixtures/` is split by subfolder: `model/` (L2), `runner/` (L3), everything else (L6). `tests/` is split by project. If a lane must touch another lane's folder to finish, it opens a note in its ticket and the orchestrator assigns the change.
