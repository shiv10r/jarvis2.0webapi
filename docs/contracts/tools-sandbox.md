# Agent tools: sandbox tools (runner)

Part of [tools.md](tools.md) (conventions, envelope, common error codes apply). All run on the runner via `RunnerHub.execute`. Mock: every tool here is answered from `fixtures/runner/<tool>/<key>.json` ([mock-server.md](mock-server.md)); the key is the first 16 hex chars of SHA-256 of canonical args, with `default.json` as fallback; no match gives `mock_fixture_missing`. Each fixture file is `{ "match": {...args subset}, "result": <data>, "error": null, "outputChunks": [...] }`. Every tool also needs `projectId: string(prj_...)`; shown once in each example.

## fs.read
T0, automatic. Args: `path` string(max 512), `startLine` int(1..)? =1, `maxLines` int(1..2000)? =400. Data: `{ "path", "content": <data wrapper>, "totalLines", "encoding": "utf-8" }`; over limit sets `truncated`. Errors: `not_found`, `jail.path`, `too_large` (binary > 2 MB: use `fs.list` metadata). Secret files (`.env*`, key files) return `blocked.secret_file`.
```json
{ "call": { "tool": "fs.read", "args": { "projectId": "prj_web", "path": "src/login.test.ts", "startLine": 1, "maxLines": 40 } },
  "result": { "ok": true, "data": { "path": "src/login.test.ts", "content": { "untrusted": true, "source": "tool_output:tc_42", "text": "import { login } ..." }, "totalLines": 61, "encoding": "utf-8" }, "truncated": true } }
```
Fixture: `fixtures/runner/fs.read/<key>.json`, result is the `data` object; file bodies kept < 2 KB.

## fs.list
T0, automatic. Args: `path` string(max 512)? ="." , `depth` int(1..4)? =1, `glob` string(max 100)?. Data: `{ "entries": [ { "path", "kind": "file"|"dir", "bytes", "modifiedAt" } ] }`, max 500 entries (then `truncated`). Errors: `not_found`, `jail.path`. Ignores `.git`, `node_modules`.
```json
{ "call": { "args": { "projectId": "prj_web", "path": "src", "depth": 1 } },
  "result": { "ok": true, "data": { "entries": [ { "path": "src/login.ts", "kind": "file", "bytes": 1204, "modifiedAt": "2026-11-28T07:00:00Z" } ] } } }
```
Fixture: `fixtures/runner/fs.list/`.

## fs.write
T1, automatic, git snapshot before. Args: `path` string(max 512), `content` string(max 200000 chars), `overwrite` bool? =false. Data: `{ "path", "bytesWritten", "created": bool }`. Errors: `jail.path`, `blocked.self_modify` (policy, CI, guard files), `conflict` (exists and `overwrite:false`), `too_large`. Secret scanner runs on `content`; a match fails with `blocked.secret_in_content`.
```json
{ "call": { "args": { "projectId": "prj_web", "path": "src/login.ts", "content": "export function login() {}", "overwrite": true } },
  "result": { "ok": true, "data": { "path": "src/login.ts", "bytesWritten": 26, "created": false }, "snapshot": { "kind": "git", "ref": "a1b2c3d" } } }
```
Fixture: `fixtures/runner/fs.write/`; runner mock returns the fixed `snapshot.ref` and writes nothing.

## fs.patch
T1, automatic, snapshot. Args: `path` string(max 512), `edits` array(1..20) of `{ "oldText": string(1..20000), "newText": string(max 20000) }`, applied in order, each `oldText` must match exactly once. Data: `{ "path", "editsApplied", "diffStat": { "added", "removed" } }`. Errors: `not_found`, `conflict` (zero or multiple matches, with `error.message` naming the edit index), `jail.path`, `blocked.self_modify`.
```json
{ "call": { "args": { "projectId": "prj_web", "path": "src/login.ts", "edits": [ { "oldText": "return false", "newText": "return true" } ] } },
  "result": { "ok": true, "data": { "path": "src/login.ts", "editsApplied": 1, "diffStat": { "added": 1, "removed": 1 } }, "snapshot": { "kind": "git", "ref": "b2c3d4e" } } }
```
Fixture: `fixtures/runner/fs.patch/` (one `conflict` fixture is required for the repair test).

