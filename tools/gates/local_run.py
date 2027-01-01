#!/usr/bin/env python3
"""Runs the Linux jobs of CI on this machine and records the result per commit, for the gates that accept it.

    local_run.py run (--set push|sweep | --job NAME...) [--commit REV] [--failed] [--lanes N] [--work DIR] [--tools ENVFILE]
    local_run.py show [--commit REV]

The jobs and their commands are read from .github/workflows/portable-tests.yml of the commit itself, so a local run and a
CI run cannot drift apart. Each lane has a detached worktree of the commit; a step runs in a systemd scope with a memory
and a CPU cap, and everything it leaves behind is killed with the scope. A step this file does not know stops the run: it
is listed in SKIPPED (what a runner image needs and this host does not) or it runs.

apt-get and sudo are replaced by commands that fail, because the jobs' tool check installs what is missing. --tools names a
shell file that puts such tools on PATH.

The record is <git common dir>/darkraise-local-runs/<commit>.json: this machine's word, never committed. push is what a push
run does on Linux, sweep what the nightly does on linux-x64; its campaigns' results are in the ledgers, so the fuzz floor
stands for them. It names the .NET SDK, which a runner may have in a newer patch. Not proven here: the native PostgreSQL
round trip of test_data_servers.py, which needs an installed server and no root, and the two settings tests that skip for
root and run on macOS.

Exit 0 when every job asked for is green, 1 when one is red, 2 on a harness error.
"""

import argparse
import datetime
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import threading
import time
import zlib
from pathlib import Path

WORKFLOW = ".github/workflows/portable-tests.yml"
SETS = {
    "push": (
        "tools",
        "test",
        "sqlite-reference",
        "aot-app",
        "framework-jit",
        "framework-aot",
        "framework-agree",
        "framework-coverage",
        "webview",
        "data-jit",
        "data-aot",
        "data-agree",
        "data-selection",
        "data-sample",
    ),
    "sweep": ("corpus", "serving-memory", "fuzz-floor"),
}
# Jobs of a set that the workflow does not have.
OWN_JOBS = {
    "fuzz-floor": {"steps": [{"name": "Fuzz floor", "run": "python3 tools/gates/fuzz_floor.py", "timeout-minutes": 75}]}
}
# Jobs of the workflow that this machine cannot run, or that run for the Remote programme alone.
ELSEWHERE = ("macos", "inference-vulkan", "test-remote", "remote", "remote-sample", "remote-windows", "remote-sample-windows")
# Steps that only prepare a hosted runner or report on its page.
SKIPPED = (
    "Remove the image's .NET",
    "Host check",
    "LFS objects",
    "Cache the libwebp test data",
    "Cache the BMP suite",
    "Summary",
    "Shut down the build server",
)
# The jobs that compare what two others left, and those two.
COMPARED = {"data-agree": ("data-jit", "data-aot"), "framework-agree": ("framework-jit", "framework-aot")}
SKIPPED_ACTIONS = ("actions/checkout@", "actions/setup-node@", "./.github/actions/setup-dotnet", "actions/cache@")
STEP_MINUTES = 60
MEMORY = "6G"
FREE_GB = 10
CPU = "800%"
# What the caller of the reusable workflow passes on a push, and on a corpus run.
INPUTS = {
    "push": {"only": "", "corpus": False, "macos": False, "database": True, "remote": False},
    "sweep": {"only": "corpus", "corpus": True, "macos": False, "database": True, "remote": False},
}


class HarnessError(Exception):
    pass


def git(*args, cwd=None):
    result = subprocess.run(["git", *args], cwd=cwd, capture_output=True, text=True, timeout=600)
    if result.returncode != 0:
        raise HarnessError(f"git {' '.join(args)}: {result.stderr.strip()}")
    return result.stdout.strip()


def records(cwd=None):
    return Path(git("rev-parse", "--path-format=absolute", "--git-common-dir", cwd=cwd)) / "darkraise-local-runs"


def read_record(sha, cwd=None):
    try:
        with open(records(cwd) / f"{sha}.json", encoding="utf-8") as handle:
            record = json.load(handle)
    except (OSError, ValueError):
        return {}
    return record if isinstance(record, dict) and record.get("commit") == sha else {}


def green(record, job):
    """Whether the record shows every instance of the job green."""
    entry = (record.get("jobs") or {}).get(job) or {}
    known = entry.get("instances") or {}
    expected = entry.get("expected") or []
    return bool(expected) and all((known.get(key) or {}).get("ok") is True for key in expected)


