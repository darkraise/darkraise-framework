import json
import os
import re
import subprocess
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from test_workflows import jobs, read, top_level_block  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
REGISTER = os.path.join(ROOT, "tests", "assets", "verification", "register.json")
DEFAULTS = {
    "windows": False, "macos": False, "references": "", "corpus": False, "bench": False, "bench_rows": "",
    "fuzz": "", "fuzz_minutes": 60, "aot": False, "scenes": False, "scenes_args": "", "captures": "", "captures_args": "",
    "webview": False, "rest": False, "sweep": False, "remote": False,
}


def evaluate(expression, event, inputs, ref="feat/fixture"):
    """A GitHub expression of ==, !=, &&, ||, !, parentheses and startsWith(github.ref_name, '...') over
    github.event_name and inputs.*, in a run where nothing was cancelled."""
    expression = expression.strip().replace("cancelled()", "False")
    expression = re.sub(r"startsWith\(github\.ref_name, '([^']*)'\)", lambda m: str(ref.startswith(m.group(1))), expression)
    if expression.startswith("${{") and expression.endswith("}}"):
        expression = expression[3:-2]
    python = re.sub(r"github\.event_name", "EVENT", expression)
    python = re.sub(r"inputs\.([a-z_]+)", r"INPUTS['\1']", python)
    python = python.replace("&&", " and ").replace("||", " or ")
    python = re.sub(r"!(?!=)", " not ", python)
    return eval(python, {"__builtins__": {}}, {"EVENT": event, "INPUTS": dict(DEFAULTS, **inputs)})


def job_field(body, key):
    for line in body:
        match = re.match(rf"^    {key}:\s*(.+)$", line)
        if match:
            return match.group(1).strip()
    return None


def call_with(body):
    values, inside = {}, False
    for line in body:
        if re.match(r"^    with:\s*$", line):
            inside = True
            continue
        if inside:
            match = re.match(r"^      ([\w-]+):\s*(.+)$", line)
            if not match:
                break
            values[match.group(1)] = match.group(2).strip()
    return values


def running(event, inputs, ref="feat/fixture"):
    """The jobs that run: a job without a condition is skipped when the one it needs is."""
    ci = jobs(read("ci.yml"))

    def runs(job):
        condition, needs = job_field(ci[job], "if"), job_field(ci[job], "needs")
        return (needs is None or runs(needs)) and (condition is None or evaluate(condition, event, inputs, ref))

    return sorted(job for job in ci if runs(job))


def fuzz_ids():
    with open(REGISTER, encoding="utf-8") as handle:
        return [asset["id"][len("fuzz.") :] for asset in json.load(handle)["assets"] if asset["id"].startswith("fuzz.")]


