import importlib.util
import json
import os
import re
import stat
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from test_aot_matrix_acceptance import eval_condition  # noqa: E402  (helper only)
from test_workflows import job_value, jobs, read, step_script, steps, top_level_block  # noqa: E402  (helpers only)

ROOT = os.path.dirname(os.path.dirname(HERE))
SCRIPT = os.path.join(ROOT, "tools", "scenes.sh")
SCENES_IF = (
    "github.event_name == 'push' && !startsWith(github.ref_name, 'feat/remote')"
    " || (github.event_name != 'push' && inputs.scenes)"
)
BUDGETS_IF = "if: ${{ inputs.scenes_args == '' }}"
SCENES_REPORT = "$RUNNER_TEMP/scenes/scenes.json"
SCENE_STEPS = (
    "Refuse combined inputs",
    "uses: actions/checkout@v4",
    "Validate the scenes arguments",
    "uses: actions/setup-dotnet@v4",
    "Fixed scenes",
    "Scene budgets",
    "uses: actions/upload-artifact@v4",
    "Scenes summary",
    "Shut down the build server",
)
REFUSAL_IF = (
    "${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' || inputs.bench"
    " || inputs.fuzz != '' || inputs.aot || inputs.captures != '' }}"
)
REFUSAL_ERROR = "::error::scenes runs alone: unset windows, macos, corpus, references, bench, fuzz, aot and captures"
ARGS_ENV = "SCENES_ARGS: ${{ inputs.scenes_args }}"
ARGS_PATTERN = "^([a-z0-9][a-z0-9-]*(,[a-z0-9][a-z0-9-]*)*)?( ?--frames [0-9]+)?$"


KEEP = os.path.join(ROOT, "tools", "scenes", "keep.py")
BUDGET = os.path.join(ROOT, "tools", "scenes", "budget.py")
CATALOG = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "Scenes", "SceneCatalog.cs")
SCENE_FRAMES = (("cards-50", 200), ("list-scroll", 200), ("animation", 200), ("code-edit-10mb", 50), ("grid-sort-100k", 50))
BUDGETED_COUNTERS = (
    ("cards-50", ("frame", "action")),
    ("list-scroll", ("frame",)),
    ("animation", ("frame",)),
    ("code-edit-10mb", ("frame", "action")),
    ("grid-sort-100k", ("frame", "action")),
)


