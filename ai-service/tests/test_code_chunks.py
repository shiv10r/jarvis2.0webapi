import unittest

from jarvis_ai import chunking

PY = '''import os


# Adds two numbers.
def add(a, b):
    return a + b


@property
def name(self):
    return self._name


class Store:
    def get(self, key):
        return self.items[key]
'''

CS = '''namespace App;

public sealed class Cart
{
    /// <summary>Total of all lines.</summary>
    public decimal Total() => lines.Sum(l => l.Price);

    private void Add(Line line)
    {
        lines.Add(line);
    }
}
'''

TS = '''export const greet = (name: string) => {
  return "hi " + name
}

export async function load(url: string) {
  return fetch(url)
}
'''


class CodeChunkTest(unittest.TestCase):
    def check(self, text, size):
        chunks = chunking.code_chunks(text, size=size)
        covered = set()
        for c in chunks:
            self.assertEqual(c.text, text[c.start:c.end])
            self.assertLessEqual(len(c.text), size)
            covered.update(range(c.start, c.end))
        self.assertFalse([i for i, ch in enumerate(text) if not ch.isspace() and i not in covered], "text was lost")
        return chunks

    def test_one_function_per_chunk_with_its_comment_and_name(self):
        chunks = self.check(PY, 90)
        add = [c for c in chunks if "def add" in c.text]
        self.assertEqual(len(add), 1)
        self.assertIn("# Adds two numbers.", add[0].text)
        self.assertIn("return a + b", add[0].text)
        self.assertNotIn("def name", add[0].text)
        self.assertEqual(add[0].heading, "add")
        name = [c for c in chunks if "def name" in c.text][0]
        self.assertIn("@property", name.text)

    def test_csharp_and_typescript_definitions(self):
        cs = self.check(CS, 130)
        self.assertTrue(any(c.heading == "Total" and "<summary>" in c.text for c in cs), [c.heading for c in cs])
        self.assertTrue(any(c.heading == "Add" and "lines.Add(line);" in c.text for c in cs), [c.heading for c in cs])
        ts = self.check(TS, 80)
        self.assertEqual([c.heading for c in ts], ["greet", "load"])

    def test_edges(self):
        self.assertEqual(chunking.code_chunks(""), [])
        self.check("x = 1\n", 800)
        self.check("def f():\n" + "    x = 1\n" * 300, 200)
        self.check("a" * 5000, 100)
        self.assertRaises(ValueError, chunking.code_chunks, "x", 0)
        self.assertIs(chunking.STRATEGIES["code"], chunking.code_chunks)


if __name__ == "__main__":
    unittest.main()
