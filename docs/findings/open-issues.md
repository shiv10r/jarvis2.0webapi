# Open issues (read this first)

Updated after every test round. Remove a line when it is fixed and tested.

- [ ] Web research (read-only news and page reading, no downloads) is not built yet.
- [ ] Training-data tracker: a "this did not work" button and a feedback log are not built yet.
- [ ] The built apps are plain (no styling polish); UI polish is next, now that the functions pass.
- [ ] The free tiers rate-limit when many requests come quickly; Jarvis falls back across 3 Groq models and Gemini, then says "busy" honestly. A retry-with-wait on 429 is not built.
- [ ] Natural server voice stays off (paid); the browser's most natural voice is used. Open Jarvis in Microsoft Edge.
- [ ] Previews are local only (404 on a hosted server) until they have a proper sign-in.
- [ ] Real phone check (iPhone and Android) not done.
