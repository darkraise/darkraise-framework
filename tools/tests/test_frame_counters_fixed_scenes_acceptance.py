"""Acceptance tests for the frame counters and fixed scenes epic: the script, the kept baselines and the workflow.

Written from the spec's acceptance statements A14, A15 and A16. Run with:

    python3 -m unittest -v tools/tests/test_frame_counters_fixed_scenes_acceptance.py
"""

import copy
import glob
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

import yaml

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "scenes.sh")
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
KEPT_BASELINES = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "results.jsonl")
FIVE_SCENES = ["cards-50", "list-scroll", "animation", "code-edit-10mb", "grid-sort-100k"]
ON_WINDOWS = sys.platform.startswith(("win", "cygwin", "msys"))


def run_script(args, env_extra=None, path_prefix=None):
    env = dict(os.environ)
    env.pop("GITHUB_ACTIONS", None)
    env.pop("DARKRAISE_SCENES_RESULTS", None)
    if env_extra:
        env.update(env_extra)
    if path_prefix:
        env["PATH"] = path_prefix + os.pathsep + env["PATH"]
    return subprocess.run(
        ["bash", SCRIPT, *args],
        cwd=ROOT,
        env=env,
        capture_output=True,
        text=True,
        timeout=120,
    )


@unittest.skipIf(ON_WINDOWS, "the refusal is for every system but Windows")
class OffWindowsRefusal(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.mkdtemp(prefix="scenes-accept-")
        self.addCleanup(shutil.rmtree, self.temp, ignore_errors=True)
        self.bin = os.path.join(self.temp, "bin")
        os.makedirs(self.bin)
        self.marker = os.path.join(self.temp, "build-started")
        # Anything that would build or publish goes through dotnet; this one records that it was called.
        for tool in ("dotnet", "msbuild"):
            stub = os.path.join(self.bin, tool)
            with open(stub, "w", encoding="utf-8") as f:
                f.write(f"#!/bin/sh\necho \"$0 $*\" >> '{self.marker}'\nexit 1\n")
            os.chmod(stub, 0o755)

    def assert_refused(self, args):
        result = run_script(args, path_prefix=self.bin)
        self.assertEqual(result.returncode, 2, f"args {args}: stdout {result.stdout!r} stderr {result.stderr!r}")
        self.assertIn("scenes=true", result.stderr + result.stdout, f"args {args}")
        self.assertFalse(os.path.exists(self.marker), f"args {args}: a build was started")

    def test_a14_without_arguments_exits_2_naming_the_dispatch_and_builds_nothing(self):
        self.assert_refused([])

    def test_a14_every_other_use_without_from_is_refused_the_same_way(self):
        for args in (
            ["--jit"],
            ["cards-50", "--frames", "3"],
            ["--out", os.path.join(self.temp, "out")],
            ["--keep", "--machine", "my-box"],
        ):
            with self.subTest(args=args):
                self.assert_refused(args)

    def test_a14_the_message_names_the_dispatch_command(self):
        result = run_script([], path_prefix=self.bin)
        self.assertIn("ci-dispatch.sh", result.stderr)
        self.assertIn("Fixed scenes", result.stderr)


class KeepFrom(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with open(KEPT_BASELINES, encoding="utf-8") as f:
            lines = [line for line in f.read().splitlines() if line.strip()]
        # The hosted runner's own report, as the runner writes it, is the realistic report to keep.
        cls.report = json.loads(lines[0])

    def setUp(self):
        self.temp = tempfile.mkdtemp(prefix="scenes-accept-")
        self.addCleanup(shutil.rmtree, self.temp, ignore_errors=True)
        self.results = os.path.join(self.temp, "results.jsonl")

    def write_report(self, report, name="report.json"):
        path = os.path.join(self.temp, name)
        with open(path, "w", encoding="utf-8") as f:
            json.dump(report, f, indent=2)
        return path

    def keep(self, report):
        path = self.write_report(report)
        return run_script(
            ["--keep", "--from", path],
            env_extra={"DARKRAISE_SCENES_RESULTS": self.results},
        )

    def results_bytes(self):
        with open(self.results, "rb") as f:
            return f.read()

    def results_lines(self):
        if not os.path.exists(self.results):
            return []
        with open(self.results, encoding="utf-8") as f:
            return f.read().splitlines()

    def good(self):
        report = copy.deepcopy(self.report)
        self.assertEqual(report["build"], "nativeaot")
        self.assertEqual([scene["id"] for scene in report["scenes"]], FIVE_SCENES)
        return report

    def test_a15_a_nativeaot_report_is_appended_as_one_line(self):
        report = self.good()

        result = self.keep(report)

        self.assertEqual(result.returncode, 0, result.stderr)
        lines = self.results_lines()
        self.assertEqual(len(lines), 1)
        self.assertEqual(json.loads(lines[0]), report)

    def test_a15_it_appends_after_the_lines_already_kept(self):
        with open(self.results, "w", encoding="utf-8") as f:
            f.write('{"schema":1,"build":"nativeaot","machine":"earlier"}\n')
        before = self.results_lines()

        result = self.keep(self.good())

        self.assertEqual(result.returncode, 0, result.stderr)
        lines = self.results_lines()
        self.assertEqual(lines[:1], before)
        self.assertEqual(len(lines), 2)
        self.assertEqual(json.loads(lines[1])["commit"], self.report["commit"])

    def assert_nothing_appended(self, report, label):
        with open(self.results, "w", encoding="utf-8") as f:
            f.write('{"schema":1,"build":"nativeaot","machine":"earlier"}\n')
        before = self.results_bytes()

        result = self.keep(report)

        self.assertNotEqual(result.returncode, 0, f"{label}: exit {result.returncode}, {result.stderr!r}")
        self.assertEqual(self.results_bytes(), before, f"{label}: the baselines changed")

    def test_a15_a_jit_report_appends_nothing(self):
        report = self.good()
        report["build"] = "jit"
        self.assert_nothing_appended(report, "jit")

    def test_a15_a_report_in_which_a_scene_failed_appends_nothing(self):
        report = self.good()
        scene = report["scenes"][2]
        scene["failed"] = True
        scene["error"] = "frame 3 raised no FrameTimings"
        for counter in ("layout", "record", "paint", "present", "frame", "action"):
            scene[counter] = None
        scene["frames"] = 0
        scene["warmup"] = 0
        self.assert_nothing_appended(report, "failed scene")

    def test_a15_a_scene_marked_failed_appends_nothing_even_with_its_figures_intact(self):
        report = self.good()
        report["scenes"][0]["failed"] = True
        report["scenes"][0]["error"] = "the client area is 900 by 600 logical pixels, not 960 by 640"
        self.assert_nothing_appended(report, "failed scene with figures")

    def test_a15_a_report_lacking_a_scene_appends_nothing(self):
        for index, missing in enumerate(FIVE_SCENES):
            with self.subTest(missing=missing):
                report = self.good()
                del report["scenes"][index]
                self.assert_nothing_appended(report, f"without {missing}")

    def test_a15_a_report_that_is_not_json_appends_nothing(self):
        with open(self.results, "w", encoding="utf-8") as f:
            f.write("")
        path = os.path.join(self.temp, "broken.json")
        with open(path, "w", encoding="utf-8") as f:
            f.write("{not json")

        result = run_script(["--keep", "--from", path], env_extra={"DARKRAISE_SCENES_RESULTS": self.results})

        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(self.results_lines(), [])


class ScenesWorkflow(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with open(os.path.join(WORKFLOWS, "ci.yml"), encoding="utf-8") as f:
            cls.workflow = yaml.safe_load(f)
        cls.triggers = cls.workflow.get("on", cls.workflow.get(True))
        cls.inputs = cls.triggers["workflow_dispatch"]["inputs"]

    def jobs_running_the_script(self):
        found = []
        for name, job in self.workflow["jobs"].items():
            for step in job.get("steps", []):
                if "tools/scenes.sh" in str(step.get("run", "")):
                    found.append((name, job))
                    break
        return found

    def evaluate(self, expression, event, **inputs):
        """Evaluate a workflow `if` for an event and inputs, for the operators the workflows use."""
        expression = expression.strip()
        if expression.startswith("${{") and expression.endswith("}}"):
            expression = expression[3:-2].strip()
        values = {}
        for key, spec in self.inputs.items():
            values[key] = False if spec.get("type") == "boolean" else ""
        values.update(inputs)
        if event != "workflow_dispatch":
            values = {key: (False if isinstance(value, bool) else "") for key, value in values.items()}
        expression = expression.replace("github.event_name", repr(event))
        # Read for a branch that is not of the Remote programme.
        expression = re.sub(r"startsWith\(github\.ref_name, '[^']*'\)", "False", expression)
        expression = re.sub(r"inputs\.([A-Za-z_]+)", lambda m: f"values[{m.group(1)!r}]", expression)
        expression = re.sub(r"!(?!=)", " not ", expression)
        expression = expression.replace("&&", " and ").replace("||", " or ")
        # The expression is one of this repository's own workflow conditions, rewritten into Python operators above.
        return bool(eval(expression, {"__builtins__": {}}, {"values": values}))  # noqa: S307

    def test_a16_the_scenes_input_is_a_boolean_dispatch_input(self):
        self.assertIn("scenes", self.inputs)
        self.assertEqual(self.inputs["scenes"]["type"], "boolean")

    def test_a16_one_job_runs_the_script_on_windows_latest(self):
        jobs = self.jobs_running_the_script()
        self.assertEqual(len(jobs), 1, [name for name, _ in jobs])
        _, job = jobs[0]
        self.assertEqual(job["runs-on"], "windows-latest")

    def test_a16_the_job_runs_on_a_push_or_a_scenes_dispatch(self):
        _, job = self.jobs_running_the_script()[0]
        condition = job["if"]
        self.assertTrue(self.evaluate(condition, "push"))
        self.assertTrue(self.evaluate(condition, "workflow_dispatch", scenes=True))
        self.assertFalse(self.evaluate(condition, "workflow_dispatch", scenes=False))
        self.assertFalse(self.evaluate(condition, "workflow_dispatch", windows=True))
        for event in ("pull_request", "schedule"):
            self.assertFalse(self.evaluate(condition, event, scenes=True), event)

    def test_a16_the_fixed_scenes_step_runs_the_script(self):
        _, job = self.jobs_running_the_script()[0]
        steps = [step for step in job["steps"] if step.get("name") == "Fixed scenes"]
        self.assertEqual(len(steps), 1)
        self.assertIn("tools/scenes.sh", steps[0]["run"])

    def test_a16_the_upload_step_names_the_scenes_report_artifact(self):
        _, job = self.jobs_running_the_script()[0]
        uploads = [step for step in job["steps"] if str(step.get("uses", "")).startswith("actions/upload-artifact")]
        self.assertTrue(uploads)
        self.assertIn("scenes-report", [upload["with"]["name"] for upload in uploads])

    def test_a16_the_job_sets_a_timeout(self):
        _, job = self.jobs_running_the_script()[0]
        self.assertIsInstance(job.get("timeout-minutes"), int)
        self.assertGreater(job["timeout-minutes"], 0)

    def test_a16_the_concurrency_group_names_the_scenes_input(self):
        self.assertIn("inputs.scenes", self.workflow["concurrency"]["group"])

    def test_a16_no_other_job_runs_the_script(self):
        scenes_job = self.jobs_running_the_script()[0][0]
        for name, job in self.workflow["jobs"].items():
            if name == scenes_job:
                continue
            for step in job.get("steps", []):
                self.assertNotIn("scenes.sh", str(step.get("run", "")), f"{name} runs the scenes script")
        for path in glob.glob(os.path.join(WORKFLOWS, "*.yml")):
            if os.path.basename(path) == "ci.yml":
                continue
            with open(path, encoding="utf-8") as f:
                self.assertNotIn("scenes.sh", f.read(), os.path.basename(path))


if __name__ == "__main__":
    unittest.main()
