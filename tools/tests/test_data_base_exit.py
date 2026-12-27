"""Tool tests of the data base exit spec (docs/dforge/specs/2026-12-06-data-base-exit-design.md)."""

import os
import re
import unittest

import yaml

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
SERVERS_FILE = "${{ runner.temp }}/data-servers.json"


def workflow(name):
    with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as f:
        return yaml.safe_load(f)


class WindowsDataStepsTests(unittest.TestCase):
    ORDER = [
        "Publish the data test app",
        "Data test app (no server)",
        "Installed server state",
        "Start database server",
        "Data tests",
        "Data tests (NativeAOT)",
        "Stop database server",
        "Installed server unchanged",
        "Summary",
    ]

    @classmethod
    def setUpClass(cls):
        cls.jobs = workflow("ci.yml")["jobs"]
        cls.steps = cls.jobs["windows-data"]["steps"]

    def step(self, name):
        matches = [step for step in self.steps if step.get("name") == name]
        self.assertEqual(len(matches), 1, f"{len(matches)} steps are named {name!r}")
        return matches[0]

    def position(self, name):
        self.step(name)
        return [step.get("name") for step in self.steps].index(name)

    def test_steps_are_in_order(self):
        positions = [self.position(name) for name in self.ORDER]
        self.assertEqual(positions, sorted(positions))

    def test_server_steps_run_only_after_the_server_started(self):
        start = self.step("Start database server")
        self.assertEqual(start.get("id"), "data-server")
        # The native part builds nothing: what it tests is published.
        self.assertEqual(
            start.get("if"), "${{ !cancelled() && (steps.build.outcome == 'success' || matrix.part == 'aot') }}"
        )
        self.assertIn(f'servers.py native-up --out "{SERVERS_FILE}"', str(start["run"]))

        for name in ("Data tests", "Data tests (NativeAOT)"):
            condition = str(self.step(name).get("if", ""))
            self.assertIn("!cancelled()", condition, name)
            self.assertIn("steps.data-server.outcome == 'success'", condition, name)
        self.assertIn("steps.data-aot.outcome == 'success'", str(self.step("Data tests (NativeAOT)")["if"]))

        for name, directory in (("Data tests", "test-results/data"), ("Data tests (NativeAOT)", "test-results/data-aot")):
            step = self.step(name)
            self.assertEqual(step.get("env", {}).get("DARKRAISE_DATA_SERVERS"), SERVERS_FILE, name)
            self.assertEqual(step["env"].get("DARKRAISE_DATA_REQUIRE"), "postgres-17,mysql-8.4,sqlserver-express", name)
            run = str(step["run"])
            self.assertIn(directory, run, name)
            minimum = re.search(r"--minimum-expected-tests (\d+)", run)
            self.assertIsNotNone(minimum, name)
            self.assertGreaterEqual(int(minimum.group(1)), 12, name)

        # Both parts have to pass before their results are compared.
        self.assertEqual("windows-data", self.jobs["windows-agree"]["needs"])
        (agree,) = [str(step["run"]) for step in self.jobs["windows-agree"]["steps"] if step.get("name") == "Data runs agree"]
        self.assertIn("--same-counts", agree)
        self.assertIn("data=", agree)
        self.assertIn("data-aot=", agree)

    def test_stop_and_comparison_always_run(self):
        stop = self.step("Stop database server")
        self.assertEqual(stop.get("if"), "always()")
        self.assertIn(f'native-down --out "{SERVERS_FILE}"', str(stop["run"]))

        unchanged = str(self.step("Installed server unchanged").get("if", ""))
        self.assertIn("always()", unchanged)
        self.assertIn("steps.installed-server.outcome == 'success'", unchanged)

    def test_no_server_run_keeps_its_own_suite(self):
        self.assertIn(
            "test-results/data-aot-no-server/data-aot-no-server.trx", str(self.step("Data test app (no server)")["run"])
        )
        summary = str(self.step("Summary")["run"])
        for suite in ("data-aot-no-server", "data", "data-aot"):
            self.assertRegex(summary, rf"\[ -d [^\]]*test-results/{suite}\"? \][^\n]*--suite {suite}=", suite)



