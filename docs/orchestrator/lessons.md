# Lessons learned

Newest first. Every correction or failed check adds a line here, updates the rule that was missing, and is logged in `decisions.md`.

- 2026-11-28 · The .NET gate built `Jarvis.sln` but ran a test project that is not in the solution with `--no-build`, so approval tests passed against a stale DLL. Rule: every gate builds both the build target and the exact test project before it runs with `--no-build`.
- 2026-11-28 · An agent reported a runner suite green from `dotnet run --no-build -c Release`; a fresh build showed 3 new failures. Rule: never accept a reported pass; reproduce it with a fresh build and a direct gate run, and never use `--no-build` as proof after edits.
- 2026-11-28 · The dispatcher's in-memory state overwrote manual `state.json` edits and pushed a mock-server commit that the builder had been told not to push. Rule: create `tools/opencode/STOP` before any manual state/worktree repair; do not edit state while workers are in flight.
- 2026-11-28 · The runner gate targeted `Jarvis.sln`, which does not exist on that branch, so acceptance failed before tests ran. Rule: queue entries must carry the build target that actually exists in the job's worktree; docs-only fixes to the gate target are allowed.
- 2026-11-28 · A sensitive API job left 12 unsafe untracked helper files and a misleading `ACCEPTANCE PASSED` log. Rule: for sensitive jobs, inspect `git clean -nd -- src` and remove untracked source before committing only the reviewed diff; never trust `OPENCODE-LOG.txt` over a fresh gate run.
- 2026-11-28 · One runner agent changed `ShellTools.cs`, which its ticket did not name, because the git leak crossed shell invocation. Rule: when a security finding genuinely needs another file, update the queue's allowed-files string explicitly before accepting the commit, and note the scope change in the report.
