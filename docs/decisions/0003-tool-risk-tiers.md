# 0003: Risk tiers for every agent tool

Date: 2026-11-27. Status: accepted.

## Context
Jarvis runs commands and writes code from voice. A misheard command or a prompt-injected document must not cause damage.

## Decision
Every tool declares a tier in its JSON schema:
- T0 read: automatic.
- T1 write inside the sandbox: automatic, with a snapshot per step for undo.
- T2 side effects (installs in the sandbox, network, servers, git push): needs voice "confirm" plus an on-screen card.
- T3 host access (outside the sandbox, settings, credentials): blocked; the owner's PIN on the desktop allows one action.

Tool output and retrieved text are treated as data, never instructions. Every call is audited. "Jarvis, stop" cancels a run.

## Consequences
Some tasks need an extra confirmation. The sandbox escape suite and the security-reviewer gate check this on every change to tools, runner or sandbox.
