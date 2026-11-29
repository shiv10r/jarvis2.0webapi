# Realtime contract: AgentHub and RunnerHub (v1)

Status: W0 draft, frozen for W1. Owner: architect. ASP.NET Core SignalR (in the shared framework, no extra server package); web client `@microsoft/signalr` (approved-deps, pending). JSON protocol only.

## Hubs

| Hub | Path | Who connects | Auth |
|---|---|---|---|
| AgentHub | `/hubs/agent` | Web app (phone, desktop) | `access_token` query string (SignalR standard) = user access token |
| RunnerHub | `/hubs/runner` | Runner on the owner PC, outbound only | runner token |

## Envelope

The server sends every event through one client method, `event`, with this envelope:

```json
{ "v": 1, "type": "plan.step.updated", "runId": "run_8KQ", "seq": 12,
  "ts": "2026-11-28T07:15:02.120Z", "data": { } }
```

- `seq` increases by 1 per run, starting at 1. Clients track the last `seq`; after a reconnect they call `JoinRun(runId, afterSeq)` and the server replays the gap (or they use `GET /runs/{id}/events`).
- Unknown `type` values must be ignored by clients (forward compatible). Unknown fields too. The server never removes a field within `v: 1`.
- Events without a run (voice state before a run exists) use `"runId": null` and a per-connection `seq`.
- All text from tools, runner output and retrieved documents is **data**. The client renders it as plain text or sanitized Markdown, never as HTML or instructions.

## AgentHub: client to server methods

| Method | Args | Returns | Notes |
|---|---|---|---|
| `JoinRun` | `runId: string, afterSeq: int` | `{ "joined": true, "lastSeq": 12 }` | Adds connection to group `run:<id>`, replays `> afterSeq` |
| `LeaveRun` | `runId` | void | |
| `StartUtterance` | `{ "utteranceId": "utt_55", "mime": "audio/webm;codecs=opus", "sampleRate": 48000, "runId": null }` | `{ "accepted": true }` | `runId` set when answering a question in an active run |
| `SendAudioChunk` | `utteranceId, index: int, base64: string` | void | ≤ 32 KB per chunk, ordered by `index` |
| `EndUtterance` | `utteranceId` | `{ "utteranceId": "utt_55" }` | Final transcript arrives as `transcript.final` |
| `CancelUtterance` | `utteranceId` | void | Push-to-talk released too early |
| `BargeIn` | `runId \| null` | void | User started talking; server stops TTS within 200 ms and emits `voice.state` |
| `Stop` | `runId, reason` | void | Same as `POST /runs/{id}/stop` |
| `Decide` | `approvalId, body` | same as REST decision | Body identical to `POST /approvals/{id}/decision` |

Starting a run, undo and feedback stay on REST (`api-routes.md`).

## AgentHub: server to client event types

### run.status
```json
{ "v":1, "type":"run.status", "runId":"run_8KQ", "seq":1, "ts":"...",
  "data": { "status":"routing", "mode":"code", "projectId":"prj_web", "reason":null } }
```
`status` values as in api-routes `RunSummary`. `mode` uses the mode enum in [approvals-policy.md](approvals-policy.md). Terminal: `succeeded`, `failed` (`reason`: `budget_exceeded` | `step_limit` | `runner_offline` | `provider_unavailable` | `policy_denied` | `approval_expired` | `internal`), `cancelled` (`reason`: `voice` | `button` | `barge_in`). `approval_expired` is used only when an approval expired and the agent did not, or could not, re-ask (rule in approvals-policy.md); a denied approval never fails the run. `reason` is `null` for every non-terminal status and for `succeeded`.

### transcript.partial / transcript.final
```json
{ "v":1, "type":"transcript.partial", "runId":null, "seq":3, "ts":"...",
  "data": { "utteranceId":"utt_55", "text":"run the tests and", "isFinal":false } }
```
```json
{ "v":1, "type":"transcript.final", "runId":null, "seq":4, "ts":"...",
  "data": { "utteranceId":"utt_55", "text":"run the tests and tell me what failed",
            "language":"en", "confidence":0.93, "durationMs":2400,
            "filtered":false, "command":null,
            "lowConfidenceActionWords":[] } }
```
- `filtered: true` means the v1 Whisper hallucination filter dropped it (text is `""`).
- `command` is set when the utterance is a voice command: `"stop"` | `"confirm"` | `"cancel"` | `"undo"`; the server acts on it and the client only shows it.
- `lowConfidenceActionWords` lists words like `"delete"`, `"send"`, `"pay"` heard below 0.85; the server then asks again instead of acting.

### route.result
```json
{ "v":1, "type":"route.result", "runId":"run_8KQ", "seq":2, "ts":"...",
  "data": { "mode":"code", "intent":"run_tests", "confidence":0.91,
            "toolHints":["test.run","fs.read"], "promptId":"router@3", "model":"groq:llama-3.1-8b" } }
```

