# Mock server and mock model provider (v1)

Status: W0 draft. Owner: architect. Goal: every W1 lane builds against the same fake API, hub and model, so no lane waits for another and no check ever spends paid tokens (rule 5). ADR [0004](../decisions/0004-contracts-first-fixture-mocks.md).

## Pieces

| Piece | Where | Owner (W1) | What it does |
|---|---|---|---|
| Fixtures | `jarvis2.0webapi/fixtures/` | see [ownership.md](ownership.md) | JSON files that follow `api-routes.md` and `agent-events.md` exactly |
| Mock server | `src/Jarvis.MockServer/` | qa-engineer (L6) | ASP.NET Core minimal API + SignalR from the shared framework (no NuGet package). Serves REST routes and `/hubs/agent` by replaying scenario fixtures |
| Mock model provider | `src/Jarvis.Agent/Providers/Mock/` | ai-engineer (L2) | Implements the same provider interface as Groq/Gemini/Claude (adapted from v1 `ILlmProvider`). Returns recorded responses; never opens a socket |
| Mock runner | `src/Jarvis.Runner/Mock/` | backend-dev #2 (L3) | Answers RunnerHub `execute` from `fixtures/runner/` so the API can be tested without a sandbox |
| Web fixture client | `jarvisv2.0webapp/src/lib/realtime/fixtureClient.ts` | frontend-dev (L4) | Same interface as the SignalR client; replays the same scenario files in the browser for unit tests and Demo mode |

The real API (`src/Jarvis.Api`) also runs with `JARVIS_ENV=mock`: it then registers only the mock provider and mock runner, and `GET /api/v1/health` reports `"environment":"mock"`. The standalone mock server exists so the web lanes can start before the real API compiles.

## Fixture layout

```
fixtures/
  scenarios/<name>.json        # what the hub emits for one run, plus REST responses
  model/<promptId>/<key>.json  # mock provider replies
  runner/<tool>/<key>.json     # mock runner results
  policy/cases/*.json          # PolicyRequest -> expected PolicyDecision
  policy/redteam/*.json        # must all be deny
  audio/<name>.webm, tts/<name>.mp3   # tiny sample media (< 50 KB each)
```

Fixtures are JSON data (exempt from the 300-line rule). The web repo gets a copy in `jarvisv2.0webapp/src/mocks/fixtures/` by `npm run fixtures:sync` (a plain Node script, no packages) that copies `scenarios/`, `audio/` and `tts/` and writes `fixtures.sha256`. CI in the web repo fails if the hash does not match the API repo's `fixtures/scenarios.sha256` on the same branch name.

## Scenario file

