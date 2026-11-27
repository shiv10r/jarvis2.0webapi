# Agent scoreboard

Updated after every delegated ticket (see `docs/OPENCODE-GUIDELINES.md` section 4). After the pilot batch and again after each wave, Claude reviews the numbers and changes the routing if a tier is too weak or too strong.

| Ticket | Tier | Agent / model | Tries | Result | What review had to fix | Notes |
|---|---|---|---|---|---|---|
| P0-1 sentences | T-QW | not run yet | 0 | assigned | | Qwen-sized; runs on OpenCode until Ollama is allowed |
| P0-2 speakable | T-OC | not run yet | 0 | assigned | | |
| P0-3 voice commands | T-OC | not run yet | 0 | assigned | | security gate |
| P0-4 stats | T-QW | not run yet | 0 | assigned | | Qwen-sized; runs on OpenCode until Ollama is allowed |
| P0-5 redact | T-OC | not run yet | 0 | assigned | | security gate (privacy) |

## Routing update (27 Nov)

OpenCode is paused (not working in the owner's setup). All five pilot tickets go to Qwen first, in this order: P0-4, P0-1, P0-2, P0-5, P0-3. A ticket that fails twice moves to Claude. The flow is in `docs/OPENCODE-GUIDELINES.md` section 10.

## Reading the table

- **Tries:** builder attempts before it passed review. Two strikes moves a ticket up one tier.
- **Pass rate target:** a tier keeps its work only if at least 70% of its tickets pass review in one or two tries.
