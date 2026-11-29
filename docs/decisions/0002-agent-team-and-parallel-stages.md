# 0002: Agent team with contract-first parallel stages

Date: 2026-11-27. Status: accepted.

## Context
The owner wants the product built in days, not weeks, using several AI agents at once, with Opus orchestrating, Sonnet building and reviewing, Haiku on docs and local Qwen for small tickets.

## Decision
- Eleven sub-agents in `jarvisv2.0/.claude/agents/`, each with a model and owned folders.
- Each stage starts with the architect (contracts, folder ownership) and the task-manager (tickets, streams). Developers then run in parallel, each in its own git worktree and branch.
- Every stream passes a verify loop (build, tests, code-reviewer, security-reviewer when gated) of up to 3 rounds before the orchestrator merges it locally.
- One PR per repo at the MVP and at the full product. Merge and deploy only on the owner's word.

## Alternatives
One agent working serially (too slow); parallel agents without contracts (merge conflicts and mismatched APIs).

## Consequences
Contracts are the bottleneck: a wrong contract stalls several agents, so developers stop and report instead of changing contracts.