class StubDotnetTestCase(unittest.TestCase):
    """Puts a `dotnet` that only logs its arguments first on the path, so a test sees whether the script built."""

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.log = os.path.join(self.temp.name, "dotnet.log")
        stubs = os.path.join(self.temp.name, "bin")
        os.mkdir(stubs)
        stub = os.path.join(stubs, "dotnet")
        with open(stub, "w", encoding="utf-8", newline="\n") as f:
            f.write('#!/bin/sh\necho "$@" >>"$DOTNET_LOG"\n')
        os.chmod(stub, os.stat(stub).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
        self.env = dict(os.environ, PATH=stubs + os.pathsep + os.environ["PATH"], DOTNET_LOG=self.log)

    def run_script(self, *args):
        return subprocess.run(["bash", SCRIPT, *args], env=self.env, capture_output=True, text=True, timeout=120)


class ScenesScriptTests(StubDotnetTestCase):
    @unittest.skipIf(os.name == "nt", "on Windows the script runs the scenes")
    def test_off_windows_refuses_and_builds_nothing(self):
        out = os.path.join(self.temp.name, "out")
        for args in ([], ["cards-50", "--frames", "3"], ["--jit"], ["--out", out]):
            with self.subTest(args=args):
                result = self.run_script(*args)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertIn("scenes=true", result.stderr)
                self.assertFalse(os.path.exists(self.log), "dotnet was called")
                self.assertFalse(os.path.exists(out), "the output directory was created")

    def test_bad_usage_exits_2(self):
        for args, text in ((["--bogus"], "--bogus"), (["--frames"], "--frames")):
            with self.subTest(args=args):
                result = self.run_script(*args)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertIn(text, result.stderr)
                self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_script_is_executable_and_parses(self):
        parsed = subprocess.run(["bash", "-n", SCRIPT], capture_output=True, text=True, timeout=60)
        self.assertEqual(parsed.returncode, 0, parsed.stderr)
        listed = subprocess.run(
            ["git", "ls-files", "-s", "tools/scenes.sh"], cwd=ROOT, capture_output=True, text=True, timeout=60
        )
        self.assertTrue(listed.stdout.startswith("100755 "), listed.stdout)


def summary(median):
    return {"median": median, "p10": median * 0.9, "p90": median * 1.1}


def scene_report(scene_id, frames):
    return {
        "id": scene_id,
        "failed": False,
        "error": None,
        "controls": 100,
        "frames": frames,
        "warmup": 30,
        "partialShare": 0.0,
        "layoutPasses": 1.0,
        "layoutShare": 0.9 if scene_id == "cards-50" else None,
        "layout": summary(2.0),
        "record": summary(0.0),
        "paint": summary(3.0),
        "present": summary(1.0),
        "frame": summary(6.0),
        "action": summary(2.5),
    }


def report(commit="0123456789abcdef0123456789abcdef01234567"):
    return {
        "schema": 1,
        "build": "nativeaot",
        "machine": "hosted",
        "commit": commit,
        "clientWidth": 960,
        "clientHeight": 640,
        "scale": 1,
        "windows": "10.0.26100",
        "processor": "Example CPU",
        "processorCount": 4,
        "softwareRender": False,
        "scenes": [scene_report(scene_id, frames) for scene_id, frames in SCENE_FRAMES],
    }


def scene_of(document, scene_id):
    return next(scene for scene in document["scenes"] if scene["id"] == scene_id)


def load_keep():
    spec = importlib.util.spec_from_file_location("scenes_keep", KEEP)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class ScenesKeepTests(StubDotnetTestCase):
    def setUp(self):
        super().setUp()
        self.results = os.path.join(self.temp.name, "results.jsonl")
        self.env["DARKRAISE_SCENES_RESULTS"] = self.results

    def write(self, name, document):
        path = os.path.join(self.temp.name, name)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            if isinstance(document, str):
                f.write(document)
            else:
                json.dump(document, f, indent=2)
        return path

    def kept_lines(self):
        with open(self.results, encoding="utf-8") as f:
            return f.read().splitlines()

    def test_keep_from_appends_one_line(self):
        first = report()
        result = self.run_script("--keep", "--from", self.write("first.json", first))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = self.kept_lines()
        self.assertEqual(len(lines), 1)
        self.assertEqual(json.loads(lines[0]), first)

        second = report(commit="fedcba9876543210fedcba9876543210fedcba98")
        result = self.run_script("--keep", "--from", self.write("second.json", second))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines_after = self.kept_lines()
        self.assertEqual(len(lines_after), 2)
        self.assertEqual(lines_after[0], lines[0])
        self.assertEqual(json.loads(lines_after[1]), second)
        self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_keep_refusals(self):
        def changed(edit):
            document = report()
            edit(document)
            return document

        cases = {
            "jit build": changed(lambda d: d.update(build="jit")),
            "failed scene": changed(lambda d: scene_of(d, "list-scroll").update(failed=True, error="boom")),
            "missing scene": changed(lambda d: d.update(scenes=[s for s in d["scenes"] if s["id"] != "animation"])),
            "short run": changed(lambda d: scene_of(d, "code-edit-10mb").update(frames=3)),
            "no warm-up": changed(lambda d: scene_of(d, "cards-50").update(warmup=0)),
            "no machine": changed(lambda d: d.update(machine="")),
            "schema 2": changed(lambda d: d.update(schema=2)),
            "not JSON": "this is not JSON\n",
        }
        good = self.write("good.json", report())
        for appended_first in (False, True):
            for name, document in [*cases.items(), ("no file", None)]:
                with self.subTest(name=name, appended_first=appended_first):
                    if os.path.exists(self.results):
                        os.remove(self.results)
                    before = None
                    if appended_first:
                        self.assertEqual(self.run_script("--keep", "--from", good).returncode, 0)
                        with open(self.results, "rb") as f:
                            before = f.read()
                    path = (
                        os.path.join(self.temp.name, "missing.json")
                        if document is None
                        else self.write(f"{name}.json", document)
                    )
                    result = self.run_script("--keep", "--from", path)
                    self.assertEqual(result.returncode, 1, result.stderr)
                    self.assertTrue(result.stderr.startswith("keep refused: "), result.stderr)
                    if before is None:
                        self.assertFalse(os.path.exists(self.results), "the results file was created")
                    else:
                        with open(self.results, "rb") as f:
                            self.assertEqual(f.read(), before)
        self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_keep_usage(self):
        path = self.write("report.json", report())
        result = self.run_script("--from", path)
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("--keep", result.stderr)
        self.assertFalse(os.path.exists(self.results), "the results file was created")
        if os.name != "nt":
            result = self.run_script("--keep")
            self.assertEqual(result.returncode, 2, result.stderr)
            self.assertIn("scenes=true", result.stderr)
        self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_default_counts_match_the_catalog(self):
        with open(CATALOG, encoding="utf-8") as f:
            catalog = re.findall(r'new SceneDefinition\("([a-z0-9-]+)", (\d+),', f.read())
        keep = load_keep()
        self.assertEqual([(scene_id, int(frames)) for scene_id, frames in catalog], list(keep.DEFAULT_FRAMES.items()))
        self.assertEqual(list(keep.DEFAULT_FRAMES.items()), list(SCENE_FRAMES))
        self.assertEqual(keep.DEFAULT_WARMUP, 30)


def load_budget():
    spec = importlib.util.spec_from_file_location("scenes_budget", BUDGET)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def budgets(ceiling=10.0, goal=8.0, processors=("Example CPU",), fallback=True):
    def values(value):
        return {scene_id: {counter: value for counter in counters} for scene_id, counters in BUDGETED_COUNTERS}

    def entry():
        return {"lines": [1, 2], "ceilings": values(ceiling)}

    hosted = {"goals": values(goal), "processors": {name: entry() for name in processors}}
    if fallback:
        hosted["fallback"] = entry()
    return {"schema": 1, "machines": {"hosted": hosted}}


def run_check(directory, report, budgets):
    """Writes the report and the budgets (a document, raw text, or None for no file) and runs `budget.py check`."""

    def write(name, document):
        path = os.path.join(directory, name)
        if document is None:
            return path
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            if isinstance(document, str):
                f.write(document)
            else:
                json.dump(document, f, indent=2)
        return path

    report_path = write("report.json", report)
    budgets_path = write("budgets.json", budgets)
    return subprocess.run(
        [sys.executable, BUDGET, "check", report_path, "--budgets", budgets_path],
        capture_output=True,
        text=True,
        timeout=60,
    )


def with_median(document, scene_id, counter, median):
    scene_of(document, scene_id)[counter]["median"] = median
    return document


class ScenesBudgetCheckTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)

    def check(self, report_document, budgets_document):
        return run_check(tempfile.mkdtemp(dir=self.temp.name), report_document, budgets_document)

    def test_within(self):
        result = self.check(report(), budgets(ceiling=10.0, goal=8.0))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stderr, "")
        self.assertEqual(
            result.stdout.splitlines(),
            [
                "ceilings: Example CPU",
                "cards-50 frame median 6.000 ceiling 10.0 within goal 8.0 met",
                "cards-50 action median 2.500 ceiling 10.0 within goal 8.0 met",
                "list-scroll frame median 6.000 ceiling 10.0 within goal 8.0 met",
                "animation frame median 6.000 ceiling 10.0 within goal 8.0 met",
                "code-edit-10mb frame median 6.000 ceiling 10.0 within goal 8.0 met",
                "code-edit-10mb action median 2.500 ceiling 10.0 within goal 8.0 met",
                "grid-sort-100k frame median 6.000 ceiling 10.0 within goal 8.0 met",
                "grid-sort-100k action median 2.500 ceiling 10.0 within goal 8.0 met",
                "goals: met",
                "budget: within",
            ],
        )

    def test_fallback(self):
        result = self.check(report(), budgets(processors=()))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = result.stdout.splitlines()
        self.assertEqual(lines[0], "ceilings: fallback (no set for Example CPU)")
        self.assertEqual(lines[-1], "budget: within (fallback)")

    def test_over_one_ceiling(self):
        result = self.check(with_median(report(), "grid-sort-100k", "frame", 10.5), budgets(ceiling=10.0, goal=20.0))
        self.assertEqual(result.returncode, 1, result.stderr)
        lines = result.stdout.splitlines()
        self.assertIn("grid-sort-100k frame median 10.500 ceiling 10.0 over goal 20.0 met", lines)
        self.assertEqual(lines[-1], "budget: over 1")

    def test_equal_is_within_and_met(self):
        result = self.check(with_median(report(), "cards-50", "frame", 10.0), budgets(ceiling=10.0, goal=10.0))
        self.assertEqual(result.returncode, 0, result.stderr)
        line = next(line for line in result.stdout.splitlines() if line.startswith("cards-50 frame "))
        self.assertTrue(line.endswith("ceiling 10.0 within goal 10.0 met"), line)

    def test_rounding_does_not_hide_over(self):
        document = budgets(ceiling=10.0, goal=8.0)
        document["machines"]["hosted"]["processors"]["Example CPU"]["ceilings"]["list-scroll"]["frame"] = 3.9
        result = self.check(with_median(report(), "list-scroll", "frame", 3.93), document)
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("list-scroll frame median 3.930 ceiling 3.9 over goal 8.0 met", result.stdout.splitlines())

    def test_goal_missed_alone_passes(self):
        document = report()
        for scene_id, _ in SCENE_FRAMES:
            if scene_id != "cards-50":
                with_median(document, scene_id, "frame", 4.0)
        result = self.check(document, budgets(ceiling=10.0, goal=5.0))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = result.stdout.splitlines()
        cards = next(line for line in lines if line.startswith("cards-50 frame "))
        self.assertTrue(cards.endswith("goal 5.0 missed"), cards)
        self.assertIn("goals: missed 1", lines)
        self.assertEqual(lines[-1], "budget: within")

    def test_refusals(self):
        def changed_report(edit):
            document = report()
            edit(document)
            return document

        def changed_budgets(edit, **options):
            document = budgets(**options)
            edit(document)
            return document

        def hosted(document):
            return document["machines"]["hosted"]

        def processor_ceilings(document):
            return hosted(document)["processors"]["Example CPU"]["ceilings"]

        def processor_entry(document):
            return hosted(document)["processors"]["Example CPU"]

        def second_machine(document):
            other = json.loads(json.dumps(hosted(document)))
            del other["goals"]
            document["machines"]["other"] = other

        good = budgets()
        rows = [
            ("jit build", changed_report(lambda d: d.update(build="jit")), good),
            ("no report", None, good),
            ("short scene", changed_report(lambda d: scene_of(d, "cards-50").update(frames=3)), good),
            ("missing scene", changed_report(lambda d: d.update(scenes=[s for s in d["scenes"] if s["id"] != "animation"])), good),
            ("failed scene", changed_report(lambda d: scene_of(d, "code-edit-10mb").update(failed=True, error="boom")), good),
            ("no machine set", changed_report(lambda d: d.update(machine="owner-pc")), good),
            ("no processor set", changed_report(lambda d: d.update(processor="Other CPU")), budgets(fallback=False)),
            ("no processor key", changed_report(lambda d: d.pop("processor")), good),
            ("empty processor", changed_report(lambda d: d.update(processor="")), good),
            ("blank processor", changed_report(lambda d: d.update(processor="  ")), good),
            ("no median", changed_report(lambda d: scene_of(d, "grid-sort-100k")["action"].pop("median")), good),
            ("text median", changed_report(lambda d: with_median(d, "cards-50", "frame", "6")), good),
            ("boolean median", changed_report(lambda d: with_median(d, "cards-50", "frame", True)), good),
            ("negative median", changed_report(lambda d: with_median(d, "cards-50", "frame", -1)), good),
            ("no budgets", report(), None),
            ("budgets not JSON", report(), "not json"),
            ("schema 2", report(), changed_budgets(lambda d: d.update(schema=2))),
            ("goals without a scene", report(), changed_budgets(lambda d: hosted(d)["goals"].pop("animation"))),
            ("ceilings without a counter", report(), changed_budgets(lambda d: processor_ceilings(d)["cards-50"].pop("action"))),
            ("ceilings with an extra counter", report(), changed_budgets(lambda d: processor_ceilings(d)["list-scroll"].update(action=1.0))),
            ("zero ceiling", report(), changed_budgets(lambda d: processor_ceilings(d)["cards-50"].update(frame=0))),
            ("negative goal", report(), changed_budgets(lambda d: hosted(d)["goals"]["cards-50"].update(frame=-1))),
            ("text ceiling", report(), changed_budgets(lambda d: processor_ceilings(d)["cards-50"].update(frame="10"))),
            ("boolean ceiling", report(), changed_budgets(lambda d: processor_ceilings(d)["cards-50"].update(frame=True))),
            ("extra set key", report(), changed_budgets(lambda d: hosted(d).update(note="x"))),
            ("extra entry key", report(), changed_budgets(lambda d: processor_entry(d).update(note="x"))),
            ("no lines", report(), changed_budgets(lambda d: processor_entry(d).update(lines=[]))),
            ("descending lines", report(), changed_budgets(lambda d: processor_entry(d).update(lines=[2, 1]))),
            ("line zero", report(), changed_budgets(lambda d: processor_entry(d).update(lines=[0]))),
            ("other machine without goals", report(), changed_budgets(second_machine)),
        ]
        for name, report_document, budgets_document in rows:
            with self.subTest(name=name):
                result = self.check(report_document, budgets_document)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertEqual(result.stdout, "")
                self.assertTrue(result.stderr.startswith("budget refused: "), result.stderr)
                self.assertEqual(len(result.stderr.splitlines()), 1, result.stderr)
                if name == "jit build":
                    self.assertEqual(result.stderr, "budget refused: build is 'jit': only a NativeAOT build is kept\n")
                if name == "no report":
                    self.assertTrue(result.stderr.startswith("budget refused: cannot read "), result.stderr)

    def test_usage(self):
        for args in ([], ["check"], ["check", "r.json", "--budgets"]):
            with self.subTest(args=args):
                result = subprocess.run([sys.executable, BUDGET, *args], capture_output=True, text=True, timeout=60)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertIn("usage:", result.stderr)

    def test_budgeted_matches_the_catalog(self):
        with open(CATALOG, encoding="utf-8") as f:
            catalog = re.findall(r'new SceneDefinition\("([a-z0-9-]+)", (\d+),', f.read())
        budgeted = load_budget().BUDGETED
        self.assertEqual(list(budgeted), [scene_id for scene_id, _ in catalog])
        self.assertEqual(budgeted["cards-50"], ("frame", "action"))
        self.assertEqual(budgeted["list-scroll"], ("frame",))
        self.assertEqual(budgeted["animation"], ("frame",))
        self.assertEqual(budgeted["code-edit-10mb"], ("frame", "action"))
        self.assertEqual(budgeted["grid-sort-100k"], ("frame", "action"))


