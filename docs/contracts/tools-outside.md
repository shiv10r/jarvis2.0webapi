# Agent tools: agent-side and outside-world tools

Part of [tools.md](tools.md) (conventions, envelope, common error codes apply). Tier and level axes: [approvals-policy.md](approvals-policy.md). These tools run in the API (agent loop, fetch service, connectors), the browser sandbox, or the runner host (`host.*`).

**Mock fixtures.** [mock-server.md](mock-server.md) defines `fixtures/runner/<tool>/<key>.json` (same key rule as the sandbox tools) and `fixtures/model/` only. This contract adds, as a proposal for the architect, `fixtures/tools/<tool>/<key>.json` for tools that never reach a runner (`web.*`, `browser.*`, `mail.*`, `calendar.*`, `handoff.prepare`); same file shape `{ "match", "result", "error" }`, same `mock_fixture_missing` rule, never a socket. `host.*` uses `fixtures/runner/host.*/`. `ask.user`, `plan.create`, `agent.spawn` are loop-internal and use `fixtures/model/<promptId>/` plus scenario files. In `JARVIS_ENV=mock` all connectors are replaced by these fixtures.

## web.fetch
T0, A0, automatic (ask mode too). Runs in the API fetch service, not the sandbox. Domain allow-list per project and a global public list; SSRF guard. Page text goes through the injection detector and is returned as data. Args: `url` string(https, max 500), `maxChars` int(500..20000)? =6000, `format` `"text"|"markdown"`? ="markdown". Data: `{ "url", "finalUrl", "status", "title", "content": <wrapper with source "web:<host>">, "fetchedAt" }`. Errors: `jail.domain`, `blocked.private_ip`, `blocked.robots` (site forbids it; never bypass), `timeout` (10 s), `tool_unavailable`, `rate.fetch` (30 per run).
```json
{ "call": { "tool": "web.fetch", "args": { "url": "https://learn.microsoft.com/dotnet/api/system.text.json", "maxChars": 4000 } },
  "result": { "ok": true, "data": { "url": "https://learn.microsoft.com/dotnet/api/system.text.json", "finalUrl": "https://learn.microsoft.com/dotnet/api/system.text.json", "status": 200, "title": "System.Text.Json", "content": { "untrusted": true, "source": "web:learn.microsoft.com", "text": "...", "injectionFlag": null }, "fetchedAt": "2026-11-28T07:20:00Z" }, "truncated": true } }
```
Fixture: `fixtures/tools/web.fetch/`.

## web.search
T0, A0, automatic. Provider is a configured search API (open decision; mock in tests). Args: `query` string(1..200), `maxResults` int(1..10)? =5, `recencyDays` int(1..365)?. Data: `{ "results": [ { "title", "url", "snippet": <wrapper> } ] }`. Errors: `tool_unavailable`, `rate.search`. Results are leads only; claims in a reply must cite a fetched page.
```json
{ "call": { "args": { "query": "SignalR reconnect afterSeq pattern", "maxResults": 3 } },
  "result": { "ok": true, "data": { "results": [ { "title": "SignalR reconnect", "url": "https://learn.microsoft.com/aspnet/core/signalr", "snippet": { "untrusted": true, "source": "web:learn.microsoft.com", "text": "Automatic reconnect ..." } } ] } } }
```
Fixture: `fixtures/tools/web.search/`.

## browser.open
T0, A0, automatic. Disposable container profile, domain allow-list, no saved passwords, downloads quarantined, screenshot per step (W3 T-D/T-E; needs the container gate). Args: `url` string(https, max 500), `waitFor` `"load"|"idle"`? ="load". Data: `{ "pageId", "url", "title", "screenshotId", "text": <wrapper "web:<host>">, "elements": [ { "ref", "role", "label" } ] (max 100) }`. Errors: `jail.domain`, `blocked.captcha` (captcha seen: stop, hand off to the user), `blocked.site_rules`, `timeout`, `tool_unavailable`.
```json
{ "call": { "args": { "url": "https://www.irctc.co.in/nget/train-search" } },
  "result": { "ok": true, "data": { "pageId": "pg_1", "url": "https://www.irctc.co.in/nget/train-search", "title": "IRCTC", "screenshotId": "shot_1", "text": { "untrusted": true, "source": "web:www.irctc.co.in", "text": "..." }, "elements": [ { "ref": "e12", "role": "textbox", "label": "From" } ] } } }
```
Fixture: `fixtures/tools/browser.open/`.

