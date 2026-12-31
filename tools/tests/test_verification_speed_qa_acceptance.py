"""Acceptance tests of the verification-speed spec (A1 to A6, A9 to A11, A13, A14), written from its text.

The C# statement A10 is in tests/Darkraise.Acceptance.Tests/verification-speed.acceptance.cs; its second half, a
focused run with assets unfetched, is here. Every test that needs tools/test.sh runs a copy of it inside a temporary
repository with a stubbed dotnet; nothing here pushes or dispatches a workflow.
"""

import glob
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import time
import unittest

import yaml

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRATCH = "/var/tmp" if os.path.isdir("/var/tmp") else None
BASE = "7a2d9aff320c1120409a81047a62f9032f347f12"
CORE_COMMAND = "tools/test.sh --project core --exclude-trait Category=Corpus"
POINTER = (
    "version https://git-lfs.github.com/spec/v1\n"
    "oid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\n"
    "size 12345\n"
)


def read(path):
    with open(os.path.join(ROOT, path), encoding="utf-8") as handle:
        return handle.read()


def write(root, relative, content, mode=None):
    path = os.path.join(root, relative)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as handle:
        handle.write(content.encode() if isinstance(content, str) else content)
    if mode:
        os.chmod(path, mode)
    return path


def run(command, cwd, env=None, timeout=120):
    return subprocess.run(command, cwd=cwd, env=env, capture_output=True, text=True, timeout=timeout)


def git(cwd, *args):
    result = run(["git", *args], cwd)
    if result.returncode != 0:
        raise AssertionError(f"git {' '.join(args)}: {result.stdout}{result.stderr}")
    return result.stdout.strip()


def scratch_dir(test, prefix):
    path = os.path.realpath(tempfile.mkdtemp(prefix=prefix, dir=SCRATCH))
    test.addCleanup(shutil.rmtree, path, True)
    return path


# ---------------------------------------------------------------- the gates manifest


def parse_gates(text):
    gates, current, field, fenced = {}, None, None, False
    for line in text.splitlines():
        if re.match(r"^(```|~~~)", line):
            fenced = not fenced
            continue
        if fenced:
            continue
        heading = re.match(r"^## (\d+)\. (.+)$", line)
        if heading:
            current = {"title": heading.group(2).strip()}
            gates[int(heading.group(1))] = current
            field = None
            continue
        if current is None:
            continue
        named = re.match(r"^([A-Za-z][A-Za-z-]*):\s*(.*)$", line)
        if named and named.group(1) not in current:
            field = named.group(1)
            current[field] = named.group(2).strip()
        elif named:
            field = None
        elif field and line.startswith("  "):
            current[field] += " " + line.strip()
        elif not line.strip():
            field = None
    for gate in gates.values():
        command = gate.get("Command", "")
        if len(command) >= 2 and command[0] == "`" and command[-1] == "`":
            gate["Command"] = command[1:-1]
    return gates


def seconds(budget):
    match = re.fullmatch(r"(\d+)\s*(s|sec|m|min|h)?", budget.strip())
    if not match:
        raise AssertionError(f"unreadable Budget {budget!r}")
    return int(match.group(1)) * {"s": 1, "sec": 1, None: 1, "m": 60, "min": 60, "h": 3600}[match.group(2)]


def gate_by_title(gates, title):
    found = [n for n, g in gates.items() if g["title"] == title]
    if len(found) != 1:
        raise AssertionError(f"gate {title!r}: {found}")
    return found[0]


