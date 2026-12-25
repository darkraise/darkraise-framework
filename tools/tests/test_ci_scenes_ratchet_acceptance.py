"""Acceptance tests A1 to A11 of the ci-scenes-ratchet spec.

Written from the spec's text. The expected outcomes are literals here (or are computed from the test's own input);
the repository files read are the files under test. A12 to A14 are demo statements and are not tested here.

A7, A9, A10 and A11 compare the scripts and tests with their state at the epic's merge base: BASE below. Those
comparisons skip when the commit is not in the repository.
"""

import ast
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import unittest

import yaml

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS = os.path.dirname(HERE)
ROOT = os.path.dirname(TOOLS)
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
SUMMARY = os.path.join(TOOLS, "scenes", "summary.py")
BUDGET = os.path.join(TOOLS, "scenes", "budget.py")
CI_SUMMARY = os.path.join(TOOLS, "ci-summary.py")
COMMITTED_BASELINE = os.path.join(ROOT, "tests", "Darkraise.Tests", "Portability", "win32ui-native-references.json")

BASE = "45702df7e3340952f1868815e71b138ceef2ffde"
# The epic's last implementation commit. The "as before" and "not edited" checks compare BASE with this commit, never
# with HEAD, so a later epic that changes these files on purpose does not turn them red.
EPIC_HEAD = "0bd82e3711d50d1fc4ff84ba591793466366af3f"

RATCHET = "Darkraise.Tests.Portability.Win32UINativeReferenceTests.Win32UI_native_references_match_the_baseline"
RATCHET_CLASS, RATCHET_METHOD = RATCHET.rsplit(".", 1)
CATEGORIES = ("constant", "direct2d", "pinvoke", "type")
NATIVE_HEADER = ["| Category | Baseline | Measured |", "|---|---|---|"]

SCENE_FRAMES = (
    ("cards-50", 200),
    ("list-scroll", 200),
    ("animation", 200),
    ("code-edit-10mb", 50),
    ("grid-sort-100k", 50),
)
COUNTERS = ("layout", "record", "paint", "present", "frame", "action")
BUDGETED = {
    "cards-50": ("frame", "action"),
    "list-scroll": ("frame",),
    "animation": ("frame",),
    "code-edit-10mb": ("frame", "action"),
    "grid-sort-100k": ("frame", "action"),
}
PROCESSOR = "AMD EPYC 7763 64-Core Processor"
REPORT_ONLY_LINE = "report only: a push run does not enforce the ceilings"
TIMEOUT = 120


# ---------------------------------------------------------------- helpers


def workflow(name):
    with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as f:
        return yaml.safe_load(f)


def clean_env(**extra):
    env = {
        k: v
        for k, v in os.environ.items()
        if not k.startswith("GITHUB_") and k not in ("DARKRAISE_NATIVE_REFERENCE_BASELINE", "DARKRAISE_SCENES_BUDGETS", "RUNNER_TEMP")
    }
    env.update(extra)
    return env


def git_show(revision, path):
    result = subprocess.run(
        ["git", "show", f"{revision}:{path}"], cwd=ROOT, capture_output=True, timeout=TIMEOUT
    )
    if result.returncode != 0:
        return None
    return result.stdout.decode("utf-8")


def base_available():
    return all(
        subprocess.run(["git", "cat-file", "-e", f"{commit}^{{commit}}"], cwd=ROOT, capture_output=True, timeout=TIMEOUT).returncode
        == 0
        for commit in (BASE, EPIC_HEAD)
    )


def condition_holds(expression, event, **inputs):
    text = str(expression).strip()
    if text.startswith("${{") and text.endswith("}}"):
        text = text[3:-2].strip()
    # Read for a branch that is not of the Remote programme.
    text = re.sub(r"startsWith\(github\.ref_name, '[^']*'\)", "False", text)
    text = re.sub(r"github\.event_name", "EVENT", text)
    text = re.sub(r"inputs\.([a-z_]+)", lambda m: f"INPUTS.get('{m.group(1)}')", text)
    text = text.replace("&&", " and ").replace("||", " or ")
    text = text.replace("true", "True").replace("false", "False")
    text = re.sub(r"!(?!=)", " not ", text)
    # The expressions come from the repository's own workflow files and the evaluation has no builtins.
    return bool(eval(text, {"__builtins__": {}}, {"EVENT": event, "INPUTS": inputs}))


DISPATCH_DEFAULTS = {
    "windows": False,
    "macos": False,
    "corpus": False,
    "references": "",
    "bench": False,
    "bench_rows": "",
    "fuzz": "",
    "aot": False,
    "scenes": False,
    "scenes_args": "",
}


def step_label(step):
    return step.get("name") or step["uses"].split("@")[0]


def named_step(steps, name):
    found = [s for s in steps if s.get("name") == name]
    assert len(found) == 1, f"{len(found)} steps are named {name!r}"
    return found[0]


def make_report(mutate=None):
    scenes = []
    for si, (scene_id, frames) in enumerate(SCENE_FRAMES):
        scene = {
            "id": scene_id,
            "failed": False,
            "error": None,
            "controls": 100,
            "frames": frames,
            "warmup": 30,
            "partialShare": 0.0,
            "layoutPasses": 1.0,
            "layoutShare": None,
        }
        for ci, counter in enumerate(COUNTERS):
            median = 1.0 + si * 7.0 + ci * 1.3 + 0.0004
            scene[counter] = {"median": median, "p10": median - 0.1111, "p90": median + 0.2222}
        scenes.append(scene)
    document = {
        "schema": 1,
        "build": "nativeaot",
        "machine": "hosted",
        "commit": "0123456789abcdef0123456789abcdef01234567",
        "clientWidth": 960,
        "clientHeight": 640,
        "scale": 1,
        "windows": "Microsoft Windows NT 10.0.26100.0",
        "processor": PROCESSOR,
        "processorCount": 4,
        "softwareRender": False,
        "scenes": scenes,
    }
    if mutate:
        mutate(document)
    return document


def scene_of(document, scene_id):
    return next(s for s in document["scenes"] if s["id"] == scene_id)


def make_budgets(ceiling=1000.0, goal=900.0, processors=(PROCESSOR,), fallback=True):
    def values(value):
        return {sid: {c: value for c in counters} for sid, counters in BUDGETED.items()}

    def entry():
        return {"lines": [1, 2], "ceilings": values(ceiling)}

    hosted = {"goals": values(goal), "processors": {name: entry() for name in processors}}
    if fallback:
        hosted["fallback"] = entry()
    return {"schema": 1, "machines": {"hosted": hosted}}


def split_row(line):
    return [c.strip() for c in re.split(r"(?<!\\)\|", line)[1:-1]]


def fmt(summary):
    return f"{summary['median']:.3f} ({summary['p10']:.3f} to {summary['p90']:.3f})"


class TempDirCase(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir, True)

    def write(self, name, content):
        path = os.path.join(self.dir, name)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            if isinstance(content, str):
                f.write(content)
            else:
                json.dump(content, f, indent=2)
        return path


# ---------------------------------------------------------------- A1 to A3: the workflow


