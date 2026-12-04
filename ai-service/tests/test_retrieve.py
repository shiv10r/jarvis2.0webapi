import unittest

from jarvis_ai.embed import HashEmbedder
from jarvis_ai.retrieve import Retriever
from jarvis_ai.store import MemoryStore

SETUP = "# Setup\n\nInstall the runtime, then start the server on port 7401.\n"
BACKUP = "# Backups\n\nThe database is copied every night and kept for fourteen days.\n"


class RetrieveTest(unittest.TestCase):
    def setUp(self):
        self.r = Retriever(MemoryStore(), HashEmbedder())
        self.r.ingest("p", "setup.md", SETUP)
        self.r.ingest("p", "backup.md", BACKUP)

    def test_every_mode_finds_the_right_source(self):
        for mode in ("keyword", "vector", "hybrid"):
            top = self.r.search("p", "how long is the database backup kept", mode=mode)[0][0]
            self.assertEqual(top.source, "backup.md", mode)

    def test_reingest_replaces(self):
        self.r.ingest("p", "setup.md", "# Setup\n\nThe port is now 9000.\n")
        texts = " ".join(r.text for r, _ in self.r.search("p", "port", limit=10))
        self.assertIn("9000", texts)
        self.assertNotIn("7401", texts)

    def test_projects_are_isolated(self):
        self.assertEqual(self.r.search("other", "database backup"), [])

    def test_bad_arguments(self):
        with self.assertRaises(ValueError):
            self.r.ingest("p", "x.md", "text", strategy="nope")
        with self.assertRaises(ValueError):
            self.r.search("p", "x", mode="nope")
        self.assertEqual(self.r.search("p", "   "), [])

    def test_answerable(self):
        found = self.r.search("p", "how long is the database backup kept")
        self.assertTrue(self.r.answerable("p", "how long is the database backup kept", found))
        self.assertFalse(self.r.answerable("p", "what is the refund policy for tickets", found))
        self.assertFalse(self.r.answerable("p", "anything", []))


if __name__ == "__main__":
    unittest.main()
