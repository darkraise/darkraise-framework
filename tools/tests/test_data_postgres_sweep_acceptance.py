"""Acceptance tests of the PostgreSQL driver sweep spec (docs/dforge/specs/2026-12-01-data-postgres-sweep-design.md).

A26 (servers.py refuses a second --out) and A27 (the allocation tests skip in Debug and pass in Release) are checked here;
the other statements are tests of tests/Darkraise.Tests/Data/Drivers/data-postgres-sweep.acceptance.cs.
A26 starts one PostgreSQL container in a Compose project of its own and needs Docker and openssl; A27 builds core.
Run: python3 -m unittest tools.tests.test_data_postgres_sweep_acceptance
"""

import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SERVERS = os.path.join(ROOT, "tools", "data", "servers.py")
TEST_SH = os.path.join(ROOT, "tools", "test.sh")
# The two PostgreSQL allocation tests by qualified name: a bare "Reading_rows_allocates" also selects the MySQL reader's
# theory of the same name.
FILTER = (
    "FullyQualifiedName~Darkraise.Tests.Data.Drivers.Postgres.ReaderTests.Reading_rows_allocates"
    "|FullyQualifiedName~Darkraise.Tests.Data.Drivers.DataPostgresDriverAcceptance.a21_reading_rows"
)


def run(command, seconds):
    return subprocess.run(command, cwd=ROOT, capture_output=True, text=True, timeout=seconds)


def with_log(result):
    """The run's output and, when it failed, the tail of the log tools/test.sh names: a killed build prints no error."""
    text = result.stdout + result.stderr
    match = re.search(r"log: (\S+?)\)", result.stdout)
    if result.returncode != 0 and match and os.path.exists(match.group(1)):
        with open(match.group(1), encoding="utf-8", errors="replace") as handle:
            text += "\n--- log tail\n" + "".join(handle.readlines()[-60:])
    return f"exit {result.returncode}\n{text}"


def capped(command):
    """The memory cap of CLAUDE.md for a build or test run, where systemd-run can start a scope.

    A CI runner has systemd-run but is refused a transient scope ("Access denied"), so the cap is probed first.
    """
    cap = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--"]
    if shutil.which("systemd-run") and subprocess.run([*cap, "true"], capture_output=True, timeout=60).returncode == 0:
        return [*cap, *command]
    return command


class ServersRefuseASecondOut(unittest.TestCase):
    def test_a26_a_second_out_while_a_postgres_server_runs_exits_1_runs_no_down_and_creates_no_certificates(self):
        if shutil.which("docker") is None or shutil.which("openssl") is None:
            self.skipTest("docker and openssl are needed")
        project = f"qa-sweep-a26-{os.getpid()}"
        directory = tempfile.mkdtemp(prefix="qa-sweep-a26-")
        first = os.path.join(directory, "first.json")
        second = os.path.join(directory, "second.json")
        try:
            started = run([sys.executable, SERVERS, "up", "--project", project, "--out", first, "postgres-18"], 900)
            self.assertEqual(0, started.returncode, started.stdout + started.stderr)
            self.assertTrue(os.path.isfile(first))
            self.assertTrue(os.path.isdir(first + ".certs"))

            refused = run([sys.executable, SERVERS, "up", "--project", project, "--out", second, "postgres-18"], 300)

            self.assertEqual(1, refused.returncode, refused.stdout + refused.stderr)
            self.assertIn("servers:", refused.stderr)
            self.assertIn(project, refused.stderr)
            self.assertIn("--out", refused.stderr)
            self.assertFalse(os.path.exists(second + ".certs"))
            self.assertFalse(os.path.exists(second))
            # No down ran: the first run's server is still up, and so are its servers file and certificates.
            self.assertTrue(os.path.isfile(first))
            self.assertTrue(os.path.isdir(first + ".certs"))
            alive = run(["docker", "compose", "-p", project, "ps", "--status", "running", "-q"], 120)
            self.assertEqual(0, alive.returncode, alive.stderr)
            self.assertTrue(alive.stdout.strip(), "the project's PostgreSQL container is no longer running")
        finally:
            run([sys.executable, SERVERS, "down", "--project", project, "--out", first], 300)
            shutil.rmtree(directory, ignore_errors=True)


class AllocationTestsSkipInDebug(unittest.TestCase):
    @staticmethod
    def summary(output):
        match = re.search(r"^core\s+total\s+(\d+)\s+failed\s+(\d+)\s+succeeded\s+(\d+)\s+skipped\s+(\d+)", output, re.M)
        return tuple(int(group) for group in match.groups()) if match else None

    def test_a27_debug_skips_both_allocation_tests_naming_the_release_command_and_release_passes_both(self):
        if not shutil.which("dotnet"):
            # As A26 needs docker: CI's Tool tests step has no dotnet on PATH; the core suite steps run these tests.
            self.skipTest("dotnet is needed")
        debug = run(capped(["bash", TEST_SH, "--project", "core", "-c", "Debug", FILTER]), 1500)
        self.assertEqual(0, debug.returncode, with_log(debug))
        self.assertEqual((2, 0, 0, 2), self.summary(debug.stdout), debug.stdout)
        for name in ("Reading_rows_allocates", "a21_reading_rows"):
            self.assertRegex(debug.stdout, rf"skipped .*{name}")
            self.assertIn(f"tools/test.sh --project core -c Release {name}", debug.stdout)

        release = run(capped(["bash", TEST_SH, "--project", "core", "-c", "Release", FILTER]), 1500)
        self.assertEqual(0, release.returncode, with_log(release))
        self.assertEqual((2, 0, 2, 0), self.summary(release.stdout), release.stdout)

    def test_a27_the_column_count_comparison_precedes_the_skip_in_the_a21_test(self):
        source = os.path.join(ROOT, "tests", "Darkraise.Tests", "Data", "Drivers", "data-postgres-driver.acceptance.cs")
        with open(source, encoding="utf-8") as handle:
            text = handle.read()
        start = text.index("a21_reading_rows_allocates_nothing_per_row")
        body = text[start : text.index("    [Fact]", start)]
        self.assertIn("PreparedAllocationAsync(1)", body)
        self.assertIn("PreparedAllocationAsync(10)", body)
        self.assertLess(body.index("PreparedAllocationAsync(10)"), body.index("Assert.SkipWhen"))
        self.assertLess(body.index("Assert.Equal(one, ten)"), body.index("Assert.SkipWhen"))


if __name__ == "__main__":
    unittest.main()