class WorkflowAcceptance(TempDirCase):
    @classmethod
    def setUpClass(cls):
        cls.ci = workflow("ci.yml")
        cls.job = cls.ci["jobs"]["scenes"]
        cls.steps = cls.job["steps"]

    def dispatch_inputs(self, **set_inputs):
        inputs = dict(DISPATCH_DEFAULTS)
        inputs.update(set_inputs)
        return inputs

    def test_a1_runs_on_a_push_and_on_a_scenes_dispatch_only(self):
        """A1: the scenes job runs on a push, and on a dispatch only with scenes set."""
        declared = (self.ci.get("on") or self.ci.get(True))["workflow_dispatch"]["inputs"]
        for name in DISPATCH_DEFAULTS:
            self.assertIn(name, declared, f"ci.yml declares no input {name}")
        condition = self.job["if"]
        self.assertTrue(condition_holds(condition, "push"))
        self.assertTrue(condition_holds(condition, "workflow_dispatch", **self.dispatch_inputs(scenes=True)))
        self.assertTrue(condition_holds(condition, "workflow_dispatch", **self.dispatch_inputs(scenes=True, scenes_args="cards-50")))
        for other in (
            {"windows": True},
            {"macos": True},
            {"aot": True},
            {"corpus": True},
            {"bench": True},
            {"fuzz": "quick"},
            {"references": "png"},
            {},
        ):
            with self.subTest(dispatch=other):
                self.assertFalse(condition_holds(condition, "workflow_dispatch", **self.dispatch_inputs(**other)))

    def test_a1_only_the_scenes_job_runs_the_scene_scripts(self):
        """A1: no other job of any workflow runs tools/scenes.sh, budget.py or summary.py."""
        names = ("tools/scenes.sh", "tools/scenes/budget.py", "tools/scenes/summary.py")
        scenes_text = json.dumps(self.job)
        for name in names:
            self.assertIn(name, scenes_text, f"the scenes job does not run {name}")
        for file in sorted(os.listdir(WORKFLOWS)):
            if not file.endswith((".yml", ".yaml")):
                continue
            document = workflow(file)
            for job_id, job in document["jobs"].items():
                if file == "ci.yml" and job_id == "scenes":
                    continue
                text = json.dumps(job)
                for name in names:
                    self.assertNotIn(name, text, f"{file} job {job_id} names {name}")
        for file in ("publish.yml", "portable-tests.yml"):
            with open(os.path.join(WORKFLOWS, file), encoding="utf-8") as f:
                text = f.read()
            for name in names:
                self.assertNotIn(name, text, f"{file} names {name}")

    def test_a2_steps_run_in_the_order_of_the_design(self):
        """A2: the nine steps, in order."""
        self.assertEqual(
            [step_label(s) for s in self.steps],
            [
                "Refuse combined inputs",
                "actions/checkout",
                "Validate the scenes arguments",
                "actions/setup-dotnet",
                "Fixed scenes",
                "Scene budgets",
                "actions/upload-artifact",
                "Scenes summary",
                "Shut down the build server",
            ],
        )

    def test_a2_scene_budgets_step(self):
        """A2: Scene budgets checks the report, skipped when scenes_args is set, implicitly after a good Fixed scenes."""
        step = named_step(self.steps, "Scene budgets")
        self.assertEqual("bash", step.get("shell"))
        run = step["run"]
        self.assertRegex(run, r'(?m)^\s*python tools/scenes/budget\.py check "\$RUNNER_TEMP/scenes/scenes\.json"')
        condition = str(step["if"])
        for status in ("success()", "always()", "failure()", "cancelled()"):
            self.assertNotIn(status, condition, "an explicit status check removes the implicit success()")
        self.assertTrue(condition_holds(condition, "push", scenes_args=""))
        self.assertTrue(condition_holds(condition, "workflow_dispatch", **self.dispatch_inputs(scenes=True)))
        self.assertFalse(condition_holds(condition, "workflow_dispatch", **self.dispatch_inputs(scenes=True, scenes_args="cards-50")))
        self.assertFalse(condition_holds(condition, "workflow_dispatch", **self.dispatch_inputs(scenes=True, scenes_args="--frames 5")))
        fixed = named_step(self.steps, "Fixed scenes")
        self.assertEqual('tools/scenes.sh $SCENES_ARGS --out "$RUNNER_TEMP/scenes"', fixed["run"].strip())

    def test_a2_scenes_summary_step(self):
        """A2: Scenes summary always runs, never fails the job, and reads the same report."""
        step = named_step(self.steps, "Scenes summary")
        self.assertEqual("always()", str(step["if"]).strip())
        self.assertIs(step.get("continue-on-error"), True)
        self.assertEqual("bash", step.get("shell"))
        self.assertIn('python tools/scenes/summary.py "$RUNNER_TEMP/scenes/scenes.json"', step["run"])

    def run_step_script(self, step, event, python_code=0, bare_path=False):
        """Runs a step's script under the shell GitHub uses, with a `python` that records its arguments."""
        bin_dir = os.path.join(self.dir, "bin")
        os.makedirs(bin_dir, exist_ok=True)
        log = os.path.join(self.dir, "python-args.txt")
        if os.path.exists(log):
            os.remove(log)
        stub = os.path.join(bin_dir, "python")
        with open(stub, "w", encoding="utf-8", newline="\n") as f:
            f.write('#!/bin/sh\nfor a in "$@"; do printf "%s\\n" "$a"; done > "$STUB_LOG"\nexit "${STUB_CODE:-0}"\n')
        os.chmod(stub, os.stat(stub).st_mode | stat.S_IEXEC)
        script = os.path.join(self.dir, "step.sh")
        with open(script, "w", encoding="utf-8", newline="\n") as f:
            f.write(step["run"])
        empty = os.path.join(self.dir, "empty")
        os.makedirs(empty, exist_ok=True)
        env = {
            "PATH": empty if bare_path else bin_dir + os.pathsep + os.environ["PATH"],
            "GITHUB_EVENT_NAME": event,
            "RUNNER_TEMP": "/runner/temp",
            "STUB_LOG": log,
            "STUB_CODE": str(python_code),
        }
        bash = shutil.which("bash")
        result = subprocess.run(
            [bash, "--noprofile", "--norc", "-e", "-o", "pipefail", script],
            cwd=self.dir,
            env=env,
            capture_output=True,
            text=True,
            timeout=TIMEOUT,
        )
        arguments = None
        if os.path.exists(log):
            with open(log, encoding="utf-8") as f:
                arguments = f.read().splitlines()
        return result, arguments

    def test_a2_summary_gets_report_only_exactly_off_a_dispatch(self):
        """A2: --report-only is passed when the event is not workflow_dispatch."""
        step = named_step(self.steps, "Scenes summary")
        report = "/runner/temp/scenes/scenes.json"
        for event in ("push", "pull_request", "schedule"):
            with self.subTest(event=event):
                result, arguments = self.run_step_script(step, event)
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertEqual(["tools/scenes/summary.py", report, "--report-only"], arguments)
        result, arguments = self.run_step_script(step, "workflow_dispatch")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(["tools/scenes/summary.py", report], arguments)

    def test_a2_budgets_step_runs_the_check_on_the_report(self):
        """A2: the step's script calls budget.py check with the report path."""
        step = named_step(self.steps, "Scene budgets")
        result, arguments = self.run_step_script(step, "push")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(["tools/scenes/budget.py", "check", "/runner/temp/scenes/scenes.json"], arguments)

    def test_a3_scene_budgets_exit_codes(self):
        """A3: only the check's exit 1 off a dispatch becomes 0, with a warning; every other code passes through."""
        step = named_step(self.steps, "Scene budgets")
        self.assertNotIn("continue-on-error", step)
        cases = (
            ("push", 0, 0, False),
            ("push", 1, 0, True),
            ("push", 2, 2, False),
            ("push", 127, 127, False),
            ("pull_request", 1, 0, True),
            ("workflow_dispatch", 0, 0, False),
            ("workflow_dispatch", 1, 1, False),
            ("workflow_dispatch", 2, 2, False),
            ("workflow_dispatch", 127, 127, False),
        )
        for event, code, expected, warns in cases:
            with self.subTest(event=event, code=code):
                result, _ = self.run_step_script(step, event, python_code=code)
                self.assertEqual(expected, result.returncode, result.stdout + result.stderr)
                warnings = [line for line in result.stdout.splitlines() if line.startswith("::warning::")]
                self.assertEqual(1 if warns else 0, len(warnings), result.stdout)

    def test_a3_a_missing_python_fails_the_job_on_a_push(self):
        """A3: a `python` that is not installed (127) is not swallowed on a push."""
        step = named_step(self.steps, "Scene budgets")
        result, arguments = self.run_step_script(step, "push", bare_path=True)
        self.assertIsNone(arguments)
        self.assertEqual(127, result.returncode, result.stdout + result.stderr)
        self.assertNotIn("::warning::", result.stdout)

    def test_a3_fixed_scenes_and_the_job_have_no_continue_on_error(self):
        """A3: a runner or publish failure fails the job on a push as on a dispatch."""
        fixed = named_step(self.steps, "Fixed scenes")
        self.assertNotIn("continue-on-error", fixed)
        self.assertNotIn("continue-on-error", self.job)
        self.assertNotIn("||", fixed["run"])
        self.assertNotIn("if", fixed)