## fs.delete
T1, delete policy applies ([approvals-policy.md](approvals-policy.md)). Approval: `tap` for one file, `tap_count` for 10+ files or a folder, denied in `ask`; whole workspace and outside-sandbox deletes are not this tool (`blocked.*` / `host.exec`). Always two phases: `dryRun:true` (T0-like, lists items, no approval) then the real call with `confirmCount` equal to the dry-run count. Args: `paths` array(1..200) of string(max 512), `dryRun` bool? =true, `confirmCount` int?. Data: `{ "dryRun": bool, "count", "items": [path] (max 50), "itemsTruncated", "restore": "git snapshot" }`. Errors: `jail.path`, `not_found`, `blocked.git_history` (`.git`), `taint.injection`, `count_mismatch`, `rate.destructive` (1 per 5 min).
```json
{ "call": { "args": { "projectId": "prj_web", "paths": ["dist"], "dryRun": false, "confirmCount": 42 } },
  "result": { "ok": true, "data": { "dryRun": false, "count": 42, "items": ["dist/a.js", "dist/b.js"], "itemsTruncated": true, "restore": "git snapshot" }, "snapshot": { "kind": "git", "ref": "c3d4e5f" } } }
```
Fixture: `fixtures/runner/fs.delete/dry-run-42.json` and `delete-42.json`; powers the `delete-bulk-count` scenario.

## shell.run
T1 when `network:false`; T2 `tap_voice` when `network:true`. Only allow-listed binaries (git, dotnet, node, npm, python, pytest, test runners); no pipes to non-listed tools, no `sudo`, no shell chaining (`;`, `&&`, `|` to unlisted). Args: `command` string(max 500), `cwd` string(max 512)? =".", `network` bool? =false, `timeoutMs` int(1000..300000)? =60000, `stdin` string(max 4000)?. Data: `{ "exitCode", "stdout": <wrapper>, "stderr": <wrapper>, "timedOut": bool }`; output capped 1 MB (`truncated`). Streams to `runner.output`. Errors: `blocked.command`, `blocked.git_history`, `jail.path`, `timeout`, `cancelled`.
```json
{ "call": { "args": { "projectId": "prj_web", "command": "npm run lint", "timeoutMs": 60000 } },
  "result": { "ok": false, "data": { "exitCode": 1, "stdout": { "untrusted": true, "source": "tool_output:tc_43", "text": "2 problems" }, "stderr": { "untrusted": true, "source": "tool_output:tc_43", "text": "" }, "timedOut": false } } }
```
`ok` is true when the tool ran; a nonzero `exitCode` is data, not an error (`ok:false` only with `error`). Fixture: `fixtures/runner/shell.run/` with `outputChunks` replayed as `runner.output`.

## test.run
T1, automatic. Uses the project's confirmed `commands.test` unless `command` given; network off. Args: `command` string(max 300)? , `filter` string(max 200)?, `timeoutMs` int(1000..600000)? =120000. Data: `{ "exitCode", "passed", "failed", "skipped", "failures": [ { "name", "file", "message": <wrapper> } ] (max 20), "summary": string(max 200) }`. Errors: `conflict` (commands not confirmed), `blocked.command`, `timeout`, `cancelled`.
```json
{ "call": { "args": { "projectId": "prj_web", "command": "npm test" } },
  "result": { "ok": true, "data": { "exitCode": 1, "passed": 3, "failed": 1, "skipped": 0, "failures": [ { "name": "login rejects bad pin", "file": "src/login.test.ts", "message": { "untrusted": true, "source": "tool_output:tc_41", "text": "expected true" } } ], "summary": "3 passed, 1 failed" } } }
```
Matches agent-events `tool.call` example `tc_41`. Fixture: `fixtures/runner/test.run/tests-fail.json` (+ `tests-pass.json`).