def missing(name, accepts, cwd=None):
    """The jobs of a set that no recorded commit shows green, where accepts(commit, job) lets it stand for HEAD."""
    left = list(SETS[name])
    folder = records(cwd)
    for path in sorted(folder.glob("*.json")) if folder.is_dir() else []:
        record = read_record(path.stem, cwd)
        left = [job for job in left if not (green(record, job) and accepts(path.stem, job))]
    return left


# GitHub's expressions, as far as the workflow uses them.
class Expression:
    TOKEN = re.compile(r"\s*(?:('(?:[^']|'')*')|(\d+(?:\.\d+)?)|(&&|\|\||==|!=|[!(),])|([A-Za-z_][\w-]*(?:\.[\w-]+)*))")

    def __init__(self, text, lookup, functions):
        self.tokens = []
        at = 0
        text = text.strip()
        while at < len(text):
            match = self.TOKEN.match(text, at)
            if not match:
                raise HarnessError(f"an expression local_run.py cannot read: {text}")
            self.tokens.append(match.groups())
            at = match.end()
        self.text, self.lookup, self.functions, self.at = text, lookup, functions, 0

    def value(self):
        result = self.either()
        if self.at != len(self.tokens):
            raise HarnessError(f"an expression local_run.py cannot read: {self.text}")
        return result

    def accept(self, symbol):
        if self.at < len(self.tokens) and self.tokens[self.at][2] == symbol:
            self.at += 1
            return True
        return False

    def either(self):
        left = self.both()
        while self.accept("||"):
            right = self.both()
            left = left or right
        return left

    def both(self):
        left = self.compared()
        while self.accept("&&"):
            right = self.compared()
            left = left and right
        return left

    def compared(self):
        left = self.single()
        if self.accept("=="):
            return left == self.single()
        if self.accept("!="):
            return left != self.single()
        return left

    def single(self):
        if self.accept("!"):
            return not self.single()
        if self.accept("("):
            result = self.either()
            self.close()
            return result
        if self.at >= len(self.tokens):
            raise HarnessError(f"an expression local_run.py cannot read: {self.text}")
        text, number, symbol, name = self.tokens[self.at]
        self.at += 1
        if text is not None:
            return text[1:-1].replace("''", "'")
        if number is not None:
            return float(number) if "." in number else int(number)
        if name is None:
            raise HarnessError(f"an expression local_run.py cannot read: {self.text} (at {symbol})")
        if name in ("true", "false"):
            return name == "true"
        if not self.accept("("):
            return self.lookup(name)
        arguments = []
        while not self.accept(")"):
            arguments.append(self.either())
            if not self.accept(","):
                self.close()
                break
        if name not in self.functions:
            raise HarnessError(f"a function local_run.py does not know: {name}")
        return self.functions[name](*arguments)

    def close(self):
        if not self.accept(")"):
            raise HarnessError(f"an expression local_run.py cannot read: {self.text}")


def shown(value):
    return "" if value is None else str(value).lower() if isinstance(value, bool) else str(value)


class Context:
    """The names an expression of one job instance may use."""

    def __init__(self, name, matrix, temp, needs):
        self.values = {"runner.temp": str(temp), "github.token": "", "github.event_name": "push"}
        self.values.update({f"inputs.{key}": value for key, value in INPUTS[name].items()})
        self.values.update({f"matrix.{key}": value for key, value in matrix.items()})
        self.values.update({f"needs.{job}.result": "success" if ok else "failure" for job, ok in needs.items()})
        self.steps = {}
        self.failed = False
        self.cancelled = False

    def lookup(self, name):
        if name.startswith("steps.") and name.endswith(".outcome"):
            return self.steps.get(name.split(".")[1], "skipped")
        if name in self.values:
            return self.values[name]
        raise HarnessError(f"a name local_run.py does not know: {name}")

    def evaluate(self, text):
        functions = {
            "success": lambda: not self.failed and not self.cancelled,
            "failure": lambda: self.failed,
            "always": lambda: True,
            "cancelled": lambda: self.cancelled,
            "format": lambda pattern, *values: re.sub(r"\{(\d+)\}", lambda m: shown(values[int(m[1])]), pattern),
        }
        return Expression(text, self.lookup, functions).value()

    def fill(self, text):
        return re.sub(r"\$\{\{(.*?)\}\}", lambda match: shown(self.evaluate(match[1])), str(text), flags=re.S)

    def runs(self, condition):
        if condition is None:
            return not self.failed and not self.cancelled
        text = str(condition).strip()
        if text.startswith("${{") and text.endswith("}}"):
            text = text[3:-2]
        result = self.evaluate(text)
        # GitHub adds success() to a condition without a status function.
        named = re.search(r"\b(success|failure|always|cancelled)\(\)", text)
        return bool(result) and (named is not None or (not self.failed and not self.cancelled))


