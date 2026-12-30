#!/usr/bin/env python3
"""Gate 4: every fuzz target's current code has had at least one clean hour (3600 CPU-seconds, zero findings).

fuzz_floor.py [--repo <path>]
Exit 0 when every target meets the floor, 1 when one is below it, 2 on a harness error (stderr names it).
"""

import argparse
import importlib.util
import json
import math
import subprocess
import sys
from pathlib import Path

FLOOR = 3600
REGISTER = Path("tests/assets/verification/register.json")
STORE = Path("tests/assets/verification/fuzz")


class GateError(Exception):
    pass


def load_run():
    # Always this checkout's run.py: the repository being checked need not hold tools/ (the tests' fixtures do not).
    path = Path(__file__).resolve().parents[1] / "fuzz" / "run.py"
    spec = importlib.util.spec_from_file_location("fuzz_run", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def git(repo, *args):
    return subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True, timeout=120)


def head_objects(repo):
    # One listing for every ledger line: a git process for each path of each line took many minutes.
    listing = git(repo, "ls-tree", "-r", "-t", "-z", "HEAD")
    if listing.returncode != 0:
        raise GateError(f"git ls-tree failed: {listing.stderr.strip()}")
    entries = (entry.split("\t", 1) for entry in listing.stdout.split("\0") if entry)
    return {path: meta.split()[2] for meta, path in entries}


def read_json(path, what):
    try:
        with open(path, encoding="utf-8") as handle:
            return json.load(handle)
    except json.JSONDecodeError as error:
        raise GateError(f"{what} is not valid JSON: {error}") from error
    except (OSError, UnicodeDecodeError) as error:
        raise GateError(f"{what} cannot be read: {error}") from error


def targets(repo):
    register = read_json(repo / REGISTER, str(REGISTER))
    ids = [a["id"][len("fuzz."):] for a in register.get("assets", []) if str(a.get("id", "")).startswith("fuzz.")]
    if not ids:
        raise GateError(f"{REGISTER} has no fuzz. asset")
    return ids


def ledger_lines(repo, run, target):
    path = repo / STORE / target / "campaigns.jsonl"
    if not path.exists():
        return []
    lines = []
    try:
        with open(path, encoding="utf-8") as handle:
            for number, text in enumerate(handle, 1):
                if not text.strip():
                    continue
                try:
                    line = json.loads(text)
                except json.JSONDecodeError as error:
                    raise GateError(f"{path.relative_to(repo)} line {number} is not valid JSON: {error}") from error
                if not run.valid_attempt(line.get("runAttempt")):
                    raise GateError(f"{path.relative_to(repo)} line {number}: runAttempt {line.get('runAttempt')!r} "
                                    "is not a positive integer")
                lines.append(line)
    except (OSError, UnicodeDecodeError) as error:
        raise GateError(f"{path.relative_to(repo)} cannot be read: {error}") from error
    return lines


def unique_runs(run, target, lines):
    runs = {}
    for line in lines:
        attempt = run.attempt_of(line)
        seen = runs.setdefault((line["runId"], attempt), line)
        if any(seen[key] != line[key] for key in ("codeHash", "cpuSeconds", "findings")):
            raise GateError(f"{target}: two ledger lines for runId {line['runId']} attempt {attempt} disagree")
    return list(runs.values())


def valid_lines(objects, run, target, lines, out):
    valid = []
    for line in lines:
        paths = line.get("sourcePaths") or []
        if not paths:
            continue
        missing = [p for p in paths if p.rstrip("/") not in objects]
        attempt = f" attempt {line['runAttempt']}" if line.get("runAttempt") is not None else ""
        for path in missing:
            out.append(f"{target}: {path} missing at HEAD (line {line['runId']}{attempt} not counted)")
        if not missing and run.hash_of_ids(objects[p.rstrip("/")] for p in paths) == line["codeHash"]:
            valid.append(line)
    return valid


def require_clean(repo, target, valid):
    paths = sorted({p for line in valid for p in line["sourcePaths"]})
    if not paths:
        return
    status = git(repo, "status", "--porcelain", "--", *paths)
    if status.returncode != 0:
        raise GateError(f"git status failed: {status.stderr.strip()}")
    if status.stdout.strip():
        changed = ", ".join(entry[3:] for entry in status.stdout.splitlines())
        raise GateError(f"{target}: uncommitted changes under its source paths: {changed}")


def verdict(target, valid):
    if not valid:
        return False, f"{target}: below floor — no valid ledger line"
    if any(line["findings"] > 0 for line in valid):
        return False, f"{target}: below floor — findings at the current hash"
    seconds = sum(line["cpuSeconds"] for line in valid)
    if seconds < FLOOR:
        return False, f"{target}: below floor — {math.floor(seconds)} s of {FLOOR}"
    return True, f"{target}: {seconds:.1f} s at {valid[0]['codeHash'][:7]}"


def main(argv):
    parser = argparse.ArgumentParser(prog="fuzz_floor.py")
    parser.add_argument("--repo", default=".")
    args = parser.parse_args(argv)
    repo = Path(args.repo).resolve()
    out = []
    met = True
    try:
        run = load_run()
        ids = targets(repo)
        objects = head_objects(repo)
        for target in ids:
            valid = valid_lines(objects, run, target, unique_runs(run, target, ledger_lines(repo, run, target)), out)
            require_clean(repo, target, valid)
            ok, line = verdict(target, valid)
            met = met and ok
            out.append(line)
    except GateError as error:
        print(f"fuzz_floor: {error}", file=sys.stderr)
        return 2
    if met:
        out.append(f"fuzz floor: met ({len(ids)} targets)")
    print("\n".join(out))
    return 0 if met else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