# ---------------------------------------------------------------- A4 to A6: summary.py


class SummaryAcceptance(TempDirCase):
    def run_summary(self, *args, env=None, binary=False):
        result = subprocess.run(
            [sys.executable, SUMMARY, *args], capture_output=True, env=env or clean_env(), timeout=TIMEOUT, cwd=self.dir
        )
        self.assertNotIn(b"Traceback", result.stdout + result.stderr, result.stderr.decode("utf-8", "replace"))
        return result

    def text_of(self, result):
        return result.stdout.decode("utf-8")

    def run_check(self, report_path, budgets_path):
        return subprocess.run(
            [sys.executable, BUDGET, "check", report_path, "--budgets", budgets_path],
            capture_output=True,
            text=True,
            timeout=TIMEOUT,
        )

    def prepare(self, report=None, budgets=None):
        report_path = self.write("report.json", report if report is not None else make_report())
        budgets_path = self.write("budgets.json", budgets if budgets is not None else make_budgets())
        return report_path, budgets_path

    def section(self, text, heading):
        lines = text.splitlines()
        start = lines.index(heading)
        end = len(lines)
        for i in range(start + 1, len(lines)):
            if lines[i].startswith("### "):
                end = i
                break
        return lines[start + 1 : end]

    def fenced(self, section):
        fences = [i for i, line in enumerate(section) if line.startswith("```")]
        self.assertEqual(2, len(fences), section)
        return section[fences[0] + 1 : fences[1]]

    def rows_of(self, text):
        rows = {}
        order = []
        for line in self.section(text, "### Fixed scenes"):
            if line.startswith("| ") and not line.startswith("| Scene |") and not line.startswith("|---"):
                cells = split_row(line)
                rows[cells[0]] = cells
                order.append(cells[0])
        return rows, order

    def test_a4_a_whole_report(self):
        """A4: header, one row per scene with three-decimal counters, then the check's own output in a fence."""
        report = make_report()
        report_path, budgets_path = self.prepare(report)
        result = self.run_summary(report_path, "--budgets", budgets_path)
        self.assertEqual(0, result.returncode, result.stderr)
        text = self.text_of(result)
        lines = text.splitlines()
        self.assertEqual("### Fixed scenes", lines[0])
        self.assertEqual("", lines[1])
        self.assertEqual(
            "commit `0123456789abcdef0123456789abcdef01234567`, machine `hosted`, build `nativeaot`, "
            f"processor `{PROCESSOR}`, 4 processors, `Microsoft Windows NT 10.0.26100.0`, software render ",
            lines[2][: lines[2].index("software render") + len("software render ")],
        )
        self.assertRegex(lines[2], r", software render [^,]+, scale 1$")
        table = self.section(text, "### Fixed scenes")
        self.assertIn("| Scene | Frames | Layout | Record | Paint | Present | Frame | Action |", table)
        self.assertIn("|---|---|---|---|---|---|---|---|", table)
        rows, order = self.rows_of(text)
        self.assertEqual([sid for sid, _ in SCENE_FRAMES], order)
        for scene in report["scenes"]:
            cells = rows[scene["id"]]
            self.assertEqual(8, len(cells), cells)
            self.assertEqual(str(scene["frames"]), cells[1])
            self.assertEqual([fmt(scene[c]) for c in COUNTERS], cells[2:])
        self.assertEqual("1.000 (0.889 to 1.223)", rows["cards-50"][2])
        self.assertEqual("2.300 (2.189 to 2.523)", rows["cards-50"][3])
        expected = self.run_check(report_path, budgets_path)
        self.assertEqual(0, expected.returncode, expected.stderr)
        block = self.fenced(self.section(text, "### Scene budgets"))
        self.assertEqual(expected.stdout.splitlines(), block)
        self.assertEqual("budget: within", block[-1])
        self.assertNotIn(REPORT_ONLY_LINE, text)

    def test_a4_rows_follow_the_reports_order(self):
        """A4: one row per scene of the report, in its order."""
        report = make_report(lambda d: d["scenes"].reverse())
        report_path, budgets_path = self.prepare(report)
        result = self.run_summary(report_path, "--budgets", budgets_path)
        self.assertEqual(0, result.returncode, result.stderr)
        _, order = self.rows_of(self.text_of(result))
        self.assertEqual([sid for sid, _ in reversed(SCENE_FRAMES)], order)

    def test_a4_appends_the_same_text_to_the_step_summary(self):
        """A4: GITHUB_STEP_SUMMARY gets the text appended, after what the file held."""
        report_path, budgets_path = self.prepare()
        target = self.write("step-summary.md", "earlier step\n")
        result = self.run_summary(report_path, "--budgets", budgets_path, env=clean_env(GITHUB_STEP_SUMMARY=target))
        self.assertEqual(0, result.returncode, result.stderr)
        with open(target, "rb") as f:
            content = f.read().decode("utf-8")
        self.assertTrue(content.startswith("earlier step\n"), content)
        self.assertEqual(self.text_of(result).strip(), content[len("earlier step\n") :].strip())
        self.assertNotEqual("", self.text_of(result).strip())

    def test_a4_standard_output_is_utf8(self):
        """A4: non-ASCII text from the report leaves as UTF-8 whatever the console's code page."""
        processor = "AMD Ryzen™ 9 – café"
        report = make_report(lambda d: d.update(processor=processor))
        report_path, budgets_path = self.prepare(report, make_budgets(processors=(processor,)))
        target = os.path.join(self.dir, "step-summary.md")
        env = clean_env(PYTHONIOENCODING="cp1252", GITHUB_STEP_SUMMARY=target, LC_ALL="C")
        env.pop("PYTHONUTF8", None)
        result = self.run_summary(report_path, "--budgets", budgets_path, env=env)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn(processor.encode("utf-8"), result.stdout)
        with open(target, "rb") as f:
            self.assertIn(processor.encode("utf-8"), f.read())

    def test_a4_without_a_step_summary_file_it_still_prints(self):
        report_path, budgets_path = self.prepare()
        result = self.run_summary(report_path, "--budgets", budgets_path)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("### Fixed scenes", self.text_of(result))

    def reason_of(self, refused):
        self.assertEqual(2, refused.returncode, refused.stdout)
        line = refused.stderr.strip()
        self.assertTrue(line.startswith("budget refused: "), line)
        return line[len("budget refused: ") :]

    def assert_not_judged(self, report, budgets=None):
        report_path, budgets_path = self.prepare(report, budgets)
        reason = self.reason_of(self.run_check(report_path, budgets_path))
        result = self.run_summary(report_path, "--budgets", budgets_path)
        self.assertEqual(0, result.returncode, result.stderr)
        text = self.text_of(result)
        section = self.section(text, "### Scene budgets")
        self.assertIn("not judged: " + " ".join(reason.split()), section)
        self.assertFalse(any(line.startswith("```") for line in section), section)
        return text

    def test_a5_over_a_ceiling(self):
        """A5: a report over a ceiling still exits 0, with the check's block ending `budget: over <n>`."""
        report = make_report(lambda d: scene_of(d, "cards-50")["frame"].update(median=2000.0))
        report_path, budgets_path = self.prepare(report)
        expected = self.run_check(report_path, budgets_path)
        self.assertEqual(1, expected.returncode, expected.stderr)
        result = self.run_summary(report_path, "--budgets", budgets_path)
        self.assertEqual(0, result.returncode, result.stderr)
        block = self.fenced(self.section(self.text_of(result), "### Scene budgets"))
        self.assertEqual(expected.stdout.splitlines(), block)
        self.assertRegex(block[-1], r"^budget: over [1-9][0-9]*$")

    def test_a5_a_partial_run_is_not_judged(self):
        def partial(document):
            for scene in document["scenes"]:
                scene["frames"] = 3

        self.assert_not_judged(make_report(partial))

    def test_a5_a_jit_run_is_not_judged(self):
        self.assert_not_judged(make_report(lambda d: d.update(build="jit")))

    def test_a5_a_failed_scene(self):
        """A5: a failed scene shows `failed: <error>`, a `|` escaped and a line break made a space."""

        def fail(document):
            scene = scene_of(document, "list-scroll")
            scene["failed"] = True
            scene["error"] = "no window | no desktop\nsecond line"

        text = self.assert_not_judged(make_report(fail))
        rows, _ = self.rows_of(text)
        cells = rows["list-scroll"]
        self.assertEqual(8, len(cells), cells)
        self.assertEqual("failed: no window \\| no desktop second line", cells[2])
        self.assertEqual(["", "", "", "", ""], cells[3:])
        line = next(l for l in text.splitlines() if l.startswith("| list-scroll |"))
        self.assertNotIn("\n", line)
        self.assertIn(r"no window \| no desktop second line", line)
        self.assertEqual(1, sum(1 for l in text.splitlines() if l.startswith("| list-scroll |")))

    def test_a5_missing_header_fields_read_unknown(self):
        def strip(document):
            for field in ("commit", "windows", "scale", "processorCount", "softwareRender"):
                del document[field]

        report_path, budgets_path = self.prepare(make_report(strip))
        result = self.run_summary(report_path, "--budgets", budgets_path)
        self.assertEqual(0, result.returncode, result.stderr)
        text = self.text_of(result)
        header = text.splitlines()[2]
        self.assertEqual(5, header.count("unknown"), header)
        self.assertIn("machine `hosted`", header)
        self.assertIn(f"processor `{PROCESSOR}`", header)
        rows, order = self.rows_of(text)
        self.assertEqual([sid for sid, _ in SCENE_FRAMES], order)

    def test_a5_a_counter_that_is_not_three_numbers_reads_unknown(self):
        bad_values = (
            {"median": 1.5},
            {"median": 1.5, "p10": "x", "p90": 2.5},
            [1.0, 2.0, 3.0],
            "fast",
            None,
            {"median": 1.5, "p10": 1.0},
        )
        for bad in bad_values:
            with self.subTest(counter=bad):
                report = make_report(lambda d: scene_of(d, "cards-50").update(paint=bad))
                report_path, budgets_path = self.prepare(report)
                result = self.run_summary(report_path, "--budgets", budgets_path)
                self.assertEqual(0, result.returncode, result.stderr)
                rows, _ = self.rows_of(self.text_of(result))
                cells = rows["cards-50"]
                self.assertEqual("unknown", cells[4], cells)
                self.assertEqual(fmt(report["scenes"][0]["layout"]), cells[2])
                self.assertEqual(fmt(report["scenes"][0]["frame"]), cells[6])

    def test_a5_a_report_that_is_no_report(self):
        """A5: missing, non-JSON and wrong-shaped files give `no report: <reason>` and no budget heading."""
        cases = {
            "missing": os.path.join(self.dir, "nowhere.json"),
            "not-json": self.write("not-json.json", "{ this is not json"),
            "empty": self.write("empty.json", ""),
            "array": self.write("array.json", "[1, 2, 3]"),
            "no-scenes": self.write("no-scenes.json", {"schema": 1, "build": "nativeaot"}),
            "scenes-not-a-list": self.write("scenes-object.json", {"scenes": {"cards-50": {}}}),
            "null": self.write("null.json", "null"),
        }
        budgets_path = self.write("budgets.json", make_budgets())
        for name, path in cases.items():
            for extra in ((), ("--report-only",)):
                with self.subTest(case=name, extra=extra):
                    result = self.run_summary(path, "--budgets", budgets_path, *extra)
                    self.assertEqual(0, result.returncode, result.stderr)
                    lines = self.text_of(result).splitlines()
                    self.assertEqual("### Fixed scenes", lines[0])
                    self.assertEqual("", lines[1])
                    self.assertRegex(lines[2], r"^no report: .+")
                    self.assertEqual([], [l for l in lines if l.startswith("### Scene budgets")])
                    self.assertNotIn(REPORT_ONLY_LINE, lines)
                    self.assertEqual(2, len([l for l in lines if l.strip()]))

    def test_a5_odd_scene_entries_never_print_a_traceback(self):
        """A5: nothing the report holds makes the script print a traceback."""
        shapes = (
            {"scenes": [None, 5, "x", [], {"id": "only-an-id"}, {}]},
            {"scenes": [{"id": 7, "frames": "many", "layout": {"median": "a", "p10": None, "p90": []}}]},
            {"scenes": [], "machine": {"a": 1}, "processor": [1], "commit": None, "scale": {"x": 1}},
        )
        budgets_path = self.write("budgets.json", make_budgets())
        for shape in shapes:
            with self.subTest(shape=shape):
                path = self.write("odd.json", shape)
                result = self.run_summary(path, "--budgets", budgets_path)
                self.assertEqual(0, result.returncode, result.stderr)

    def test_a5_only_bad_usage_exits_two(self):
        report_path, budgets_path = self.prepare()
        cases = (
            [],
            ["--report-only"],
            ["--no-such-option", report_path],
            [report_path, report_path],
            [report_path, "--budgets"],
        )
        for args in cases:
            with self.subTest(args=args):
                result = self.run_summary(*args)
                self.assertEqual(2, result.returncode, result.stdout)
                self.assertNotEqual(b"", result.stderr + result.stdout)

    def test_a6_report_only_closes_the_text(self):
        """A6: with --report-only the last line follows the budget block or the not-judged line."""
        report_path, budgets_path = self.prepare()
        within = self.run_summary(report_path, "--budgets", budgets_path, "--report-only")
        self.assertEqual(0, within.returncode, within.stderr)
        lines = self.text_of(within).rstrip("\n").splitlines()
        self.assertEqual(REPORT_ONLY_LINE, lines[-1])
        self.assertEqual(1, lines.count(REPORT_ONLY_LINE))
        section = self.section(self.text_of(within), "### Scene budgets")
        fences = [i for i, line in enumerate(section) if line.startswith("```")]
        self.assertEqual(2, len(fences))
        self.assertTrue(all(line.strip() == "" for line in section[fences[1] + 1 : -1]), section)

        over = make_report(lambda d: scene_of(d, "cards-50")["frame"].update(median=2000.0))
        over_path, _ = self.prepare(over)
        result = self.run_summary(over_path, "--budgets", budgets_path, "--report-only")
        self.assertEqual(0, result.returncode, result.stderr)
        lines = self.text_of(result).rstrip("\n").splitlines()
        self.assertEqual(REPORT_ONLY_LINE, lines[-1])
        self.assertRegex(lines[-2] if lines[-2].strip() else lines[-3], r"^```")

        jit = make_report(lambda d: d.update(build="jit"))
        jit_path, _ = self.prepare(jit)
        result = self.run_summary(jit_path, "--budgets", budgets_path, "--report-only")
        self.assertEqual(0, result.returncode, result.stderr)
        lines = self.text_of(result).rstrip("\n").splitlines()
        self.assertEqual(REPORT_ONLY_LINE, lines[-1])
        not_judged = [i for i, line in enumerate(lines) if line.startswith("not judged: ")]
        self.assertEqual(1, len(not_judged), lines)
        self.assertTrue(all(l.strip() == "" for l in lines[not_judged[0] + 1 : -1]))

    def test_a6_without_the_option_the_line_is_absent(self):
        report_path, budgets_path = self.prepare()
        jit_path = self.write("jit.json", make_report(lambda d: d.update(build="jit")))
        over_path = self.write("over.json", make_report(lambda d: scene_of(d, "cards-50")["frame"].update(median=2000.0)))
        for path in (report_path, jit_path, over_path):
            with self.subTest(report=os.path.basename(path)):
                result = self.run_summary(path, "--budgets", budgets_path)
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertNotIn("report only", self.text_of(result))
                self.assertNotIn("does not enforce", self.text_of(result))

    def test_a6_the_no_report_text_has_no_such_line(self):
        result = self.run_summary(os.path.join(self.dir, "nowhere.json"), "--report-only")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertNotIn("report only", self.text_of(result))