class GatesManifestAcceptance(unittest.TestCase):
    def setUp(self):
        self.gates = parse_gates(read("docs/dforge/gates.md"))

    def test_a1_every_gate_declares_tier_and_budget_and_the_branch_path_fits(self):
        """A1: Tier and Budget on every gate; sweep, review and budget sums as the spec states."""
        gates = self.gates
        self.assertTrue(set(range(1, 15)) <= set(gates), sorted(gates))
        for number, gate in gates.items():
            self.assertIn("Tier", gate, f"gate {number}")
            self.assertIn("Budget", gate, f"gate {number}")
            self.assertIn(gate["Tier"], {"branch", "sweep", "task"}, f"gate {number}")
            self.assertGreaterEqual(seconds(gate["Budget"]), 1, f"gate {number}")
        for number in (4, 6, 10):
            self.assertEqual("sweep", gates[number]["Tier"], f"gate {number}")
            self.assertEqual("nightly.yml", gates[number].get("CI"), f"gate {number}")
        for number in (7, 8, 9):
            self.assertEqual("review", gates[number].get("Evidence"), f"gate {number}")
        core = gate_by_title(gates, "Core suite")
        tools = gate_by_title(gates, "Tool tests")
        self.assertEqual(CORE_COMMAND, gates[core]["Command"])
        group = {5, 13, core, tools}
        for number in (5, core, tools):
            self.assertEqual("ci.yml", gates[number].get("CI"), f"gate {number}")
            self.assertEqual("branch", gates[number]["Tier"], f"gate {number}")
        self.assertEqual(900, seconds(gates[5]["Budget"]))
        for number in group:
            self.assertLessEqual(seconds(gates[number]["Budget"]), 900, f"gate {number}")
        # "Rest of the suite" is no part of any other branch's path; its own dispatch is held to the same 1800 s.
        rest = gate_by_title(gates, "Rest of the suite")
        self.assertIn("a branch whose name starts with", gates[rest]["Applies"])
        self.assertIn("feat/remote", gates[rest]["Applies"])
        self.assertLessEqual(seconds(gates[rest]["Budget"]), 1800)
        serial = sum(seconds(g["Budget"]) for n, g in gates.items() if g["Tier"] == "branch" and n not in group | {rest})
        self.assertLessEqual(serial + 900, 1800, f"serial branch gates sum to {serial} s")

    def test_a3_no_branch_gate_dispatches_fuzz_corpus_or_the_aot_matrix(self):
        """A3 (neg): the branch gates start no campaign, corpus run or NativeAOT matrix; no plan names a wrapper."""
        dispatch = re.compile(r"(\bfuzz=|corpus=true|aot=true|fuzz_floor|fuzz/run\.py|Corpus tests|AOT tests \()")
        seen = 0
        for number, gate in self.gates.items():
            if gate.get("Tier", "branch") != "branch":
                continue
            command = gate["Command"]
            self.assertIsNone(dispatch.search(command), f"gate {number}: {command}")
            for script in re.findall(r"tools/[\w./-]+\.(?:py|sh)", command):
                path = os.path.join(ROOT, script)
                if os.path.isfile(path):
                    seen += 1
                    self.assertIsNone(dispatch.search(read(script)), f"gate {number}: {script} dispatches")
        self.assertGreaterEqual(seen, 4)

        allowed = {"tools/test.sh", "tools/build.sh", "tools/ci-wait.sh", "tools/ci-dispatch.sh"}
        plans = [p for p in sorted(glob.glob(os.path.join(ROOT, "docs/dforge/plans/*.md"))) if os.path.basename(p) >= "2026-12-13"]
        self.assertTrue(plans)
        for plan in plans:
            with open(plan, encoding="utf-8") as handle:
                header = next((l for l in handle if l.startswith("**Integration check:**")), "")
            names = os.path.basename(plan)
            self.assertNotIn(".dforge/", header, names)
            self.assertNotIn("integration-check", header, names)
            for script in re.findall(r"[\w./-]+\.sh\b", header):
                self.assertIn(script, allowed, f"{names} names a wrapper script")


# ---------------------------------------------------------------- ci-run against a fixture repository


def find_ci_run():
    candidates = []
    if os.environ.get("DFORGE_PLUGIN_ROOT"):
        candidates.append(os.path.join(os.environ["DFORGE_PLUGIN_ROOT"], "scripts", "ci-run"))
    home = os.path.expanduser("~")
    candidates += sorted(glob.glob(os.path.join(home, ".claude*", "plugins", "cache", "*", "dforge", "*", "scripts", "ci-run")), reverse=True)
    return next((c for c in candidates if os.path.isfile(c)), None)


