# Retrieval service

Hybrid search with citations over your workspace documents. Standard library only; it listens on this computer.

```powershell
$env:JARVIS_RAG_TOKEN = "<at least 16 random characters>"
cd ai-service
python -m jarvis_ai.server --port 7410
```

Then start the API with `Jarvis__RagUrl=http://127.0.0.1:7410` and `Jarvis__RagToken` set to the same value.

Tests: `python -m unittest discover -s tests`. Evaluation: `python -m jarvis_ai.evaluate`.

Not built yet: Postgres with pgvector (the index is in memory and is rebuilt after a restart), learned embeddings, and a FastAPI front.
