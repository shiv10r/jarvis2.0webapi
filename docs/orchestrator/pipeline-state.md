# Pipeline state

Read first in every session. Flow: WORKFLOW.md, HANDOFF.md, OPENCODE-PLAN.md, REAL-MVP-PLAN.md. Updated 2026-11-28 15:20 IST.

## Running now
- Real API on http://localhost:5080 (workspace .cache/demo-workspace) and web app on http://localhost:5173 (from worktree jarvisv2.0webapp-w1-web-features). Check: `node scripts/e2e-real.mjs` in that worktree (10/10).
- OpenCode dispatcher (tools/opencode): plan steps (L5-8), transcript (L5-9), terminal panel (L5-5), then changes panel, stop/undo, hands-free, Groq, Gemini, provider registry, four route security fixes. Takeover rule applies.

## Done and verified (own branches, nothing merged, no PRs)
- agent loop, tools, grants: feature/jv-w1-agent-loop (31 tests); real API: feature/jv-w1-real-api (16 tests); web scaffold: feature/jv-w1-web-scaffold; web app: feature/jv-w1-web-features (39 tests + e2e 10/10).
- earlier: skeleton, providers (27), fixtures, mock server (7/7), contracts, tools contract, 109 tickets, CI, design, helpers by OpenCode.

## Next (Claude lane, in order)
1. Join J1/J3: merge providers registry (OpenCode) into real-api; real Groq and Gemini selected by env var names; owner sets keys at the end.
2. Personal-token login and device checks; re-review the route fixes; signed grants wired into approvals.
3. T1/T2 write and run tools behind the approval card (runner stays not-a-sandbox).
4. PWA manifest and service worker; hosting config (build only protected branches).

## Owner end-review list (rule 15)
Decisions 1-6 defaults; the 21 approved packages; missing @types packages for typecheck; keys (GROQ_API_KEY, GEMINI_API_KEY) as env vars; ownership gaps; policy.json owner-only; ECDSA; fonts and mode colours; hosting accounts; merge and deploy.
