import os
import re
import shutil
import subprocess
import tempfile
import unittest

SCRIPT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "ci-host-check.sh")


def run(args, workspace=None, cwd=None):
    env = dict(os.environ)
    env.pop("RUNNER_WORKSPACE", None)
    if workspace is not None:
        env["RUNNER_WORKSPACE"] = workspace
    return subprocess.run([SCRIPT, *args], capture_output=True, text=True, env=env, cwd=cwd)


class CiHostCheckTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)

    def test_refuses_when_free_space_is_below_the_floor(self):
        result = run(["--min-free-gb", "999999"], workspace=self.dir)
        self.assertEqual(result.returncode, 1, result.stderr)
        lines = result.stdout.splitlines()
        self.assertTrue(any(re.match(r"^free: \d+ GB at ", line) for line in lines), result.stdout)
        self.assertTrue(
            any(line.startswith("::error::workspace has ") and line.endswith("needs 999999 GB") for line in lines),
            result.stdout,
        )

    def test_passes_and_reports_the_host(self):
        result = run(["--min-free-gb", "0"], workspace=self.dir)
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = result.stdout.splitlines()
        for prefix in ("host: ", "kernel: ", "cpu.max: ", "memory.max: ", "python: "):
            self.assertTrue(any(line.startswith(prefix) for line in lines), f"{prefix!r} missing: {result.stdout}")
        free = [re.match(r"^free: (\d+) GB at (.+)$", line) for line in lines]
        free = [m for m in free if m]
        self.assertEqual(len(free), 1, result.stdout)
        expected = shutil.disk_usage(self.dir).free // 2**30
        self.assertLessEqual(abs(int(free[0].group(1)) - expected), 1)
        self.assertEqual(free[0].group(2), self.dir)

    def test_falls_back_to_the_working_directory(self):
        result = run(["--min-free-gb", "0"], cwd=self.dir)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(any(line.endswith(f" GB at {self.dir}") for line in result.stdout.splitlines()), result.stdout)

    def test_rejects_a_missing_floor(self):
        self.assertEqual(run([]).returncode, 2)


if __name__ == "__main__":
    unittest.main()
