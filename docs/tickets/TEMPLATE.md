# <ID>: <short title>

- **Tier:** T-QW | T-OC | T-Sonnet | T-Opus
- **Security gate:** yes | no
- **Repo / worktree:** `<repo>` / `.worktrees/<repo>-<wave>-<n>`
- **Branch:** `feature/jv-<wave>-<agent>-<n>`
- **Time box:** 30 minutes

## Goal
One sentence.

## Files
- Create or change: exact paths.
- Already in your branch, do not edit: the test files.
- Do not touch: everything else.

## Signature and types
```ts
// exact exports
```

## Rules
Numbered, exact, in the order to apply them. Name every edge case and error behaviour.

## Examples
Input → output pairs beyond the test file, if useful.

## Constraints
Size limit, no imports, syntax limits, anything the builder must not do.

## Acceptance
Run from the worktree root:
```
<command>
```
Expected: `<N> pass, 0 fail`.

## Out of scope
What not to add.

## Report (write `REPORT.md` in the worktree root, do not commit it)
```
Ticket / branch / last commit:
Acceptance command and result:
Files changed:
Choices I made that the ticket did not cover:
Questions or anything that looked wrong (tests, rules):
What I did not do and why:
```
