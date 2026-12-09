"""A small BM25 index over an in-memory corpus."""

import math
import re

_TOKEN_RE = re.compile(r"[^\W_]+", re.UNICODE)


def tokenize(text):
    return _TOKEN_RE.findall(text.lower())


class Bm25:
    def __init__(self, docs, k1=1.2, b=0.75):
        self.k1 = k1
        self.b = b
        self._tfs = {}
        self._lengths = {}
        df = {}
        for doc_id, text in docs.items():
            tokens = tokenize(text)
            tf = {}
            for token in tokens:
                tf[token] = tf.get(token, 0) + 1
            self._tfs[doc_id] = tf
            self._lengths[doc_id] = len(tokens)
            for token in tf:
                df[token] = df.get(token, 0) + 1
        self._df = df
        self._n = len(docs)
        self._avgdl = (
            sum(self._lengths.values()) / self._n if self._n else 0.0
        )

    def _idf(self, token):
        df = self._df.get(token, 0)
        return math.log(1 + (self._n - df + 0.5) / (df + 0.5))

    def search(self, query, limit=10):
        tokens = tokenize(query)
        if not tokens or not self._n:
            return []
        scores = []
        for doc_id, tf in self._tfs.items():
            dl = self._lengths[doc_id]
            norm = self.k1 * (1 - self.b + self.b * dl / self._avgdl)
            score = 0.0
            for token in tokens:
                freq = tf.get(token, 0)
                if not freq:
                    continue
                score += self._idf(token) * (freq * (self.k1 + 1)) / (
                    freq + norm
                )
            if score > 0:
                scores.append((doc_id, score))
        scores.sort(key=lambda item: (-item[1], item[0]))
        return scores[:limit]
