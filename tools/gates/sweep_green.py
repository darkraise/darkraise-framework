#!/usr/bin/env python3
"""Gate 14, Last sweep green: the newest completed nightly.yml run on master succeeded within 36 hours, or a
workflow_dispatch run of nightly.yml for this branch succeeded at HEAD, or at an ancestor since which only documents
(docs/) and stored fuzz results (tests/assets/verification/fuzz/) changed.

Exit 0 green, 1 red (failed, stale or missing), 2 when git or gh cannot answer. SWEEP_GREEN_NOW (epoch seconds)
replaces the clock. Until nightly.yml is on master it cannot run (GitHub starts dispatch and schedule runs only for a
workflow on the default branch), so the gate is green without asking gh.
"""

import datetime
import json
import os
import subprocess
import sys
import time

FIELDS = "databaseId,status,conclusion,createdAt,headSha,url"
FRESH_SECONDS = 36 * 3600
NOT_SWEPT = ("docs/", "tests/assets/verification/fuzz/")


def git(*args):
    return subprocess.run(["git", *args], capture_output=True, text=True, timeout=60)


def runs(branch, event=None):
    command = ["gh", "run", "list", "--workflow", "nightly.yml", "--branch", branch]
    if event:
        command += ["--event", event]
    command += ["--limit", "20", "--json", FIELDS]
    try:
        result = subprocess.run(command, capture_output=True, text=True, timeout=60)
    except FileNotFoundError:
        print("sweep_green: gh is not installed")
        sys.exit(2)
    except subprocess.TimeoutExpired:
        print("sweep_green: gh run list timed out")
        sys.exit(2)
    if result.returncode != 0:
        print(f"sweep_green: gh run list failed: {result.stderr.strip()}")
        sys.exit(2)
    return json.loads(result.stdout or "[]")


def created(run):
    return datetime.datetime.strptime(run["createdAt"], "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=datetime.timezone.utc).timestamp()


def same_code(sha, head):
    """Whether everything a sweep runs is the same at both commits."""
    if sha == head:
        return True
    if not sha or git("merge-base", "--is-ancestor", sha, head).returncode != 0:
        return False
    changed = git("diff", "--name-only", "--no-renames", sha, head)
    return changed.returncode == 0 and all(path.startswith(NOT_SWEPT) for path in changed.stdout.splitlines())


def main():
    if git("rev-parse", "--verify", "--quiet", "master").returncode != 0:
        print("sweep_green: no master ref")
        return 2
    if git("cat-file", "-e", "master:.github/workflows/nightly.yml").returncode != 0:
        print("sweep: green bootstrap — nightly.yml is not on master")
        return 0
    now = float(os.environ.get("SWEEP_GREEN_NOW") or time.time())
    completed = sorted((run for run in runs("master") if run.get("status") == "completed"), key=created, reverse=True)
    if completed and completed[0].get("conclusion") == "success" and now - created(completed[0]) <= FRESH_SECONDS:
        print(f"sweep: green {completed[0]['url']}")
        return 0
    branch = git("rev-parse", "--abbrev-ref", "HEAD").stdout.strip()
    head = git("rev-parse", "HEAD").stdout.strip()
    for run in runs(branch, "workflow_dispatch"):
        if run.get("status") == "completed" and run.get("conclusion") == "success" and same_code(run.get("headSha"), head):
            print(f"sweep: green {run['url']}")
            return 0
    if not completed:
        print("sweep: red missing -")
    elif completed[0].get("conclusion") != "success":
        print(f"sweep: red failed {completed[0]['url']}")
    else:
        print(f"sweep: red stale {completed[0]['url']}")
    return 1


if __name__ == "__main__":
    sys.exit(main())
