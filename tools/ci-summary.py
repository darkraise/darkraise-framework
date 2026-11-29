#!/usr/bin/env python3
"""Turn TRX files into a per-suite Markdown summary for a GitHub Actions job.

Usage: ci-summary.py --suite <name>=<dir> [--suite ...]
       ci-summary.py --same-counts <name>=<dir> <name>=<dir>

With --same-counts it prints each suite's total and skipped counts and exits 1 unless both suites have readable
results with equal counts; it writes no summary.

The Markdown is appended to $GITHUB_STEP_SUMMARY when that is set and always printed to stdout, since no gh
command or documented API returns a job summary: the Summary step's log is how a session reads it.
"""
import argparse
import datetime
import glob
import json
import os
import re
import sys
import urllib.request
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
MAX_FAILED = 50
# A test the run gave up on is a failure, not a skip; anything else that is not Passed counts as skipped.
FAILED = ("Failed", "Error", "Timeout", "Aborted")
MAX_SLOWEST = 10


def parse_duration(text):
    m = re.match(r"^(\d+):(\d+):(\d+(?:\.\d+)?)$", text or "")
    if not m:
        return 0.0
    return int(m.group(1)) * 3600 + int(m.group(2)) * 60 + float(m.group(3))


def parse_time(text):
    # TRX writes seven fractional digits, which datetime.fromisoformat rejects before Python 3.11.
    m = re.match(r"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d+))?(Z|[+-]\d\d:\d\d)?$", text or "")
    if not m:
        return None
    base = datetime.datetime.strptime(m.group(1), "%Y-%m-%dT%H:%M:%S")
    fraction = float("0." + m.group(2)) if m.group(2) else 0.0
    zone = m.group(3)
    if zone and zone != "Z":
        sign = 1 if zone[0] == "+" else -1
        base -= sign * datetime.timedelta(hours=int(zone[1:3]), minutes=int(zone[4:6]))
    return base + datetime.timedelta(seconds=fraction)


# testName carries a Theory's data row, which TestMethod@name drops; it may or may not be qualified by the class.
def result_name(method, test_name):
    if method is None:
        return test_name
    class_name, method_name = method
    if test_name:
        qualified = not class_name or test_name.startswith(class_name + ".")
        return test_name if qualified else f"{class_name}.{test_name}"
    return f"{class_name}.{method_name}"


def read_suite(directory):
    files = sorted(glob.glob(os.path.join(directory, "**", "*.trx"), recursive=True)) if os.path.isdir(directory) else []
    if not files:
        return None
    suite = {"total": 0, "passed": 0, "failed": 0, "skipped": 0, "seconds": 0.0, "failures": [], "timings": [], "unreadable": []}
    for path in files:
        try:
            root = ET.parse(path).getroot()
        except (ET.ParseError, OSError) as error:
            suite["unreadable"].append(f"{os.path.basename(path)}: {error}")
            continue
        times = root.find("t:Times", NS)
        if times is not None:
            start, finish = parse_time(times.get("start")), parse_time(times.get("finish"))
            if start and finish:
                suite["seconds"] += max(0.0, (finish - start).total_seconds())
        methods = {}
        for unit in root.findall("t:TestDefinitions/t:UnitTest", NS):
            method = unit.find("t:TestMethod", NS)
            if method is not None:
                methods[unit.get("id")] = (method.get("className") or "", method.get("name") or "")
        for result in root.findall("t:Results/t:UnitTestResult", NS):
            name = result_name(methods.get(result.get("testId")), result.get("testName"))
            outcome = result.get("outcome")
            suite["total"] += 1
            if outcome == "Passed":
                suite["passed"] += 1
            elif outcome in FAILED:
                suite["failed"] += 1
                message = result.findtext("t:Output/t:ErrorInfo/t:Message", default="", namespaces=NS)
                first = message.strip().splitlines()[0].strip() if message.strip() else ""
                suite["failures"].append((name, first if outcome in ("Failed", "Error") else (f"{outcome}: {first}" if first else outcome)))
            else:
                suite["skipped"] += 1
            suite["timings"].append((name, parse_duration(result.get("duration"))))
    return suite


