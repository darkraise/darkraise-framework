#!/usr/bin/env python3
"""Prints each file under the register's LFS asset globs of the given gates that is still a Git LFS pointer.

lfs-pointers.py [--root DIR] (--gate G)...
Exit 0 when none is a pointer, 1 when any is, 2 on bad arguments.
"""

import argparse
import importlib.util
import os
import re
import sys

TOOLS = os.path.dirname(os.path.abspath(__file__))
PREFIX = "tests/assets/verification/"
POINTER = b"version https://git-lfs.github.com/spec/v1"


def load_include():
    spec = importlib.util.spec_from_file_location("lfs_include", os.path.join(TOOLS, "lfs-include.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def glob_regex(glob):
    parts = re.split(r"(\*\*|\*|\?)", glob)
    wildcards = {"**": ".*", "*": "[^/]*", "?": "[^/]"}
    return re.compile("".join(wildcards.get(part, re.escape(part)) for part in parts) + r"\Z")


def is_pointer(path):
    with open(path, "rb") as handle:
        head = handle.read(64)
    return head.split(b"\n", 1)[0].rstrip(b"\r") == POINTER


def pointers(root, gates):
    base = os.path.join(root, PREFIX)
    found = set()
    for glob in load_include().lfs_globs(os.path.join(base, "register.json"), gates):
        literal = re.split(r"[*?]", glob, maxsplit=1)[0].rsplit("/", 1)[0] if "/" in glob else ""
        pattern = glob_regex(glob)
        for directory, dirs, files in os.walk(os.path.join(base, literal)):
            dirs.sort()
            for name in files:
                relative = os.path.relpath(os.path.join(directory, name), base).replace(os.sep, "/")
                if pattern.match(relative) and is_pointer(os.path.join(directory, name)):
                    found.add(PREFIX + relative)
    return sorted(found)


def main(argv):
    parser = argparse.ArgumentParser(prog="lfs-pointers.py")
    parser.add_argument("--root", default=os.path.dirname(TOOLS))
    parser.add_argument("--gate", action="append", required=True, choices=["commit", "nightly", "milestone"])
    args = parser.parse_args(argv)
    found = pointers(args.root, args.gate)
    for path in found:
        print(path)
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
