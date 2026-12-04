import unittest

from jarvis_ai import evaluate


class EvaluateTest(unittest.TestCase):
    def test_dataset_is_labelled_correctly(self):
        data = evaluate.load()
        docs = {d["source"]: d["text"] for d in data["documents"]}
        self.assertGreaterEqual(len(docs), 6)
        self.assertGreaterEqual(len(data["questions"]), 20)
        self.assertGreaterEqual(len(data["unanswerable"]), 5)
        for q in data["questions"]:
            self.assertIn(q["must_contain"], docs[q["relevant"]], q["q"])

    def test_markdown_hybrid_meets_the_bar(self):
        r = evaluate.evaluate(evaluate.load(), "markdown", "hybrid")
        self.assertGreaterEqual(r["recall_at_k"], 0.9, r)
        self.assertGreaterEqual(r["passage_hit"], 0.8, r)
        self.assertGreaterEqual(r["refusal_accuracy"], 0.6, r)


if __name__ == "__main__":
    unittest.main()
