"""Holds line-map.tsv to the CLAUDE.md of the base commit: every non-empty line has a place.

python check_map.py --base <sha> [--phase <n>]

A row is `line<TAB>phase<TAB>verdict<TAB>file<TAB>note`. Verdicts: moved (the file has the line word for word, at least as
often as rows send that text there), reworded and elsewhere (the file has every backticked name and every number of the line,
but for those the note lists after `dropped: `, separated by ` | `, with the reason after ` -- `), dropped (the note is the reason).
"""
import argparse
import collections
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *[".."] * 5))
VERDICTS = {"moved", "reworded", "elsewhere", "dropped"}


def tokens(line):
    names = re.findall(r"`([^`]+)`", line)
    rest = re.sub(r"`[^`]+`", " ", line)
    return names, re.findall(r"\d+(?:[.,:-]\d+)*", rest)


def missing(line, text):
    names, numbers = tokens(line)
    lost = [name for name in names if name not in text]
    return lost + [n for n in numbers if not re.search(rf"(?<![\d.,]){re.escape(n)}(?!\d|[.,]\d)", text)]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", required=True)
    parser.add_argument("--phase")
    args = parser.parse_args()
    old = subprocess.run(["git", "show", f"{args.base}:CLAUDE.md"], cwd=ROOT, capture_output=True, check=True)
    old = old.stdout.decode("utf-8").split("\n")
    errors, rows, texts = [], {}, {}

    def text_of(file):
        if file not in texts:
            path = os.path.join(ROOT, file)
            texts[file] = open(path, encoding="utf-8").read() if file and os.path.isfile(path) else None
        return texts[file]

    with open(os.path.join(HERE, "line-map.tsv"), encoding="utf-8") as map_file:
        for raw in map_file.read().splitlines():
            line, phase, verdict, file, note = (raw.split("\t") + [""] * 5)[:5]
            if int(line) in rows:
                errors.append(f"line {line}: two rows")
            rows[int(line)] = (phase, verdict, file, note)
    for number, text in enumerate(old, 1):
        if text.strip() and number not in rows:
            errors.append(f"line {number}: no row: {text[:80]}")
    sent = collections.Counter()
    for number, (phase, verdict, file, note) in sorted(rows.items()):
        if number > len(old) or not old[number - 1].strip():
            errors.append(f"line {number}: a row for an empty line")
            continue
        if not phase:
            errors.append(f"line {number}: no phase")
        if not file and verdict != "dropped":
            errors.append(f"line {number}: no file")
        if args.phase and phase != args.phase:
            continue
        if verdict not in VERDICTS:
            errors.append(f"line {number}: no verdict")
            continue
        text = old[number - 1].rstrip()
        if verdict == "dropped":
            if not note.strip():
                errors.append(f"line {number}: dropped without a reason")
            continue
        if text_of(file) is None:
            errors.append(f"line {number}: {file} is missing")
        elif verdict == "moved":
            sent[file, text] += 1
        else:
            named, _, reason = note.partition("dropped: ")[2].partition(" -- ")
            named = [name for name in named.split(" | ") if name]
            if named and not reason.strip():
                errors.append(f"line {number}: names dropped without a reason")
            lost = [name for name in missing(text, text_of(file)) if name not in named]
            if lost:
                errors.append(f"line {number}: {verdict}, not in {file}: {', '.join(lost)}")
    for (file, text), count in sent.items():
        held = sum(1 for line in text_of(file).split("\n") if line.rstrip() == text)
        if held < count:
            errors.append(f"{file}: has {held} of {count}: {text[:80]}")
    for error in errors:
        print(error)
    judged = [row for row in rows.values() if not args.phase or row[0] == args.phase]
    counts = collections.Counter(row[1] or "no verdict" for row in judged)
    print(f"{len(rows)} rows, {len(judged)} judged: {dict(counts)}; {len(errors)} errors")
    if args.phase and not judged:
        print(f"no row has the phase {args.phase}")
        return 1
    return 1 if errors else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