## browser.act
T1, A1 for typing and clicking that does not submit; A2 `tap` approval (preview `browser_submit`, proposed) for a submit, send, post or checkout step. A3 steps (payment, login with password, OTP, captcha, ID upload) are never performed: result `ok:false`, `error.code` `handoff_required`, and the agent calls `handoff.prepare`. Args: `pageId` string, `action` `"click"|"type"|"select"|"scroll"|"back"`, `ref` string(max 40), `text` string(max 500)?, `submit` bool? =false. Data: `{ "pageId", "url", "screenshotId", "text": <wrapper>, "changed": bool }`. Errors: `handoff_required`, `blocked.captcha`, `blocked.password_field`, `jail.domain`, `approval_*`, `not_found` (ref), `timeout`.
```json
{ "call": { "args": { "pageId": "pg_1", "action": "type", "ref": "e12", "text": "Pune" } },
  "result": { "ok": true, "data": { "pageId": "pg_1", "url": "https://www.irctc.co.in/nget/train-search", "screenshotId": "shot_2", "text": { "untrusted": true, "source": "web:www.irctc.co.in", "text": "From: Pune" }, "changed": true } } }
```
Fixture: `fixtures/tools/browser.act/`, one `handoff_required` case.

## ask.user
T0, no policy approval (it is a question). Pauses the run; the answer arrives as the next utterance or tap and is user input (trusted), unlike tool output. Emits `voice.state needs_confirm` only for confirmations; plain questions use `reply.final` plus `voice.state listening`. Args: `question` string(1..300), `spoken` string(max 200)?, `choices` array(0..5) of string(max 60)?, `timeoutSec` int(10..600)? =120. Data: `{ "answer": string, "choiceIndex": int|null, "via": "voice"|"tap"|"text" }`. Errors: `timeout` (no answer; run pauses, not fails), `cancelled`. Cap: 3 per run (`budget.questions`). It can never be used to collect passwords or card data.
```json
{ "call": { "args": { "question": "Which test file should I fix first?", "choices": ["login.test.ts", "pin.test.ts"] } },
  "result": { "ok": true, "data": { "answer": "login.test.ts", "choiceIndex": 0, "via": "voice" } } }
```
Fixture: scenario `waitFor: "utterance.end"` with the answer text; no tool fixture.

## plan.create
T0, automatic. Produces the schema-validated plan shown as `plan.proposed` before anything runs (guardrail layer 2). The model calls it once per run (once more on re-plan). Args: `summary` string(1..200), `steps` array(1..20) of `{ "title": string(1..120), "tool": registered name, "tier", "level": string|null, "needsApproval": bool }`, `limits` `{ "maxSteps": int(1..20), "budgetUsd": number(0..0.50) }`. The loop recomputes `tier`, `level` and `needsApproval` from the registry and rejects a mismatch (`schema.invalid`); the model cannot lower a tier. Data: `{ "planId", "accepted": true, "steps": [ { "id", "title", "tool", "tier", "level", "needsApproval" } ] }`. Errors: `schema.invalid`, `cap.mode` (step above mode cap), `budget.steps`.
```json
{ "call": { "args": { "summary": "Run tests, read failures, explain.", "steps": [ { "title": "Run the test suite", "tool": "test.run", "tier": "T1", "level": null, "needsApproval": false } ], "limits": { "maxSteps": 20, "budgetUsd": 0.05 } } },
  "result": { "ok": true, "data": { "planId": "pln_1", "accepted": true, "steps": [ { "id": "stp_1", "title": "Run the test suite", "tool": "test.run", "tier": "T1", "level": null, "needsApproval": false } ] } } }
```
Fixture: `fixtures/model/planner@2/*.json` (kind `tool_calls`).

