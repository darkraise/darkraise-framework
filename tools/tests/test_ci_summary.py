import os
import shutil
import subprocess
import sys
import tempfile
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(TOOLS, "ci-summary.py")
FIXTURES = os.path.join(TOOLS, "tests", "fixtures", "trx")


class CiSummaryTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)
        self.summary = os.path.join(self.dir, "summary.md")

    def suite_dir(self, name, fixture=None):
        path = os.path.join(self.dir, name)
        os.makedirs(path)
        if fixture:
            shutil.copy(os.path.join(FIXTURES, fixture), path)
        return path

    def run_script(self, *args):
        env = dict(os.environ)
        env["GITHUB_STEP_SUMMARY"] = self.summary
        env.pop("GITHUB_TOKEN", None)
        result = subprocess.run([sys.executable, SCRIPT, *args], capture_output=True, text=True, env=env)
        text = ""
        if os.path.exists(self.summary):
            with open(self.summary, encoding="utf-8") as f:
                text = f.read()
        return result, text

    def run_both(self):
        return self.run_script(
            "--suite", "core=" + self.suite_dir("core", "passing.trx"),
            "--suite", "editor=" + self.suite_dir("editor", "failing.trx"),
        )

    def test_table_has_one_row_per_suite_in_order(self):
        result, text = self.run_both()
        self.assertEqual(result.returncode, 0, result.stderr)
        core = text.find("| core | 4 | 3 | 0 | 1 | 4 s |")
        editor = text.find("| editor | 3 | 1 | 2 | 0 |")
        self.assertNotEqual(core, -1, text)
        self.assertGreater(editor, core, text)
        self.assertIn("queue time: unknown", text.splitlines())

    def test_failed_tests_are_listed_with_the_first_message_line(self):
        result, text = self.run_both()
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = text.splitlines()
        self.assertIn("#### editor: failed", lines)
        self.assertIn("- `Darkraise.Fixture.FailingTests.Fails_with_two_lines`: Assert.Equal() Failure", lines)
        self.assertTrue(any(line.startswith("- `Darkraise.Fixture.FailingTests.Fails_once`") for line in lines), text)
        self.assertNotIn("Expected: 1", text)
        self.assertNotIn("#### core: failed", text)
        self.assertIn("Darkraise.Fixture.FailingTests.Fails_with_two_lines", result.stdout)
        self.assertIn("Darkraise.Fixture.FailingTests.Fails_once", result.stdout)

    def test_slowest_tests_are_ordered(self):
        result, text = self.run_both()
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = text.splitlines()
        start = lines.index("#### core: slowest")
        bullets = []
        for line in lines[start + 1:]:
            if not line.startswith("- "):
                if bullets:
                    break
                continue
            bullets.append(line)
        self.assertEqual(
            bullets[:3],
            [
                "- `Darkraise.Fixture.PassingTests.Passes_slow` 2.25 s",
                "- `Darkraise.Fixture.PassingTests.Passes_in_a_second` 1.00 s",
                "- `Darkraise.Fixture.PassingTests.Passes_fast` 0.50 s",
            ],
        )

    def test_a_suite_without_trx_reads_no_results_and_exits_zero(self):
        result, text = self.run_script(
            "--suite", "win32ui=" + self.suite_dir("win32ui"),
            "--suite", "editor=" + os.path.join(self.dir, "missing"),
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("| win32ui | no results | | | | |", text.splitlines())
        self.assertIn("| editor | no results | | | | |", text.splitlines())

    def test_a_test_the_run_gave_up_on_counts_as_failed(self):
        result, text = self.run_script("--suite", "core=" + self.suite_dir("core", "outcomes.trx"))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = text.splitlines()
        self.assertIn("| core | 3 | 0 | 2 | 1 | 1 s |", lines)
        self.assertIn("- `Darkraise.Fixture.OutcomeTests.Times_out`: Timeout", lines)
        self.assertIn("- `Darkraise.Fixture.OutcomeTests.Is_aborted`: Aborted", lines)

    def test_a_malformed_trx_does_not_lose_the_other_suites(self):
        broken = self.suite_dir("editor")
        with open(os.path.join(broken, "cut.trx"), "w", encoding="utf-8") as f:
            f.write("<TestRun><Results>")
        result, text = self.run_script("--suite", "core=" + self.suite_dir("core", "passing.trx"), "--suite", "editor=" + broken)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("| core | 4 | 3 | 0 | 1 | 4 s |", text.splitlines())
        self.assertIn("| editor | unreadable | | | | |", text.splitlines())
        self.assertIn("#### editor: unreadable", text.splitlines())

    def test_bad_arguments_exit_two(self):
        result, _ = self.run_script("--suite", "core")
        self.assertEqual(result.returncode, 2, result.stdout)
        # Python exits 2 on a missing script as well, so the usage error must be the script's own.
        self.assertIn("--suite", result.stderr)

    def test_theory_rows_are_named_by_their_display_name(self):
        result, text = self.run_script("--suite", "core=" + self.suite_dir("core", "theory.trx"))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = text.splitlines()
        method = "Darkraise.Imaging.Tests.Develop.SpatialTileRendererTests.TileByTile_EqualsOneBuffer_ForEachPreview"
        self.assertIn(f"- `{method}(preview: Amount, level: 0)`: Assert.Equal() Failure: Collections differ", lines)
        slowest = lines[lines.index("#### core: slowest") + 2 :]
        self.assertTrue(any(line.startswith(f"- `{method}(preview: Amount, level: 0)` ") for line in slowest), text)
        self.assertTrue(any(line.startswith(f"- `{method}(preview: Radius, level: 0)` ") for line in slowest), text)
        self.assertTrue(
            any(line.startswith("- `Darkraise.Imaging.Tests.Develop.SpatialTileRendererTests.Tiles_cover_the_image` ") for line in slowest),
            text,
        )

    def test_reads_the_aot_fixture(self):
        result, text = self.run_script("--suite", "aot=" + self.suite_dir("aot", "aot.trx"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(any(line.startswith("| aot | 3 | 1 | 2 | 0 |") for line in text.splitlines()), text)

    def test_the_native_data_results_file_is_read(self):
        result, text = self.run_script("--suite", "data-aot=" + self.suite_dir("data-aot", "data-aot.trx"))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = text.splitlines()
        self.assertIn("| data-aot | 3 | 1 | 1 | 1 | 7 s |", lines)
        self.assertIn("- `Server_answers_its_opening_exchange(mysql-8.4)`: mysql-8.4: no answer within 5000 ms", lines)
        self.assertIn("- `Server_answers_its_opening_exchange(mysql-8.4)` 5.00 s", lines)
        self.assertNotIn("second line", text)

    def run_same_counts(self, first, second):
        return self.run_script("--same-counts", "data=" + first, "data-aot=" + second)

    def test_same_counts_passes_for_equal_totals_and_skips(self):
        result, _ = self.run_same_counts(self.suite_dir("data", "outcomes.trx"), self.suite_dir("data-aot", "data-aot.trx"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(
            result.stdout.splitlines(),
            ["data: 3 total, 1 skipped", "data-aot: 3 total, 1 skipped", "same counts: data and data-aot"],
        )
        self.assertFalse(os.path.exists(self.summary))

    def test_same_counts_fails_when_a_total_or_a_skipped_count_differs(self):
        result, _ = self.run_same_counts(self.suite_dir("a", "passing.trx"), self.suite_dir("b", "failing.trx"))
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(
            result.stdout.splitlines(),
            ["data: 4 total, 1 skipped", "data-aot: 3 total, 0 skipped", "different counts: data and data-aot"],
        )
        result, _ = self.run_same_counts(self.suite_dir("c", "failing.trx"), self.suite_dir("d", "outcomes.trx"))
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(result.stdout.splitlines()[-1], "different counts: data and data-aot")
        result, _ = self.run_same_counts(self.suite_dir("e", "passing.trx"), self.suite_dir("f", "outcomes.trx"))
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(
            result.stdout.splitlines(),
            ["data: 4 total, 1 skipped", "data-aot: 3 total, 1 skipped", "different counts: data and data-aot"],
        )

    def test_same_counts_fails_without_results_or_with_an_unreadable_file(self):
        result, _ = self.run_same_counts(self.suite_dir("a", "passing.trx"), self.suite_dir("b"))
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(
            result.stdout.splitlines(),
            ["data: 4 total, 1 skipped", "data-aot: no results", "different counts: data and data-aot"],
        )
        cut = self.suite_dir("d", "passing.trx")
        with open(os.path.join(cut, "cut.trx"), "w", encoding="utf-8") as f:
            f.write("<TestRun><Results>")
        result, _ = self.run_same_counts(self.suite_dir("c", "passing.trx"), cut)
        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertIn("data-aot: unreadable", result.stdout.splitlines())

    def test_same_counts_usage_errors_exit_two(self):
        cases = [
            ["--same-counts", "data=x"],
            ["--same-counts", "data", "x=y"],
            ["--same-counts", "a=x", "b=y", "--suite", "c=z"],
            [],
        ]
        for args in cases:
            with self.subTest(args=args):
                result, _ = self.run_script(*args)
                self.assertEqual(result.returncode, 2, result.stdout)
                error_line = [line for line in result.stderr.splitlines() if line.strip()][-1]
                self.assertIn("--same-counts", error_line)
                if args == ["--same-counts", "data", "x=y"]:
                    self.assertNotIn("--suite", error_line)

if __name__ == "__main__":
    unittest.main()
