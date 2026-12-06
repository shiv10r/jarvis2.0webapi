# Running Jarvis (local) and deploying it (when you say so)

## What exists
Type or speak a request in the web app; the API runs an agent loop (a model or the offline brain), runs safe read-only tools by itself, and asks you with an approval card before anything that writes. Everything streams live to the screen and is spoken back by the browser.

## Run it on your computer
**Easiest:** `powershell -ExecutionPolicy Bypass -File scripts
un-local.ps1` starts the API and the web app in two windows and opens the browser. Keys go in a `.env` file in this repo (git ignores it); the script loads it into the API window only and prints names, never values.

Or by hand:
1. **API** (from the API repo): set a folder Jarvis may use, then run.
   `Jarvis__WorkspaceRoot=<a folder>` then `dotnet run --project src/Jarvis.Api --urls http://localhost:5080`
2. **Web app** (from the web repo): `npm ci` once, then `npx vite`. Open http://localhost:5173.
3. Type `list the files`, `read README.md`, `search for TODO`, or `write notes.txt: hello` (the last one shows an approval card; nothing is written until you approve).

With no model key the **offline brain** answers those four kinds of request. That is on purpose: a fresh checkout works with no setup and no cost.

## Use a real model (you do this, Jarvis never reads the values)
Set these as environment variables where the API runs, then restart it: `GROQ_API_KEY`, `GEMINI_API_KEY`. Groq is tried first, then Gemini, then the offline brain. Free tiers only unless you decide otherwise.

## Sign in (needed outside the local demo mode)
Local mode (the default, `Jarvis__Environment` unset) accepts requests without a token so you can try it. For anything reachable from the internet set:
- `Jarvis__Environment=production`, `Jarvis__OwnerToken=<long random string>`, `Jarvis__TrustedDevices=laptop1:desktop:<device secret>;phone1:phone:<device secret>` (the device sends the secret in `X-Device-Secret`; without it the device is an untrusted phone), `Jarvis__AllowedOrigins=<your web app address>`. Optional: `Jarvis__DataDir=<folder>` keeps finished runs across restarts (on your own machine this is permanent; on Render free the disk resets on every deploy; a Postgres archive is the later fix).
- In the web app press **Sign in** and paste the same token. The browser sends it with a device id; trust comes only from the server's list.

## Checks (all green at the time of writing; CI now runs every .NET suite and the agent eval in the `dotnet-tests` job)
- Agent eval: `dotnet run --project evals/agent` (17 golden tasks; add `--prompt agent.system@2` to try another prompt version).
- Real browser (web repo, needs the API on :5080 and `npm run dev` on :5173): `node scripts/gallery.mjs` (36 screenshots), `node scripts/e2e-memory.mjs`, `node scripts/e2e-voice.mjs` (start the API with `Jarvis__Transcriber=stub`).
- API: `dotnet build Jarvis.sln`, then `dotnet run --project tests/<project> --no-build` for Jarvis.Api.Tests (44), Jarvis.AgentLoop.Tests (39), Jarvis.Providers.Tests (27), Jarvis.Providers.Live.Tests (14), Jarvis.MockServer.Tests (7).
- Web: `npm test` (66 vitest + 164 node tests), `npm run build`, `node scripts/check-limits.mjs`; with the API running, `node scripts/e2e-real.mjs`.

## Deploying (nothing deploys by itself; you say "deploy")
- API on Render: `render.yaml` and `Dockerfile` are ready (free plan, `main` only, no auto deploy). Secret values go in the Render dashboard. Not run here: Docker is off on this machine, so the image build is untested.
- Web on Vercel: `vercel.json` is ready (builds only `main`, `devlop01` and pull requests). Set `VITE_API_URL` to the API address.

