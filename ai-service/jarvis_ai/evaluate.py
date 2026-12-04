"""Retrieval evaluation: three chunking strategies times three search modes over a small labelled corpus.

    python -m jarvis_ai.evaluate        (from ai-service)
"""

import json
import os

from . import chunking, metrics
from .embed import HashEmbedder
from .retrieve import MODES, Retriever
from .store import MemoryStore

_HERE = os.path.dirname(os.path.abspath(__file__))
DATASET = os.path.join(_HERE, "..", "evals", "rag_dataset.json")
RESULTS = os.path.join(_HERE, "..", "evals", "rag_results.json")


def evaluate(dataset, strategy, mode, k=5, size=400, embedder=None):
    retriever = Retriever(MemoryStore(), embedder or HashEmbedder())
    for doc in dataset["documents"]:
        retriever.ingest("eval", doc["source"], doc["text"], strategy=strategy, size=size)
    pairs, hits, recall, first, first_passage = [], 0, 0.0, 0, 0
    for item in dataset["questions"]:
        found = retriever.search("eval", item["q"], limit=k, mode=mode)
        sources = [r.source for r, _ in found]
        relevant = {item["relevant"]}
        pairs.append((sources, relevant))
        recall += metrics.recall_at_k(sources, relevant, k)
        hits += any(item["must_contain"] in r.text for r, _ in found)
        first += bool(sources) and sources[0] == item["relevant"]
        first_passage += bool(found) and item["must_contain"] in found[0][0].text
    refused = sum(
        not retriever.answerable("eval", q, retriever.search("eval", q, limit=k, mode=mode))
        for q in dataset["unanswerable"]
    )
    total = len(dataset["questions"])
    return {
        "strategy": strategy,
        "mode": mode,
        "k": k,
        "recall_at_k": round(recall / total, 3),
        "mrr": round(metrics.mrr(pairs), 3),
        "passage_hit": round(hits / total, 3),
        "recall_at_1": round(first / total, 3),
        "passage_at_1": round(first_passage / total, 3),
        "refusal_accuracy": round(refused / len(dataset["unanswerable"]), 3),
    }


def load(path=DATASET):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def main():
    data = load()
    rows = [evaluate(data, strategy, mode) for strategy in sorted(chunking.STRATEGIES) for mode in MODES]
    print("%-10s %-8s %7s %7s %6s %8s %8s %8s" % ("strategy", "mode", "recall1", "recall5", "mrr", "passage1", "passage5", "refusal"))
    for r in rows:
        print("%-10s %-8s %7.3f %7.3f %6.3f %8.3f %8.3f %8.3f" % (r["strategy"], r["mode"], r["recall_at_1"], r["recall_at_k"], r["mrr"], r["passage_at_1"], r["passage_hit"], r["refusal_accuracy"]))
    with open(RESULTS, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"size": 400, "embedder": "hash-256", "rows": rows}, f, indent=1, sort_keys=True)
        f.write("\n")


if __name__ == "__main__":
    main()