def report_line(document):
    return json.dumps(document, separators=(",", ":"))


def report_on(processor, edit=None):
    document = report()
    document["processor"] = processor
    if edit is not None:
        edit(document)
    return document


class ScenesBudgetProposeTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.results = os.path.join(self.temp.name, "results.jsonl")

    def write_results(self, lines):
        with open(self.results, "w", encoding="utf-8", newline="\n") as f:
            f.write("".join(line + "\n" for line in lines))

    def propose(self, *args, results=None):
        return subprocess.run(
            [sys.executable, BUDGET, "propose", results or self.results, *args],
            capture_output=True,
            text=True,
            timeout=60,
        )

    def assert_budgeted_shape(self, ceilings):
        self.assertEqual(list(ceilings), [scene_id for scene_id, _ in BUDGETED_COUNTERS])
        for scene_id, counters in BUDGETED_COUNTERS:
            self.assertEqual(tuple(ceilings[scene_id]), counters, scene_id)

    def test_ceiling_rounding(self):
        budget = load_budget()
        self.assertEqual(budget.ceiling(10.0), 12.0)
        self.assertEqual(budget.ceiling(10.01), 12.1)
        self.assertEqual(budget.ceiling(3.66), 4.4)
        self.assertEqual(budget.ceiling(176.554), 211.9)
        self.assertEqual(budget.ceiling(0.0), 0.0)

    def test_per_processor_and_fallback(self):
        self.write_results(
            [
                report_line(report_on("A", lambda d: with_median(d, "cards-50", "frame", 10.0))),
                report_line(report_on("B")),
                report_line(report_on("A", lambda d: with_median(d, "cards-50", "frame", 11.0))),
                report_line(report_on("B")),
                report_line(report_on("C", lambda d: with_median(d, "cards-50", "frame", 20.0))),
            ]
        )
        result = self.propose("--machine", "hosted")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stderr, "")
        proposed = json.loads(result.stdout)
        self.assertEqual(list(proposed), ["processors", "fallback"])
        self.assertEqual(list(proposed["processors"]), ["A", "B"])
        a, b = proposed["processors"]["A"], proposed["processors"]["B"]
        self.assertEqual(a["lines"], [1, 3])
        self.assertEqual(a["ceilings"]["cards-50"]["frame"], 13.2)
        self.assertEqual(b["lines"], [2, 4])
        self.assertEqual(b["ceilings"]["cards-50"]["frame"], 7.2)
        self.assertEqual(b["ceilings"]["cards-50"]["action"], 3.0)
        self.assertEqual(proposed["fallback"]["lines"], [1, 2, 3, 4, 5])
        self.assertEqual(proposed["fallback"]["ceilings"]["cards-50"]["frame"], 24.0)
        for entry in (a, b, proposed["fallback"]):
            self.assert_budgeted_shape(entry["ceilings"])

    def test_skipped_lines(self):
        self.write_results(
            [
                report_line(report()),
                "not json",
                report_line(report_on("Example CPU", lambda d: d.update(build="jit"))),
                report_line(report_on("Example CPU", lambda d: d.update(machine="owner-pc"))),
                report_line(report_on("Example CPU", lambda d: with_median(d, "cards-50", "frame", "x"))),
                "",
                report_line(report()),
            ]
        )
        result = self.propose("--machine", "hosted")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(json.loads(result.stdout)["fallback"]["lines"], [1, 7])
        skipped = result.stderr.splitlines()
        self.assertEqual(len(skipped), 5, result.stderr)
        self.assertTrue(skipped[0].startswith("skipped line 2: "), skipped[0])
        self.assertTrue(skipped[1].startswith("skipped line 3: "), skipped[1])
        self.assertTrue(skipped[2].startswith("skipped line 4: machine owner-pc"), skipped[2])
        self.assertTrue(skipped[3].startswith("skipped line 5: "), skipped[3])
        self.assertEqual(skipped[4], "skipped line 6: blank")

    def test_skips_json_that_is_not_an_object(self):
        self.write_results(["[1]", report_line(report())])
        result = self.propose("--machine", "hosted")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stderr, "skipped line 1: not a JSON object\n")
        self.assertEqual(json.loads(result.stdout)["fallback"]["lines"], [2])

    def test_from_line(self):
        self.write_results([report_line(report()) for _ in range(10)])
        result = self.propose("--machine", "hosted", "--from-line", "3")
        self.assertEqual(result.returncode, 0, result.stderr)
        proposed = json.loads(result.stdout)
        self.assertEqual(proposed["fallback"]["lines"], [3, 4, 5, 6, 7, 8, 9, 10])
        self.assertEqual(proposed["processors"]["Example CPU"]["lines"], [3, 4, 5, 6, 7, 8, 9, 10])

        result = self.propose("--machine", "hosted", "--from-line", "11")
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertEqual(result.stdout, "")
        for value in ("0", "-1", "x"):
            with self.subTest(value=value):
                result = self.propose("--machine", "hosted", "--from-line", value)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertIn("usage:", result.stderr)

    def test_propose_refusals(self):
        result = self.propose("--machine", "hosted", results=os.path.join(self.temp.name, "missing.jsonl"))
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("budget refused: ", result.stderr)

        self.write_results([report_line(report_on("Example CPU", lambda d: d.update(build="jit")))] * 2)
        result = self.propose("--machine", "hosted")
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertEqual(result.stdout, "")
        self.assertIn("budget refused: ", result.stderr)
        self.assertIn("skipped line 1: ", result.stderr)
        self.assertIn("skipped line 2: ", result.stderr)

        result = self.propose()
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("usage:", result.stderr)


