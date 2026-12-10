"""Acceptance QA tests for the performance budgets spec, written from its Acceptance statements alone.

Spec: docs/dforge/specs/2026-12-10-performance-budgets-design.md. Each test name starts with the statement it checks.
Run: python3 -m unittest tools/tests/test_performance_budgets_acceptance.py
"""

import copy
import importlib.util
import json
import os
import re
import stat
import subprocess
import sys
import tempfile
import unittest
from decimal import ROUND_CEILING, Decimal

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
BUDGET = os.path.join(ROOT, "tools", "scenes", "budget.py")
KEEP = os.path.join(ROOT, "tools", "scenes", "keep.py")
SCRIPT = os.path.join(ROOT, "tools", "scenes.sh")
CATALOG = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "Scenes", "SceneCatalog.cs")
BUDGETS_FILE = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "budgets.json")
RESULTS_FILE = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "results.jsonl")

FRAMES = {"cards-50": 200, "list-scroll": 200, "animation": 200, "code-edit-10mb": 50, "grid-sort-100k": 50}
COUNTERS = {
    "cards-50": ("frame", "action"),
    "list-scroll": ("frame",),
    "animation": ("frame",),
    "code-edit-10mb": ("frame", "action"),
    "grid-sort-100k": ("frame", "action"),
}
KEYS = [(scene, counter) for scene, counters in COUNTERS.items() for counter in counters]

ZEN4 = "AMD64 Family 25 Model 17 Stepping 1, AuthenticAMD"
ZEN5 = "AMD64 Family 26 Model 2 Stepping 1, AuthenticAMD"
ZEN3 = "AMD64 Family 25 Model 1 Stepping 1, AuthenticAMD"

CPU = "Example CPU"
UNKNOWN_CPU = "Unknown CPU"
CEILING = dict(zip(KEYS, (100.5, 90.5, 10.5, 20.5, 40.5, 30.5, 15.5, 60.5)))
FALLBACK_CEILING = dict(zip(KEYS, (200.5, 190.5, 20.5, 30.5, 50.5, 40.5, 25.5, 70.5)))
GOAL = dict(zip(KEYS, (80.0, 70.0, 5.0, 10.0, 30.0, 20.0, 8.0, 50.0)))
MEDIAN = dict(zip(KEYS, (75.123, 65.4, 4.5, 9.0, 25.0, 15.25, 7.0, 45.0)))