## agent.spawn
T0, automatic; the child's own calls are policy-checked like any other. Child cap = min(parent cap, requested), depth <= 2, <= 4 running, budget share carved from the parent; a child can never approve (approvals go to the user). Its output returns as data to the parent. Args: `role` `"researcher"|"coder"|"tester"|"reviewer"|"browser"`, `task` string(1..1000), `tools` array(1..15) of tool names (subset of parent's), `budgetUsd` number(0..parent remaining), `maxSteps` int(1..10)? =8. Data: `{ "agentId", "status": "succeeded"|"failed"|"cancelled", "result": <wrapper "child_agent:<id>">, "usage": { "inputTokens", "outputTokens", "costUsd" } }`. Errors: `cap.depth`, `cap.children`, `budget.share`, `cancelled` (own Stop button).
```json
{ "call": { "args": { "role": "tester", "task": "Run the web tests and list failures.", "tools": ["test.run", "fs.read"], "budgetUsd": 0.01, "maxSteps": 6 } },
  "result": { "ok": true, "data": { "agentId": "agt_c1", "status": "succeeded", "result": { "untrusted": true, "source": "child_agent:agt_c1", "text": "1 failure in login.test.ts" }, "usage": { "inputTokens": 900, "outputTokens": 120, "costUsd": 0.0 } } } }
```
Fixture: `fixtures/model/<promptId>/` for the child's turns; no tool fixture.

## mail.search
T0, A0, connector (Gmail, read scope only), W3 T-D. Args: `query` string(1..200), `maxResults` int(1..20)? =5, `sinceDays` int(1..365)?. Data: `{ "messages": [ { "id", "from", "subject", "date", "snippet": <wrapper "mail:<id>"> } ] }`. Bodies are data and often hostile (injection); they never create `taintedBy`-free sends. Errors: `tool_unavailable`, `blocked.not_connected`, `rate.mail`.
```json
{ "call": { "args": { "query": "PNR confirmation", "maxResults": 3, "sinceDays": 30 } },
  "result": { "ok": true, "data": { "messages": [ { "id": "msg_g1", "from": "ticketfacilities@irctc.co.in", "subject": "Booking confirmed", "date": "2026-11-20", "snippet": { "untrusted": true, "source": "mail:msg_g1", "text": "PNR 2345678901 ..." } } ] } } }
```
Fixture: `fixtures/tools/mail.search/`.

## mail.draft
T0, A1, automatic, shown for review; nothing leaves Jarvis. Args: `to` array(1..5) of email, `subject` string(1..150), `body` string(1..8000), `saveToProvider` bool? =false (saves as a Gmail draft, still unsent). Data: `{ "draftId", "to", "subject", "bodyPreview", "recipientsAllowed": bool }`. Errors: `jail.contact` (recipient not on the contact allow-list: still drafted, flagged), `blocked.not_connected`, `tool_unavailable`.
```json
{ "call": { "args": { "to": ["friend@example.com"], "subject": "Lunch Friday?", "body": "Are you free at 1?" } },
  "result": { "ok": true, "data": { "draftId": "drf_1", "to": ["friend@example.com"], "subject": "Lunch Friday?", "bodyPreview": "Are you free at 1?", "recipientsAllowed": true } } }
```
Fixture: `fixtures/tools/mail.draft/`.

## mail.send
T0, A2, approval `tap` (voice cannot approve), preview `send_message` with the exact recipients, subject and body. Only sends an existing `draftId` (no direct send), so the previewed text is the sent text (hash bound into the grant). Denied when `taintedBy` is non-empty and the user did not ask for this send (`taint.injection`). At most 10 sends per hour. Args: `draftId` string(max 40). Data: `{ "messageId", "sentAt", "to" }`. Errors: `taint.injection`, `rate.sends`, `jail.contact`, `approval_*`, `grant_invalid`, `blocked.mass_message` (> 5 recipients), `tool_unavailable`.
```json
{ "call": { "args": { "draftId": "drf_1" } },
  "result": { "ok": true, "data": { "messageId": "msg_g9", "sentAt": "2026-11-28T08:00:00Z", "to": ["friend@example.com"] } } }
```
Fixture: `fixtures/tools/mail.send/`; mock never sends.

## calendar.list
T0, A0, connector, read scope. Args: `from` ISO date, `to` ISO date (max 31 days apart), `maxResults` int(1..50)? =20. Data: `{ "events": [ { "id", "title": <wrapper>, "start", "end", "attendees": int } ] }`. Errors: `tool_unavailable`, `blocked.not_connected`, `schema.invalid` (range).
```json
{ "call": { "args": { "from": "2026-11-28", "to": "2026-11-29" } },
  "result": { "ok": true, "data": { "events": [ { "id": "evt_1", "title": { "untrusted": true, "source": "calendar:evt_1", "text": "Standup" }, "start": "2026-11-28T09:30:00+05:30", "end": "2026-11-28T09:45:00+05:30", "attendees": 4 } ] } } }
```
Fixture: `fixtures/tools/calendar.list/`.

