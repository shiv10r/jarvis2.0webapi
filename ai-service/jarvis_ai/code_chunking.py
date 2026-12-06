"""Code-aware chunking: one function or class per chunk where it fits, with its comments and decorators, named after it.

Definitions are found by line shape (Python, C#, JavaScript, TypeScript and similar), not by parsing, so it never fails on odd input:
a file with no recognisable definition is split like ordinary text.
"""

import re

# Each pattern's last group is the name. Order matters only for readability; the first match wins.
_DEFINITIONS = tuple(re.compile(p) for p in (
    r"^\s*(?:async\s+)?def\s+(\w+)",
    r"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s*\*?\s*(\w+)",
    r"^\s*(?:export\s+)?(?:const|let|var)\s+(\w+)\s*(?::[^=]+)?=\s*(?:async\s*)?(?:\([^)]*\)|\w+)\s*(?::[^=]+)?=>",
    r"^\s*(?:(?:public|private|protected|internal|export|default|static|sealed|abstract|partial|readonly)\s+)*(?:class|interface|record|enum|struct)\s+(\w+)",
    r"^\s*(?:(?:public|private|protected|internal)\s+)(?:(?:static|async|override|virtual|sealed|new|partial)\s+)*[\w<>\[\],.?]+\s+(\w+)\s*(?:<[^>]*>)?\(",
))
# Lines that belong to the definition that follows them.
_ATTACHED = re.compile(r"^\s*(?:#|//|/\*|\*|@|\[)")


def _name(line):
    for pattern in _DEFINITIONS:
        match = pattern.match(line)
        if match:
            return match.group(1)
    return None


def blocks(text):
    """(start, end, name) spans that cover the whole text; a new one starts at each definition, including the lines attached above it."""
    lines = text.splitlines(keepends=True)
    offsets, at = [], 0
    for line in lines:
        offsets.append(at)
        at += len(line)
    starts = []  # (line index, name)
    for index, line in enumerate(lines):
        name = _name(line)
        if name is None:
            continue
        first = index
        floor = starts[-1][0] + 1 if starts else 0
        while first > floor and _ATTACHED.match(lines[first - 1]):
            first -= 1
        starts.append((first, name))
    result = []
    previous, previous_name = 0, ""
    for first, name in starts:
        if offsets[first] > previous:
            result.append((previous, offsets[first], previous_name))
        previous, previous_name = offsets[first], name
    if len(text) > previous:
        result.append((previous, len(text), previous_name))
    return result
