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

## Can be done without the owner (not done)
- [ ] `git.commit` approval card shows the message and file names, not the content; hash the files at approval time and refuse a commit if they changed. Do this before enabling `Jarvis:EnableGitTools`.
- [ ] Policy engine items 1, 3 and 4 in `decisions.md` (items 2 and 5 need the runner; wiring waits for all).
- [ ] The git, policy and agent-loop suites run only on Windows in CI; the Linux paths are never tested.
- [ ] `web.read` of full article pages often fails.
- [ ] Feedback is saved, but nothing turns it into eval cases.
- [ ] Previews are local only (404 on a hosted server) until they have a proper sign-in.
- [ ] Local mode accepts requests without a token and does not check the Host header; review before any shared use.

## By design
- Files from an earlier conversation ask before being overwritten.
- A conversation that has read the web asks before every write until a new chat.
- Natural server voice is off (paid); use Microsoft Edge for the best free voices.
