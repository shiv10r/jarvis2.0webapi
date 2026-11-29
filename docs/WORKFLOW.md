# Workflow: the pipeline the orchestrator runs

Like an n8n flow: every step has an input, a "done when" check and a next step. The orchestrator moves to the next step on its own. It pauses **only** at a gate (section 3). Progress is written to `docs/orchestrator/pipeline-state.md` after every step, so a new session (or a context reset) resumes at the same step instead of starting over.

## 1. The steps (one wave)

| # | Step | Who | Done when | Next |
|---|---|---|---|---|
| 1 | **Gate check:** open decisions, approved packages, blockers for this wave | Orchestrator | No gate is open (or the blocked tickets are set aside) | 2 |
| 2 | **Plan:** contracts and tickets with test tables | `architect` + `task-manager` in parallel | Every ticket has files, rules, tests and a tier | 3 |
| 3 | **Route:** sort tickets into the Qwen queue and the agent streams (section 2 and `OPENCODE-GUIDELINES.md` section 3) | Orchestrator | Each ticket has one owner | 4 and 5 together |
| 4 | **Qwen queue:** `node tools/qwen/night.mjs <ids>` in the background | Local Qwen | `tools/qwen/night-report.txt` says Finished | 6 (Qwen items) |
| 5 | **Build streams:** developer agents in worktrees, in the background | Sonnet / Opus agents | Each agent reports its acceptance command green | 6 |
| 6 | **Verify:** `code-reviewer` (+ `security-reviewer` when gated); fix, up to 3 rounds. A Qwen item that failed twice moves to Claude | Reviewers + owning agent | Review clean and tests green | 7 |
| 7 | **Integrate:** merge clean streams into the wave branch locally, rebuild, retest | Orchestrator | Both repos build, all tests pass | 8 |
| 8 | **QA:** device matrix, sandbox escape suite, evals on mocks, gallery | `qa-engineer` | Escape suite 100% blocked, evals at target | 9 |
| 9 | **Docs:** STATUS, FDE-TOPICS, CHANGELOG, scoreboard, decision log | `docs-writer` + `task-manager` (drafts from Qwen, section 2) | Docs match what shipped | 10 |
| 10 | **Push and report:** commit with ticket IDs, push the feature branch, open the PR when the wave plan says so, one report to the owner | Orchestrator | Report sent | Next wave's step 1 |

Steps 4 and 5 run at the same time. While agents build, Qwen works through its queue; nothing waits for Qwen.

## 2. What Qwen does (decided by the orchestrator, D-028)

Qwen 3B passed 1 of 5 pilot tickets, so it gets only work where a wrong answer is cheap and is always checked by a test or by Claude.

| Qwen does | Checked by | Why it fits |
|---|---|---|
| Tiny pure functions (one file, a test table already written, under 60 lines) | The committed tests + Claude review | P0-4 passed first try |
| **Extra test rows:** given a function and its rules, propose edge cases as `[input, expected]` rows | Claude keeps only rows that match the rules, then they join the test file | More coverage for free; a wrong row is simply dropped |
| Mock data and fixtures (JSON for UI states, fake transcripts, sample agent events) | Schema check + test that loads them | Bulk text, no logic |
| First drafts of doc comments, CHANGELOG lines, gallery captions | Claude edits before commit | Low stakes |
| String lists (UI labels, voice prompts, Hindi variants) | Claude review | Repetitive |

**Qwen never:** writes the acceptance tests (they are the quality gate), touches security-gated code (auth, sandbox, redaction, voice commands, approvals), edits more than one file, or makes a design choice. Its work is never committed without Claude's review. Night runs never commit or push.

## 3. Gates: the only reasons to pause

1. A decision the wave needs is still open in `open-decisions.md`.
2. A package is not marked approved in `approved-deps.md`.
3. Merge or deploy (only when the owner says "merge" or "deploy" for that PR number).
4. A security finding still open after 3 fix rounds.
5. Anything that spends paid model tokens on checks, or touches the outside world (A1+ actions).
6. A blocker the owner must clear (Supabase project, hosting, Docker switch).

Everything else continues without asking: Qwen runs, retries, two-strike hand-overs, review rounds, pushes to feature branches, doc updates. If one stream is blocked, the others keep going and the blocked one is listed in the report.

## 4. The state file

`docs/orchestrator/pipeline-state.md` holds: wave, current step, what each stream and the Qwen queue is doing, and open gates. The orchestrator updates it at the end of every step and reads it first in every session. `/status` prints it.

## 5. Acceptance verification

- The orchestrator re-runs every acceptance command itself after a builder reports PASS. A reported PASS in `OPENCODE-LOG.txt` is not evidence.
- Gates must build both the named solution/project and the exact test project before running tests with `--no-build`. A test project outside the solution otherwise runs from a stale DLL.
- Direct console runs with `--no-build` never prove a fresh change; build first, then run.
- For git-based runner jobs the build target is the existing project in that worktree, not `Jarvis.sln` when that file is absent.
- Before manual state edits, create `tools/opencode/STOP` and wait for in-flight workers to finish; the dispatcher keeps state in memory and will overwrite edits.
- For sensitive jobs, inspect untracked source with `git clean -nd -- src`, remove unexpected files, and commit only the reviewed diff.
- Every correction or failed check is recorded in `docs/orchestrator/lessons.md`, the missing rule is added here or to `CLAUDE.md`, and the change is logged in `docs/orchestrator/decisions.md`.
## 5. Rules learnt the hard way (D-029)

- **One branch per piece of work.** Every agent task, ticket or doc change gets its own `feature/jv-<wave>-<topic>` branch and worktree. The wave branch `feature/jv-mvp` only receives merged feature branches. Never commit onto it directly.
- **A closed gate blocks only what depends on it.** When a gate is closed (for example packages not yet approved), keep running every step that does not need it: tickets, CI files, contracts, design, fixtures, docs. Stop and report only when nothing unblocked is left, or at a wave boundary.
- **Do not end a turn between steps.** A report to the owner is step 10, not a break after each agent finishes. After an agent returns, verify its output, commit it on its own branch, and start the next unblocked step in the same turn.
- **Security-gated code is reviewed before it is committed.** The `security-reviewer` runs on the working tree; the commit follows the review. Functions that handle user text also get a 100k-character timing check.
- **At most 4 agents at once** on this machine (memory limit; more caused fork failures). Qwen waits while 4 agents run.
- **Edit code with Edit or Write only.** No sed or node -e replacements on regexes or code.
- **Only named approvals count:** "all defaults", "approve deps", "merge", "deploy". Anything vaguer keeps the gate closed, and unblocked work continues.
- **Agents that must commit get a shell;** otherwise the orchestrator commits and verifies for them.
- **Few, big PRs (CLAUDE.md rule 12).** Lanes merge locally into the wave branch; the owner sees one large PR per repo per milestone. This replaces "one PR per lane" in `docs/tickets/W1/README.md`. Feature branches never trigger deploys: hosting builds only protected branches and milestone PRs. Run build, tests and limits locally before opening the PR so CI runs once.
- **Token budget (CLAUDE.md rule 13).** Max 3 agents at once, none for work a script or one tool call can do. OpenCode builds non-sensitive tickets; Claude writes contracts, acceptance tests and sensitive code and reviews with `tools/opencode/oc.mjs check` first. Five agents at once used up the 5-hour window and killed every running agent.
