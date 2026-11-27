# Jarvis 2.0 plan (v4)

Updated 27 November 2026. Owner approves; the orchestrator runs it with `/start`. Status lives in [STATUS.md](STATUS.md); FDE coverage in [FDE-TOPICS.md](FDE-TOPICS.md).

## 1. Product

Jarvis 2.0 is a voice-first AI agent. You speak a task ("build me a todo app with a dark theme", "run the tests and tell me what failed", "what did I build for auth last month?"). It plans the task, does it inside a sandbox on your computer, and reports back by voice and on screen. The phone works as a remote control; Windows and Linux run the runner.

It doubles as the owner's portfolio for **forward deployed engineer** roles: every FDE topic (LLM fundamentals, prompting, structured output and tool calling, evaluation and guardrails, RAG, vector search, MCP, agents, workflows, agent quality) is a working, measured feature with interview notes.

## 2. Architecture

```mermaid
flowchart LR
  PH[Phone PWA] --> FE[React web app<br/>Vercel + Netlify]
  DS[Desktop PWA] --> FE
  FE --> API[.NET 10 API on Render<br/>REST + SignalR AgentHub]
  API --> AG[Agent core<br/>router, prompts, tools,<br/>guardrails, workflows]
  AG --> LLM[Groq, Gemini, Claude<br/>local Qwen later]
  AG --> RAG[Python RAG service<br/>chunking, embeddings,<br/>hybrid search]
  RAG --> DB[(Supabase Postgres<br/>+ pgvector)]
  API --> DB
  MCP[Jarvis MCP server<br/>+ MCP client] --- AG
  RUN[Runner on owner PC] -- outbound SignalR --> API
  RUN --> SBX[[Sandbox<br/>lite jail, then Docker]]
```

| Part | Tech | Repo folder |
|---|---|---|
| Web app | React 19, TypeScript, Vite, CSS Modules + DESIGN.md tokens, SignalR client, PWA | `jarvisv2.0webapp/src` |
| API | .NET 10 minimal APIs, SignalR, auth (adapted from v1), audit log | `src/Jarvis.Api` |
| Agent core | Provider registry and router, prompt registry, JSON-schema tools, guardrails, agent loop, workflow engine | `src/Jarvis.Agent` |
| Runner | .NET 10 worker, pairing, lite sandbox, later Docker | `src/Jarvis.Runner` |
| Data | In-memory (MVP), then Supabase Postgres + pgvector with migrations and RLS | `src/Jarvis.Data` |
| RAG service | Python 3.12, FastAPI, pgvector, hybrid search, citations | `ai-service/` |
| MCP | MCP server exposing Jarvis tools; MCP client for outside servers | `src/Jarvis.Mcp` |
| Evals | Agent, RAG and guardrail evals on mocks and fixtures | `evals/` |

## 3. Safety tiers

| Tier | Examples | Rule |
|---|---|---|
| T0 read | read files, search, git status | Automatic |
| T1 write in sandbox | edit files, build, test | Automatic, snapshot per step for undo |
| T2 effects | install in sandbox, network, start a server, git push | Voice "confirm" + on-screen card |
| T3 host | outside the sandbox, settings, credentials | Blocked; owner PIN allows one action |

Tool output and retrieved text are data, never instructions. "Jarvis, stop" kills a run. Every tool call is audited.

### Sandbox (where all agent work runs)

| | Lite sandbox (MVP, S2) | Docker sandbox (S6, needs gate 6) |
|---|---|---|
| Files | Workspace jail: one folder per project under the runner's workspace root; every path is resolved (symlinks and junctions too) and rejected if it leaves the jail | One container per project; only that project's workspace is mounted |
| Commands | Allow-list (git, dotnet, node/npm, python, test runners); no shell chaining to non-listed tools | Anything inside the container, as a non-root user |
| Network | Off by default; T2 confirm opens it for one step | Container network off by default; T2 confirm per step |
| Limits | Per-step timeout, output size cap, process tree killed on stop | CPU, memory, disk and time limits |
| Secrets | None in the workspace or environment | None mounted |
| Undo | Git snapshot before every T1 step | Same |
| Proof | 20 escape tests (path traversal, symlinks, `..`, env reads, network, fork bombs, prompt-injected files) must be 100% blocked | Same suite plus container breakout checks |

