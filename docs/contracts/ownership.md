# Folder ownership

One owner per folder per stage, so parallel agents never edit the same files. The architect may reassign a folder for a stage in the stage's ticket file.

## jarvis2.0webapi

| Folder | Owner |
|---|---|
| `Jarvis.sln`, `Directory.Build.props` | architect (created in S0), then backend-dev |
| `src/Jarvis.Api/`, `src/Jarvis.Runner/`, `src/Jarvis.Data/` | backend-dev |
| `src/Jarvis.Agent/`, `src/Jarvis.Mcp/`, `ai-service/`, `evals/` | ai-engineer |
| `tests/<Project>.Tests/` | the owner of `<Project>` |
| `tests/Jarvis.Security.Tests/` | qa-engineer |
| `.github/`, `Dockerfile`, `render.yaml`, `.env.example`, `docs/DEPLOY.md` | devops |
| `docs/contracts/`, `docs/decisions/` | architect |
| `docs/tickets/`, `docs/STATUS.md` | task-manager |
| other `docs/`, `README.md`, `CHANGELOG.md` | docs-writer |

## jarvisv2.0webapp

| Folder | Owner |
|---|---|
| `src/app/`, `src/features/`, `src/lib/` | frontend-dev |
| `DESIGN.md`, `src/design/`, `docs/screens/` | ui-ux-designer |
| `e2e/` | qa-engineer |
| `.github/`, `vercel.json`, `netlify.toml`, `public/sw.js`, `.env.example` | devops |
| `README.md` | docs-writer |
| `package.json`, lockfile | orchestrator only (installs approved packages) |
