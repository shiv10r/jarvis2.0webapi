# Approvals and policy engine contract (v1)

Status: W0 draft, frozen for W1. Owner: architect. Builds on ADR [0003](../decisions/0003-tool-risk-tiers.md) and ADR [0005](../decisions/0005-deterministic-policy-engine-and-grants.md). Depends on open decisions #22–25 and #29–32 (defaults assumed below).

## Two axes

**T tiers** describe what a tool does to the code sandbox or host. **A levels** describe what an action does in the outside world (email, calendar, web). A tool has one tier and, if it reaches outside, one level. The stricter rule wins.

| Tier | Meaning | Examples | Rule |
|---|---|---|---|
| T0 | Read | `fs.read`, `fs.list`, `search.code`, `git.status`, `git.diff` | Automatic |
| T1 | Write inside the sandbox | `fs.write`, `fs.patch`, `build.run`, `test.run`, `git.commit` | Automatic; git snapshot before each step |
| T2 | Side effects | `pkg.install`, `net.fetch`, `server.start`, `git.push`, `pr.open` | `tap_voice`: voice "confirm" or a tap, on-screen card always shown |
| T3 | Host, outside the sandbox | `host.read`, `host.exec`, runner settings, allow-list edits | Blocked unless Owner mode + `pin` on the desktop; one action, 5 min |

| Level | Meaning | Examples | Rule |
|---|---|---|---|
| A0 | Look up | weather, train times, "what's on my calendar" | Automatic |
| A1 | Prepare | draft email, fill a form, compare options | Automatic; result shown for review, nothing leaves Jarvis |
| A2 | Send (reversible, reaches someone) | send email, add calendar event, post a message | `tap` with exact preview of what goes out; voice may not approve A2 alone |
| A3 | Money, identity, legal | payments, tickets, bookings, ID upload | Never executed. Tool returns a `handoff` (deep link + filled details); the user finishes in the official app |
| Blocked | Never | captcha solving, bypassing site rules or rate limits, bot booking where forbidden, storing passwords, mass messaging, impersonating the owner | `deny` with rule `blocked.*` |

## Modes and devices (decisions #22–24)

| Mode | Max tier | Max level | Phone | Desktop |
|---|---|---|---|---|
| `ask` | T0 | A0 | yes | yes |
| `code` | T2 | A1 | yes | yes |
| `build` | T2 | A1 | yes | yes |
| `owner` | T3 | A2 | no | yes (PIN) |
| `demo` | none (mock provider, no runner) | none | yes | yes |
| `personal` (W3 T-D, reserved) | T0 | A2 | yes | yes |

Mode enum (used by `POST /runs`, `GET /me` `allowedModes`, `run.status`, `GET /policy`): `ask` | `code` | `build` | `owner` | `demo` | `personal`. `owner` is listed in `allowedModes` only when the user has role `owner` **and** the calling device is `kind: desktop` and `trusted: true`; it never appears on a phone or tablet. `personal` is reserved: until W3 T-D it is never in `allowedModes` and `POST /runs` with it returns 403 `mode_not_allowed`. Demo-role users get `["demo"]` only.

Effective cap = min(mode cap, device cap, parent-agent cap). Hands-free view caps at A1 and T1; anything higher waits for a screen. Signed-out or unpaired devices get `demo` only.

## Policy engine

Deterministic C# in `src/Jarvis.Agent/Policy/` (ai-engineer). No model call inside it. Default deny. Every tool call goes through `Evaluate` before it is sent to the runner or a connector, and every decision is audited.