class NightlySweepTests(unittest.TestCase):
    def test_nightly_triggers(self):
        lines = read("nightly.yml")
        on = "\n".join(top_level_block(lines, "on"))
        self.assertNotIn("push", on)
        self.assertRegex(on, r"\n  workflow_dispatch:")
        crons = re.findall(r"- cron: \"([^\"]+)\"", on)
        self.assertEqual(1, len(crons), on)
        self.assertNotEqual("0", crons[0].split()[0])

    def test_one_nightly_at_a_time(self):
        # One of one group runs, and queue: max lets every other wait: without it a third run cancels the second.
        block = [line.strip() for line in top_level_block(read("nightly.yml"), "concurrency")]
        self.assertIn("group: nightly", block)
        self.assertIn("queue: max", block)
        self.assertNotIn("cancel-in-progress: true", block)

    def test_nightly_calls_the_sweeps(self):
        nightly = jobs(read("nightly.yml"))
        calls = {job: call_with(body) for job, body in nightly.items() if job_field(body, "uses") == "./.github/workflows/ci.yml"}
        self.assertIn({"corpus": "true", "sweep": "true"}, calls.values())
        self.assertIn({"aot": "true", "sweep": "true"}, calls.values())
        fuzz = [job for job, values in calls.items() if values.get("fuzz") == "${{ matrix.target }}"]
        self.assertEqual(1, len(fuzz), calls)
        self.assertEqual("61", calls[fuzz[0]].get("fuzz_minutes"))
        body = "\n".join(nightly[fuzz[0]])
        # The account has 20 runners: the campaigns leave most of them to the push runs.
        self.assertLessEqual(int(re.search(r"max-parallel: (\d+)", body).group(1)), 8)
        targets = "\n".join(nightly["targets"])
        self.assertIn("tests/assets/verification/register.json", targets)
        script = re.search(r"python3 -c '([^']+)'", targets).group(1)
        printed = subprocess.run([sys.executable, "-c", script], cwd=ROOT, capture_output=True, text=True, timeout=60, check=True).stdout
        self.assertEqual(fuzz_ids(), json.loads(printed))

    def test_called_ci_runs_only_the_asked_jobs(self):
        ci_on = "\n".join(top_level_block(read("ci.yml"), "on"))
        self.assertIn("\n  workflow_call:", ci_on)
        portable = jobs(read("ci.yml"))["portable"]
        corpus = {"corpus": True}
        self.assertIn("portable", running("schedule", corpus))
        self.assertTrue(evaluate(call_with(portable)["corpus"], "schedule", corpus))
        self.assertEqual(["fuzz"], running("schedule", {"fuzz": "jpeg-decode"}))
        self.assertEqual(["portable", "scenes"], running("push", {}))
        self.assertEqual(["scenes"], running("workflow_dispatch", {"scenes": True}))
        self.assertIn("aot", running("schedule", {"aot": True}))
        self.assertEqual(["windows", "windows-agree", "windows-data"], running("workflow_dispatch", {"windows": True}))
        for beside in ("rest", "corpus", "macos", "aot"):
            self.assertIn("portable", running("workflow_dispatch", {"windows": True, beside: True}), beside)

    def test_a_sweep_call_runs_only_its_leg(self):
        portable = jobs(read("ci.yml"))["portable"]
        called = jobs(read("portable-tests.yml"))

        def inner(event, inputs):
            values = dict(inputs, macos=False, database=True)
            values["corpus"] = evaluate(call_with(portable)["corpus"], event, inputs)
            values["only"] = evaluate(call_with(portable)["only"], event, inputs)
            running_jobs = []
            for job, body in called.items():
                condition = job_field(body, "if")
                if condition is None or evaluate(condition, event, values):
                    running_jobs.append(job)
            return sorted(running_jobs)

        for event in ("schedule", "workflow_dispatch"):
            self.assertEqual(["corpus"], inner(event, {"corpus": True, "sweep": True}), event)
            self.assertEqual(["aot-app"], inner(event, {"aot": True, "sweep": True}), event)
        push = inner("push", {})
        data = {"data-jit", "data-aot", "data-agree", "data-selection", "data-sample", "sqlite-reference"}
        framework = {"framework-jit", "framework-aot", "framework-agree"}
        self.assertTrue({"tools", "test", "aot-app"} | data | framework <= set(push))
        self.assertNotIn("corpus", push)
        self.assertEqual(sorted(push + ["corpus"]), inner("workflow_dispatch", {"corpus": True}))
        self.assertEqual(push, inner("workflow_dispatch", {"aot": True}))
        remote = ["remote", "remote-sample", "remote-windows", "remote-sample-windows"]
        # A dispatch on a Remote ref passes remote: four more jobs, and none beside a sweep's own leg. What a push there runs
        # is in test_remote_ci_scope.py.
        self.assertEqual(sorted(push + remote), inner("workflow_dispatch", {"remote": True}))
        self.assertEqual(["aot-app"], inner("workflow_dispatch", {"aot": True, "sweep": True, "remote": True}))


if __name__ == "__main__":
    unittest.main()
