# Improvement log (newest first)

## Round 6 · 2026-12-02 · the owner wanted an end-to-end product, like a real project in VS Code

**Owner's words:** "nothing is visible, no button, the other tabs are frozen, I just see files with a green mark, I can't see the code, not like a real project in VS Code. Why did you not test it, I told you to use Playwright?"

**Honest answer:** I did run Playwright, but on prompts I wrote myself, in a fresh chat and a clean folder. The owner's real use is different (loose requests like "get me react dashboard", files that already exist, then "I can't see the file"). My tests passed while the real use failed. Rule from now on: **the end-to-end test replays the owner's own sessions** (`scripts/ui-replay.mjs`), and a feature is not done until that replay passes.

| What the owner saw | Cause | Fix |
|---|---|---|
| The model said "open index.html in the left-hand file list, use the toolbar Preview button" | It invented an editor; the person is in a web page | Prompt: never mention toolbars, file panels or an IDE; say the green Open button opens the app and the Project button shows files and code |
| No Open button | The run only rewrote app.js and README.md; the button needed a written .html file | A written script or stylesheet now offers the page in its folder |
| Only file names with green ticks, no code | There was no way to see files or code | New **Project page**: file tree on the left, numbered code in the middle, the running app on the right (tabs on a phone); a "See the files and code" button after every build; read-only API `GET /api/v1/workspace/files` and `/file` through the same path jail as the tools (tested: secrets, hidden folders, escapes, binary, big files) |
| Code, Build, Owner tabs did nothing | Those modes are not built | Removed from the header until they exist |
| Replay found: Project page stuck empty with Refresh disabled | My bug: the run screen announced "files changed" on every re-render, so the Project page restarted loading forever | Told once per run through a ref; a stale load can no longer cancel the newest one; tested |
| Replay stopped: "The model is not available right now" | The free model quota ran out after many test runs today; the screen said so plainly with Retry | Not a code bug. Tests are spaced out; the replay is re-run when the quota is back |

**Still open:** overwriting a file made in an earlier conversation still asks for approval (the replay showed two approval cards for "get me react dashboard" because an index.html from a previous chat existed).

## Round 5 · 2026-12-02 · owner opened a built app: blank page

| What broke | Why | Fix | Status |
|---|---|---|---|
| Every built app showed a blank page (owner screenshot: "nothing here") | My own security fix for the preview page (a sandbox without `allow-same-origin`) blocks `localStorage`, and the apps Jarvis builds use `localStorage`, so React crashed on load. The last test round ran BEFORE that fix, so my tests never saw it | Preview policy now allows same-origin storage; still no calls to the API or other servers (connect-src), scripts only from itself and esm.sh, no forms, no popups, no top navigation | fixed; live loop (dashboard, todo, memory) passes with real clicks |
| Todo app crashed again with React error 62 although the prompt forbids string styles | A language model forgets a rule now and then | The write tool now says so at once: a `.js` file that sets `style="..."` gets a WARNING line in the write result, and the model rewrites the file in the same turn (tested) | fixed |
| A dashboard was only a counter ("Simple React Dashboard") | The prompt did not ask for a finished-looking app | Prompt: clear title, realistic sample data, responsive layout, stat cards, a simple chart and a table for dashboards, a form builder with add, rename, reorder, remove and live preview | in place; UI polish is the next phase |

| The voice was robotic again (owner, 2026-12-02) | Browsers fill in their voice list late: the first call to getVoices() is often empty, so the first answer was spoken with the default voice. Also, Chrome has only the Google and old Microsoft voices; the natural free ones ("Online (Natural)") are in Microsoft Edge | The voice list is kept up to date from the voiceschanged event, one short wait if it is still empty, and Settings now shows which voice is in use (3 tests; they were first missing from the test list, which is fixed) | fixed; use Edge for the best free voice |
| Live UI test (a visible browser driving the real screen), 7 of 8 steps passed | chat, news, build, open the built app and use it, feedback all pass. FAIL: "add a dark mode toggle to the same app" added the dark colours to index.html but no toggle button in app.js, and said it was done | open: the model claims a change it did not fully make. Idea: after a follow-up edit, re-read the file and check the claim | open |

**Security review of the web tools (one High, four Medium), all fixed and tested:** a web page could have made Jarvis write files silently, so once a request has read the web every write asks again; automatic writes are limited to plain web and text files (no package or build files, tests, scripts or dot-folders); one time limit covers the whole web call; the connect-time address guard has its own tests and error mapping; searches must be a short topic and are shown in the result.

**Lesson:** after ANY change to what generated apps run inside (a policy, a sandbox, a header), run the live loop again before saying it works.

## Round 4 part 1 · 2026-12-02 · web research and the feedback tracker

| What | Result |
|---|---|
| "Did that work?" bar on the screen; every loop task is also recorded as good or bad with the failed rules as the note | built, tested (140 component tests, 31 API tests) |
| Read-only web research (`web.search`, `web.read`), 11 unit tests with a fake network | pass |
| Live news task, first try with GDELT | FAIL: the model said the search timed out. GDELT answered in 16 s, my limit was 12 s. The model told the truth, which is the honesty rule working |
| Switched the news source to Bing News RSS (0.5 s, direct publisher links inside each item) | live news task passes: real headlines with sources, no approval, no files |
| `web.read` of full articles | often fails (news sites block bots or need scripts); headlines are enough for a good answer. Logged as open |

