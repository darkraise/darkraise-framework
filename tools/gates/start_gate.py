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
ROADMAP = "docs/dforge/roadmaps/framework-improvement.md"
SPECS = "docs/dforge/specs/"
GATE = "tools/gates/start_gate.py"
OWNED = {
    "media": ("src/Darkraise/Imaging/", "src/Darkraise.Win32UI/Imaging/", "src/Darkraise.Imaging.Editor/"),
    "data": ("src/Darkraise/Data/", "src/Darkraise.DataProvider.EFCore", "src/Darkraise.Jobs.EFCore/"),
}
SPEC_CELL = re.compile(re.escape(SPECS) + r"[^\s`|]+\.md")
CONFIRMATION = re.compile(r'^(media|data) (\d{4}-\d{2}-\d{2}) "([^"]+)"$')


class GateError(Exception):
    pass


def run_git(repo, *args):
    try:
        return subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True, timeout=120)
    except (subprocess.TimeoutExpired, OSError) as error:
        raise GateError(f"git {' '.join(args)} failed: {error}") from None


def git(repo, *args):
    result = run_git(repo, *args)
    if result.returncode != 0:
        raise GateError(f"git {' '.join(args)} failed: {result.stderr.strip()}")
    return result.stdout


def succeeds(repo, *args):
    return run_git(repo, *args).returncode == 0


def answers(repo, *args):
    """For git commands that exit 1 for "no" and higher on an error, as `merge-base --is-ancestor` and
    `rev-parse --verify --quiet` do: an error must not read as a "no"."""
    result = run_git(repo, *args)
    if result.returncode > 1:
        raise GateError(f"git {' '.join(args)} failed: {result.stderr.strip()}")
    return result.returncode == 0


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


def show(repo, path):
    if not succeeds(repo, "cat-file", "-e", f"HEAD:{path}"):
        raise GateError(f"cannot read {path} at HEAD")
    return git(repo, "show", f"HEAD:{path}")


def table_column(text, header):
    """Every cell under the column titled `header` in the Markdown tables of `text` that have one; None when none has."""
    cells, column, found = [], None, False
    for line in text.splitlines():
        if not line.startswith("|"):
            column = None
            continue
        row = [cell.strip() for cell in line.strip().strip("|").split("|")]
        if column is None:
            column = row.index(header) if header in row else -1
            found = found or column >= 0
        elif column >= 0 and len(row) > column and not set(row[column]) <= set("-: "):
            cells.append(row[column])
    return cells if found else None


def column_of(repo, path, header):
    cells = table_column(show(repo, path), header)
    if cells is None:
        raise GateError(f"{path} has no {header} column")
    return cells


def epic_specs(repo):
    registers = [cell for cell in column_of(repo, ROADMAP, "Register") if cell not in ("", "-")]
    specs = set()
    for register in dict.fromkeys(registers):
        for cell in column_of(repo, register, "Assigned"):
            if SPECS not in cell:
                continue
            if not SPEC_CELL.fullmatch(cell):
                raise GateError(f"{register}: Assigned cell {cell} is not a bare spec path")
            specs.add(cell)
    if not specs:
        raise GateError("no epic spec named in the programme's registers")
    return sorted(specs)


def utc(seconds):
    return datetime.datetime.fromtimestamp(seconds, datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def master_reflog(repo):
    entries = []
    for line in git(repo, "reflog", "show", "--date=unix", "--format=%H%x09%gd", MASTER).splitlines():
        sha, _, selector = line.partition("\t")
        match = re.search(r"@\{(\d+)\}$", selector)
        if not match:
            raise GateError(f"unexpected reflog line: {line}")
        entries.append((sha, int(match.group(1))))
    return entries


def spec_findings(repo):
    """Yields (finding or None, judged) per epic spec in path order; raises GateError when one cannot be judged."""
    gates = git(repo, "log", "--diff-filter=A", "--format=%H", "HEAD", "--", GATE).split()
    gate = gates[-1] if gates else None
    reflog = None
    for path in epic_specs(repo):
        adds = [line.split("\t") for line in git(repo, "log", "--full-history", "--diff-filter=A", "--find-renames",
                                                  "--format=%H%x09%ct", f"{MASTER}..HEAD", "--", path).splitlines()]
        if not adds:
            if not git(repo, "log", "--diff-filter=A", "--format=%H", "HEAD", "--", path).strip():
                raise GateError(f"{path} is not in HEAD's history")
            yield None, False
            continue
        if gate is not None and succeeds(repo, "cat-file", "-e", f"{gate}:{path}"):
            yield None, False
            continue
        first, when = min(((sha, int(seconds)) for sha, seconds in adds), key=lambda add: add[1])
        reflog = master_reflog(repo) if reflog is None else reflog
        then = next((entry for entry in reflog if entry[1] < when), None)
        if then is None:
            raise GateError(f"master's reflog has no entry before {utc(when)} ({path})")
        if answers(repo, "merge-base", "--is-ancestor", then[0], first):
            yield None, True
        else:
            yield (f"spec {path}: first commit {first} at {utc(when)} lacks master {then[0]}, "
                   f"there since {utc(then[1])}"), True


def main(argv):
    parser = argparse.ArgumentParser(prog="start_gate.py", description=__doc__.splitlines()[0])
    parser.add_argument("--start", action="store_true", help="check an epic's start instead of its merge")
    parser.add_argument("--repo", type=Path, default=Path(__file__).resolve().parents[2])
    args = parser.parse_args(argv)
    failed = False
    try:
        if not answers(args.repo, "rev-parse", "--verify", "--quiet", MASTER):
            raise GateError("no master branch")
        if args.start and not answers(args.repo, "merge-base", "--is-ancestor", MASTER, "HEAD"):
            print(f"master {git(args.repo, 'rev-parse', MASTER).strip()} is not in HEAD: merge master first")
            failed = True
        findings, notes, changed = owned_findings(args.repo, read_confirmations(args.repo))
        for line in findings + notes:
            print(line)
        failed = failed or bool(findings)
        if args.start:
            if not failed:
                print(f"start gate: ready ({changed} changed paths)")
        else:
            judged = skipped = 0
            for finding, was_judged in spec_findings(args.repo):
                judged, skipped = judged + was_judged, skipped + (not was_judged)
                if finding:
                    print(finding)
                    failed = True
            if not failed:
                print(f"start gate: met ({judged} specs judged, {skipped} skipped, {changed} changed paths)")
    except GateError as error:
        sys.stdout.flush()
        print(f"start_gate: {error}", file=sys.stderr)
        return 2
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