## Limits you should know
- The runner (shell, tests, git) exists but is **not a sandbox** and is not wired in. Anything that runs agent-written code stays off until real isolation (Docker) is allowed.
- Login is a single owner token. No accounts and no database yet. Finished runs are saved to disk when `Jarvis__DataDir` is set (history survives a restart; on Render's free tier the disk is erased on every deploy). Conversation memory is in memory only.

## Settings reference (names only; values are yours)
| Setting | What it does | Default |
|---|---|---|
| `Jarvis__Environment` | `production` turns on real login | mock (open, local only) |
| `Jarvis__OwnerToken`, `Jarvis__DemoToken` | login tokens | none (nobody can log in) |
| `Jarvis__TrustedDevices` | `id:kind:secret;...` trusted devices | none |
| `Jarvis__EnableCodeTools` | `true` adds the `code.test` tool (run `dotnet test`, `npm test` or `node --test`). Tier T3: Owner mode, PIN, desktop only. Not a sandbox. Never set it on a hosted server | off |
| `Jarvis__EnableGitTools` | `true` adds local git: `git.status`, `git.diff`, `git.log`, and `git.commit` (always asks; commits only on a `jarvis/` branch). No push or fetch. Repositories with hooks paths, filters, submodules or other unusual settings are refused. Never for demo callers | off |
| `Jarvis__OwnerPin` | PIN for the highest-risk approvals | off |
| `Jarvis__AllowedOrigins` | the web app's address (CORS) | the local dev origin only |
| `Jarvis__WorkspaceRoot` | the folder Jarvis may read and write | `/data/workspace` in the image |
| `Jarvis__DataDir` | where finished runs are saved | memory only |
| `GROQ_API_KEY`, `GEMINI_API_KEY` | live models; `GROQ_API_KEY` also enables speech to text and the default server voice | offline brain |
| `ELEVENLABS_API_KEY` | optional premium voice for `POST /api/v1/voice/speak` | browser voice |
| `Jarvis:TtsProvider` | server voice: `groq` (paid per character, needs terms accepted in the Groq console), `elevenlabs` (free plan about 10,000 characters a month) or `auto`. **Off by default**: the free browser voice speaks | off |
| `Jarvis__Models__Agent`, `__Planner`, `__Coder`, `__Reviewer` | model per role, optionally `groq:<name>` or `gemini:<name>` | the provider's current model |
| `Jarvis__Prices__<model>__In`, `__Out` | price per million tokens, for the usage screen | 0 |
| `Jarvis__RagUrl`, `Jarvis__RagToken` | the local retrieval service (`ai-service/README.md`); only `http://127.0.0.1` or `localhost` | off (keyword search) |
| `Jarvis__AllowedHosts` | extra host names local mode answers to (for example this computer's address on your network) | only localhost |
| `Jarvis__Context__MaxTokens` | most a single model call sends (estimated); older turns, then older tool results, are dropped first | 24000 |
| `Jarvis__Temperature__Agent`, `__Planner`, `__Coder`, `__Reviewer` | temperature per role (0 to 2) | the provider's default |
| `Jarvis__Build__ConfirmPlan` | `true` asks for one tap before a build plan with several steps; the plan is always shown | off |
| `Jarvis__RunsPerMinute`, `Jarvis__DemoRunsPerMinute` | run-start rate limits | 30 and 5 |
| `Jarvis__VoiceCallsPerMinute`, `Jarvis__McpCallsPerMinute` | speech-to-text and MCP rate limits | 30 and 120 |
| `Jarvis__McpToken` | turns on `POST /mcp` (Jarvis's read-only tools for MCP clients) with its OWN token; the owner token is never accepted there, so a leaked MCP client config is read-only | off (403 `mcp_disabled`) |
| `Jarvis__McpServers__0__Name`, `__Url`, `__TokenVar` | outside MCP servers Jarvis may use (https only; every outside tool asks first). `TokenVar` is the NAME of a setting that must start with `MCP_` and holds that server's token | none (nothing trusted) |

Other endpoints to know: `POST /mcp` (Jarvis's read-only tools for MCP clients, owner token), `POST /api/v1/voice/transcribe` (speech to text, owner token, 2 MB cap).

## Build mode, undo, memory

- Pick **Build** above the talk bar: Jarvis plans, writes, checks and reviews step by step. A plan with several steps asks once before starting. **Continue build** picks up a failed or stopped build. Build mode needs a model key.
- **Undo last file change** restores the file Jarvis wrote, unless it was edited since. Undo points do not survive a restart.
- Ask Jarvis to remember something and approve the text. Settings shows what it remembers, and what the models cost in calls, tokens and time.
- A conversation that has read the web asks before every write until you start a new chat.


Turn "did not work" answers into draft eval cases: `node scripts/feedback-to-cases.mjs <Jarvis__DataDir>/feedback.jsonl`.

Local start (`scripts/run-local.ps1`) keeps data in `.local-data/` (override with `-DataDir`): history, remembered notes, saved builds, and the record of which files Jarvis wrote, so an untouched page is updated without asking after a restart.
