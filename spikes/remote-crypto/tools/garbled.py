#!/usr/bin/env python3
"""Counts the lines of a JIT listing that two threads wrote at once.

  garbled.py <listing>

The runtime writes DOTNET_JitStdOutFile from the thread that compiles a method, and the background tiering thread
compiles while the main thread does, so their output can interleave inside a line. Such a line is no longer one of
the forms the JIT prints. Prints the count; with -v also the lines. Exit 0 always.
"""
import re
import sys

FORMS = re.compile(
    r"""^(
      \s*$                                      # blank
    | ;.*                                       # a comment or a method header
    | G_M\d+_IG\d+:\s*(;;.*)?$                  # a block label
    | \s+\d+:\ JIT\ compiled\ .*\]$             # a line of the summary
    | \s{7}[a-z][a-z0-9]*(\s+.*)?$              # an instruction
    | RWD\d+.*                                  # read-only data
    | \s+d[bwdq]\s.*
    )""",
    re.X,
)
SUMMARY = re.compile(r"^\s+\d+: JIT compiled ")
BROKEN = re.compile(r"\b(mov|cmp|add|lea) +\1\b|\[ [a-z]|, \[$|ptr ,")


def garbled(lines):
    found = []
    for number, line in enumerate(lines, 1):
        line = line.rstrip("\r")
        if not FORMS.match(line) or ("JIT compiled" in line and not SUMMARY.match(line)) or BROKEN.search(line):
            found.append((number, line))
    return found


def main(argv):
    verbose = "-v" in argv
    paths = [a for a in argv if a != "-v"]
    if len(paths) != 1:
        print("usage: garbled.py [-v] <listing>", file=sys.stderr)
        return 2
    with open(paths[0], encoding="utf-8", errors="replace") as handle:
        found = garbled(handle.read().split("\n"))
    print(len(found))
    if verbose:
        for number, line in found:
            print(f"{number}: {line}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
