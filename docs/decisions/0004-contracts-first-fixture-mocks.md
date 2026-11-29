# 0004: Contracts first, with fixture-replay mocks

Date: 2026-11-28. Status: proposed (architect, W0).

## Context
Wave W1 runs up to 7 lanes at once (API, agent core, runner, two web lanes, QA, voice spike). Lanes must not wait for each other, and checks may never spend paid tokens (rule 5). Only already-listed packages may be used.

## Decision
- One event envelope (`v`, `type`, `runId`, `seq`, `ts`, `data`) for every AgentHub event, sent through a single client method `event`. `seq` per run allows replay, reconnect gap-fill and run replay from the same stream.
- Contracts live as Markdown in `docs/contracts/`; C# records in `src/Jarvis.Contracts/` and TS types in the web `src/lib/contracts/` are written from them. Fixtures in `fixtures/` are the shared test data.
- A standalone mock server (`src/Jarvis.MockServer/`, ASP.NET Core + SignalR from the shared framework, no NuGet) replays scenario fixtures. The real API also runs in `JARVIS_ENV=mock`.
- A mock model provider behind the normal provider interface returns recorded responses and fails with `mock_fixture_missing` instead of ever calling a live model.
- Contract tests in both repos deserialize every fixture strictly, so a contract change fails CI until types and fixtures move together.

## Alternatives
- OpenAPI/AsyncAPI generators or a Node mock library (WireMock, MSW, json-server): new packages, not approved.
- Each lane writes its own mocks: drift and mismatched shapes at W2 integration.
- Separate events per method name on the hub: harder to replay and order.

## Consequences
The first hour of W1 is spent on records, types and fixtures before features. Contract changes are slower (architect → L1 → L6), which is intended. Fixtures are synced into the web repo by a script with a hash check.
