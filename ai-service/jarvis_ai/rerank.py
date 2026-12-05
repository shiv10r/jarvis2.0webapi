"""Second pass over the best candidates: how much of the question a passage actually covers, whether the words appear together,
and whether its heading names them. No model: cheap, deterministic, and it never adds or removes a passage."""

from . import bm25

_STOP = frozenset("a an and are as at be by do does for from how in is it of on or the this to was what when where which who with".split())


def _words(text):
    return [w for w in bm25.tokenize(text) if w not in _STOP]


def score(query_words, record):
    if not query_words:
        return 0.0
    wanted = set(query_words)
    body = _words(record.text)
    coverage = len(wanted & set(body)) / len(wanted)
    pairs = set(zip(query_words, query_words[1:]))
    together = len(pairs & set(zip(body, body[1:]))) / len(pairs) if pairs else 0.0
    heading = len(wanted & set(_words(record.heading))) / len(wanted)
    return coverage + together + 0.5 * heading


def rerank(query, results):
    """results: [(record, first-pass score)] best first. Returns the same passages, best first; ties keep the first-pass order."""
    if not results:
        return []
    words = _words(query)
    top = max(first for _, first in results) or 1.0
    rescored = [(record, score(words, record) + first / top, n) for n, (record, first) in enumerate(results)]
    rescored.sort(key=lambda item: (-item[1], item[2]))
    return [(record, value) for record, value, _ in rescored]