### plan.proposed
```json
{ "v":1, "type":"plan.proposed", "runId":"run_8KQ", "seq":3, "ts":"...",
  "data": { "planId":"pln_1", "promptId":"planner@2", "summary":"Run tests, read failures, explain.",
    "steps":[
      { "id":"stp_1", "title":"Run the test suite", "tool":"test.run", "tier":"T1", "level":null, "needsApproval":false },
      { "id":"stp_2", "title":"Read failing test files", "tool":"fs.read", "tier":"T0", "level":null, "needsApproval":false },
      { "id":"stp_3", "title":"Push branch", "tool":"git.push", "tier":"T2", "level":null, "needsApproval":true }
    ], "limits": { "maxSteps":20, "budgetUsd":0.05 } } }
```
Schema-validated plan (guardrail layer 2). Shown before anything runs.

### plan.step.updated
```json
{ "v":1, "type":"plan.step.updated", "runId":"run_8KQ", "seq":5, "ts":"...",
  "data": { "stepId":"stp_1", "status":"running", "startedAt":"...", "endedAt":null,
            "snapshot":null, "error":null } }
```
All six `data` fields are always present (`null` when not set). `status`: `pending` | `running` | `waiting_approval` | `succeeded` | `failed` | `skipped` | `undone`. On a T1 success `snapshot` is `{ "kind":"git", "ref":"a1b2c3d" }` (the undo point). On `failed`, `error` is `{ "code":"approval_expired", "message":"Approval expired before a decision." }`; `code` is `approval_expired` | `tool_failed` | `policy_denied` | `timeout` | `runner_offline` | `internal`.

### tool.call
One event type with a `phase`, so the UI shows a single card per call.
```json
{ "v":1, "type":"tool.call", "runId":"run_8KQ", "seq":6, "ts":"...",
  "data": { "callId":"tc_41", "stepId":"stp_1", "phase":"requested",
            "tool":"test.run", "tier":"T1", "level":null,
            "args": { "projectId":"prj_web", "command":"npm test" },
            "origin":"model", "parentAgentId":null } }
```
```json
{ "v":1, "type":"tool.call", "runId":"run_8KQ", "seq":7, "ts":"...",
  "data": { "callId":"tc_41", "phase":"decided",
            "decision": { "outcome":"allow", "rule":"tier.T1.code.auto", "approvalId":null } } }
```
```json
{ "v":1, "type":"tool.call", "runId":"run_8KQ", "seq":11, "ts":"...",
  "data": { "callId":"tc_41", "phase":"completed", "ok":false, "exitCode":1, "durationMs":6120,
            "resultSummary":"3 passed, 1 failed", "truncated":false, "auditId":"aud_901" } }
```
`phase`: `requested` → `decided` → (`started`) → `completed` | `denied` | `cancelled`. `decision.outcome`: `allow` | `require_approval` | `deny`. `origin`: `model` | `user` | `child_agent`. Arg values that the redactor flags are replaced by `"[redacted]"`.

### approval.requested
```json
{ "v":1, "type":"approval.requested", "runId":"run_8KQ", "seq":14, "ts":"...",
  "data": { "approvalId":"apr_7Q", "callId":"tc_44", "stepId":"stp_3", "nonce":"n_51c0",
            "kind":"tap_voice", "tier":"T2", "level":null,
            "title":"Push branch jarvis/fix-login-test",
            "spoken":"Ready to push the branch. Say confirm or tap.",
            "preview": { "kind":"git_push", "remote":"origin", "branch":"jarvis/fix-login-test",
                         "commits":3, "files":["src/login.ts","src/login.test.ts"] },
            "dryRun": null, "expiresAt":"2026-11-28T07:17:02Z",
            "allowedDevices":["any_trusted"], "remaining":["confirm"] } }
```
Delete example (`kind: "tap_count"`, `dryRun` required):
```json
{ "v":1, "type":"approval.requested", "runId":"run_D1", "seq":9, "ts":"...",
  "data": { "approvalId":"apr_9D", "callId":"tc_60", "stepId":"stp_2", "nonce":"n_aa10",
            "kind":"tap_count", "tier":"T1", "level":null, "title":"Delete 42 files in dist/",
            "spoken":"This deletes 42 files. Tap and say delete 42 to continue.",
            "preview": { "kind":"delete", "target":"sandbox" },
            "dryRun": { "count":42, "items":["dist/a.js","dist/b.js"], "itemsTruncated":true, "restore":"git snapshot" },
            "expiresAt":"...", "allowedDevices":["any_trusted"], "remaining":["tap","count"] } }
```
`kind` values and rules: [approvals-policy.md](approvals-policy.md). `remaining` uses the `ApprovalStep` enum defined there (`tap` | `confirm` | `count` | `pin` | `second_device`); no other values are valid. `preview.kind`: `git_push` | `network` | `install` | `server` | `delete` | `host_action` | `send_message` | `calendar_event` | `mode_upgrade` | `handoff`.

