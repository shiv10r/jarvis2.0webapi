# Jarvis 2.0 status

`/start` runs the first stage that is not done. The task-manager updates this file at the end of each stage.

| Stage | Status | Branch | Notes |
|---|---|---|---|
| S0 Kickoff | blocked | feature/jv-mvp | Needs decisions 1–6 in open-decisions.md (incl. package approval) |
| S1 Core | todo | feature/jv-mvp | |
| S2 Agent and sandbox | todo | feature/jv-mvp | |
| S3 Build by voice, MVP ship | todo | feature/jv-mvp | Needs hosting (gate 4) |
| S4 RAG | todo | feature/jv-s4 | Needs Supabase (gate 5) |
| S5 Evals and reliability | todo | feature/jv-s5 | |
| S6 MCP and real sandbox | todo | feature/jv-s6 | Needs Docker and Ollama switches (gates 6, 7) |
| S7 Hardening and launch | todo | feature/jv-s7 | |

## Log

- 2026-11-27: Repos cloned into `jarvisv2.0`, `devlop01` created, agent team and `/start` set up, plan v4 written.
- 2026-11-27: Voice design added to PLAN.md §4 and open decisions #17–21; orchestrator decision log started in `docs/orchestrator/`; guard hook tightened; S0 marked blocked on decisions 1–6.
- 2026-11-27: 16 open decisions listed in [open-decisions.md](open-decisions.md), waiting for the owner.
