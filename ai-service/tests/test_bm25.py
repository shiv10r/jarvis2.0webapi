import unittest

from jarvis_ai.bm25 import Bm25, tokenize


class TokenizeTest(unittest.TestCase):
    def test_lowercase_and_split(self):
        self.assertEqual(
            tokenize("Hello, WORLD! 123_x"), ["hello", "world", "123", "x"]
        )

    def test_unicode(self):
        self.assertEqual(tokenize("Café Straße"), ["café", "straße"])

    def test_empty(self):
        self.assertEqual(tokenize(""), [])
        self.assertEqual(tokenize("   ...   "), [])


class Bm25Test(unittest.TestCase):
    def test_rarer_word_scores_higher(self):
        docs = {"d1": "alpha beta", "d2": "alpha gamma", "d3": "alpha delta"}
        index = Bm25(docs)
        beta = dict(index.search("beta"))
        alpha = dict(index.search("alpha"))
        self.assertGreater(beta["d1"], alpha["d1"])

    def test_empty_query(self):
        index = Bm25({"d1": "some text"})
        self.assertEqual(index.search(""), [])

    def test_empty_corpus(self):
        index = Bm25({})
        self.assertEqual(index.search("anything"), [])

    def test_limit(self):
        docs = {"d1": "word one", "d2": "word two", "d3": "word three"}
        index = Bm25(docs)
        result = index.search("word", limit=2)
        self.assertEqual(len(result), 2)

    def test_unknown_word(self):
        index = Bm25({"d1": "known text"})
        self.assertEqual(index.search("missing"), [])

    def test_only_positive_scores(self):
        docs = {"d1": "apple", "d2": "banana"}
        index = Bm25(docs)
        result = index.search("apple")
        self.assertEqual([doc_id for doc_id, _ in result], ["d1"])
        self.assertGreater(result[0][1], 0)

    def test_sorted_desc_then_id(self):
        docs = {"b": "term", "a": "term"}
        index = Bm25(docs)
        result = index.search("term")
        self.assertEqual([doc_id for doc_id, _ in result], ["a", "b"])


if __name__ == "__main__":
    unittest.main()
