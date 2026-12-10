#!/usr/bin/env python3
"""Gate 11: an epic starts from master, and changes no media- or data-owned folder before that programme finished.

start_gate.py [--start] [--repo <path>]
--start: when an epic starts, HEAD must hold master, and the owned-folder check runs.
Default (the merge gate): the owned-folder check, then each epic spec's first commit must hold master as it was then.
Exit 0 green, 1 on a finding, 2 when the gate cannot judge (stderr names the cause).
"""

import argparse
import datetime
import re
import subprocess
import sys
from pathlib import Path

MASTER = "refs/heads/master"
CONFIRMATIONS = "tools/gates/finished-programmes.txt"
OWNED = {
    "media": ("src/Darkraise/Imaging/", "src/Darkraise.Win32UI/Imaging/", "src/Darkraise.Imaging.Editor/"),
    "data": ("src/Darkraise/Data/", "src/Darkraise.DataProvider.EFCore", "src/Darkraise.Jobs.EFCore/"),
}
CONFIRMATION = re.compile(r'^(media|data) (\d{4}-\d{2}-\d{2}) "([^"]+)"$')


class GateError(Exception):
    pass


def git(repo, *args):
    result = subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True, timeout=120)
    if result.returncode != 0:
        raise GateError(f"git {' '.join(args)} failed: {result.stderr.strip()}")
    return result.stdout


def succeeds(repo, *args):
    return subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True, timeout=120).returncode == 0


def malformed_reason(line):
    parts = line.split(" ", 2)
    if parts[0] not in OWNED:
        return "unknown programme"
    if len(parts) == 3 and not re.fullmatch(r"\d{4}-\d{2}-\d{2}", parts[1]):
        return "bad date"
    if len(parts) == 3 and not (len(parts[2]) >= 2 and parts[2].startswith('"') and parts[2].endswith('"')):
        return "missing quotes"
    return 'expected <programme> <YYYY-MM-DD> "<words>"'


def parse_confirmations(text):
    found = {}
    for number, line in enumerate(text.splitlines(), 1):
        if not line.strip() or line.startswith("#"):
            continue
        match = CONFIRMATION.match(line)
        if not match:
            raise GateError(f"line {number}: {malformed_reason(line)}")
        programme, date, words = match.groups()
        try:
            datetime.date.fromisoformat(date)
        except ValueError:
            raise GateError(f"line {number}: bad date") from None
        if programme in found:
            raise GateError(f"line {number}: duplicate programme {programme}")
        found[programme] = (date, words)
    return found


def read_confirmations(repo):
    if not succeeds(repo, "cat-file", "-e", f"HEAD:{CONFIRMATIONS}"):
        return {}
    try:
        return parse_confirmations(git(repo, "show", f"HEAD:{CONFIRMATIONS}"))
    except GateError as error:
        raise GateError(f"{CONFIRMATIONS} {error}") from None


def owner(path):
    return next((programme for programme, prefixes in OWNED.items() if path.startswith(prefixes)), None)


def owned_findings(repo, confirmations):
    base = git(repo, "merge-base", MASTER, "HEAD").strip()
    paths = sorted(p for p in git(repo, "diff", "-z", "--no-renames", "--name-only", base, "HEAD").split("\0") if p)
    findings, counts = [], {}
    for path in paths:
        programme = owner(path)
        if programme is None:
            continue
        if programme in confirmations:
            counts[programme] = counts.get(programme, 0) + 1
        else:
            findings.append(f"owned: {path} ({programme}, not confirmed finished)")
    notes = [f'owned: {counts[p]} paths under {p}, confirmed {confirmations[p][0]} "{confirmations[p][1]}"'
             for p in OWNED if p in counts]
    return findings, notes, len(paths)


def main(argv):
    parser = argparse.ArgumentParser(prog="start_gate.py", description=__doc__.splitlines()[0])
    parser.add_argument("--start", action="store_true", help="check an epic's start instead of its merge")
    parser.add_argument("--repo", type=Path, default=Path(__file__).resolve().parents[2])
    args = parser.parse_args(argv)
    failed = False
    try:
        if not succeeds(args.repo, "rev-parse", "--verify", "--quiet", MASTER):
            raise GateError("no master branch")
        if not args.start:
            raise GateError("default mode not yet implemented")
        if not succeeds(args.repo, "merge-base", "--is-ancestor", MASTER, "HEAD"):
            print(f"master {git(args.repo, 'rev-parse', MASTER).strip()} is not in HEAD: merge master first")
            failed = True
        findings, notes, changed = owned_findings(args.repo, read_confirmations(args.repo))
        for line in findings + notes:
            print(line)
        failed = failed or bool(findings)
        if not failed:
            print(f"start gate: ready ({changed} changed paths)")
    except GateError as error:
        sys.stdout.flush()
        print(f"start_gate: {error}", file=sys.stderr)
        return 2
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