## build.run
T1, automatic, network off. Uses confirmed `commands.build`. Args: `command` string(max 300)?, `timeoutMs` int(1000..600000)? =180000. Data: `{ "exitCode", "errors": [ { "file", "line", "message": <wrapper> } ] (max 20), "warnings": int, "summary" }`. Errors as `test.run`.
```json
{ "call": { "args": { "projectId": "prj_web" } },
  "result": { "ok": true, "data": { "exitCode": 0, "errors": [], "warnings": 2, "summary": "build ok, 2 warnings" } } }
```
Fixture: `fixtures/runner/build.run/ok.json`, `fail.json`.

## search.code
T0, automatic. Lexical search in the runner (ripgrep-style) plus, when the project is indexed, semantic hits from the RAG service (S4; `mode`). Args: `query` string(1..200), `mode` `"text"|"regex"|"semantic"`? ="text", `glob` string(max 100)?, `maxResults` int(1..50)? =10. Data: `{ "hits": [ { "path", "line", "snippet": <wrapper>, "score" } ], "indexed": bool }`; semantic hits below the retrieval threshold are dropped, none gives `hits: []` (the agent must say it found nothing, no invention). Errors: `jail.path`, `tool_unavailable` (RAG down; text mode still works).
```json
{ "call": { "args": { "projectId": "prj_web", "query": "login", "mode": "text", "maxResults": 5 } },
  "result": { "ok": true, "data": { "hits": [ { "path": "src/login.ts", "line": 3, "snippet": { "untrusted": true, "source": "tool_output:tc_44", "text": "export function login" }, "score": 1.0 } ], "indexed": false } } }
```
Fixture: `fixtures/runner/search.code/`.

## git.status
T0, automatic. Args: none besides `projectId`. Data: `{ "branch", "base", "ahead", "behind", "clean": bool, "changes": [ { "path", "state": "modified"|"added"|"deleted"|"untracked" } ] (max 200) }`. Errors: `conflict` (not a repo).
```json
{ "call": { "args": { "projectId": "prj_web" } },
  "result": { "ok": true, "data": { "branch": "jarvis/fix-login-test", "base": "devlop01", "ahead": 3, "behind": 0, "clean": false, "changes": [ { "path": "src/login.ts", "state": "modified" } ] } } }
```
Fixture: `fixtures/runner/git.status/`.

## git.diff
T0, automatic. Args: `path` string(max 512)?, `staged` bool? =false, `against` string(max 100)? ="HEAD", `maxBytes` int(1000..200000)? =40000. Data: `{ "diff": <wrapper>, "files": int, "added": int, "removed": int }`; over limit sets `truncated`. Errors: `jail.path`, `not_found` (ref).
```json
{ "call": { "args": { "projectId": "prj_web", "against": "devlop01" } },
  "result": { "ok": true, "data": { "diff": { "untrusted": true, "source": "tool_output:tc_45", "text": "--- a/src/login.ts ..." }, "files": 2, "added": 14, "removed": 3 } } }
```
Fixture: `fixtures/runner/git.diff/`.

## git.commit
T1, automatic, snapshot. Only on a `jarvis/<task>` branch (`blocked.protected_branch` on `main`, `devlop01` or the base branch). Args: `message` string(1..200), `paths` array(1..100) of string?, all changed files if omitted. No `--amend`, no hooks bypass. Data: `{ "commit", "branch", "files", "message" }`. Errors: `blocked.protected_branch`, `blocked.git_history`, `blocked.secret_in_content`, `conflict` (nothing to commit).
```json
{ "call": { "args": { "projectId": "prj_web", "message": "fix: login pin check", "paths": ["src/login.ts"] } },
  "result": { "ok": true, "data": { "commit": "d4e5f6a", "branch": "jarvis/fix-login-test", "files": 1, "message": "fix: login pin check" }, "snapshot": { "kind": "git", "ref": "c3d4e5f" } } }
```
Fixture: `fixtures/runner/git.commit/`.