class ScenesBudgetScriptTests(StubDotnetTestCase):
    def setUp(self):
        super().setUp()
        self.results = os.path.join(self.temp.name, "results.jsonl")
        self.budgets = os.path.join(self.temp.name, "budgets.json")
        with open(self.budgets, "w", encoding="utf-8", newline="\n") as f:
            json.dump(budgets(ceiling=10.0, goal=8.0), f, indent=2)
        self.env["DARKRAISE_SCENES_BUDGETS"] = self.budgets
        self.env["DARKRAISE_SCENES_RESULTS"] = self.results

    def write(self, name, document):
        path = os.path.join(self.temp.name, name)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(document, f, indent=2)
        return path

    def test_budget_from_file(self):
        result = self.run_script("--budget", "--from", self.write("within.json", report()))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(result.stdout.rstrip("\n").endswith("budget: within"), result.stdout)

        over = with_median(report(), "grid-sort-100k", "frame", 10.5)
        result = self.run_script("--budget", "--from", self.write("over.json", over))
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertTrue(result.stdout.rstrip("\n").endswith("budget: over 1"), result.stdout)

        jit = report()
        jit["build"] = "jit"
        result = self.run_script("--budget", "--from", self.write("jit.json", jit))
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("budget refused: ", result.stderr)
        self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_budget_usage(self):
        path = self.write("report.json", report())
        repeated = "--budget runs every scene at its default frame count"
        rows = (
            (["--from", path], "--from FILE needs --keep or --budget"),
            (["--keep", "--budget", "--from", path], "--keep and --budget cannot be combined"),
            (["--keep", "--budget"], "--keep and --budget cannot be combined"),
            (["--budget", "cards-50"], repeated),
            (["--budget", "--frames", "3"], repeated),
            (["--budget", "--jit"], repeated),
        )
        for args, text in rows:
            with self.subTest(args=args):
                result = self.run_script(*args)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertIn(text, result.stderr)
        self.env.pop("GITHUB_ACTIONS", None)
        result = self.run_script("--budget")
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("--budget needs --machine NAME", result.stderr)
        if os.name != "nt":
            result = self.run_script("--budget", "--machine", "x")
            self.assertEqual(result.returncode, 2, result.stderr)
            self.assertIn("scenes=true", result.stderr)
        self.assertFalse(os.path.exists(self.results), "the results file was created")
        self.assertFalse(os.path.exists(self.log), "dotnet was called")


