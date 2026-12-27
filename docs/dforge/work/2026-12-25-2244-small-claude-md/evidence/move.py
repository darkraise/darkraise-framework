"""Writes the guides of one phase from layouts/ and takes their lines out of the root.

python move.py --base <sha> --phase <n>

layouts/<phase>-<name>.md starts with the guide's path; a line `@@ 12-20,31` stands for those lines of the base's CLAUDE.md,
copied by number. Until phase 6 the root is the base without the lines of the phases done, plus the map in layouts/map.md.
"""
import argparse
import glob
import os
import re
import subprocess

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, *[".."] * 5))


def write(path, lines):
    os.makedirs(os.path.dirname(os.path.join(ROOT, path)) or ROOT, exist_ok=True)
    with open(os.path.join(ROOT, path), "w", encoding="utf-8", newline="\n") as file:
        file.write("\n".join(lines).rstrip("\n") + "\n")
    print(path, os.path.getsize(os.path.join(ROOT, path)))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", required=True)
    parser.add_argument("--phase", type=int, required=True)
    args = parser.parse_args()
    old = subprocess.run(["git", "show", f"{args.base}:CLAUDE.md"], cwd=ROOT, capture_output=True, check=True)
    old = old.stdout.decode("utf-8").split("\n")
    for layout in sorted(glob.glob(os.path.join(HERE, "layouts", f"{args.phase}-*.md"))):
        path, *body = open(layout, encoding="utf-8").read().split("\n")
        lines = []
        for line in body:
            if match := re.fullmatch(r"@@ ([\d,-]+)", line):
                for part in match[1].split(","):
                    first, _, last = part.partition("-")
                    lines += old[int(first) - 1 : int(last or first)]
            else:
                lines.append(line)
        write(path, lines)
    if args.phase == 6:
        return
    gone = set()
    for raw in open(os.path.join(HERE, "line-map.tsv"), encoding="utf-8").read().splitlines():
        line, phase, _, file, _ = (raw.split("\t") + [""] * 5)[:5]
        if int(phase) <= args.phase and file != "CLAUDE.md":
            gone.add(int(line))
    root = []
    for number, line in enumerate(old, 1):
        if number in gone or (not line.strip() and root and not root[-1].strip()):
            continue
        root.append(line)
        if number == 4:
            root += open(os.path.join(HERE, "layouts", "map.md"), encoding="utf-8").read().rstrip("\n").split("\n") + [""]
    write("CLAUDE.md", root)


if __name__ == "__main__":
    main()