def load_workflow(commit):
    import yaml

    workflow = yaml.safe_load(git("show", f"{commit}:{WORKFLOW}"))
    unknown = set(workflow["jobs"]) - {job for jobs in SETS.values() for job in jobs} - set(ELSEWHERE)
    if unknown:
        raise HarnessError(f"{WORKFLOW} has jobs local_run.py does not know: {', '.join(sorted(unknown))}")
    workflow["jobs"].update(OWN_JOBS)
    return workflow


def instances(job, body):
    """{instance name: matrix values} of a job."""
    matrix = (body.get("strategy") or {}).get("matrix")
    if not matrix:
        return {job: {}}
    if set(matrix) != {"include"}:
        raise HarnessError(f"{job} has a matrix local_run.py cannot read")
    return {f"{job} ({next(iter(row.values()))})": row for row in matrix["include"]}


def unit_prefix(work):
    return f"darkraise-local-{zlib.crc32(str(work).encode()):08x}"


class Lane:
    """One detached worktree, in which one job runs at a time."""

    def __init__(self, number, commit, work, tools, name):
        self.root = work / f"lane-{number}" / "tree"
        self.temp = work / f"lane-{number}" / "temp"
        self.unit = f"{unit_prefix(work)}-{number}"
        self.tools = tools
        self.job = None
        self.remove()
        self.temp.mkdir(parents=True)
        try:
            # Forced, because a lane whose folder was deleted by hand is still in git's list.
            subprocess.run(
                ["git", "worktree", "add", "--force", "--quiet", "--detach", str(self.root), commit],
                check=True, timeout=600, env={**os.environ, "GIT_LFS_SKIP_SMUDGE": "1"},
            )
            # The files a runner fetches for the set, so a test that needs another fails here as it does there.
            which = ["--all"] if name == "sweep" else ["--gate", "commit"]
            include = subprocess.run(
                [sys.executable, "tools/lfs-include.py", *which],
                cwd=self.root, check=True, capture_output=True, text=True, timeout=120,
            ).stdout.strip()
            if include:
                git("lfs", "pull", "--include", include, cwd=self.root)
        except BaseException:
            self.remove()
            raise

    def prepare(self, job):
        free = shutil.disk_usage(self.temp.parent).free / 1e9
        if free < FREE_GB and os.environ.get("CI") != "true":
            raise HarnessError(f"{free:.0f} GB are free, under the {FREE_GB} a job needs")
        # A job of CI starts from a clean checkout; the instances of one matrix build the same.
        if job != self.job:
            git("clean", "-xdfq", cwd=self.root)
            self.job = job
        if git("status", "--porcelain", "--untracked-files=no", cwd=self.root):
            raise HarnessError(f"{self.root} has changed files before {job}")
        shutil.rmtree(self.root / "test-results", ignore_errors=True)
        shutil.rmtree(self.temp, ignore_errors=True)
        blocked = self.temp / "blocked"
        blocked.mkdir(parents=True)
        for name in ("sudo", "apt", "apt-get"):
            (blocked / name).write_text(f'#!/bin/sh\necho "{name} is not run on this machine" >&2\nexit 1\n')
            (blocked / name).chmod(0o755)
        for name in ("summary", "output", "env"):
            (self.temp / name).touch()

    def remove(self):
        # A run that was killed leaves its database containers, which only the tree that started them names.
        servers = self.root / "tools" / "data" / "servers.py"
        if servers.is_file() and shutil.which("docker"):
            subprocess.run(
                [sys.executable, str(servers), "down", "--out", str(self.temp / "data-servers.json")],
                cwd=self.root, capture_output=True, timeout=300,
            )
        subprocess.run(["git", "worktree", "remove", "--force", str(self.root)], capture_output=True, timeout=600)
        shutil.rmtree(self.temp.parent, ignore_errors=True)

    def step(self, script, shell, env, minutes, log, cancelled=lambda: False):
        """The step's exit code; 124 when it ran out of its time, 130 when the run was cancelled under it."""
        path = self.temp / "step.sh"
        start = f'. "{self.tools}"\n' if self.tools else ""
        path.write_text(f'{start}export PATH="{self.temp}/blocked:$PATH"\n{script}\n', encoding="utf-8")
        if shell not in (None, "bash"):
            raise HarnessError(f"a shell local_run.py does not know: {shell}")
        # GitHub adds pipefail only where a step names bash.
        command = ["bash", "-e", *(["-o", "pipefail"] if shell else []), str(path)]
        unit = None
        if shutil.which("systemd-run") and os.environ.get("CI") != "true":
            unit = f"{self.unit}-{time.monotonic_ns()}.scope"
            limits = ["-p", f"MemoryMax={MEMORY}", "-p", "MemorySwapMax=0", "-p", f"CPUQuota={CPU}"]
            command = ["systemd-run", "--scope", "-q", f"--unit={unit}", *limits, "--", "nice", "-n", "5", *command]
        process = subprocess.Popen(
            command, cwd=self.root, env=env, stdin=subprocess.DEVNULL, stdout=log, stderr=log, start_new_session=True
        )
        end = time.monotonic() + minutes * 60
        # A step that begins after the cancelling is one that always runs.
        watched = not cancelled()
        try:
            while True:
                try:
                    return process.wait(timeout=1)
                except subprocess.TimeoutExpired:
                    if watched and cancelled():
                        return 130
                    if time.monotonic() > end:
                        return 124
        finally:
            if unit:
                subprocess.run(["systemctl", "stop", unit], capture_output=True, timeout=120)
                shown = subprocess.run(["systemctl", "show", "-p", "Result", unit], capture_output=True, text=True, timeout=60)
                if "oom-kill" in shown.stdout:
                    print(f"=== the step went over its {MEMORY} of memory", file=log, flush=True)
                subprocess.run(["systemctl", "reset-failed", unit], capture_output=True, timeout=60)
            try:
                os.killpg(process.pid, signal.SIGKILL)
            except (ProcessLookupError, PermissionError):
                pass
            process.wait(timeout=60)