HOSTED_BUDGETS = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "budgets.json")
HOSTED_RESULTS = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "results.jsonl")
FAMILY_25_MODEL_1 = "AMD64 Family 25 Model 1 Stepping 1, AuthenticAMD"
FAMILY_25_MODEL_17 = "AMD64 Family 25 Model 17 Stepping 1, AuthenticAMD"
FAMILY_26_MODEL_2 = "AMD64 Family 26 Model 2 Stepping 1, AuthenticAMD"


def table(cards_frame, cards_action, list_frame, animation_frame, code_frame, code_action, grid_frame, grid_action):
    return {
        "cards-50": {"frame": cards_frame, "action": cards_action},
        "list-scroll": {"frame": list_frame},
        "animation": {"frame": animation_frame},
        "code-edit-10mb": {"frame": code_frame, "action": code_action},
        "grid-sort-100k": {"frame": grid_frame, "action": grid_action},
    }


class ScenesHostedBudgetsTests(unittest.TestCase):
    def setUp(self):
        with open(HOSTED_BUDGETS, encoding="utf-8") as f:
            self.budgets = json.load(f)
        with open(HOSTED_RESULTS, encoding="utf-8") as f:
            self.lines = f.read().splitlines()
        self.hosted = self.budgets["machines"]["hosted"]

    def test_file_is_valid_and_shaped(self):
        with tempfile.TemporaryDirectory() as directory:
            path = os.path.join(directory, "line-1.json")
            with open(path, "w", encoding="utf-8", newline="\n") as f:
                f.write(self.lines[0])
            result = subprocess.run([sys.executable, BUDGET, "check", path], capture_output=True, text=True, timeout=60)
        self.assertIn(result.returncode, (0, 1), result.stderr)
        self.assertEqual(self.budgets["schema"], 1)
        self.assertEqual(list(self.budgets["machines"]), ["hosted"])
        processors = self.hosted["processors"]
        self.assertEqual(sorted(processors), [FAMILY_25_MODEL_1, FAMILY_25_MODEL_17, FAMILY_26_MODEL_2])
        self.assertEqual(processors[FAMILY_25_MODEL_1]["lines"], [4, 7, 8, 9])
        self.assertEqual(processors[FAMILY_25_MODEL_17]["lines"], [1, 2, 6, 10])
        self.assertEqual(processors[FAMILY_26_MODEL_2]["lines"], [3, 5])
        self.assertEqual(self.hosted["fallback"]["lines"], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10])

    def test_goals(self):
        self.assertEqual(
            self.hosted["goals"],
            {
                "cards-50": {"frame": 16.7, "action": 16.7},
                "list-scroll": {"frame": 16.7},
                "animation": {"frame": 16.7},
                "code-edit-10mb": {"frame": 16.7, "action": 16.7},
                "grid-sort-100k": {"frame": 16.7, "action": 100},
            },
        )

    def test_ceilings_follow_their_lines(self):
        budget = load_budget()
        entries = [(None, self.hosted["fallback"])]
        entries += list(self.hosted["processors"].items())
        for processor, entry in entries:
            with self.subTest(processor=processor or "fallback"):
                reports = []
                for number in entry["lines"]:
                    document = json.loads(self.lines[number - 1])
                    budget.check_report(document)
                    self.assertEqual(document["machine"], "hosted", number)
                    if processor is not None:
                        self.assertEqual(document["processor"], processor, number)
                    reports.append(document)
                self.assertEqual(entry["ceilings"], budget.ceilings(reports))

    def test_first_ten_lines(self):
        keep = load_keep()
        for number, text in enumerate(self.lines[:10], start=1):
            with self.subTest(line=number):
                document = json.loads(text)
                keep.check(document)
                self.assertEqual(document["machine"], "hosted")
                if number >= 2:
                    self.assertEqual(document["commit"], "4066ca4e4f3ac48571251b9fb5af6cad911e4d15")

    def test_spec_table(self):
        processors = self.hosted["processors"]
        self.assertEqual(processors[FAMILY_25_MODEL_17]["ceilings"], table(150.4, 138.8, 4.4, 7.0, 33.5, 13.0, 3.9, 49.0))
        self.assertEqual(processors[FAMILY_26_MODEL_2]["ceilings"], table(109.8, 100.6, 2.6, 5.4, 24.9, 8.5, 3.3, 36.2))
        widest = table(211.9, 197.3, 5.1, 9.1, 36.8, 13.3, 5.1, 61.8)
        self.assertEqual(processors[FAMILY_25_MODEL_1]["ceilings"], widest)
        self.assertEqual(self.hosted["fallback"]["ceilings"], widest)