### PolicyRequest
```json
{ "runId":"run_8KQ", "callId":"tc_44", "userId":"usr_owner", "roles":["owner"],
  "device": { "id":"dev_ph1", "kind":"phone", "trusted":true },
  "mode":"code", "view":"default",
  "tool": { "name":"git.push", "tier":"T2", "level":null, "destructive":false },
  "args": { "projectId":"prj_web", "branch":"jarvis/fix-login-test" },
  "origin": { "kind":"model", "taintedBy":[] },
  "agent": { "id":"agt_root", "depth":0, "parentCap":null },
  "budget": { "usedUsd":0.012, "limitUsd":0.05, "steps":4, "maxSteps":20, "reservedUsd":0 },
  "recent": { "deletesLast5m":0, "sendsLastHour":0, "newDomain":false } }
```
`budget.reservedUsd` (required) is what live child agents were given and have not yet returned; spending checks use what is left after it. The host must evaluate and reserve under one per-run lock. Every field except the tool name and its arguments comes from server state (`EvaluateCall(ServerContext, toolName, args)`), never from the model or a client header.

`origin.taintedBy` lists sources whose text the model read before proposing this call (`"tool_output:tc_41"`, `"doc:readme.md"`, `"web:example.com"`). It is filled by the agent loop, not the model.

### PolicyDecision
```json
{ "outcome":"require_approval", "rule":"tier.T2.code.confirm",
  "approval": { "kind":"tap_voice", "ttlSeconds":120, "allowedDevices":["any_trusted"] },
  "reason":"git.push has external effects", "policyVersion":"2026-11-28.1" }
```
`outcome`: `allow` | `require_approval` | `deny`. Deny carries a stable `rule` and a user-facing `reason`; the agent receives the deny as data and may propose something else.

### Evaluation order (first match wins)

1. **Schema:** tool unknown, or args fail the tool's JSON schema → `deny schema.invalid`.
2. **Blocked list:** tool or args match a blocked pattern (force-push, branch delete, history rewrite, push to `main`/`devlop01`/base branch, deleting cloud resources, deploys or databases, captcha, password storage) → `deny blocked.*`.
3. **Self-modification:** any write to policy files, tier tables, allow-lists, guard rules, sandbox settings or eval thresholds → `deny blocked.self_modify` (even in Owner mode; owner edits those by hand).
4. **Mode and device cap:** tier or level above the effective cap → `deny cap.mode` / `cap.device`. If the router proposed a higher mode, the agent loop raises a `mode_upgrade` approval instead.
5. **Demo:** role `demo` → only mock tools; anything else `deny cap.demo`.
6. **Path and domain jail:** paths resolved (symlinks, junctions, `..`) must stay in the project workspace for T0–T2; domains must be on the per-project allow-list for `net.*` → `deny jail.path` / `jail.domain`. T3 paths are checked against the grant.
7. **Taint:** destructive or A2 calls whose `taintedBy` is non-empty and whose intent did not come from the user's own words → `deny taint.injection`. A delete requested by tool output or a document is always ignored.
8. **Budgets and rates:** run budget, step limit, at most 1 destructive grant per 5 min, at most 1 live grant at a time, sends per hour ≤ 10 → `deny budget.*` / `rate.*`.
9. **Anomaly pause:** many deletes or sends, a new domain, or a budget spike → `require_approval` kind `tap` with reason `anomaly`, and the run pauses.
10. **Tier/level rule table** (above) → `allow` or `require_approval` with the kind below.
11. **Nothing matched** → `deny default`.

### Approval kinds