def load_module(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def nested(values):
    out = {}
    for (scene, counter), value in values.items():
        out.setdefault(scene, {})[counter] = value
    return out


def make_budgets(processors=(CPU,), fallback=True):
    hosted = {
        "goals": nested(GOAL),
        "processors": {name: {"lines": [1, 2], "ceilings": nested(CEILING)} for name in processors},
    }
    if fallback:
        hosted["fallback"] = {"lines": [1, 2, 3], "ceilings": nested(FALLBACK_CEILING)}
    return {"schema": 1, "machines": {"hosted": hosted}}


def make_report(machine="hosted", processor=CPU, medians=None, commit="0123456789abcdef0123456789abcdef01234567"):
    medians = {**MEDIAN, **(medians or {})}
    scenes = []
    for scene_id, frames in FRAMES.items():
        scene = {"id": scene_id, "failed": False, "error": None, "controls": 10, "frames": frames, "warmup": 30}
        for counter in ("layout", "record", "paint", "present", "frame", "action"):
            scene[counter] = {"median": 1.0, "p10": 0.5, "p90": 1.5}
        for counter in COUNTERS[scene_id]:
            scene[counter]["median"] = medians[(scene_id, counter)]
        scenes.append(scene)
    report = {
        "schema": 1,
        "build": "nativeaot",
        "machine": machine,
        "commit": commit,
        "clientWidth": 960,
        "clientHeight": 640,
        "scale": 1,
        "windows": "Microsoft Windows NT 10.0.26100.0",
        "processorCount": 4,
        "softwareRender": False,
        "scenes": scenes,
    }
    if processor is not None:
        report["processor"] = processor
    return report


def scene_of(report, scene_id):
    return next(scene for scene in report["scenes"] if scene["id"] == scene_id)


class TempDirCase(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.counter = 0

    def write_json(self, value, name=None):
        self.counter += 1
        path = os.path.join(self.temp.name, name or f"file{self.counter}.json")
        with open(path, "w", encoding="utf-8") as f:
            json.dump(value, f)
        return path

    def write_text(self, text, name=None):
        self.counter += 1
        path = os.path.join(self.temp.name, name or f"file{self.counter}.txt")
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        return path


class CheckCase(TempDirCase):
    def check(self, report, budgets=None, budgets_path=None):
        if not isinstance(report, str):
            report = self.write_json(report)
        if budgets_path is None:
            budgets_path = self.write_json(make_budgets() if budgets is None else budgets)
        return subprocess.run(
            [sys.executable, BUDGET, "check", report, "--budgets", budgets_path],
            capture_output=True,
            text=True,
            timeout=60,
        )

    def assert_refused(self, result, label=""):
        self.assertEqual(result.returncode, 2, f"{label}: {result.stdout!r} {result.stderr!r}")
        self.assertEqual(result.stdout, "", label)
        lines = result.stderr.splitlines()
        self.assertEqual(len(lines), 1, f"{label}: {result.stderr!r}")
        self.assertRegex(lines[0], r"^budget refused: \S", label)


def counter_line(key, median, ceiling, within, goal, met):
    scene, counter = key
    return (
        f"{scene} {counter} median {median} ceiling {ceiling:.1f} {'within' if within else 'over'}"
        f" goal {goal:.1f} {'met' if met else 'missed'}"
    )


# A1, A2, A3: the committed files.


def read_json_lines():
    with open(RESULTS_FILE, encoding="utf-8") as f:
        return [json.loads(line) for line in f.read().splitlines()]


def is_positive_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and value > 0


def assert_valid_lines(test, lines):
    test.assertIsInstance(lines, list)
    test.assertTrue(lines, "lines is empty")
    test.assertTrue(all(isinstance(n, int) and not isinstance(n, bool) and n > 0 for n in lines), lines)
    test.assertEqual(lines, sorted(set(lines)), "lines are not ascending and distinct")


def assert_valid_values(test, values):
    test.assertEqual(set(values), set(COUNTERS))
    for scene, counters in COUNTERS.items():
        test.assertEqual(set(values[scene]), set(counters), scene)
        for counter in counters:
            test.assertTrue(is_positive_number(values[scene][counter]), f"{scene} {counter}")


def assert_valid_entry(test, entry):
    test.assertEqual(set(entry), {"lines", "ceilings"})
    assert_valid_lines(test, entry["lines"])
    assert_valid_values(test, entry["ceilings"])


def rule(medians):
    return float((Decimal(str(max(medians))) * Decimal("1.2") * 10).to_integral_value(ROUND_CEILING) / 10)


def assert_ceilings_follow_the_rule(test, entry, machine, processor, results_lines, keep):
    expected = {}
    for number in entry["lines"]:
        test.assertLessEqual(number, len(results_lines), f"line {number} does not exist")
        report = results_lines[number - 1]
        try:
            keep.check(report)
        except keep.Refused as error:
            test.fail(f"line {number} does not pass keep.py: {error}")
        test.assertEqual(report["machine"], machine, f"line {number}")
        if processor is not None:
            test.assertEqual(report["processor"], processor, f"line {number}")
        for scene in report["scenes"]:
            for counter in COUNTERS[scene["id"]]:
                expected.setdefault((scene["id"], counter), []).append(scene[counter]["median"])
    for (scene, counter), medians in expected.items():
        test.assertEqual(entry["ceilings"][scene][counter], rule(medians), f"{scene} {counter} from lines {entry['lines']}")


class CommittedBaselineTests(unittest.TestCase):
    def setUp(self):
        with open(BUDGETS_FILE, encoding="utf-8") as f:
            self.budgets = json.load(f)
        self.keep = load_module("keep_under_qa", KEEP)

    def test_a1_budgets_json_holds_the_hosted_set_of_the_spec(self):
        self.assertEqual(set(self.budgets), {"schema", "machines"})
        self.assertEqual(self.budgets["schema"], 1)
        self.assertEqual(list(self.budgets["machines"]), ["hosted"])
        hosted = self.budgets["machines"]["hosted"]
        self.assertEqual(set(hosted), {"goals", "processors", "fallback"})
        assert_valid_values(self, hosted["goals"])
        self.assertEqual(hosted["fallback"]["lines"], list(range(1, 11)))
        assert_valid_entry(self, hosted["fallback"])
        self.assertEqual(
            {name: entry["lines"] for name, entry in hosted["processors"].items()},
            {ZEN4: [1, 2, 6, 10], ZEN5: [3, 5], ZEN3: [4, 7, 8, 9]},
        )
        for entry in hosted["processors"].values():
            assert_valid_entry(self, entry)

    def test_a2_every_ceiling_follows_the_rule_over_its_own_lines(self):
        results = read_json_lines()
        for machine, hosted in self.budgets["machines"].items():
            with self.subTest(set="fallback"):
                assert_ceilings_follow_the_rule(self, hosted["fallback"], machine, None, results, self.keep)
            for processor, entry in hosted["processors"].items():
                with self.subTest(processor=processor):
                    assert_ceilings_follow_the_rule(self, entry, machine, processor, results, self.keep)

    def test_a2_appending_a_line_changes_no_ceiling_and_fails_no_check(self):
        results = read_json_lines()
        extra = copy.deepcopy(results[0])
        extra["commit"] = "f" * 40
        for scene in extra["scenes"]:
            for counter in ("frame", "action"):
                scene[counter]["median"] = 9999.0
        results.append(extra)
        for machine, hosted in self.budgets["machines"].items():
            assert_ceilings_follow_the_rule(self, hosted["fallback"], machine, None, results, self.keep)
            for processor, entry in hosted["processors"].items():
                assert_ceilings_follow_the_rule(self, entry, machine, processor, results, self.keep)

    def test_a3_the_first_ten_lines_are_hosted_lines_of_the_baseline_commit(self):
        results = read_json_lines()
        self.assertGreaterEqual(len(results), 10)
        for number, report in enumerate(results[:10], 1):
            with self.subTest(line=number):
                self.keep.check(report)
                self.assertEqual(report["machine"], "hosted")
                if number >= 2:
                    self.assertTrue(report["commit"].startswith("4066ca4e4"), report["commit"])


# A5 to A9: check.




class CheckOutputTests(CheckCase):
    def expected_lines(self, ceilings, goals_line="goals: met", last="budget: within", first=f"ceilings: {CPU}", medians=None):
        medians = {**MEDIAN, **(medians or {})}
        lines = [first]
        for key in KEYS:
            median = medians[key]
            lines.append(counter_line(key, f"{median:.3f}", ceilings[key], median <= ceilings[key], GOAL[key], median <= GOAL[key]))
        return lines + [goals_line, last]

    def test_a5_a_report_within_every_ceiling_prints_the_lines_of_step_5_and_exits_0(self):
        medians = {key: GOAL[key] - 1.0 for key in KEYS}
        result = self.check(make_report(medians=medians))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stderr, "")
        self.assertEqual(result.stdout.splitlines(), self.expected_lines(CEILING, medians=medians))

    def test_a5_the_report_as_built_prints_each_median_with_three_decimals(self):
        result = self.check(make_report())
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = result.stdout.splitlines()
        self.assertEqual(lines[0], f"ceilings: {CPU}")
        self.assertEqual(lines[1], "cards-50 frame median 75.123 ceiling 100.5 within goal 80.0 met")
        self.assertEqual(lines[2], "cards-50 action median 65.400 ceiling 90.5 within goal 70.0 met")
        self.assertEqual(lines[-2:], ["goals: met", "budget: within"])
        self.assertEqual(len(lines), 11)

    def test_a5_a_median_equal_to_its_ceiling_is_within_and_equal_to_its_goal_is_met(self):
        medians = {("code-edit-10mb", "frame"): CEILING[("code-edit-10mb", "frame")], ("list-scroll", "frame"): GOAL[("list-scroll", "frame")]}
        result = self.check(make_report(medians=medians))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = result.stdout.splitlines()
        self.assertIn("code-edit-10mb frame median 40.500 ceiling 40.5 within goal 30.0 missed", lines)
        self.assertIn("list-scroll frame median 5.000 ceiling 10.5 within goal 5.0 met", lines)
        self.assertEqual(lines[-2:], ["goals: missed 1", "budget: within"])

    def test_a6_a_processor_with_no_set_is_judged_against_the_fallback(self):
        result = self.check(make_report(processor=UNKNOWN_CPU))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = result.stdout.splitlines()
        self.assertEqual(
            lines,
            self.expected_lines(
                FALLBACK_CEILING,
                first=f"ceilings: fallback (no set for {UNKNOWN_CPU})",
                last="budget: within (fallback)",
            ),
        )

    def test_a6_the_fallback_is_used_when_the_machine_has_no_processor_entries(self):
        budgets = make_budgets(processors=())
        result = self.check(make_report(), budgets)
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = result.stdout.splitlines()
        self.assertEqual(lines[0], f"ceilings: fallback (no set for {CPU})")
        self.assertEqual(lines[-1], "budget: within (fallback)")

    def test_a6_a_processor_with_a_set_is_not_judged_against_the_fallback(self):
        result = self.check(make_report(processor=CPU))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertNotIn("fallback", result.stdout)

    def test_a7_one_median_over_its_ceiling_says_over_and_exits_1(self):
        key = ("cards-50", "frame")
        over = CEILING[key] + 0.1
        result = self.check(make_report(medians={key: over}))
        self.assertEqual(result.returncode, 1, result.stderr)
        lines = result.stdout.splitlines()
        self.assertEqual(lines[1], f"cards-50 frame median {over:.3f} ceiling 100.5 over goal 80.0 missed")
        self.assertEqual(sum(" over " in line for line in lines[1:-2]), 1)
        self.assertEqual(lines[-2:], ["goals: missed 1", "budget: over 1"])

    def test_a7_an_action_counter_over_its_ceiling_is_found_too(self):
        key = ("grid-sort-100k", "action")
        result = self.check(make_report(medians={key: 61.0}))
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("grid-sort-100k action median 61.000 ceiling 60.5 over goal 50.0 missed", result.stdout.splitlines())
        self.assertEqual(result.stdout.splitlines()[-1], "budget: over 1")

    def test_a7_two_counters_over_count_two_and_the_fallback_suffix_follows(self):
        medians = {("cards-50", "frame"): 300.0, ("animation", "frame"): 100.0}
        result = self.check(make_report(processor=UNKNOWN_CPU, medians=medians))
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(result.stdout.splitlines()[-1], "budget: over 2 (fallback)")

    def test_a8_a_median_above_its_goal_but_within_its_ceiling_is_missed_and_exits_0(self):
        key = ("cards-50", "frame")
        result = self.check(make_report(medians={key: 90.0}))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = result.stdout.splitlines()
        self.assertEqual(lines[1], "cards-50 frame median 90.000 ceiling 100.5 within goal 80.0 missed")
        self.assertEqual(lines[-2:], ["goals: missed 1", "budget: within"])

    def test_a8_several_goals_missed_are_counted_and_the_code_stays_0(self):
        medians = {("cards-50", "frame"): 90.0, ("list-scroll", "frame"): 6.0, ("grid-sort-100k", "action"): 55.0}
        result = self.check(make_report(medians=medians))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout.splitlines()[-2:], ["goals: missed 3", "budget: within"])