def queue_line():
    token = os.environ.get("GITHUB_TOKEN")
    if not token:
        return "queue time: unknown"
    try:
        url = "{}/repos/{}/actions/runs/{}/jobs?per_page=100".format(
            os.environ.get("GITHUB_API_URL", "https://api.github.com"),
            os.environ["GITHUB_REPOSITORY"],
            os.environ["GITHUB_RUN_ID"],
        )
        request = urllib.request.Request(
            url, headers={"Authorization": f"Bearer {token}", "Accept": "application/vnd.github+json"}
        )
        with urllib.request.urlopen(request, timeout=10) as response:
            jobs = json.load(response)["jobs"]
        job = next(j for j in jobs if j.get("runner_name") == os.environ["RUNNER_NAME"])
        created, started = parse_time(job["created_at"]), parse_time(job["started_at"])
        now = datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None)
        return "queue time: {} s, run time: {} s".format(
            round((started - created).total_seconds()), round((now - started).total_seconds())
        )
    except Exception:
        return "queue time: unknown"


def render(suites):
    lines = ["### Test results", "", "| Suite | Total | Passed | Failed | Skipped | Duration |", "|---|---|---|---|---|---|"]
    for name, suite in suites:
        if suite is None:
            lines.append(f"| {name} | no results | | | | |")
        elif suite["total"] == 0 and suite["unreadable"]:
            lines.append(f"| {name} | unreadable | | | | |")
        else:
            lines.append(
                f"| {name} | {suite['total']} | {suite['passed']} | {suite['failed']} | {suite['skipped']} "
                f"| {round(suite['seconds'])} s |"
            )
    for name, suite in suites:
        if suite is None:
            continue
        if suite["unreadable"]:
            lines += ["", f"#### {name}: unreadable", ""]
            lines += [f"- {entry}" for entry in suite["unreadable"]]
        if suite["failures"]:
            lines += ["", f"#### {name}: failed", ""]
            lines += [f"- `{test}`: {message}".rstrip() for test, message in suite["failures"][:MAX_FAILED]]
        if suite["timings"]:
            slowest = sorted(suite["timings"], key=lambda t: t[1], reverse=True)[:MAX_SLOWEST]
            lines += ["", f"#### {name}: slowest", ""]
            lines += [f"- `{test}` {seconds:.2f} s" for test, seconds in slowest]
    lines += ["", queue_line(), ""]
    return "\n".join(lines)


def split_pairs(parser, option, values):
    pairs = []
    for value in values:
        name, sep, directory = value.partition("=")
        if not sep or not name or not directory:
            parser.error(f"{option} expects <name>=<dir>, got {value!r}")
        pairs.append((name, directory))
    return pairs


def count_line(name, suite):
    if suite is None:
        return f"{name}: no results"
    if suite["unreadable"]:
        return f"{name}: unreadable"
    return f"{name}: {suite['total']} total, {suite['skipped']} skipped"


def same_counts(pairs):
    suites = [(name, read_suite(directory)) for name, directory in pairs]
    for name, suite in suites:
        print(count_line(name, suite))
    (first, a), (second, b) = suites
    same = (
        a is not None
        and b is not None
        and not a["unreadable"]
        and not b["unreadable"]
        and (a["total"], a["skipped"]) == (b["total"], b["skipped"])
    )
    print(f"{'same' if same else 'different'} counts: {first} and {second}")
    return 0 if same else 1


def main():
    parser = argparse.ArgumentParser(description="Summarise TRX results per suite.")
    parser.add_argument("--suite", action="append", metavar="NAME=DIR")
    parser.add_argument("--same-counts", nargs=2, metavar="NAME=DIR")
    args = parser.parse_args()
    if (args.suite is None) == (args.same_counts is None):
        parser.error("give either --suite or --same-counts")
    if args.same_counts is not None:
        return same_counts(split_pairs(parser, "--same-counts", args.same_counts))
    pairs = split_pairs(parser, "--suite", args.suite)
    text = render([(name, read_suite(directory)) for name, directory in pairs])
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as f:
            f.write(text)
    # A Windows console encoding cannot print every character an assertion message holds.
    sys.stdout.reconfigure(errors="replace")
    sys.stdout.write(text)
    return 0


if __name__ == "__main__":
    sys.exit(main())
