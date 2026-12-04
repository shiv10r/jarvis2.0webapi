# REST API contract (v1)

Status: W0 draft, frozen for W1. Owner: architect. Changes go through the architect; developers stop and report instead of editing a route.

## Conventions

- Base path `/api/v1`. JSON only, `camelCase`, UTF-8. Times are ISO 8601 UTC (`2026-11-28T07:15:02.120Z`).
- IDs are prefixed strings: `usr_`, `run_`, `stp_`, `tc_` (tool call), `apr_` (approval), `prj_`, `rnr_` (runner), `aud_`, `dev_` (device). Clients treat them as opaque.
- Auth: `Authorization: Bearer <accessToken>` on every route except those marked **public**. Runner routes use the runner token instead.
- Every request carries `X-Device-Id: dev_...` (set at first launch, stored on the device). The policy engine uses it for device caps (phone cannot use Owner mode).
- Mutating routes accept `Idempotency-Key` (UUID). A repeat with the same key returns the first response.
- Lists use cursor paging: `?limit=20&cursor=<opaque>` returns `{ "items": [...], "nextCursor": "..." | null }`. Max `limit` 100.
- Errors are RFC 7807 `application/problem+json` with a stable `code`:

```json
{ "type": "about:blank", "title": "Approval expired", "status": 409,
  "code": "approval_expired", "traceId": "00-4bf9...-01", "detail": "Approval apr_7Q expired at 07:17:02Z." }
```