class Run:
    def __init__(self, commit, workflow, jobs, name_of, work, only_failed):
        self.commit, self.workflow, self.name_of, self.work = commit, workflow, name_of, work
        self.gate = threading.Condition()
        self.record = read_record(commit) or {"commit": commit, "jobs": {}}
        self.sdk = subprocess.run(["dotnet", "--version"], capture_output=True, text=True, timeout=60).stdout.strip()
        self.pending = []
        self.running = set()
        self.cancelled = False
        self.error = None
        self.artifacts = work / "artifacts"
        self.logs = work / "logs"
        shutil.rmtree(self.artifacts, ignore_errors=True)
        self.artifacts.mkdir(parents=True)
        self.logs.mkdir(parents=True, exist_ok=True)
        for job in jobs:
            rows = instances(job, workflow["jobs"][job])
            entry = self.record["jobs"].setdefault(job, {})
            known = entry.setdefault("instances", {})
            entry["expected"] = list(rows)
            for key, matrix in rows.items():
                if only_failed and (known.get(key) or {}).get("ok") is True:
                    continue
                known.pop(key, None)
                self.pending.append((job, key, matrix))
        # A comparison reads the files both runs left, so it needs them in this run.
        for comparison, (jit, aot) in COMPARED.items():
            if not any(job == comparison for job, _, _ in self.pending):
                continue
            for job in (jit, aot):
                rows = instances(job, workflow["jobs"][job])
                if sum(1 for other, _, _ in self.pending if other == job) != len(rows):
                    raise HarnessError(f"{comparison} compares files of {jit} and {aot}: name all three, without --failed")
        self.asked = [key for _, key, _ in self.pending]
        self.save()

    def save(self):
        path = records() / f"{self.commit}.json"
        temporary = path.with_suffix(".tmp")
        temporary.write_text(json.dumps(self.record, indent=1) + "\n", encoding="utf-8")
        temporary.replace(path)

    def take(self):
        with self.gate:
            while True:
                if self.cancelled or self.error or not self.pending:
                    return None
                for item in self.pending:
                    needs = self.needs(item[0])
                    if not any(job in needs for job, _, _ in self.pending) and not any(job in needs for job, _ in self.running):
                        self.pending.remove(item)
                        self.running.add(item[:2])
                        return item
                self.gate.wait(5)

    def needs(self, job):
        needs = self.workflow["jobs"][job].get("needs") or []
        return [needs] if isinstance(needs, str) else needs

    def finish(self, job, key, result):
        with self.gate:
            self.running.discard((job, key))
            if result is not None:
                self.record["jobs"][job]["instances"][key] = result
                self.save()
                failed = "" if result["ok"] else f": {', '.join(result['failed'])} ({self.log_path(key)})"
                print(f"{'ok  ' if result['ok'] else 'FAIL'} {key} {result['seconds']} s{failed}", flush=True)
            self.gate.notify_all()

    def log_path(self, key):
        return self.logs / (re.sub(r"[^\w.-]+", "-", key).strip("-") + ".log")

    def lane(self, lane):
        while (item := self.take()) is not None:
            result = None
            try:
                result = self.run_instance(lane, *item)
            except (HarnessError, OSError, subprocess.SubprocessError) as error:
                with self.gate:
                    self.error = self.error or f"{item[1]}: {error}"
            finally:
                self.finish(item[0], item[1], result)

    def run_instance(self, lane, job, key, matrix):
        lane.prepare(job)
        needs = {name: green(self.record, name) for name in self.needs(job)}
        context = Context(self.name_of[job], matrix, lane.temp, needs)
        base = {
            **{name: value for name, value in os.environ.items() if not name.startswith(("GITHUB_", "DARKRAISE_"))},
            "CI": "true",
            "RUNNER_TEMP": str(lane.temp),
            "TMPDIR": str(lane.temp),
            "GITHUB_WORKSPACE": str(lane.root),
            "GITHUB_STEP_SUMMARY": str(lane.temp / "summary"),
            "GITHUB_OUTPUT": str(lane.temp / "output"),
            "GITHUB_ENV": str(lane.temp / "env"),
            # A hosted runner's count: the tool tests start as many processes, and eight pass the memory cap.
            "PYTHON_CPU_COUNT": "4",
            # A server that outlives its step would be killed with the scope while another step uses it.
            "MSBUILDDISABLENODEREUSE": "1",
            "UseSharedCompilation": "false",
        }
        for name, value in (self.workflow.get("env") or {}).items():
            base[name] = context.fill(value)
            context.values[f"env.{name}"] = base[name]
        started = datetime.datetime.now(datetime.timezone.utc)
        clock = time.monotonic()
        failed = []
        ran = 0
        with open(self.log_path(key), "w", encoding="utf-8") as log:
            for step in self.workflow["jobs"][job]["steps"]:
                name = context.fill(step.get("name") or step.get("uses", "?"))
                if (step.get("name") in SKIPPED) or step.get("uses", "").startswith(SKIPPED_ACTIONS):
                    continue
                context.cancelled = self.cancelled
                if not context.runs(step.get("if")):
                    continue
                print(f"\n=== {name}", file=log, flush=True)
                if "run" in step:
                    env = {**base, **{k: context.fill(v) for k, v in (step.get("env") or {}).items()}}
                    minutes = step.get("timeout-minutes") or STEP_MINUTES
                    code = lane.step(context.fill(step["run"]), step.get("shell"), env, minutes, log, lambda: self.cancelled)
                    ran += 1
                else:
                    code = self.artifact(step, context, lane)
                print(f"=== {name}: exit {code}", file=log, flush=True)
                if step.get("id"):
                    context.steps[step["id"]] = "success" if code == 0 else "failure"
                if code != 0 and step.get("continue-on-error") is not True:
                    context.failed = True
                    failed.append(name)
        if self.cancelled:
            return None
        if ran == 0:
            raise HarnessError("no step ran")
        return {
            "ok": not failed,
            "failed": failed,
            "startedAt": started.strftime("%Y-%m-%dT%H:%M:%SZ"),
            "seconds": round(time.monotonic() - clock),
            "sdk": self.sdk,
        }

    def artifact(self, step, context, lane):
        action = step.get("uses", "")
        options = {name: context.fill(value) for name, value in (step.get("with") or {}).items()}
        path = Path(options.get("path", ""))
        path = path if path.is_absolute() else lane.root / path
        if action.startswith("actions/upload-artifact@"):
            if path.is_dir():
                shutil.copytree(path, self.artifacts / options["name"], dirs_exist_ok=True)
            return 0
        if action.startswith("actions/download-artifact@") and "pattern" in options:
            found = [folder for folder in self.artifacts.glob(options["pattern"]) if folder.is_dir()]
            for folder in found:
                shutil.copytree(folder, path / folder.name, dirs_exist_ok=True)
            return 0 if found else 1
        if action.startswith("actions/download-artifact@") and "name" in options:
            folder = self.artifacts / options["name"]
            if not folder.is_dir():
                return 1
            shutil.copytree(folder, path, dirs_exist_ok=True)
            return 0
        raise HarnessError(f"an action local_run.py does not know: {action}")

    def cancel(self, *_):
        self.cancelled = True


