# What you need to add (owner checklist)

Everything below is something only you can do. Jarvis never reads or stores these values; you type them into the host's dashboard or your own shell. Written 2026-12-01.

## 1. To try it on your computer (about 10 minutes, free)
1. Pick an empty folder Jarvis may use as its workspace, for example `C:\jarvis-workspace`.
2. API: `Jarvis__WorkspaceRoot=C:\jarvis-workspace`, then `dotnet run --project src/Jarvis.Api --urls http://localhost:5080` (API repo).
3. Web: `npm ci`, then `npx vite` (web repo). Open http://localhost:5173.
4. Optional, for a real model and your voice: set `GROQ_API_KEY` (free tier) and optionally `GEMINI_API_KEY` as environment variables before step 2. Without them the offline brain answers list, read, search and write requests.
5. "Run the tests" (the `code.test` tool) is OFF by default. To try it on your own computer set `Jarvis__EnableCodeTools=true` and `Jarvis__OwnerPin`, and approve from a desktop with your PIN. It needs `dotnet`, `node` or `npm` installed. It is not a sandbox: the project's own scripts run as you.

## Free by default
- **Chat:** Groq and Gemini free tiers (rate limited, never billed unless you add a card or upgrade). Jarvis picks a current model from each provider's list, so retired names cannot break it; pin one with `Jarvis__GroqModel` or `Jarvis__GeminiModel`. If a model fails, the reason is in the API log (`run-local.log`), never silently hidden.
- **Hearing you:** the browser's own speech recognition (free); Groq Whisper is the free fallback (about 20 requests a minute, 2,000 a day, 2 hours of audio per hour; check your console).
- **Speaking:** the free browser voice, now choosing the most natural one it has. Open Jarvis in **Microsoft Edge** for the "Natural" voices, which sound human. Server voices are off unless you set `Jarvis__TtsProvider`: `elevenlabs` has a free plan (about 10,000 characters a month); `groq` is paid and needs the model terms accepted.

## 2. To put it on the internet (only when you say "deploy")
| What | Where you set it | Notes |
|---|---|---|
| Render account and the API service | Render dashboard, from `render.yaml` | free plan, `main` only, no auto deploy |
| `Jarvis__OwnerToken` | Render env | a long random string; this is your login |
| `Jarvis__TrustedDevices` | Render env | `laptop1:desktop:<secret>;phone1:phone:<secret>` |
| `Jarvis__AllowedOrigins` | Render env | the web app's address |
| `Jarvis__OwnerPin` | Render env | optional; needed for the highest-risk approvals |
| `GROQ_API_KEY`, `GEMINI_API_KEY` | Render env | optional `ELEVENLABS_API_KEY` for a nicer voice |
| `Jarvis__McpToken` | Render env | optional; turns on the read-only MCP door |
| Vercel account and the web project | Vercel dashboard, from `vercel.json` | set `VITE_API_URL` to the Render address |

Honest limits of the first deploy: the free Render disk is erased on every deploy, so run history lasts until the next one; leave `Jarvis__EnableCodeTools` unset there: running code on a hosted server stays off until a real sandbox exists.

## 3. Later waves (not needed for the MVP)
- A Postgres host (a free Supabase project works) before accounts and the database wave.
- The Docker switch in `.claude/jv2-allow.json` before the real sandbox wave.
- Which outside MCP servers Jarvis may use.
- Opening pull requests from Jarvis (a GitHub token) is not built; you decide if and how.

## 4. Checks only you can do
- One real iPhone and one real Android phone: open the web app, sign in, speak a task, approve and deny once, try a PIN approval if you set a PIN.
- Say "merge" (all merges are paused until you do, D-065) and then "deploy" when you want it live.
