#!/usr/bin/env python3
"""Compare the test uids of `--list-tests json` listings: one of a whole run, and one or more that make up another.

Usage: ci-list-uids.py <whole.json> <part.json>...

Exits 0 when the parts together list the uids of the whole, each in exactly one part and every part in the order of the
whole. Otherwise prints the first difference, `uid <uid> is in two parts: <path> and <path>`, `uid <i> differs: <a> != <b>`
or `uid counts differ: <n> != <m>`, and exits 1; an unreadable listing also exits 1.
"""
import json
import sys


def uids(path):
    with open(path, encoding="utf-8") as handle:
        return [test["uid"] for test in json.load(handle)["tests"]]


def difference(whole, parts):
    """The first difference between the whole and its parts, a dict of listings by path, or None."""
    owners = {}
    for path, listed in parts.items():
        for uid in listed:
            if owners.setdefault(uid, path) != path:
                return f"uid {uid} is in two parts: {owners[uid]} and {path}"
    at = dict.fromkeys(parts, 0)
    for i, uid in enumerate(whole):
        # A uid that no part lists is held against what the first part that has something left lists there.
        path = owners.get(uid) or next((path for path in parts if at[path] < len(parts[path])), None)
        if path is None:
            break
        listed = parts[path][at[path]] if at[path] < len(parts[path]) else None
        if listed != uid:
            return f"uid {i} differs: {uid} != {listed}"
        at[path] += 1
    count = sum(map(len, parts.values()))
    if len(whole) != count or sum(at.values()) != count:
        return f"uid counts differ: {len(whole)} != {count}"
    return None


def main(argv):
    if len(argv) < 2 or len(set(argv)) != len(argv):
        print("usage: ci-list-uids.py <whole.json> <part.json>...", file=sys.stderr)
        return 1
    try:
        whole, parts = uids(argv[0]), {path: uids(path) for path in argv[1:]}
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"cannot read a listing: {error}", file=sys.stderr)
        return 1
    found = difference(whole, parts)
    if found:
        print(found)
        return 1
    print(f"{len(whole)} uids agree")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
