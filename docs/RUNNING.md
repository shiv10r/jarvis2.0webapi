# Running Jarvis (local) and deploying it (when you say so)

## What exists
Type or speak a request in the web app; the API runs an agent loop (a model or the offline brain), runs safe read-only tools by itself, and asks you with an approval card before anything that writes. Everything streams live to the screen and is spoken back by the browser.

## Run it on your computer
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

## Checks (all green at the time of writing)
- API: `dotnet build Jarvis.sln`, then `dotnet run --project tests/<project> --no-build` for Jarvis.Api.Tests (44), Jarvis.AgentLoop.Tests (39), Jarvis.Providers.Tests (27), Jarvis.Providers.Live.Tests (14), Jarvis.MockServer.Tests (7).
- Web: `npm test` (66 vitest + 164 node tests), `npm run build`, `node scripts/check-limits.mjs`; with the API running, `node scripts/e2e-real.mjs`.

## Deploying (nothing deploys by itself; you say "deploy")
- API on Render: `render.yaml` and `Dockerfile` are ready (free plan, `main` only, no auto deploy). Secret values go in the Render dashboard. Not run here: Docker is off on this machine, so the image build is untested.
- Web on Vercel: `vercel.json` is ready (builds only `main`, `devlop01` and pull requests). Set `VITE_API_URL` to the API address.

## Limits you should know
- The runner (shell, tests, git) exists but is **not a sandbox** and is not wired in. Anything that runs agent-written code stays off until real isolation (Docker) is allowed.
- Login is a single owner token. No accounts, no database, runs are kept in memory and are lost on restart.