# ---------------------------------------------------------------- A7: budget.py check is unchanged


class BudgetCheckUnchanged(TempDirCase):
    def old_script(self, revision=BASE, folder="old"):
        if not base_available():
            self.skipTest(f"{BASE} or {EPIC_HEAD} is not in this repository")
        directory = os.path.join(self.dir, folder, "tools", "scenes")
        os.makedirs(directory)
        for name in ("budget.py", "keep.py"):
            text = git_show(revision, f"tools/scenes/{name}")
            self.assertIsNotNone(text, name)
            with open(os.path.join(directory, name), "w", encoding="utf-8", newline="\n") as f:
                f.write(text)
        return os.path.join(directory, "budget.py")

    def outcome(self, script, args):
        result = subprocess.run([sys.executable, script, *args], capture_output=True, text=True, timeout=TIMEOUT, cwd=self.dir)
        return result.returncode, result.stdout, result.stderr

    def test_a7_check_prints_the_same_lines_and_exits_with_the_same_codes(self):
        """A7: every case of the performance-budgets spec behaves as at the merge base."""
        old = self.old_script()
        epic = self.old_script(EPIC_HEAD, "epic")
        budgets = self.write("budgets.json", make_budgets())
        no_fallback = self.write("budgets-nofallback.json", make_budgets(fallback=False))
        goals_missed = self.write("budgets-goals.json", make_budgets(ceiling=1000.0, goal=5.0))
        schema_two = self.write("budgets-schema2.json", {**make_budgets(), "schema": 2})
        broken = make_budgets()
        del broken["machines"]["hosted"]["goals"]["animation"]
        incomplete = self.write("budgets-incomplete.json", broken)
        unknown_key = make_budgets()
        unknown_key["machines"]["hosted"]["extra"] = 1
        extra_key = self.write("budgets-extra.json", unknown_key)
        not_json = self.write("budgets-notjson.json", "{nope")
        missing = os.path.join(self.dir, "missing-budgets.json")

        def report(name, mutate=None):
            return self.write(name, make_report(mutate))

        def drop_scene(document):
            document["scenes"].pop()

        def failed_scene(document):
            scene_of(document, "animation").update(failed=True, error="x")

        def frames_three(document):
            for scene in document["scenes"]:
                scene["frames"] = 3

        def other_processor(document):
            document["processor"] = "Some Other CPU"

        def other_machine(document):
            document["machine"] = "laptop"

        cases = {
            "within": (report("within.json"), budgets),
            "over": (report("over.json", lambda d: scene_of(d, "cards-50")["frame"].update(median=2000.0)), budgets),
            "over-action": (report("over2.json", lambda d: scene_of(d, "grid-sort-100k")["action"].update(median=1000.5)), budgets),
            "equal-to-ceiling": (report("equal.json", lambda d: scene_of(d, "cards-50")["frame"].update(median=1000.0)), budgets),
            "goal-missed": (report("goal.json"), goals_missed),
            "fallback": (report("fallback.json", other_processor), budgets),
            "fallback-over": (
                report("fallback-over.json", lambda d: (other_processor(d), scene_of(d, "cards-50")["frame"].update(median=2000.0))),
                budgets,
            ),
            "no-set-for-processor": (report("noset.json", other_processor), no_fallback),
            "no-set-for-machine": (report("nomachine.json", other_machine), budgets),
            "jit": (report("jit.json", lambda d: d.update(build="jit")), budgets),
            "partial": (report("partial.json", drop_scene), budgets),
            "frames-three": (report("frames.json", frames_three), budgets),
            "failed-scene": (report("failed.json", failed_scene), budgets),
            "no-processor": (report("noproc.json", lambda d: d.pop("processor")), budgets),
            "blank-processor": (report("blank.json", lambda d: d.update(processor="  ")), budgets),
            "median-missing": (report("nomedian.json", lambda d: scene_of(d, "cards-50")["frame"].pop("median")), budgets),
            "median-not-a-number": (report("nan.json", lambda d: scene_of(d, "cards-50")["frame"].update(median="fast")), budgets),
            "median-negative": (report("neg.json", lambda d: scene_of(d, "cards-50")["frame"].update(median=-1.0)), budgets),
            "budgets-missing": (report("ok.json"), missing),
            "budgets-not-json": (report("ok2.json"), not_json),
            "budgets-schema-2": (report("ok3.json"), schema_two),
            "budgets-incomplete": (report("ok4.json"), incomplete),
            "budgets-unknown-key": (report("ok5.json"), extra_key),
            "report-missing": (os.path.join(self.dir, "nowhere.json"), budgets),
            "report-not-json": (self.write("garbage.json", "][ not json"), budgets),
        }
        literal = {
            "within": (0, "budget: within"),
            "over": (1, "budget: over 1"),
            "equal-to-ceiling": (0, "budget: within"),
        }
        for name, (report_path, budgets_path) in cases.items():
            with self.subTest(case=name):
                args = ["check", report_path, "--budgets", budgets_path]
                before = self.outcome(old, args)
                after = self.outcome(epic, args)
                self.assertEqual(before, after)
                if name in literal:
                    self.assertEqual(literal[name][0], after[0])
                    self.assertEqual(literal[name][1], after[1].splitlines()[-1])
                if name.startswith(("jit", "partial", "frames", "failed", "no-", "median", "budgets-", "blank", "report-")):
                    self.assertEqual(2, after[0], after)
                    self.assertEqual("", after[1])
                    self.assertTrue(after[2].startswith("budget refused: "), after[2])
                    self.assertEqual(1, len(after[2].strip().splitlines()))

    def test_a7_usage_errors_are_the_same(self):
        old = self.old_script()
        epic = self.old_script(EPIC_HEAD, "epic")
        report = self.write("report.json", make_report())
        cases = (
            [],
            ["check"],
            ["bogus", report],
            ["check", report, "extra"],
            ["check", report, "--budgets"],
            ["check", report, "--unknown"],
            ["propose"],
        )
        for args in cases:
            with self.subTest(args=args):
                self.assertEqual(self.outcome(old, args), self.outcome(epic, args))
                self.assertEqual(2, self.outcome(epic, args)[0])

    def test_a7_the_existing_budget_tests_pass_and_are_not_edited(self):
        """A7: test_performance_budgets_acceptance.py and test_scenes.py's budget tests pass with no edit."""
        if not base_available():
            self.skipTest(f"{BASE} or {EPIC_HEAD} is not in this repository")
        diff = subprocess.run(
            ["git", "diff", "--stat", BASE, EPIC_HEAD, "--", "tools/tests/test_performance_budgets_acceptance.py"],
            cwd=ROOT,
            capture_output=True,
            text=True,
            timeout=TIMEOUT,
        )
        self.assertEqual("", diff.stdout.strip())
        before = git_show(BASE, "tools/tests/test_scenes.py")
        after = git_show(EPIC_HEAD, "tools/tests/test_scenes.py")
        before_tree, after_tree = ast.parse(before), ast.parse(after)

        def classes(tree, source):
            return {n.name: ast.get_source_segment(source, n) for n in tree.body if isinstance(n, ast.ClassDef)}

        old_classes, new_classes = classes(before_tree, before), classes(after_tree, after)
        budget_classes = [n for n in old_classes if "Budget" in n]
        self.assertGreaterEqual(len(budget_classes), 3, budget_classes)
        for name in budget_classes:
            self.assertEqual(old_classes[name], new_classes.get(name), f"{name} was edited")
        for command in (
            ["tools/tests/test_performance_budgets_acceptance.py"],
            ["-k", "Budget", "tools/tests/test_scenes.py"],
        ):
            with self.subTest(command=command):
                result = subprocess.run(
                    [sys.executable, "-m", "unittest", *command],
                    cwd=ROOT,
                    capture_output=True,
                    text=True,
                    timeout=600,
                )
                self.assertEqual(0, result.returncode, result.stderr[-3000:])
                self.assertRegex(result.stderr, r"Ran [1-9][0-9]* tests?")
                self.assertNotIn("skipped", result.stderr.splitlines()[-1])


