"""Text chunking strategies that always preserve source offsets."""

import re
from dataclasses import dataclass

from . import code_chunking


@dataclass(frozen=True)
class Chunk:
    text: str
    start: int
    end: int
    heading: str = ""


def fixed_chunks(text, size=800, overlap=100):
    if size <= 0 or overlap < 0 or overlap >= size:
        raise ValueError("size must be > 0 and 0 <= overlap < size")
    if not text:
        return []
    step = size - overlap
    chunks = []
    start = 0
    n = len(text)
    while start < n:
        end = min(start + size, n)
        chunks.append(Chunk(text[start:end], start, end))
        if end >= n:
            break
        start += step
    return chunks


_SEPARATORS = [
    "\r\n\r\n",
    "\n\n",
    "\r\r",
    "\r\n",
    "\n",
    "\r",
    ". ",
    "? ",
    "! ",
    " ",
]


def _split_keep(text, sep):
    parts = []
    i = 0
    n = len(text)
    while True:
        j = text.find(sep, i)
        if j == -1:
            if i < n:
                parts.append(text[i:])
            return parts
        parts.append(text[i:j + len(sep)])
        i = j + len(sep)


def _split_spans(text, base, seps, size):
    if not text:
        return []
    if len(text) <= size:
        return [(base, base + len(text))]
    for idx, sep in enumerate(seps):
        parts = _split_keep(text, sep)
        if len(parts) > 1:
            spans = []
            offset = base
            for part in parts:
                spans.extend(_split_spans(part, offset, seps[idx + 1:], size))
                offset += len(part)
            return spans
    spans = []
    i = 0
    n = len(text)
    while i < n:
        spans.append((base + i, base + min(i + size, n)))
        i += size
    return spans


def _merge_spans(spans, size):
    merged = []
    for start, end in spans:
        if merged and end - merged[-1][0] <= size:
            merged[-1] = (merged[-1][0], end)
        else:
            merged.append((start, end))
    return merged


def recursive_chunks(text, size=800):
    if size <= 0:
        raise ValueError("size must be > 0")
    if not text:
        return []
    spans = _split_spans(text, 0, _SEPARATORS, size)
    spans = _merge_spans(spans, size)
    return [Chunk(text[s:e], s, e) for s, e in spans]


_HEADING_RE = re.compile(r"^(#{1,6})\s+(.*?)\s*$")


def _sections(text):
    sections = []
    stack = []
    in_fence = False
    cur_start = 0
    cur_heading = ""
    offset = 0
    for line in text.splitlines(keepends=True):
        stripped = line.strip()
        if stripped.startswith("```"):
            in_fence = not in_fence
        elif not in_fence:
            match = _HEADING_RE.match(line.rstrip("\r\n"))
            if match:
                if offset > cur_start:
                    sections.append((cur_start, offset, cur_heading))
                level = len(match.group(1))
                title = match.group(2).strip()
                while stack and stack[-1][0] >= level:
                    stack.pop()
                stack.append((level, title))
                cur_heading = " > ".join(t for _, t in stack)
                cur_start = offset
        offset += len(line)
    if offset > cur_start:
        sections.append((cur_start, offset, cur_heading))
    return sections


def markdown_chunks(text, size=800):
    if size <= 0:
        raise ValueError("size must be > 0")
    if not text:
        return []
    chunks = []
    for start, end, heading in _sections(text):
        section = text[start:end]
        if end - start <= size:
            chunks.append(Chunk(section, start, end, heading))
            continue
        for c in recursive_chunks(section, size):
            chunks.append(
                Chunk(c.text, start + c.start, start + c.end, heading)
            )
    return chunks


def code_chunks(text, size=800):
    """One definition per chunk where it fits (neighbours are not merged); a longer one is split like ordinary text and keeps its name."""
    if size <= 0:
        raise ValueError("size must be > 0")
    chunks = []
    for start, end, name in code_chunking.blocks(text):
        if end - start <= size:
            chunks.append(Chunk(text[start:end], start, end, name))
            continue
        for part in recursive_chunks(text[start:end], size):
            chunks.append(Chunk(part.text, start + part.start, start + part.end, name))
    return chunks


STRATEGIES = {
    "fixed": fixed_chunks,
    "recursive": recursive_chunks,
    "markdown": markdown_chunks,
    "code": code_chunks,
}