class CheckRefusalTests(CheckCase):
    def test_a9_the_control_report_and_budgets_are_accepted(self):
        result = self.check(make_report())
        self.assertEqual(result.returncode, 0, result.stderr)

    def refused(self, label, report=None, budgets=None, budgets_path=None):
        report = make_report() if report is None else report
        result = self.check(report, budgets, budgets_path)
        self.assert_refused(result, label)

    def test_a9_a_report_keep_would_refuse_is_refused(self):
        cases = {}
        jit = make_report()
        jit["build"] = "jit"
        cases["jit"] = jit
        frames3 = make_report()
        for scene in frames3["scenes"]:
            scene["frames"] = 3
        cases["--frames 3"] = frames3
        one_scene_frames = make_report()
        scene_of(one_scene_frames, "animation")["frames"] = 3
        cases["one scene with 3 frames"] = one_scene_frames
        for scene_id in FRAMES:
            missing = make_report()
            missing["scenes"] = [scene for scene in missing["scenes"] if scene["id"] != scene_id]
            cases[f"missing scene {scene_id}"] = missing
            failed = make_report()
            scene_of(failed, scene_id).update({"failed": True, "error": "boom"})
            cases[f"failed scene {scene_id}"] = failed
        for label, report in cases.items():
            with self.subTest(label):
                self.refused(label, report)

    def test_a9_a_report_from_a_machine_with_no_set_is_refused(self):
        self.refused("machine without a set", make_report(machine="elsewhere"))

    def test_a9_a_report_whose_processor_has_no_set_is_refused_when_the_machine_has_no_fallback(self):
        budgets = make_budgets(fallback=False)
        result = self.check(make_report(processor=CPU), budgets)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.refused("no fallback", make_report(processor=UNKNOWN_CPU), budgets)

    def test_a9_a_report_with_no_processor_or_a_blank_one_is_refused(self):
        self.refused("no processor field", make_report(processor=None))
        self.refused("empty processor", make_report(processor=""))
        self.refused("blank processor", make_report(processor="   "))
        self.refused("processor is not a string", make_report(processor=7))

    def test_a9_a_report_whose_budgeted_median_is_missing_or_not_a_number_is_refused(self):
        def broken(scene_id, counter, how):
            report = make_report()
            scene = scene_of(report, scene_id)
            if how == "no counter":
                del scene[counter]
            elif how == "no median":
                del scene[counter]["median"]
            else:
                scene[counter]["median"] = how
            return report

        for scene_id, counter in KEYS:
            for how in ("no counter", "no median", None, "6.0", [], {}):
                with self.subTest(scene=scene_id, counter=counter, how=how):
                    self.refused(f"{scene_id} {counter} {how}", broken(scene_id, counter, how))

    def test_a9_a_negative_budgeted_median_is_refused(self):
        report = make_report(medians={("cards-50", "frame"): -1.0})
        self.refused("negative median", report)

    def test_a9_an_unreadable_report_or_budgets_file_is_refused(self):
        missing = os.path.join(self.temp.name, "absent.json")
        self.refused("report absent", missing)
        self.refused("report not json", self.write_text("not json {"))
        self.refused("budgets absent", budgets_path=missing)
        self.refused("budgets is a directory", budgets_path=self.temp.name)
        self.refused("budgets not json", budgets_path=self.write_text("not json {"))
        self.refused("budgets empty", budgets_path=self.write_text(""))
        self.refused("budgets is a list", budgets_path=self.write_json([]))

    def test_a9_a_budgets_file_of_another_schema_is_refused(self):
        for schema in (2, 0, "1", None):
            budgets = make_budgets()
            budgets["schema"] = schema
            with self.subTest(schema=schema):
                self.refused(f"schema {schema!r}", budgets=budgets)
        no_schema = make_budgets()
        del no_schema["schema"]
        self.refused("no schema", budgets=no_schema)

    def invalid_sets(self):
        """Yield (label, budgets) pairs, each holding one invalid set, in every place a set can be broken."""

        def places(budgets):
            hosted = budgets["machines"]["hosted"]
            yield "goals", hosted["goals"], hosted
            yield "processor ceilings", hosted["processors"][CPU]["ceilings"], hosted["processors"][CPU]
            yield "fallback ceilings", hosted["fallback"]["ceilings"], hosted["fallback"]

        def variants():
            for scene_id in COUNTERS:
                yield f"missing scene {scene_id}", lambda values, s=scene_id: values.pop(s)
            for scene_id, counter in KEYS:
                yield f"missing counter {scene_id}.{counter}", lambda values, s=scene_id, c=counter: values[s].pop(c)
            yield "added counter list-scroll.action", lambda values: values["list-scroll"].update(action=5.0)
            yield "added counter cards-50.layout", lambda values: values["cards-50"].update(layout=1.0)
            yield "added scene", lambda values: values.update({"bogus-scene": {"frame": 1.0}})
            for bad in (0, -1.0, "5", None, True, False, [], {}):
                yield f"value {bad!r}", lambda values, b=bad: values["cards-50"].update(frame=b)
                yield f"action value {bad!r}", lambda values, b=bad: values["grid-sort-100k"].update(action=b)

        for place, _, _ in places(make_budgets()):
            for label, mutate in variants():
                budgets = make_budgets(processors=(CPU, "Other CPU"))
                for name, values, _ in places(budgets):
                    if name == place:
                        mutate(values)
                yield f"{place}: {label}", budgets

        for scope, locator in (
            ("top level", lambda b: b),
            ("machines", lambda b: b["machines"]),
            ("machine set", lambda b: b["machines"]["hosted"]),
            ("processor entry", lambda b: b["machines"]["hosted"]["processors"][CPU]),
            ("unused processor entry", lambda b: b["machines"]["hosted"]["processors"]["Other CPU"]),
            ("fallback", lambda b: b["machines"]["hosted"]["fallback"]),
        ):
            budgets = make_budgets(processors=(CPU, "Other CPU"))
            locator(budgets)["unknown"] = 1
            yield f"unknown key at {scope}", budgets

    def test_a9_a_set_that_is_invalid_in_any_way_is_refused(self):
        count = 0
        for label, budgets in self.invalid_sets():
            count += 1
            with self.subTest(label):
                self.refused(label, budgets=budgets)
        self.assertGreater(count, 100)

    def test_a9_an_unused_processor_entry_that_is_invalid_is_refused(self):
        budgets = make_budgets(processors=(CPU, "Other CPU"))
        del budgets["machines"]["hosted"]["processors"]["Other CPU"]["ceilings"]["animation"]
        self.refused("unused processor entry", budgets=budgets)

    def test_a9_every_machines_set_is_validated_not_only_the_reports(self):
        budgets = make_budgets()
        other = copy.deepcopy(budgets["machines"]["hosted"])
        del other["goals"]["animation"]
        budgets["machines"]["other"] = other
        self.refused("invalid set of another machine", budgets=budgets)
        valid = make_budgets()
        valid["machines"]["other"] = copy.deepcopy(valid["machines"]["hosted"])
        result = self.check(make_report(), valid)
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_a9_bad_usage_exits_2_with_nothing_on_standard_output(self):
        for args in ([], ["check"], ["bogus"], ["propose"]):
            with self.subTest(args=args):
                result = subprocess.run([sys.executable, BUDGET, *args], capture_output=True, text=True, timeout=60)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertEqual(result.stdout, "")


