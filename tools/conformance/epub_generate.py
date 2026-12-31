#!/usr/bin/env python3
"""Packs the EPUB corpus: tests/assets/verification/conformance/epub (cases/epubcheck.zip, cases.json).

epubcheck's source archive holds its tests: feature files that name a book, or one file of a book, and the messages epubcheck
has for it. cases.json holds what each scenario expects, and the archive the files, each content once (its files.json says
which scenario has which). Fonts and pictures over 60 KB are replaced, because no check reads more than their first bytes.

The differences of cases.json are written by hand: a scenario on which EpubValidator and epubcheck do not agree, and why.
They are kept when the tool runs again.

Usage: python3 tools/conformance/epub_generate.py ARCHIVE   (the archive source.json names)
"""

import collections
import hashlib
import json
import posixpath
import re
import sys
import tarfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "epub"
RESOURCES = "src/test/resources/"
LARGE = 60_000
LEVELS = {"fatal error": "fatal", "info": "usage"}


def expectations(scenario):
    """The messages a scenario expects: level, id, count."""
    expected, level = [], "error"
    for line in map(str.strip, scenario.split("\n")):
        if line.startswith("#"):
            continue
        told = re.search(
            r"(fatal error|error|warning|usage|info)s?\s+([A-Z]+-\d+\w?)(?: \([^)]*\))? (?:is|are) reported(?: (\d+) times)?", line
        )
        if told:
            expected.append((LEVELS.get(told[1], told[1]), told[2], int(told[3] or 1)))
            continue
        level = m[1] if (m := re.search(r"following (error|warning|usage|info)", line)) else level
        if row := re.match(r"\|\s*([A-Z]+-\d+\w?)\s*\|", line):
            expected.append((LEVELS.get(level, level), row[1], 1))
    counts = collections.Counter()
    for kind, message, count in expected:
        counts[f"{kind} {message}"] += count
    return {key: count for key, count in sorted(counts.items()) if count}


def scenarios(files):
    """Every scenario that names a book or a file of the tests, by its path."""
    found = {}
    for name in sorted(files):
        if not re.match(r"epub[23]/.*\.feature$", name):
            continue
        text = files[name].decode("utf-8")
        base = re.search(r"test files located at '/([^']+)'", text)
        background, *rest = re.split(r"\n\s*(?:Scenario|Example)(?: Outline)?:", text)
        for scenario in rest:
            checked = re.findall(r"[Cc]hecking (?:EPUB|file|document|[a-z ]*?)\s*'([^']+)'", scenario)
            if not checked:
                continue
            path = posixpath.join(base[1] if base else "", checked[-1])
            kind = re.search(r"configured to check ([^\n]*)", background + scenario)
            case = {"expected": expectations(scenario)}
            if name.startswith("epub2/"):
                case["isEpub2"] = True
            if kind and re.search(r"[Nn]avigation [Dd]ocument", kind[1]):
                case["isNavigation"] = True
            if not re.search(r"no (other )?(error|warning)|no other", scenario):
                case["isOpen"] = True
            if found.setdefault(path, case) != case:
                sys.exit(f"two scenarios expect different things of {path}")
    return found


def shorten(name, content, files):
    if len(content) <= LARGE or name.endswith((".epub", ".svg")):
        return content
    if name.endswith((".jpg", ".jpeg")):
        return next(files[n] for n in sorted(files) if n.endswith("/image.jpeg") and files[n][:3] == b"\xff\xd8\xff")
    return content[:4096]


def main():
    archive = Path(sys.argv[1])
    source = json.loads((ROOT / "source.json").read_text())
    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    if digest != source["sha256"]:
        sys.exit(f"{archive} has sha256 {digest}, source.json says {source['sha256']}")

    files, licence = {}, b""
    with tarfile.open(archive) as tar:
        for member in tar:
            _, _, name = member.name.partition("/")
            if member.isfile() and name.startswith(RESOURCES):
                files[name[len(RESOURCES):]] = tar.extractfile(member).read()
            elif name == "LICENSE.md":
                licence = tar.extractfile(member).read()

    cases, index, entries = {}, {}, {"LICENSE.md": licence}
    names = sorted(files)
    kept = {}
    for path, case in sorted(scenarios(files).items()):
        inside = [path] if path in files else [n for n in names if n.startswith(path + "/")]
        if not inside:
            continue
        cases[path] = case
        index[path] = {}
        for name in inside:
            content = shorten(name, files[name], files)
            entry = kept.setdefault(content, name)
            entries[entry] = content
            index[path][name[len(path) + 1:]] = entry
    entries["files.json"] = json.dumps(index, separators=(",", ":"), ensure_ascii=False).encode("utf-8")

    with zipfile.ZipFile(ROOT / "cases" / "epubcheck.zip", "w") as out:
        for name in sorted(entries):
            entry = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED
            entry.external_attr = 0o644 << 16
            out.writestr(entry, entries[name], compresslevel=9)

    old = json.loads((ROOT / "cases.json").read_text()) if (ROOT / "cases.json").exists() else {"differences": {}}
    lines = ",\n".join(f"    {json.dumps(p, ensure_ascii=False)}: {json.dumps(c)}" for p, c in cases.items())
    differences = json.dumps(old["differences"], indent=2, ensure_ascii=False).replace("\n", "\n  ")
    (ROOT / "cases.json").write_text(
        f'{{\n  "schemaVersion": 1,\n  "differences": {differences},\n  "scenarios": {{\n{lines}\n  }}\n}}\n', encoding="utf-8"
    )
    print(f"{len(cases)} scenarios, {len(entries)} files")


main()
