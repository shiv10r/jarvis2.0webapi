# Lessons learnt

Read before every wave (CLAUDE.md rule 11). Newest first. Format: what happened → the rule that prevents it.

- **2026-11-28, free hosting has small quotas:** many small PRs would burn Vercel, Render and CI minutes. -> One big PR per repo per milestone; feature branches never deploy (CLAUDE.md rule 12).
- **2026-11-28, tests passed but code was unsafe:** my own redaction code passed 16/16 tests yet had a ReDoS (17 to 23 s on 100k characters) and leaked cards followed by a CVV. The security-reviewer found it, after I had already pushed. -> Security-gated code goes through security-reviewer BEFORE it is committed, and every function that handles user text is tried with 100k-character input and with its secret next to other digits or text.
- **2026-11-28, scripted edits corrupted a file:** a node -e string replace lost regex backslashes and broke redact.ts. -> Edit code only with the Edit or Write tools, never with sed or node -e replacements on regexes.
- **2026-11-28, CI nobody ran:** the CI file would have failed every PR (node --test on a folder) and its limits check could be dodged by a folder named build. The code-reviewer caught both. -> Review CI configs by running the exact command; test the rules against dodges.
- **2026-11-28, Qwen output needs curation:** of 63 drafted phrases only 26 were usable; its Hinglish was poor and some items were off-intent. -> Qwen supplies drafts only, a script owns labels and structure, Claude curates before commit. Qwen runs one request at a time on this machine.
- **2026-11-28, too many agents at once:** five agents plus Ollama caused bash fork failures (out of memory). -> Run at most 4 agents at the same time and keep Qwen idle while they run, unless memory is checked first.
- **2026-11-28, agent without a shell:** the contracts-fix agent had no git, so nothing was committed. -> Give agents a Bash tool when they must commit, or commit for them and verify the files and line counts.
- **2026-11-28, ambiguous words are not approvals:** I first read "all set, proceed" as accepting decisions and packages; the safety check blocked it. -> Only the exact approval the plan names ("all defaults", "approve deps", "merge", "deploy") counts; keep all unblocked work moving meanwhile.
- **2026-11-28, shared branch:** contracts, design, docs and tools were committed straight onto `feature/jv-mvp`. → One branch and worktree per task; the wave branch only receives merges (CLAUDE.md rule 3, WORKFLOW section 5).
- **2026-11-28, stopped too early:** the pipeline paused after two agents because package approval was open, though only installs need it. → A closed gate blocks only the steps that depend on it; keep running everything else.
- **2026-11-28, guard tests covered one state:** tests assumed the Ollama switch was off and broke when it was turned on. → Test every switch-gated rule in both states.
- **2026-11-28, resources never checked:** the 7B model needs 3.1 GB of free RAM; the machine did not have it. → Check memory, disk and time before choosing a tool or model.
- **2026-11-28, failure modes unplanned:** server drops, a 5-minute fetch timeout and a repeat-loop abort all broke runs. → For every tool list: on/off states, resource limits, how it fails; build retries and stream long calls.
- **2026-11-28, claimed value without measuring:** the Qwen pilot was sold as a cost saving. It passed 1 of 5. → Measure tokens, time and pass rate from the first run; give Qwen only tiny, checkable work.
- **2026-11-27, assumptions stated as fact:** "Ollama is a system service" and "the one-liner works" were wrong. → Verify with a command before saying it; mark guesses as guesses.
- **2026-11-27, v1 and v2 mixed:** a v1 plan mentioned v2. → v1 and v2 stay independent; they may only read each other.
