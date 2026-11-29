# jarvis2.0webapi: rules for coding agents (OpenCode and others)

Read `docs/OPENCODE-GUIDELINES.md` first; it has the full flow, report template and review checklist. The root `C:\Users\ADMIN\Codebase\AGENTS.md` security boundary applies on top of these rules.

- Work on one ticket at a time from `docs/tickets/`, on the branch named in the ticket (`feature/jv-<wave>-<agent>-<n>`, agent is `oc` or `qw`), in the worktree named in the ticket. The acceptance tests are already on your branch: make them pass and never edit them.
- Write `REPORT.md` in the worktree root when you finish (do not commit it).
- Touch only the folders the ticket names. Never edit `docs/contracts/`, `docs/decisions/`, `docs/orchestrator/`, `.claude/`, `AGENTS.md` or `CLAUDE.md`.
- No new packages (only `docs/approved-deps.md`, from the lockfile). No Docker or Ollama.
- No source file over 300 lines. No static mutable state. Tests use the mock provider, never a live model.
- Never read, print or commit secrets.
- Never touch `main` or `devlop01`, force-push, merge, or approve a PR. Only the owner merges.
- Jarvis v1 (`C:\Users\ADMIN\Codebase\jarvis`) is a separate project: read-only, and only to learn when stuck.
- If the ticket is unclear or a contract looks wrong, stop and write the question in the ticket report.