| Status | Used for |
|---|---|
| 200 / 201 / 202 / 204 | OK / created / accepted (async run work) / no body |
| 400 `validation_failed` | Body fails schema; `errors: { field: [msg] }` added |
| 401 `unauthenticated` | Missing or expired token |
| 403 `forbidden`, `mode_not_allowed`, `device_not_allowed`, `policy_denied` | Auth ok but not allowed |
| 404 `not_found` | Unknown or not owned by caller (never reveal other users' rows) |
| 409 `conflict`, `approval_expired`, `approval_used`, `run_not_active` | State conflict |
| 422 `pin_invalid`, `count_mismatch` | Approval proof wrong |
| 429 `rate_limited` | `Retry-After` header set |
| 503 `runner_offline`, `provider_unavailable` | Dependency down |

## Health (public)

`GET /api/v1/health` → 200
```json
{ "status": "ok", "version": "0.1.0+abc1234", "environment": "mock", "time": "2026-11-28T07:00:00Z" }
```
`environment` is `mock` | `staging` | `production`. The web app uses this for cold-start wake (v1 `backendWake` pattern) and shows a "MOCK" badge when `mock`.

## Auth (adapted from v1 `AppAuthentication` + `TwoFactorAuthService`; open decision #4)

`POST /api/v1/auth/login` (public)
```json
{ "username": "owner", "password": "********" }
```
→ 200 `{ "challengeId": "chl_9f2", "requires2fa": true, "expiresAt": "2026-11-28T07:05:00Z" }`. 401 `invalid_credentials` (same message for unknown user and wrong password). 429 after 5 failures in 15 min.

`POST /api/v1/auth/2fa/verify` (public)
```json
{ "challengeId": "chl_9f2", "code": "123456" }
```
→ 200
```json
{ "accessToken": "eyJ...", "accessExpiresAt": "2026-11-28T07:20:00Z",
  "refreshToken": "rt_...", "refreshExpiresAt": "2026-12-05T07:05:00Z",
  "user": { "id": "usr_owner", "displayName": "Owner", "roles": ["owner"] } }
```
`POST /api/v1/auth/refresh` (public) `{ "refreshToken": "rt_..." }` → 200 same shape; the old refresh token is revoked (rotation).
`POST /api/v1/auth/logout` → 204 (revokes the refresh token of this device).
`GET /api/v1/me` → 200 `{ "user": {...}, "device": { "id": "dev_x1", "kind": "phone" | "desktop" | "tablet", "trusted": true }, "allowedModes": ["ask","code","build"] }`. `allowedModes` is a subset of the mode enum (`ask` | `code` | `build` | `owner` | `demo` | `personal`, defined in approvals-policy.md). `owner` is included only for role `owner` on a trusted `desktop` device (so a trusted owner desktop gets `["ask","code","build","owner"]`); never on phone or tablet. `personal` is not listed before W3 T-D. Demo users get `["demo"]`.

Demo visitors call `POST /api/v1/auth/demo` (public) → 200 same token shape with `roles: ["demo"]`; demo tokens only reach the mock provider and never a runner.

## Runners and pairing

`POST /api/v1/runners/pairing-codes` (owner, desktop or phone) → 201
```json
{ "code": "482913", "qrPayload": "jarvis://pair?c=482913&h=api.example", "expiresAt": "2026-11-28T07:10:00Z" }
```
`POST /api/v1/runners/pair` (public, runner calls it once) `{ "code": "482913", "name": "owner-pc", "os": "windows", "version": "0.1.0" }` → 201 `{ "runnerId": "rnr_a1", "runnerToken": "rnt_..." }`. Codes are single use, 6 digits, 10 min; 5 wrong codes lock pairing for 15 min.
`GET /api/v1/runners` → `{ "items": [ { "id": "rnr_a1", "name": "owner-pc", "os": "windows", "online": true, "lastSeenAt": "...", "sandbox": "lite" } ] }`
`DELETE /api/v1/runners/{id}` → 204 (revokes the runner token; the runner disconnects).

## Projects

`GET /api/v1/projects` → list of `Project`:
```json
{ "id": "prj_web", "name": "jarvisv2.0webapp", "runnerId": "rnr_a1",
  "source": { "kind": "github", "repo": "owner/jarvisv2.0webapp" },
  "baseBranch": "devlop01", "stack": ["node","vite"],
  "commands": { "build": "npm run build", "test": "npm test", "confirmed": true },
  "groupId": "grp_jv2", "createdAt": "..." }
```
`POST /api/v1/projects` `{ "name": "...", "runnerId": "rnr_a1", "source": { "kind": "github", "repo": "owner/x" } | { "kind": "local", "path": "D:/code/x" }, "baseBranch": "devlop01" }` → 202 `{ "project": {...}, "runId": "run_scan1" }` (starts the T0 onboarding scan as a run; its events arrive on the AgentHub).
`PATCH /api/v1/projects/{id}` `{ "commands": { "build": "...", "test": "..." }, "baseBranch": "..." }` → 200 `Project`. Setting commands marks `confirmed: true`.
`GET /api/v1/projects/{id}` → 200 `Project`.

## Runs

A run is one spoken or typed request. Live progress comes from the AgentHub ([agent-events.md](agent-events.md)); REST is for create, control and history.

`POST /api/v1/runs`
```json
{ "clientRequestId": "c0d1e2f3-...", "projectId": "prj_web",
  "mode": "code", "input": { "kind": "text", "text": "run the tests and tell me what failed" } }
```
- `mode` is optional and one of `ask` | `code` | `build` | `owner` | `demo` | `personal`. It must be in the caller's `/me` `allowedModes`, else 403 `mode_not_allowed` (`owner` from a phone or tablet: 403 `device_not_allowed`; `personal` before W3 T-D: 403 `mode_not_allowed`). Omitted means the router picks it. If the router picks a mode above the requested one, the run pauses with an `approval.requested` of kind `mode_upgrade` (tap).
- `conversationId` is optional: 8 to 64 characters of letters, digits, `_` or `-`, chosen by the client (use a random one). Runs from the same caller with the same id share short-term memory: the last 10 question-and-answer pairs (plain text only; tool output itself is never stored, but an assistant reply can quote it, so remembered replies are given to the model marked as an earlier answer that may quote untrusted data) are given to the model with each new request. Another caller who sends the same id sees nothing; demo callers get no memory; an invalid id means no memory. In-memory only (lost on restart).
- `input.kind` = `text` | `voice`. For voice, the audio already streamed on the hub; send `{ "kind": "voice", "utteranceId": "utt_55" }`.
→ 429 `rate_limited` (with `Retry-After`) when a caller starts runs faster than `Jarvis:RunsPerMinute` (default 30; demo callers `Jarvis:DemoRunsPerMinute`, default 5); the mock environment is exempt.
→ 202 `{ "runId": "run_8KQ", "status": "queued", "mode": "code", "hubGroup": "run:run_8KQ" }`. 403 `mode_not_allowed` / `device_not_allowed`. 503 `runner_offline` for code/build when no runner is online.

`GET /api/v1/runs?projectId=&status=&limit=&cursor=` → list of `RunSummary`:
```json
{ "id": "run_8KQ", "projectId": "prj_web", "mode": "code", "status": "succeeded",
  "title": "Run tests and explain failures", "createdAt": "...", "endedAt": "...",
  "usage": { "inputTokens": 4120, "outputTokens": 610, "costUsd": 0.0, "latencyMs": 9120 } }
```
`status`: `queued` | `routing` | `planning` | `running` | `waiting_approval` | `succeeded` | `failed` | `cancelled`.

`GET /api/v1/runs/{id}` → `RunSummary` plus `"plan": Plan | null`, `"steps": [Step]`, `"branch": "jarvis/fix-login-test" | null` (Plan and Step shapes as in agent-events `plan.proposed` / `plan.step.updated`).

`GET /api/v1/runs/{id}/events?afterSeq=0&limit=500` → `{ "items": [EventEnvelope], "nextSeq": 42 }`. Used for reconnect gap-fill and run replay. Same envelope as the hub.

`POST /api/v1/runs/{id}/stop` `{ "reason": "voice" | "button" | "barge_in" }` → 202 `{ "status": "cancelling" }`. Kills the runner process tree and cancels TTS. Idempotent; 409 `run_not_active` if already ended.

`POST /api/v1/runs/{id}/retry` (no body) → 202 as for create. Continues a `build` run that failed or was stopped: the saved plan and finished tasks are kept. 409 `run_not_retryable` otherwise.

`POST /api/v1/runs/{id}/undo` `{ "stepId": "stp_3" }` (omit = last T1 step) → 202 `{ "undoStepId": "stp_9" }`. Reverts to the snapshot commit before that step. 409 `conflict` if the step has no snapshot.

Built (W7): every `fs.write` adds a step with `phase: "write"` and `snapshot: {"kind":"files","ref":...}`. Undo restores that file only when it still holds exactly what Jarvis wrote; the step becomes `undone`. 409 `changed_since` (the file was edited), `snapshot_gone` (restart or size limit), `run_active` (stop the run first). Owner or the run's own caller only; demo callers get 404.

`POST /api/v1/runs/{id}/feedback` `{ "rating": "up" | "down", "note": "picked wrong file" }` → 204.

## Approvals ([approvals-policy.md](approvals-policy.md))

`GET /api/v1/approvals?status=pending` → `{ "items": [Approval] }` where `Approval` equals the `approval.requested` event payload plus `"status": "pending" | "approved" | "denied" | "expired" | "cancelled"`.
`GET /api/v1/approvals/{id}` → `Approval`.

`POST /api/v1/approvals/{id}/decision`
```json
{ "decision": "approve", "nonce": "n_51c0",
  "proof": { "method": "tap" } }
```
`proof` by approval kind:

| Kind | Proof body |
|---|---|
| `tap` | `{ "method": "tap" }` |
| `tap_voice` | `{ "method": "tap" }` or `{ "method": "voice", "utteranceId": "utt_61" }` (server checks the transcript said "confirm" with confidence ≥ 0.85) |
| `tap_count` | `{ "method": "tap", "spokenCount": 42 }` (must equal the dry-run count) |
| `pin` | `{ "method": "pin", "pin": "******" }` (desktop device only) |
| `pin_second_device` | first call `pin` from desktop, second call `tap` from another trusted device |

→ 200 `{ "status": "approved", "approvalId": "apr_7Q", "grant": { "id": "grt_3", "expiresAt": "...", "singleUse": true } }` or `{ "status": "pending", "approvalId": "apr_7Q", "remaining": ["second_device"] }`. `remaining` uses the `ApprovalStep` enum (`tap` | `confirm` | `count` | `pin` | `second_device`) from approvals-policy.md, same as the `approval.requested` event.
`"decision": "deny"` → 200 `{ "status": "denied", "approvalId": "apr_7Q" }`. Errors: 409 `approval_expired` / `approval_used`, 422 `pin_invalid` / `count_mismatch`, 403 `device_not_allowed`, 429 `rate_limited` during PIN lockout (3 wrong PINs lock all PIN approvals for 15 min, then 30, 60 ... up to 24 h; full rule in approvals-policy.md).
The `nonce` comes from the approval event; it binds the decision to the exact preview the user saw. The grant token itself never goes to the client; the API passes it to the agent loop and runner.

## Policy (read-only)

`GET /api/v1/policy` → effective policy for the caller, for the UI to show limits:
```json
{ "version": "2026-11-28.1",
  "mode": { "ask": "T0", "code": "T2", "build": "T2", "owner": "T3", "demo": "none", "personal": "T0" },
  "device": { "kind": "phone", "maxTier": "T2", "ownerMode": false },
  "levels": { "A0": "auto", "A1": "auto_review", "A2": "tap", "A3": "handoff" } }
```
`levels` values are `auto` | `auto_review` | `handoff` | `blocked` or an approval kind from approvals-policy.md (A2 is always `tap`; voice cannot approve A2).
`POST /api/v1/policy/evaluate` (owner and eval harness only; environment `mock` or `staging`) body = a `PolicyRequest` (see approvals-policy.md) → 200 `PolicyDecision`. Never executes anything. Used by guardrail evals.
There is no route that changes policy, tiers, allow-lists or thresholds. Those are owner-edited files.

## Audit

`GET /api/v1/audit?runId=&kind=&limit=&cursor=` → list of
```json
{ "id": "aud_901", "at": "...", "runId": "run_8KQ", "actor": { "kind": "agent", "id": "run_8KQ" },
  "kind": "tool_call", "tool": "fs.write", "tier": "T1", "decision": "allow",
  "summary": "wrote src/App.tsx (+12 −3)", "approvalId": null, "restore": { "kind": "git", "ref": "a1b2c3d" } }
```
`kind`: `tool_call` | `approval` | `policy_deny` | `login` | `pairing` | `delete` | `stop` | `undo`. Append-only; no update or delete route.

## Voice config

`GET /api/v1/voice/config` → `{ "stt": { "provider": "groq", "maxUtteranceMs": 30000 }, "tts": { "provider": "azure" | "browser" | "mock", "voice": "en-IN-NeerjaNeural", "format": "audio/mpeg" } }`. Audio itself flows on the hub.

### Speech to text (built)

`POST /api/v1/voice/transcribe` with the recording as the raw request body and an `audio/*` `Content-Type` (for example `audio/webm;codecs=opus`) → 200 `{ "text": "list the files" }` (empty text for silence; known silence-hallucinations such as "thanks for watching" are filtered to `""`).
- Auth: owner token (a demo caller gets 403 `mode_not_allowed`). Recordings are never stored.
- Errors: 400 empty body; 413 `audio_too_large` (limit 2 MB); 415 `unsupported_media` (not `audio/*`); 429 `rate_limited` (`Jarvis:VoiceCallsPerMinute`, default 30); 502 `transcription_failed` (the speech service failed or timed out; no provider detail is passed on); 503 `transcription_unavailable` (no `GROQ_API_KEY`; the web app then uses the browser's own recognition).

### Text to speech (built)

`POST /api/v1/voice/speak` with `{ "text": "One sentence." }` → 200 audio bytes (`audio/wav` from Groq, `audio/mpeg` from ElevenLabs). Nothing is stored, and an `Idempotency-Key` is ignored on `/api/v1/voice/*` (audio is never cached).
- Auth: owner token (a demo caller gets 403 `mode_not_allowed`).
- Errors: 400 `validation_failed` (no text); 413 `text_too_long` (over 1,000 characters or 8 KB body); 429 `rate_limited` (`Jarvis:SpeakCallsPerMinute`, default 30, and a daily budget `Jarvis:SpeakCharsPerDay`, default 20,000 characters per user); 502 `tts_failed` (the provider failed; no provider detail is passed on); 503 `tts_unavailable` (no `GROQ_API_KEY` or `ELEVENLABS_API_KEY`: the web app uses the browser voice).
- Provider: `Jarvis:TtsProvider` = `groq` | `elevenlabs` | `auto` (decision D-060).

## MCP server (built)

`POST /mcp`: JSON-RPC 2.0 over HTTP (Model Context Protocol, version 2025-03-26): `initialize`, `ping`, `tools/list`, `tools/call`. A request without an `id` (a notification) gets 202 and no body. Errors use the standard codes (-32700 parse, -32600 invalid request or too large, -32601 method not found, -32602 unknown tool).
- Only tier T0 tools are offered (`fs.read`, `fs.list`, `fs.search`, `docs.search`); nothing that writes is reachable.
- Auth: its own bearer token, `Jarvis:McpToken`. The owner token is NOT accepted, so a leaked MCP client config is read-only. With no `McpToken` set (outside the mock environment) MCP is off: 403 `mcp_disabled`. Wrong or missing token: 401.
- Limits: 64 KB request body; `Jarvis:McpCallsPerMinute` (default 120) then 429. Every `tools/call` is written to the audit log (actor `mcp_client`, tool name and outcome, never arguments or output).

### Jarvis as an MCP client (built, no route)

Outside servers are listed in `Jarvis:McpServers` (`Name`, `Url`, optional `TokenVar` which must be named `MCP_...`). Nothing is trusted by default. https only (http for localhost), no redirects, 256 KB reply cap, 10 s timeout. Each outside tool appears as `mcp.<server>.<tool>`, is always tier T2 (every call asks), and has its schema reduced to structure only.

## Later stages (shape reserved, not built in W1)

`/api/v1/memory` (S4), `/api/v1/documents` and `/api/v1/search` (RAG, S4), `/api/v1/evals` (S5), `/api/v1/connectors` (W3 T-D). Their contracts are written at the start of their wave. Deleting Jarvis data uses `DELETE` with a `tap` approval and is a 30-day soft delete.

## Usage (built, W7)

`GET /api/v1/usage` (owner only) → `{ "total": {...}, "byRole": [...], "byModel": [...], "byRun": [...] }`. Each group: `name`, `calls`, `inputTokens`, `outputTokens`, `costUsd`, `latencyP50Ms`, `latencyP95Ms`. Covers the newest 5000 calls since the API started. Cost is 0 unless `Jarvis:Prices:<model>:In` and `:Out` (per million tokens) are set. Models per role: `Jarvis:Models:Agent`, `:Planner`, `:Coder`, `:Reviewer`, optionally prefixed `groq:` or `gemini:`.

## Memory (built, W7)

`GET /api/v1/memory` → `{ "items": [{ "id", "text", "at" }] }`; `DELETE /api/v1/memory/{id}` → 204 or 404. Owner only. The agent saves notes with `memory.remember` (T2, always asks), reads them with `memory.recall` (T0) and removes them with `memory.forget` (T2). Anything that looks like a secret is refused.
