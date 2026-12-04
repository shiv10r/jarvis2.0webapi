import json
import threading
import unittest
import urllib.error
import urllib.request

from jarvis_ai import server
from jarvis_ai.app import App

TOKEN = "t" * 32


def call(app, method, path, body=None, token=TOKEN):
    raw = b"" if body is None else (body if isinstance(body, bytes) else json.dumps(body).encode())
    return app.handle(method, path, "Bearer " + token if token else "", raw)


class AppTest(unittest.TestCase):
    def setUp(self):
        self.app = App(TOKEN)
        status, _ = call(self.app, "PUT", "/projects/p1/sources/docs%2Fsetup.md", {"text": "# Setup\n\nThe server listens on port 7401.\n"})
        self.assertEqual(status, 200)

    def test_health_needs_no_token_and_says_nothing_else(self):
        self.assertEqual(call(self.app, "GET", "/health", token=""), (200, {"ok": True}))

    def test_everything_else_needs_the_token(self):
        for token in ("", "wrong", TOKEN + "x"):
            self.assertEqual(call(self.app, "POST", "/projects/p1/search", {"query": "port"}, token=token)[0], 401)

    def test_a_short_token_is_refused_at_start(self):
        with self.assertRaises(ValueError):
            App("short")

    def test_search_returns_citable_passages(self):
        status, body = call(self.app, "POST", "/projects/p1/search", {"query": "which port does the server listen on"})
        self.assertEqual(status, 200)
        self.assertTrue(body["answerable"])
        top = body["results"][0]
        self.assertEqual((top["source"], top["id"]), ("docs/setup.md", "s1"))
        self.assertIn("7401", top["text"])

    def test_an_unrelated_question_is_not_answerable(self):
        _, body = call(self.app, "POST", "/projects/p1/search", {"query": "what is the refund policy for tickets"})
        self.assertFalse(body["answerable"])

    def test_projects_are_isolated_and_sources_can_be_removed(self):
        self.assertEqual(call(self.app, "POST", "/projects/p2/search", {"query": "port"})[1]["results"], [])
        self.assertEqual(call(self.app, "GET", "/projects/p1/sources")[1], {"sources": ["docs/setup.md"]})
        self.assertEqual(call(self.app, "DELETE", "/projects/p1/sources/docs%2Fsetup.md")[1]["removed"], 1)
        self.assertEqual(call(self.app, "GET", "/projects/p1/sources")[1], {"sources": []})

    def test_bad_input_is_400_never_a_crash(self):
        cases = [
            ("POST", "/projects/p1/search", b"not json"),
            ("POST", "/projects/p1/search", b"[]"),
            ("POST", "/projects/p1/search", {"query": 5}),
            ("POST", "/projects/p1/search", {"query": "x", "limit": 999}),
            ("POST", "/projects/p1/search", {"query": "x", "mode": "magic"}),
            ("PUT", "/projects/p1/sources/a.md", {"text": "x", "strategy": "magic"}),
            ("PUT", "/projects/p1/sources/a.md", {}),
            ("PUT", "/projects/bad%20name/sources/a.md", {"text": "x"}),
        ]
        for method, path, body in cases:
            self.assertEqual(call(self.app, method, path, body)[0], 400, (method, path, body))
        self.assertEqual(call(self.app, "GET", "/nope")[0], 404)

    def test_limits(self):
        self.assertEqual(call(self.app, "PUT", "/projects/p1/sources/big.md", b"x" * 1_100_000)[0], 413)
        small = App(TOKEN, max_sources=1)
        self.assertEqual(call(small, "PUT", "/projects/p/sources/a.md", {"text": "a"})[0], 200)
        self.assertEqual(call(small, "PUT", "/projects/p/sources/a.md", {"text": "again"})[0], 200)
        self.assertEqual(call(small, "PUT", "/projects/p/sources/b.md", {"text": "b"})[0], 409)


class ServerTest(unittest.TestCase):
    def test_over_http_on_loopback_only(self):
        httpd = server.create(App(TOKEN), port=0)
        self.assertEqual(httpd.server_address[0], "127.0.0.1")
        threading.Thread(target=httpd.serve_forever, daemon=True).start()
        try:
            base = "http://127.0.0.1:%d" % httpd.server_address[1]
            with urllib.request.urlopen(base + "/health", timeout=5) as res:
                self.assertEqual(json.load(res), {"ok": True})
            request = urllib.request.Request(base + "/projects/p/search", data=b'{"query":"x"}', method="POST")
            with self.assertRaises(urllib.error.HTTPError) as refused:
                urllib.request.urlopen(request, timeout=5)
            self.assertEqual(refused.exception.code, 401)
        finally:
            httpd.shutdown()
            httpd.server_close()


if __name__ == "__main__":
    unittest.main()
