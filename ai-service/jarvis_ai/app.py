"""The retrieval service's routes, with no web framework in them: (method, path, Authorization, body) -> (status, JSON).

Retrieved text is returned as data. The caller (the agent) decides what to do with it; nothing here follows instructions in a document.
"""

import hmac
import json
import re
from urllib.parse import unquote

from .embed import HashEmbedder
from .retrieve import MODES, Retriever
from .store import MemoryStore

MAX_BODY = 1_000_000
MAX_QUERY = 1000
MAX_LIMIT = 20
_PROJECT = re.compile(r"^[A-Za-z0-9_-]{1,64}$")


class _Bad(Exception):
    def __init__(self, status, code):
        super().__init__(code)
        self.status, self.code = status, code


class App:
    def __init__(self, token, retriever=None, max_sources=2000):
        if len(token or "") < 16:
            raise ValueError("the service token must be at least 16 characters")
        self._token = token
        self.retriever = retriever or Retriever(MemoryStore(), HashEmbedder())
        self.max_sources = max_sources

    def handle(self, method, path, authorization, body):
        try:
            if method == "GET" and path == "/health":
                return 200, {"ok": True}
            if not hmac.compare_digest((authorization or "").encode(), ("Bearer " + self._token).encode()):
                return 401, {"error": "unauthorized"}
            if len(body) > MAX_BODY:
                return 413, {"error": "too_large"}
            return self._route(method, path.split("?", 1)[0].strip("/").split("/"), body)
        except _Bad as bad:
            return bad.status, {"error": bad.code}
        except ValueError:
            return 400, {"error": "invalid_request"}

    def _route(self, method, parts, body):
        if len(parts) < 3 or parts[0] != "projects":
            raise _Bad(404, "not_found")
        project = unquote(parts[1])
        if not _PROJECT.match(project):
            raise _Bad(400, "invalid_project")
        if parts[2] == "search" and len(parts) == 3 and method == "POST":
            return self._search(project, self._object(body))
        if parts[2] == "sources" and len(parts) == 3 and method == "GET":
            return 200, {"sources": self.retriever.store.sources(project)}
        if parts[2] == "sources" and len(parts) == 4 and method in ("PUT", "DELETE"):
            source = unquote(parts[3])
            if not 0 < len(source) <= 300:
                raise _Bad(400, "invalid_source")
            if method == "DELETE":
                return 200, {"removed": self.retriever.store.delete_source(project, source)}
            return self._ingest(project, source, self._object(body))
        raise _Bad(404, "not_found")

    def _ingest(self, project, source, data):
        text, strategy = data.get("text"), data.get("strategy", "markdown")
        if not isinstance(text, str) or not isinstance(strategy, str):
            raise _Bad(400, "invalid_request")
        sources = self.retriever.store.sources(project)
        if source not in sources and len(sources) >= self.max_sources:
            raise _Bad(409, "too_many_sources")
        return 200, {"chunks": self.retriever.ingest(project, source, text, strategy=strategy)}

    def _search(self, project, data):
        query, limit, mode = data.get("query"), data.get("limit", 5), data.get("mode", "hybrid")
        if not isinstance(query, str) or len(query) > MAX_QUERY or mode not in MODES:
            raise _Bad(400, "invalid_request")
        if not isinstance(limit, int) or isinstance(limit, bool) or not 1 <= limit <= MAX_LIMIT:
            raise _Bad(400, "invalid_limit")
        found = self.retriever.search(project, query, limit=limit, mode=mode)
        results = [
            {"id": "s%d" % n, "source": r.source, "heading": r.heading, "start": r.start, "end": r.end, "text": r.text, "score": round(score, 6)}
            for n, (r, score) in enumerate(found, start=1)
        ]
        return 200, {"answerable": self.retriever.answerable(project, query, found), "results": results}

    @staticmethod
    def _object(body):
        try:
            data = json.loads(body.decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError):
            raise _Bad(400, "invalid_json") from None
        if not isinstance(data, dict):
            raise _Bad(400, "invalid_json")
        return data
