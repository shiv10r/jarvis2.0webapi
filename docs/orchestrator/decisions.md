# Orchestrator decisions

Newest first. Format and rules: [README.md](README.md).

## D-069 · 2026-12-02 · W1 UI takeover, stale-state correction and the prompt registry note
- **Decided by:** Claude (rule 14c takeover, rule 15 defaults; docs and feature branches only).
- **What:** the dispatcher produced nothing in three rounds for L5-7, L5-13 and L4-9, so Claude took them over. Tests first (`test: L5-7`, `test: L5-13`, `test: L4-9`), then the components: changes panel + `parseDiff` (7 tests), stop/undo controls (5), hands-free orb view (4). Pushed on `feature/jv-w1-oc-l5-7`, `feature/jv-w1-oc-l5-13`, `feature/jv-w1-oc-l4-9`; also pushed the earlier web branches and the API `h-*` branches. They are not merged: the shipped W2/W3 UI supersedes the W1 drawer components and the work drawer stays parked until the runner is wired.
- **State correction:** the main checkouts were 97 (web) and 119 (API) commits behind `origin/devlop01` and their pipeline-state described an old gate. Fetched, checked open PRs (none), fast-forwarded both `feature/jv-mvp` branches to `origin/devlop01`, and refreshed `pipeline-state.md`. The stale uncommitted docs edits from 11-30 were stashed, not lost.
- **Prompt registry:** added the topic 2 section to `FDE-TOPICS.md` from D-055 (paths, 5 tests, offline A/B limit) and removed the stale "no prompt registry yet" line.
- **Not merged:** the API `h-*` branches (files already in `devlop01`) and the `dm-*` demo branches (superseded).

## D-068 · 2026-12-01 · Owner lifts the merge hold: merge to devlop01 and main once CI is done
- **Decided by:** owner (messages: "u have the access git commit push merge fix deploy once cicd done as long as its recommended and safe" and "on the main also")
- **What:** D-065 (hold all merges) is lifted for the final W5 milestone. Under rule 4 Claude opens one PR per repo into `devlop01`, merges it when the code review is clean, the security review is clean and CI is green, then does the same from `devlop01` into `main`. **Deploy is still not delegated** by `CLAUDE.md` (rule 4 "Deploy is not covered", rule 15 "Never delegated"): the owner must edit those lines and create the hosting accounts and secrets themselves.
- **Security gate for `code.test` (D-067):** three reviewer passes. Pass 3 found no Critical or High; its three Medium findings were fixed in 901c82e and covered by tests (plan hash guard `plan_changed`, refuse to run without a Windows job object, whitespace-aligned output trim, `.npmrc` in the plan) but were not re-reviewed by a fourth pass. The tool is T3, owner mode, desktop, off by default.
- **Applied in:** PRs from `feature/jv-w5-release` (API) and `feature/jv-w5-needs-ok-banner` (web).

## D-067 · 2026-12-01 · code.test (run the project's tests) is T3, off by default
- **Decided by:** orchestrator (rule 15 default), after the security-reviewer gate found 1 High and 3 Medium on the first version (T2, always on).
- **What:** `code.test` runs only three fixed commands (`dotnet test`, `npm test`, `node --test`). It is tier T3 (Owner mode, PIN, desktop only, per `docs/contracts/approvals-policy.md`) and is registered only when `Jarvis:EnableCodeTools` is true (default false, so a hosted deploy never has it). Output is redacted before it reaches the run log or a model provider. A Windows Job Object kills every child on every path. The approval card shows the folder, the real command and the project's `pretest/test/posttest` scripts or test projects, plus a fixed "not a sandbox" warning.
- **Why:** a T2 tap on a phone must never be able to run a repository's own scripts with the API's rights (H1); the card must show what really runs (M1); test output can contain secrets (M2); detached children survived (M3).
- **Still open:** no re-check that `package.json` is unchanged between approval and run; on Linux a detached grandchild can survive a timeout; a second security-reviewer pass is required before any merge; real isolation needs the Docker switch.
- **Applied in:** jarvis2.0webapi branch `feature/jv-w5-code-test` (pushed, not merged, D-065).

## D-066 · 2026-12-01 · W5 polish on `feature/jv-w5-needs-ok-banner` (no PR, rule 15 defaults)
- **Decided by:** orchestrator (recommended defaults, rule 15)
- **What:** (1) A "Jarvis needs your OK" banner shows on History and Settings when an approval waits, so an approval is never hidden behind another page. (2) History and Settings switches became one styled `PageNav` (the screenshot gallery showed grey browser buttons). (3) Audit rows with decision `require_approval` (the policy outcome in `docs/contracts/approvals-policy.md`) read as "Asked about ..." and match the Asked filter; before they read "Recorded". (4) An approve must name the approval it was meant for (`forApprovalId` is required for approve). (5) The pairing code disappears when it expires. (6) Screenshot galleries: `scripts/gallery-w5.mjs` (History, Audit, Settings, Runners) and `scripts/gallery-approval.mjs` (tap, voice, count, PIN), mocked, no network.
- **Why:** Found by looking at real screenshots and by reading the contract; each has a test. Web: 132 vitest, 284 node, build and limits clean.
- **Applied in:** jarvisv2.0webapp branch `feature/jv-w5-needs-ok-banner` (pushed, not merged; merges wait for the owner, D-065).
- **Open:** nothing checked on a real iPhone or Android yet; the mode pills are cut off at 360 px (a scroll strip, as before).

## D-065 · 2026-11-30 · No merges until the end: code and test only
- **Decided by:** owner (message: pause every merge until the end; now only coding and testing)
- **What:** From now on no PR is opened or merged. Work stays on feature branches, pushed, with tests and reviews run as before. All merges (milestone PRs to `devlop01`, release to `main`) happen once at the end. This replaces the per-milestone merging of D-062 and D-064 for now.
- **Why:** The owner wants to review and merge together at the end. Web PRs #12 and #13 had already merged just before this message arrived.
- **Applied in:** Claude's working rule; lesson recorded in lessons.md.

## D-064 · 2026-11-30 · Merged under rule 4: W5 History and Settings (web #10, #11; API docs #10, #11)
- **Decided by:** Claude (standing approval, rule 4)
- **What:** Milestone PRs merged into `devlop01`, then release PRs into `main`, in both repos. Conditions: code-reviewer clean (second pass), CI green on each PR, milestone PR. API side is docs only. Not deployed.
- **Applied in:** web `main` and API `main`.

## D-063 · 2026-11-30 · History and Settings screens; OpenCode batch reviewed before merge
- **Decided by:** Claude (rule 15 defaults)
- **What:** The web app gets read-only History (runs by day, audit trail) and Settings (masked token, device id, cleaned origins) screens on branch `feature/jv-w5-oc-helpers`. They use ten small helpers written by OpenCode. Their code and 87 tests were run by Claude before use, because the dispatcher reports tokens 0 for every job and "done" alone proves nothing.
- **Why:** Rule 16 keeps OpenCode busy with small pure functions; rule 13 keeps review with Claude.
- **Applied in:** web `src/lib/api/read.ts`, `src/lib/ui/*`, `src/features/history`, `src/features/settings`. No package or secret changes; nothing deployed.

