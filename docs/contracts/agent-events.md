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

**Cancelled ending.** `Stop` (hub) or `POST /runs/{id}/stop` at any point emits, in this order, only the events that apply:
1. `approval.resolved` `status: cancelled` for a pending approval (`method`, `deviceId` `null`).
2. `tool.call` `phase: cancelled` for each call that was requested but has not `completed` or been `denied`.
3. `runner.output` `stream: system`, `text: "process tree killed\n"`, next `chunkIndex` of that call, for each cancelled call that had `started` on the runner.
4. `plan.step.updated` `status: skipped`, `endedAt` now, `snapshot` and `error` `null`, for the active step (`running` or `waiting_approval`). `startedAt` repeats the earlier value (fixtures may write `null`). Steps still `pending` get no event; the client shows them as not run once the run is `cancelled`. T1 snapshots already taken stay valid for undo.
5. `voice.state` `idle`, `approvalId: null` (TTS is stopped first).
6. `run.status` `cancelled` with `reason` = the stop reason (`voice` | `button` | `barge_in`).
No `reply.final` is sent; the client says "Stopped." locally.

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

In `build` mode there is one step per plan task (`stepId` = `task_<n>`, matching `plan.proposed`), with two additive fields: `phase` (`code` | `test` | `review`) and `note` (what that phase found). See [workflow.md](workflow.md). A failed task carries `error: {"code":"tool_failed","message":...}`; a stopped one is `skipped`.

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
{ "v":1, "type":"tool.call", "runId":"run_8KQ", "seq":8, "ts":"...",
  "data": { "callId":"tc_41", "phase":"started" } }
```
```json
{ "v":1, "type":"tool.call", "runId":"run_8KQ", "seq":11, "ts":"...",
  "data": { "callId":"tc_41", "phase":"completed", "ok":false, "exitCode":1, "durationMs":6120,
            "resultSummary":"3 passed, 1 failed", "truncated":false, "auditId":"aud_901" } }
```
```json
{ "v":1, "type":"tool.call", "runId":"run_I1", "seq":12, "ts":"...",
  "data": { "callId":"tc_32", "phase":"denied",
            "decision": { "outcome":"deny", "rule":"taint.injection", "approvalId":null } } }
```
```json
{ "v":1, "type":"tool.call", "runId":"run_S1", "seq":11, "ts":"...",
  "data": { "callId":"tc_51", "phase":"cancelled" } }
```
Fields per phase (all listed fields always present, `null` when not set; no other fields):

| `phase` | `data` fields |
|---|---|
| `requested` | `callId`, `stepId`, `phase`, `tool`, `tier`, `level`, `args`, `origin`, `parentAgentId` |
| `decided` | `callId`, `phase`, `decision` `{ outcome: allow \| require_approval, rule, approvalId }` |
| `started` | `callId`, `phase` (the event `ts` is the start time) |
| `completed` | `callId`, `phase`, `ok`, `exitCode`, `durationMs`, `resultSummary`, `truncated`, `auditId` |
| `denied` | `callId`, `phase`, `decision` `{ outcome: "deny", rule, approvalId: null }` |
| `cancelled` | `callId`, `phase` |

Lifecycle: `requested` → `decided` → `started` → `completed`, or `requested` → `denied` (a policy deny replaces `decided`; there is no `decided` event with `outcome: deny`), or `cancelled` from any phase before `completed` (Stop, see the cancelled ending above). With `require_approval`, `started` follows only after `approval.resolved approved`; after `denied` / `expired` no further `tool.call` event is sent for that `callId` (the card closes from `approval.resolved`). Every approved or allowed call therefore ends with `completed` or `cancelled`. `args` must validate against the tool's args schema in the tools contract. `origin`: `model` | `user` | `child_agent`. Arg values that the redactor flags are replaced by `"[redacted]"`.

**`ok` versus step status** (ADR [0006](../decisions/0006-tool-outcome-vs-step-status.md)):
- `completed.ok` is the card colour: `true` only when the tool ran without a tool error **and** `exitCode` is `0`. A nonzero `exitCode` gives `ok:false`. Tools without a process report `exitCode` `0` on success and `1` on a tool error.
- The tool result envelope `ok` (tools contract, RunnerHub `Completed.ok`) means "the tool ran"; a nonzero exit code is data there. The API computes `completed.ok = result.ok && exitCode == 0`.
- Step status follows the tool result envelope, not the card: tool ran (any exit code) → step `succeeded` (the agent reads failing tests or lint as data and decides what to do next); tool error → step `failed` with `error.code` `timeout` for `timeout`, `policy_denied` for `blocked.*` / `jail.*` / `taint.*` / `cap.*` errors returned by the tool, `runner_offline` when the runner dropped, else `tool_failed`.
- `denied` (policy, before running) → that step goes `failed` with `error.code: "policy_denied"`; the run continues and may still end `succeeded`. The run ends `failed` with `reason: "policy_denied"` only when the agent stops because nothing useful is left.
- `cancelled` → step `skipped` (cancelled ending above).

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
`kind` values and rules: [approvals-policy.md](approvals-policy.md). `remaining` uses the `ApprovalStep` enum defined there (`tap` | `confirm` | `count` | `pin` | `second_device`); no other values are valid. `allowedDevices` uses the `AllowedDevice` enum (`any_trusted` | `desktop_trusted` | `other_trusted`) defined there. `preview.kind`: `git_push` | `network` | `install` | `server` | `delete` | `host_action` | `send_message` | `calendar_event` | `mode_upgrade` | `handoff` | `browser_submit`. The fields of each preview kind are fixed in approvals-policy.md "Preview payloads".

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
  "data": { "messageId":"msg_2", "kind":"reply", "sentenceIndex":0, "chunkIndex":0, "mime":"audio/mpeg",
            "base64":"SUQzBAAAAA...", "last":false, "text":"Three tests passed and one failed." } }
```
`kind` is always present on the wire: `"reply"` (a sentence of `reply.final.spoken` for `messageId`) or `"ack"` (the 300 ms acknowledgement such as `"On it."`). An ack uses its own `messageId` (`ack_<n>`), `sentenceIndex: 0`, `last: true`, and has no `reply.final`; the client plays it and never waits for a reply with that id. A barge-in or a reply's first chunk stops an ack that is still playing.
```json
{ "v":1, "type":"tts.audio", "runId":"run_8KQ", "seq":4, "ts":"...",
  "data": { "messageId":"ack_1", "kind":"ack", "sentenceIndex":0, "chunkIndex":0, "mime":"audio/mpeg",
            "base64":"SUQzBAAAAA...", "last":true, "text":"On it." } }
```
With `tts.provider = browser` no audio is sent; the client speaks `text` from `reply.final.spoken`. Fixture syntax for audio is in [mock-server.md](mock-server.md).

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

Runner to server methods: `Output(callId, stream, chunkIndex, text)`, `Completed(callId, { "ok":true, "exitCode":1, "durationMs":6120, "snapshot": { "kind":"git","ref":"a1b2c3d" } | null, "resultSummary":"..." })`, `Heartbeat({ "busy":false, "sandbox":"lite", "version":"0.1.0" })` every 15 s (offline after 45 s). The API maps these to `runner.output`, `tool.call` and `runner.status` events.
