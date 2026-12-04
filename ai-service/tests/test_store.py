import unittest

from jarvis_ai.store import MemoryStore, Record


def rec(record_id, source="doc.md", text="text", vector=(1.0, 0.0)):
    return Record(
        id=record_id,
        source=source,
        text=text,
        start=0,
        end=len(text),
        heading="",
        vector=tuple(float(v) for v in vector),
    )


class RecordTest(unittest.TestCase):
    def test_fields_and_frozen(self):
        r = Record("id1", "s.md", "hello", 0, 5, "H", (1.0, 0.0))
        self.assertEqual(
            (r.id, r.source, r.text, r.start, r.end, r.heading, r.vector),
            ("id1", "s.md", "hello", 0, 5, "H", (1.0, 0.0)),
        )
        with self.assertRaises(Exception):
            r.text = "changed"


class ReplaceSourceTest(unittest.TestCase):
    def test_replace_removes_old_records(self):
        store = MemoryStore()
        store.replace_source("p", "s.md", [rec("s.md#0"), rec("s.md#1")])
        self.assertEqual(len(store.records("p")), 2)
        store.replace_source("p", "s.md", [rec("s.md#0", text="new")])
        records = store.records("p")
        self.assertEqual(len(records), 1)
        self.assertEqual(records[0].text, "new")

    def test_replace_keeps_other_sources(self):
        store = MemoryStore()
        store.replace_source("p", "a.md", [rec("a.md#0", source="a.md")])
        store.replace_source("p", "b.md", [rec("b.md#0", source="b.md")])
        store.replace_source("p", "a.md", [rec("a.md#9", source="a.md")])
        sources = sorted(r.source for r in store.records("p"))
        self.assertEqual(sources, ["a.md", "b.md"])


class DeleteSourceTest(unittest.TestCase):
    def test_delete_returns_count(self):
        store = MemoryStore()
        store.replace_source("p", "s.md", [rec("s.md#0"), rec("s.md#1")])
        self.assertEqual(store.delete_source("p", "s.md"), 2)
        self.assertEqual(store.records("p"), [])

    def test_delete_missing_returns_zero(self):
        store = MemoryStore()
        self.assertEqual(store.delete_source("p", "missing.md"), 0)


class IsolationTest(unittest.TestCase):
    def test_projects_are_isolated(self):
        store = MemoryStore()
        store.replace_source("a", "s.md", [rec("s.md#0", text="alpha")])
        store.replace_source("b", "s.md", [rec("s.md#0", text="beta")])
        self.assertEqual(store.get("a", "s.md#0").text, "alpha")
        self.assertEqual(store.get("b", "s.md#0").text, "beta")
        self.assertEqual(len(store.records("a")), 1)
        self.assertEqual(len(store.records("b")), 1)

    def test_unknown_project_is_empty(self):
        store = MemoryStore()
        self.assertEqual(store.records("nope"), [])
        self.assertIsNone(store.get("nope", "x"))
        self.assertEqual(store.vector_search("nope", (1.0, 0.0), 5), [])


class VectorSearchTest(unittest.TestCase):
    def setUp(self):
        self.store = MemoryStore()
        self.store.replace_source(
            "p",
            "s.md",
            [
                rec("a", vector=(1.0, 0.0)),
                rec("b", vector=(1.0, 0.0)),
                rec("c", vector=(0.6, 0.8)),
                rec("d", vector=(0.0, 1.0)),
                rec("e", vector=(-1.0, 0.0)),
            ],
        )

    def test_ordering_descending_then_id(self):
        results = self.store.vector_search("p", (1.0, 0.0), 10)
        ids = [record_id for record_id, _ in results]
        self.assertEqual(ids, ["a", "b", "c"])
        scores = [score for _, score in results]
        self.assertAlmostEqual(scores[0], 1.0)
        self.assertAlmostEqual(scores[1], 1.0)
        self.assertAlmostEqual(scores[2], 0.6)

    def test_only_positive_scores(self):
        results = self.store.vector_search("p", (1.0, 0.0), 10)
        for _, score in results:
            self.assertGreater(score, 0.0)

    def test_limit(self):
        results = self.store.vector_search("p", (1.0, 0.0), 2)
        self.assertEqual([record_id for record_id, _ in results], ["a", "b"])
        self.assertEqual(self.store.vector_search("p", (1.0, 0.0), 0), [])


class GetTest(unittest.TestCase):
    def test_get_returns_record_or_none(self):
        store = MemoryStore()
        record = rec("s.md#0")
        store.replace_source("p", "s.md", [record])
        self.assertEqual(store.get("p", "s.md#0"), record)
        self.assertIsNone(store.get("p", "s.md#1"))


if __name__ == "__main__":
    unittest.main()
