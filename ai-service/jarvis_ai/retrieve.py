"""Chunk, embed and search: keyword (BM25), vector, or both fused with reciprocal rank fusion."""

from . import bm25, chunking, fusion
from .rerank import rerank
from .store import Record

MODES = ("keyword", "vector", "hybrid", "rerank")
_CANDIDATES = 20

# Words that appear in almost any question or document say nothing about whether the documents can answer it.
_COMMON = frozenset(
    "about after also been before being both could does doing down each from have having here into just like made make many more most much "
    "must only other over same should some such than that their them then there these they this those through under very want were what when "
    "where which while will with would your".split()
)


def content_words(text):
    return {w for w in bm25.tokenize(text) if len(w) >= 4 and w not in _COMMON}


class Retriever:
    def __init__(self, store, embedder):
        self.store = store
        self.embedder = embedder

    def ingest(self, project, source, text, strategy="markdown", size=800):
        if strategy not in chunking.STRATEGIES:
            raise ValueError("unknown strategy")
        if strategy == "fixed":
            chunks = chunking.fixed_chunks(text, size=size, overlap=size // 8)
        else:
            chunks = chunking.STRATEGIES[strategy](text, size=size)
        chunks = [c for c in chunks if c.text.strip()]
        vectors = self.embedder.embed([c.heading + "\n" + c.text if c.heading else c.text for c in chunks])
        records = [
            Record("%s#%d" % (source, n), source, c.text, c.start, c.end, c.heading, tuple(v))
            for n, (c, v) in enumerate(zip(chunks, vectors))
        ]
        self.store.replace_source(project, source, records)
        return len(records)

    def search(self, project, query, limit=5, mode="hybrid"):
        if mode not in MODES:
            raise ValueError("unknown mode")
        if not query.strip() or limit <= 0:
            return []
        keyword, vector = [], []
        if mode in ("keyword", "hybrid", "rerank"):
            docs = {r.id: r.heading + "\n" + r.text for r in self.store.records(project)}
            keyword = bm25.Bm25(docs).search(query, limit=_CANDIDATES)
        if mode in ("vector", "hybrid", "rerank"):
            vector = self.store.vector_search(project, self.embedder.embed([query])[0], _CANDIDATES)
        if mode == "keyword":
            ranked = keyword
        elif mode == "vector":
            ranked = vector
        else:
            ranked = fusion.rrf([[i for i, _ in keyword], [i for i, _ in vector]])
        keep = _CANDIDATES if mode == "rerank" else limit
        found = [(self.store.get(project, record_id), score) for record_id, score in ranked[:keep]]
        found = [(record, score) for record, score in found if record is not None]
        return rerank(query, found)[:limit] if mode == "rerank" else found

    def answerable(self, project, query, results):
        """False when the retrieved text shares too little with the question to answer it: better to say so than to guess."""
        wanted = content_words(query)
        if not results or not wanted:
            return False
        best = max(len(wanted & content_words(r.heading + " " + r.text)) for r, _ in results)
        return best >= min(2, len(wanted))
