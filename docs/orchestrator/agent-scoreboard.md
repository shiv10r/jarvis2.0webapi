# Agent scoreboard

Updated after every delegated ticket (see `docs/OPENCODE-GUIDELINES.md` section 4). After the pilot batch and again after each wave, Claude reviews the numbers and changes the routing if a tier is too weak or too strong.

| Ticket | Tier | Agent / model | Tries | Result | What review had to fix | Notes |
|---|---|---|---|---|---|---|
| P0-1 sentences | T-QW | Qwen 3B (local) | 2 | FAIL twice (2 of 14 pass) | Claude wrote it (14 pass) | Failed both tries; moved up a tier |
| P0-2 speakable | T-QW | Qwen 3B (local) | 2 | FAIL twice (1 of 21 pass; first runs also hit a repeat-loop abort) | Claude wrote it (21 pass) | Fixed the runner: streaming, repeat limit counts as a failed try |
| P0-3 voice commands | T-QW | Qwen 3B (local) | 2 | FAIL twice (40 of 44 pass) | Claude wrote it (44 pass) | security gate; security review before merge |
| P0-4 stats | T-QW | Qwen 3B (local) | 1 | PASS (11 of 11), 74 s | one line fixed: it rejected non-integer p (99.9), not in the ticket | Extra behaviour caught by review |
| P0-5 redact | T-QW | Qwen 3B (local) | 2 | FAIL twice (8 of 16 pass) | Claude wrote it (16 pass) | security gate (privacy); security review before merge |

## Routing update (27 Nov)

OpenCode is paused (not working in the owner's setup). All five pilot tickets go to Qwen first, in this order: P0-4, P0-1, P0-2, P0-5, P0-3. A ticket that fails twice moves to Claude. The flow is in `docs/OPENCODE-GUIDELINES.md` section 10.

## Reading the table

- **Tries:** builder attempts before it passed review. Two strikes moves a ticket up one tier.
- **Pass rate target:** a tier keeps its work only if at least 70% of its tickets pass review in one or two tries.
