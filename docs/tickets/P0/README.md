# Pilot batch P0

Five small pure-logic tickets with the acceptance tests already written and committed on each branch. They need no package, hosting or answer to decisions 1–6. Purpose: learn how OpenCode and Qwen perform before the big waves, and fix the routing from real results. Rules and loop: `../../OPENCODE-GUIDELINES.md`.

| Ticket | Tier | Security gate | Branch | Worktree | Tests |
|---|---|---|---|---|---|
| [P0-1](P0-1.md) sentence splitter | T-QW | no | `feature/jv-p0-qw-1` | `.worktrees/jarvisv2.0webapp-p0-1` | 14 |
| [P0-2](P0-2.md) speakable text | T-OC | no | `feature/jv-p0-oc-2` | `.worktrees/jarvisv2.0webapp-p0-2` | 21 |
| [P0-3](P0-3.md) voice commands | T-OC | yes | `feature/jv-p0-oc-3` | `.worktrees/jarvisv2.0webapp-p0-3` | 44 |
| [P0-4](P0-4.md) percentiles | T-QW | no | `feature/jv-p0-qw-4` | `.worktrees/jarvisv2.0webapp-p0-4` | 11 |
| [P0-5](P0-5.md) PII masking | T-OC | yes (privacy) | `feature/jv-p0-oc-5` | `.worktrees/jarvisv2.0webapp-p0-5` | 16 |

All worktrees are under `C:\Users\ADMIN\Codebase\jarvisv2.0\.worktrees\`. Each test run is `node --test <test file>` from the worktree root (Node 24 runs TypeScript directly; no package needed).

## Start prompt

Open the builder inside one worktree folder and paste:

```
You are a builder on Jarvis 2.0. Work only inside this folder (a git worktree).
1. Read AGENTS.md in this folder.
2. Read the ticket: C:\Users\ADMIN\Codebase\jarvisv2.0\jarvis2.0webapi\docs\tickets\P0\P0-<n>.md
3. Do exactly what the ticket says. Do not edit the test files.
   Stop when the acceptance command passes.
4. Commit on this branch. Write REPORT.md in this folder (do not commit it)
   using the template in the ticket.
5. If anything is unclear or a test looks wrong, stop and describe it in
   REPORT.md. Do not guess and do not change a test to make it pass.
```

Replace `<n>` with the ticket number. When a builder is done, tell Claude the ticket number; Claude reviews the branch and updates `../../orchestrator/agent-scoreboard.md`.
