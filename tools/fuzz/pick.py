#!/usr/bin/env python3
"""Choose the fuzz targets of a nightly run.

pick.py [--repo <path>] [--rotate YYYY-MM-DD]
Prints a JSON list of target ids: every registered target whose newest result at its current code is not a clean hour,
and with --rotate one seventh of the targets, a different seventh on each of seven days in a row.

A target's code is the hash of the source paths its newest ledger line names; its own target file is one of them, so a
changed list of paths changes the hash too. Results are the ledgers (campaigns.jsonl) and the fuzz jobs of the last
nightly runs, read with gh. A target without a ledger, or one no result covers, counts as changed, so a missing answer
runs more campaigns, never fewer.
"""

import argparse
import datetime
import hashlib
import json
import re
import subprocess
import sys
from collections import defaultdict
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "gates"))

import fuzz_floor  # noqa: E402

FLOOR = 3600
RUNS = 14
JOB = re.compile(r"^fuzz \((?P<target>[a-z0-9-]+)\) / fuzz$")


def source_paths(lines):
    lines = [line for line in lines if line.get("sourcePaths")]
    return max(lines, key=lambda line: line["startedAt"])["sourcePaths"] if lines else None


def code_at(repo, commit, paths):
    """run.py's code hash at any commit, or None when the commit or one of the paths is not there."""
    result = fuzz_floor.git(repo, "rev-parse", *[f"{commit}:{path}" for path in paths])
    return hashlib.sha256("\n".join(result.stdout.split()).encode("utf-8")).hexdigest() if result.returncode == 0 else None


def gh(path):
    result = subprocess.run(["gh", "api", f"repos/{{owner}}/{{repo}}/actions/{path}"], capture_output=True, text=True, timeout=60)
    if result.returncode != 0:
        raise OSError(result.stderr.strip())
    return json.loads(result.stdout)


def jobs_of(run):
    first = gh(f"runs/{run['id']}/jobs?per_page=100")
    jobs = first["jobs"]
    for page in range(2, first["total_count"] // 100 + 2):
        jobs += gh(f"runs/{run['id']}/jobs?per_page=100&page={page}")["jobs"]
    return jobs


def nightly_results():
    """(target, commit, finished at, clean) of every finished fuzz job of the last nightly runs."""
    runs = gh(f"workflows/nightly.yml/runs?per_page={RUNS}&status=completed")["workflow_runs"]
    results = []
    with ThreadPoolExecutor(8) as pool:
        for run, jobs in zip(runs, pool.map(jobs_of, runs)):
            for job in jobs:
                match = JOB.match(job["name"])
                if match and job["conclusion"] in ("success", "failure"):
                    results.append((match["target"], run["head_sha"], job["completed_at"], job["conclusion"] == "success"))
    return results


def choose(repo, ids, ledgers, results, day):
    by_target = defaultdict(list)
    for target, commit, finished, clean in results:
        by_target[target].append((finished, commit, clean))
    chosen = []
    for position, target in enumerate(sorted(ids)):
        lines = ledgers[target]
        paths = source_paths(lines)
        current = code_at(repo, "HEAD", paths) if paths else None
        known = []
        if current:
            for line in lines:
                if line["codeHash"] == current:
                    clean = line["findings"] == 0 and line["cpuSeconds"] >= FLOOR
                    known.append((line["startedAt"], clean))
            for finished, commit, clean in by_target[target]:
                if code_at(repo, commit, paths) == current:
                    known.append((finished, clean))
        if not known or not max(known)[1] or (day is not None and position % 7 == day.toordinal() % 7):
            chosen.append(target)
    return chosen


def main(argv):
    parser = argparse.ArgumentParser(prog="pick.py")
    parser.add_argument("--repo", default=".")
    parser.add_argument("--rotate", type=datetime.date.fromisoformat)
    args = parser.parse_args(argv)
    repo = Path(args.repo).resolve()
    run = fuzz_floor.load_run()
    ids = fuzz_floor.targets(repo)
    ledgers = {target: fuzz_floor.ledger_lines(repo, run, target) for target in ids}
    try:
        results = nightly_results()
    except (OSError, ValueError, KeyError, subprocess.TimeoutExpired) as error:
        print(f"pick: the nightly runs cannot be read, the ledgers decide alone: {error}", file=sys.stderr)
        results = []
    print(json.dumps(choose(repo, ids, ledgers, results, args.rotate)))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