# A10, A15: propose.

PROPOSE_ORDER = KEYS
A_LINES = (
    (10.0, 10.01, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0),
    (9.0, 9.5, 1.5, 2.5, 3.5, 4.0, 5.5, 6.0),
    (8.6, 3.0, 0.5, 1.0, 3.0, 4.5, 5.0, 6.5),
)
B_LINE = (50.0, 1.0, 3.0, 1.0, 1.0, 1.0, 1.0, 1.0)
C_LINES = ((0.7,) * 8, (8.6,) + (0.7,) * 7)
A_CEILINGS = (12.0, 12.1, 1.8, 3.0, 4.2, 5.4, 6.6, 7.8)
C_CEILINGS = (10.4, 0.9, 0.9, 0.9, 0.9, 0.9, 0.9, 0.9)
FALLBACK_CEILINGS = (60.0, 12.1, 3.6, 3.0, 4.2, 5.4, 6.6, 7.8)


def report_line(machine, processor, values, **changes):
    report = make_report(machine=machine, processor=processor, medians=dict(zip(PROPOSE_ORDER, values)))
    for name, value in changes.items():
        if name == "build":
            report["build"] = value
        elif name == "scenes_frames":
            for scene in report["scenes"]:
                scene["frames"] = value
        elif name == "drop_action":
            del scene_of(report, "cards-50")["action"]["median"]
    return json.dumps(report, separators=(",", ":"))


