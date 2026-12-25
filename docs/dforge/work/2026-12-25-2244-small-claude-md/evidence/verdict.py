"""python verdict.py <phase> <verdict> [<line>[,<line>…] [<note>]]: writes the verdict of a phase's rows, or of the lines named."""
import os
import sys

path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "line-map.tsv")
phase, verdict, *rest = sys.argv[1:]
lines = set(rest[0].split(",")) if rest else None
note = rest[1] if len(rest) > 1 else ""
out = []
for raw in open(path, encoding="utf-8").read().splitlines():
    row = (raw.split("\t") + [""] * 5)[:5]
    if row[1] == phase and (lines is None or row[0] in lines):
        row[2], row[4] = verdict, note
    out.append("\t".join(row))
with open(path, "w", encoding="utf-8", newline="\n") as file:
    file.write("\n".join(out) + "\n")
