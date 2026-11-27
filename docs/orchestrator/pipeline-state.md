# Pipeline state

Read first in every session; updated at the end of every step. Flow: `docs/WORKFLOW.md`.

- **Wave:** W0 Kickoff (started 2026-11-28).
- **Current step:** 3 (route). Done so far: contracts (api-routes, agent-events, approvals-policy, ownership, mock-server) and ADRs 0004-0005 (proposed); design tokens, DESIGN.md, screen specs and a static shell preview in the web repo.
- **Open gates:** (a) decisions 1-6 and package approval: the owner said "All set then proceed", which is not the explicit "all defaults" the plan asks for, and the auto-mode check blocked self-approval. Needed before `npm ci`, CI setup or scaffolding. (b) Security review of P0-3 and P0-5 before their PRs. (c) Owner picks from the architect's questions: owner-only `policy.json` after W1, ECDSA grant signing, tools contract in W0 or W1.
- **Streams running:** none.
- **Next when the gate clears:** task-manager (tickets per lane), devops (CI with the 300-line and `!important` checks), scaffold of both repos, then W1 lanes in parallel with a Qwen queue for fixtures.
- **Last report:** W0 contracts and design preview (D-029).