class ProposeCase(TempDirCase):
    def propose(self, results_path, *args, machine="m1"):
        return subprocess.run(
            [sys.executable, BUDGET, "propose", results_path, "--machine", machine, *args],
            capture_output=True,
            text=True,
            timeout=60,
        )

    def ceilings_of(self, entry):
        return tuple(entry["ceilings"][scene][counter] for scene, counter in PROPOSE_ORDER)


class ProposeTests(ProposeCase):
    def results(self):
        lines = [
            report_line("m1", ZEN4, A_LINES[0]),  # 1
            report_line("m1", ZEN4, A_LINES[1]),  # 2
            report_line("m1", ZEN5, B_LINE),  # 3
            report_line("m2", ZEN4, (999.0,) * 8),  # 4: another machine
            "this is not json",  # 5
            report_line("m1", ZEN4, (999.0,) * 8, build="jit"),  # 6
            report_line("m1", "", (999.0,) * 8),  # 7: blank processor
            report_line("m1", ZEN4, (999.0,) * 8, drop_action=True),  # 8: median missing
            report_line("m1", ZEN4, A_LINES[2]),  # 9
            report_line("m1", ZEN4, (999.0,) * 8, scenes_frames=3),  # 10: partial run
            report_line("m1", ZEN3, C_LINES[0]),  # 11
            report_line("m1", ZEN3, C_LINES[1]),  # 12
            report_line("m1", ZEN4, (999.0,) * 8, scenes_frames=7),  # 13
        ]
        return self.write_text("\n".join(lines) + "\n", "results.jsonl")

    def test_a10_propose_prints_processors_and_fallback_from_the_lines_of_its_machine(self):
        result = self.propose(self.results())
        self.assertEqual(result.returncode, 0, result.stderr)
        proposal = json.loads(result.stdout)
        self.assertEqual(set(proposal), {"processors", "fallback"})
        self.assertEqual(set(proposal["processors"]), {ZEN4, ZEN3})
        self.assertEqual(proposal["processors"][ZEN4]["lines"], [1, 2, 9])
        self.assertEqual(proposal["processors"][ZEN3]["lines"], [11, 12])
        self.assertEqual(proposal["fallback"]["lines"], [1, 2, 3, 9, 11, 12])
        for entry in (proposal["fallback"], *proposal["processors"].values()):
            self.assertEqual(set(entry), {"lines", "ceilings"})
            assert_valid_values(self, entry["ceilings"])

    def test_a10_each_ceiling_is_the_highest_median_times_1_2_rounded_up_to_0_1(self):
        proposal = json.loads(self.propose(self.results()).stdout)
        self.assertEqual(self.ceilings_of(proposal["processors"][ZEN4]), A_CEILINGS)
        self.assertEqual(self.ceilings_of(proposal["processors"][ZEN3]), C_CEILINGS)
        self.assertEqual(self.ceilings_of(proposal["fallback"]), FALLBACK_CEILINGS)

    def test_a10_a_median_of_10_0_gives_12_0_and_one_of_10_01_gives_12_1(self):
        proposal = json.loads(self.propose(self.results()).stdout)
        entry = proposal["processors"][ZEN4]
        self.assertEqual(entry["ceilings"]["cards-50"]["frame"], 12.0)
        self.assertEqual(entry["ceilings"]["cards-50"]["action"], 12.1)

    def test_a10_a_processor_with_one_line_gets_no_entry_but_counts_in_the_fallback(self):
        proposal = json.loads(self.propose(self.results()).stdout)
        self.assertNotIn(ZEN5, proposal["processors"])
        self.assertIn(3, proposal["fallback"]["lines"])
        self.assertEqual(proposal["fallback"]["ceilings"]["cards-50"]["frame"], 60.0)

    def test_a10_every_skipped_line_is_reported_on_standard_error(self):
        result = self.propose(self.results())
        skipped = {}
        for line in result.stderr.splitlines():
            match = re.fullmatch(r"skipped line (\d+): (\S.*)", line)
            self.assertIsNotNone(match, f"unexpected stderr line {line!r}")
            skipped[int(match.group(1))] = match.group(2)
        self.assertTrue({5, 6, 7, 8, 10, 13} <= set(skipped), skipped)
        self.assertEqual({1, 2, 3, 9, 11, 12} & set(skipped), set())
        self.assertEqual(result.stdout.count("skipped"), 0)

    def test_a10_another_machines_lines_are_not_used(self):
        proposal = json.loads(self.propose(self.results(), machine="m2").stdout)
        self.assertEqual(proposal["fallback"]["lines"], [4])
        self.assertEqual(proposal["processors"], {})
        self.assertEqual(proposal["fallback"]["ceilings"]["cards-50"]["frame"], 1198.8)

    def test_a10_propose_exits_2_when_no_line_is_left(self):
        results = self.results()
        for label, path, machine in (
            ("no line for the machine", results, "nobody"),
            (
                "every line skipped",
                self.write_text(report_line("m1", ZEN4, (1.0,) * 8, build="jit") + "\nnot json\n"),
                "m1",
            ),
            ("empty file", self.write_text(""), "m1"),
            ("file absent", os.path.join(self.temp.name, "absent.jsonl"), "m1"),
        ):
            with self.subTest(label):
                result = self.propose(path, machine=machine)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                self.assertNotEqual(result.stderr.strip(), "")

    def test_a10_propose_without_the_machine_is_bad_usage(self):
        result = subprocess.run(
            [sys.executable, BUDGET, "propose", self.results()], capture_output=True, text=True, timeout=60
        )
        self.assertEqual(result.returncode, 2)