### approval.resolved
```json
{ "v":1, "type":"approval.resolved", "runId":"run_8KQ", "seq":15, "ts":"...",
  "data": { "approvalId":"apr_7Q", "status":"approved", "method":"voice", "deviceId":"dev_ph1" } }
```
`status`: `approved` | `denied` | `expired` | `cancelled` (run stopped). `method` (`tap` | `voice` | `pin`, the last proof step's method) and `deviceId` are `null` for `expired` and `cancelled`. `approval.resolved` is always emitted before any `plan.step.updated` or `run.status` that results from it.

### runner.output
Streaming stdout/stderr for a tool call, batched every ≤ 100 ms or 4 KB.
```json
{ "v":1, "type":"runner.output", "runId":"run_8KQ", "seq":8, "ts":"...",
  "data": { "callId":"tc_41", "stream":"stdout", "chunkIndex":0,
            "text":"> vitest run\n ✓ utils.test.ts (12)\n", "secretsMasked":0 } }
```
`secretsMasked` (int, always present, `0` when none) counts values the redactor replaced with `[redacted]` in this chunk. `stream`: `stdout` | `stderr` | `system` (runner notes such as "network opened for this step"). The total is capped by the sandbox output limit; then one `system` chunk says `"output truncated at 1 MB"`.

### runner.status
```json
{ "v":1, "type":"runner.status", "runId":null, "seq":2, "ts":"...",
  "data": { "runnerId":"rnr_a1", "online":true, "sandbox":"lite", "busy":false, "version":"0.1.0" } }
```

### reply.delta / reply.final
```json
{ "v":1, "type":"reply.delta", "runId":"run_8KQ", "seq":16, "ts":"...",
  "data": { "messageId":"msg_2", "text":"One test failed: " } }
```
```json
{ "v":1, "type":"reply.final", "runId":"run_8KQ", "seq":20, "ts":"...",
  "data": { "messageId":"msg_2", "spoken":"Three tests passed and one failed, in the login form.",
            "markdown":"**1 failed**: `login.test.ts` expects ...",
            "citations":[ { "id":"c1", "source":"src/login.test.ts", "lines":"12-20" } ] } }
```
`spoken` is 1–2 sentences, no code or paths (#21). `citations` is empty until RAG (S4).

### voice.state
Drives the orb.
```json
{ "v":1, "type":"voice.state", "runId":"run_8KQ", "seq":13, "ts":"...",
  "data": { "state":"needs_confirm", "approvalId":"apr_7Q" } }
```
`state`: `idle` | `listening` | `thinking` | `speaking` | `needs_confirm`. Both fields are always present; `approvalId` is a string only with `needs_confirm`, otherwise `null`.

### tts.audio
Server neural voice (#19). Sentence-sized chunks so playback starts on the first sentence.
```json
{ "v":1, "type":"tts.audio", "runId":"run_8KQ", "seq":17, "ts":"...",
  "data": { "messageId":"msg_2", "sentenceIndex":0, "chunkIndex":0, "mime":"audio/mpeg",
            "base64":"SUQzBAAAAA...", "last":false, "text":"Three tests passed and one failed." } }
```
With `tts.provider = browser` no audio is sent; the client speaks `text` from `reply.final.spoken`. A `"kind":"ack"` field (`"On it."`) may be present on sentence 0 for the 300 ms acknowledgement.

### usage
```json
{ "v":1, "type":"usage", "runId":"run_8KQ", "seq":21, "ts":"...",
  "data": { "provider":"groq", "model":"llama-3.1-8b", "promptId":"router@3",
            "inputTokens":410, "outputTokens":38, "costUsd":0.0, "latencyMs":320, "firstTokenMs":140, "failover":false } }
```

### error
```json
{ "v":1, "type":"error", "runId":"run_8KQ", "seq":22, "ts":"...",
  "data": { "code":"provider_unavailable", "message":"All model providers failed; try again.", "retryable":true } }
```

## RunnerHub (API ↔ runner)

Server to runner method `execute`:
```json
{ "callId":"tc_41", "runId":"run_8KQ", "projectId":"prj_web", "tool":"test.run",
  "args": { "command":"npm test" }, "tier":"T1", "grant":null,
  "limits": { "timeoutMs":120000, "outputBytes":1048576, "network":false },
  "snapshotBefore":true }
```
`grant` is `{ "id":"grt_3", "token":"<signed>", "expiresAt":"..." }` for approved T2/T3 calls; the runner checks the signature, expiry, single use and that `tool` + canonical `args` hash match, and refuses otherwise. Server to runner `cancel { "callId":"tc_41" }` and `cancelRun { "runId":"..." }` kill the process tree.

Runner to server methods: `Output(callId, stream, chunkIndex, text)`, `Completed(callId, { "ok":false, "exitCode":1, "durationMs":6120, "snapshot": { "kind":"git","ref":"a1b2c3d" } | null, "resultSummary":"..." })`, `Heartbeat({ "busy":false, "sandbox":"lite", "version":"0.1.0" })` every 15 s (offline after 45 s). The API maps these to `runner.output`, `tool.call` and `runner.status` events.