**Security:** the web tools can only read: https, public addresses (checked again at connect time), only links the search returned, no downloads, no cookies, 8 calls per run. A security review is running; nothing merges until it is clean.

## Round 3 · 2026-12-01 · all five tasks, with pauses between them · 19 of 20 checks passed

**Result:** dashboard, todo, memory, list and chat all pass. The one failing check was too strict (a fresh dashboard shows one button, not two); the rule is now "at least one control" and the button is clicked and shown to work.

| What was checked | Result |
|---|---|
| Dashboard: real files, page loads with no script errors, "New Form" button opens a builder | pass |
| Todo: add "buy milk", reload, still there | pass |
| Memory: "add dark mode to the same app" edits the same folder, no new approval | pass (0 approvals) |
| New files need no approval card | pass |
| Plain chat and workspace question | pass, spoken text short, no code read aloud |

## Round 2 · 2026-12-01 · after the first fixes · 3 failures of 20

| # | What broke | Why | Fix |
|---|---|---|---|
| 1 | Todo/dashboard looked blank to the test | The test demanded 40+ characters on screen; the real pages were fine (a title and an Add button) | The test now uses the page: type a task, click Add, reload, check it is remembered |
| 2 | A page crashed with `does not provide an export named 'default'` | The model wrote `import App from './app.js'` but app.js had no default export | Prompt: index.html holds only the root div and one module script; app.js does everything, no imports between its own files |
| 3 | One task answered with an empty reply and counted as success | The model returned nothing (free-tier limit) and the loop called that "done" | An empty answer is now a clear failure: "The model returned no answer. Please try again in a moment" |
| 4 | The model said it had created the todo app but wrote no files | A failed `fs.list` on a folder that did not exist yet confused it, then it claimed success | `fs.list` on a missing folder now says "that is fine, fs.write creates it"; prompt: never claim a write that did not succeed |

## Owner feedback · 2026-12-01 (not test failures, real use)

| Owner said | Cause | Fix |
|---|---|---|
| "Why did it ask for approval to create a React app? It should just create it and show me." | Every fs.write was an approval (tier T2) | A NEW file inside the workspace needs no approval (30 per run); so does editing a file Jarvis made earlier in the same conversation. Overwriting anything else, and every other tool, still asks |
| "I could not see the preview" | The screen had no way to open what was built | "Your app is ready" button for each built page (opens `/preview/...`, local only) |
| "It forgot the dashboard we were talking about in the same chat" | The remembered answer was only the short text; it did not say which files were built | The remembered answer now lists the files written that turn, and the prompt says to list and read them and change them, not start over |
| "Lots of command windows launched" | The launcher opened two visible windows on every start | The launcher runs hidden, writes `run-local.log` and `run-local-web.log`, stops any old copy first, and `stop-local.ps1` stops it |

## Round 1 · 2026-12-01 · first real tasks against the live free-tier model

**Setup:** local API with `GROQ_API_KEY` and `GEMINI_API_KEY`, prompt `agent.system@3`, four tasks (dashboard, todo app, list workspace, plain chat). 7 checks failed out of 20.

| # | What broke | Why | Fix | Status |
|---|---|---|---|---|
| 1 | "Create a React dashboard for forms" ended with `step_limit` and no files besides one index.html | The loop allowed only 6 steps; the model spent them on `fs.list`, `fs.read` and writing `index.html` twice | Step limit 6 to 14; prompt says write each file once, index.html then app.js, never read a file back | fixed, to re-test in round 2 |
| 2 | The todo page showed a blank screen: `Minified React error #62` | The model wrote `style="..."` as a string inside an htm template; React rejects it | Prompt tells it to use className plus a `<style>` block, or `style=${{...}}` objects | fixed, to re-test |
| 3 | Plain chat "Hi Jarvis" got "I'm running without a model key" | Not a missing key: Groq answered 429 (free-tier rate limit) and Gemini 503, so the offline brain answered, and its text wrongly blamed a missing key | (a) up to 3 Groq models in a row, each with its own free limit; (b) the fallback now says the models are busy or at their free limit, not "no key" | fixed, to re-test |
| 4 | Earlier (before round 1): Jarvis never used the real model at all | Groq retired `llama-3.3-70b-versatile` and Gemini retired `gemini-2.0-flash`, both answered 404, and the failure was swallowed | Models are discovered from each provider's list; failures are logged with the reason; start-up logs which models are visible | fixed and tested live |
| 5 | The model read code and file lists aloud | The spoken text was the whole answer with only the markup characters removed | `SpokenText.For`: code blocks, tables and long lists become "The details are on the screen"; long answers are cut at a sentence | fixed, unit tested |
| 6 | Nothing the model built could be seen | No way to open generated files | Local-only `/preview/{path}` serves workspace files with its own CSP (scripts from itself and esm.sh, no calls to the API); 404 outside local mode | fixed, tested |
| 7 | The natural voice never worked | Groq retired `playai-tts`; its replacement (Orpheus) is paid and needs terms accepted | Server voice is off by default; the browser picks its most natural voice (free); ElevenLabs free plan is optional | fixed; owner choice |

**Lesson:** a silent fallback hides real failures. Every fallback now says why in the log.