class ProposeFromLineTests(ProposeCase):
    def results(self):
        lines = []
        for number in range(1, 11):
            values = [1.0 + 0.5 * number] * 8
            if number == 2:
                values[0] = 100.0
            lines.append(report_line("m1", ZEN4, tuple(values)))
        lines.append(report_line("m2", ZEN3, (2.0,) * 8))
        lines.append(report_line("m2", ZEN3, (3.0,) * 8))
        return self.write_text("\n".join(lines) + "\n", "results.jsonl")

    def test_a15_without_the_option_every_line_is_read(self):
        proposal = json.loads(self.propose(self.results()).stdout)
        self.assertEqual(proposal["fallback"]["lines"], list(range(1, 11)))
        self.assertEqual(proposal["processors"][ZEN4]["lines"], list(range(1, 11)))
        self.assertEqual(proposal["fallback"]["ceilings"]["cards-50"]["frame"], 120.0)

    def test_a15_from_line_3_reads_lines_3_to_10_and_keeps_the_files_numbers(self):
        result = self.propose(self.results(), "--from-line", "3")
        self.assertEqual(result.returncode, 0, result.stderr)
        proposal = json.loads(result.stdout)
        self.assertEqual(proposal["fallback"]["lines"], [3, 4, 5, 6, 7, 8, 9, 10])
        self.assertEqual(proposal["processors"][ZEN4]["lines"], [3, 4, 5, 6, 7, 8, 9, 10])
        for entry in (proposal["fallback"], proposal["processors"][ZEN4]):
            self.assertEqual(self.ceilings_of(entry), (7.2,) * 8)

    def test_a15_from_line_10_reads_one_line_so_no_processor_has_an_entry(self):
        result = self.propose(self.results(), "--from-line", "10")
        self.assertEqual(result.returncode, 0, result.stderr)
        proposal = json.loads(result.stdout)
        self.assertEqual(proposal["fallback"]["lines"], [10])
        self.assertEqual(proposal["processors"], {})

    def test_a15_the_numbers_stay_the_files_for_a_machine_whose_lines_come_later(self):
        result = self.propose(self.results(), "--from-line", "11", machine="m2")
        self.assertEqual(result.returncode, 0, result.stderr)
        proposal = json.loads(result.stdout)
        self.assertEqual(proposal["fallback"]["lines"], [11, 12])
        self.assertEqual(proposal["processors"][ZEN3]["lines"], [11, 12])
        self.assertEqual(self.ceilings_of(proposal["fallback"]), (3.6,) * 8)

    def test_a15_a_from_line_below_1_or_past_the_machines_last_line_exits_2(self):
        results = self.results()
        for value in ("0", "-1", "11", "12", "13", "99", "x", "1.5", ""):
            with self.subTest(value=value):
                result = self.propose(results, "--from-line", value)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
        past = self.propose(results, "--from-line", "11")
        self.assertEqual(past.returncode, 2)
        self.assertEqual(self.propose(results, "--from-line", "12", machine="m2").returncode, 0)
        self.assertEqual(self.propose(results, "--from-line", "13", machine="m2").returncode, 2)