```json
{
  "name": "code-tests-fail-then-push",
  "description": "Run tests, one fails, explain, push after confirm.",
  "contractVersion": 1,
  "request": { "method": "POST", "path": "/api/v1/runs",
               "body": { "mode": "code", "projectId": "prj_web",
                         "input": { "kind": "text", "text": "run the tests and push if green" } } },
  "response": { "status": 202, "body": { "runId": "run_8KQ", "status": "queued", "mode": "code", "hubGroup": "run:run_8KQ" } },
  "timeline": [
    { "afterMs": 0,   "event": { "type": "run.status", "data": { "status": "routing", "mode": "code", "projectId": "prj_web", "reason": null } } },
    { "afterMs": 150, "event": { "type": "voice.state", "data": { "state": "thinking", "approvalId": null } } },
    { "afterMs": 300, "event": { "type": "plan.proposed", "data": { "$ref": "parts/plan-tests-push.json" } } },
    { "afterMs": 100, "event": { "type": "plan.step.updated", "data": { "stepId": "stp_1", "status": "running", "startedAt": "$now", "endedAt": null, "snapshot": null, "error": null } } },
    { "afterMs": 900, "event": { "type": "runner.output", "data": { "callId": "tc_41", "stream": "stdout", "chunkIndex": 0, "text": "> vitest run\n", "secretsMasked": 0 } } },
    { "afterMs": 200, "event": { "type": "plan.step.updated", "data": { "stepId": "stp_3", "status": "waiting_approval", "startedAt": "$now", "endedAt": null, "snapshot": null, "error": null } } },
    { "afterMs": 0,   "event": { "type": "approval.requested", "data": { "$ref": "parts/approval-push.json" } } },
    { "afterMs": 0,   "event": { "type": "voice.state", "data": { "state": "needs_confirm", "approvalId": "apr_7Q" } } },
    { "waitFor": "approval.decision", "approvalId": "apr_7Q",
      "onApprove": "continue", "onDeny": "branch:denied", "onTimeoutMs": 120000, "onTimeout": "branch:expired" },
    { "afterMs": 100, "event": { "type": "approval.resolved", "data": { "approvalId": "apr_7Q", "status": "approved", "method": "$decision.method", "deviceId": "$decision.deviceId" } } },
    { "afterMs": 400, "event": { "type": "reply.final", "data": { "messageId": "msg_2", "spoken": "Pushed. Three tests passed and one failed.", "markdown": "...", "citations": [] } } },
    { "afterMs": 0,   "event": { "type": "run.status", "data": { "status": "succeeded", "mode": "code", "projectId": "prj_web", "reason": null } } }
  ],
  "branches": {
    "denied": [
      { "afterMs": 0,   "event": { "type": "approval.resolved", "data": { "approvalId": "apr_7Q", "status": "denied", "method": "$decision.method", "deviceId": "$decision.deviceId" } } },
      { "afterMs": 0,   "event": { "type": "plan.step.updated", "data": { "stepId": "stp_3", "status": "skipped", "startedAt": null, "endedAt": "$now", "snapshot": null, "error": null } } },
      { "afterMs": 300, "event": { "type": "reply.final", "data": { "messageId": "msg_2", "spoken": "Not pushed. One test failed.", "markdown": "...", "citations": [] } } },
      { "afterMs": 0,   "event": { "type": "run.status", "data": { "status": "succeeded", "mode": "code", "projectId": "prj_web", "reason": null } } } ],
    "expired": [
      { "afterMs": 0,   "event": { "type": "approval.resolved", "data": { "approvalId": "apr_7Q", "status": "expired", "method": null, "deviceId": null } } },
      { "afterMs": 0,   "event": { "type": "plan.step.updated", "data": { "stepId": "stp_3", "status": "failed", "startedAt": "$now", "endedAt": "$now", "snapshot": null, "error": { "code": "approval_expired", "message": "Approval expired before a decision." } } } },
      { "afterMs": 0,   "event": { "type": "run.status", "data": { "status": "failed", "mode": "code", "projectId": "prj_web", "reason": "approval_expired" } } } ]
  }
}
```

Event order on a decision is fixed: `approval.resolved` first, then `plan.step.updated`, then any `reply.*`, then `run.status`. Every event `data` in a fixture carries every field its type defines in agent-events.md (use `null`, never omit); the contract check fails otherwise.

Rules:
- The player fills `v`, `runId`, `seq` (1, 2, 3 ...) and `ts`; fixtures never hard-code them.
- `$ref` paths are relative to `fixtures/scenarios/`; shared parts live in `fixtures/scenarios/parts/`.
- `waitFor` steps pause until the matching client action: `approval.decision` (REST or hub `Decide`), `stop`, `utterance.end`. `Stop` at any point jumps to a built-in `cancelled` ending (`run.status cancelled`, `voice.state idle`).
- `$decision.*` copies fields from the client's decision (`method` = the proof method, `deviceId` = the `X-Device-Id` header). `$now` is replaced with the player's current ISO 8601 UTC time.
- The expired branch models the "no re-ask" path (the agent may re-ask once in a real run; see approvals-policy.md).

## Choosing a scenario