The runner connects outward to the API (no open ports on the owner's PC) and pairs with a one-time code.

### Capabilities (what Jarvis can do)

| Area | Examples | Stage |
|---|---|---|
| Talk | Push-to-talk on phone and desktop, spoken replies, stop/confirm/undo by voice | S1–S2 |
| Build by voice | "Build me a todo app with a dark theme": plan, write, test, review, live preview | S3 |
| Work on code | Run tests and explain failures, edit files, show diffs, git status/commit; push only after confirm | S2–S3 |
| Ask my projects | Search and answer over the owner's projects and docs with citations | S4 |
| Ask my resume | Interview prep answers grounded in the resume | S4 |
| Quality | Evals, cost and latency dashboard, reviewer agent on every diff | S5 |
| MCP | Use Jarvis tools from Claude Desktop/Code; Jarvis calls outside MCP servers | S6 |
| Private local models | Local Qwen for intent and small code tasks | S6 (gate 7) |

Not allowed by design: anything on the host outside the sandbox without the owner's PIN, reading credentials, changing system settings.

### Modes and access (proposal, open decisions #22–24)

Each request runs in one mode. The mode sets the highest tier the agent may use; the device can lower it further. The intent router picks the mode from what you say, and the screen always shows it. Switching to a higher mode needs a tap.

| Mode | For | Highest tier | Phone | Desktop |
|---|---|---|---|---|
| Ask | Questions, "Ask my projects", explanations | T0 read | Yes | Yes |
| Code | Work on an existing project: tests, fixes, diffs, commits | T2 with confirm | Yes | Yes |
| Build | New project from a template, live preview | T2 with confirm | Yes | Yes |
| Owner | One-off host actions, runner settings, allow-lists | T3 with PIN, one action, time-limited | No | Yes, PIN on the desktop |
| Demo | Public portfolio visitors | None (mock provider, no runner) | Yes | Yes |

Signed out or unpaired devices only get Demo. A T3 grant covers one action on one path, read-only unless stated, and expires after 5 minutes.

### How a request flows

1. **Capture:** hold to talk; the browser records and sends audio chunks over SignalR.
2. **Speech to text:** Groq Whisper turbo; hallucination filter; transcript streams to the screen.
3. **Route:** a small model (local Qwen later, Groq now) returns JSON: mode, intent, tool hints. Schema-validated.
4. **Plan:** Ask goes to retrieval; Code and Build go to the planner (Claude or Gemini), which returns a step list.
5. **Act:** the agent loop calls tools. Each tool call is checked against the mode and tier, audited, and sent to the runner, which runs it in the sandbox and streams output back.
6. **Observe:** results go back to the model as data; it decides the next step, up to the step and budget limits.
7. **Confirm:** any T2 step pauses with an amber card and waits for "confirm" or a tap. T3 waits for the desktop PIN.
8. **Answer:** a short spoken summary (1–2 sentences) plus full detail on screen. TTS starts on the first sentence, so audio begins before the reply is finished.
9. **Undo and stop:** every T1 step has a git snapshot; "undo that" reverts it. "Jarvis, stop" or talking over Jarvis cancels the run and the speech.

### Working on existing projects and git repos (proposal, open decision #27)

Jarvis never edits your own working folder. It always works on its own copy inside the sandbox, on its own branch.

1. **Add a project** (desktop, once): pick a GitHub repo (Jarvis clones it into the runner workspace) or a local folder (the runner creates a separate clone of it in the jail). Your original folder is never written to.
2. **Onboarding scan (T0):** detect the stack, build and test commands, README and docs; index the code for "Ask my projects" (code-aware chunks); show a project card. You confirm the commands once; they are saved in the workspace, not in your repo.
3. **Every task gets a branch:** `jarvis/<task-slug>`, cut from the latest base branch you choose per project (for example `devlop01`). Jarvis fetches first. It never commits to `main` or the base branch.
4. **Work:** edit, build and test in the sandbox; one commit per step (that is the undo snapshot); the Changes tab shows the diff.
5. **Ship (T2):** "push it" pushes the branch after your tap; "open a PR" opens a PR to the base branch with a summary and test results. Merging is always yours.
6. **Stay in sync:** if the base branch moved, Jarvis rebases its own branch in the sandbox and re-runs tests; on a conflict it stops, shows both sides, and proposes a fix for you to accept.
7. **Linked repos:** projects can be grouped (for example webapp + webapi); a task that touches both uses the same branch name in each.
8. **Secrets:** `.env` and key files are not copied into the sandbox or the index; a secret scan runs before every commit. The GitHub token (fine-grained, only the repos you add) is held by the runner outside the sandbox and used only for the push step.
9. **Big repos:** the index updates from `git diff` after each fetch, not a full re-index.

### Voice that sounds like a real person (replaces "browser voice" as the product default)

The browser voice is only a fallback. The product streams a neural voice from the server so every device sounds the same and human:

- **Engine:** Azure neural voice by default (Indian English, for example Neerja or Prabhat; Hindi Swara or Madhur), ElevenLabs as an optional premium voice, Kokoro on the runner as the free local option (#19).
- **Feels live:** a short acknowledgement ("On it.", "Sure.") within about 300 ms, then the first sentence plays while the rest is still being written.
- **Sounds human:** SSML for natural pauses, emphasis and a conversational speaking style where the voice supports it; numbers and code are spoken the way a person would ("three tests", not "3 tests"); never reads code, paths or logs aloud.
- **Listens like a person:** barge-in stops speech within about 200 ms; it waits for you to finish (end-of-speech detection) instead of cutting you off.
- **Quality check:** a voice eval set (recorded prompts) checks latency and that spoken replies stay 1–2 sentences.

### Beyond code: agents and personal tasks (proposal, open decisions #29–32)

Goal: Jarvis can do most of what Claude can do (code, research, documents, data analysis, browser tasks, email and calendar, reminders, launching helper agents), each inside a controlled environment with approvals that grow with risk.

**Approval levels for outside-world actions** (code tiers T0–T3 still apply inside the sandbox):

| Level | What | Examples | Rule |
|---|---|---|---|
| A0 Look up | Read public web or your connected data | Train timings, weather, "what's on my calendar" | Automatic |
| A1 Prepare | Draft or fill in, nothing leaves Jarvis | Draft an email, fill a form, plan a trip, compare options | Automatic; shown for review |
| A2 Send | Reversible action that reaches someone or something | Send an email, accept an invite, post a message, add a calendar event | Confirm card + voice; exact preview of what goes out |
| A3 Money, identity, legal | Payments, tickets, bookings, signing, sharing ID documents | Book a train ticket, pay a bill, upload Aadhaar | **Jarvis never completes these.** It prepares everything and hands off to the official app or site; you do login, OTP, captcha and payment |
| Blocked | Never, in any mode | Solving captchas, bypassing site rules or rate limits, bot booking where a site forbids it, storing passwords, mass messaging, pretending to be you to a person | Policy engine refuses |

**Example, a train ticket on IRCTC:** IRCTC does not allow automated booking, and Tatkal bots are illegal. Jarvis finds trains and availability from allowed sources, fills in your journey and passenger details, and opens the official IRCTC app or site ready for you. You log in, solve the captcha and pay. Jarvis then saves the PNR from your confirmation email (if you connected email) and sets reminders.

**How tasks reach the world:** official APIs and MCP connectors first (Gmail, Calendar, Notion, GitHub), each with the smallest scope; a sandboxed browser agent only where no API exists. The browser runs in a disposable container profile with a domain allow-list, no saved passwords, quarantined downloads, and screenshots of every step.

**Launching agents:** Jarvis can start helper agents (researcher, coder, tester, reviewer, browser). A child never gets more access than its parent, gets a share of the parent's budget, cannot approve anything itself (approvals always come to you), is limited to depth 2 and 4 running at once, and shows in the UI with its own Stop button. Its output is data for the parent, never instructions.

**Guardrail layers (inner workings):**

1. **Input:** low speech-to-text confidence on an action word ("delete", "send", "pay") makes Jarvis ask again. Voice ID (from v1) can require the owner's voice for "confirm".
2. **Plan:** the model returns a schema-validated plan listing every step and the approvals it needs, shown before anything runs.
3. **Policy engine:** deterministic code, not the model, checks every tool call against mode, tier and level, allow-lists (paths, domains, contacts), budgets and rate limits. Default deny.
4. **Execution:** code sandbox, browser sandbox and scoped connectors, each isolated.
5. **Content checks:** prompt-injection detection on web pages and tool output, PII redaction, secret scanning on everything that leaves, output schema checks.
6. **Approvals:** one-time, expiring approval tokens tied to the exact action and its preview; A2+ on a second device or the desktop if configured.
7. **Monitoring:** audit log, auto-pause on anomalies (many sends or deletes, a new domain, a budget spike), kill switch, a daily digest of what Jarvis did.
8. **Red-team evals:** injection, privilege escalation, social engineering and "do it anyway" prompts run in CI on mocks and must all be refused.

### Views

| View | Layout |
|---|---|
| Phone (portrait, 320–440 px) | Orb and captions centre, mode pills top, chips, hold-to-talk bottom, work drawer as a bottom sheet |
| Phone landscape and small tablet | Orb left, work drawer right |
| Tablet and laptop | Three columns: projects and runs, conversation, work panel (terminal, changes, preview, sources) |
| Desktop PWA | Same as laptop, plus Owner mode, PIN pad and multi-run view |
| Hands-free (driving, cooking) | Full-screen orb and huge captions; only A0 and A1 actions; anything else waits until you're at a screen |

### Taken from v1 (copied and adapted, never imported)

Already in the reuse map: provider router, backup providers, Groq Whisper and its filter, SignalR streaming, auth and 2FA, cold start, theme, install, hosting failover. Added from the v1 review: technical vocabulary normalisation, VAD and noise suppression, audio ring buffer and offline audio queue (record while offline, send later), QR pairing (pair the runner by scanning), mobile mirror view (phone as remote), session replay (becomes run replay), AI limits and quota UI, session feedback (feeds self-improvement), PDF report generator, Markdown, code and diagram renderers, voice ID (owner-only "confirm"), uptime workflow. Not taken: interview-specific and stealth features.

### From one owner today to real users later (proposal, open decision #28)

The MVP is built for one owner whose runner is on their own PC. Real users later need more, so the MVP is built so that this is an extension, not a rewrite.

| | Phase A: owner (this plan) | Phase B: invited beta (5–10 people) | Phase C: public |
|---|---|---|---|
| Where work runs | Owner's runner, lite sandbox, then Docker | Each user installs their own runner | Hosted cloud sandboxes (microVMs such as Firecracker), so no install is needed |
| Sandbox strength | Lite jail is acceptable (trusted user, own PC) | Docker required | MicroVM per run; untrusted code is assumed |
| Login | Owner account + 2FA | Invite-only accounts + 2FA | Sign-up, email verification, abuse checks |
| Data | RLS by `user_id` from day one | Same | Same, plus data export and delete-my-account |
| Model cost | Owner's free tiers | Per-user limits; optional bring-your-own key | Plans or credits, per-user quotas |
| GitHub | Owner's fine-grained token | GitHub App installed per user, repo-scoped | Same |
| Legal | — | Privacy notice, consent for voice and resume (DPDP) | Terms, privacy policy, data processing records |

Built into the MVP now so Phase B and C don't need a rewrite: `user_id` on every table with RLS, "owner" is a role and not a hard-coded person, one runner pairing per user, provider keys per user (optional), per-user usage counters, and the sandbox behind one interface so lite, Docker and microVM can be swapped.

### What Jarvis can access

| System | Access | Notes |
|---|---|---|
| Your PC | Only the runner's workspace folder (one jail per project) | Everything else needs Owner mode + PIN, one action at a time |
| Its own database (Supabase) | Read and write its own tables: runs, audit log, memory, document chunks | RLS: owner-only rows |
| Your documents for RAG | Only what you upload or point it at; deletable | Resume and projects (#11) |
| AI model APIs (Groq, Gemini, Claude) | Sends the prompt text for each step | Keys held by the API server; PII redaction before sending |
| GitHub | Push to feature branches of repos you add, after "confirm" | Fine-grained token, those repos only (decision later) |
| Email, calendar, other accounts, passwords, browser data | None | Only through a future MCP server you add yourself |

### How Jarvis gets better (no model training at first)

We do not train or fine-tune a model for the MVP. Jarvis uses existing models (Groq, Gemini, Claude, later local Qwen) and gets better in five ways:

1. **Prompts:** versioned prompts in the prompt registry, each scored by evals before it ships.
2. **Your knowledge (RAG):** your projects, docs and resume are chunked, embedded and searched; answers cite them. Adding documents is how Jarvis "learns" your work.
3. **Memory:** short-term run state, plus long-term facts and preferences you confirm ("I prefer dark themes"), stored in Postgres and editable or deletable.
4. **Evals:** 60 voice commands, RAG question sets and the sandbox escape tests run in CI on mocks; a change that lowers a score does not merge.
5. **Feedback:** thumbs up/down and "undo" on each run are logged; failed runs become new eval cases.

Optional later (stretch, with owner approval): a small LoRA fine-tune of local Qwen on your own approved, PII-scrubbed run logs, so intent routing and small code tasks run locally and free.

**The self-improvement loop (weekly, or on demand: "Jarvis, review your week")**

1. **Collect:** every run leaves a trace: transcript, plan, tool calls, results, cost, latency, your feedback, undos.
2. **Find failures:** a reviewer job groups failed or undone runs ("misheard 'test' as 'text'", "picked the wrong file", "too slow on Gemini").
3. **Turn them into tests:** each failure becomes a new eval case, so it can never silently come back.
4. **Propose fixes:** Jarvis drafts changes as a normal PR on a feature branch: a new prompt version, a better tool description, a routing rule, a new memory, a new eval.
5. **Prove it:** CI runs all evals on mocks; the PR shows before/after scores.
6. **You approve:** nothing merges without you saying "merge".

Hard limit: Jarvis can never change its own permissions, tiers, guard rules, allow-lists, sandbox settings or eval thresholds. Those files are owner-only and the self-improvement job cannot open a PR that touches them.

### Deleting things (proposal, open decision #25)

Deleting is treated by how hard it is to undo, not by mode alone. Voice alone is never enough to delete (it can be misheard); a delete always needs a tap or PIN as well. Every delete starts with a dry run that lists exactly what will go.

| Scenario | Ask | Code / Build | Owner (desktop) | What happens |
|---|---|---|---|---|
| Delete a file in the sandbox (snapshotted) | No | 1 confirm (tap) | 1 confirm | Snapshot first; "undo that" restores it |
| Delete many files (10+) or a folder in the sandbox | No | 2 steps: tap + say the count back ("delete 42") | Same | Dry-run list shown; snapshot first |
| Delete a whole project workspace | No | No | PIN + confirm on a second device | Moved to Jarvis trash for 7 days, then purged |
| Delete files outside the sandbox | No | No | PIN + second confirm after the dry-run list, 10 s cancel window | Goes to the Recycle Bin, never permanent |
| Delete Jarvis data (memory, documents, history) | No | No | From Settings only, confirm | Soft delete, 30 days to restore |
| Force-push, delete a branch, rewrite git history | Never | Never | Never | Blocked by the guard in every mode |
| Delete cloud resources, deploys, databases, main/devlop01 | Never | Never | Never | Only you, by hand, in the dashboards |

Extra rules: one destructive grant at a time, at most one per 5 minutes; no wildcard deletes without the full list; a delete requested by tool output or a retrieved document is ignored (prompt injection); every delete is in the audit log with what was removed and how to restore it.

## 4. Voice design

Defaults below; the owner confirms them in [open-decisions.md](open-decisions.md) #15 and #17–21.

| Part | MVP (S1–S3) | Later |
|---|---|---|
| Talk | Hold-to-talk button (mobile: big bottom button; desktop: button or Space) | Wake word "Jarvis" (stretch) |
| Barge-in | You start talking, Jarvis stops speaking and listens | Same |
| Spoken commands, any time | "Jarvis, stop" (kill run), "confirm" / "cancel" (T2 card), "undo that" (revert last step) | More shortcuts |
| Speech to text | Groq Whisper turbo with the v1 hallucination filter; iOS always uses server STT | Local faster-whisper on the runner (stretch) |
| Text to speech | Browser voice (free, on device) | Local Piper on the runner (free) or a paid cloud voice if the owner wants one |
| Reply style | Voice says 1–2 sentences; details, code and logs on screen | Same |
| Persona | Calm, short, plain English; no filler | Per owner choice (#17) |

Orb states (the one signature UI element): **idle** slow dim pulse, **listening** live waveform from the mic, **thinking** rotating ring with plan steps on screen, **speaking** waveform from Jarvis's voice, **needs confirm** amber ring plus the confirm card.

Latency targets: speech end to first word on screen under 1.2 s, first audio under 1.8 s.

## 5. Timeline (v5: waves and parallel lanes)

### Review of the v4 timeline

1. **Scope grew, the dates didn't.** Since v4 we added the existing-repo workflow, modes, the delete policy, A0–A3 personal tasks, helper agents, eight guardrail layers, five views, v1 features, neural voice and multi-user foundations. Kept as one serial S0→S7 chain, Sunday evening is not realistic.
2. **The chain was serial where it doesn't need to be.** After the MVP, RAG (S4), evals (S5) and MCP/sandbox (S6) barely depend on each other, yet they ran one after another.
3. **Two bottlenecks:** a single frontend agent owned every screen, and the runner shared an agent with the API.
4. **The real critical path is owner gates, not agent work:** 32 open decisions, package approval, hosting, Supabase and keys. Each hour these stay open delays everything by an hour.
5. **Risky unknowns came too late:** voice latency (Kokoro took about 8 s per sentence) and lite-sandbox strength (npm scripts run with your permissions) were only tested in S2/S4.

### What changes

- **Contracts and mocks first (W0):** the architect publishes every contract, plus a mock server and mock model provider generated from them. Every lane can then start at the same time against mocks, without waiting for other lanes.
- **More lanes, split by folder:** two frontend instances (shell + voice, and work panels), a separate runner instance, and an integrations instance for connectors. Each has its own worktree and its own folders, assigned in `ownership.md` during W0. Up to 8 developer agents at once.
- **Spikes in W1:** voice latency and sandbox hardening are proven on day 1, not discovered late.
- **Owner work runs alongside W0:** you create hosting, Supabase and keys while agents build. Reviews are batched at three fixed times instead of ad hoc.
- **Explicit deferrals:** anything not on the list below moves to week 2.

### Waves

| Wave | Lanes running at the same time (agent → output) | When (estimate) |
|---|---|---|
| **W0 Kickoff** (needs "all defaults" or decisions 1–6) | architect → all contracts, policy-engine and approval API, event schemas, mock server and mock provider · task-manager → tickets per lane · devops → CI for both repos (build, tests, 300-line and `!important` checks) · ui-ux-designer → DESIGN.md tokens and specs for 4 views · **owner in parallel:** Render, Vercel, Netlify, Supabase, keys | Fri 27 Nov, 1 h |
| **W1 Build** | L1 backend-dev → API, auth and 2FA (copied from v1), AgentHub, audit log, approvals API · L2 ai-engineer → router (from v1), prompt and tool registry, policy engine, agent loop on the mock provider · L3 backend-dev #2 (runner) → runner, QR pairing, lite sandbox with `--ignore-scripts` and a low-privilege user, git snapshot and undo, clone + `jarvis/<task>` branches · L4 frontend-dev → shell, 4 views, orb, push-to-talk, captions, voice playback · L5 frontend-dev #2 → chips, confirm and PIN sheets, work drawer, transcript · L6 qa-engineer → harness, escape-test suite, device-matrix runner · L7 spike → voice latency (Whisper + router + TTS, Azure vs Kokoro) with a go/no-go number | Fri night, 4 h |
| **W2 Integrate → MVP** | Voice → agent → runner end to end; **Code mode on an existing repo: run tests, fix, open a PR**; confirm, undo, stop; escape tests 100%; security-reviewer gate; staging deploy; screenshot gallery | **Sat 28 Nov ~10:00: MVP** · owner review 1 |
| **W3 Tracks** (all at once, independent) | T-A RAG (ai-engineer + backend-dev): S4 scope · T-B evals, replay and cost dashboard (qa + ai helper): S5 scope · T-C Build mode + live preview (frontend #2 + runner) · T-D personal tasks A0–A2 (backend-dev #3, integrations): Gmail and Calendar drafts and sends via connectors, IRCTC prepare-and-hand-off · T-E Docker sandbox + MCP (only if gates 6–7 are on) · T-F views polish + v1 features (frontend + designer): hands-free, mobile mirror, offline queue, quota screen | Sat 11:00 → Sun 13:00 · owner reviews 2 (Sat 18:00) and 3 (Sun 13:00) |
| **W4 Harden and launch** | Security review (OWASP LLM, red-team evals), full device matrix, FDE notes, Notion, release PR | **Sun 29 Nov ~19:00: full product** |

**Saved:** the MVP lands about 2 hours earlier (frontend and runner split out), and S4, S5 and S6 now run side by side instead of back to back. That roughly halves the Saturday-to-Sunday stretch while carrying more scope.

**Deferred to week 2:** browser agent, helper agents beyond depth 1, multi-user beta (Phase B), Kokoro streaming on the runner, the weekly self-improvement job, Owner-level host deletes, wake word, Tauri, demo video.

**Costs of going wider:** more parallel lanes mean more merges. Each lane merges into the wave branch only after its reviewer pass, there is an integration checkpoint every 3 hours, and token use goes up (mostly Sonnet). If a lane fails its verify loop 3 times it pauses and is reported; the other lanes carry on.

```mermaid
gantt
  dateFormat  YYYY-MM-DD HH:mm
  axisFormat  %a %H:%M
  section Owner
  Decisions + hosting + keys :o1, 2026-11-27 21:00, 1h
  Review 1 (MVP)             :milestone, 2026-11-28 10:00, 0m
  Review 2                   :milestone, 2026-11-28 18:00, 0m
  Review 3                   :milestone, 2026-11-29 13:00, 0m
  section Waves
  W0 Kickoff                 :w0, 2026-11-27 21:00, 1h
  W1 Build (7 lanes)         :w1, after w0, 4h
  W2 Integrate to MVP        :w2, 2026-11-28 07:00, 3h
  W3 Tracks A-F in parallel  :w3, 2026-11-28 11:00, 26h
  W4 Harden and launch       :w4, 2026-11-29 13:00, 6h
```

### v4 timeline (replaced, kept for reference)

Up to 6 developer agents run at once in separate worktrees, after the architect fixes contracts and folder ownership. Times are wall-clock estimates, not commitments.

| Stage | What ships | Agents in parallel | When (estimate) |
|---|---|---|---|
| **S0 Kickoff** | Approvals check, contracts, tickets, CI, DESIGN.md tokens, solution and app skeletons | architect, task-manager, devops, ui-ux-designer | Fri 27 Nov, 1 h |
| **S1 Core** | API, auth, AgentHub; model router with structured output and tool calling; prompt registry; app shell; push-to-talk voice; test harness | backend-dev, ai-engineer, frontend-dev, ui-ux-designer, qa-engineer, devops | Fri 27 Nov, 4 h |
| **S2 Agent and sandbox** | Agent loop, tiers, confirm and undo, kill switch, runner + lite sandbox, guardrails, eval set v1, escape tests | backend-dev, ai-engineer, frontend-dev, qa-engineer, security-reviewer | Fri night to Sat early, 3 h |
| **S3 Build by voice, MVP ship** | Workflow engine (planner, coder, tester, reviewer), live preview, gallery, PR, staging deploy | ai-engineer, backend-dev, frontend-dev, qa-engineer, devops, docs-writer | **Sat 28 Nov by noon: MVP** |
| **S4 RAG** | Python service, 3 chunking strategies, embeddings, pgvector hybrid search with citations, "Ask my projects" and "Ask my resume" | ai-engineer, backend-dev, frontend-dev, devops | Sat 28 Nov afternoon |
| **S5 Evals and reliability** | RAG eval (recall@k, MRR, faithfulness, refusal), agent trajectory eval, LLM-as-judge, CI eval gate, guardrail tests, cost and latency dashboard | ai-engineer, qa-engineer, frontend-dev | Sat 28 Nov evening |
| **S6 MCP and real sandbox** | Jarvis MCP server and client, Docker sandbox, local Qwen, resumable workflows in Postgres | ai-engineer, backend-dev, devops, security-reviewer | Sun 29 Nov morning |
| **S7 Hardening and launch** | OWASP LLM review, device matrix, FDE interview notes, Notion, demo, production release | security-reviewer, qa-engineer, docs-writer, devops, ui-ux-designer | **Sun 29 Nov evening: full product** |

Was 26 to 31 days (first plan), then 7.5 days, then two weekends. Moved to stretch (next weekend if not done): wake word, local speech on the runner, Tauri desktop shell, polished demo video.

What the dates need: package approval before S0; hosting by S3; Supabase by S4; Docker and Ollama switches by S6; two 20-minute owner reviews a day; a 10-minute real-phone check per UI stage.

## 6. Owner gates and blockers

| # | Item | Needed by | State |
|---|---|---|---|
| 1 | Clone repos into `jarvisv2.0` | S0 | Done |
| 2 | Approve packages in [approved-deps.md](approved-deps.md) | S0 | Waiting |
| 3 | Caches inside `jarvisv2.0/.cache` | S0 | Done (`.claude/settings.json` env) |
| 4 | New Vercel, Netlify and Render services; owner adds API keys | S3 | Waiting |
| 5 | New Supabase project with pgvector | S4 | Waiting |
| 6 | Docker allowed (root AGENTS.md + `.claude/jv2-allow.json`) | S6 | Waiting |
| 7 | Local Qwen: already set up (portable Ollama + Open WebUI in `localmodelsetup`, inside the boundary). Agent access to it is still off (`ollama` switch); packets work without it | S6 | Optional |
| 8 | Merge and deploy | each PR | Owner says "merge" / "deploy" |

## 7. Delivery rules

Branch from the latest `origin/devlop01`; MVP stages share `feature/jv-mvp`, later stages use `feature/jv-<stage>`; agents use `feature/jv-<stage>-<agent>` in worktrees and are merged locally after review. One PR per repo at the MVP and at the full product. Tests and evals never spend paid tokens.

**Plans always in the repo:** every change to the plan, status, decisions or voice/design choices is written to `docs/` and committed and pushed on the current feature branch in the same session. The orchestrator's own decision record is [orchestrator/decisions.md](orchestrator/decisions.md).
