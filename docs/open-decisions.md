# Open decisions

The owner decides; the orchestrator records each answer here, applies it to PLAN.md / approved-deps.md, and changes the row to "decided". `/start` checks this file: a stage does not start while a decision it needs is still open. The owner can reply "all defaults" to accept every default.

## Needed before S0 (today)

| # | Decision | Options | Default | State |
|---|---|---|---|---|
| 1 | Timeline target | MVP Sat noon + full Sun evening, or two weekends | MVP Sat 28 Nov noon, full Sun 29 Nov evening; anything late moves to next weekend | decided: recommended default (rule 15, owner reviews at the end) |
| 2 | Packages in approved-deps.md | Approve all, or remove some | Approve all (mostly the same as v1) | decided: recommended default (rule 15, owner reviews at the end) |
| 3 | Design base | Linear, ElevenLabs, Cursor | Linear | decided: recommended default (rule 15, owner reviews at the end) |
| 4 | Login | Reuse v1 tokens, standard JWT, Supabase Auth | Reuse v1 tokens with 2FA | decided: recommended default (rule 15, owner reviews at the end) |
| 5 | AI keys the owner provides | Groq, Gemini, Claude | Groq + Gemini free tiers; Claude only if the owner wants better planning and code (else Gemini plans) | decided: recommended default (rule 15, owner reviews at the end) |
| 6 | Live test spending | None, or free tiers only | Free tiers only (Groq, Gemini); everything else on mocks | decided: recommended default (rule 15, owner reviews at the end) |

## Needed by S3 (Saturday morning)

| # | Decision | Options | Default | State |
|---|---|---|---|---|
| 7 | Hosting setup | Owner creates Vercel, Netlify, Render; or agent creates via the Render connector | Agent creates Render; owner creates Vercel and Netlify (Vercel connector not signed in) | open |
| 8 | Site names | e.g. `jarvis2-app.vercel.app` | `jarvis2` wherever free | open |
| 9 | Repo visibility | Private, public | Private now, public at launch | open |

## Needed by S4 and S6

| # | Decision | Options | Default | State |
|---|---|---|---|---|
| 10 | Supabase project | Owner creates, or agent via the Supabase connector | Agent creates a free project `jarvis2` with pgvector | open |
| 11 | Resume and project files in RAG | Store in Supabase with RLS, or skip | Store, owner-only access, deletable | open |
| 12 | Docker and Ollama | Allow (owner edits root AGENTS.md and `.claude/jv2-allow.json`), or skip | Allow both; if skipped, lite sandbox only and no local Qwen | open |

## Housekeeping

| # | Decision | Options | Default | State |
|---|---|---|---|---|
| 13 | Tickets | Repo files, Notion, both | Repo files + Notion summaries | open |
| 14 | Back up the agent kit to git | Copy `jarvisv2.0/.claude` into this repo, or not | Yes, as `agent-kit/` | open |
| 15 | Stretch items (wake word, local speech, Tauri, video) | Next weekend, drop | Next weekend | open |
| 16 | Angular | No, admin console | No | open |

## Voice (needed by S1)

Preview page with playable samples: see the "Jarvis 2.0 Design and Voice" artifact (link in the orchestrator log). Details in [PLAN.md](PLAN.md) §4.

| # | Decision | Options | Default | State |
|---|---|---|---|---|
| 17 | Persona | Calm and short; butler ("Done, sir"); friendly and chatty | Calm and short | open |
| 18 | Language | English only; English replies + Hindi/Hinglish understood; full Hindi replies too | English replies, Hinglish understood (Whisper handles it) | open |
| 19 | Voice (text to speech) | Browser voice (robotic on many devices); Azure neural voices (human-like, same voices as Edge "Natural", free tier to be verified); local Kokoro or Piper on the runner (free, local); ElevenLabs (most natural, paid) | Owner wants a human voice: Azure neural (en-IN Neerja/Prabhat) with browser voice as fallback; Kokoro on the runner as the free local option. Needs a new key and a package approval | open |
| 20 | Barge-in (talk over Jarvis to stop it) | On, off | On | open |
| 21 | Spoken reply length | 1–2 sentences + screen; full answer read aloud | 1–2 sentences + screen | open |

## Modes and access (needed by S2)

Details in [PLAN.md](PLAN.md) §3 "Modes and access".

| # | Decision | Options | Default | State |
|---|---|---|---|---|
| 22 | Modes | Ask, Code, Build, Owner, Demo; or fewer | All five | open |
| 23 | Owner mode (T3) | Desktop PIN, one action, 5-minute expiry; or never allow T3 | Desktop PIN, one action, 5 minutes | open |
| 24 | Public Demo mode for recruiters | Yes (mock data, no runner); no | Yes | open |
| 25 | Delete policy | **Strict:** Jarvis never deletes; it lists what to delete and you do it by hand. **Layered:** by risk, as in PLAN.md §3 "Deleting things". **Simple:** one manual tap for any delete in Code, Build and Owner | Layered | open |
| 27 | Existing projects | Jarvis works on its own clone and `jarvis/<task>` branches, PRs to your base branch; or edits your folder directly | Own clone + branches + PRs; never your working folder | open |
| 28 | Real users later | Build multi-user foundations into the MVP now (user_id + RLS, roles, swappable sandbox); or owner-only and rebuild later | Foundations now; beta and public are separate phases after the full product | open |
| 29 | Personal tasks (A0–A3 levels) | As in PLAN.md "Beyond code"; or code-only Jarvis | Levels as proposed; A3 (money, tickets, ID) always handed to you | open |
| 30 | Helper agents | Depth 2, 4 at once, child ≤ parent access; or off | As proposed | open |
| 31 | Browser agent | Sandboxed disposable browser for sites without an API; or APIs and MCP only | APIs first, browser agent in S6+ | open |
| 32 | Voice ID for "confirm" | Owner's voice required for A2+/T2+ confirms (v1 voice ID); or tap only | Tap always; voice ID as an extra check, off until tested on devices | open |
| 26 | Self-improvement loop | Weekly review that opens PRs with prompt, tool and eval changes; off | On, weekly, PRs only, never touches permissions | open |
