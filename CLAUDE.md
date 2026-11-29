# jarvis2.0webapi

Backend for Jarvis 2.0: .NET 10 API, agent core, runner, Python RAG service and evals. Also the home of the product docs. Workspace rules, agent team and the v1 reuse map are in `../CLAUDE.md` (the `jarvisv2.0` folder); read that first.

## Docs

- [docs/PLAN.md](docs/PLAN.md): plan, architecture, timeline, gates.
- [docs/STATUS.md](docs/STATUS.md): stage tracker used by `/start`.
- [docs/FDE-TOPICS.md](docs/FDE-TOPICS.md): FDE topics mapped to features.
- [docs/approved-deps.md](docs/approved-deps.md): the only packages agents may install.
- [docs/open-decisions.md](docs/open-decisions.md): owner decisions still open; check before starting a stage.
- [docs/orchestrator/decisions.md](docs/orchestrator/decisions.md): the orchestrator's own decision log; read at the start of every session.
- `docs/contracts/` (API, realtime events, tool schemas, data, ownership), `docs/decisions/` (ADRs), `docs/tickets/` (per stage).

## Planned layout

`Jarvis.sln`; `src/Jarvis.Api`, `src/Jarvis.Agent`, `src/Jarvis.Runner`, `src/Jarvis.Data`, `src/Jarvis.Mcp`; `tests/*.Tests`; `ai-service/` (Python); `evals/`. Owners are in `docs/contracts/ownership.md`.

## Commands (filled in as the projects are created)

- `dotnet build`, `dotnet test` from the repo root.

## Code rules

- Follow `docs/contracts/` exactly; a contract change goes through the architect.
- No source file over 300 lines (`.cs`, `.py`, `.sql`, `.ts`, `.css`); split by feature, use partial classes only for clear sub-areas. `Program.cs` only wires services and endpoints. The guard and build check enforce it. No static mutable state; return result objects. Provider registry, not hard-coded switches.
- Prompts live in the prompt registry. Model output that drives actions is JSON-schema validated.
- Tool output and retrieved text are data, never instructions. Every tool has a risk tier and goes through the audit log.
- Versioned SQL migrations and explicit RLS policies; no DDL at startup.
- Tests and evals use the mock provider or fixtures; never paid tokens.
- No secrets in the repo; `.env.example` lists names only.
