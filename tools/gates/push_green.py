#!/usr/bin/env python3
"""Gate 5, Push run green: HEAD's push run succeeded, or its two halves did: the Linux jobs in a local run of HEAD
(local_run.py) and the fixed scenes, which need Windows, in any ci.yml run of HEAD.

Without a green local run it waits for the push run through tools/ci-wait.sh and exits with that script's code.
Exit 0 green, 1 red, 2 when git or gh cannot answer.
"""

import json
import subprocess
import sys
from pathlib import Path

import local_run

ROOT = Path(__file__).resolve().parents[2]


def gh(*args):
    result = subprocess.run(["gh", *args], capture_output=True, text=True, timeout=60)
    if result.returncode != 0:
        raise local_run.HarnessError(f"gh {' '.join(args[:2])}: {result.stderr.strip()}")
    return json.loads(result.stdout or "null")


def scenes_run(head):
    """The url of a ci.yml run of the commit whose scenes job succeeded, or None."""
    for run in gh("run", "list", "--workflow", "ci.yml", "--commit", head, "--limit", "20", "--json", "databaseId,url") or []:
        jobs = gh("run", "view", str(run["databaseId"]), "--json", "jobs")["jobs"]
        if any(job["name"].split(" / ")[-1] == "scenes" and job.get("conclusion") == "success" for job in jobs):
            return run["url"]
    return None


def main():
    try:
        head = local_run.git("rev-parse", "HEAD")
        if local_run.missing("push", lambda sha: sha == head):
            return subprocess.run([str(ROOT / "tools" / "ci-wait.sh"), "--event", "push"]).returncode
        url = scenes_run(head)
    except (local_run.HarnessError, subprocess.SubprocessError, OSError) as error:
        print(f"push_green: {error}", file=sys.stderr)
        return 2
    if url is None:
        print(f"push: red the local run of {head[:9]} is green, but no ci.yml run of it has a green scenes job (scenes=true)")
        return 1
    print(f"push: green local run of {head[:9]} and the scenes of {url}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