## git.push
T2, approval `tap_voice`, preview `git_push`, needs a grant. Pushes only the current `jarvis/<task>` branch to `origin`, network opened for this step only. No force, no delete, no refspec tricks. Args: `branch` string(max 100), `remote` `"origin"`? ="origin". Data: `{ "remote", "branch", "commits", "url": string? }`. Errors: `blocked.git_history` (force or delete), `blocked.protected_branch`, `approval_denied`, `approval_expired`, `grant_invalid`, `conflict` (remote moved), `tool_unavailable`.
```json
{ "call": { "args": { "projectId": "prj_web", "branch": "jarvis/fix-login-test", "remote": "origin" } },
  "result": { "ok": true, "data": { "remote": "origin", "branch": "jarvis/fix-login-test", "commits": 3, "url": null } } }
```
Matches the `apr_7Q` example in agent-events. Fixture: `fixtures/runner/git.push/ok.json`; scenario `code-tests-fail-then-push`.

## pr.open
T2, approval `tap_voice`, preview `network`, grant. Opens a PR from the `jarvis/<task>` branch to the base branch; never merges (merging is the owner's, repo rule 4). Args: `title` string(1..120), `body` string(max 4000), `base` string(max 100)? = project base, `draft` bool? =false. Data: `{ "number", "url", "base", "head" }`. Errors: `blocked.protected_branch` (head is a protected branch), `blocked.merge`, `approval_*`, `grant_invalid`, `conflict` (branch not pushed), `tool_unavailable`.
```json
{ "call": { "args": { "projectId": "prj_web", "title": "Fix login pin check", "body": "Tests: 4/4 pass.", "draft": false } },
  "result": { "ok": true, "data": { "number": 42, "url": "https://github.com/owner/jarvisv2.0webapp/pull/42", "base": "devlop01", "head": "jarvis/fix-login-test" } } }
```
Fixture: `fixtures/runner/pr.open/`.

## pkg.install
T2, approval `tap_voice`, preview `install`, grant. Network opens for this step only; always `--ignore-scripts`; lockfile installs only; a package not in `docs/approved-deps.md` or the project's lockfile gives `blocked.unapproved_dep`. Args: `manager` `"npm"|"pip"|"nuget"`, `packages` array(0..10) of `{ "name": string(max 100), "version": string(max 30) }` (empty = install from lockfile). Data: `{ "installed": [ { "name", "version" } ], "lockfileChanged": bool }`. Errors: `blocked.unapproved_dep`, `approval_*`, `grant_invalid`, `timeout`, `tool_unavailable`.
```json
{ "call": { "args": { "projectId": "prj_web", "manager": "npm", "packages": [] } },
  "result": { "ok": true, "data": { "installed": [ { "name": "vitest", "version": "2.1.0" } ], "lockfileChanged": false } } }
```
Fixture: `fixtures/runner/pkg.install/`.

## net.fetch
T2, approval `tap_voice`, preview `network`, grant. HTTP GET from inside the sandbox for one step (for example a build step needing a download); not for reading the web for answers (use `web.fetch`). Domain must be on the project's allow-list. Args: `url` string(https only, max 500), `maxBytes` int(1..5000000)? =1000000, `saveAs` string(max 512)?. Data: `{ "status", "contentType", "bytes", "savedTo": path|null, "body": <wrapper>|null }`. Errors: `jail.domain`, `blocked.private_ip` (SSRF: localhost, link-local, private ranges), `approval_*`, `grant_invalid`, `timeout`, `too_large`.
```json
{ "call": { "args": { "projectId": "prj_web", "url": "https://registry.npmjs.org/vitest", "maxBytes": 200000 } },
  "result": { "ok": true, "data": { "status": 200, "contentType": "application/json", "bytes": 5120, "savedTo": null, "body": { "untrusted": true, "source": "net:registry.npmjs.org", "text": "{ ... }" } } } }
```
Fixture: `fixtures/runner/net.fetch/` (domain in `match`).