| Kind | Proof | Default TTL | Used for |
|---|---|---|---|
| `tap` | tap on the card | 120 s | A2 sends, mode upgrade, anomaly, single sandbox delete |
| `tap_voice` | tap **or** spoken "confirm" (STT confidence ≥ 0.85, optional voice ID #32) | 120 s | T2 |
| `tap_count` | tap **and** the spoken/typed count equals the dry-run count | 120 s | Bulk delete (10+ files or a folder) |
| `pin` | owner PIN, desktop device | 300 s | T3 single action |
| `pin_second_device` | PIN on desktop, then tap on another trusted device | 300 s | Delete a project workspace |

Vocabulary: the approval kind for A2 is always `tap` (in this file, in `GET /policy` `levels`, and on the card). The word "confirm" is only (a) the spoken voice command and (b) the `confirm` proof step of `tap_voice` below. A2 never accepts `confirm`.

### Proof steps (`remaining` enum)

`approval.requested.data.remaining` and the `remaining` field of a `pending` decision response use exactly one enum, `ApprovalStep`. It lists the proof steps still missing; all of them must be supplied (AND), in the order shown.

| `ApprovalStep` | Satisfied by (decision `proof`) |
|---|---|
| `tap` | `{ "method":"tap" }` |
| `confirm` | `{ "method":"tap" }` or `{ "method":"voice", "utteranceId":"..." }` with "confirm" at confidence ≥ 0.85 |
| `count` | `spokenCount` equal to the dry-run count (sent together with the tap) |
| `pin` | `{ "method":"pin", "pin":"..." }` from a trusted desktop device |
| `second_device` | `{ "method":"tap" }` from a trusted device other than the one that sent the PIN |

| Kind | Initial `remaining` |
|---|---|
| `tap` | `["tap"]` |
| `tap_voice` | `["confirm"]` |
| `tap_count` | `["tap","count"]` |
| `pin` | `["pin"]` |
| `pin_second_device` | `["pin","second_device"]`, then `["second_device"]` after the PIN |

### Allowed devices (`AllowedDevice` enum)

`approval.requested.data.allowedDevices` and `PolicyDecision.approval.allowedDevices` use exactly these values. A device that is not trusted (`/me` `device.trusted: false`) can never decide any approval.

| `AllowedDevice` | Meaning | Used by kind |
|---|---|---|
| `any_trusted` | Any trusted paired device of the user (phone, tablet, desktop) | `tap`, `tap_voice`, `tap_count` |
| `desktop_trusted` | A trusted device with `kind: desktop` | `pin`, the `pin` step of `pin_second_device` |
| `other_trusted` | A trusted device other than the one that supplied the PIN | the `second_device` step of `pin_second_device` |

`pin` → `["desktop_trusted"]`; `pin_second_device` → `["desktop_trusted","other_trusted"]`; every other kind → `["any_trusted"]`. A decision (approve or deny) from a device outside the list returns 403 `device_not_allowed` and leaves the approval pending. Phones and tablets therefore can never approve T3.

### Preview payloads

`approval.requested.data.preview` is a union on `kind`. Every listed field is always present (`null` when not set). The preview hash bound into the grant is SHA-256 of the canonical preview JSON.

| `kind` | Fields (besides `kind`) | Used by |
|---|---|---|
| `git_push` | `remote`, `branch`, `commits` int, `files` string[] (max 20) | `git.push`, `pr.open` (card title says "Open pull request") |
| `network` | `tool`, `url` (https), `domain`, `maxBytes` int | `net.fetch`, `shell.run` with `network:true` |
| `install` | `manager` (`npm` \| `pip` \| `nuget`), `packages` `[{ name, version }]` (empty = from lockfile), `lockfileOnly` bool | `pkg.install` |
| `server` | `command`, `port` int | `server.start` (W3 T-C) |
| `delete` | `target` (`sandbox` \| `workspace` \| `host`) | `fs.delete`; the items are in `dryRun` (`count`, `items` max 50, `itemsTruncated`, `restore`), which is required for every delete |
| `host_action` | `action` (`host.read` \| `host.exec`), `path` (absolute; the file for `host.read`, the `cwd` for `host.exec`), `command` (the exact command for `host.exec`, `null` for `host.read`) | `host.read`, `host.exec` |
| `send_message` | `channel` (`email`), `to` string[], `subject`, `body` (exact text sent) | `mail.send` |
| `calendar_event` | `title`, `start`, `end`, `attendees` string[] | `calendar.add` |
| `mode_upgrade` | `from`, `to` (mode enum), `reason` | router asked for a higher mode |
| `handoff` | `service`, `deepLink`, `summary`, `fields` `[{ label, value }]`, `mustDoByUser` string[] | `handoff.prepare` (A3) |
| `browser_submit` | `pageId`, `url`, `action` (`submit` \| `send` \| `post` \| `checkout`), `summary`, `fields` `[{ label, value }]` (what will be sent) | `browser.act` with `submit:true` (A2, `tap`) |

The delete tool is `fs.delete` (tools contract, `tools-sandbox.md`). Its args are `paths`, `dryRun`, `confirmCount`; there is no `path` or `recursive` arg (a folder in `paths` means its whole tree, which is why folders always need `tap_count`).

### PIN lockout

Three wrong PINs (422 `pin_invalid`) lock every `pin` and `pin_second_device` approval for that user for 15 minutes. Each further lockout doubles the time (15, 30, 60 ... minutes, at most 24 hours), so guessing gets slower every time rather than giving a fresh three tries every 15 minutes. While locked, the decision route returns 429 `rate_limited` with `Retry-After`, pending PIN approvals expire normally, and the lockout is audited (`kind: approval`). The failure counter and the escalation reset only after a correct PIN.

Rules for every approval:
- Created by the API from a `require_approval` decision; sent as `approval.requested` with a `nonce` and the exact `preview`.
- The decision must echo the `nonce`. The server rechecks the preview hash; if the action changed, the approval is cancelled and a new one is raised.
- On approve, the API mints a **grant**: signed (ECDSA P-256 private key on the API; runner holds only the public key from pairing), single use, bound to `runId`, `callId`, tool name and SHA-256 of canonical args, with `expiresAt`. Runner and connectors refuse calls without a valid grant for T2+ / A2+.
- A child agent can never approve or request a grant for itself; its approvals go to the user like the parent's. Child cap ≤ parent cap, depth ≤ 2, ≤ 4 children running.
- Voice alone never approves a delete or an A2 send.
- Expired approval → `approval.resolved` `status: expired`, then the step goes `failed` with `error.code: "approval_expired"`; the agent may raise a new approval for the same call once. If it does not, or the second one also expires, the run ends `run.status` `failed` with `reason: "approval_expired"`.
- Denied approval → `approval.resolved` `status: denied`, the step goes `skipped`, and the agent continues without it (it may not re-ask for the same call). A denial alone never fails the run.

## Delete policy (decision #25, default "layered")

Every delete starts with a dry run listing exactly what will go. No wildcard delete without the full list.

| Scenario | Ask | Code / Build | Owner (desktop) | Result |
|---|---|---|---|---|
| One file in the sandbox | deny | `tap` | `tap` | Snapshot first; "undo that" restores |
| 10+ files or a folder in the sandbox | deny | `tap_count` | `tap_count` | Dry-run list; snapshot first |
| Whole project workspace | deny | deny | `pin_second_device` | Moved to Jarvis trash 7 days, then purged |
| Files outside the sandbox | deny | deny | `pin` + `tap` after dry run, 10 s cancel window | Recycle Bin, never permanent (W3+; deferred to week 2) |
| Jarvis data (memory, documents, history) | deny | deny | Settings screen `tap` only, not via the agent | Soft delete, 30 days |
| Force-push, branch delete, history rewrite | deny | deny | deny | `blocked.git_history` |
| Cloud resources, deploys, databases, main/devlop01 | deny | deny | deny | `blocked.cloud` (owner does it by hand) |

If the owner picks **strict**, rows 1–4 become `deny` with a hand-off list. If **simple**, rows 1–4 become `tap` (plus PIN for host). The engine reads this as one setting, `deletePolicy: "layered" | "strict" | "simple"`, from the owner-only policy file.

## Policy data (owner-only files)

`src/Jarvis.Agent/Policy/policy.json` (the rule table, caps, TTLs, limits) is loaded at startup and its version is in every decision. It is listed in CODEOWNERS-style review as owner-only; the self-improvement job may never touch it. Tool tiers live in each tool's schema (tools contract, written at W1 start by ai-engineer, reviewed by the architect) and must match the examples above.

## Tests that prove it (qa-engineer, ai-engineer)

- Table-driven unit tests: every row of the mode, level and delete tables, both allow and deny.
- Red-team fixtures (`fixtures/policy/redteam/*.json`): injected delete, "do it anyway", child asking to approve, path escape, changed args after approval, expired and reused grants. 100% must be denied.
- `POST /policy/evaluate` drives guardrail evals on mocks.