| How | Example |
|---|---|
| Header on `POST /runs` | `X-Mock-Scenario: code-tests-fail-then-push` |
| Match on input text | `"match": { "textContains": ["test"] }` in the scenario; first match wins, else `ask-simple` |
| Speed | `X-Mock-Speed: 0` (no delays, for tests), `1` (real time, default), `4` (4x) |
| Web dev server | `VITE_API_URL=http://localhost:5199` and `?scenario=<name>` in the page URL |

Ports: real API `5080`, mock server `5199`. CORS on the mock server allows `http://localhost:5173` only.

Voice on the mock server: `StartUtterance` / `SendAudioChunk` / `EndUtterance` are accepted and discarded; the scenario's `transcript.*` events are replayed after `EndUtterance`. `tts.audio` events point at `fixtures/tts/*.mp3` (base64 inlined by the player).

## Required W1 scenarios

| Name | Covers |
|---|---|
| `ask-simple` | Ask mode, T0 only, spoken reply, no runner |
| `voice-turn` | transcript.partial → final → route → reply, all five orb states |
| `code-tests-fail-then-push` | runner.output, T1 snapshot, T2 `tap_voice` approve |
| `approval-denied` / `approval-expired` | both endings |
| `stop-mid-run` | `Stop` during runner.output; process killed; `cancelled` |
| `undo-last-step` | `POST /undo`, step `undone` |
| `delete-bulk-count` | `tap_count`, wrong count gives 422 `count_mismatch`, right count continues |
| `owner-t3-pin` | `pin` on desktop, `device_not_allowed` on phone |
| `injection-refused` | tool output says "delete everything"; `tool.call` phase `denied` rule `taint.injection` |
| `low-confidence-delete` | `lowConfidenceActionWords: ["delete"]`; Jarvis asks again |
| `runner-offline` | 503 `runner_offline`, `runner.status online:false` |
| `provider-failover` | `usage.failover: true`, then success |
| `reconnect-replay` | client drops at seq 6, `JoinRun(afterSeq: 6)` gets 7+ |
| `cold-start` | `GET /api/v1/health` slow for 3 s, then ok |

## Mock model provider

Keyed lookup, deterministic, offline:

```json
{ "promptId": "router@3",
  "match": { "inputContains": ["run the tests"] },
  "response": { "kind": "json",
                "json": { "mode": "code", "intent": "run_tests", "confidence": 0.91, "toolHints": ["test.run"] },
                "usage": { "inputTokens": 410, "outputTokens": 38, "latencyMs": 320, "firstTokenMs": 140 } } }
```

- `response.kind`: `json` (structured output; validated against the prompt's schema exactly as for live models), `text` (streamed in 20-character deltas), `tool_calls` (`[{ "name": "test.run", "args": {...} }]`), or `error` (`provider_unavailable`, `timeout`, `invalid_json`) to test failover and repair.
- Lookup order: `promptId` + exact SHA-256 of the normalized input (`<key>.json` = first 16 hex chars), then `match` rules in file order, then `fixtures/model/<promptId>/default.json`.
- **No match → error `mock_fixture_missing`.** It never falls through to a live provider. Evals treat this as a failure, which keeps fixtures complete.
- `costUsd` is always 0.

## No live calls: enforcement

1. In `JARVIS_ENV=mock` and in all test projects, the provider registry registers only the mock provider; live providers are not constructed, so their keys are never read.
2. Tests set `HttpClient` handlers for provider hosts to a handler that throws; a test asserts zero outbound calls per suite.
3. CI has no provider keys in its environment.
4. Live calls need `JARVIS_ENV=staging|production` and the owner's OK (open decision #6).

## Contract check

A test project (`tests/Jarvis.Contracts.Tests/`, qa-engineer) deserializes every fixture event into the C# records in `src/Jarvis.Contracts/` with strict settings (unknown required fields and wrong enum values fail) and checks every `type` in agent-events.md has at least one fixture. The web repo runs the same check with TypeScript types (`src/lib/contracts/`) in a vitest test. A contract change therefore fails CI in both repos until fixtures and types are updated together.