class CiRunAcceptance(unittest.TestCase):
    @unittest.skipUnless(find_ci_run() and shutil.which("jq"), "dforge's ci-run or jq is not installed")
    def test_a2_ci_run_covers_the_core_suite_and_tool_tests_gates(self):
        """A2: the Core suite integration check and CI: ci.yml leave both suite gates covered, none local."""
        base = scratch_dir(self, "vspeed-ci-run-")
        repo = os.path.join(base, "repo")
        os.makedirs(repo)
        git(repo, "init", "-q", "-b", "master")
        git(repo, "config", "user.email", "qa@example.invalid")
        git(repo, "config", "user.name", "qa")
        os.makedirs(os.path.join(repo, ".github", "workflows"))
        shutil.copy(os.path.join(ROOT, ".github", "workflows", "ci.yml"), os.path.join(repo, ".github", "workflows", "ci.yml"))
        os.makedirs(os.path.join(repo, "docs", "dforge"))
        shutil.copy(os.path.join(ROOT, "docs", "dforge", "gates.md"), os.path.join(repo, "docs", "dforge", "gates.md"))
        write(repo, "README.md", "fixture\n")
        git(repo, "add", "-A")
        git(repo, "commit", "-qm", "base")
        git(base, "clone", "-q", "--bare", repo, os.path.join(base, "origin.git"))
        git(repo, "remote", "add", "origin", os.path.join(base, "origin.git"))
        git(repo, "switch", "-q", "-c", "feat/fixture")
        write(repo, "src/Darkraise/A.cs", "class A {}\n")
        write(repo, "tests/t.txt", "t\n")
        plan = write(
            repo,
            "docs/dforge/plans/2026-12-14-fixture.md",
            f"# Fixture\n\n**Goal:** fixture\n**Integration check:** `{CORE_COMMAND}`\n"
            "**CI:** `ci.yml` — local: `echo local-only`\n\n### Task 1: One\n\nDo it.\n",
        )
        git(repo, "add", "-A")
        git(repo, "commit", "-qm", "change")
        stubs = os.path.join(base, "bin")
        sha = git(repo, "rev-parse", "HEAD")
        write(
            stubs,
            "gh",
            "#!/bin/sh\n"
            'case "$1 $2" in\n'
            f'  "run list") echo \'[{{"databaseId":4242,"headSha":"{sha}"}}]\' ;;\n'
            "esac\nexit 0\n",
            0o755,
        )
        write(stubs, "auto-run", "#!/bin/sh\nexit 3\n", 0o755)
        env = dict(
            os.environ,
            PATH=stubs + os.pathsep + os.environ["PATH"],
            CI_RUN_AUTO_RUN=os.path.join(stubs, "auto-run"),
            CI_RUN_FIND_SECONDS="10",
        )
        result = run(["bash", find_ci_run(), "push", plan], repo, env, timeout=180)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        covered = [l[len("covered: "):] for l in result.stdout.splitlines() if l.startswith("covered: ")]
        local = [l[len("local: "):] for l in result.stdout.splitlines() if l.startswith("local: ")]
        gates = parse_gates(read("docs/dforge/gates.md"))
        tool_tests = gates[gate_by_title(gates, "Tool tests")]["Command"]
        self.assertIn(CORE_COMMAND, covered, result.stdout)
        self.assertIn(tool_tests, covered, result.stdout)
        self.assertNotIn(CORE_COMMAND, local)
        self.assertNotIn(tool_tests, local)


# ---------------------------------------------------------------- sweep_green.py


