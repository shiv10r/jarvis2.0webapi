import unittest

from jarvis_ai.fusion import rrf


class RrfTest(unittest.TestCase):
    def test_one_list(self):
        result = rrf([["a", "b", "c"]])
        self.assertEqual([x[0] for x in result], ["a", "b", "c"])
        self.assertAlmostEqual(result[0][1], 1 / 61)
        self.assertAlmostEqual(result[1][1], 1 / 62)
        self.assertAlmostEqual(result[2][1], 1 / 63)

    def test_shared_id_ranks_first(self):
        result = rrf([["a", "b"], ["c", "a"]])
        self.assertEqual(result[0][0], "a")
        self.assertAlmostEqual(result[0][1], 1 / 61 + 1 / 62)

    def test_tie_broken_by_id(self):
        result = rrf([["b"], ["a"]])
        self.assertEqual([x[0] for x in result], ["a", "b"])
        self.assertAlmostEqual(result[0][1], result[1][1])

    def test_duplicate_inside_list(self):
        result = rrf([["a", "a", "b"]])
        self.assertEqual([x[0] for x in result], ["a", "b"])
        self.assertAlmostEqual(result[0][1], 1 / 61)
        self.assertAlmostEqual(result[1][1], 1 / 63)

    def test_empty(self):
        self.assertEqual(rrf([]), [])
        self.assertEqual(rrf([[]]), [])
        self.assertEqual(rrf([[], []]), [])

    def test_limit(self):
        result = rrf([["a", "b", "c"]], limit=2)
        self.assertEqual([x[0] for x in result], ["a", "b"])

    def test_limit_zero(self):
        self.assertEqual(rrf([["a", "b"]], limit=0), [])

    def test_bad_k(self):
        with self.assertRaises(ValueError):
            rrf([["a"]], k=-1)

    def test_custom_k(self):
        result = rrf([["a"]], k=0)
        self.assertAlmostEqual(result[0][1], 1.0)


if __name__ == "__main__":
    unittest.main()
