# Lessons learnt

Read before every wave (CLAUDE.md rule 11). Newest first. Format: what happened → the rule that prevents it.

- **2026-11-28, shared branch:** contracts, design, docs and tools were committed straight onto `feature/jv-mvp`. → One branch and worktree per task; the wave branch only receives merges (CLAUDE.md rule 3, WORKFLOW section 5).
- **2026-11-28, stopped too early:** the pipeline paused after two agents because package approval was open, though only installs need it. → A closed gate blocks only the steps that depend on it; keep running everything else.
- **2026-11-28, guard tests covered one state:** tests assumed the Ollama switch was off and broke when it was turned on. → Test every switch-gated rule in both states.
- **2026-11-28, resources never checked:** the 7B model needs 3.1 GB of free RAM; the machine did not have it. → Check memory, disk and time before choosing a tool or model.
- **2026-11-28, failure modes unplanned:** server drops, a 5-minute fetch timeout and a repeat-loop abort all broke runs. → For every tool list: on/off states, resource limits, how it fails; build retries and stream long calls.
- **2026-11-28, claimed value without measuring:** the Qwen pilot was sold as a cost saving. It passed 1 of 5. → Measure tokens, time and pass rate from the first run; give Qwen only tiny, checkable work.
- **2026-11-27, assumptions stated as fact:** "Ollama is a system service" and "the one-liner works" were wrong. → Verify with a command before saying it; mark guesses as guesses.
- **2026-11-27, v1 and v2 mixed:** a v1 plan mentioned v2. → v1 and v2 stay independent; they may only read each other.
