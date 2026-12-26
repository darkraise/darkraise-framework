#!/usr/bin/env python3
"""Gate 14, Last sweep green: the newest completed nightly.yml run on master succeeded within 36 hours, or a
workflow_dispatch run of nightly.yml for this branch succeeded at HEAD, or at an ancestor since which only documents
(docs/) and stored fuzz results (tests/assets/verification/fuzz/) changed, or the parts of such a run are green each on
its own under the same rule: its Linux jobs and the fuzz floor in local runs (local_run.py), its NativeAOT legs on Windows,
macOS and Arm in a ci.yml dispatch.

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

import local_run

FIELDS = "databaseId,status,conclusion,createdAt,headSha,url"
FRESH_SECONDS = 36 * 3600
NOT_SWEPT = ("docs/", "tests/assets/verification/fuzz/")
AOT_LEGS = ("win-x64", "linux-arm64", "osx-arm64")


def git(*args):
    return subprocess.run(["git", *args], capture_output=True, text=True, timeout=60)


def runs(branch, event=None, workflow="nightly.yml"):
    command = ["gh", "run", "list", "--workflow", workflow, "--branch", branch]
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


def same_code(sha, head, ignored=NOT_SWEPT):
    """Whether everything a sweep runs is the same at both commits."""
    if sha == head:
        return True
    if not sha or git("merge-base", "--is-ancestor", sha, head).returncode != 0:
        return False
    changed = git("diff", "--name-only", "--no-renames", sha, head)
    return changed.returncode == 0 and all(path.startswith(ignored) for path in changed.stdout.splitlines())


def aot_run(branch, head):
    """The url of a green ci.yml dispatch that ran every NativeAOT leg this machine cannot run, or None."""
    for run in runs(branch, "workflow_dispatch", "ci.yml"):
        if run.get("status") != "completed" or run.get("conclusion") != "success" or not same_code(run.get("headSha"), head):
            continue
        command = ["gh", "run", "view", str(run["databaseId"]), "--json", "jobs"]
        try:
            result = subprocess.run(command, capture_output=True, text=True, timeout=60)
        except subprocess.TimeoutExpired:
            print("sweep_green: gh run view timed out")
            sys.exit(2)
        if result.returncode != 0:
            print(f"sweep_green: gh run view failed: {result.stderr.strip()}")
            sys.exit(2)
        green = [job["name"] for job in json.loads(result.stdout)["jobs"] if job.get("conclusion") == "success"]
        if all(any(leg in name for name in green) for leg in AOT_LEGS):
            return run["url"]
    return None


def by_parts(branch, head):
    """The verdict of a sweep whose parts ran apart, or None while its local part is not complete."""
    try:
        # The floor is read from the stored fuzz results themselves.
        if local_run.missing("sweep", lambda sha, job: same_code(sha, head, "docs/" if job == "fuzz-floor" else NOT_SWEPT)):
            return None
    except local_run.HarnessError as error:
        print(f"sweep_green: {error}")
        sys.exit(2)
    url = aot_run(branch, head)
    if url is None:
        return "sweep: red the local runs are green, but no ci.yml dispatch ran the NativeAOT matrix green"
    return f"sweep: green local runs and {url}"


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
    parts = by_parts(branch, head)
    if parts is not None:
        print(parts)
        return 0 if parts.startswith("sweep: green") else 1
    if not completed:
        print("sweep: red missing -")
    elif completed[0].get("conclusion") != "success":
        print(f"sweep: red failed {completed[0]['url']}")
    else:
        print(f"sweep: red stale {completed[0]['url']}")
    return 1


if __name__ == "__main__":
    sys.exit(main())
