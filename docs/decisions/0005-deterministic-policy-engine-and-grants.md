# 0005: Deterministic policy engine and single-use grants

Date: 2026-11-28. Status: proposed (architect, W0). Extends [0003](0003-tool-risk-tiers.md).

## Context
Jarvis acts on voice input that can be misheard and reads tool output and documents that can carry prompt injection. Tiers (T0–T3) cover the sandbox; outside-world actions need levels (A0–A3). The model must not be the thing that decides what is allowed.

## Decision
- A policy engine in plain C# (`src/Jarvis.Agent/Policy/`) evaluates every tool call with a fixed, ordered rule list and default deny. No model call inside it. Rules, caps and TTLs come from an owner-only `policy.json` whose version is stamped on each decision and audit row.
- Approvals carry a `nonce` and an exact preview. Approving mints a server-signed (ECDSA P-256, `System.Security.Cryptography`), single-use grant bound to run, call, tool and the SHA-256 of canonical args, with a short expiry (120 s; 300 s for PIN). Runner and connectors refuse T2+/A2+ calls without a matching grant.
- The agent loop records provenance (`taintedBy`); destructive or A2 calls driven by tool output or retrieved text are denied.
- Voice alone never approves a delete or an A2 send. A3 is never executed, only handed off.
- No API route changes policy; the self-improvement job may not touch policy files.

## Alternatives
- Ask the model to self-police (LLM guard): not deterministic, can be injected.
- Long-lived session permissions ("allow pushes for this run"): fewer prompts, but one mistake covers many actions.
- JWT grants: heavier than needed.
- HMAC grants: simpler, but the runner would hold the same key and could mint its own grants. ECDSA lets the runner hold only the public key.

## Consequences
More approval taps on T2 work. Grants must be verified on the runner, so the runner gets the public verification key at pairing (never the private key or user tokens); the API tracks used grant IDs and the runner keeps a short used-ID list to refuse replays. Red-team fixtures and table tests become required for any policy change, and the security-reviewer gates this folder.

## Changed

2026-11-28, contract review fixes (no change to the decision itself):

- One `ApprovalStep` enum for `remaining`: `tap` | `confirm` | `count` | `pin` | `second_device`, with the initial value per approval kind (approvals-policy.md).
- A2 vocabulary is `tap` everywhere, including `GET /policy` `levels`; "confirm" is only the voice command and the `tap_voice` step.
- Expired approval: step `failed` with `error.code: approval_expired`; one re-ask allowed; otherwise run `failed` with `reason: approval_expired` (added to the run reason list). Denied approval: step `skipped`, run continues; `approval.resolved` is always emitted first.
- PIN lockout (3 wrong PINs, 15 min, 429 while locked) written into approvals-policy.md.
- Full mode enum stated for `POST /runs` and `/me`; `owner` only for role owner on a trusted desktop; `personal` reserved until W3 T-D.
