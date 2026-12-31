"""Acceptance tests A9, A10 and A16 of the data-aot-test-app spec.

Written from the spec's text. The expected outcomes are literals here; the only things read from the repository are
what the spec tells a test to compare with (the compose file's services) and the files under test. A11 and A15 are
statements about runs on GitHub and are not tested here.
"""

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
SCRIPT = os.path.join(ROOT, "tools", "ci-summary.py")
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
COMPOSE = os.path.join(ROOT, "tools", "data", "compose.yml")
SERVERS_VARIABLE = "DARKRAISE_DATA_SERVERS"
REQUIRE_VARIABLE = "DARKRAISE_DATA_REQUIRE"
APP_PROJECT = "tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj"
NS = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"


def workflow(name):
    with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as f:
        return yaml.safe_load(f)


def workflow_text(name):
    with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as f:
        return f.read()


def step_text(step):
    return json.dumps(step, sort_keys=True)


def condition(step):
    return " ".join(str(step.get("if", "")).split())


def index_of(steps, name):
    matches = [i for i, step in enumerate(steps) if step.get("name") == name]
    assert len(matches) == 1, f"{len(matches)} steps are named {name!r}"
    return matches[0]


def compose_services():
    with open(COMPOSE, encoding="utf-8") as f:
        return set(yaml.safe_load(f)["services"])


class PortableWorkflowTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = workflow("portable-tests.yml")
        (cls.job_name,) = [
            name for name, job in cls.data["jobs"].items() if any(s.get("name") == "Data tests (NativeAOT)" for s in job["steps"])
        ]
        cls.job = cls.data["jobs"][cls.job_name]
        cls.steps = cls.job["steps"]
        cls.publish = cls.steps[index_of(cls.steps, "Publish the data test app")]
        cls.start = cls.steps[index_of(cls.steps, "Start database servers")]
        cls.aot = cls.steps[index_of(cls.steps, "Data tests (NativeAOT)")]
        (cls.xunit_job_name,) = [
            name for name, job in cls.data["jobs"].items() if any(s.get("name") == "Data tests" for s in job["steps"])
        ]
        cls.xunit_steps = cls.data["jobs"][cls.xunit_job_name]["steps"]
        cls.xunit = cls.xunit_steps[index_of(cls.xunit_steps, "Data tests")]
        (cls.agree_job_name,) = [
            name for name, job in cls.data["jobs"].items() if any(s.get("name") == "Data runs agree" for s in job["steps"])
        ]
        cls.agree_job = cls.data["jobs"][cls.agree_job_name]

    def test_A9_the_publish_step_has_an_id_and_sits_between_the_corpus_tests_and_the_servers(self):
        self.assertTrue(self.publish.get("id"))
        position = index_of(self.steps, "Publish the data test app")
        self.assertEqual("./.github/actions/setup-dotnet", self.steps[position - 1].get("uses"))
        self.assertLess(position, index_of(self.steps, "Start database servers"))

    def test_A9_the_publish_step_runs_under_the_start_condition_and_publishes_for_linux_x64(self):
        self.assertEqual("${{ inputs.database && (inputs.only == '' || inputs.only == 'rest') }}", condition(self.job))
        self.assertNotIn("if", self.publish)
        script = self.publish["run"]
        self.assertIn("dotnet publish", script)
        self.assertIn(APP_PROJECT, script)
        self.assertRegex(script, r"-r\s+linux-x64")

    def test_A9_the_publish_step_checks_the_link_tools_before_it_publishes(self):
        script = self.publish["run"]
        check = script.index("tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev")
        self.assertLess(check, script.index("dotnet publish"))

    def test_A9_the_run_step_sits_after_the_data_tests_and_before_the_servers_stop(self):
        position = index_of(self.steps, "Data tests (NativeAOT)")
        self.assertGreater(position, index_of(self.steps, "Start database servers"))
        self.assertLess(position, index_of(self.steps, "Stop database servers"))
        position = index_of(self.xunit_steps, "Data tests")
        self.assertGreater(position, index_of(self.xunit_steps, "Start database servers"))
        self.assertLess(position, index_of(self.xunit_steps, "Stop database servers"))

    def test_A9_the_run_step_condition_names_the_start_step_and_the_publish_step(self):
        expected = (
            "${{ !cancelled() && steps.%s.outcome == 'success' && steps.%s.outcome == 'success' }}"
            % (self.start["id"], self.publish["id"])
        )
        self.assertEqual(expected, condition(self.aot))

    def test_A9_the_run_step_has_a_timeout_a_results_file_and_the_measured_minimum(self):
        self.assertIsInstance(self.aot.get("timeout-minutes"), int)
        script = " ".join(str(self.aot["run"]).split())
        self.assertRegex(script, r"--minimum-expected-tests \$\{\{ matrix\.minimum \}\}(\s|$)")
        for name in (self.xunit_job_name, self.job_name):
            for leg in self.data["jobs"][name]["strategy"]["matrix"]["include"]:
                # The sqlite leg has no server: its rows are the server-less checks alone.
                self.assertGreater(leg["minimum"], 300 if leg["servers"] else 10, f"{name}: {leg['leg']}")
        match = re.search(r'--results\s+"?([^\s"]+)"?', script)
        self.assertIsNotNone(match, script)
        self.assertTrue(match.group(1).endswith(".trx"), match.group(1))

    def test_A9_the_results_directory_is_written_by_no_other_step(self):
        script = " ".join(str(self.aot["run"]).split())
        path = re.search(r'--results\s+"?([^\s"]+)"?', script).group(1)
        directory = os.path.dirname(path).replace("$GITHUB_WORKSPACE/", "")
        self.assertTrue(directory)
        for step in (step for job in self.data["jobs"].values() for step in job["steps"]):
            if step is self.aot:
                continue
            for text in (str(step.get("run", "")), json.dumps(step.get("with", {}))):
                text = " ".join(text.split())
                self.assertIsNone(
                    re.search(r"--results(-directory)?[\s=]+\"?[^\s\"]*%s\b(?!-)" % re.escape(directory), text),
                    f"{step.get('name')} writes {directory}",
                )

    def test_A9_exactly_the_data_tests_step_and_the_run_step_set_the_two_variables_with_equal_values(self):
        setters = []
        for job_name, job in self.data["jobs"].items():
            for variable in (SERVERS_VARIABLE, REQUIRE_VARIABLE):
                self.assertNotIn(variable, job.get("env", {}), f"job {job_name} sets {variable}")
            for step in job["steps"]:
                if SERVERS_VARIABLE in step_text(step) or REQUIRE_VARIABLE in step_text(step):
                    setters.append((job_name, step.get("name")))
        self.assertEqual(
            {(self.xunit_job_name, "Data tests"), (self.job_name, "Data tests (NativeAOT)")},
            set(setters),
        )
        self.assertNotIn(SERVERS_VARIABLE, self.data.get("env", {}))
        self.assertNotIn(REQUIRE_VARIABLE, self.data.get("env", {}))
        for variable in (SERVERS_VARIABLE, REQUIRE_VARIABLE):
            self.assertIn(variable, self.xunit.get("env", {}))
            self.assertIn(variable, self.aot.get("env", {}))
            self.assertEqual(self.xunit["env"][variable], self.aot["env"][variable])

    def test_A9_the_required_ids_are_the_compose_files_services(self):
        for job_name, step in ((self.xunit_job_name, self.xunit), (self.job_name, self.aot)):
            self.assertEqual("${{ matrix.servers }}", step["env"][REQUIRE_VARIABLE])
            legs = self.data["jobs"][job_name]["strategy"]["matrix"]["include"]
            ids = {server for leg in legs for server in leg["servers"].split(",") if server}
            self.assertEqual(compose_services(), ids, step["name"])

    def test_A9_the_step_after_the_run_compares_the_two_suites_under_the_same_condition(self):
        # The comparison runs in its own job after both data jobs, on the result folders they upload.
        self.assertEqual({self.xunit_job_name, self.job_name}, set(self.agree_job["needs"]))
        self.assertEqual("${{ inputs.database && (inputs.only == '' || inputs.only == 'rest') && !cancelled() }}", condition(self.agree_job))
        steps = self.agree_job["steps"]
        position = index_of(steps, "Data runs agree")
        agree = steps[position]
        downloads = [step for step in steps[:position] if str(step.get("uses", "")).startswith("actions/download-artifact")]
        self.assertEqual(2, len(downloads))
        self.assertEqual(
            " && ".join(f"steps.{step['id']}.outcome == 'success'" for step in downloads).join(("${{ ", " }}")),
            condition(agree),
        )
        for producer, download in zip((self.xunit_job_name, self.job_name), downloads):
            (upload,) = [
                step
                for step in self.data["jobs"][producer]["steps"]
                if str(step.get("uses", "")).startswith("actions/upload-artifact")
            ]
            self.assertEqual("always()", condition(upload))
            self.assertEqual(upload["with"]["name"].replace("${{ matrix.leg }}", "*"), download["with"]["pattern"])
            self.assertEqual(upload["with"]["path"], download["with"]["path"])
        script = " ".join(str(agree["run"]).split())
        self.assertIn("tools/ci-summary.py --same-counts", script)
        self.assertIn("for leg in postgres mysql sqlserver-2022 sqlserver-2025 sqlite; do", script)
        self.assertRegex(script, r"\bdata=\S*test-results/data/data-results-\$leg")
        self.assertRegex(script, r"\bdata-aot=\S*test-results/data-aot/data-aot-results-\$leg")

    def test_A9_the_summary_adds_the_suite_under_the_publish_steps_success_and_not_the_directorys_existence(self):
        summary = self.steps[index_of(self.steps, "Summary")]
        script = str(summary["run"])
        publish_id = self.publish["id"]
        self.assertIn("--suite data-aot=", script)
        lines = [line for line in script.splitlines() if "data-aot" in line]
        self.assertEqual(1, len(lines), lines)
        self.assertIn(f"steps.{publish_id}.outcome", lines[0])
        self.assertIn("success", lines[0])
        self.assertNotRegex(lines[0], r"\[\s+-[de]\s")
        self.assertNotRegex(script, r"-[de]\s+\"?test-results/data-aot")

    def test_A9_the_macos_job_has_none_of_these_steps(self):
        text = step_text(self.data["jobs"]["macos"])
        for needle in ("data-aot", "AotTests", "same-counts", "DARKRAISE_DATA", "database", "Data tests"):
            self.assertNotIn(needle, text)

    def test_A9_publish_yml_portable_passes_database_true_and_no_workflow_sets_either_variable(self):
        publish = workflow("publish.yml")
        self.assertIs(True, publish["jobs"]["portable"]["with"]["database"])
        # ci.yml's windows-data job runs its own server since the data base exit spec (§3.6); A10 and that spec's tests pin it.
        texts = {"publish.yml": workflow_text("publish.yml")}
        texts.update({f"ci.yml {job}": step_text(body) for job, body in workflow("ci.yml")["jobs"].items() if job != "windows-data"})
        for name, text in texts.items():
            self.assertNotIn(SERVERS_VARIABLE, text, name)
            self.assertNotIn(REQUIRE_VARIABLE, text, name)


class WindowsWorkflowTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = workflow("ci.yml")
        cls.job = cls.data["jobs"]["windows-data"]
        cls.steps = cls.job["steps"]
        cls.publish = cls.steps[index_of(cls.steps, "Publish the data test app")]
        cls.aot = cls.steps[index_of(cls.steps, "Data test app (no server)")]

    def test_A10_the_publish_step_runs_beside_the_three_suites_and_publishes_for_win_x64(self):
        suites = self.data["jobs"]["windows"]
        self.assertEqual(suites["if"], self.job["if"])
        for suite in ("core", "win32ui", "editor"):
            tests = [step for step in suites["steps"] if f"tools/test.sh --project {suite}" in str(step.get("run", ""))]
            # core has the SQLite engine's step beside its own.
            self.assertEqual(2 if suite == "core" else 1, len(tests), suite)
        self.assertTrue(self.publish.get("id"))
        self.assertEqual("${{ matrix.part == 'aot' }}", condition(self.publish))
        script = str(self.publish["run"])
        self.assertIn("dotnet publish", script)
        self.assertIn(APP_PROJECT, script)
        self.assertRegex(script, r"-r\s+win-x64")

    def test_A10_the_run_step_runs_under_the_publish_steps_success_with_a_timeout_and_a_results_file(self):
        self.assertGreater(index_of(self.steps, "Data test app (no server)"), index_of(self.steps, "Publish the data test app"))
        self.assertEqual(
            "${{ !cancelled() && steps.%s.outcome == 'success' }}" % self.publish["id"], condition(self.aot)
        )
        self.assertIsInstance(self.aot.get("timeout-minutes"), int)
        self.assertIn("--results", str(self.aot["run"]))

    def test_A10_no_step_of_the_job_sets_either_variable(self):
        # Ruling "Windows steps": only the steps up to the server-less run; the later data steps run against a server.
        text = step_text(self.steps[: index_of(self.steps, "Data test app (no server)") + 1])
        self.assertNotIn(SERVERS_VARIABLE, text)
        self.assertNotIn(REQUIRE_VARIABLE, text)

    def test_A10_the_summary_step_adds_the_suite(self):
        summary = self.steps[index_of(self.steps, "Summary")]
        self.assertIn("--suite data-aot-no-server=", str(summary["run"]))


class SameCountsTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)

    def suite(self, name, outcomes):
        directory = os.path.join(self.dir, name)
        os.makedirs(directory)
        results = "".join(
            f'<UnitTestResult testName="t{i}" outcome="{outcome}" duration="00:00:00.1000000" />'
            for i, outcome in enumerate(outcomes)
        )
        with open(os.path.join(directory, f"{name}.trx"), "w", encoding="utf-8") as f:
            f.write(f'<?xml version="1.0" encoding="utf-8"?><TestRun xmlns="{NS}"><Results>{results}</Results></TestRun>')
        return directory

    def compare(self, first, second):
        env = dict(os.environ)
        env.pop("GITHUB_STEP_SUMMARY", None)
        env.pop("GITHUB_TOKEN", None)
        return subprocess.run(
            [sys.executable, SCRIPT, "--same-counts", f"alpha={first}", f"beta={second}"],
            capture_output=True,
            text=True,
            env=env,
            timeout=60,
        )

    def line_of(self, result, name):
        lines = [line for line in result.stdout.splitlines() if name in line]
        self.assertTrue(lines, result.stdout)
        return lines[0]

    def test_A16_equal_counts_print_each_suites_total_and_skipped_and_exit_0(self):
        first = self.suite("alpha", ["Passed"] * 3 + ["Failed"] + ["NotExecuted"] * 2)
        second = self.suite("beta", ["NotExecuted"] * 2 + ["Passed"] * 4)

        result = self.compare(first, second)

        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        for name in ("alpha", "beta"):
            line = self.line_of(result, name)
            self.assertRegex(line, r"\b6\b", line)
            self.assertRegex(line, r"\b2\b", line)

    def test_A16_different_totals_exit_1_and_print_both_totals(self):
        result = self.compare(self.suite("alpha", ["Passed"] * 4), self.suite("beta", ["Passed"] * 5))

        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertRegex(self.line_of(result, "alpha"), r"\b4\b")
        self.assertRegex(self.line_of(result, "beta"), r"\b5\b")

    def test_A16_different_skipped_counts_with_equal_totals_exit_1(self):
        result = self.compare(
            self.suite("alpha", ["Passed"] * 3 + ["NotExecuted"]), self.suite("beta", ["Passed"] * 2 + ["NotExecuted"] * 2)
        )

        self.assertEqual(1, result.returncode, result.stdout + result.stderr)

    def test_A16_a_suite_with_no_results_exits_1_whichever_side_it_is(self):
        full = self.suite("alpha", ["Passed"] * 2)
        empty = os.path.join(self.dir, "empty")
        os.makedirs(empty)
        missing = os.path.join(self.dir, "missing")

        for first, second in ((full, empty), (empty, full), (full, missing), (missing, full), (empty, missing)):
            result = self.compare(first, second)
            self.assertEqual(1, result.returncode, f"{first} {second}: {result.stdout}{result.stderr}")

    def test_A16_a_suite_with_an_unreadable_file_exits_1_even_when_the_counts_would_match(self):
        good = self.suite("alpha", ["Passed"] * 2)
        broken = self.suite("beta", ["Passed"] * 2)
        with open(os.path.join(broken, "broken.trx"), "w", encoding="utf-8") as f:
            f.write("<TestRun><not closed")
        only_broken = os.path.join(self.dir, "gamma")
        os.makedirs(only_broken)
        with open(os.path.join(only_broken, "gamma.trx"), "w", encoding="utf-8") as f:
            f.write("this is not xml")

        for first, second in ((good, broken), (broken, good), (good, only_broken), (only_broken, good), (broken, broken)):
            result = self.compare(first, second)
            self.assertEqual(1, result.returncode, f"{first} {second}: {result.stdout}{result.stderr}")


if __name__ == "__main__":
    unittest.main()