# ---------------------------------------------------------------- A8 to A10: ci-summary.py


def trx_document(results):
    """A TRX file holding the given results: dicts with name, outcome, stdout, message."""
    body, definitions = [], []
    for i, result in enumerate(results):
        class_name, method = result["name"].rsplit(".", 1)
        execution_id = f"00000000-0000-0000-0000-{i:012d}"
        test_id = f"11111111-0000-0000-0000-{i:012d}"
        output = ""
        if result.get("stdout") is not None or result.get("message") is not None:
            output = "<Output>"
            if result.get("stdout") is not None:
                output += f"<StdOut>{xml_escape(result['stdout'])}</StdOut>"
            if result.get("message") is not None:
                output += f"<ErrorInfo><Message>{xml_escape(result['message'])}</Message></ErrorInfo>"
            output += "</Output>"
        body.append(
            f'<UnitTestResult executionId="{execution_id}" testId="{test_id}" testName="{result["name"]}" '
            f'computerName="fixture" duration="00:00:01.0000000" startTime="2026-12-10T18:09:36.0000000+00:00" '
            f'endTime="2026-12-10T18:09:37.0000000+00:00" testType="13CDC9D9-DDB5-4fa4-A97D-D965CCFC6D4B" '
            f'outcome="{result["outcome"]}" testListId="8C84FA94-04C1-424b-9868-57A2D4851A1D" '
            f'relativeResultsDirectory="{execution_id}">{output}</UnitTestResult>'
        )
        definitions.append(
            f'<UnitTest name="{result["name"]}" storage="/fixture/Darkraise.Tests.dll" id="{test_id}">'
            f'<Execution id="{execution_id}" />'
            f'<TestMethod codeBase="/fixture/Darkraise.Tests.dll" adapterTypeName="executor://30ea7c6e/4.0.2" '
            f'className="{class_name}" name="{method}" /></UnitTest>'
        )
    return (
        '<?xml version="1.0" encoding="utf-8"?>\n'
        '<TestRun id="cb5799eb-502d-41a4-9f75-6fc67d2822b8" name="@fixture" '
        'xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
        '<Times creation="2026-12-10T18:09:34.0000000Z" queuing="2026-12-10T18:09:34.0000000Z" '
        'start="2026-12-10T18:09:34.0000000Z" finish="2026-12-10T18:09:57.0000000Z" />'
        f"<Results>{''.join(body)}</Results><TestDefinitions>{''.join(definitions)}</TestDefinitions></TestRun>"
    )


