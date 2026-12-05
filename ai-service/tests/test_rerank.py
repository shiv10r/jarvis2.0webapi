import unittest

from jarvis_ai.embed import HashEmbedder
from jarvis_ai.rerank import rerank
from jarvis_ai.retrieve import MODES, Retriever
from jarvis_ai.store import MemoryStore, Record


def rec(i, text, heading=""):
    return Record(i, i + ".md", text, 0, len(text), heading, (1.0,))


class RerankTest(unittest.TestCase):
    def test_a_passage_with_all_the_words_together_moves_up(self):
        scattered = rec("a", "The backup of the office is weekly. The database is big.")
        together = rec("b", "The database backup runs every night.")
        ranked = rerank("database backup", [(scattered, 0.033), (together, 0.032)])
        self.assertEqual([r.id for r, _ in ranked], ["b", "a"])

    def test_heading_counts_and_ties_keep_the_first_order(self):
        plain = rec("a", "Run it nightly.")
        titled = rec("b", "Run it nightly.", heading="Backups")
        self.assertEqual(rerank("backups", [(plain, 0.5), (titled, 0.5)])[0][0].id, "b")
        same = rerank("zzz", [(plain, 0.5), (titled, 0.4)])
        self.assertEqual([r.id for r, _ in same], ["a", "b"])

    def test_empty_inputs(self):
        self.assertEqual(rerank("x", []), [])
        one = rec("a", "text")
        self.assertEqual(rerank("", [(one, 1.0)])[0][0].id, "a")

    def test_retriever_offers_it_as_a_mode(self):
        self.assertIn("rerank", MODES)
        r = Retriever(MemoryStore(), HashEmbedder())
        r.ingest("p", "backup.md", "# Backups\n\nThe database is copied every night.\n")
        r.ingest("p", "setup.md", "# Setup\n\nStart the server.\n")
        self.assertEqual(r.search("p", "when is the database copied", mode="rerank")[0][0].source, "backup.md")
        self.assertEqual(r.search("other", "database", mode="rerank"), [])


if __name__ == "__main__":
    unittest.main()