class StepsMixin:
    def step(self, name):
        matches = [step for step in self.steps if step.get("name") == name]
        self.assertEqual(len(matches), 1, f"{len(matches)} steps are named {name!r}")
        return matches[0]

    def position(self, name):
        self.step(name)
        return [step.get("name") for step in self.steps].index(name)

    def assert_between(self, name, after, before):
        self.assertLess(self.position(after), self.position(name), f"{name} comes after {after}")
        self.assertLess(self.position(name), self.position(before), f"{name} comes before {before}")


class LinuxSampleStepsTests(StepsMixin, unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        (cls.job,) = [
            job
            for job in workflow("portable-tests.yml")["jobs"].values()
            if any(step.get("name") == "Data sample (linux-x64)" for step in job["steps"])
        ]
        cls.steps = cls.job["steps"]

    def test_publish_step(self):
        publish = self.step("Publish the data sample")
        self.assertEqual(publish.get("id"), "data-sample")
        self.assertEqual(self.job.get("if"), "${{ inputs.database && (inputs.only == '' || inputs.only == 'rest') }}")
        self.assertIsNone(publish.get("if"))
        self.assertIn("tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev", str(publish["run"]))
        self.assertIn(
            'dotnet publish samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj -c Release -r linux-x64 '
            '-o "$RUNNER_TEMP/data-sample" -m:2',
            str(publish["run"]),
        )
        self.assert_between("Publish the data sample", "Host check", "Start database servers")

    def test_run_step(self):
        name = "Data sample (linux-x64)"
        self.assert_between(name, "Start database servers", "Stop database servers")
        self.assertEqual(self.step("Start database servers").get("id"), "data-servers")
        step = self.step(name)
        self.assertEqual(
            step.get("if"),
            "${{ !cancelled() && steps.data-servers.outcome == 'success' && steps.data-sample.outcome == 'success' }}",
        )
        run = str(step["run"])
        for text in (
            "postgres-14",
            "postgres-18",
            "servers.py connection",
            "--database darkraise_sample",
            "DARKRAISE_SAMPLE_CONNECTION",
            'timeout 300 "$RUNNER_TEMP/data-sample/darkraise-data-sample"',
            "11 scenarios passed",
            "psql",
            "pg_database",
            "darkraise_sample",
            "GITHUB_STEP_SUMMARY",
        ):
            self.assertIn(text, run)
        self.assertNotIn("--connection", run[run.index("for id in ") :])
        checks = run[: run.index("for id in ")]
        self.assertIn('env -u DARKRAISE_SAMPLE_CONNECTION strace -f -qq -e trace=connect', checks)
        self.assertIn('--connection "$closed"', checks)
        self.assertIn('DARKRAISE_SAMPLE_CONNECTION="$closed"', checks)


class WindowsSampleStepsTests(StepsMixin, unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.steps = workflow("ci.yml")["jobs"]["windows-data"]["steps"]

    def test_publish_and_run_steps(self):
        publish = self.step("Publish the data sample")
        self.assertEqual(publish.get("id"), "data-sample")
        self.assertEqual(publish.get("if"), "${{ !cancelled() && matrix.part == 'aot' }}")
        self.assertIn('-r win-x64 -o "${{ runner.temp }}/data-sample"', str(publish["run"]))
        self.assert_between("Publish the data sample", "Publish the data test app", "Installed server state")

        name = "Data sample (win-x64)"
        self.assert_between(name, "Data tests (NativeAOT)", "Stop database server")
        step = self.step(name)
        condition = str(step.get("if", ""))
        for text in ("!cancelled()", "steps.data-server.outcome == 'success'", "steps.data-sample.outcome == 'success'"):
            self.assertIn(text, condition)
        self.assertIn("timeout-minutes", step)
        run = str(step["run"])
        for text in (
            "'postgres-17', 'mysql-8.4', 'sqlserver-express'",
            "servers.py connection",
            "DARKRAISE_SAMPLE_CONNECTION",
            "11 scenarios passed",
            "pg_database",
            "GITHUB_STEP_SUMMARY",
        ):
            self.assertIn(text, run)
        self.assertNotIn("--connection", run)

if __name__ == "__main__":
    unittest.main()
