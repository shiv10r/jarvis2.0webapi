# 0001: Two repos, separate from Jarvis v1

Date: 2026-11-27. Status: accepted.

## Context
Jarvis 2.0 reuses ideas and code from Jarvis v1, but it is a different product. The owner requires that the two never share paths.

## Decision
- Jarvis 2.0 lives in `C:\Users\ADMIN\Codebase\jarvisv2.0` with two repos: `jarvisv2.0webapp` (React) and `jarvis2.0webapi` (.NET API, agent core, runner, Python RAG service, evals). Product docs live in `jarvis2.0webapi/docs`.
- v1 (`C:\Users\ADMIN\Codebase\jarvis`) is read-only reference. Reuse means copying and adapting code into v2 with the source noted in the commit.
- Both products open together through `C:\Users\ADMIN\Codebase\jarvis-products.code-workspace`, which holds no code.

## Consequences
No build-time or run-time link to v1. A v1 bug fix does not flow to v2 automatically; that is accepted.
