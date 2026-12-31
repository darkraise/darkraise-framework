"""windows_run.py OLD NEW: holds the split windows=true run NEW (a run's id) against OLD, a run of the one job.

Red (exit 1) when
- a job named windows* of NEW ran over 25 minutes, or NEW took 30 minutes or more from its start to its last job;
- one of the six jobs is missing or skipped, or one is red that has no known red test;
- a step that ran in the job of OLD ran in no job of NEW, or passed there and passes nowhere now;
- the two runs are not of the same code and tests;
- a program ran twice or not at all, a test is gone or new, or one is skipped or red that was not.
A test that is red in both is known and only counted. The results land in .superpowers/run/windows-run/<id>.
"""
import collections
import concurrent.futures as futures
import glob
import json
import os
import subprocess
import sys
import xml.etree.ElementTree as ET
from datetime import datetime

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
JOB, RUN = 25, 30
EXPECTED = ("windows (core)", "windows (framework)", "windows (solution)", "windows-data (jit)", "windows-data (aot)", "windows-agree")
# The jobs with the tests known to be red; what else could redden them takes tests or steps away, which is found.
KNOWN_RED = ("windows (core)", "windows (solution)")
# Skipped when the cache has the file.
DOWNLOADS = ("Download the MySQL zip", "Download the SQL Server Express media")
CODE = ("src", "tests", "samples", "global.json", ":(glob)*.props", ":(glob)*.slnx")


def gh(*args):
    return subprocess.run(["gh", *args], capture_output=True, text=True, encoding="utf-8", check=True, timeout=300).stdout


def at(text):
    return datetime.fromisoformat(text.replace("Z", "+00:00"))


def load(run):
    """The run and its jobs, once it has ended."""
    record = json.loads(gh("api", f"repos/{{owner}}/{{repo}}/actions/runs/{run}"))
    if record["status"] != "completed":
        sys.exit(f"run {run} has not ended")
    return record, json.loads(gh("api", f"repos/{{owner}}/{{repo}}/actions/runs/{run}/jobs?per_page=100"))["jobs"]


def times(record, jobs):
    """Prints each job of the run that ran; returns what is over a limit."""
    started, over = at(record["run_started_at"]), []
    ran_jobs = sorted((job for job in jobs if job["conclusion"] != "skipped"), key=lambda job: job["completed_at"])
    for job in ran_jobs:
        waited, ran, end = ((at(job[b]) - a).total_seconds() / 60 for a, b in (
            (started, "started_at"), (at(job["started_at"]), "completed_at"), (started, "completed_at")))
        print(f"{job['name']:45} {job['conclusion']:9} started at {waited:5.1f}  ran {ran:5.1f}  ended at {end:5.1f} min")
        if job["name"].startswith("windows") and ran > JOB:
            over.append(f"{job['name']} ran {ran:.1f} minutes, over {JOB}")
    if end >= RUN:
        over.append(f"the run took {end:.1f} minutes, not under {RUN}")
    return over


def steps(jobs):
    """How the steps of the windows jobs ended, by name; a step that passed in one job counts as passed."""
    ended = {}
    for job in jobs:
        for step in job["steps"] if job["name"].startswith("windows") else ():
            if step["conclusion"] in ("success", "failure") and not step["name"].startswith("Post ") and step["name"] not in DOWNLOADS:
                ended[step["name"]] = "success" if "success" in (step["conclusion"], ended.get(step["name"])) else "failure"
    return ended


def shape(old_jobs, new_jobs):
    """What the jobs and steps of the split run lack."""
    ended = {job["name"]: job["conclusion"] for job in new_jobs}
    wrong = [f"{name} did not run" for name in EXPECTED if ended.get(name, "skipped") == "skipped"]
    wrong += [f"{name} is {conclusion}" for name, conclusion in ended.items()
              if name.startswith("windows") and conclusion not in ("success", "skipped") and name not in KNOWN_RED]
    new = steps(new_jobs)
    for name, conclusion in steps(old_jobs).items():
        if name not in new:
            wrong.append(f"the step '{name}' ran in no job")
        elif conclusion == "success" != new[name]:
            wrong.append(f"the step '{name}' passed and does not now")
    return wrong


def read(path):
    """The program a TRX file is of, and how often each test ended how."""
    folder, name = os.path.basename(os.path.dirname(path)), os.path.basename(path)[: -len(".trx")]
    tests = collections.Counter()
    for _, element in ET.iterparse(path):
        if element.tag == NS + "UnitTestResult":
            tests[(element.get("testName"), element.get("outcome"))] += 1
            element.clear()
    return name if folder in ("core", "editor", "win32ui") else folder, tests


def results(run):
    target = os.path.join(".superpowers", "run", "windows-run", run)
    if not os.path.isdir(target):
        # Under another name until it is whole: a download that broke off would read as tests that are gone.
        partial = f"{target}.{os.getpid()}"
        gh("run", "download", run, "-p", "test-results*", "-D", partial)
        os.rename(partial, target)
    programs = {}
    with futures.ProcessPoolExecutor(4) as pool:
        for program, tests in pool.map(read, glob.glob(target + "/**/*.trx", recursive=True)):
            if program in programs:
                sys.exit(f"{program} ran twice in run {run}")
            programs[program] = tests
    return programs


def compare(old, new):
    wrong = []
    for program in sorted(old.keys() | new.keys()):
        a, b = old.get(program, collections.Counter()), new.get(program, collections.Counter())
        names = [collections.Counter() for _ in (a, b)]
        for tests, count in zip((a, b), names):
            for (test, _), times_seen in tests.items():
                count[test] += times_seen
        gone, added = names[0] - names[1], names[1] - names[0]
        worse = [(test, outcome) for test, outcome in b - a if outcome != "Passed" and test not in added]
        better = [(test, outcome) for test, outcome in a - b if outcome != "Passed" and test not in gone]
        known = sum(seen for (_, outcome), seen in (a & b).items() if outcome == "Failed")
        print(f"{program:55} {names[0].total():6} {names[1].total():6} tests, red in both {known}")
        wrong += [f"{program}: gone: {test}" for test in gone] + [f"{program}: new: {test}" for test in added]
        wrong += [f"{program}: {outcome} now: {test}" for test, outcome in worse]
        for test, outcome in better:
            print(f"    no longer {outcome}: {test}")
    return wrong


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    with futures.ThreadPoolExecutor(2) as threads:
        (old_run, old_jobs), (new_run, new_jobs) = threads.map(load, sys.argv[1:3])
        old, new = threads.map(results, sys.argv[1:3])
    found = times(new_run, new_jobs) + shape(old_jobs, new_jobs)
    changed = subprocess.run(["git", "diff", "--name-only", old_run["head_sha"], new_run["head_sha"], "--", *CODE],
                             capture_output=True, text=True, check=True, timeout=60).stdout.split()
    found += [f"the runs are of different code: {name}" for name in changed] + compare(old, new)
    print("\n".join(found) if found else "the same tests, in time")
    sys.exit(bool(found))
