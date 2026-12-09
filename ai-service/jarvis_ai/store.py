"""In-memory record store. Every call names a project; nothing crosses from one project to another.

Records are filed under the source named in the call, so replacing or deleting a source cannot miss one that is labelled differently.
"""

import threading
from dataclasses import dataclass

from .embed import cosine


@dataclass(frozen=True)
class Record:
    id: str
    source: str
    text: str
    start: int
    end: int
    heading: str
    vector: tuple


class MemoryStore:
    def __init__(self):
        self._lock = threading.Lock()
        self._projects = {}  # project -> source -> {record id: record}

    def replace_source(self, project, source, records):
        with self._lock:
            self._projects.setdefault(project, {})[source] = {r.id: r for r in records}

    def delete_source(self, project, source):
        with self._lock:
            return len(self._projects.get(project, {}).pop(source, {}))

    def records(self, project):
        with self._lock:
            return [r for by_id in self._projects.get(project, {}).values() for r in by_id.values()]

    def sources(self, project):
        with self._lock:
            return sorted(s for s, by_id in self._projects.get(project, {}).items() if by_id)

    def vector_search(self, project, vector, limit):
        if limit <= 0:
            return []
        scored = [(r.id, cosine(vector, r.vector)) for r in self.records(project)]
        scored = [item for item in scored if item[1] > 0.0]
        scored.sort(key=lambda item: (-item[1], item[0]))
        return scored[:limit]

    def get(self, project, record_id):
        with self._lock:
            for by_id in self._projects.get(project, {}).values():
                if record_id in by_id:
                    return by_id[record_id]
            return None
