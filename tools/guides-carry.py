#!/usr/bin/env python3
"""After a merge that kept the small CLAUDE.md: what the other side changed in its own and no guide has yet.

Usage: python3 tools/guides-carry.py <merge base> <other side>
Compares CLAUDE.md of the two commits, and holds the guides of the working tree against it: the root CLAUDE.md, those in the
folders and docs/guides/. Prints each line that side added and no guide has, with the guide its old section became (the table
of docs/guides/README.md), and each line it removed that a guide still has. It changes nothing.
A line that both sides changed counts as held when one guide has all its backticked names and numbers; it is printed, because
its other words are for a person to compare.
Exit 0 when nothing is left, 1 while something is, 2 on bad arguments.
"""

import collections
import difflib
import os
import re
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TABLE = "docs/guides/README.md"


def git(*args):
    run = subprocess.run(["git", *args], cwd=ROOT, capture_output=True, encoding="utf-8")
    if run.returncode:
        print(f"guides-carry: git {' '.join(args)}: {run.stderr.strip()}", file=sys.stderr)
        sys.exit(2)
    return run.stdout


def read_guides():
    # With the files that are not added yet: a guide just written for a carried section counts.
    listed = git("ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", "*.md")
    paths = [path for path in listed.split("\0") if path]
    paths = [path for path in paths if os.path.basename(path) == "CLAUDE.md" or path.startswith("docs/guides/")]
    guides = {}
    for path in paths:
        if path != TABLE and os.path.isfile(os.path.join(ROOT, path)):
            with open(os.path.join(ROOT, path), encoding="utf-8") as file:
                guides[path] = file.read()
    return guides


def read_table():
    """The rows `| old section | guides |`, by the section's heading."""
    if not os.path.isfile(os.path.join(ROOT, TABLE)):
        return {}
    with open(os.path.join(ROOT, TABLE), encoding="utf-8") as file:
        rows = re.findall(r"^\| (.+?) \| (.+?) \|$", file.read(), re.MULTILINE)
    return dict(rows)


def sections(lines):
    """For each line its headings so far, the nearest first; a # inside a code block is no heading."""
    seen, fenced, result = [], False, []
    for line in lines:
        if line.lstrip().startswith("```"):
            fenced = not fenced
        elif not fenced and (match := re.match(r"#+ (.+)", line)):
            seen = [match.group(1).strip(), *seen]
        result.append(seen)
    return result


def names_and_numbers(line):
    names = [f"`{name}`" for name in re.findall(r"`([^`]+)`", line)]
    return names + re.findall(r"\d+(?:[.,:-]\d+)*", re.sub(r"`[^`]+`", " ", line))


def missing(line, text):
    lost = []
    for name in names_and_numbers(line):
        held = name in text if name.startswith("`") else re.search(rf"(?<![\d.,]){re.escape(name)}(?!\d|[.,]\d)", text)
        if not held and name not in lost:
            lost.append(name)
    return lost


def changes(old, new):
    """Pairs of a removed and an added line; one of them is None when the other has no counterpart."""
    # A line that only moved is in both files.
    gone = collections.Counter(map(str.strip, old))
    came = collections.Counter(map(str.strip, new))
    for tag, a, b, c, d in difflib.SequenceMatcher(None, old, new, autojunk=False).get_opcodes():
        if tag == "equal":
            continue
        removed = [line for line in old[a:b] if line.strip() and not came[line.strip()]]
        added = [n for n in range(c, d) if new[n].strip() and came[new[n].strip()] > gone[new[n].strip()]]
        pairs = {}
        likeness = [
            (difflib.SequenceMatcher(None, line, new[n], autojunk=False).ratio(), i, n) for i, line in enumerate(removed) for n in added
        ]
        for ratio, i, n in sorted(likeness, reverse=True):
            if ratio >= 0.5 and i not in pairs.values() and n not in pairs:
                pairs[n] = i
        yield from ((removed[i], None) for i in range(len(removed)) if i not in pairs.values())
        yield from ((removed[pairs[n]] if n in pairs else None, n) for n in added)


def main(argv):
    if len(argv) != 2 or any(arg.startswith("-") for arg in argv):
        print(__doc__.strip(), file=sys.stderr)
        return 2
    old, new = (git("show", f"{commit}:CLAUDE.md").split("\n") for commit in argv)
    guides, table = read_guides(), read_table()
    lines_of = {path: [line.strip() for line in text.split("\n")] for path, text in guides.items()}
    headings = sections(new)

    def holder(line):
        """`path:number` of a guide that has the line word for word."""
        return next((f"{path}:{lines.index(line.strip()) + 1}" for path, lines in lines_of.items() if line.strip() in lines), None)

    def place(number):
        under = headings[number][0] if headings[number] else "the top"
        guide = next((table[heading] for heading in headings[number] if heading in table), None)
        return f'{guide or "a guide (no row of its table fits)"}, was under "{under}"'

    left = 0
    for removed, number in changes(old, new):
        added = None if number is None else new[number]
        still = holder(removed) if removed else None
        if added is None or holder(added):
            if still:
                left += 1
                print(f"remove from {still}\n  - {removed}\n")
        elif still:
            left += 1
            print(f"in {still}, put the second line for the first\n  - {removed}\n  + {added}\n")
        elif removed and names_and_numbers(added):
            path, lost = min(((path, missing(added, text)) for path, text in guides.items()), key=lambda item: len(item[1]))
            if lost:
                left += 1
                print(f"add to {place(number)}; both sides changed it, missing in {path}: {', '.join(lost)}\n  - {removed}\n  + {added}\n")
            else:
                print(f"held by its names alone in {path}, compare the words\n  - {removed}\n  + {added}\n")
        else:
            left += 1
            print(f"add to {place(number)}\n  + {added}\n")
    print(f"{left} left" if left else "nothing left")
    return 1 if left else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main(sys.argv[1:]))
