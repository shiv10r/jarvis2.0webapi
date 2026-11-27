# FDE topics in Jarvis 2.0

Each forward deployed engineer topic maps to a real Jarvis feature, a place in the code, a number we measure, and interview notes. The docs-writer fills "Where in code" and "Measured" with real paths and numbers as stages finish.

| # | Topic | Jarvis feature | Stage | Measured |
|---|---|---|---|---|
| 1 | LLM fundamentals | Model router: per-task model choice, context budget, temperature, token/cost/latency per call | S1 | Cost and latency per task type |
| 2 | Advanced prompt engineering | Versioned prompt registry: system, role, few-shot, delimited tool output, A/B in evals | S1 | Pass rate per prompt version |
| 3 | Structured output and tool calling | JSON-schema tool registry, provider-neutral tool calls (Claude, Gemini, OpenAI-compatible), validation with one repair retry | S1–S2 | Valid-output rate, repair rate |
| 4 | LLM evaluation, reliability and guardrails | Golden command set, LLM-as-judge rubric, CI eval gate; guardrails: input/output filters, PII redaction, risk tiers, timeouts, fallbacks, circuit breaker | S2, S5 | Eval pass %, blocked-attack %, fallback rate |
| 5 | End-to-end LLM application | The product: voice, API, agent, sandbox, UI, traces, deploy | S1–S3 | Speech-to-first-word latency, task success % |
| 6 | RAG architecture | Ingest, chunk, embed, store, retrieve, rerank, answer with citations; refuse when retrieval is weak | S4 | Answer faithfulness |
| 7 | Chunking and embeddings | Three strategies compared: fixed with overlap, recursive by headings, code-aware by function | S4 | Recall@k per strategy |
| 8 | Vector search | pgvector HNSW, cosine, hybrid with Postgres full-text and reciprocal rank fusion, project filters | S4 | Recall@k, p95 query time |
| 9 | RAG quality evaluation | Recall@k, MRR, faithfulness, answer relevance, refusal on unanswerable questions | S5 | All four, tracked per change |
| 10 | RAG applications | "Ask my projects", "Ask my resume" (interview prep), docs Q&A with citations | S4 | Task success on a question set |
| 11 | MCP foundations | Jarvis as an MCP server (run in sandbox, search projects, list runs) and as an MCP client for outside servers | S6 | Tools callable from Claude Desktop/Code |
| 12 | Agent fundamentals | Plan, act, observe loop; tools; short-term run state and long-term memory; step and budget limits; stop | S2 | Steps per task, loop-limit hits |
| 13 | Workflow orchestration | "Build an app" as a state machine: planner, coder, tester, reviewer; retries; human approval steps; resumable runs | S3, S6 | Completion %, resume success |
| 14 | Agent quality and output | Trajectory eval (right tools, right order), reviewer agent scores diffs, tests pass, cost and latency per task | S5 | Trajectory score, success %, cost/task |

## Topic notes

Each topic gets a section in this shape:

### N. Topic name
- **What it is:** two sentences.
- **How Jarvis does it:** feature and design choice.
- **Where in code:** paths, filled in as built.
- **Measured:** numbers, filled in as built.
- **Interview questions:** three likely questions, each with a short answer grounded in this code.
- **Trade-offs:** what was chosen over what, and why.

The owner's FDE Tracker in Notion (Weeks 1 and 2: model selection, prompt engineering, RAG architecture, chunking and embeddings, vector search, RAG evaluation) is background; Jarvis turns those exercises into one product.