def run(args):
    commit = git("rev-parse", "--verify", f"{args.commit}^{{commit}}")
    workflow = load_workflow(commit)
    known = {job: name for name, jobs in SETS.items() for job in jobs}
    jobs = list(args.job or []) or list(SETS[args.set])
    for job in jobs:
        if job not in known or job not in workflow["jobs"]:
            raise HarnessError(f"no job {job}: {', '.join(known)}")
    names = {known[job] for job in jobs}
    if len(names) > 1:
        raise HarnessError("the jobs of push and of sweep fetch different files: run them apart")
    if args.tools and not Path(args.tools).is_file():
        raise HarnessError(f"no file {args.tools}")
    # A folder of its own, because a run empties it.
    work = (Path(args.work).expanduser().resolve() if args.work else Path.home() / ".cache") / "darkraise-local-run"
    work.mkdir(parents=True, exist_ok=True)
    records().mkdir(exist_ok=True)
    import fcntl

    with open(work / "lock", "w", encoding="utf-8") as lock, open(records() / "lock", "w", encoding="utf-8") as record_lock:
        try:
            for handle in (lock, record_lock):
                fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as error:
            raise HarnessError(f"another local run uses {work} or writes this repository's records") from error
        if shutil.which("systemctl"):
            subprocess.run(["systemctl", "stop", f"{unit_prefix(work)}-*.scope"], capture_output=True, timeout=120)
        plan = Run(commit, workflow, jobs, known, work, args.failed)
        for stop in (signal.SIGTERM, signal.SIGINT, signal.SIGHUP):
            signal.signal(stop, plan.cancel)
        tools = str(Path(args.tools).resolve()) if args.tools else None
        lanes = []
        try:
            for number in range(1, min(args.lanes, max(len(plan.pending), 1)) + 1):
                lanes.append(Lane(number, commit, work, tools, names.copy().pop()))
            threads = [threading.Thread(target=plan.lane, args=(lane,)) for lane in lanes]
            for thread in threads:
                thread.start()
            for thread in threads:
                thread.join()
        finally:
            for lane in lanes:
                lane.remove()
    if plan.error:
        raise HarnessError(plan.error)
    if plan.cancelled:
        raise HarnessError("cancelled")
    red = [
        key
        for job in jobs
        for key in plan.record["jobs"][job]["expected"]
        if (plan.record["jobs"][job]["instances"].get(key) or {}).get("ok") is not True
    ]
    print(f"local run of {commit[:9]}: {'green' if not red else 'red ' + ', '.join(red)}")
    return 1 if red else 0


def show(args):
    commit = git("rev-parse", "--verify", f"{args.commit}^{{commit}}")
    for name in SETS:
        left = missing(name, lambda sha, _: sha == commit)
        print(f"{name}: {'green' if not left else 'not green: ' + ', '.join(left)}")
    return 0


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    commands = parser.add_subparsers(dest="command", required=True)
    runner = commands.add_parser("run")
    what = runner.add_mutually_exclusive_group(required=True)
    what.add_argument("--set", choices=sorted(SETS))
    what.add_argument("--job", action="append")
    runner.add_argument("--commit", default="HEAD")
    runner.add_argument("--failed", action="store_true", help="only what the record does not show green")
    runner.add_argument("--lanes", type=int, default=2, choices=range(1, 5))
    runner.add_argument("--work")
    runner.add_argument("--tools")
    shower = commands.add_parser("show")
    shower.add_argument("--commit", default="HEAD")
    args = parser.parse_args()
    try:
        return run(args) if args.command == "run" else show(args)
    except (HarnessError, subprocess.SubprocessError, OSError) as error:
        print(f"local_run: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
