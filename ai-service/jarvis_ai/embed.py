"""Deterministic feature-hashing text embeddings (standard library only)."""

import hashlib
import math

from . import bm25


def _feature_hash(feature, dims):
    digest = hashlib.sha256(feature.encode("utf-8")).digest()
    value = int.from_bytes(digest[:8], "big")
    index = value % dims
    sign = 1.0 if digest[8] & 1 else -1.0
    return index, sign


class HashEmbedder:
    def __init__(self, dims=256):
        if dims <= 0:
            raise ValueError("dims must be > 0")
        self.dims = dims
        self.name = "hash-%d" % dims

    def _features(self, text):
        for word in bm25.tokenize(text):
            yield "w:" + word
            grams = [word[i:i + 3] for i in range(len(word) - 2)]
            if not grams:
                grams = [word]
            for gram in grams:
                yield "t:" + gram

    def embed(self, texts):
        vectors = []
        for text in texts:
            vector = [0.0] * self.dims
            for feature in self._features(text):
                index, sign = _feature_hash(feature, self.dims)
                vector[index] += sign
            norm = math.sqrt(sum(value * value for value in vector))
            if norm > 0.0:
                vector = [value / norm for value in vector]
            vectors.append(vector)
        return vectors


def cosine(a, b):
    if len(a) != len(b):
        raise ValueError("vectors must have the same length")
    norm_a = math.sqrt(sum(value * value for value in a))
    norm_b = math.sqrt(sum(value * value for value in b))
    if norm_a == 0.0 or norm_b == 0.0:
        return 0.0
    dot = sum(x * y for x, y in zip(a, b))
    return dot / (norm_a * norm_b)
