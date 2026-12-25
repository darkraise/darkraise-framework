"""Wait and run time of each job of a CI run, in minutes: python job_times.py RUN_ID [--measured]
Each run time is also taken 1.6 times, because the slowest runner so far took 1.54 times the median. Exit 1 when a job that ran is not green or never
ran to its end, when the last job ended more than
30 minutes after the run was made, when a job at 1.6 passes its limit, when a step of STEPS at 1.6 passes its limit, or when the longest chain at 1.6 passes 25 minutes.
--measured, for a dispatch that nobody waits for: of the times only the measured run times count, against the limits."""
import json, subprocess, sys
from datetime import datetime

measured = "--measured" in sys.argv[2:]
SLOW, WHOLE, CHAIN = (1.0, float("inf"), float("inf")) if measured else (1.6, 30.0, 25.0)
LIMITS = {"remote": 20.0, "framework-agree": 5.0, "data-agree": 5.0}  # every other job: 15
STEPS = {"Publish the framework tests": 8.0, "Framework tests (linux-x64)": 4.0}  # the limits of framework-aot (D9)
AFTER = {"framework-agree": "framework-", "data-agree": "data-"}  # a job that starts after those whose names begin so
at = lambda text: datetime.fromisoformat(text.replace("Z", "+00:00")).timestamp()
gh = lambda path, jq: subprocess.run(["gh", "api", path, "--paginate", "--jq", jq], capture_output=True, text=True, encoding="utf-8", check=True).stdout

run = f"repos/{{owner}}/{{repo}}/actions/runs/{sys.argv[1]}"
start = at(gh(run, ".created_at").strip())
fields = ".jobs[] | {name, conclusion, started_at, completed_at, runner_name, steps: [(.steps // [])[] | {name, conclusion, started_at, completed_at}]}"
jobs = [json.loads(line) for line in gh(run + "/jobs?per_page=100", fields).splitlines()]
listed = [j for j in jobs if j["conclusion"] != "skipped"]
unfinished = [j["name"].removeprefix("portable / ") for j in listed if not j["runner_name"] or j["conclusion"] == "cancelled" or not j["completed_at"]]
steps = [(j["name"].removeprefix("portable / "), s["name"], (at(s["completed_at"]) - at(s["started_at"])) / 60 * SLOW)
         for j in listed if "framework-aot" in j["name"] for s in j["steps"] if s["name"] in STEPS and s["started_at"] and s["completed_at"]]
jobs = [(j["name"].removeprefix("portable / "), j["conclusion"], at(j["started_at"]), at(j["completed_at"])) for j in jobs if j["runner_name"] and j["completed_at"]]
if not jobs:
    sys.exit(f"no job got a runner, the whole run was queue: {', '.join(unfinished) or 'no jobs'}")
slow = {name: (end - begin) / 60 * SLOW for name, _, begin, end in jobs}
problems = [f"{j['name'].removeprefix('portable / ')} is not green: {j['conclusion'] or 'unfinished'}" for j in listed if j["conclusion"] != "success"]
for name, conclusion, begin, end in sorted(jobs, key=lambda j: j[3]):
    limit = LIMITS.get(name, 15.0)
    print(f"{name:32} {conclusion:10} started {(begin - start) / 60:5.1f}  ran {(end - begin) / 60:5.1f}  at {SLOW} {slow[name]:5.1f} of {limit:.0f}")
    if slow[name] > limit:
        problems.append(f"{name} passes its limit at {SLOW} times its run time")
chains = {name: slow[name] + max((slow[n] for n in slow if name in AFTER and n != name and n.startswith(AFTER[name])), default=0) for name in slow}
longest = max(chains, key=chains.get)
for name, step, minutes in steps:
    print(f"{name}: {step} at {SLOW} {minutes:.1f} of {STEPS[step]:.0f}")
    if minutes > STEPS[step]:
        problems.append(f"{name}: the step {step} passes its limit at {SLOW} times its run time")
last = (max(j[3] for j in jobs) - start) / 60
work = chains[longest] / SLOW
print(f"{len(jobs)} jobs, {sum(j[3] - j[2] for j in jobs):.0f} s of runners, last job ended after {last:.1f} minutes; longest chain at {SLOW}: {chains[longest]:.1f} ({longest})")
if last > WHOLE:
    problems.append(f"the run took more than {WHOLE:.0f} minutes")
if chains[longest] > CHAIN:
    problems.append(f"the longest chain passes {CHAIN:.0f} minutes on a slow runner")
print(f"of these {last:.1f} minutes {work:.1f} were work (the longest chain as measured) and {last - work:.1f} queue")
if unfinished:
    print(f"queue and work are INCOMPLETE, these jobs never started or were cut off: {', '.join(unfinished)}")
print("\n".join(problems) or "ok")
sys.exit(bool(problems))