# A11: the catalog.


class BudgetedCatalogTests(unittest.TestCase):
    def test_a11_budgeted_names_the_scene_ids_of_the_catalog(self):
        with open(CATALOG, encoding="utf-8") as f:
            catalog = re.findall(r'new SceneDefinition\("([a-z0-9-]+)", (\d+),', f.read())
        catalog_ids = [scene_id for scene_id, _ in catalog]
        self.assertTrue(catalog_ids)
        budget = load_module("budget_under_qa", BUDGET)
        budgeted = budget.BUDGETED
        ids = list(budgeted) if isinstance(budgeted, dict) else [entry[0] for entry in budgeted]
        self.assertEqual(sorted(ids), sorted(catalog_ids))
        self.assertEqual(len(ids), len(set(ids)))
        self.assertEqual(ids, catalog_ids, "BUDGETED is not in the catalog's order")


# A12: tools/scenes.sh.


class ScriptCase(TempDirCase):
    def setUp(self):
        super().setUp()
        self.log = os.path.join(self.temp.name, "dotnet.log")
        stubs = os.path.join(self.temp.name, "bin")
        os.mkdir(stubs)
        stub = os.path.join(stubs, "dotnet")
        with open(stub, "w", encoding="utf-8", newline="\n") as f:
            f.write('#!/bin/sh\necho "$@" >>"$DOTNET_LOG"\n')
        os.chmod(stub, os.stat(stub).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
        self.kept = os.path.join(self.temp.name, "kept.jsonl")
        self.env = {key: value for key, value in os.environ.items() if key != "GITHUB_ACTIONS"}
        self.env.update(
            PATH=stubs + os.pathsep + os.environ["PATH"], DOTNET_LOG=self.log, DARKRAISE_SCENES_RESULTS=self.kept
        )
        self.env.pop("DARKRAISE_SCENES_BUDGETS", None)

    def run_script(self, *args, budgets=None):
        env = dict(self.env)
        if budgets is not None:
            env["DARKRAISE_SCENES_BUDGETS"] = budgets
        return subprocess.run(["bash", SCRIPT, *args], env=env, capture_output=True, text=True, timeout=120)

    def assert_nothing_built_or_kept(self, label=""):
        self.assertFalse(os.path.exists(self.log), f"{label}: dotnet was called")
        self.assertFalse(os.path.exists(self.kept), f"{label}: a report was kept")


@unittest.skipIf(os.name == "nt", "the statement is about the script on Linux")
class ScriptBudgetTests(ScriptCase):
    def test_a12_budget_from_a_report_within_the_ceilings_exits_0_and_builds_nothing(self):
        budgets = self.write_json(make_budgets())
        result = self.run_script("--budget", "--from", self.write_json(make_report()), budgets=budgets)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout.splitlines()[0], f"ceilings: {CPU}")
        self.assertEqual(result.stdout.splitlines()[-1], "budget: within")
        self.assert_nothing_built_or_kept()

    def test_a12_budget_from_exits_with_the_checks_code_over_ceiling_1_refused_2(self):
        budgets = self.write_json(make_budgets())
        over = self.write_json(make_report(medians={("cards-50", "frame"): 500.0}))
        result = self.run_script("--budget", "--from", over, budgets=budgets)
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(result.stdout.splitlines()[-1], "budget: over 1")
        jit = make_report()
        jit["build"] = "jit"
        for label, report in (
            ("jit report", self.write_json(jit)),
            ("absent report", os.path.join(self.temp.name, "absent.json")),
        ):
            with self.subTest(label):
                refused = self.run_script("--budget", "--from", report, budgets=budgets)
                self.assertEqual(refused.returncode, 2, refused.stdout + refused.stderr)
                self.assertEqual(refused.stdout, "")
                self.assertIn("budget refused:", refused.stderr)
        absent_budgets = self.run_script(
            "--budget", "--from", self.write_json(make_report()), budgets=os.path.join(self.temp.name, "none.json")
        )
        self.assertEqual(absent_budgets.returncode, 2)
        self.assert_nothing_built_or_kept()

    def test_a12_the_script_reads_the_file_the_environment_names_in_place_of_the_committed_one(self):
        report = self.write_json(make_report(medians={key: 1.0 for key in KEYS}))
        committed = self.run_script("--budget", "--from", report)
        self.assertEqual(committed.returncode, 0, committed.stderr)
        self.assertEqual(committed.stdout.splitlines()[0], f"ceilings: fallback (no set for {CPU})")
        tight = make_budgets()
        tight["machines"]["hosted"]["processors"][CPU]["ceilings"]["cards-50"]["frame"] = 0.5
        named = self.run_script("--budget", "--from", report, budgets=self.write_json(tight))
        self.assertEqual(named.returncode, 1, named.stderr)
        self.assertEqual(named.stdout.splitlines()[0], f"ceilings: {CPU}")
        self.assert_nothing_built_or_kept()

    def test_a12_from_without_keep_or_budget_exits_2(self):
        for args in (["--from", self.write_json(make_report())], ["--from", self.write_json(make_report()), "--machine", "hosted"]):
            with self.subTest(args=args):
                result = self.run_script(*args)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertNotEqual(result.stderr.strip(), "")
                self.assert_nothing_built_or_kept()

    def test_a12_keep_with_budget_exits_2_and_keeps_nothing(self):
        report = self.write_json(make_report())
        budgets = self.write_json(make_budgets())
        for args in (
            ["--keep", "--budget", "--from", report],
            ["--budget", "--keep", "--from", report],
            ["--keep", "--budget", "--machine", "hosted"],
            ["--keep", "--budget"],
        ):
            with self.subTest(args=args):
                result = self.run_script(*args, budgets=budgets)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                self.assertEqual(result.stdout, "")
                self.assert_nothing_built_or_kept()

    def test_a12_budget_without_from_exits_2_before_any_build_with_jit_frames_or_scene_ids(self):
        budgets = self.write_json(make_budgets())
        for args in (
            ["--budget", "--jit", "--machine", "m"],
            ["--budget", "--frames", "3", "--machine", "m"],
            ["--budget", "cards-50", "--machine", "m"],
            ["--budget", "cards-50,list-scroll", "--machine", "m"],
            ["--budget", "--jit", "--frames", "3", "cards-50", "--machine", "m"],
            ["--budget", "--machine", "m"],
            ["--budget"],
        ):
            with self.subTest(args=args):
                result = self.run_script(*args, budgets=budgets)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                self.assertNotEqual(result.stderr.strip(), "")
                self.assert_nothing_built_or_kept()

    def test_a12_the_script_still_parses_and_stays_executable(self):
        parsed = subprocess.run(["bash", "-n", SCRIPT], capture_output=True, text=True, timeout=60)
        self.assertEqual(parsed.returncode, 0, parsed.stderr)
        listed = subprocess.run(["git", "ls-files", "-s", "tools/scenes.sh"], cwd=ROOT, capture_output=True, text=True, timeout=60)
        self.assertTrue(listed.stdout.startswith("100755 "), listed.stdout)


if __name__ == "__main__":
    unittest.main()
