import math
import subprocess
import sys
import unittest

from jarvis_ai.embed import HashEmbedder, cosine


class HashEmbedderTest(unittest.TestCase):
    def test_name_and_default_dims(self):
        emb = HashEmbedder()
        self.assertEqual(emb.name, "hash-256")
        self.assertEqual(len(emb.embed(["hello"])[0]), 256)

    def test_custom_dims(self):
        emb = HashEmbedder(dims=32)
        self.assertEqual(emb.name, "hash-32")
        self.assertEqual(len(emb.embed(["hello"])[0]), 32)

    def test_bad_dims(self):
        with self.assertRaises(ValueError):
            HashEmbedder(dims=0)
        with self.assertRaises(ValueError):
            HashEmbedder(dims=-4)

    def test_length_and_batch(self):
        emb = HashEmbedder(dims=64)
        vectors = emb.embed(["one two", "three", ""])
        self.assertEqual(len(vectors), 3)
        for vec in vectors:
            self.assertEqual(len(vec), 64)

    def test_deterministic(self):
        emb = HashEmbedder()
        self.assertEqual(emb.embed(["alpha beta"]), emb.embed(["alpha beta"]))

    def test_deterministic_across_processes(self):
        emb = HashEmbedder(dims=16)
        expected = str(emb.embed(["alpha beta gamma"])[0])
        code = (
            "from jarvis_ai.embed import HashEmbedder;"
            "print(HashEmbedder(dims=16).embed(['alpha beta gamma'])[0])"
        )
        out = subprocess.check_output([sys.executable, "-c", code], text=True)
        self.assertEqual(out.strip(), expected)

    def test_norm_is_one(self):
        emb = HashEmbedder(dims=64)
        vec = emb.embed(["the quick brown fox"])[0]
        self.assertAlmostEqual(math.sqrt(sum(v * v for v in vec)), 1.0)

    def test_empty_text_is_zeros(self):
        emb = HashEmbedder(dims=32)
        self.assertEqual(emb.embed([""])[0], [0.0] * 32)
        self.assertEqual(emb.embed(["   "])[0], [0.0] * 32)

    def test_similar_sentences_score_higher(self):
        emb = HashEmbedder(dims=256)
        base, similar, unrelated = emb.embed(
            [
                "the quick brown fox jumps over the lazy dog",
                "the quick brown fox leaps over the lazy dog",
                "database replication latency across distant regions",
            ]
        )
        self.assertGreater(cosine(base, similar), cosine(base, unrelated))


class CosineTest(unittest.TestCase):
    def test_identical(self):
        self.assertAlmostEqual(cosine([1.0, 2.0, 3.0], [1.0, 2.0, 3.0]), 1.0)

    def test_zero_vector(self):
        self.assertEqual(cosine([0.0, 0.0], [1.0, 2.0]), 0.0)
        self.assertEqual(cosine([0.0, 0.0], [0.0, 0.0]), 0.0)

    def test_length_mismatch(self):
        with self.assertRaises(ValueError):
            cosine([1.0, 2.0], [1.0])


if __name__ == "__main__":
    unittest.main()