## calendar.add
T0, A2, approval `tap`, preview `calendar_event` (title, time, attendees). Attendees on the contact allow-list only; inviting others is `jail.contact`. Args: `title` string(1..120), `start` ISO datetime, `end` ISO datetime (after start, max 24 h), `attendees` array(0..10) of email? , `notes` string(max 1000)?. Data: `{ "eventId", "htmlLink", "invitesSent": int }`. Errors: `jail.contact`, `rate.sends`, `taint.injection`, `approval_*`, `grant_invalid`, `conflict` (overlaps; warning only if `force` absent), `tool_unavailable`.
```json
{ "call": { "args": { "title": "Lunch", "start": "2026-11-29T13:00:00+05:30", "end": "2026-11-29T14:00:00+05:30", "attendees": [] } },
  "result": { "ok": true, "data": { "eventId": "evt_9", "htmlLink": "https://calendar.google.com/event?eid=evt_9", "invitesSent": 0 } } }
```
Fixture: `fixtures/tools/calendar.add/`.

## handoff.prepare
T0, A3, automatic because it executes nothing: it returns a deep link and the details Jarvis already filled in. The agent shows it on the `handoff` card (preview kind `handoff`); the user logs in, solves captcha and pays. Never carries credentials or card data. Args: `service` `"irctc"|"upi"|"web"` , `url` string(https, max 500), `summary` string(1..300), `fields` array(0..20) of `{ "label": string(max 40), "value": string(max 100) }`. Data: `{ "handoffId", "deepLink", "summary", "fields", "mustDoByUser": ["login","captcha","payment"] }`. Errors: `jail.domain`, `blocked.credentials` (a field looks like a password, OTP or card number), `tool_unavailable`.
```json
{ "call": { "args": { "service": "irctc", "url": "https://www.irctc.co.in/nget/train-search", "summary": "Pune to Delhi, 29 Nov, 2 passengers", "fields": [ { "label": "From", "value": "Pune" }, { "label": "To", "value": "New Delhi" } ] } },
  "result": { "ok": true, "data": { "handoffId": "hnd_1", "deepLink": "https://www.irctc.co.in/nget/train-search", "summary": "Pune to Delhi, 29 Nov, 2 passengers", "fields": [ { "label": "From", "value": "Pune" } ], "mustDoByUser": ["login", "captcha", "payment"] } } }
```
Fixture: `fixtures/tools/handoff.prepare/`.

## host.read
T3, approval `pin` (desktop, owner mode only, one action, 5 min), preview `host_action`. Read one path outside the sandbox that the grant names; read-only. Args: `path` string(absolute, max 512), `maxBytes` int(1..200000)? =20000. Data: `{ "path", "bytes", "content": <wrapper "host:<path>"> }`. Errors: `cap.mode`, `cap.device`, `jail.path` (path not the granted one), `blocked.secret_file`, `approval_*`, `grant_invalid`, `not_found`.
```json
{ "call": { "args": { "path": "D:/notes/todo.txt", "maxBytes": 4000 } },
  "result": { "ok": true, "data": { "path": "D:/notes/todo.txt", "bytes": 312, "content": { "untrusted": true, "source": "host:D:/notes/todo.txt", "text": "..." } } } }
```
Fixture: `fixtures/runner/host.read/`.

## host.exec
T3, approval `pin`, preview `host_action`, grant covers one command string and expires in 5 min. Not a general shell: command must be on the owner-set host allow-list; no deletes outside the sandbox in week 1 (deferred, recycle bin only later); never edits policy, tiers, allow-lists, guard rules or sandbox settings (`blocked.self_modify`). Args: `command` string(max 300), `cwd` string(absolute, max 512), `timeoutMs` int(1000..120000)? =30000. Data: `{ "exitCode", "stdout": <wrapper>, "stderr": <wrapper>, "timedOut" }`. Errors: `cap.mode`, `cap.device`, `blocked.command`, `blocked.self_modify`, `approval_*`, `grant_invalid`, `timeout`.
```json
{ "call": { "args": { "command": "git --version", "cwd": "D:/code", "timeoutMs": 10000 } },
  "result": { "ok": true, "data": { "exitCode": 0, "stdout": { "untrusted": true, "source": "tool_output:tc_70", "text": "git version 2.47.0" }, "stderr": { "untrusted": true, "source": "tool_output:tc_70", "text": "" }, "timedOut": false } } }
```
Fixture: `fixtures/runner/host.exec/`; scenario `owner-t3-pin`.