def xml_escape(text):
    return text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")


def measured_output(constant=11, direct2d=22, pinvoke=33, type_=44, files=55, skip=()):
    values = {"constant": constant, "direct2d": direct2d, "pinvoke": pinvoke, "type": type_, "files": files}
    lines = [f"  {name}: {value}" if i % 2 else f"{name}: {value}" for i, (name, value) in enumerate(values.items()) if name not in skip]
    lines.append("elapsed: 1.5 s")
    return "\n".join(lines) + "\n"


def ratchet(outcome="Passed", stdout=None, message=None):
    return {
        "name": RATCHET,
        "outcome": outcome,
        "stdout": measured_output() if stdout is None else stdout,
        "message": message,
    }


def other_test(outcome="Passed", name="Darkraise.Tests.Other.OtherTests.Passes"):
    return {"name": name, "outcome": outcome, "stdout": None, "message": None}


def baseline_document(files):
    return {"schemaVersion": 1, "files": files}


def native_section(text, suite="core"):
    lines = text.splitlines()
    heading = f"#### {suite}: native references"
    if heading not in lines:
        return None
    start = lines.index(heading)
    end = len(lines)
    for i in range(start + 1, len(lines)):
        if lines[i].startswith("#### ") or lines[i].startswith("queue time"):
            end = i
            break
    return lines[start:end]


def without_native_sections(text):
    out, skipping = [], False
    for line in text.splitlines():
        if line.startswith("#### ") and line.endswith(": native references"):
            skipping = True
            continue
        if skipping and (line.startswith("#### ") or line.startswith("queue time")):
            skipping = False
        if not skipping:
            out.append(line)
    return out


