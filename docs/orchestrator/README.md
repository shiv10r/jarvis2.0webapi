# Orchestrator log

The orchestrator (main Claude session) keeps its own working memory here, inside the repo, so nothing is forgotten between sessions. The global memory folder is outside the `Codebase` boundary, so it is not used.

| File | What |
|---|---|
| [decisions.md](decisions.md) | Every decision the orchestrator made or recorded: date, what, why, who decided, where it was applied. Newest first. |

## Rules

- **Read `decisions.md` at the start of every session**, before `/start` or any planning.
- Add an entry whenever a choice changes the plan, the rules, the agent kit, a default, or how work is done. Routine edits don't need one.
- Owner decisions on open questions go to [../open-decisions.md](../open-decisions.md) first; this log links to them.
- Big, hard-to-reverse technical choices also get an ADR in [../decisions/](../decisions/) (written by the architect). This log is the short running record; ADRs are the long form.
- Never write secrets or personal data here.

## Entry format

```
## D-NNN · YYYY-MM-DD · short title
- **Decided by:** owner | orchestrator (default) | orchestrator (owner approved)
- **What:** one or two sentences.
- **Why:** one or two sentences.
- **Applied in:** files or commits.
- **Revisit if:** condition (optional).
```
