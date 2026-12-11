#!/usr/bin/env python3
"""Compare the test uids of two `--list-tests json` listings.

Usage: ci-list-uids.py <first.json> <second.json>

Exits 0 when both list the same uids in the same order. Otherwise prints the first difference, `uid <i> differs:
<a> != <b>` or `uid counts differ: <n> != <m>`, and exits 1; an unreadable listing also exits 1.
"""
import json
import sys


def uids(path):
    with open(path, encoding="utf-8") as handle:
        return [test["uid"] for test in json.load(handle)["tests"]]


def main(argv):
    if len(argv) != 2:
        print("usage: ci-list-uids.py <first.json> <second.json>", file=sys.stderr)
        return 1
    try:
        first, second = uids(argv[0]), uids(argv[1])
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"cannot read a listing: {error}", file=sys.stderr)
        return 1
    for i, (a, b) in enumerate(zip(first, second)):
        if a != b:
            print(f"uid {i} differs: {a} != {b}")
            return 1
    if len(first) != len(second):
        print(f"uid counts differ: {len(first)} != {len(second)}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