class CiSummaryAcceptance(TempDirCase):
    def suite(self, name, *files):
        """A suite directory; files are (file name, trx text) pairs."""
        directory = os.path.join(self.dir, name)
        os.makedirs(directory, exist_ok=True)
        for file, text in files:
            with open(os.path.join(directory, file), "w", encoding="utf-8", newline="\n") as f:
                f.write(text)
        return directory

    def run_script(self, script, *args, env=None, cwd=None):
        summary = os.path.join(self.dir, "summary-" + str(abs(hash((script, args)))) + ".md")
        environment = clean_env(**(env or {}))
        environment["GITHUB_STEP_SUMMARY"] = summary
        result = subprocess.run(
            [sys.executable, script, *args], capture_output=True, text=True, env=environment, timeout=TIMEOUT, cwd=cwd or self.dir
        )
        text = None
        if os.path.exists(summary):
            with open(summary, encoding="utf-8") as f:
                text = f.read()
        return result, text

    def old_script(self, revision=BASE, folder="old"):
        if not base_available():
            self.skipTest(f"{BASE} or {EPIC_HEAD} is not in this repository")
        directory = os.path.join(self.dir, folder)
        os.makedirs(directory, exist_ok=True)
        text = git_show(revision, "tools/ci-summary.py")
        self.assertIsNotNone(text)
        path = os.path.join(directory, "ci-summary.py")
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        return path

    def rows(self, section):
        found = {}
        for line in section:
            if line.startswith("| ") and not line.startswith("| Category") and not line.startswith("|---"):
                cells = split_row(line)
                found[cells[0]] = (cells[1], cells[2])
        return found

    def expected_baseline_rows(self, files):
        rows = {c: str(sum(entry.get(c, 0) for entry in files.values())) for c in CATEGORIES}
        rows["files"] = str(len(files))
        return rows

    def fenced_after(self, section, marker):
        start = section.index(marker)
        rest = section[start + 1 :]
        rest = [l for l in rest]
        fences = [i for i, line in enumerate(rest) if line.startswith("```")]
        self.assertGreaterEqual(len(fences), 2, section)
        self.assertTrue(all(l.strip() == "" for l in rest[: fences[0]]), rest[: fences[0]])
        return rest[fences[0] + 1 : fences[1]]

    def test_a8_a_passed_result_against_the_committed_baseline(self):
        """A8: Baseline from the committed file (computed here), Measured from the result's output."""
        with open(COMMITTED_BASELINE, encoding="utf-8") as f:
            files = json.load(f)["files"]
        directory = self.suite("core", ("core.trx", trx_document([other_test(), ratchet()])))
        elsewhere = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, elsewhere, True)
        result, text = self.run_script(CI_SUMMARY, "--suite", f"core={directory}", cwd=elsewhere)
        self.assertEqual(0, result.returncode, result.stderr)
        expected = self.expected_baseline_rows(files)
        measured = {"constant": "11", "direct2d": "22", "pinvoke": "33", "type": "44", "files": "55"}
        rows = [f"| {c} | {expected[c]} | {measured[c]} |" for c in (*CATEGORIES, "files")]
        section = native_section(text)
        self.assertIsNotNone(section, text)
        while section and section[-1] == "":
            section.pop()
        self.assertEqual(
            ["#### core: native references", "", *NATIVE_HEADER, *rows, "", "matches the baseline"],
            section,
        )
        lines = text.splitlines()
        self.assertLess(lines.index("#### core: native references"), lines.index("queue time: unknown"))
        self.assertTrue(any(line.startswith("| core | 2 | 2 | 0 | 0 |") for line in lines), text)

    def test_a8_the_baseline_file_can_be_named_and_the_section_follows_it(self):
        baseline = self.write("baseline.json", baseline_document({"A.cs": {"constant": 3, "type": 1}, "B.cs": {"pinvoke": 2, "constant": 4}, "C.cs": {}}))
        directory = self.suite("core", ("core.trx", trx_document([ratchet()])))
        result, text = self.run_script(
            CI_SUMMARY, "--suite", f"core={directory}", env={"DARKRAISE_NATIVE_REFERENCE_BASELINE": baseline}
        )
        self.assertEqual(0, result.returncode, result.stderr)
        rows = self.rows(native_section(text))
        self.assertEqual(
            {
                "constant": ("7", "11"),
                "direct2d": ("0", "22"),
                "pinvoke": ("2", "33"),
                "type": ("1", "44"),
                "files": ("3", "55"),
            },
            rows,
        )

    def test_a8_only_the_five_printed_names_are_read(self):
        baseline = self.write("baseline.json", baseline_document({"A.cs": {"constant": 1}}))
        stdout = "noise: 5\nconstant: 12\n    direct2d: 1\nelapsed: 3 s\nconstant 99\nXconstant: 98\nconstant: 7 more\ntype: 4\n"
        directory = self.suite("core", ("core.trx", trx_document([ratchet(stdout=stdout)])))
        result, text = self.run_script(
            CI_SUMMARY, "--suite", f"core={directory}", env={"DARKRAISE_NATIVE_REFERENCE_BASELINE": baseline}
        )
        self.assertEqual(0, result.returncode, result.stderr)
        rows = self.rows(native_section(text))
        self.assertEqual("12", rows["constant"][1])
        self.assertEqual("1", rows["direct2d"][1])
        self.assertEqual("4", rows["type"][1])
        self.assertEqual("not printed", rows["pinvoke"][1])
        self.assertEqual("not printed", rows["files"][1])

    def test_a9_a_failed_result_caps_the_message_at_twenty_lines(self):
        baseline = self.write("baseline.json", baseline_document({"A.cs": {"constant": 1}}))
        for count in (25, 21, 20, 3):
            with self.subTest(lines=count):
                message_lines = [f"Controls/F{i}.cs constant: baseline 1, measured 2" for i in range(1, count + 1)]
                directory = self.suite(
                    f"core-{count}", ("core.trx", trx_document([ratchet("Failed", message="\n".join(message_lines))]))
                )
                result, text = self.run_script(
                    CI_SUMMARY, "--suite", f"core={directory}", env={"DARKRAISE_NATIVE_REFERENCE_BASELINE": baseline}
                )
                self.assertEqual(0, result.returncode, result.stderr)
                section = native_section(text)
                self.assertIn("differs from the baseline", section)
                self.assertNotIn("matches the baseline", section)
                block = self.fenced_after(section, "differs from the baseline")
                if count > 20:
                    self.assertEqual([*message_lines[:20], f"... {count - 20} more"], block)
                else:
                    self.assertEqual(message_lines, block)
                self.assertTrue(any(line.startswith("| core | 1 | 0 | 1 | 0 |") for line in text.splitlines()), text)
                self.assertIn("#### core: failed", text.splitlines())
                self.assertIn(f"- `{RATCHET}`: {message_lines[0]}", text.splitlines())

    def test_a9_two_results_read_the_first(self):
        baseline = self.write("baseline.json", baseline_document({"A.cs": {"constant": 1}}))
        first = trx_document([ratchet(stdout=measured_output(constant=1, direct2d=2, pinvoke=3, type_=4, files=5))])
        second = trx_document([ratchet("Failed", stdout=measured_output(constant=91, direct2d=92, pinvoke=93, type_=94, files=95), message="boom")])
        for first_file, second_file, first_text, second_text, verdict, constant in (
            ("a-first.trx", "b-second.trx", first, second, "matches the baseline", "1"),
            ("a-first.trx", "b-second.trx", second, first, "differs from the baseline", "91"),
        ):
            with self.subTest(first=verdict):
                directory = self.suite(
                    "core-" + constant, (first_file, first_text), (second_file, second_text)
                )
                result, text = self.run_script(
                    CI_SUMMARY, "--suite", f"core={directory}", env={"DARKRAISE_NATIVE_REFERENCE_BASELINE": baseline}
                )
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertEqual(1, text.splitlines().count("#### core: native references"))
                section = native_section(text)
                self.assertEqual(constant, self.rows(section)["constant"][1])
                self.assertIn(verdict, section)

    def test_a9_two_results_in_one_file_read_the_first(self):
        baseline = self.write("baseline.json", baseline_document({"A.cs": {"constant": 1}}))
        document = trx_document(
            [
                ratchet(stdout=measured_output(constant=1, direct2d=2, pinvoke=3, type_=4, files=5)),
                ratchet("Failed", stdout=measured_output(constant=91), message="boom"),
            ]
        )
        directory = self.suite("core", ("core.trx", document))
        result, text = self.run_script(
            CI_SUMMARY, "--suite", f"core={directory}", env={"DARKRAISE_NATIVE_REFERENCE_BASELINE": baseline}
        )
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(1, text.splitlines().count("#### core: native references"))
        section = native_section(text)
        self.assertEqual("1", self.rows(section)["constant"][1])
        self.assertIn("matches the baseline", section)

    def test_a9_a_skipped_result_reads_not_run(self):
        baseline = self.write("baseline.json", baseline_document({"A.cs": {"constant": 1}}))
        directory = self.suite("core", ("core.trx", trx_document([ratchet("NotExecuted", stdout="")])))
        result, text = self.run_script(
            CI_SUMMARY, "--suite", f"core={directory}", env={"DARKRAISE_NATIVE_REFERENCE_BASELINE": baseline}
        )
        self.assertEqual(0, result.returncode, result.stderr)
        section = native_section(text)
        self.assertIn("not run (NotExecuted)", section)
        self.assertNotIn("matches the baseline", section)
        self.assertNotIn("differs from the baseline", section)
        rows = self.rows(section)
        self.assertEqual({"not printed"}, {measured for _, measured in rows.values()})
        self.assertEqual(5, len(rows))

    def test_a9_an_unreadable_baseline(self):
        cases = {
            "missing": os.path.join(self.dir, "missing.json"),
            "not-json": self.write("not-json.json", "{nope"),
            "schema-2": self.write("schema-2.json", {"schemaVersion": 2, "files": {}}),
            "no-files": self.write("no-files.json", {"schemaVersion": 1}),
            "files-a-list": self.write("files-list.json", {"schemaVersion": 1, "files": [1]}),
        }
        directory = self.suite("core", ("core.trx", trx_document([ratchet()])))
        for name, baseline in cases.items():
            with self.subTest(case=name):
                result, text = self.run_script(
                    CI_SUMMARY, "--suite", f"core={directory}", env={"DARKRAISE_NATIVE_REFERENCE_BASELINE": baseline}
                )
                self.assertEqual(0, result.returncode, result.stderr)
                section = native_section(text)
                rows = self.rows(section)
                self.assertEqual("", rows["constant"][0])
                self.assertEqual("11", rows["constant"][1])
                self.assertEqual("", rows["files"][0])
                self.assertEqual("55", rows["files"][1])
                reasons = [line for line in section if line.startswith("baseline unreadable: ")]
                self.assertEqual(1, len(reasons), section)
                self.assertGreater(len(reasons[0]), len("baseline unreadable: "))
                table_end = max(i for i, line in enumerate(section) if line.startswith("| files"))
                self.assertGreater(section.index(reasons[0]), table_end)

    def test_a9_a_suite_without_the_test_gets_no_section(self):
        directory = self.suite("editor", ("editor.trx", trx_document([other_test(), other_test("Failed", "Darkraise.Tests.Other.OtherTests.Fails")])))
        empty = self.suite("win32ui")
        similar = self.suite(
            "similar", ("s.trx", trx_document([other_test(name="Darkraise.Tests.Portability.Win32UINativeReferenceTests.Another_test")]))
        )
        result, text = self.run_script(
            CI_SUMMARY, "--suite", f"editor={directory}", "--suite", f"win32ui={empty}", "--suite", f"similar={similar}"
        )
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertNotIn("native references", text)

    def test_a9_a_suite_with_the_test_beside_one_without(self):
        directory = self.suite("core", ("core.trx", trx_document([ratchet()])))
        other = self.suite("editor", ("e.trx", trx_document([other_test()])))
        result, text = self.run_script(CI_SUMMARY, "--suite", f"core={directory}", "--suite", f"editor={other}")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(["#### core: native references"], [l for l in text.splitlines() if "native references" in l])

    def test_a9_results_table_and_failure_lists_are_as_before(self):
        """A9: the output minus the new section equals the merge base's output."""
        old = self.old_script()
        epic = self.old_script(EPIC_HEAD, "epic")
        message = "\n".join(f"Controls/F{i}.cs constant: baseline 1, measured 2" for i in range(1, 26))
        baseline = self.write("baseline.json", baseline_document({"A.cs": {"constant": 1}}))
        suites = {
            "passed": [other_test(), other_test("NotExecuted", "Darkraise.Tests.Other.OtherTests.Skipped"), ratchet()],
            "failed": [other_test("Failed", "Darkraise.Tests.Other.OtherTests.Fails"), ratchet("Failed", message=message)],
            "skipped": [ratchet("NotExecuted", stdout="")],
        }
        for name, results in suites.items():
            with self.subTest(suite=name):
                directory = self.suite(name, ("x.trx", trx_document(results)))
                args = ("--suite", f"core={directory}", "--suite", f"other={self.suite('o-' + name, ('o.trx', trx_document([other_test()])))}")
                env = {"DARKRAISE_NATIVE_REFERENCE_BASELINE": baseline}
                before, before_text = self.run_script(old, *args, env=env)
                after, after_text = self.run_script(epic, *args, env=env)
                self.assertEqual(0, before.returncode, before.stderr)
                self.assertEqual(0, after.returncode, after.stderr)
                self.assertEqual(before_text.splitlines(), without_native_sections(after_text))
                self.assertEqual(before.stdout.splitlines(), without_native_sections(after.stdout))

    def test_a9_a_suite_without_the_test_prints_exactly_as_before(self):
        old = self.old_script()
        epic = self.old_script(EPIC_HEAD, "epic")
        directory = self.suite("core", ("c.trx", trx_document([other_test(), other_test("Failed", "Darkraise.Tests.Other.OtherTests.Fails")])))
        missing = os.path.join(self.dir, "missing")
        args = ("--suite", f"core={directory}", "--suite", f"none={missing}")
        before, before_text = self.run_script(old, *args)
        after, after_text = self.run_script(epic, *args)
        self.assertEqual((before.returncode, before.stdout, before_text), (after.returncode, after.stdout, after_text))

    def test_a10_same_counts_is_unchanged(self):
        """A10: --same-counts prints and exits as at the merge base, and writes no summary."""
        old = self.old_script()
        epic = self.old_script(EPIC_HEAD, "epic")
        three = [other_test(), other_test(name="Darkraise.Tests.Other.OtherTests.Two"), other_test("NotExecuted", "Darkraise.Tests.Other.OtherTests.Three")]
        a = self.suite("a", ("a.trx", trx_document(three)))
        b = self.suite("b", ("b.trx", trx_document(three)))
        c = self.suite("c", ("c.trx", trx_document(three[:2])))
        d = self.suite("d", ("d.trx", trx_document([other_test(), other_test(name="N.T.Two"), other_test("Failed", "N.T.Three")])))
        e = self.suite("e")
        cut = self.suite("cut", ("cut.trx", "<TestRun><Results>"))
        r1 = self.suite("r1", ("r.trx", trx_document([ratchet(), other_test()])))
        r2 = self.suite("r2", ("r.trx", trx_document([ratchet(), other_test()])))
        r3 = self.suite("r3", ("r.trx", trx_document([ratchet("Failed", message="x"), other_test()])))
        cases = {
            "equal": ["--same-counts", f"a={a}", f"b={b}"],
            "different-total": ["--same-counts", f"a={a}", f"c={c}"],
            "different-skipped": ["--same-counts", f"a={a}", f"d={d}"],
            "no-results": ["--same-counts", f"a={a}", f"e={e}"],
            "unreadable": ["--same-counts", f"a={a}", f"cut={cut}"],
            "missing-directory": ["--same-counts", f"a={a}", f"m={os.path.join(self.dir, 'missing')}"],
            "with-the-ratchet-equal": ["--same-counts", f"r1={r1}", f"r2={r2}"],
            "with-the-ratchet-failed-vs-passed": ["--same-counts", f"r1={r1}", f"r3={r3}"],
            "ratchet-vs-other": ["--same-counts", f"r1={r1}", f"a={a}"],
            "usage-one-pair": ["--same-counts", f"a={a}"],
            "usage-no-equals": ["--same-counts", "a", f"b={b}"],
            "usage-with-suite": ["--same-counts", f"a={a}", f"b={b}", "--suite", f"c={c}"],
            "usage-nothing": [],
        }
        expected_codes = {
            "equal": 0,
            "different-total": 1,
            "different-skipped": 1,
            "no-results": 1,
            "unreadable": 1,
            "with-the-ratchet-equal": 0,
            "usage-one-pair": 2,
            "usage-no-equals": 2,
            "usage-with-suite": 2,
            "usage-nothing": 2,
        }
        for name, args in cases.items():
            with self.subTest(case=name):
                before, before_text = self.run_script(old, *args)
                after, after_text = self.run_script(epic, *args)
                self.assertEqual((before.returncode, before.stdout, before.stderr), (after.returncode, after.stdout, after.stderr))
                self.assertEqual(before_text, after_text)
                self.assertIsNone(after_text, "--same-counts writes no step summary")
                self.assertNotIn("native references", after.stdout)
                if name in expected_codes:
                    self.assertEqual(expected_codes[name], after.returncode, after.stdout + after.stderr)
        result, _ = self.run_script(CI_SUMMARY, "--same-counts", f"a={a}", f"b={b}")
        self.assertEqual("same counts: a and b", result.stdout.splitlines()[-1])
        result, _ = self.run_script(CI_SUMMARY, "--same-counts", f"a={a}", f"c={c}")
        self.assertEqual("different counts: a and c", result.stdout.splitlines()[-1])


