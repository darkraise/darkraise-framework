import json
import os
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from test_scenes import report, scene_of  # noqa: E402  (helpers only)

ROOT = os.path.dirname(os.path.dirname(HERE))
SCENES_DIR = os.path.join(ROOT, "tools", "scenes")
SUMMARY = os.path.join(SCENES_DIR, "summary.py")
BUDGET = os.path.join(SCENES_DIR, "budget.py")
COMMITTED_BUDGETS = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "budgets.json")
PROCESSOR = "AMD64 Family 25 Model 17 Stepping 1, AuthenticAMD"
USAGE = "usage: summary.py <report.json> [--budgets FILE] [--report-only]"
REPORT_ONLY = "report only: a push run does not enforce the ceilings"
TABLE_HEADER = "| Scene | Frames | Layout | Record | Paint | Present | Frame | Action |"
TABLE_SEPARATOR = "|---|---|---|---|---|---|---|---|"
COUNTERS = ("layout", "record", "paint", "present", "frame", "action")


def cell(summary):
    return f"{summary['median']:.3f} ({summary['p10']:.3f} to {summary['p90']:.3f})"


def hosted_report():
    document = report()
    document["processor"] = PROCESSOR
    return document


class SummaryTestCase(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.summary_file = os.path.join(self.temp.name, "step-summary.md")

    def write(self, name, document):
        path = os.path.join(self.temp.name, name)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            if isinstance(document, str):
                f.write(document)
            else:
                json.dump(document, f, indent=2)
        return path

    def budgets(self, ceiling=100.0, processor=PROCESSOR):
        with open(COMMITTED_BUDGETS, encoding="utf-8") as f:
            document = json.load(f)
        ceilings = document["machines"]["hosted"]["processors"][processor]["ceilings"]
        for counters in ceilings.values():
            for counter in counters:
                counters[counter] = ceiling
        return self.write("budgets.json", document)

    def run_summary(self, *args, command=None, env=None):
        if os.path.exists(self.summary_file):
            os.remove(self.summary_file)
        environment = dict(os.environ if env is None else env, GITHUB_STEP_SUMMARY=self.summary_file)
        return subprocess.run(
            command or [sys.executable, SUMMARY, *args],
            env=environment,
            capture_output=True,
            text=True,
            encoding="utf-8",
            timeout=60,
        )

    def summary_text(self):
        with open(self.summary_file, encoding="utf-8", newline="") as f:
            return f.read()

    def assert_written(self, result, code=0):
        self.assertEqual(result.returncode, code, result.stderr)
        self.assertNotIn("Traceback", result.stderr)
        self.assertEqual(result.stdout, self.summary_text())

    def budget_part(self, text, report_only=False):
        lines = text.split("\n")
        start = lines.index("### Scene budgets") + 2
        end = len(lines) - 1
        if report_only:
            end -= 2
        return lines[start:end]

    def budget_check(self, report_path, budgets_path):
        return subprocess.run(
            [sys.executable, BUDGET, "check", report_path, "--budgets", budgets_path],
            capture_output=True,
            text=True,
            timeout=60,
        )


class ScenesSummaryTests(SummaryTestCase):
    def test_a_whole_report_renders_the_header_table_and_budget_block(self):
        document = hosted_report()
        report_path = self.write("report.json", document)
        budgets_path = self.budgets()

        result = self.run_summary(report_path, "--budgets", budgets_path)

        self.assert_written(result)
        text = result.stdout
        self.assertTrue(text.startswith("### Fixed scenes\n\n"), text)
        self.assertTrue(text.endswith("```\n"), text)
        lines = text.split("\n")
        self.assertEqual(
            lines[2],
            "commit `0123456789abcdef0123456789abcdef01234567`, machine `hosted`, build `nativeaot`,"
            f" processor `{PROCESSOR}`, 4 processors, `10.0.26100`, software render false, scale 1",
        )
        self.assertEqual(lines[3], "")
        self.assertEqual(lines[4], TABLE_HEADER)
        self.assertEqual(lines[5], TABLE_SEPARATOR)
        rows = lines[6:11]
        for row, scene in zip(rows, document["scenes"]):
            cells = " | ".join(cell(scene[counter]) for counter in COUNTERS)
            self.assertEqual(row, f"| {scene['id']} | {scene['frames']} | {cells} |")
        self.assertTrue(rows[0].startswith("| cards-50 | 200 | 2.000 (1.800 to 2.200) | "), rows[0])
        self.assertEqual(lines[11:14], ["", "### Scene budgets", ""])
        check = self.budget_check(report_path, budgets_path)
        self.assertEqual(check.returncode, 0, check.stderr)
        self.assertEqual(self.budget_part(text), ["```", *check.stdout.rstrip("\n").split("\n"), "```"])

    def test_over_a_ceiling_still_exits_zero(self):
        document = hosted_report()
        scene_of(document, "list-scroll")["frame"]["median"] = 150.0
        report_path = self.write("report.json", document)

        result = self.run_summary(report_path, "--budgets", self.budgets())

        self.assert_written(result)
        part = self.budget_part(result.stdout)
        self.assertEqual(part[0], "```")
        self.assertEqual(part[-1], "```")
        self.assertEqual(part[-2], "budget: over 1")

    def test_a_report_check_refuses_is_not_judged(self):
        def three_frames(document):
            scene_of(document, "animation")["frames"] = 3

        def jit(document):
            document["build"] = "jit"

        def failed(document):
            scene = scene_of(document, "cards-50")
            scene["failed"] = True
            scene["error"] = "window\r\nlost | twice"

        budgets_path = self.budgets()
        for name, edit in (("frames 3", three_frames), ("jit", jit), ("failed scene", failed)):
            with self.subTest(name):
                document = hosted_report()
                edit(document)
                report_path = self.write("report.json", document)

                result = self.run_summary(report_path, "--budgets", budgets_path)

                self.assert_written(result)
                part = self.budget_part(result.stdout)
                self.assertEqual(len(part), 1, part)
                self.assertTrue(part[0].startswith("not judged: "), part)
                if name == "jit":
                    check = self.budget_check(report_path, budgets_path)
                    self.assertEqual(check.returncode, 2)
                    self.assertTrue(check.stderr.startswith("budget refused: "), check.stderr)
                    self.assertEqual(part[0], "not judged: " + check.stderr.strip()[len("budget refused: ") :])
                    self.assertIn("only a NativeAOT build is kept", part[0])
                if name == "failed scene":
                    self.assertIn("| cards-50 | 200 | failed: window lost \\| twice |  |  |  |  |  |", result.stdout.split("\n"))
                    self.assertEqual(part[0], "not judged: scene cards-50 failed: window lost | twice")

    def test_missing_values_read_unknown(self):
        document = hosted_report()
        del document["processor"]
        del document["scale"]
        scene_of(document, "list-scroll")["paint"] = None
        result = self.run_summary(self.write("report.json", document), "--budgets", self.budgets())

        self.assert_written(result)
        lines = result.stdout.split("\n")
        self.assertIn(" processor `unknown`, ", lines[2])
        self.assertTrue(lines[2].endswith(", scale unknown"), lines[2])
        row = next(line for line in lines if line.startswith("| list-scroll |"))
        self.assertEqual(row.split(" | ")[4], "unknown")

        odd = hosted_report()
        odd["scenes"] = [1, {"frames": 3}]
        result = self.run_summary(self.write("report.json", odd), "--budgets", self.budgets())

        self.assert_written(result)
        lines = result.stdout.split("\n")
        self.assertEqual(lines[6], "| unknown | unknown | unknown | unknown | unknown | unknown | unknown | unknown |")
        self.assertTrue(lines[7].startswith("| unknown | 3 | "), lines[7])

    def test_an_unexpected_judging_error_is_not_judged(self):
        wrapper = self.write(
            "wrapper.py",
            "import sys\n"
            f"sys.path.insert(0, {SCENES_DIR!r})\n"
            "import budget\n"
            "def judge(report_path, budgets_path):\n"
            "    raise RuntimeError('boom')\n"
            "budget.judge = judge\n"
            "import summary\n"
            "sys.exit(summary.main(sys.argv[1:]))\n",
        )
        report_path = self.write("report.json", hosted_report())

        result = self.run_summary(command=[sys.executable, wrapper, report_path, "--budgets", self.budgets()])

        self.assert_written(result)
        self.assertEqual(self.budget_part(result.stdout), ["not judged: RuntimeError: boom"])

    def test_no_report(self):
        missing = os.path.join(self.temp.name, "missing.json")
        not_json = self.write("not-json.json", "{not json")
        array = self.write("array.json", "[]")
        no_scenes = self.write("no-scenes.json", {"schema": 1})
        cases = (
            (missing, lambda reason: reason.startswith(f"cannot read {missing}: ")),
            (not_json, lambda reason: reason.startswith(f"{not_json} is not JSON: ")),
            (array, lambda reason: reason == f"{array} holds no scenes list"),
            (no_scenes, lambda reason: reason == f"{no_scenes} holds no scenes list"),
        )
        for path, expected in cases:
            for options in ((), ("--report-only",)):
                with self.subTest(path=os.path.basename(path), options=options):
                    result = self.run_summary(path, *options)

                    self.assert_written(result)
                    prefix = "### Fixed scenes\n\nno report: "
                    self.assertTrue(result.stdout.startswith(prefix), result.stdout)
                    self.assertTrue(result.stdout.endswith("\n"))
                    reason = result.stdout[len(prefix) : -1]
                    self.assertNotIn("\n", reason)
                    self.assertTrue(expected(reason), reason)
                    self.assertNotIn("### Scene budgets", result.stdout)
                    self.assertNotIn("report only:", result.stdout)

    def test_report_only_follows_the_budget_part(self):
        jit = hosted_report()
        jit["build"] = "jit"
        budgets_path = self.budgets()
        for name, document in (("whole", hosted_report()), ("jit", jit)):
            with self.subTest(name):
                report_path = self.write("report.json", document)

                result = self.run_summary(report_path, "--budgets", budgets_path, "--report-only")

                self.assert_written(result)
                self.assertTrue(result.stdout.endswith(f"\n\n{REPORT_ONLY}\n"), result.stdout)
                part = self.budget_part(result.stdout, report_only=True)
                self.assertTrue(part[-1] == "```" or part[0].startswith("not judged: "), part)

                result = self.run_summary(report_path, "--budgets", budgets_path)

                self.assert_written(result)
                self.assertNotIn("report only:", result.stdout)

    def test_bad_usage_exits_two(self):
        report_path = self.write("report.json", hosted_report())
        for args in ((), (report_path, "--budgets"), (report_path, "--unknown"), (report_path, report_path)):
            with self.subTest(args=args):
                result = self.run_summary(*args)

                self.assertEqual(result.returncode, 2)
                self.assertEqual(result.stdout, "")
                self.assertEqual(result.stderr.strip(), USAGE)

    def test_standard_output_is_utf8(self):
        document = hosted_report()
        document["processor"] = "AMD Ryzen™"
        report_path = self.write("report.json", document)
        env = {key: value for key, value in os.environ.items() if key != "PYTHONIOENCODING"}
        env.update(PYTHONUTF8="0", LC_ALL="C", GITHUB_STEP_SUMMARY=self.summary_file)

        result = subprocess.run(
            [sys.executable, SUMMARY, report_path, "--budgets", self.budgets()],
            env=env,
            capture_output=True,
            timeout=60,
        )

        self.assertEqual(result.returncode, 0, result.stderr)
        text = result.stdout.decode("utf-8")
        self.assertIn("Ryzen™", text)
        self.assertIn("Ryzen™".encode("utf-8"), result.stdout)


if __name__ == "__main__":
    unittest.main()
