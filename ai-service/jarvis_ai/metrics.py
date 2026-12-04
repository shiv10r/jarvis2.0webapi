"""Retrieval and answer-quality metrics for the RAG service."""

import re

_CITATION_RE = re.compile(r"\[([A-Za-z0-9_.:-]+)\]")
_SENTENCE_SPLIT_RE = re.compile(r"(?<=[.!?])\s+|\n+")


def recall_at_k(retrieved, relevant, k):
    if not relevant:
        return 1.0
    if k <= 0:
        return 0.0
    hits = set(retrieved[:k]) & relevant
    return len(hits) / len(relevant)


def reciprocal_rank(retrieved, relevant):
    for rank, doc_id in enumerate(retrieved, start=1):
        if doc_id in relevant:
            return 1.0 / rank
    return 0.0


def mrr(pairs):
    if not pairs:
        return 0.0
    total = sum(reciprocal_rank(retrieved, relevant) for retrieved, relevant in pairs)
    return total / len(pairs)


def _sentences(answer):
    return [s for s in _SENTENCE_SPLIT_RE.split(answer.strip()) if s.strip()]


def citation_coverage(answer, source_ids):
    if not answer or not answer.strip():
        return 0.0
    sentences = _sentences(answer)
    if not sentences:
        return 0.0
    covered = 0
    for sentence in sentences:
        ids = _CITATION_RE.findall(sentence)
        if any(cid in source_ids for cid in ids):
            covered += 1
    return covered / len(sentences)


def unknown_citations(answer, source_ids):
    seen = set()
    unknown = []
    for cid in _CITATION_RE.findall(answer):
        if cid in source_ids or cid in seen:
            continue
        seen.add(cid)
        unknown.append(cid)
    return unknown


def is_refusal(answer):
    text = answer.lstrip().lower()
    return text.startswith("i do not know") or text.startswith("i don't know")
