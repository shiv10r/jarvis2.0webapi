# Open issues (read this first)

Updated after every test round. Remove a line when it is fixed and tested. Last updated 2026-12-05, after waves W7 and W8.

**Biggest gaps against the original plan** (full list in [plan-vs-reality.md](plan-vs-reality.md)): runner not wired and no sandbox, no Postgres or pgvector, no learned embeddings, no pull requests from Jarvis, not deployed.

## Needs the owner
- [ ] Runner and any command execution: the sandbox container switch in `.claude/jv2-allow.json`.
- [ ] Database: a Postgres with pgvector, and an OK to install the approved Python packages from a requirements file in the repo.
- [ ] Live model runs: the end-to-end replay (`scripts/ui-replay.mjs`), judge calibration (`evals/agent --judge-live`), Build mode completion rate, answer faithfulness.
- [ ] Pull requests from Jarvis: a GitHub token as an environment variable.
- [ ] Deploy: hosting accounts, dashboard secrets, go-ahead.
- [ ] Real phone check (iPhone and Android).

## Planned, needs nothing from the owner, not started
- [ ] Context budget and temperature per task (FDE topic 1).
- [ ] Code-aware chunking by function (topic 7; the third strategy built is markdown headings).
- [ ] A rerank step in retrieval (topic 6).

## Known limits
- [ ] Policy engine items 2 and 5 need the runner; the engine is not wired.
- [ ] `git.commit`: an edit made between the final check and git's own read is not caught.
- [ ] `web.read` of full article pages still often fails; Jarvis now gives the search feed's summary and says so.
- [ ] Previews are local only (404 on a hosted server) until they have a proper sign-in.
- [ ] A policy command check cannot stop every way of printing a tracked secret; the runner needs file jailing or output redaction.

## By design
- Files from an earlier conversation ask before being overwritten.
- A conversation that has read the web asks before every write until a new chat.
- Natural server voice is off (paid); use Microsoft Edge for the best free voices.