# ---------------------------------------------------------------- A11: the two frame-counters tests


class FrameCountersTestsAcceptance(unittest.TestCase):
    FILE = "tools/tests/test_frame_counters_fixed_scenes_acceptance.py"
    NAMED = ("test_a16_the_job_runs_only_when_scenes_is_set", "test_a16_no_job_triggered_by_a_push_runs_the_script")

    def functions(self, source):
        tree = ast.parse(source)
        found = {}
        for node in ast.walk(tree):
            if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
                found.setdefault(node.name, []).append(ast.get_source_segment(source, node))
        return found

    def touched(self):
        """(old names removed or edited, new names added or edited) of the file between the base and HEAD."""
        if not base_available():
            self.skipTest(f"{BASE} or {EPIC_HEAD} is not in this repository")
        old = self.functions(git_show(BASE, self.FILE))
        new = self.functions(git_show(EPIC_HEAD, self.FILE))
        removed = {n for n in old if n not in new}
        added = {n for n in new if n not in old}
        edited = {n for n in old if n in new and old[n] != new[n]}
        return old, new, removed, added, edited

    def test_a11_only_the_two_tests_are_edited(self):
        """A11: the two named tests are rewritten (edited or renamed); no other function of the file changes."""
        old, new, removed, added, edited = self.touched()
        touched_old = removed | edited
        self.assertTrue(touched_old <= set(self.NAMED), f"edited or removed besides the two: {sorted(touched_old - set(self.NAMED))}")
        self.assertEqual(set(self.NAMED), touched_old, "each of the two tests is rewritten")
        self.assertEqual(len(removed), len(added), f"removed {sorted(removed)}, added {sorted(added)}")
        self.assertLessEqual(len(added), 2)
        changed = subprocess.run(
            ["git", "diff", "--name-only", BASE, EPIC_HEAD, "--", "tools/tests"], cwd=ROOT, capture_output=True, text=True, timeout=TIMEOUT
        ).stdout.split()
        self.assertEqual([], [p for p in changed if "performance_budgets" in p], changed)

    def test_a11_the_rewritten_tests_name_the_push_rule(self):
        """A11: the rewritten tests cover a push, which the old 'dispatch only' tests refused."""
        _, new, removed, added, edited = self.touched()
        names = sorted(added | edited)
        self.assertGreaterEqual(len(names), 1)
        text = "\n".join("\n".join(new[n]) for n in names)
        self.assertRegex(text, r"""(evaluate|holds)\([^)]*["']push["']""")
        self.assertIn("scenes", text)

    def test_a11_the_file_passes(self):
        command = [
            sys.executable,
            "-m",
            "unittest",
            "discover",
            "-s",
            "tools/tests",
            "-p",
            "test_frame_counters_fixed_scenes_acceptance.py",
        ]
        result = subprocess.run(command, cwd=ROOT, capture_output=True, text=True, timeout=600)
        self.assertEqual(0, result.returncode, result.stderr[-3000:])
        self.assertRegex(result.stderr, r"Ran [1-9][0-9]* tests?")
        self.assertNotIn("skipped", result.stderr.splitlines()[-1])


if __name__ == "__main__":
    unittest.main()
