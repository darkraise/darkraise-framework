#!/usr/bin/env python3
"""Packs TeX hyphenation patterns for src/Darkraise/Text/Hyphenation.

Usage: generate.py TEX_FOLDER

TEX_FOLDER holds the hyph-*.tex files of https://github.com/hyphenation/tex-hyphen
(hyph-utf8/tex/generic/hyph-utf8/patterns/tex). Only languages whose patterns are under the MIT, a BSD or the
all-permissive licence are packed; THIRD-PARTY-NOTICES.md names their authors.

Each packed file is gzipped UTF-8: a line "left right" with the fewest letters before and after a hyphen, a line of
patterns and a line of words with their hyphens, each separated by spaces.
"""

import gzip
import pathlib
import re
import sys

LANGUAGES = {
    "da": "da",
    "de": "de-1996",
    "el": "el-monoton",
    "en": "en-us",
    "en-gb": "en-gb",
    "es": "es",
    "et": "et",
    "fr": "fr",
    "it": "it",
    "la": "la",
    "lt": "lt",
    "nl": "nl",
    "no": "no",
    "pl": "pl",
    "pt": "pt",
    "sk": "sk",
    "sl": "sl",
    "uk": "uk",
}

# Files that leave out the fewest letters, which the TeX distributions give apart from them.
MINIMUMS = {"no": (2, 2)}


def words(text: str, command: str) -> list[str]:
    found = re.search(r"\\" + command + r"\s*\{([^}]*)\}", text)
    return found.group(1).split() if found else []


def minimums(comments: str, name: str) -> tuple[int, int]:
    found = re.search(r"typesetting:\s*%?\s*left:\s*(\d+)\s*%?\s*right:\s*(\d+)", comments) or re.search(
        r"left:\s*(\d+)\s*%?\s*right:\s*(\d+)", comments
    )
    if found:
        return int(found.group(1)), int(found.group(2))
    return MINIMUMS[name]


def pack(source: pathlib.Path, name: str) -> bytes:
    text = source.read_text(encoding="utf-8")
    body = "\n".join(line.split("%", 1)[0] for line in text.splitlines())
    comments = "\n".join(line for line in text.splitlines() if line.startswith("%"))
    left, right = minimums(comments, name)
    patterns, exceptions = words(body, "patterns"), words(body, "hyphenation")
    if len(patterns) < 50:
        raise SystemExit(f"{source}: only {len(patterns)} patterns")
    packed = f"{left} {right}\n{' '.join(patterns)}\n{' '.join(exceptions)}\n"
    print(f"{name}: {left}/{right}, {len(patterns)} patterns, {len(exceptions)} words")
    return gzip.compress(packed.encode("utf-8"), 9, mtime=0)


def main() -> None:
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    folder = pathlib.Path(__file__).resolve().parents[2] / "src/Darkraise/Text/Hyphenation/Patterns"
    folder.mkdir(parents=True, exist_ok=True)
    for name, source in LANGUAGES.items():
        (folder / f"{name}.gz").write_bytes(pack(pathlib.Path(sys.argv[1]) / f"hyph-{source}.tex", name))


if __name__ == "__main__":
    main()
