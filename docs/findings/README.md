# Findings

One folder for what we learn from real tests, so it is easy to see what broke, why, and whether it is fixed.

| File | What it holds |
|---|---|
| [improvement-log.md](improvement-log.md) | One entry per test round, newest first: what was tested, what failed, the cause, the fix, and the status. |
| [plan-vs-reality.md](plan-vs-reality.md) | The original plan (architecture, safety tiers, 14 FDE topics) against what exists, with what is NOT built. |
| [open-issues.md](open-issues.md) | Only what is still broken or not done, one line each. Read this first. |

**How a round works:** `node scripts/improve-loop.mjs` (web repo) gives Jarvis real tasks against the running local API, approves its file writes, checks each result against fixed rules (files written, short plain reply, nothing code-like spoken, page runs with no script errors) and prints PASS or FAIL. After each round the result is written here, the fix is made, and the round is run again until it passes.

**Rules for this folder:** names and short reasons only. Never a key, a token, a private file's contents or a person's data (CLAUDE.md rules 6 and 7). Notion gets a mirror of the log, never anything more.
