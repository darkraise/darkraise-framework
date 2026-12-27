#!/usr/bin/env python3
"""Compare selected test IDs and their terminal outcomes for two completed runs, the second in one journal or in several
that share no test."""

import re
import sys


ESCAPES = {"\\": "\\", "n": "\n", "r": "\r", "t": "\t"}


def unescape(match):
    char = match.group(1)
    if char not in ESCAPES:
        raise ValueError("invalid escape")
    return ESCAPES[char]


def outcomes(path):
    # JournalReader can recover a torn final line after a crash. CI requires complete runs.
    states = {}
    count = None
    with open(path, encoding="utf-8", newline="\n") as stream:
        for number, line in enumerate(stream, 1):
            if not line.endswith("\n") or "\r" in line:
                raise ValueError(f"invalid line ending on line {number}")
            fields = line[:-1].split("\t")
            if "\\" in line:
                fields = [re.sub(r"\\(.?)", unescape, field) for field in fields]
            if number == 1:
                if len(fields) != 3 or fields[:2] != ["darkraise-journal", "1"] or not re.fullmatch("[0-9]+", fields[2]):
                    raise ValueError("invalid journal header")
                count = int(fields[2])
            elif number <= count + 1:
                if len(fields) != 3 or fields[0] != "case" or fields[1] in states:
                    raise ValueError(f"invalid or duplicate case on line {number}")
                states[fields[1]] = None
            elif len(fields) == 2 and fields[0] == "start":
                uid = fields[1]
                if uid not in states or states[uid] is not None:
                    raise ValueError(f"invalid start for {uid!r} on line {number}")
                states[uid] = "started"
            elif len(fields) == 6 and fields[0] == "end":
                _, uid, outcome, ticks, _, _ = fields
                if uid not in states or states[uid] not in (None, "started"):
                    raise ValueError(f"unknown or duplicate result for {uid!r} on line {number}")
                if outcome != "Skipped" and (outcome not in ("Passed", "Failed") or states[uid] != "started"):
                    raise ValueError(f"invalid outcome {outcome!r} for {uid!r} on line {number}")
                if not re.fullmatch("[0-9]+", ticks) or int(ticks) > 2**63 - 1:
                    raise ValueError(f"invalid duration on line {number}")
                states[uid] = outcome
            else:
                raise ValueError(f"invalid event on line {number}")
    if not count or len(states) != count:
        raise ValueError("empty or incomplete journal header")
    for uid, state in states.items():
        if state in (None, "started"):
            raise ValueError(f"unfinished case {uid!r}")
    return states


def main(argv):
    if len(argv) < 2 or len(set(argv)) != len(argv):
        print("usage: ci-journal-outcomes.py <jit.journal> <native.journal>...", file=sys.stderr)
        return 2
    results = []
    for path in argv:
        try:
            results.append(outcomes(path))
        except (OSError, ValueError) as error:
            print(f"cannot compare {path}: {error}", file=sys.stderr)
            return 1
    jit, native = results[0], {}
    for path, part in zip(argv[1:], results[1:]):
        for uid in part:
            if uid in native:
                print(f"{uid!r} is in {path} and in a native journal before it", file=sys.stderr)
                return 1
        native.update(part)
    if jit != native:
        for uid in sorted(jit.keys() | native.keys()):
            if jit.get(uid) != native.get(uid):
                print(f"{uid!r} differs: JIT {jit.get(uid, 'missing')}, NativeAOT {native.get(uid, 'missing')}",
                      file=sys.stderr)
                return 1
    print(f"{len(jit)} test outcomes agree")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
