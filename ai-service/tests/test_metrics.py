import unittest

from jarvis_ai.metrics import (
    citation_coverage,
    is_refusal,
    mrr,
    recall_at_k,
    reciprocal_rank,
    unknown_citations,
)


class RecallAtKTest(unittest.TestCase):
    def test_normal(self):
        self.assertAlmostEqual(
            recall_at_k(["a", "b", "c"], {"a", "c", "z"}, 2), 1 / 3
        )

    def test_k_larger_than_list(self):
        self.assertEqual(recall_at_k(["a"], {"a", "b"}, 10), 0.5)

    def test_none_relevant(self):
        self.assertEqual(recall_at_k(["a"], set(), 5), 1.0)

    def test_empty_retrieved(self):
        self.assertEqual(recall_at_k([], {"a"}, 5), 0.0)


class ReciprocalRankTest(unittest.TestCase):
    def test_first(self):
        self.assertEqual(reciprocal_rank(["a", "b"], {"a"}), 1.0)

    def test_second(self):
        self.assertEqual(reciprocal_rank(["a", "b", "c"], {"b"}), 0.5)

    def test_none(self):
        self.assertEqual(reciprocal_rank(["a", "b"], {"z"}), 0.0)

    def test_empty(self):
        self.assertEqual(reciprocal_rank([], {"a"}), 0.0)


class MrrTest(unittest.TestCase):
    def test_average(self):
        pairs = [(["a", "b"], {"a"}), (["x", "b"], {"b"})]
        self.assertAlmostEqual(mrr(pairs), 0.75)

    def test_empty(self):
        self.assertEqual(mrr([]), 0.0)

    def test_none_relevant(self):
        self.assertEqual(mrr([(["a"], set())]), 0.0)


class CitationCoverageTest(unittest.TestCase):
    def test_all_covered(self):
        answer = "Alpha [s1]. Beta [s2]."
        self.assertEqual(citation_coverage(answer, {"s1", "s2"}), 1.0)

    def test_partial(self):
        answer = "Alpha [s1]. Beta."
        self.assertEqual(citation_coverage(answer, {"s1", "s2"}), 0.5)

    def test_empty(self):
        self.assertEqual(citation_coverage("", {"s1"}), 0.0)

    def test_unknown_marker_not_counted(self):
        answer = "Alpha [s9]. Beta [s1]."
        self.assertEqual(citation_coverage(answer, {"s1"}), 0.5)


class UnknownCitationsTest(unittest.TestCase):
    def test_unknown_in_order(self):
        answer = "A [s9]. B [s1]. C [s2]. D [s9]."
        self.assertEqual(unknown_citations(answer, {"s1"}), ["s9", "s2"])

    def test_none_unknown(self):
        answer = "A [s1]."
        self.assertEqual(unknown_citations(answer, {"s1"}), [])

    def test_empty(self):
        self.assertEqual(unknown_citations("", {"s1"}), [])


class IsRefusalTest(unittest.TestCase):
    def test_do_not_know(self):
        self.assertTrue(is_refusal("I do not know the answer."))

    def test_dont_know(self):
        self.assertTrue(is_refusal("   i don't know"))

    def test_case_insensitive(self):
        self.assertTrue(is_refusal("I DO NOT KNOW"))

    def test_not_refusal(self):
        self.assertFalse(is_refusal("Here is the answer."))

    def test_empty(self):
        self.assertFalse(is_refusal(""))


if __name__ == "__main__":
    unittest.main()
