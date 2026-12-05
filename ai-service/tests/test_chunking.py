import unittest

from jarvis_ai.chunking import (
    STRATEGIES,
    Chunk,
    fixed_chunks,
    markdown_chunks,
    recursive_chunks,
)


def non_ws(s):
    return "".join(ch for ch in s if not ch.isspace())


class ChunkDataclassTest(unittest.TestCase):
    def test_fields_and_default_heading(self):
        c = Chunk("abc", 1, 4)
        self.assertEqual((c.text, c.start, c.end, c.heading), ("abc", 1, 4, ""))

    def test_frozen(self):
        c = Chunk("abc", 0, 3)
        with self.assertRaises(Exception):
            c.text = "x"


class FixedChunksTest(unittest.TestCase):
    def test_empty(self):
        self.assertEqual(fixed_chunks(""), [])

    def test_shorter_than_size(self):
        chunks = fixed_chunks("hello world", size=800, overlap=100)
        self.assertEqual(len(chunks), 1)
        self.assertEqual(chunks[0].text, "hello world")
        self.assertEqual((chunks[0].start, chunks[0].end), (0, 11))

    def test_exact_size(self):
        text = "a" * 800
        chunks = fixed_chunks(text, size=800, overlap=100)
        self.assertEqual(len(chunks), 1)
        self.assertEqual(chunks[0].text, text)
        self.assertEqual(len(chunks[0].text), 800)

    def test_window_starts(self):
        text = "".join(chr(ord("a") + (i % 26)) for i in range(2000))
        chunks = fixed_chunks(text, size=800, overlap=100)
        self.assertEqual([c.start for c in chunks], [0, 700, 1400])
        for c in chunks:
            self.assertLessEqual(len(c.text), 800)
            self.assertEqual(c.text, text[c.start:c.end])

    def test_bad_arguments(self):
        with self.assertRaises(ValueError):
            fixed_chunks("abc", size=0)
        with self.assertRaises(ValueError):
            fixed_chunks("abc", size=-5)
        with self.assertRaises(ValueError):
            fixed_chunks("abc", size=10, overlap=-1)
        with self.assertRaises(ValueError):
            fixed_chunks("abc", size=10, overlap=10)
        with self.assertRaises(ValueError):
            fixed_chunks("abc", size=10, overlap=11)


class RecursiveChunksTest(unittest.TestCase):
    def test_empty(self):
        self.assertEqual(recursive_chunks(""), [])

    def test_shorter_than_size(self):
        text = "hello world"
        chunks = recursive_chunks(text, size=800)
        self.assertEqual(len(chunks), 1)
        self.assertEqual(chunks[0].text, text)

    def test_exact_size(self):
        text = "a" * 800
        chunks = recursive_chunks(text, size=800)
        self.assertEqual(len(chunks), 1)
        self.assertEqual(len(chunks[0].text), 800)

    def test_long_word_hard_cut(self):
        text = "a" * 5000
        chunks = recursive_chunks(text, size=800)
        self.assertTrue(chunks)
        for c in chunks:
            self.assertLessEqual(len(c.text), 800)
            self.assertEqual(c.text, text[c.start:c.end])
        self.assertEqual(non_ws("".join(c.text for c in chunks)), text)

    def test_no_non_whitespace_lost(self):
        text = ("Paragraph one is here.\n\n" * 20) + ("word " * 400)
        chunks = recursive_chunks(text, size=200)
        for c in chunks:
            self.assertLessEqual(len(c.text), 200)
            self.assertEqual(c.text, text[c.start:c.end])
        self.assertEqual(non_ws("".join(c.text for c in chunks)), non_ws(text))

    def test_merges_neighbours(self):
        text = "aa\n\nbb\n\ncc"
        chunks = recursive_chunks(text, size=800)
        self.assertEqual(len(chunks), 1)
        self.assertEqual(chunks[0].text, text)


class MarkdownChunksTest(unittest.TestCase):
    def test_empty(self):
        self.assertEqual(markdown_chunks(""), [])

    def test_heading_path(self):
        text = "## Setup\nsome\n### Windows\nrun it\n"
        chunks = markdown_chunks(text, size=800)
        headings = [c.heading for c in chunks]
        self.assertIn("Setup > Windows", headings)
        for c in chunks:
            self.assertEqual(c.text, text[c.start:c.end])

    def test_long_section_keeps_heading(self):
        body = ("word " * 500)
        text = "# Title\n" + body
        chunks = markdown_chunks(text, size=200)
        self.assertTrue(len(chunks) > 1)
        for c in chunks:
            self.assertEqual(c.heading, "Title")
            self.assertLessEqual(len(c.text), 200)
            self.assertEqual(c.text, text[c.start:c.end])

    def test_heading_inside_fence_ignored(self):
        text = "# Real\n```\n# NotAHeading\n```\n## Sub\nbody\n"
        chunks = markdown_chunks(text, size=800)
        for c in chunks:
            self.assertNotIn("NotAHeading", c.heading)
        self.assertTrue(any(c.heading == "Real > Sub" for c in chunks))

    def test_offsets_relative_to_whole_text(self):
        text = "intro\n\n# A\nbody a\n\n## B\nbody b\n"
        chunks = markdown_chunks(text, size=800)
        for c in chunks:
            self.assertEqual(c.text, text[c.start:c.end])


class SliceInvariantTest(unittest.TestCase):
    def test_every_strategy_slices(self):
        text = (
            "# Heading\n\nSome paragraph with sentences. And more! Is it?\n\n"
            + ("word " * 300)
            + "\n```\n# fenced\n```\n"
        )
        for name, fn in STRATEGIES.items():
            with self.subTest(strategy=name):
                chunks = fn(text, size=150) if name != "fixed" else fn(text, 150, 30)
                for c in chunks:
                    self.assertEqual(c.text, text[c.start:c.end])

    def test_strategies_registry(self):
        self.assertEqual(
            set(STRATEGIES), {"fixed", "recursive", "markdown", "code"}
        )
        self.assertIs(STRATEGIES["fixed"], fixed_chunks)
        self.assertIs(STRATEGIES["recursive"], recursive_chunks)
        self.assertIs(STRATEGIES["markdown"], markdown_chunks)


class CrlfTest(unittest.TestCase):
    def test_crlf_recursive(self):
        text = "line one\r\n\r\nline two\r\nline three\r\n"
        chunks = recursive_chunks(text, size=800)
        for c in chunks:
            self.assertEqual(c.text, text[c.start:c.end])

    def test_crlf_markdown(self):
        text = "# Head\r\nbody\r\n\r\n## Sub\r\nmore\r\n"
        chunks = markdown_chunks(text, size=800)
        for c in chunks:
            self.assertEqual(c.text, text[c.start:c.end])


if __name__ == "__main__":
    unittest.main()
