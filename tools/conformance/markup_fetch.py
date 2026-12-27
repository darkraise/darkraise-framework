#!/usr/bin/env python3
"""Fetches the HTML and Markdown corpora: tests/assets/verification/conformance/html and .../markdown.

The files are those of the projects that define the formats, unchanged and pinned to a commit or a tag, with their
licences: the parser tests of web-platform-tests and html5lib, and the examples and regression tests of cmark and cmark-gfm.
Each corpus is one archive (cases/<name>.zip), and source.json names the origin and the SHA-256 of every file in it.

Usage: python3 tools/conformance/markup_fetch.py [--check]
       (--check fetches the files again and compares them with the committed archives; exit 1 when one differs)
"""

import argparse
import hashlib
import io
import json
import sys
import urllib.request
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance"
WPT = "8746bafe086e036b5e5be028ac200e4a595ef3d0"
HTML5LIB = "c5495c539ca8a79c3c5107f5f14010bcff9a35d5"
TREES = (
    "adoption01 adoption02 blocks comments01 doctype01 domjs-unsafe entities01 entities02 foreign-fragment html5test-com "
    "inbody01 isindex main-element math menuitem-element namespace-sensitivity noscript01 pending-spec-changes "
    "pending-spec-changes-plain-text-unsafe plain-text-unsafe quirks01 ruby scriptdata01 search-element svg tables01 "
    "template tests1 tests10 tests11 tests12 tests14 tests15 tests16 tests17 tests18 tests19 tests2 tests20 tests21 "
    "tests22 tests23 tests24 tests25 tests26 tests3 tests4 tests5 tests6 tests7 tests8 tests9 tests_innerHTML_1 "
    "tricky01 void-in-phrasing webkit01 webkit02"
).split()
TOKENS = (
    "contentModelFlags domjs entities escapeFlag namedEntities numericEntities pendingSpecChanges test1 test2 test3 test4 "
    "unicodeChars unicodeCharsProblematic"
).split()

CORPORA = {
    "html": [
        {
            "name": "web-platform-tests (html/syntax/parsing/resources)",
            "version": WPT,
            "url": f"https://raw.githubusercontent.com/web-platform-tests/wpt/{WPT}/",
            "licence": "BSD-3-Clause (trees/LICENSE.md)",
            "files": {
                "trees/LICENSE.md": "LICENSE.md",
                **{f"trees/{name}.dat": f"html/syntax/parsing/resources/{name}.dat" for name in TREES},
            },
        },
        {
            "name": "html5lib-tests (tokenizer)",
            "version": HTML5LIB,
            "url": f"https://raw.githubusercontent.com/html5lib/html5lib-tests/{HTML5LIB}/",
            "licence": "MIT (tokens/LICENSE)",
            "files": {
                "tokens/LICENSE": "LICENSE",
                **{f"tokens/{name}.test": f"tokenizer/{name}.test" for name in TOKENS},
            },
        },
    ],
    "markdown": [
        {
            "name": "cmark, with the examples of the CommonMark specification 0.31.2",
            "version": "0.31.2",
            "url": "https://raw.githubusercontent.com/commonmark/cmark/0.31.2/",
            "licence": "BSD-2-Clause; spec.txt CC-BY-SA-4.0, (C) 2014-2024 John MacFarlane (cmark/COPYING)",
            "files": {
                "cmark/COPYING": "COPYING",
                **{f"cmark/{name}.txt": f"test/{name}.txt" for name in ("spec", "regression", "smart_punct")},
            },
        },
        {
            "name": "cmark-gfm, with the examples of the GitHub Flavored Markdown specification 0.29",
            "version": "0.29.0.gfm.13",
            "url": "https://raw.githubusercontent.com/github/cmark-gfm/0.29.0.gfm.13/",
            "licence": "BSD-2-Clause; spec.txt CC-BY-SA-4.0, (C) 2014-2019 John MacFarlane, GitHub (gfm/COPYING)",
            "files": {
                "gfm/COPYING": "COPYING",
                **{f"gfm/{name}.txt": f"test/{name}.txt" for name in ("spec", "extensions")},
            },
        },
    ],
}


def fetch(url):
    request = urllib.request.Request(url, headers={"User-Agent": "generic-client"})
    with urllib.request.urlopen(request, timeout=60) as answer:
        return answer.read()


def pack(files):
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for name in sorted(files):
            archive.writestr(zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0)), files[name], zipfile.ZIP_DEFLATED, 9)
    return out.getvalue()


def main():
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("--check", action="store_true")
    check = parser.parse_args().check
    wrong = 0
    for corpus, sources in CORPORA.items():
        files, described = {}, []
        for source in sources:
            fetched = {name: fetch(source["url"] + path) for name, path in source["files"].items()}
            files |= fetched
            described.append(
                {key: source[key] for key in ("name", "version", "url", "licence")}
                | {"sha256": {name: hashlib.sha256(data).hexdigest() for name, data in sorted(fetched.items())}}
            )
        target = ROOT / corpus / "cases" / f"{corpus}.zip"
        if check:
            with zipfile.ZipFile(target) as archive:
                committed = {name: archive.read(name) for name in archive.namelist()}
            different = sorted(name for name in files.keys() | committed.keys() if files.get(name) != committed.get(name))
            print(f"{corpus}: {len(files)} files, {len(different)} differ {' '.join(different)}".rstrip())
            wrong += len(different)
            continue
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(pack(files))
        text = json.dumps(
            {"schemaVersion": 1, "set": "commit", "sources": described, "origin": "tools/conformance/markup_fetch.py"}, indent=2
        )
        (ROOT / corpus / "source.json").write_text(text + "\n")
        print(f"{corpus}: {len(files)} files, {target.stat().st_size:,} bytes")
    return 1 if wrong else 0


if __name__ == "__main__":
    sys.exit(main())
