# Workflow engine contract (v1)

A run in `build` mode goes through a fixed state machine: **plan → (code → test → review) per task → done**. It uses the existing events in [agent-events.md](agent-events.md): `plan.proposed`, `plan.step.updated`, `tool.call`, `approval.requested`, `reply.final`, `usage`.

## Roles

| Role | Gets tools | Output |
|---|---|---|
| planner | none | JSON `{"summary": string, "tasks": [{"title", "detail", "files": [string]}]}`, 1 to 8 tasks |
| coder | the normal tools under the normal policy | files in the workspace |
| tester | none, no model | deterministic checks on the task's files; a list of problems |
| reviewer | none (is given the file contents as data) | JSON `{"approved": bool, "issues": [string]}` |

## Rules

- Model JSON is schema checked. Bad JSON gets one repair attempt, then the run fails with `invalid_json`.
- A plan with more than one task asks the person to approve it (tap) before any code step only when `Jarvis:Build:ConfirmPlan` is true (default: off; the plan is still shown). A message that is not a request to build (a greeting, a question) gets a direct `reply` and an empty task list: nothing is planned, written or asked.
- Coder attempts per task: 3. Failed checks are fed back to the coder.
- Review rounds per task: 2. A second rejection fails the run and lists the issues.
- Total steps per run: 60.
- A transient model error (`provider_unavailable`, `timeout`) is retried with a growing wait (5, 10, 20, 30 seconds: free tiers limit by the minute), 5 tries in all.
- State is saved after every transition. Loading a saved state continues at the first unfinished phase; a step left `running` is marked failed with `interrupted`.
- The planner, reviewer and file contents are untrusted data. None of them can change a policy verdict.
- Every model call records provider, model, tokens, latency and cost estimate per role (`usage`).

## Step ids and statuses

Inside the engine and its saved state: `step_<n>` in order of creation, with the statuses of `StepStateMachine`. On the wire there is one step per plan task (`task_<n>`, see [agent-events.md](agent-events.md)): `running`, then `succeeded`, `failed` or `skipped` (stopped).

## Continuing

A failed or stopped run can be continued once, by someone who can see it; after a restart, by the owner who started it. Continuing counts against the run rate limit.
