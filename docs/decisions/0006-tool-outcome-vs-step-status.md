# 0006: Tool outcome versus step status

Date: 2026-12-02. Status: accepted (architect; backfills the W0 contract review). Extends [0003](0003-tool-risk-tiers.md); the wire shape is in [agent-events.md](../contracts/agent-events.md).

## Context

A tool can run and still report a failure: a test suite exits 1, and that is data the agent must read. Using one `ok` for the card colour, the plan step status and the tool result envelope made the runner, the API and the web disagree about what a failure means.

## Decision

- `tool.call` `completed.ok` is the card colour: `true` only when the tool ran without a tool error and `exitCode` is `0`; a nonzero exit code gives `ok:false`. Tools without a process report `exitCode` 0 on success and 1 on a tool error.
- The tool result envelope `ok` (tools contract, RunnerHub `Completed.ok`) means "the tool ran"; a nonzero exit code is data there. The API computes `completed.ok = result.ok && exitCode == 0`.
- Step status follows the tool result envelope, not the card: tool ran (any exit code) → step `succeeded`; tool error → step `failed` with `error.code` `timeout`, `policy_denied`, `runner_offline` or `tool_failed`.
- A policy deny before running → step `failed` with `error.code: "policy_denied"`; the run continues and may still end `succeeded`. The run ends `failed` with `reason: "policy_denied"` only when the agent stops because nothing useful is left.
- A cancel → step `skipped` (the cancelled ending in the events contract).

## Alternatives

- One `ok` everywhere: simple, but a failing test suite would paint the card red and fail the step, so the agent could not read the failure and decide.
- Step status from the exit code: the same problem; a test failure is data, not a broken tool.

## Consequences

The API maps the runner envelope to the event; the web card and the plan step can differ. The agent gets the exit code as data. Covered by the contract examples and the event tests.