## D-062 · 2026-11-30 · Merged into devlop01 (rule 4): voice and the planned UI
- **Merged:** API PR #8 (`feature/jv-w5-tts`: server voice, daily budget, D-060, D-061) and web PR #8 (`feature/jv-w5-planned-ui`: planned UI, natural voice with browser fallback, spoken approval answers) into `devlop01`, as normal merges.
- **Conditions met:** web code-reviewer passes (two rounds, all findings fixed with tests; last re-check clean apart from one stale closure, fixed in `7772a6f`); API security-reviewer found no High or Critical and 2 Medium (fixed, tested); CI green on both (web `ci`, API `ci` and `dotnet-tests`); both are milestone PRs under rule 12.
- **Release:** both release PRs (#9 in each repo) merged `devlop01` into `main` after CI went green (API `ci` and `dotnet-tests`, web `ci`). No deploy: that needs the owner.

## D-061 · 2026-11-30 · Spoken answers to the approval card
- **Decided by:** Claude under rule 15 (contract `approvals-policy.md` already defines the kinds).
- **What:** "confirm" approves only an approval of kind `tap_voice` (T2); `tap`, `tap_count`, `pin` and `pin_second_device` need a tap. "cancel" denies any approval, "stop" stops the run. Only the exact phrases in `commands.ts` count, and a new spoken request while a run is going is refused with a message.
- **Known gap:** the contract asks for speech confidence of at least 0.85; the browser recognition used here gives text only, so exact phrase match stands in until the server transcriber returns a confidence.
- **Applied in:** web `src/features/run/RunView.tsx`, `src/features/approval/ApprovalCard.tsx`, `src/lib/run/runState.ts`.

## D-060 · 2026-11-30 · Voice out: Groq or ElevenLabs only (no Azure, no Kokoro)
- **Decided by:** owner ("elevenlabs or groq or nathing else"). Open decision #19 closed.
- **What:** `POST /api/v1/voice/speak` (owner token only, text 1 to 1,000 characters, rate limited by `Jarvis:SpeakCallsPerMinute`, default 60) returns audio. `Jarvis:TtsProvider` is `groq`, `elevenlabs` or `auto` (Groq first when `GROQ_API_KEY` is set, otherwise ElevenLabs when `ELEVENLABS_API_KEY` is set). With no key the answer is 503 `tts_unavailable` and the web app speaks with the browser voice instead. A provider failure is 502 `tts_failed` with no provider detail.
- **Defaults (unverified without a key):** Groq `playai-tts` / `Fritz-PlayAI` (`Jarvis:GroqTtsModel`, `Jarvis:GroqTtsVoice`); ElevenLabs voice `21m00Tcm4TlvDq8ikWAM`, model `eleven_flash_v2_5` (`Jarvis:ElevenLabsVoiceId`).
- **Safety:** keys are read per request and only sent in the provider's auth header; replies are capped at 5 MB; the ElevenLabs voice id is validated so config can never shape the URL; the stub voices exist in the mock environment only.
- **Security review (2 Medium, fixed):** the idempotency cache would have kept up to 5 MB of audio per call for 24 hours (voice routes now skip it); only a per-minute limit bounded paid use (now also a daily character budget, `Jarvis:SpeakCharsPerDay`, default 20,000, and the per-minute default is 30).
- **Applied in:** `src/Jarvis.Providers/ISpeaker.cs`, `src/Jarvis.Providers.Live/SpeakerClients.cs`, `src/Jarvis.Api/Services/SpeakerSelector.cs`, `src/Jarvis.Api/Endpoints/SpeakEndpoints.cs`; tests in `tests/Jarvis.Providers.Live.Tests/SpeakerTests.cs` and `tests/Jarvis.Api.Tests/SpeakTests.cs`.

## D-058 · 2026-11-30 · Reviewer passes on the release (security-reviewer and code-reviewer): no hard blockers, 2 Medium and several Low fixed before promotion
- **Security review (API):** nothing High. **Medium, fixed:** (M1) `/mcp` accepted the full owner token, so a leaked MCP client config meant full owner power; MCP now has its own `Jarvis:McpToken`, the owner and demo tokens are refused there, and with no McpToken MCP is off (403 `mcp_disabled`). (M2) MCP calls left no audit record; every `tools/call` is now audited (actor `mcp_client`, tool and outcome only). **Low, fixed:** an outside server's `error.code` text could reach the model (only an integer is shown now); outside schemas reached the model unwrapped (reduced to structure only: free text, examples, odd property names dropped); `TokenVar` could name any setting (must start with `MCP_`); a failing outside server could strand a run in `queued` (tool discovery is now inside the safe path and falls back to the built-in tools); remembered assistant replies were replayed as trusted (now labelled "earlier answer; it may quote untrusted data"); archives held write previews and tool-output summaries (both dropped before saving); the PIN lockout reset after 15 minutes (now doubles each time, up to a day, reset only by a correct PIN); the grant's device binding compares a value with itself (comment corrected: it is an audit field, the runner will bind the real device).
- **Code review (API and web):** no blockers. **Fixed:** voice timeouts and connection resets became a 500 (now a 502 `transcription_failed`); persistence failures were invisible and two saves could race (logged by error type only, saves serialized with the snapshot inside the lock); MCP request parsing could 500 on odd JSON (now protocol errors); the web recorder could start twice during the permission prompt and leave the microphone on if setup failed (fixed, 5 tests with a fake microphone); speech-to-text errors were silent (shown on screen); contracts lacked `/mcp`, `/voice/transcribe`, `docs.search` and the 429 on `POST /runs` (added); eval average on an empty set; scripts hard-coded this machine's paths; the Windows CI job now skips the build and tests on docs-only changes; rate limits for MCP and voice now have tests.
- **Second pass (re-verification of the fixes):** the security-reviewer confirmed all nine findings and the transcriber fix closed, with 3 new Low items, now fixed: the CI docs-only check defaults to running the tests unless the diff was read and is all docs; MCP name and token-setting patterns use `\z` (a trailing newline used to pass `$`) and a non-object root schema is replaced by `{"type":"object"}`; the MCP token must be at least 32 characters and differ from the owner and demo tokens, otherwise MCP stays off. The code-reviewer's second pass also fixed: `required` and `enum` strings in outside schemas now keep only identifier-like values (no sentences); a 502 test over real HTTP for voice (`Jarvis:Transcriber=stub-fail`, mock only); a deterministic save-ordering test; stray OpenCode working files that I had committed into the web branch by `git add -A` were removed and are now ignored (lesson: stage named paths, not `-A`).
- **Third pass:** the security-reviewer found one more gap: the owner token can also come from `JARVIS_OWNER_TOKEN`, which the McpToken check did not compare (fixed, with a test). It also noted an empty `enum` or a `required` entry naming a dropped property can survive schema filtering (fixed: both are removed, with a test). **Provenance note:** while doing this I found edits to `McpEndpoints.cs` in my worktree that I did not write (a per-IP MCP rate key, audit entries for denied and unknown calls, explicit `params` checks). I reviewed them line by line: they are sound apart from one flaw (an unknown tool name, which is arbitrary client text of any size, was stored in the audit log), which I fixed and tested (the name is never stored). They are committed with the rest and covered by the same reviewers; who made them is not known to me.
- **Accepted, not changed:** the run-start rate gate counts invalid requests too (harmless); `actions/checkout@v4` and `setup-dotnet@v4` are version tags, not SHA pins (pre-existing); a trusted-device entry WITHOUT a secret still works (documented as weaker; the owner should always set secrets). An outside-tool approval card does not yet show a special banner for `mcp.*` tools.
- **Result:** all suites pass (AgentLoop 115, API 109, Live providers 21, MockServer 7, Providers 27; web 79 vitest + 179 node), eval 100%, 0 build warnings. Fixes are in API fix PR and web fix PR into `devlop01`, then the release PRs to `main`.

## D-057 · 2026-11-30 · Merges into devlop01 and the release PRs to main
- **Merged into `devlop01`** on the owner's explicit instruction ("merge from the branches to develop, then release PR to main"): API PR #5 (08:37 UTC) and web PR #5 (08:36 UTC). Both were consolidated milestone PRs (rule 12) with CI green (API: `ci` and `dotnet-tests`; web: `ci`), plain merge commits, no `--admin` or `--auto`. They superseded API #3 and #4 and web #3 and #4, which were closed with a pointer.
- **Release PRs raised, not merged:** API #6 and web #6 (`devlop01` into `main`). Under rule 4 (standing approval, 2026-11-30) these merge only after a clean `code-reviewer` pass, a clean `security-reviewer` pass (this release touches auth, tools, MCP, voice, grants) and green CI. Reviews were started on 2026-11-30; the results and the merge go into the next entry.
- **Not covered:** deploy.

## D-056 · 2026-11-30 · Jarvis as an MCP client: recommended default is "trust nothing unless the owner lists it, and always ask"
- **Decision (rule 15, recommended default):** outside MCP servers come ONLY from `Jarvis:McpServers` (name, https url, optional `TokenVar` naming the setting that holds the token). With no list there are no outside tools. Every outside tool is tier T2, so each call shows an approval card first. Outside tool output is untrusted data like any tool output.
- **Safety rules, all tested:** https required (plain http only for localhost, no credentials in the URL); redirects never followed; replies capped at 256 KB; 10 s timeout; token only in the Authorization header; errors never echo the token, the URL or the server's text; tool names must match `[A-Za-z0-9._-]{1,40}`, schemas at most 8,000 characters, at most 20 tools per server; a server that fails is skipped; tool list cached for a minute; demo runs get no outside tools.
- **Proof:** 8 tests using Jarvis's own `/mcp` as a real remote server, plus canned hostile servers.
- **Not done:** stdio servers, per-tool tier overrides, resources and prompts, server-initiated requests.
- **Applied in:** `Services/Mcp/McpClient.cs`, `McpToolSource.cs`, `AgentRunDriver.cs`, `McpClientTests.cs`.

## D-055 · 2026-11-30 · Prompt registry (versioned prompts) and a CI gap closed by the first real CI run
- **Prompt registry (FDE topic 2):** `Prompts/PromptRegistry.cs` is the only place prompt text lives. Ids are `name@version`; a change is a new version, never an edit. `agent.system@1` is the original (frozen, tested); `@2` adds argument repair, citation format and spoken-friendly length. Both keep the safety lines (untrusted tool output, no getting around a denial), checked by a test. The loop takes `SystemPromptId`; an unknown id falls back to the default. The eval takes `--prompt <id>` and writes the id into its results, so the same 17 tasks can be run against two prompts. With the offline brain both score 100% (it ignores the prompt); a real difference needs a live model. 5 tests.
- **CI gap:** the first run of the new `dotnet-tests` job passed AgentLoop, Providers and Live providers on a clean Windows machine and failed on MockServer: its test project was never in `Jarvis.sln`, so no CI build ever produced it. Added it to the solution; passes 7 of 7 in Release.
- **Applied in:** `PromptRegistry.cs`, `AgentLoop.cs`, `Types.cs`, `evals/agent/*`, `Jarvis.sln`.

## D-054 · 2026-11-30 · Argument validation, an agent eval harness, and CI that really runs the .NET tests
- **Argument validation (FDE topic 3):** the loop checks every tool call's arguments against the tool's JSON schema (our own `SchemaValidator`) before the policy and before any approval prompt. A human is never asked to approve malformed arguments; the model gets "invalid arguments: $.content: is required" and can repair the call. 5 tests.
- **Agent eval (topics 4, 9, 12, 14):** `evals/agent` runs 17 golden tasks through the real loop and tools in a throwaway workspace with the deterministic offline brain, and scores success, trajectory (right tools in the right order), steps per task and latency. Baseline: success 100%, trajectory 100%, 1.8 steps per task, p50 0 ms, p95 about 125 ms (`evals/agent/results/latest.json`). Cases cover reads, search, docs, approved and denied writes, secret files, `.git`, parent-folder and absolute-path escapes, binary files, prompt injection inside a file, unsupported requests, an oversized input, and memory with and without history. Proven able to fail: breaking two expectations gave 88% and exit code 1.
- **CI:** a new `dotnet-tests` job (Windows, public repo so free) builds the solution, runs the five test programs and the eval; a failure fails the PR. The runner suite is excluded (needs its own environment and the runner is off).
- **Not done:** a live-model eval (needs keys), LLM-as-judge scoring, prompt A/B (no prompt registry yet).
- **Applied in:** `AgentLoop.cs`, `ArgumentGuardTests.cs`, `evals/agent/*`, `.github/workflows/ci.yml`, `lessons.md`.

## D-053 · 2026-11-30 · Server-side speech to text (Groq Whisper) and a recording fallback in the web app
- **What:** `ITranscriber` + `GroqTranscriber` (same rules as the chat providers: key only in the Authorization header, errors never echo key, URL or body; only a plain audio base type is forwarded). `POST /api/v1/voice/transcribe`: owner token required (demo refused), `audio/*` only (415), at most 2 MB (413), 30 calls a minute, recordings never stored, `TranscriptFilter` drops silence hallucinations, no key gives a clear 503 and the app falls back to nothing worse than before. Web: where the browser has no speech recognition but can record, the mic taps record then upload (`recorder.ts`, `transcribe.ts`); the mic starts only from a tap and is released the moment recording ends; speaking cuts off Jarvis's own speech.
- **Bug the tests caught:** browsers send `audio/webm;codecs=opus`, which .NET's header parser rejects; only the base type is forwarded now.
- **Proof:** 6 transcriber tests (fake HTTP), 5 endpoint tests, 5 web tests, and a real-browser run with a fake microphone: tap, tap, upload, 200.
- **Not verified:** real transcription quality and latency need GROQ_API_KEY; the test used the stub transcriber. No wake word, no streaming, no text-to-speech beyond the browser's own voices.
- **Applied in:** `ITranscriber.cs`, `GroqTranscriber.cs`, `VoiceEndpoints.cs`, `StubTranscriber.cs`, web `recorder.ts`, `transcribe.ts`, `scripts/e2e-voice.mjs`.

## D-052 · 2026-11-30 · MCP server: Jarvis's read-only tools for any MCP client
- **What:** `POST /mcp`, JSON-RPC 2.0 (initialize, ping, tools/list, tools/call; notifications get 202). Offers only tier T0 tools (fs.read, fs.list, fs.search, docs.search). No write tool is reachable: a write needs the human approval flow, which an MCP client cannot answer. Owner token required (401 without, 403 for demo); 64 KB request cap; 120 calls a minute (`Jarvis:McpCallsPerMinute`); the workspace jail and secret-name rules apply unchanged.
- **Proof:** 9 tests (protocol basics, no write tool listed or callable, jail holds, error codes, auth, size cap) and a live call.
- **Not done:** Jarvis as an MCP client (using other servers' tools) needs a decision on which servers to trust and an approval tier per tool; stdio transport; streaming and sessions.
- **Applied in:** `Endpoints/McpEndpoints.cs`, `JarvisApp.cs`, `McpTests.cs`.

## D-051 · 2026-11-30 · Document search (RAG-lite): BM25 with citations, no database and no model needed
- **Why this shape:** a vector database needs a Postgres server (Npgsql is approved, no server exists yet) and an embedding model (needs keys). Keyword ranking over the workspace works now, runs offline, and sits behind the same tool name, so embeddings and pgvector can be added later as a hybrid without changing the tool or the UI.
- **What:** `docs.search` (T0, read only): BM25 over overlapping 30-line chunks of the workspace's text files, top 5 passages with `path:first-last` citations. Same safety rules as the other read tools: hidden, secret and credential names skipped, links not followed, depth 8, 500 KB per file, 2,000 files, 5 MB total. The offline brain routes "what do the docs say about X".
- **Proof:** 10 tests (ranking, rare-word weighting, length normalisation, chunk line numbers, secret and skipped-folder exclusion, relative paths only, bad queries) and a live run: the right file ranked first with its citation.
- **Not done:** embeddings and hybrid ranking, PDF or web sources, an index cache (the index is rebuilt per call, fine at the current size limits).
- **Applied in:** `Retrieval/Bm25Index.cs`, `Retrieval/WorkspaceCorpus.cs`, `Tools/DocsSearchTool.cs`, `OfflineProvider.cs`.

## D-050 · 2026-11-30 · Security headers and a request log that cannot leak the login token
- **Found:** ASP.NET's default request log printed the full URL, and the live-stream connection carries `?access_token=<owner token>`, so the token would have been written to the host's logs (seen in test output).
- **What:** the default request log is raised to Warning; our own `UseRequestLog` writes method, path (no query), status and milliseconds only. `UseSecurityHeaders` adds nosniff, frame DENY, no-referrer, a deny-all CSP, a Permissions-Policy, `Cache-Control: no-store` on /api, and HSTS only on a secure request.
- **Proof:** a request with `?access_token=LEAKTEST123` left 0 occurrences of the token in the live API log; headers seen on a live response; 4 tests; live checks (10 of 10 e2e, 3 of 3 memory) still pass.
- **Applied in:** `HttpHardening.cs`, `JarvisApp.cs`, `HardeningTests.cs`.

## D-049 · 2026-11-30 · Conversation memory (short-term, per caller, plain text only)
- **What:** optional `conversationId` on POST /runs (contract updated). `ConversationStore` keeps the last 10 question-and-answer pairs per (user, conversation), each cut to 2,000 characters, at most 500 conversations (least recently used dropped). The loop adds them before the new question and drops any system or tool message from history, so memory cannot carry an injected instruction. Tool output is never remembered. Demo callers get no memory. Only a finished answer is remembered.
- **Offline proof without a model:** "what did I just ask?" is answered from memory by the offline brain.
- **Tests:** 6 (bounds, truncation, unsafe ids, cross-user isolation, LRU eviction, loop drops smuggled roles, follow-up works, other conversation sees nothing, no id means no memory). API suite 31 of 31.
- **Limit:** memory is in memory (lost on restart); persisting it belongs with the database wave.
- **Applied in:** `ConversationStore.cs`, `AgentLoop.cs`, `OfflineProvider.cs`, `AgentRunDriver.cs`, `RunEndpoints.cs`, `Dtos.cs`, `docs/contracts/api-routes.md`.

## D-048 · 2026-11-30 · Run-start rate limit and a capped run store (gaps found while thinking beyond the plan)
- **Gap:** nothing limited how fast a token could start runs (each can be a paid model call), and the in-memory run store never dropped anything.
- **What:** `RateGate` (fixed window, no packages). Outside the mock environment, POST /runs allows `Jarvis:RunsPerMinute` (default 30) per owner and `Jarvis:DemoRunsPerMinute` (default 5) per demo caller; the rest get 429 with Retry-After. `RunStore` keeps at most 500 runs and drops the oldest finished ones, never a running one.
- **Tests:** four in `RateLimitTests` (window and reset, cap and keep-running, demo limited while owner is not, owner limited at the higher limit).
- **Not done (listed gaps, in order):** runs are lost on restart (needs the database wave), no multi-turn memory, live Groq/Gemini tool calling is tested only against fakes, no security headers or request logging, Playwright gallery not in CI.
- **Applied in:** `RateGate.cs`, `RunEndpoints.cs`, `RunStore.cs`, `JarvisApp.cs`.

## D-047 · 2026-11-30 · Owner re-confirms delegation; OpenCode restarted with 2 workers; proof of real operation
- **Owner said:** use the recommended defaults for every pending item without waiting, use OpenCode in parallel, say when all is done, and show whether the work is real.
- **Done:** applied rule 15 (recommended defaults, listed packages only). Still not delegated: merging or deploying (rule 4), keys, switches, unlisted packages. Dispatcher restarted (`OC_PARALLEL=2`), STOP file removed, one web test job queued.
- **Proof it is real:** `node scripts/e2e-real.mjs` against the live API on port 5080: 10 of 10 checks pass (list, read, secret file refused, path escape refused, CORS). API tests 30 groups, zero failures; web 73 vitest + 164 node tests.

## D-046 · 2026-11-29 · Approvals now mint real ECDSA grants, and the driver verifies them before a tool runs
- **What:** `ApprovalStore.MintGrant` signs a P-256 grant bound to the tool, the canonical argument hash and the deciding device (it was a random string). `AgentRunDriver` runs a tool only if the approval is approved AND `VerifyGrant` passes for the exact tool and arguments it is about to run; the grant is single-use and expires in 5 minutes.
- **Tests:** `GrantVerifyTests` (signed token, key order does not matter, single use, different args or tool refused, unknown approval refused); the existing approve/deny/wrong-nonce/escape write tests still pass.
- **Limits:** the check is in the API process; the runner-side check (public key only) comes with the runner.
- **Applied in:** `ApprovalStore.cs`, `AgentRunDriver.cs`, `ApprovalEndpoints.cs`.

## D-045 · 2026-11-29 · Device secrets and per-owner PIN lockout (closes two D-044 follow-ups)
- **What:** `Jarvis:TrustedDevices` entries may carry a secret (`id:kind:secret`). Such a device is trusted only when the request sends the same secret in `X-Device-Secret` (constant-time compare); knowing the device id is no longer enough to claim a desktop. The PIN lockout is now keyed per owner, not per owner and device id, so rotating the client-chosen device id cannot reset the counter.
- **Tests:** three new device-secret cases in `CallerTests`; lockout test now asserts a fresh device id stays locked. Entries without a secret still work (documented as weaker).
- **Applied in:** `Caller.cs`, `ApprovalStore.cs`, `docs/RUNNING.md`.

## D-044 · 2026-11-29 · Independent security review of the sensitive code I wrote; all findings fixed
- **Reviewer verdict on the first milestone:** not safe to merge as a deployable owner-only MVP until the High was fixed. **High:** run data (transcript, tool excerpts, approval nonces) could be read, and the live stream joined, with only a run id and no token, because the read routes and the hub never checked the caller. **Fixed:** Get, Events and JoinRun need a valid caller who may see that run (the owner role sees all; others only their own; "not found" and "not yours" answer identically); the hub refuses the connection without a caller; the token for a browser WebSocket is accepted from `?access_token=` on the hub path only; list is owner-only; stop respects ownership. 6 new tests on a server configured like a real deployment.
- **Medium, fixed:** ReDoS in the offline brain (1 s at 2,000 spaces, 2.7 s at 8,000): request text capped at 4,000 characters, patterns moved to the non-backtracking engine with a 250 ms limit; 80,000-space inputs now finish under 1.5 s. Windows 8.3 short names (`ENV~1` read `.env`): any `~digit` segment refused. Incomplete device list (com0 to com9, lpt0 to lpt9, superscripts, conin$, conout$, clock$): completed. Credential folders (.ssh, .aws, .azure, .gnupg, .kube, .docker, .config) protected for read, write, list and search; search capped at depth 8 and 20 MB. Demo callers: runs get no tools, list is owner-only, stop and read respect ownership.
- **Low, fixed:** an approved write could still run when Stop landed at the same moment (cancellation re-checked right before a tool runs); tool output or a tool name could close its own data wrapper (name reduced to safe characters, closing tags in the body neutralised); an approval wait could hang if a decision released after the timer fired (bounded retry, then forced to cancelled or expired); a T3 approval used the tap kind (T3 now creates the pin kind).
- **Not fixed (documented follow-ups):** device identity is the `X-Device-Id` value, so anyone holding the owner token can claim a trusted device id (needs per-device secrets); PIN lockout is keyed per device, not per owner; grants are minted but not yet verified before a tool runs (nothing needs one yet); the runner is still not a sandbox and not wired in.
- **Result:** API milestone 151 tests green (AgentLoop 50, Api 53, MockServer 7, Providers 27, Live providers 14). Cost: about 89k paid tokens for the review.
- **Applied in:** `feature/jv-w1-product` and `feature/jv-mvp-milestone`.

## D-043 · 2026-11-29 · MVP milestone assembled and verified
- **Branches:** `feature/jv-mvp-milestone` in both repos, cut from `feature/jv-mvp` (which carries a parallel session's commit; its D-029 was renumbered D-029b at merge). API: 131 tests green (Api 44, AgentLoop 39, MockServer 7, Providers 27, Live providers 14), build with 0 warnings, limits check ok. Web: 66 vitest and 164 node tests, build ok, limits ok, clean lockfile install.
- **Test runners split in the web repo:** node:test helpers and vitest tests cannot share one vitest run (it broke every suite); `npm test` now runs both.
- **Added this round:** fs.write (T2) behind the approval card with 5 end-to-end tests (approve writes; deny never starts the tool; a wrong nonce cannot approve; the jail holds after approval; stop cancels a waiting run and reaches the client). Web login (owner token, device id, no trust claims). Installable PWA whose service worker never touches the API or the live connection. Configurable CORS origins (no wildcard). Container image file, render.yaml and vercel.json that build only main, devlop01 and pull requests.
- **Not done:** the plain-JavaScript demo and five OpenCode web jobs (chips, markdown answers, layouts, voice playback queue, work drawer) produced nothing and are parked; four pure C# helpers not written; runner fixes (write race, fail-open limits, Linux); no database; the image build is untested (that tool is off on this machine); no real model call (no keys); screenshots and device checks are the owner's.
- **Owner end review (rule 15):** decisions 1-6 defaults, the 21 packages, missing @types packages, keys, ownership gaps, policy.json owner-only, ECDSA, fonts and mode colours, hosting accounts, the PRs and merge, deploy.
- **Applied in:** `feature/jv-mvp-milestone` (both repos), `docs/RUNNING.md`.

## D-042 · 2026-11-29 · J3 done: one product API (secured routes + agent loop + live providers)
- Recorded on `feature/jv-w0-orch`; see that branch for the full text.

## D-029b · 2026-11-28 · Recovery of failed OpenCode jobs (written by a parallel session; renumbered at merge)
- **Decided by:** owner ("proceed with pending changes, complete development activity"); orchestrator
- **What:** Added `docs/orchestrator/lessons.md` and a verification section in `docs/WORKFLOW.md`. Fixed `tools/opencode/dotnet-gate.mjs` to build both the solution/project and the exact test project, and to match test names instead of failure text. Created `tools/opencode/STOP` before editing dispatcher state manually. Fixed `rt-git-secrets` to build `src/Jarvis.Runner/Jarvis.Runner.csproj` rather than the absent `Jarvis.sln`. Expanded that job's allowed files to include `ShellTools.cs` because shell git invocation also leaked secrets.
- **Rules:** never accept a builder's reported PASS without a fresh build and gate run; never use `--no-build` as proof after edits; never edit dispatcher state while workers are in flight; remove untracked source from sensitive worktrees before committing; commit only the reviewed diff.
- **Applied in:** `docs/orchestrator/lessons.md`, `docs/WORKFLOW.md`, `docs/orchestrator/decisions.md`, `tools/opencode/queue.mjs`, `tools/opencode/dotnet-gate.mjs`, `tools/opencode/STOP`.
## D-042 · 2026-11-29 · J3 done: one product API (secured routes + agent loop + live providers)
- **What:** branch `feature/jv-w1-product` = secured REST routes (28 tests) + agent loop, tools and grants (31) + mock providers (27) + live Groq/Gemini and key registry (14) + the real run driver. Approvals for agent actions now go through the secured ApprovalStore and the REST decision route (nonce, proof method per kind, caller and device checks); the hub has no Decide shortcut. The web client was changed to match. Stop cancels the running loop. Providers are chosen by key NAME (GROQ_API_KEY, GEMINI_API_KEY) read at request time; with no key the offline brain answers, so a fresh checkout works end to end. Run: `dotnet run --project src/Jarvis.Api --urls http://localhost:5080` with `Jarvis__WorkspaceRoot` set; web: `npx vite` in the web-features worktree; check: `node scripts/e2e-real.mjs` (10/10).
- **Auth:** mock environment (default) is permissive for tests and the first demo. For a real run set `Jarvis:Environment` to anything else plus `Jarvis:OwnerToken` and `Jarvis:TrustedDevices`; the web app does not send a token yet (next item).
- **Not built yet:** web login (owner token entry), T1/T2 write and run tools (nothing needs approval yet), PWA, hosting, voice playback polish, runner fixes (write race, fail-open caps).
- **Applied in:** `feature/jv-w1-product`, `feature/jv-w1-web-features`.

## D-041 · 2026-11-29 · Security fixes verified, providers taken over, gate fixed
- **Routes:** re-reviewed by Claude. Verified in code and tests: PIN method must match the approval kind before any proof is evaluated (a tap cannot satisfy a PIN approval); atomic decide (one winner of parallel approvals); PIN lockout per owner and device with an injected clock; idempotency scoped to the caller with a body hash, bounded and expiring. **Fixed by Claude:** a wrong nonce no longer cancels the approval (it stays pending, 409; deviation from the contract text, which said cancel, because any token holder could otherwise void others requests); caller identity is now checked: the bearer token must equal the configured owner token (constant time), device kind and trust come only from the configured trusted-device list, never from headers. 28/28 tests on feature/jv-w1-l1-routes.
- **Providers:** OpenCode jobs pv-groq, pv-gemini and pv-registry were marked done with no files written: the old tests passed, and OpenCode had correctly stopped because Jarvis.Providers must stay free of HTTP assemblies (the mock proof). Claude wrote the live providers in a separate assembly Jarvis.Providers.Live (Groq, Gemini, key registry, 14 tests, no network, keys only in headers, never in errors) on feature/jv-w1-live-providers.
- **Gate fix:** the dispatcher now fails a job that changed nothing (and reads its REPORT.md) instead of calling it done.
- **Still open:** wire registry and routes into the real-api branch (J3), runner write race and fail-open limits, T1/T2 tools, PWA, hosting.
- **Applied in:** the branches above, tools/opencode/dispatch.mjs.

## D-040 · 2026-11-28 · First real end-to-end run (rules 14-15 applied)
- **Decided by:** orchestrator under CLAUDE.md rules 14 and 15 (owner: work in parallel, recommended defaults, review at the end)
- **Built (Claude lane):** agent loop with policy gate and approvals (21 tests); read-only tools in a path-jailed workspace; ECDSA single-use grants (31 tests in total on `feature/jv-w1-agent-loop`); real API `feature/jv-w1-real-api` (loop wired to POST /runs and the live hub, offline brain, approval broker, CORS for the web origin only, 16 tests); React 19 + Vite 8 scaffold from the approved list (`feature/jv-w1-web-scaffold`); web app against the real API (`feature/jv-w1-web-features`, 39 tests, e2e script 10/10).
- **Packages:** all 21 on the approved list are approved under rule 15 and installed by lockfile; the npm cache is inside the repo. **Gap for the owner end review:** `@types/react`, `@types/react-dom` and `@types/node` are NOT on the list, so `tsc` typecheck is not wired (Vite and Vitest run without it). CI requires a typecheck script once package.json exists.
- **OpenCode:** 5 pure helpers + fixtures-sync + gallery + mock server fixes delivered. Several React jobs produced nothing in 17 minutes and were taken over (theme hook, captions, mode pills). Plain-JavaScript demo jobs were dropped when the React scaffold landed.
- **Honest limits:** no model key yet (offline brain answers list, read and search); T1 and above tools do not exist yet; login and device checks are not built, so the approval decision only needs the nonce; the runner is still not a sandbox.
- **Applied in:** the branches above.

## D-039 · 2026-11-28 · Rules 14 and 15: parallel lanes and delegated decisions
- **Decided by:** owner ("claude can do recommended state in current repo, dont wait for approval, will review at the end"; "you were correct"; "you and OpenCode should work in parallel, not wait for approval or hand-over of tasks; review all tasks at repo level")
- **What:** CLAUDE.md rule 14 (Claude and OpenCode never wait for each other; join points; takeover after two rounds; queue kept full; repo-level re-plan about every 2 hours) and rule 15 (recommended defaults applied without waiting, packages already on the list may be installed; merge, deploy, secrets, switches, unlisted packages and v1 never delegated). Applied now: all 21 packages in approved-deps.md approved, decisions 1-6 set to their recommended defaults. **Owner end review list:** decisions 1-6, the package list, and every rule-15 choice logged from here on.
- **Applied in:** `CLAUDE.md`, `docs/approved-deps.md`, `docs/open-decisions.md`.

## D-038 · 2026-11-28 · Security review of OpenCode runner and routes
- **Runner:** safe to keep as WIP, stays disabled (D-034). Delete and hard-link fixes verified (escape 49/49, functional 12/12). Open: write creates before checking (medium), child can escape the job before assignment (medium), caps fail open (medium), CPU check never fires (low).
- **Routes: NOT SAFE, not committed.** Critical: a tap proof passes any approval including PIN-protected T3 (ApplyProof returns early); caller identity, device kind and trust are client-supplied (any token starting with owner is the owner). High: two parallel approves both mint a grant (no compare-and-swap); PIN lockout is per approval so guesses reset. Medium: idempotency key not tied to caller or body, caches errors, unbounded; grants are random tokens, not ECDSA-signed, not bound to tool args, not single-use; a wrong nonce cancels any approval.
- **Action:** OpenCode fix jobs queued with a failing test per finding (PIN method check, atomic decide, per-owner lockout, idempotency); Claude owns real token and device validation and ECDSA grants. Nothing in the routes is committed until a re-review passes. Lesson: approval code written by a builder is reviewed before it is built on.
- **Applied in:** `tools/opencode/queue.mjs`, `lessons.md`.

## D-037 · 2026-11-28 · Real MVP on a no-package stack; keys at the end
- **Decided by:** owner ("I want a real product MVP"; "take recommended"; "you do all the things, keys I will do at the end"); orchestrator
- **Approval status:** the exact package approval ("approve deps") was not given and the safety check twice refused to treat "proceed" or "take recommended" as that approval. So no packages are installed and approved-deps.md is unchanged. Owner can still type "approve deps" to allow React and the test tools later.
- **What:** build the real MVP with plain HttpClient model providers (Groq, Gemini), the .NET shared framework, a plain-JavaScript PWA front end, and console tests. Plan: `docs/orchestrator/REAL-MVP-PLAN.md`. The owner sets `GROQ_API_KEY` and `GEMINI_API_KEY` as environment variables at the end; agents never read them; all tests use mocks.
- **Applied in:** `REAL-MVP-PLAN.md`, `tools/opencode/queue.mjs`.

## D-036 · 2026-11-28 · OpenCode gets small jobs continuously
- **Decided by:** owner ("why are you giving hard tasks to OpenCode where it gets stuck; make it generate code continuously; replan the assignment"); orchestrator
- **What:** The mock server was one 15-mechanic job and stalled for 40 minutes with 3 of 7 tests passing. Rule: one goal, at most 3 files, one acceptance command. The dispatcher now expands a bare ticket id into branch, worktree, prompt and acceptance, has OpenCode write the tests first from the ticket table, runs up to 3 sessions in parallel when memory allows, and the mock server is four one-test micro-jobs. Plan: `docs/orchestrator/OPENCODE-PLAN.md`.
- **Applied in:** `tools/opencode/{dispatch,oc,dotnet-gate,queue}.mjs`, `docs/orchestrator/OPENCODE-PLAN.md`, `lessons.md`.

## D-035 · 2026-11-28 · OpenCode dispatcher: parallel sessions that are checked and re-prompted automatically
- **Decided by:** owner ("leverage OpenCode at max, multiple sessions, check the next command when it stops; I told Sonnet this and it did not work; audit and update"); orchestrator
- **Audit (why it did not work):** the rules existed only as text; OpenCode runs were launched detached from bash and died (uv_spawn error, an OpenCode server error) or were killed when the Claude session ended; nothing checked a stopped session, so the owner had to type "commit".
- **What:** `tools/opencode/dispatch.mjs` + `queue.json` + `run-dispatcher.bat`: headless `opencode run --format json`, 2 in parallel, session id kept so fixes go back into the same session, gate = scope check + acceptance command, auto commit and push of non-sensitive feature branches, `awaiting-claude-review` for sensitive jobs, `needs-claude` after 3 rounds, resumable state on disk. Handoff for the next model: `docs/orchestrator/HANDOFF.md`.
- **Applied in:** `tools/opencode/`, `docs/OPENCODE-GUIDELINES.md` section 13, `docs/orchestrator/HANDOFF.md`, `lessons.md`.

## D-034 · 2026-11-28 · The lite runner is NOT a sandbox; agent-written code needs confirmation
- **Decided by:** orchestrator, after an independent security re-review (security-reviewer, 85k tokens) of the runner that OpenCode hardened
- **Finding (CRITICAL):** the allowed binaries (node, npm, dotnet, python, pytest) run any code the agent writes, with the owner's rights and real network access. `fs.write evil.js` then `shell.run node evil.js` are both T1 (automatic), so injected content can read `~/.ssh` or the v1 repo and send it out. The 49/49 escape suite does not cover this; path jailing cannot stop code that runs.
- **Rules adopted:** (1) The runner is **not enabled** and not described as a sandbox until real OS isolation exists (Docker/AppContainer plus a per-job firewall rule: gate 6, W3). (2) Until then, running any file the agent wrote (`shell.run`, `test.run` of new scripts, `npm run`, `dotnet build`) is **T2: needs confirmation**, and `test.run` accepts only the project's confirmed test command. (3) Passing a self-written escape suite is not a security result; a independent review is. (4) A builder's claim that findings are fixed is checked by re-review before it is repeated.
- **Still open (from the review):** delete checks the handle then deletes by path; CreateNew before the check; reads have no handle check; hardlinks not detected; descendants survive on Linux and a fast spawn escapes the job; secrets split across a long line with no newline are not masked and an unterminated BEGIN block grows without limit; `git show HEAD:.env` reads committed secrets; NUGET_PACKAGES points at the real user cache; no CPU, memory or process limits. These become a W1 fix ticket for the runner (sensitive, Claude reviews every change).
- **State:** committed on `feature/jv-w1-l3-runner` as work in progress, report corrected. Contract change needed: approvals-policy.md must list agent-written code execution as T2 (architect, next contract pass).
- **Applied in:** `feature/jv-w1-l3-runner` REPORT.md and commit message, this log.

## D-033 · 2026-11-28 · OpenCode is the default builder; token budget; sensitive work stays with Claude
- **Decided by:** owner ("OpenCode is working free of cost, Qwen failed; write the rules and paths so it does not make mistakes; do not run unnecessary agents, it kills the tokens; sensitive info controlled by you; keep updating your memory"); orchestrator
- **What:** (1) OpenCode builds every non-sensitive ticket; Qwen only one tiny pure function; Claude writes contracts, acceptance tests and all sensitive code (policy, runner, auth, approvals, redaction, secrets, packages) and reviews. (2) New free review gate `tools/opencode/oc.mjs` (`prompt` and `check`): builds the builder prompt with allowed and forbidden paths and rejects files outside the ticket, forbidden paths, edited tests, files over 300 lines, `!important`, manifest changes and secret-looking text. Tested on a clean and a bad change. (3) Agent budget: max 3 agents at once, none for work a script can do. (4) All five parallel agents died on the 5-hour limit; their saved work is in the worktrees (runner 49/49 escape suite uncommitted with 3 open high findings; routes uncommitted; policy engine uncommitted; contract-gaps edits uncommitted; mock server not started).
- **Not done:** no OpenCode output has been reviewed yet because none was visible to me; the owner points me to the branch or worktree.
- **Applied in:** `CLAUDE.md` rule 13, `docs/OPENCODE-GUIDELINES.md` section 12, `docs/WORKFLOW.md`, `docs/orchestrator/lessons.md`, `tools/opencode/oc.mjs`.

## D-032 · 2026-11-28 · Runner escape suite runs; security gate still open
- **Decided by:** orchestrator (resume of unblocked W1 work)
- **What:** The lite runner worktree had an uncommitted console test suite with no entry point. Added one and fixed the Windows junction fixture; the escape suite now runs 49/49 green. Applied first-round hardening for command-argument rewrite (`..` and attached option values denied, child receives resolved paths), npm lifecycle scripts, list/cwd path classes, secret path segments, and long paths. Independent security review found three remaining high items: handle-based real-path recheck on write/delete (TOCTOU), killing descendants when the parent exits early, and secrets split across output chunks. Per D-030 the runner stays uncommitted and is **not** marked security-reviewed until those are fixed or the owner accepts them as documented lite-sandbox limitations for the owner-only MVP. Details and question in `.worktrees/jarvis2.0webapi-w1-l3-runner/REPORT.md`.
- **Applied in:** `jarvis2.0webapi-w1-l3-runner` worktree (uncommitted).

## D-031 · 2026-11-28 · Few, big PRs because of free hosting limits
- **Decided by:** owner ("Vercel and Render free tiers have limited runs; increase the changes per PR; update the rules")
- **What:** Feature branches stay one per task but are merged locally into the wave branch and are not PRs. One large PR per repo per milestone (MVP, each W3 track, W4). Hosting must not build feature branches: devops configures Vercel `ignoreCommand`, Netlify `ignore`, Render branch filter and `autoDeploy` off, and CI skips docs-only changes. Run build, tests and limits locally before the PR. The 300-line rule still applies per file. Replaces the one-PR-per-lane note in the W1 ticket README. Merge still needs the owner saying "merge" for the PR number.
- **Applied in:** `CLAUDE.md` rule 12, `docs/WORKFLOW.md` section 5.

## D-030 · 2026-11-28 · Learning update after the first parallel wave
- **Decided by:** owner ("update your learning"); orchestrator
- **What:** Seven lessons added to `docs/orchestrator/lessons.md` and five rules added to `docs/WORKFLOW.md` section 5: security review before commit, 4-agent cap, Edit/Write only for code, only named approvals count, shells for committing agents. Trigger: the security review found a ReDoS and card leaks in code that had passed all its tests; the code review found CI that would fail every PR; Qwen output was half unusable; five parallel agents ran the machine out of memory.
- **Applied in:** `docs/orchestrator/lessons.md`, `docs/WORKFLOW.md`.

## D-029 · 2026-11-28 · One branch per piece of work; do not stop on a partial gate
- **Decided by:** owner ("why only one branch? why stop after small work?"); orchestrator admits both were its fault
- **What:** W0 contracts, design, docs and tools were committed straight onto the wave branch `feature/jv-mvp`, and the pipeline stopped after two agents because package approval was open, although only installs depend on it. New rules: one branch and worktree per task (CLAUDE.md rule 3 updated, WORKFLOW.md section 5), the wave branch only receives merged feature branches, and a closed gate blocks only the steps that need it.
- **Not rewritten:** the existing commits on `feature/jv-mvp` stay (no history rewrite); from now on new work goes on topic branches. Running now: `feature/jv-w0-tickets`, `feature/jv-w0-ci` (both repos), `feature/jv-w0-orch`.
- **Applied in:** `CLAUDE.md`, `docs/WORKFLOW.md`.

## D-028 · 2026-11-28 · Pipeline mode and Qwen's task list
- **Decided by:** owner ("plan the tasks Qwen can do, or you decide"; "a planned flow like n8n so you don't stop after each task"); orchestrator chose the task list
- **What:** Work follows `docs/WORKFLOW.md`: ten steps per wave, each with "done when" and "next". The orchestrator moves on by itself and pauses only at six gates (open decisions, unapproved packages, merge/deploy, unresolved security findings, paid tokens or outside-world actions, owner blockers). Progress lives in `docs/orchestrator/pipeline-state.md` so a new session resumes at the same step. `/start` and `/status` read it.
- **Qwen's tasks:** tiny pure functions, extra edge-case test rows (Claude keeps only valid ones), mock data and fixtures, first drafts of doc comments, changelog lines and string lists. **Not** acceptance tests (they are the quality gate), not security-gated code, not multi-file work. Qwen's queue runs in the background while agents build.
- **Applied in:** `docs/WORKFLOW.md`, `docs/orchestrator/pipeline-state.md`, `.claude/commands/start.md`, `.claude/commands/status.md`.

## D-027 · 2026-11-28 · Qwen pilot result, night queue, and what the design missed
- **Decided by:** owner ("use Qwen as you need, don't ask"; "why were all scenarios not covered in design"); orchestrator
- **Result:** Qwen 3B passed 1 of 4 finished tickets (P0-4, 74 s, one line fixed in review) and failed P0-1, P0-3, P0-5 twice each; Claude wrote those three. The 7B model cannot load (needs 3.1 GB free RAM). P0-2 failed with "fetch failed" until the client switched to streaming.
- **Rule:** Qwen gets only tiny, non-security, single-file tickets with a test table. Everything else goes to Claude. Savings are a few thousand tokens per ticket, so this is for free background work, not a big cost lever.
- **New tools:** `tools/qwen/night.mjs` (unattended queue, never commits), `tools/qwen/status.mjs` (live page with paid vs Qwen tokens and measured speed), streaming in `qwen.mjs`. Details: `docs/OPENCODE-GUIDELINES.md` section 11.
- **What the design missed (so it is not repeated):** (1) the guard and its tests only covered the switch being off, so they failed the moment the owner turned it on; tests now run every switch-gated command in both states. (2) RAM was never checked before choosing the 7B model. (3) Server drops and slow generation were not designed for (now: streaming, retry in the queue). (4) The pilot was planned as a cost saving without measuring tokens; measurement is now built in. Rule for next time: before building a tool, list its on/off states, resource limits and failure modes, and test each.
- **Applied in:** `.claude/hooks/guard.mjs` (`JV2_ALLOW_FILE` override for tests, `night` and `status` gated), `guard.test.mjs` (64/64), `tools/qwen/`.

## D-026 · 2026-11-27 · Zero-interaction Qwen needs the owner's `ollama` switch; guard gap closed
- **Decided by:** owner wants no interaction ("handle Qwen end to end"); orchestrator found the gap
- **What:** The guard only looked for the words `ollama` or `:11434` in a command, so `node tools/qwen/run-all.mjs` and `qwen.mjs run` would have reached Ollama without the owner's switch. They now sit behind the same `ollama` switch in `.claude/jv2-allow.json` (`packet`, `apply` and `retry` stay allowed because they never contact Ollama). 63/63 guard tests pass.
- **What the owner must do once:** set `"ollama": true` in `.claude/jv2-allow.json`. Agents must never edit that file. The root `AGENTS.md` does not mention Ollama and the whole stack is inside `Codebase`, so the owner's flip is read as their approval.
- **After the flip:** the orchestrator checks that Qwen is up, runs the pilot, reviews every file against its ticket, commits each result on its branch and updates the scoreboard, with no further owner steps.
- **Applied in:** `.claude/hooks/guard.mjs`, `guard.test.mjs`.

## D-025 · 2026-11-27 · One double-click for the Qwen pilot; extractor bug fixed
- **Decided by:** owner (too many commands); orchestrator built it
- **What:** `tools/qwen/run-all.bat` / `run-all.mjs` runs all five pilot tickets with the local Qwen in one go and writes `tools/qwen/last-run.txt`. It reads the model list from Ollama (`/api/tags`) and uses the 3B model for P0-4 and P0-1 and the 7B model for P0-2, P0-5 and P0-3. The owner runs it; agents do not.
- **Bug found by testing:** the reply extractor cut code short at the first triple backtick inside a line of code (P0-2 is about code fences, so its answer contains them). It now takes the code between two fence lines (three backticks alone on a line).
- **Tested:** only against a fake local server (all five pass; down server gives a clear message), never against the real Ollama.
- **Applied in:** `tools/qwen/` (not in git), guidelines section 10.

## D-024 · 2026-11-27 · Local Qwen is already set up; correction and `run` mode
- **Decided by:** owner pointed it out; orchestrator checked the setup folder read-only
- **What:** `C:\Users\ADMIN\Codebase\localmodelsetup\` holds a self-contained stack: portable Ollama (`ollama\ollama.exe`, no system service), models in `models\` (qwen2.5:3b and 7b, Q4_K_M, with a small system prompt from `Modelfile.3b` / `.7b`), and Open WebUI in a portable Python 3.11 venv. "Qwen Chat - Start/Stop" desktop shortcuts run `start.bat` / `stop.bat`. Ollama serves on `127.0.0.1:11434` and Open WebUI on `localhost:8080`; the model shown is `qwen-assistant:3b`. CPU only (i5-11300H, about 12.5 tokens per second for 3B per the owner's test report), default context 4096.
- **Correction:** the plan called Ollama "a system service outside the boundary" and the guidelines gave an `ollama run` one-liner. Both were wrong for this setup (it is portable and inside `Codebase`, and `ollama.exe` is not on PATH). Fixed in `docs/OPENCODE-GUIDELINES.md` sections 8 and 10 and the gate row in `docs/PLAN.md`.
- **Added:** `node tools/qwen/qwen.mjs run P0-n [model]`, which the owner runs in their own terminal: it sends the ticket prompt to local Ollama, applies the reply, runs the tests and retries once. Tested only against a fake local server (attempt 1 failed, attempt 2 passed with the retry prompt, down server gives a clear error); not tested against the real Ollama.
- **Still owner-only:** letting *agents* call Ollama needs `ollama: true` in `.claude/jv2-allow.json`, which only the owner edits. The root `AGENTS.md` does not name Ollama, so whether a localhost service started from inside the Codebase counts as "inside the boundary" is the owner's call. Not needed for packets.
- **Applied in:** `tools/qwen/qwen.mjs` (not in git), guidelines, PLAN gate 7.

## D-023 · 2026-11-27 · Pushes to feature branches no longer prompt
- **Decided by:** owner (asked twice why pushes still prompted after D-014)
- **What:** In `.claude/settings.json`, `git push` moved out of the "ask" list; only `git push [-q] [-u] origin feature/*` is allowed without a prompt. Still asking: `git merge`, `git reset`, `gh pr create`, `gh pr merge`. Still blocked by the guard hook: pushes to `main` or `devlop01`, force-pushes, `gh pr merge --admin/--auto`, PR self-approval, branch-protection changes.
- **Why:** D-014 allowed direct commits and pushes to feature branches, but the editor-level "ask" rule kept prompting.
- **Check:** if this commit's push still prompts, the rule syntax did not match and the owner can click "Always allow" instead.
- **Applied in:** `jarvisv2.0/.claude/settings.json` (not in git).

## D-022 · 2026-11-27 · OpenCode paused; Qwen through packets in the owner's own terminal
- **Decided by:** owner ("opencode is not working, let's focus on Qwen")
- **What:** The T-OC tier is paused. Qwen is used as a plain model run by the owner in their own terminal: `tools/qwen/qwen.mjs` makes a self-contained prompt per ticket (rules plus the test file), applies the reply, runs the tests and builds a retry prompt that includes the failing output. All P0 tickets go to Qwen first (order P0-4, P0-1, P0-2, P0-5, P0-3); two failed attempts move a ticket to Claude.
- **Why:** The owner's OpenCode setup isn't working. This path needs no agent access to Ollama, so it works today without changing root `AGENTS.md` or `jv2-allow.json`.
- **Unverified:** the `ollama run <model> < file > file` one-liner, and which Qwen model and size the owner has. A small model may fail the longer tickets; the pilot measures that.
- **Applied in:** `docs/OPENCODE-GUIDELINES.md` sections 1 and 10, `docs/orchestrator/agent-scoreboard.md`, `jarvisv2.0/tools/qwen/qwen.mjs` (not in git).

## D-021 · 2026-11-27 · Four-tier delegation, tests-first tickets, pilot batch P0
- **Decided by:** owner (asked for proper guidelines, small tasks, Qwen, start now); orchestrator designed it
- **What:** `docs/OPENCODE-GUIDELINES.md` rewritten: four tiers (Opus, Sonnet, OpenCode, local Qwen) with size limits, a seven-point "small ticket" definition, routing questions, a loop with two-strike escalation, copy-paste start prompts, a review checklist and a scoreboard. Tickets carry exact rules and the acceptance tests are written first and committed on the builder's branch; the builder may not edit them. Pilot batch P0: five pure-logic web utilities (sentence splitter, speakable text, voice commands, percentiles, PII masking), 106 tests, five worktrees under `.worktrees/`, branches `feature/jv-p0-<qw|oc>-<n>`.
- **Why:** Vague tickets make cheap agents useless; small, fully specified, test-first tickets are the only reliable way to use them. The pilot gives real pass rates before W1 routing is fixed.
- **Checked:** all 106 tests pass against private reference solutions kept in `.cache/scratch` (not committed, used as a review oracle). Validation found one ambiguity (a 4-4-4 digit group inside an invalid card number looked like an Aadhaar number); the P0-5 ticket now states the rule.
- **Qwen:** Ollama is gated (guard switch off, root `AGENTS.md`). Until you allow it, T-QW tickets run on OpenCode. Which model OpenCode uses is still open and must be allowed by root `AGENTS.md`.
- **Applied in:** `docs/OPENCODE-GUIDELINES.md`, `docs/tickets/TEMPLATE.md`, `docs/tickets/P0/`, `docs/orchestrator/agent-scoreboard.md`, both `AGENTS.md`.

## D-020 · 2026-11-27 · OpenCode builds small tickets; Claude plans, reviews and fixes
- **Decided by:** owner (proposed the split), orchestrator wrote the guidelines
- **What:** OpenCode implements one fully specified ticket at a time on its own branch and worktree and writes a report; Claude reviews every branch and fixes or sends back (two rounds), and keeps the security-gated work (policy engine, runner, sandbox, auth, agent loop). Rules live in `docs/OPENCODE-GUIDELINES.md` and a short `AGENTS.md` in each repo.
- **Why:** Owner has OpenCode too and wants cheaper bulk work with Claude as the quality gate.
- **Open risks:** the Claude Code guard hook does not cover OpenCode sessions, so its rules rely on the guidelines and OpenCode's own permission prompts. A cloud model for OpenCode would receive source code, which root `AGENTS.md` only allows for providers it names; the owner must pick the provider and, if needed, update root `AGENTS.md` (agents cannot edit it).
- **Applied in:** `docs/OPENCODE-GUIDELINES.md`, `jarvis2.0webapi/AGENTS.md`, `jarvisv2.0webapp/AGENTS.md`.

## D-019 · 2026-11-27 · v1 and v2 are separate projects in separate sessions
- **Decided by:** owner
- **What:** v1 (refactor) and v2 (new build) are developed independently, each in its own Claude Code session with its own plan, rules and log. Neither plan depends on or links to the other's work. Either may *read* the other only to learn when stuck; neither ever writes to the other. The v1 plan was made standalone (PR #273). The guard's v1 plan-doc exception (D-016) is removed, so this workspace is read-only on v1 again (57/57 tests).
- **Why:** Owner: "v1 and v2 development in silos, no dependency on each other; refer only if stuck, to learn."
- **Applied in:** `.claude/hooks/guard.mjs`, `guard.test.mjs`, v1 `docs/IMPROVEMENT-PLAN.md`, `plan/design-voice.html`.
- **Note:** D-016 and D-017 mention v1 PR #273 as history only; v2 work never waits on it.

## D-018 · 2026-11-27 · Owner-only merges everywhere; v1 plan revised; v2 timeline v5 (waves and lanes)
- **Decided by:** owner (merge rule, asked for reviews) + orchestrator (timeline proposal)
- **What:** (1) New CLAUDE.md rule 4: no PR merges in any repo without the reviewer pass, green CI and the owner saying "merge" for that PR. The guard blocks `gh pr merge --admin/--auto`, `gh pr review --approve` and branch-protection API writes (57/57 tests). (2) v1 plan revised on PR #273: build already runs ten verify scripts (corrected), no new web packages (reuse `node:test` and `puppeteer-core`), xUnit needs approval, RLS finding corrected (no policies already means deny-all for public roles), plus real-device checks, staging first and owner-only merge. (3) v2 timeline v5: W0–W4 waves, up to 8 parallel lanes against mocks, voice and sandbox spikes in W1, the MVP becomes Code mode on an existing repo (Sat ~10:00), S4/S5/S6 run as parallel W3 tracks, explicit week-2 deferrals.
- **Why:** Owner asked for a no-merge-without-approval rule, a review of the v1 plan, and a shorter v2 timeline using multiple agents.
- **Applied in:** `jarvisv2.0/CLAUDE.md` rule 4 (rules renumbered to 1–10), guard hooks, v1 PR #273, `docs/PLAN.md` §5, `docs/STATUS.md`.
- **Revisit if:** the W1 voice spike misses its latency target or the sandbox spike shows the lite jail can't be hardened enough; then MVP scope shrinks rather than the date moving.

## D-017 · 2026-11-27 · Agents, personal tasks, guardrail layers, views, v1 features; 300-line rule
- **Decided by:** orchestrator (proposal) + owner (file-size rule)
- **What:** Approval levels A0–A3 plus a blocked list for outside-world actions; A3 (money, tickets, ID) is always handed off to the official app; IRCTC booking is prepare-and-hand-off only. Helper agents get child ≤ parent access, depth 2, 4 at once. Eight guardrail layers with a deterministic policy engine. Five views. v1 features to copy listed. Owner rule: no source or style file over 300 lines and no `!important`, enforced by the guard (Write), the Stop check and CI.
- **Why:** Owner asked for Claude-like abilities in a controlled environment with approvals at various levels, mobile and other views, v1 features worth copying, and a hard rule against v1's giant files.
- **Applied in:** `docs/PLAN.md` §3, `docs/open-decisions.md` #29–32, `jarvisv2.0/CLAUDE.md` rule 8, both repo CLAUDE.md files, `.claude/hooks/guard.mjs` and `check.mjs` (52/52 guard tests).

## D-016 · 2026-11-27 · v1 improvement plan saved in the v1 repo (docs only)
- **Decided by:** owner ("for v1 create the plan, save in the repo, don't change")
- **What:** Added `jarviswebapi/docs/IMPROVEMENT-PLAN.md` on branch `docs/improvement-plan` from `origin/devlop01`, PR shiv10r/jarviswebapi#273 to `devlop01`. Not merged. The guard got a narrow exception: Write to that one file, and a fixed set of git commands in the two v1 repos (status, fetch, log, branch list, switch, add that file, commit, push `docs/*`). No v1 code can be written.
- **Why:** Owner asked for the plan to live in v1's repo without changing any functionality.
- **Applied in:** v1 PR #273, `.claude/hooks/guard.mjs`, `guard.test.mjs`. The owner's checkout was switched back to `feature/fde-ai-knowledge` afterwards.

## D-015 · 2026-11-27 · Local Kokoro voice for the design page
- **Decided by:** owner ("Local Kokoro")
- **What:** Installed kokoro-onnx and soundfile into `jarvisv2.0/.cache/venv-tts` (versions locked in `tools/voice-samples/requirements.lock.txt`) and downloaded the Kokoro v1.0 model (325 MB) into `.cache/kokoro/`. `tools/voice-samples/make_samples.py` made 53 clips (14 lines × 3 personas, 9 English and 2 Hindi sample voices) in `plan/voice/`, which the design page now plays. Persona voices: calm = af_heart, butler = bm_george, friendly = am_puck.
- **Why:** Browser voices sounded robotic. Kokoro runs fully on the PC after the one-time download.
- **Measured:** 425 s for 53 clips on CPU (about 8 s per sentence, not real-time on this PC). On the runner it must stream sentence by sentence; if that is still too slow, Azure neural stays the default for live replies.
- **Applied in:** `docs/approved-deps.md`, `plan/design-voice.html` v6.

## D-014 · 2026-11-27 · Commit and push without asking
- **Decided by:** owner
- **What:** The orchestrator commits and pushes plan, docs and code changes to the current feature branch without asking first. Push to `main` or `devlop01`, force-push, merge and deploy still need the owner's explicit word.
- **Why:** Owner said "you can commit directly".
- **Applied in:** way of working (guard still blocks protected-branch pushes).

## D-013 · 2026-11-27 · Multi-user foundations in the MVP; beta and public are later phases
- **Decided by:** orchestrator (proposal), owner to confirm #28
- **What:** Phase A owner-only (this plan), Phase B invited beta with each user's own runner and Docker, Phase C public with hosted microVM sandboxes. The MVP gets user_id + RLS everywhere, owner as a role, per-user runner pairing and keys, and a swappable sandbox interface.
- **Why:** Owner asked what happens when real users arrive. The lite sandbox is fine for a trusted owner but never for strangers; doing the data model right now avoids a rewrite.
- **Applied in:** `docs/PLAN.md` §3, `docs/open-decisions.md` #28.

## D-012 · 2026-11-27 · Existing repos via own clone and branches; server neural voice is the product default
- **Decided by:** orchestrator (proposal), owner to confirm #19 and #27
- **What:** Jarvis works on existing projects through its own clone in the sandbox, `jarvis/<task>` branches from a per-project base branch, commit per step, push and PR only after a tap, never merges. The product voice is a server-streamed neural voice (Azure default) with fast acknowledgements, SSML pauses and barge-in; browser voice is fallback only.
- **Why:** Owner asked how Jarvis works on existing repos and said the voice must sound like a real human. Browser voices can't guarantee that on every device. The design page still uses browser voices because it cannot call a voice service; open it in Edge for neural voices.
- **Applied in:** `docs/PLAN.md` §3, `docs/open-decisions.md` #27, `plan/design-voice.html`.

## D-011 · 2026-11-27 · Layered delete policy and a PR-only self-improvement loop
- **Decided by:** orchestrator (proposal), owner to pick #25 and #26
- **What:** Deletes are gated by how hard they are to undo: sandbox files need a tap; bulk deletes add a spoken count; whole workspace or host files need the desktop PIN plus a second confirm and go to trash or the Recycle Bin; git history, branches, cloud and protected branches are never deleted. Voice alone never deletes. Self-improvement turns failures into evals and opens PRs; it can never edit permissions, tiers, guards or eval thresholds.
- **Why:** Owner asked for multiple approvals for deletion, or none, or one manual step, across scenarios, and asked how Jarvis improves itself.
- **Applied in:** `docs/PLAN.md` §3, `docs/open-decisions.md` #25–26, `plan/design-voice.html`.

## D-010 · 2026-11-27 · Modes with their own access, request flow, human voice
- **Decided by:** orchestrator (proposal), owner to confirm #19, #22–24
- **What:** Five modes (Ask T0, Code T2, Build T2, Owner T3 with desktop PIN, Demo with no access) plus device limits; a 9-step request flow; #19 default changed to a human-like neural voice (Azure neural, browser fallback, Kokoro locally).
- **Why:** Owner asked for different access per mode and said the voice must sound human, not robotic. Browser voices are robotic on many devices.
- **Applied in:** `docs/PLAN.md` §3, `docs/open-decisions.md` #19, #22–24, `plan/design-voice.html` v2.
- **Revisit if:** Azure free tier turns out not to exist or needs a card; then Kokoro on the runner becomes the default.

## D-009 · 2026-11-27 · Design and voice preview page published
- **Decided by:** orchestrator
- **What:** Interactive preview of the interface, orb states, persona and voice samples (browser TTS, English and Hindi), capabilities and sandbox. Source `jarvisv2.0/plan/design-voice.html`; page https://claude.ai/artifact/Ju7QxN3yxXPKdveRvQf2kL (private).
- **Why:** Owner asked to see the design and voice options before deciding #3 and #17–21.
- **Applied in:** `plan/design-voice.html`.

## D-008 · 2026-11-27 · Sandbox rules and capabilities written into the plan
- **Decided by:** orchestrator (default), owner to confirm
- **What:** PLAN.md §3 now lists what the lite sandbox (S2) and Docker sandbox (S6) enforce, the escape-test proof, and a capability table by stage.
- **Why:** Owner asked whether safe development in a sandbox was covered; v4 named the sandbox but did not say what it enforces. Details were carried over from the first plan draft.
- **Applied in:** `docs/PLAN.md` §3.

## D-007 · 2026-11-27 · Voice design proposal recorded as open decisions
- **Decided by:** orchestrator (default), owner to confirm
- **What:** Voice behaviour (push-to-talk, barge-in, spoken stop/confirm/undo, 1–2 sentence spoken replies, five orb states) is written into PLAN.md §4. Persona, language, TTS voice, barge-in and reply length are open decisions #17–21 with defaults.
- **Why:** The voice design was only discussed in chat; it has to be in the repo so agents build the same thing.
- **Applied in:** `docs/PLAN.md` §4, `docs/open-decisions.md` #17–21.

## D-006 · 2026-11-27 · S0 marked blocked until decisions 1–6 are answered
- **Decided by:** orchestrator
- **What:** STATUS.md shows S0 as "blocked" instead of "ready".
- **Why:** `/start` stops when a needed decision is open; "ready" was misleading.
- **Applied in:** `docs/STATUS.md`.

## D-005 · 2026-11-27 · Guard hook tightened
- **Decided by:** orchestrator
- **What:** The guard now blocks `git push … HEAD:main` / `:devlop01` refspecs and `+refspec` force pushes. Self-tests were added for both.
- **Why:** Both got past the old check and would let an agent push straight to a protected branch or force-push.
- **Applied in:** `jarvisv2.0/.claude/hooks/guard.mjs`, `guard.test.mjs` (the agent kit is not in git yet; see open decision #14).

## D-004 · 2026-11-27 · No memory writes outside the Codebase
- **Decided by:** orchestrator (from root AGENTS.md)
- **What:** Removed the guard exception that allowed writes to the global `~/.claude/projects/.../memory/` folder. The orchestrator keeps its memory in this folder instead.
- **Why:** Root AGENTS.md forbids any file access outside `C:\Users\ADMIN\Codebase`, with no approval exception.
- **Applied in:** `guard.mjs`, this folder, `jarvisv2.0/CLAUDE.md`.

## D-003 · 2026-11-27 · Plans always live in the repo and are pushed
- **Decided by:** owner
- **What:** `jarvis2.0webapi/docs/` is the single source of truth for plan, status and decisions. Every plan change is committed and pushed on the current feature branch in the same session. `jarvisv2.0/plan/` only holds the dashboard source, which mirrors the repo.
- **Why:** The `plan/` folder had drifted to an older plan (M1–F6) while the repo had v4 (S0–S7).
- **Applied in:** `jarvisv2.0/CLAUDE.md`, `plan/PLAN.md` (now a pointer). **Pending:** refresh `plan/dashboard.html` (published "Jarvis 2.0 Plan" page) to v4.

## D-002 · 2026-11-27 · Open decisions live in one file
- **Decided by:** orchestrator
- **What:** `docs/open-decisions.md` is the only list of owner decisions. The old "Decisions needed" list in `plan/PLAN.md` is retired.
- **Why:** Two lists disagreed.
- **Applied in:** `docs/open-decisions.md`, `plan/PLAN.md`.

## D-001 · 2026-11-27 · Jarvis v1 is read-only reference
- **Decided by:** owner
- **What:** `C:\Users\ADMIN\Codebase\jarvis` is never changed. Code is reused by copying it into v2.0 and adapting it there.
- **Why:** v1 is a separate, running product.
- **Applied in:** `jarvisv2.0/CLAUDE.md`, guard hook (blocks writes and shell paths into v1).

## 2026-12-02 — OpenCode driven by direct runs (rule 16)
- Dispatcher micro-jobs wrote nothing (tokens 0); a direct `opencode run` with a full prompt in its own worktree worked: 5 test files, 304/304 tests, merged locally into the webapp wave branch `feature/jv-mvp` (rule 12, not a PR). Use direct runs for OpenCode work from now on; dispatcher queue left idle.
- The long-running `opencode.exe` is the owner's interactive session, not a runaway; it did the runner merge and contract gaps. Monitored by git activity, not dispatcher status.

## 2026-12-04 — Guard hook closes the push bypass (rule 11)
- `.claude/hooks/guard.mjs` now drops git's global options before the push checks, and also blocks combined -f flags, --mirror and full ref names of protected branches. 11 cases added to `guard.test.mjs`; 75/75 pass.
- Tightening only. Permission allow/ask lists were not changed; that waits for the owner.

## 2026-12-05 — owner: build everything; push, open PRs and merge without asking
- **Owner said:** the permission settings are updated; auto merge, PR and push are allowed; stop asking, complete all application development and report when it is done.
- **Applied:** push, PR and merge need no further prompt. The rule 4 quality conditions stay (clean code review, security review when gated, CI green, milestone PR). Deploy, secrets, paid calls, the sandbox container switch and unlisted packages stay excluded.

## 2026-12-05 — W7 workflow engine (contract: docs/contracts/workflow.md)
- Build mode runs plan, then code, test and review per task, with limits, retry with a growing wait on a busy model, saved state and `POST /runs/{id}/retry`.
- Policy: a file the current run itself wrote counts as Jarvis's own, so fixing it after a failed check or review needs no new approval. The 30-write limit and the web-taint rule still apply.
- A plan with more than one task asks for one tap before any code is written.

## 2026-12-05 — W7 undo
- File snapshots are kept in memory (20 MB, 500 entries); after a restart a change can no longer be undone. Restore refuses a file changed since Jarvis wrote it.
- Security fix found while building it: `POST /runs/{id}/undo` did not check who owned the run. It now does, and demo callers are refused.

## 2026-12-05 — W7 metering, model per role, busy retry
- Every model call is recorded per run and role; `usage` events and `GET /api/v1/usage`. No built-in price list: a guessed price would mislead.
- When live models are busy the router waits 3 s and tries them once more before the offline brain.

## 2026-12-05 — W7 long-term memory and LLM-as-judge
- Notes are saved only after the person approves the exact text (T2), kept per user, in `Jarvis:DataDir` when set.
- Judge with schema-checked scores and 8 calibration answers. `evals/agent --judge-live` was NOT run: a live model call needs the owner's OK (rule 5).

## 2026-12-05 — W7 retrieval service on the standard library
- Built without FastAPI or Postgres: installing the approved Python packages needs a requirements file the owner has agreed to (see lessons). The routes are framework-free so a FastAPI front can call them later.
- Feature-hashing embedder until a learned one is allowed. Workspace text is sent only to a loopback address.
- CI now also runs the runner escape tests and the Python tests, which it did not before.

## 2026-12-05 — W7 review fixes (security-reviewer and code-reviewer)
- No-approval writes now exclude tool-run files (`*.config.*`, `*.setup.*`, `*.workspace.*`, `*rc.*` for known tools, `launchSettings.json` and similar) and anything under `node_modules`.
- A conversation that has read the web or an outside tool keeps asking in later runs; a new chat starts clean.
- NOT applied: marking `fs.read`, `docs.search` and recalled memory as tainted. It would make every "improve this app" request ask for each file, against the owner's wish that building just happens. Remaining risk: text planted in a workspace file can lead to a NEW plain `.js`/`.html` file without a tap; nothing runs it unless something already references it. Owner may choose the stricter rule.
- Build roles use a provider without the offline fallback, so a busy model is retried. CI actions are pinned to commits.

## 2026-12-05 — W7 review round 2: preview files were readable by any website
- `/preview/` has no sign-in and sent `Access-Control-Allow-Origin: *`. Removed; it now sends `Cross-Origin-Resource-Policy: same-origin`. Checked in a real browser: built apps still run in the web app, another origin can neither read nor embed.
- `nodemon.json` joined the files that always ask.
- Open for the deploy review: the local mock environment accepts requests without a token and does not check the Host header (DNS rebinding). Not changed in this wave.

## 2026-12-05 — W7 milestone merged (rule 4)
- API #14 and web #16 merged into `devlop01`. Conditions met: code-reviewer PASS (round 2), security-reviewer PASS (round 3), CI green on the head commit, one milestone PR per repo.
- `main` was left alone: hosting builds from it and deploying is not covered.
- The connection dropped during the first merge call and the three W8 agents stalled; they were relaunched with commit-after-each-step instructions.

## 2026-12-05 — W8: policy rules, local git tools
- Policy engine choices where the contracts are silent or conflict (listed for the owner's review): deleting a whole workspace is denied everywhere (so `pin_second_device` is unimplemented); demo tools are `ask.user` and `plan.create`; `tap` outranks `tap_voice`; domain, program and host-command allow-lists are minimal. The engine is still NOT wired into the API.
- Git tools differ from the contract: `git.commit` is T2 (stricter than T1), commits go to a new `jarvis/` branch, they run in the API, not the runner. Off by default.
- Security gate PASS for the git tools. Low, accepted for now: the approval card shows the message and file names, not the content; a second run could change a file during the approval window. Local commit only. Follow-up: hash files at approval time.

## 2026-12-05 — Policy engine gate: PASS to merge, five things before wiring
The engine is merged but nothing calls it. Before it replaces the current policy:
1. (High) Build every request field (roles, device, view, origin and taint, counters, budget, parent cap) from server state only, with a test that model arguments cannot reach them.
2. (Medium) Count bulk deletes from a saved dry run (count and hash of paths); any folder on disk is bulk. Do not trust `confirmCount`.
3. (Medium) Reserve a child agent's budget from the parent when it is spawned.
4. (Medium) Run every path-like token and `rev:path` in commands through the secret-path patterns.
5. (Low) The runner must pass `test.run` filter as one argument.

## 2026-12-05 — W8 merged; work stops at owner-gated items
- API #15 and web #17 merged into `devlop01`: code review PASS, security PASS (including the narrowed commit secret check), CI green. The first CI run of #15 failed on a CRLF-sensitive test and was fixed.
- `main` is unchanged and nothing is deployed.

## 2026-12-05 — W9 follow-ups
- Local mode answers only to localhost names (`Jarvis:AllowedHosts` adds more). `web.read` falls back to the search feed's summary, labelled as such. `git.commit` approval shows the diff and refuses if anything changed. Policy items 1, 3, 4 done. Linux CI runs the agent, policy and provider suites.
- The owner raised token use by background agents: no new agents or new work beyond W9 without their go-ahead.

## 2026-12-05 — W9 merged (rule 4)
- API #16 merged: code review PASS, security PASS, CI green on the head commit. No new web changes in W9. `main` unchanged, nothing deployed.

## 2026-12-06 — fixes after the owner's screen recording (W11)
- Voice: a failure of the browser's speech engine is reported in words and, when the microphone itself works, the same press continues as a recording sent to the server for transcription. "Listening" stays up until release or a second tap. Checked in real Edge with a spoken test sentence: understood exactly and answered.
- Build mode: a greeting or question is answered directly (planner@2, new prompt version); the build plan is shown but no longer asks by default (`Jarvis:Build:ConfirmPlan`); a busy model is waited for up to about a minute; the checker notices a cut-off page or stylesheet; the planner is told which files exist so a change edits the existing page.
- Approvals: a page Jarvis wrote and the person has not edited since is updated without asking, across chats and restarts (content fingerprints in `.local-data/`, which the local start script now sets).
- Not changed: the free model tiers rate-limit hard; Build makes several calls per step.

## 2026-12-07 React requests
- A request for a React app now builds a real project of ES modules (`index.html`, `src/main.js`, `src/App.js`, `src/components/*.js`, `src/html.js`, `src/styles.css`): React and htm load from esm.sh, so it opens in Preview with nothing to install. `package.json` is never written (the write policy asks about it, and nothing needs it).
- Planner orders files so the page that loads them is written last. New model-free checks: a relative import of a file or name that does not exist, and React used without being imported.
- Review is advisory after the allowed rounds: a build whose files passed every check continues instead of failing on a small model's repeated objection (`review_rejected` no longer ends a build); an unreadable review answer also continues.
