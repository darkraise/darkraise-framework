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
        "Data runs agree",
        "Stop database server",
        "Installed server unchanged",
        "Summary",
    ]

    @classmethod
    def setUpClass(cls):
        cls.steps = workflow("ci.yml")["jobs"]["windows"]["steps"]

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
        self.assertEqual(start.get("if"), "${{ !cancelled() && steps.build.outcome == 'success' }}")
        self.assertIn(f'servers.py native-up --out "{SERVERS_FILE}"', str(start["run"]))

        for name in ("Data tests", "Data tests (NativeAOT)", "Data runs agree"):
            condition = str(self.step(name).get("if", ""))
            self.assertIn("!cancelled()", condition, name)
            self.assertIn("steps.data-server.outcome == 'success'", condition, name)
        for name in ("Data tests (NativeAOT)", "Data runs agree"):
            self.assertIn("steps.data-aot.outcome == 'success'", str(self.step(name)["if"]), name)

        for name, directory in (("Data tests", "test-results/data"), ("Data tests (NativeAOT)", "test-results/data-aot")):
            step = self.step(name)
            self.assertEqual(step.get("env", {}).get("DARKRAISE_DATA_SERVERS"), SERVERS_FILE, name)
            self.assertEqual(step["env"].get("DARKRAISE_DATA_REQUIRE"), "postgres-17", name)
            run = str(step["run"])
            self.assertIn(directory, run, name)
            minimum = re.search(r"--minimum-expected-tests (\d+)", run)
            self.assertIsNotNone(minimum, name)
            self.assertGreaterEqual(int(minimum.group(1)), 12, name)

        agree = str(self.step("Data runs agree")["run"])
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


if __name__ == "__main__":
    unittest.main()
