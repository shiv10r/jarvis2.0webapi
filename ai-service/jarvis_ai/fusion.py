"""Reciprocal rank fusion over multiple ranked id lists."""


def rrf(rankings, k=60, limit=None):
    if k < 0:
        raise ValueError("k must be >= 0")
    scores = {}
    for ranking in rankings:
        seen = set()
        for position, doc_id in enumerate(ranking, start=1):
            if doc_id in seen:
                continue
            seen.add(doc_id)
            scores[doc_id] = scores.get(doc_id, 0.0) + 1.0 / (k + position)
    result = sorted(scores.items(), key=lambda item: (-item[1], item[0]))
    if limit is not None:
        result = result[:limit]
    return result