class SweepGreenAcceptance(unittest.TestCase):
    def setUp(self):
        self.base = scratch_dir(self, "vspeed-sweep-")
        self.repo = os.path.join(self.base, "repo")
        os.makedirs(self.repo)
        git(self.repo, "init", "-q", "-b", "master")
        git(self.repo, "config", "user.email", "qa@example.invalid")
        git(self.repo, "config", "user.name", "qa")
        write(self.repo, ".github/workflows/nightly.yml", "name: Nightly\non:\n  workflow_dispatch:\njobs: {}\n")
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-qm", "master")
        git(self.repo, "switch", "-q", "-c", "feat/x")
        write(self.repo, "change.txt", "x\n")
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-qm", "branch")
        self.head = git(self.repo, "rev-parse", "HEAD")
        write(
            self.base,
            "bin/gh",
            "#!/usr/bin/env python3\n"
            "import json, os, sys\n"
            "a = sys.argv[1:]\n"
            "assert a[:2] == ['run', 'list'], a\n"
            "def opt(n):\n"
            "    return a[a.index(n) + 1] if n in a else None\n"
            "data = json.load(open(os.environ['GH_RUNS']))\n"
            "print(json.dumps(data.get(opt('--branch') + (':' + opt('--event') if opt('--event') else ''), [])))\n",
            0o755,
        )

    def stamp(self, hours_ago):
        return time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime(time.time() - hours_ago * 3600))

    def run_gate(self, runs):
        path = write(self.base, "runs.json", json.dumps(runs))
        env = dict(os.environ, PATH=os.path.join(self.base, "bin") + os.pathsep + os.environ["PATH"], GH_RUNS=path)
        env.pop("SWEEP_GREEN_NOW", None)
        return run([sys.executable, os.path.join(ROOT, "tools", "gates", "sweep_green.py")], self.repo, env, timeout=60)

    def nightly(self, conclusion, hours_ago, sha="m" * 40, status="completed"):
        return {
            "databaseId": 1,
            "status": status,
            "conclusion": conclusion,
            "createdAt": self.stamp(hours_ago),
            "headSha": sha,
            "url": "https://example.invalid/run/1",
        }

    def test_a4_a_fresh_successful_master_nightly_is_green(self):
        """A4: a successful master nightly under 36 hours old exits 0."""
        result = self.run_gate({"master": [self.nightly("success", 35.5)]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertTrue(result.stdout.startswith("sweep: green"), result.stdout)

    def test_a4_a_successful_nightly_dispatched_at_the_branch_head_is_green(self):
        """A4: a failed master nightly, but a successful dispatched nightly at the head, exits 0."""
        runs = {
            "master": [self.nightly("failure", 3)],
            "feat/x:workflow_dispatch": [self.nightly("success", 1, sha=self.head)],
        }
        result = self.run_gate(runs)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertTrue(result.stdout.startswith("sweep: green"), result.stdout)

    def test_a4_a_failed_stale_or_missing_run_is_red_with_its_reason(self):
        """A4: failed, stale and missing master runs print sweep: red with the reason and exit 1."""
        cases = {
            "failed": {"master": [self.nightly("failure", 2)]},
            "stale": {"master": [self.nightly("success", 37)]},
            "missing": {},
            "dispatched at another commit": {
                "master": [self.nightly("failure", 2)],
                "feat/x:workflow_dispatch": [self.nightly("success", 1, sha="f" * 40)],
            },
            "dispatched but failed": {
                "master": [self.nightly("failure", 2)],
                "feat/x:workflow_dispatch": [self.nightly("failure", 1, sha=self.head)],
            },
        }
        reasons = {"failed": "failed", "stale": "stale", "missing": "missing"}
        for name, runs in cases.items():
            with self.subTest(name):
                result = self.run_gate(runs)
                self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                self.assertTrue(result.stdout.startswith("sweep: red "), result.stdout)
                if name in reasons:
                    self.assertRegex(result.stdout, rf"^sweep: red {reasons[name]}\b")


# ---------------------------------------------------------------- workflows


def workflow(name):
    with open(os.path.join(ROOT, ".github", "workflows", name), encoding="utf-8") as handle:
        return yaml.safe_load(handle)


def events(wf):
    return wf.get("on", wf.get(True))


# The branch the expressions are read for: not one of the Remote programme, whose refs start the SSH test servers.
REF_NAME = "feat/fixture"

TOKEN = re.compile(r"\s*(?:('(?:[^']|'')*')|(&&|\|\||==|!=|!|\(|\))|([A-Za-z_][\w.]*))")


def evaluate(expression, event, inputs):
    """A workflow `if` or `with` value evaluated for an event and inputs; any other construct is an error."""
    if not isinstance(expression, str):
        return expression
    text = expression.strip()
    for call, value in (("always()", "true"), ("success()", "true"), ("cancelled()", "false"), ("failure()", "false")):
        text = text.replace(call, value)
    text = re.sub(
        r"startsWith\(github\.ref_name, '([^']*)'\)", lambda m: "true" if REF_NAME.startswith(m.group(1)) else "false", text
    )
    wrapped = re.fullmatch(r"\$\{\{(.*)\}\}", text, re.S)
    if wrapped:
        text = wrapped.group(1).strip()
    pieces, position = [], 0
    while position < len(text):
        match = TOKEN.match(text, position)
        if not match:
            raise ValueError(f"cannot read {text!r} at {position}")
        position = match.end()
        string, operator, name = match.groups()
        if string is not None:
            pieces.append(repr(string[1:-1].replace("''", "'")))
        elif operator is not None:
            pieces.append({"&&": " and ", "||": " or ", "!": " not "}.get(operator, operator))
        elif name == "github.event_name":
            pieces.append(repr(event))
        elif name.startswith("inputs."):
            pieces.append(repr(inputs[name[len("inputs."):]]))
        elif name in ("true", "false"):
            pieces.append("True" if name == "true" else "False")
        else:
            raise ValueError(f"unsupported {name!r} in {expression!r}")
    return eval("".join(pieces), {"__builtins__": {}}, {})  # noqa: S307 - the operands were built above


def input_defaults(wf):
    declared = events(wf).get("workflow_call", {}).get("inputs", {})
    return {n: spec.get("default", False if spec.get("type") == "boolean" else "") for n, spec in declared.items()}


def jobs_running(wf, event, inputs):
    """The jobs that run: one is skipped when a job it needs is, unless its condition asks for the run's status."""

    def runs(name):
        condition, needs = wf["jobs"][name].get("if", True), wf["jobs"][name].get("needs", [])
        needs = [needs] if isinstance(needs, str) else needs
        asks = re.search(r"\b(always|cancelled|failure)\(\)", str(condition))
        return (bool(asks) or all(map(runs, needs))) and bool(evaluate(condition, event, inputs))

    return [name for name in wf["jobs"] if runs(name)]


def called_inputs(job, event, caller_inputs, target):
    values = input_defaults(target)
    for name, value in (job.get("with") or {}).items():
        if isinstance(value, str) and "${{" in value:
            value = evaluate(value.replace("matrix.target", "'some-target'"), event, caller_inputs)
        values[name] = value
    return values


class WorkflowsAcceptance(unittest.TestCase):
    def test_a5_nightly_runs_on_schedule_and_dispatch_and_covers_the_sweeps(self):
        """A5: nightly.yml has the schedule and dispatch triggers, the corpus, four NativeAOT platforms and a 61-minute fuzz job per target."""
        nightly, ci, portable = workflow("nightly.yml"), workflow("ci.yml"), workflow("portable-tests.yml")
        self.assertEqual({"schedule", "workflow_dispatch"}, set(events(nightly)))
        self.assertTrue(events(nightly)["schedule"][0]["cron"])

        calls = {n: j for n, j in nightly["jobs"].items() if j.get("uses") == "./.github/workflows/ci.yml"}
        by_input = {}
        for name, job in calls.items():
            for key in (job.get("with") or {}):
                by_input[key] = job
        self.assertTrue({"corpus", "aot", "fuzz", "fuzz_minutes"} <= set(by_input), sorted(by_input))
        self.assertIs(True, by_input["corpus"]["with"]["corpus"])
        self.assertIs(True, by_input["aot"]["with"]["aot"])
        self.assertEqual(61, by_input["fuzz"]["with"]["fuzz_minutes"])

        for event in ("schedule", "workflow_dispatch"):
            corpus = called_inputs(by_input["corpus"], event, {}, ci)
            self.assertIn("portable", jobs_running(ci, event, corpus), event)
            inner = called_inputs(ci["jobs"]["portable"], event, corpus, portable)
            self.assertIn("corpus", jobs_running(portable, event, inner), f"the corpus run under {event}")

            aot = called_inputs(by_input["aot"], event, {}, ci)
            self.assertIn("aot", jobs_running(ci, event, aot), event)
            self.assertIn("portable", jobs_running(ci, event, aot), event)
            rids = {entry["rid"] for entry in ci["jobs"]["aot"]["strategy"]["matrix"]["include"]}
            steps = {s.get("name") for s in portable["jobs"]["aot-app"]["steps"]}
            self.assertEqual({"win-x64", "linux-arm64", "osx-arm64"}, rids)
            self.assertIn("AOT tests (linux-x64)", steps)
            self.assertTrue(any(s.get("name") == "AOT tests (win-x64, x86-64-v3)" for s in ci["jobs"]["aot"]["steps"]))

            fuzz = called_inputs(by_input["fuzz"], event, {}, ci)
            self.assertIn("fuzz", jobs_running(ci, event, fuzz), event)
            self.assertEqual(61, fuzz["fuzz_minutes"])

        job = by_input["fuzz"]
        self.assertIn("matrix.target", str(job["with"]["fuzz"]))
        self.assertIn("fromJSON(needs.", str(job["strategy"]["matrix"]["target"]))
        register = json.loads(read("tests/assets/verification/register.json"))
        registered = [a["id"] for a in register["assets"] if a["id"].startswith("fuzz.")]
        self.assertGreater(len(registered), 0)
        targets_job = nightly["jobs"][job["needs"] if isinstance(job["needs"], str) else job["needs"][0]]
        step = next(s for s in targets_job["steps"] if "pick.py" in s.get("run", ""))
        folder = scratch_dir(self, "vspeed-nightly-")
        output, gh = os.path.join(folder, "out"), os.path.join(folder, "gh")
        with open(gh, "w", encoding="utf-8") as handle:
            handle.write("#!/bin/sh\nexit 1\n")
        os.chmod(gh, 0o755)
        env = dict(os.environ, GITHUB_OUTPUT=output, GITHUB_STEP_SUMMARY=os.devnull, GITHUB_EVENT_NAME="schedule", PATH=folder + os.pathsep + os.environ["PATH"])
        result = run(["bash", "-ec", step["run"]], ROOT, env, timeout=60)
        self.assertEqual(0, result.returncode, result.stderr)
        with open(output, encoding="utf-8") as handle:
            ids = json.loads(re.search(r"^\w+=(\[.*\])$", handle.read(), re.M).group(1))
        self.assertGreaterEqual(len(ids), len(registered) // 7)
        self.assertLessEqual(set(ids), {r.removeprefix("fuzz.") for r in registered})

        for event in ("push",):
            self.assertNotIn("push", events(nightly))
            top = jobs_running(ci, event, input_defaults(ci))
            self.assertEqual(["portable", "scenes"], sorted(set(top) & {"portable", "scenes", "aot", "fuzz", "bench", "windows"}))
            inner = called_inputs(ci["jobs"]["portable"], event, input_defaults(ci), portable)
            self.assertNotIn("corpus", jobs_running(portable, event, inner))
            self.assertNotIn("macos", jobs_running(portable, event, inner))

    OLD_PUSH_STEPS = [
        "Remove the image's .NET",
        "Host check",
        "LFS objects",
        "Bench tools",
        "Tool tests",
        "Build",
        "Test",
        "Upload encode differences",
        "Publish the AOT test app",
        "AOT tests (linux-x64)",
        "Publish the AOT test app (x86-64-v3)",
        "AOT tests (linux-x64, x86-64-v3)",
        "Build the framework tests",
        "Framework tests (JIT)",
        "Publish the framework tests",
        "Framework tests (linux-x64)",
        "Framework runs agree",
        "Framework coverage",
        "Rebuild reports from journals",
        "Publish the data test app",
        "Publish the data test app with PostgreSQL only",
        "Publish the data test app with MySQL only",
        "Publish the data test app with SQL Server only",
        "Data driver selection",
        "Publish the data sample",
        "Start database servers",
        "Data tests",
        "Data tests (NativeAOT)",
        "Data runs agree",
        "Data sample (linux-x64)",
        "Stop database servers",
        "Summary",
        "Shut down the build server",
    ]
    PER_JOB_STEPS = {
        "Remove the image's .NET",
        "Host check",
        "LFS objects",
        "Bench tools",
        "Build",
        "Start database servers",
        "Stop database servers",
        "Summary",
        "Shut down the build server",
    }

    def test_a6_every_old_push_step_runs_in_the_new_push_run(self):
        """A6 (neg): each step name of the 2026-12-13 portable / linux job on a push is in the new push run, none dropped."""
        old = yaml.safe_load(subprocess.run(["git", "show", f"{BASE}:.github/workflows/portable-tests.yml"], cwd=ROOT, capture_output=True, text=True).stdout or "{}")
        if old:
            listed = {s["name"] for s in old["jobs"]["linux"]["steps"] if "name" in s}
            self.assertEqual(set(self.OLD_PUSH_STEPS), listed - {"Cache the libwebp test data", "Cache the BMP suite", "Generate the nightly corpora", "Corpus tests"})

        ci, portable = workflow("ci.yml"), workflow("portable-tests.yml")
        defaults = input_defaults(ci)
        inputs = called_inputs(ci["jobs"]["portable"], "push", defaults, portable)
        self.assertIs(True, inputs["database"])
        homes = {}
        for job in jobs_running(portable, "push", inputs):
            for step in portable["jobs"][job]["steps"]:
                if "name" in step:
                    homes.setdefault(re.sub(r"\$\{\{.*?\}\}", "<>", step["name"]), set()).add(job)
        for job in jobs_running(ci, "push", defaults):
            if job != "portable":
                for step in ci["jobs"][job].get("steps", []):
                    if "name" in step:
                        homes.setdefault(step["name"], set()).add(f"ci:{job}")
        for name in self.OLD_PUSH_STEPS:
            with self.subTest(name):
                jobs = set()
                for step_name, where in homes.items():
                    if step_name == name or (name == "Test" and re.fullmatch(r"Test \(<>/\d+\)", step_name)):
                        jobs |= where
                self.assertGreaterEqual(len(jobs), 1, f"{name!r} is dropped")
                if name not in self.PER_JOB_STEPS:
                    self.assertEqual(1, len(jobs), f"{name!r} runs in {sorted(jobs)}")


# ---------------------------------------------------------------- tools/test.sh in a temporary repository


COPIED_TOP_LEVEL = ("test.sh", "lib.sh", "lfs-include.py", "lfs-pointers.py")
EXECUTABLES = {
    "tests/Darkraise.Tests/bin/Debug/net11.0/Darkraise.Tests": "xunit",
    "tests/Darkraise.Acceptance.Tests/bin/Debug/net11.0/Darkraise.Acceptance.Tests": "acceptance",
    "tests/Darkraise.Core.Tests/bin/Debug/net11.0/darkraise-core-tests": "native",
}


class TestShAcceptance(unittest.TestCase):
    def make_repo(self, pointer, linked=False):
        base = scratch_dir(self, "vspeed-testsh-")
        main = os.path.join(base, "main")
        os.makedirs(main)
        git(main, "init", "-q", "-b", "master")
        git(main, "config", "user.email", "qa@example.invalid")
        git(main, "config", "user.name", "qa")
        for name in COPIED_TOP_LEVEL:
            with open(os.path.join(ROOT, "tools", name), "rb") as source:
                write(main, f"tools/{name}", source.read(), 0o755)
        register = {"schemaVersion": 1, "assets": [{"id": "a", "storage": "lfs", "gate": "commit", "pathGlob": "a/**"}]}
        write(main, "tests/assets/verification/register.json", json.dumps(register))
        write(main, "tests/assets/verification/a/x.bin", POINTER if pointer else b"real bytes")
        git(main, "add", "-A")
        git(main, "commit", "-qm", "fixture")
        repo = main
        if linked:
            repo = os.path.join(base, "linked")
            git(main, "worktree", "add", "-q", "-b", "linked", repo)
        bin_dir = os.path.join(base, "stub-bin")
        self.dotnet_log = os.path.join(base, "dotnet.log")
        self.exe_log = os.path.join(base, "exe.log")
        write(bin_dir, "dotnet", f'#!/bin/sh\necho "$*" >> "{self.dotnet_log}"\nexit 0\n', 0o755)
        write(bin_dir, "git-lfs", "#!/bin/sh\nexit 1\n", 0o755)
        for relative, kind in EXECUTABLES.items():
            write(
                repo,
                relative,
                f'#!/bin/sh\necho "{kind} $*" >> "{self.exe_log}"\n'
                'printf "  total: 1\\n  failed: 0\\n  succeeded: 1\\n  skipped: 0\\n"\nexit 0\n',
                0o755,
            )
        self.env = dict(os.environ, CI="1", PATH=bin_dir + os.pathsep + os.environ["PATH"])
        self.env.pop("DARKRAISE_TEST_CAPPED", None)
        return repo

    def run_tests(self, repo, *args):
        started = time.monotonic()
        result = run(["bash", "tools/test.sh", *args], repo, self.env, timeout=120)
        return result, time.monotonic() - started

    def log(self, path):
        if not os.path.exists(path):
            return []
        with open(path, encoding="utf-8") as handle:
            return handle.read().splitlines()

    def test_a9_a_full_core_run_with_an_unfetched_asset_stops_before_building(self):
        """A9: a pointer commit-gate asset and a failing fetch exit 1 within 10 s naming git lfs pull --include, no build."""
        repo = self.make_repo(pointer=True)
        result, took = self.run_tests(repo, "--project", "core")
        output = result.stdout + result.stderr
        self.assertEqual(1, result.returncode, output)
        self.assertLess(took, 10)
        self.assertIn("git lfs pull --include", output)
        self.assertEqual([], self.log(self.dotnet_log))
        self.assertEqual([], self.log(self.exe_log))

    def test_a10_a_focused_run_passes_with_assets_unfetched(self):
        """A10: a focused run of a test that reads no asset passes while a commit-gate asset is a pointer."""
        repo = self.make_repo(pointer=True)
        result, _ = self.run_tests(repo, "SomeTestThatReadsNoAsset")
        output = result.stdout + result.stderr
        self.assertEqual(0, result.returncode, output)
        self.assertNotIn("not fetched", output)
        self.assertNotEqual([], self.log(self.dotnet_log))

    def test_a11_a_linked_worktree_builds_with_node_reuse_off_and_never_shuts_the_server_down(self):
        """A11 (neg): -nodeReuse:false, never --disable-build-servers, never dotnet build-server shutdown."""
        repo = self.make_repo(pointer=False, linked=True)
        result, _ = self.run_tests(repo, "--project", "core")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        calls = self.log(self.dotnet_log)
        builds = [c for c in calls if c.startswith("build ")]
        self.assertNotEqual([], builds)
        for call in builds:
            self.assertIn("-nodeReuse:false", call.split())
        for call in calls:
            self.assertNotIn("--disable-build-servers", call)
            self.assertFalse(call.startswith("build-server"), call)
        for script in ("tools/test.sh", "tools/lib.sh"):
            self.assertNotIn("--disable-build-servers", read(script), script)

    def test_a14_no_acceptance_file_is_left_in_the_unit_project_and_core_runs_both(self):
        """A14: no acceptance-named C# file in Darkraise.Tests; a full core run runs both xUnit assemblies."""
        tracked = git(ROOT, "ls-files", "tests/Darkraise.Tests", "tests/Darkraise.Acceptance.Tests").splitlines()
        stale = [p for p in tracked if p.startswith("tests/Darkraise.Tests/") and p.endswith(".cs") and "acceptance" in os.path.basename(p).lower()]
        self.assertEqual([], stale)
        self.assertTrue([p for p in tracked if p.startswith("tests/Darkraise.Acceptance.Tests/") and p.endswith(".acceptance.cs")])

        repo = self.make_repo(pointer=False)
        result, _ = self.run_tests(repo, "--project", "core")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        ran = {line.split()[0] for line in self.log(self.exe_log)}
        self.assertEqual({"xunit", "acceptance", "native"}, ran)
        builds = " ".join(c for c in self.log(self.dotnet_log) if c.startswith("build "))
        self.assertIn("Darkraise.Acceptance.Tests.csproj", builds)


# ---------------------------------------------------------------- the no-pipelines guard


class NoPipelinesGuardAcceptance(unittest.TestCase):
    GUARD = "tools/tests/test_no_pipelines_in_tests.py"

    PYTHON = {
        "a gates script": 'import subprocess\ndef test_x():\n    subprocess.run(["python3", "tools/gates/fuzz_floor.py"])\n',
        "tools/test.sh": 'import subprocess\ndef test_x():\n    subprocess.run(["bash", "tools/test.sh", "--project", "core"])\n',
        "dotnet publish": 'import subprocess\ndef test_x():\n    subprocess.run(["dotnet", "publish", "tests/X/X.csproj", "-c", "Release"])\n',
        "tools/fuzz/run.py": 'import subprocess\ndef test_x():\n    subprocess.run(["python3", "tools/fuzz/run.py", "campaign"])\n',
    }
    CSHARP = {
        "a gates script": 'using System.Diagnostics;\npublic class T {\n  public void R() {\n    var s = new ProcessStartInfo("python3");\n    s.ArgumentList.Add("tools/gates/fuzz_floor.py");\n    Process.Start(s);\n  }\n}\n',
        "tools/test.sh": 'using System.Diagnostics;\npublic class T {\n  public void R() {\n    var s = new ProcessStartInfo("bash");\n    s.ArgumentList.Add("tools/test.sh");\n    Process.Start(s);\n  }\n}\n',
        "dotnet publish": 'using System.Diagnostics;\npublic class T {\n  public void R() {\n    var s = new ProcessStartInfo("dotnet") { ArgumentList = { "publish", "tests/X/X.csproj" } };\n    Process.Start(s);\n  }\n}\n',
        "tools/fuzz/run.py": 'using System.Diagnostics;\npublic class T {\n  public void R() {\n    var s = new ProcessStartInfo("python3");\n    s.ArgumentList.Add("tools/fuzz/run.py");\n    Process.Start(s);\n  }\n}\n',
    }

    def guard_run(self, files):
        base = scratch_dir(self, "vspeed-guard-")
        guard = os.path.join(base, self.GUARD)
        os.makedirs(os.path.dirname(guard))
        shutil.copy(os.path.join(ROOT, self.GUARD), guard)
        for relative, content in files.items():
            write(base, relative, content)
        return run([sys.executable, guard, "NoPipelinesInTestsTests.test_no_test_runs_a_pipeline"], base, timeout=120)

    def test_a13_the_guard_fails_on_each_kind_in_python_and_csharp_and_passes_the_tree(self):
        """A13 (neg): the guard fails for a gates script, tools/test.sh, dotnet publish and tools/fuzz/run.py in tests/ or tools/tests/."""
        clean = self.guard_run({"tools/tests/clean.py": "def test_x():\n    pass\n", "tests/A/Clean.cs": "public class Clean {}\n"})
        self.assertEqual(0, clean.returncode, clean.stdout + clean.stderr)
        for kind, source in self.PYTHON.items():
            with self.subTest(kind=kind, language="python"):
                result = self.guard_run({"tools/tests/offender.py": source})
                self.assertNotEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertIn("offender.py", result.stdout + result.stderr)
        for kind, source in self.CSHARP.items():
            with self.subTest(kind=kind, language="csharp"):
                result = self.guard_run({"tests/A/Offender.cs": source})
                self.assertNotEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertIn("Offender.cs", result.stdout + result.stderr)

        tree = run([sys.executable, os.path.join(ROOT, self.GUARD)], ROOT, timeout=300)
        self.assertEqual(0, tree.returncode, tree.stdout + tree.stderr)


if __name__ == "__main__":
    unittest.main()