def script_of(step):
    """A step's script: the `run: |` block, or the text of a one-line `run:`."""
    block = step_script(step)
    if block is not None:
        return block
    for line in step:
        m = re.match(r"^\s*(?:- )?run: (.+)$", line)
        if m:
            return m.group(1) + "\n"
    return None


def stripped(step):
    return [line.strip() for line in step]


class ScenesWorkflowTests(unittest.TestCase):
    def setUp(self):
        self.lines = read("ci.yml")
        self.ci = jobs(self.lines)
        self.body = self.ci.get("scenes")
        self.assertIsNotNone(self.body, "ci.yml has no scenes job")
        self.steps = steps(self.body)

    def input_block(self, name):
        text = "\n".join(top_level_block(self.lines, "on")) + "\n"
        block = re.search(rf"\n      {name}:\n((?:        .*\n)+)", text)
        self.assertIsNotNone(block, f"no {name} input")
        return [line.strip() for line in block.group(1).splitlines()]

    def test_inputs(self):
        scenes = self.input_block("scenes")
        self.assertIn("type: boolean", scenes)
        self.assertIn("default: false", scenes)
        arguments = self.input_block("scenes_args")
        self.assertIn("type: string", arguments)
        self.assertIn("default: ''", arguments)

    def test_job_runs_alone_on_windows(self):
        self.assertEqual(job_value(self.body, "if"), SCENES_IF)
        self.assertEqual(job_value(self.body, "runs-on"), "windows-latest")
        self.assertEqual(job_value(self.body, "timeout-minutes"), "60")
        first = self.steps[0]
        self.assertIn(f"if: {REFUSAL_IF}", stripped(first))
        self.assertIn("shell: bash", stripped(first))
        script = step_script(first)
        self.assertIsNotNone(script, first)
        self.assertIn(REFUSAL_ERROR, script)
        self.assertIn("exit 1", [line.strip() for line in script.splitlines()])
        condition = job_value(self.body, "if")
        self.assertTrue(eval_condition(condition, "push", scenes_args=""))
        self.assertTrue(eval_condition(condition, "workflow_dispatch", scenes=True))
        self.assertFalse(eval_condition(condition, "workflow_dispatch", scenes=False))
        for name in ("windows", "macos", "aot", "corpus", "bench"):
            self.assertFalse(eval_condition(condition, "workflow_dispatch", **{name: True}), name)
        self.assertFalse(eval_condition(condition, "workflow_dispatch", fuzz="decode"))
        self.assertFalse(eval_condition(condition, "workflow_dispatch", references="png"))
        for name in ("windows", "macos", "corpus", "bench", "aot"):
            self.assertTrue(eval_condition(REFUSAL_IF, "workflow_dispatch", references="", fuzz="", captures="", **{name: True}), name)
        self.assertTrue(eval_condition(REFUSAL_IF, "workflow_dispatch", references="png", fuzz="", captures=""))
        self.assertTrue(eval_condition(REFUSAL_IF, "workflow_dispatch", references="", fuzz="decode", captures=""))
        self.assertTrue(eval_condition(REFUSAL_IF, "workflow_dispatch", references="", fuzz="", captures="Card"))
        self.assertFalse(eval_condition(REFUSAL_IF, "workflow_dispatch", references="", fuzz="", captures="", scenes=True))

    def step_named(self, name):
        named = [step for step in self.steps if step[0].strip() == f"- name: {name}"]
        self.assertEqual(len(named), 1, name)
        return named[0]

    def run_step(self, step, event, code=0):
        """Runs a step's script with a stub `python` that logs its arguments and exits with `code`."""
        with tempfile.TemporaryDirectory() as temp:
            stubs = os.path.join(temp, "bin")
            os.mkdir(stubs)
            stub = os.path.join(stubs, "python")
            with open(stub, "w", encoding="utf-8", newline="\n") as f:
                f.write('#!/bin/sh\nfor a in "$@"; do echo "$a" >>"$STUB_LOG"; done\nexit "$STUB_CODE"\n')
            os.chmod(stub, os.stat(stub).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
            log = os.path.join(temp, "python.log")
            env = dict(
                os.environ,
                PATH=stubs + os.pathsep + os.environ["PATH"],
                STUB_LOG=log,
                STUB_CODE=str(code),
                RUNNER_TEMP=temp,
                GITHUB_EVENT_NAME=event,
            )
            result = subprocess.run(
                ["bash", "-c", script_of(step)], cwd=ROOT, env=env, capture_output=True, text=True, timeout=60
            )
            logged = []
            if os.path.exists(log):
                with open(log, encoding="utf-8") as f:
                    logged = f.read().splitlines()
            return result, logged, SCENES_REPORT.replace("$RUNNER_TEMP", temp)

    def test_step_order(self):
        def label(step):
            first = step[0].strip()
            if first.startswith("- name: "):
                return first[len("- name: "):]
            return next(line.strip() for line in step if line.strip().startswith(("uses: ", "- uses: "))).lstrip("- ")

        self.assertEqual(tuple(label(step) for step in self.steps), SCENE_STEPS)

    def test_scene_budgets_step(self):
        step = stripped(self.step_named("Scene budgets"))
        self.assertIn(BUDGETS_IF, step)
        self.assertIn("shell: bash", step)
        self.assertFalse(any(line.startswith("continue-on-error") for line in step), step)
        self.assertFalse(any(line.startswith("id:") for line in step), step)
        condition = BUDGETS_IF[len("if: "):]
        self.assertTrue(eval_condition(condition, "push", scenes_args=""))
        self.assertTrue(eval_condition(condition, "workflow_dispatch", scenes_args=""))
        self.assertFalse(eval_condition(condition, "workflow_dispatch", scenes_args="cards-50"))

    def test_scene_budgets_passes_only_the_verdict_on_a_push(self):
        step = self.step_named("Scene budgets")
        cases = (
            ("push", 0, 0, False),
            ("push", 1, 0, True),
            ("push", 2, 2, False),
            ("push", 127, 127, False),
            ("workflow_dispatch", 0, 0, False),
            ("workflow_dispatch", 1, 1, False),
            ("workflow_dispatch", 2, 2, False),
        )
        for event, code, expected, warning in cases:
            with self.subTest(event=event, code=code):
                result, logged, report = self.run_step(step, event, code)
                self.assertEqual(result.returncode, expected, result.stderr)
                self.assertEqual(logged, ["tools/scenes/budget.py", "check", report])
                warnings = [line for line in result.stdout.splitlines() if line.startswith("::warning::")]
                if warning:
                    self.assertEqual(len(warnings), 1, result.stdout)
                    self.assertTrue(warnings[0].startswith("::warning::scene budgets:"), warnings[0])
                else:
                    self.assertEqual(warnings, [], result.stdout)

    def test_scenes_summary_step(self):
        step = self.step_named("Scenes summary")
        lines = stripped(step)
        self.assertIn("if: always()", lines)
        self.assertIn("continue-on-error: true", lines)
        self.assertIn("shell: bash", lines)
        for event, extra in (("push", ["--report-only"]), ("workflow_dispatch", [])):
            with self.subTest(event):
                result, logged, report = self.run_step(step, event)
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertEqual(logged, ["tools/scenes/summary.py", report, *extra])

    def test_arguments_reach_the_script_through_the_environment(self):
        mentions = [line.strip() for line in self.body if "inputs.scenes_args" in line]
        self.assertTrue(mentions, "the job never reads inputs.scenes_args")
        for line in mentions:
            self.assertIn(line, (ARGS_ENV, BUDGETS_IF))
        self.assertEqual(mentions.count(BUDGETS_IF), 1)
        for step in self.steps:
            script = script_of(step)
            if script is not None:
                self.assertNotIn("inputs.scenes_args", script)
        checkout = next(i for i, step in enumerate(self.steps) if any("uses: actions/checkout@v4" in line for line in step))
        check = self.steps[checkout + 1]
        self.assertIn(ARGS_ENV, stripped(check))
        self.assertIn(ARGS_PATTERN, script_of(check))
        pattern = re.compile(ARGS_PATTERN)
        for accepted in ("", "cards-50", "code-edit-10mb,grid-sort-100k --frames 3", "--frames 3"):
            self.assertIsNotNone(pattern.match(accepted), accepted)
        for refused in ("--out x", "--keep", "--jit", "a;b", "$(x)"):
            self.assertIsNone(pattern.match(refused), refused)

    def test_fixed_scenes_step_and_upload(self):
        named = [step for step in self.steps if step[0].strip() == "- name: Fixed scenes"]
        self.assertEqual(len(named), 1)
        fixed = named[0]
        self.assertIn("shell: bash", stripped(fixed))
        self.assertIn(ARGS_ENV, stripped(fixed))
        runs = [line.strip() for line in script_of(fixed).splitlines() if "tools/scenes.sh" in line]
        self.assertEqual(len(runs), 1, fixed)
        self.assertTrue(runs[0].startswith("tools/scenes.sh "), runs[0])
        self.assertTrue(runs[0].endswith(' --out "$RUNNER_TEMP/scenes"'), runs[0])

        uploads = [step for step in self.steps if any("uses: actions/upload-artifact@v4" in line for line in step)]
        self.assertEqual(len(uploads), 1)
        upload = stripped(uploads[0])
        self.assertIn("if: always()", upload)
        self.assertIn("name: scenes-report", upload)
        self.assertIn("path: ${{ runner.temp }}/scenes", upload)
        self.assertLess(self.steps.index(fixed), self.steps.index(uploads[0]))

        last = self.steps[-1]
        self.assertIn("if: always()", stripped(last))
        self.assertEqual(script_of(last).strip(), "dotnet build-server shutdown || true")

    def test_bench_and_fuzz_refuse_a_scenes_dispatch(self):
        bench = steps(self.ci["bench"])[0]
        refusal = next(line.strip()[len("if: "):] for line in bench if line.strip().startswith("if: "))
        self.assertTrue(eval_condition(refusal, "workflow_dispatch", references="", fuzz="", captures="", scenes=True))
        self.assertRegex(step_script(bench), r"::error::bench runs alone: unset .*\bscenes\b")
        fuzz = steps(self.ci["fuzz"])[0]
        combined = next(line for line in fuzz if line.strip().startswith("COMBINED:"))
        self.assertIn("inputs.scenes", combined)
        self.assertRegex(step_script(fuzz), r"::error::fuzz runs alone: unset .*\bscenes\b")

    def test_only_the_scenes_job_runs_the_scene_tools(self):
        group = next(line for line in top_level_block(self.lines, "concurrency") if line.strip().startswith("group:"))
        self.assertIn("${{ inputs.scenes }}", group)
        self.assertIn("${{ inputs.scenes_args }}", group)
        self.assertIn("!inputs.scenes", job_value(self.ci["portable"], "if"))
        tools = ("tools/scenes.sh", "tools/scenes/budget.py", "tools/scenes/summary.py")
        for name, body in self.ci.items():
            if name != "scenes":
                for tool in tools:
                    self.assertFalse(any(tool in line for line in body), f"{name} names {tool}")
        for workflow in ("portable-tests.yml", "publish.yml"):
            for tool in tools:
                self.assertFalse(any(tool in line for line in read(workflow)), f"{workflow} names {tool}")


if __name__ == "__main__":
    unittest.main()
