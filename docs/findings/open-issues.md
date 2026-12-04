# Open issues (read this first)

Updated after every test round. Remove a line when it is fixed and tested.

**Biggest gaps against the original plan** (full list in [plan-vs-reality.md](plan-vs-reality.md)): no workflow engine, no undo, runner not wired, no RAG (no Python service, no embeddings, no vector database), no Postgres, no Docker sandbox, no LLM-as-judge or RAG eval, no pull-request tool. 6 of the 14 FDE topics are not built.

- [ ] Web research: search works live (Bing News RSS, real headlines with sources). `web.read` of full article pages often fails (news sites block bots or need scripts); the security review of the web tools is pending.
- [ ] The end-to-end replay of the owner's sessions (`scripts/ui-replay.mjs`) has not passed yet: the free model quota ran out during the last run. Re-run it when the quota is back.
- [ ] Files from an earlier conversation still ask before being overwritten (two approval cards for "get me react dashboard").
- [ ] UI polish: the built apps and the Jarvis screens are functional but plain. Next, now that the functions pass.
- [ ] The free tiers rate-limit when many requests come quickly; Jarvis falls back across 3 Groq models and Gemini, then says "busy" honestly. A retry-with-wait on 429 is not built.
- [ ] Natural server voice stays off (paid); the browser's most natural voice is used. Open Jarvis in Microsoft Edge.
- [ ] Previews are local only (404 on a hosted server) until they have a proper sign-in.
- [ ] Feedback is saved (in memory, and to `feedback.jsonl` when `Jarvis__DataDir` is set); nothing yet turns it into eval cases automatically.
- [ ] Real phone check (iPhone and Android) not done.
