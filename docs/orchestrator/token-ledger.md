# Token ledger: who did what, and what it cost

Purpose: show how much the free builders (OpenCode, local Qwen) really save against paid Claude. Update at the end of every ticket. "Measured" comes from the harness or Ollama; "estimate" is labelled.

## Paid Claude subagent tokens so far (measured, from agent completion reports, 2026-11-28)

| Work | Agent | Tokens |
|---|---|---|
| W0 tickets (109) | task-manager | 217,484 |
| W0 contracts + 2 ADRs | architect | 91,074 |
| Mock provider + failover | ai-engineer | 59,895 |
| API skeleton | backend-dev | 75,067 |
| Scenario fixtures + validator | qa-engineer | 82,445 |
| Tools contract | ai-engineer | 71,353 |
| Contract fixes | architect | 62,179 |
| Code review (CI + contracts) | code-reviewer | 52,602 |
| Design tokens + preview | ui-ux-designer | 46,230 |
| CI fixes | devops | 36,347 |
| CI workflows | devops | 35,772 |
| Security review P0-3/P0-5 | security-reviewer | 36,308 |
| Security re-review of the runner | security-reviewer | 85,105 |
| **Subtotal (13 finished agents)** | | **951,863** |
| Not counted (died on the 5-hour limit, tokens unreported) | policy, runner, routes, mock server, contract gaps | unknown, large |
| Not counted | this orchestrator session (planning, review, coordination) | unknown, the largest share |

## What the free builders produced

| Builder | Work | Measured | Honest value |
|---|---|---|---|
| Qwen 3B (local) | P0-4 stats (24 lines, 74 s, passed first try; I fixed 1 line) | about 1.2k tokens of drafting | tiny |
| Qwen 3B | P0-1, P0-2, P0-3, P0-5: failed twice each, Claude rewrote | 0 saved; Claude paid for review plus rewrite | negative |
| Qwen 3B | router eval phrases: 26 of 63 kept | free | small |
| Qwen 3B | demo data (in progress) | free | small |
| OpenCode (Big Pickle) | runner hardening: suite 49/49 plus 3/3, but the independent review found only 1 of 3 claimed fixes complete and a critical design gap | not measurable | **mixed**: useful drafting, but its claim of done was wrong; Claude paid 85k tokens to find that out. Net saving unclear |

## Who does what (share of the work)

| Job | Who | Paid? |
|---|---|---|
| Planning, contracts, tickets, test tables, orchestration | Claude | yes, the largest cost |
| Review (check script first, then reading the diff, security review for gated code) | Claude | yes |
| Writing code for non-sensitive tickets | OpenCode (free) | no |
| Writing code for sensitive tickets (policy, runner, auth, approvals, redaction) | Claude, with OpenCode allowed to fix findings when the check script and a Claude review follow | partly |
| One tiny pure function | Qwen 3B | no |

Conclusion so far: Claude's share is still most of the paid tokens, because planning, tests and review are Claude's and I also ran 12 parallel agents. The free builders have saved little yet (Qwen about nothing; OpenCode one real fix round). The savings only appear if OpenCode builds the bulk of the 109 tickets while Claude spends tokens on contracts, tests and the free `oc.mjs check` gate. Target: at least 70% of changed lines written by OpenCode or Qwen, with paid tokens limited to planning, tests and review.

## How to keep it honest (per ticket row)

Record: ticket, builder, lines changed (`git diff --shortstat <base>`), pass on try 1 or 2, Claude tokens spent on it (agent report or estimate), and the Qwen/Ollama counts from `tools/qwen/metrics.jsonl`. The live page `node tools/qwen/status.mjs` shows the Qwen part.
