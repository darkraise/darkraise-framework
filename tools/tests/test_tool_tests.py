import ast
import glob
import importlib.util
import os
import re
import shutil
import subprocess
import tempfile
import textwrap
import time
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
RUNNER = os.path.join(ROOT, "tools", "tool-tests.py")

SLOW_PASS = """
import time
import unittest


class Slow(unittest.TestCase):
    def test_sleeps(self):
        time.sleep(2)
"""

FAILING = """
import unittest


class Broken(unittest.TestCase):
    def test_fails(self):
        self.assertEqual(1, 2, "deliberate failure marker")
"""


DOTNET_BUILDS = ("build", "publish", "run", "test")


def load_runner():
    spec = importlib.util.spec_from_file_location("tool_tests_runner", RUNNER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def invokes_dotnet_build(path):
    with open(path, encoding="utf-8") as handle:
        tree = ast.parse(handle.read(), path)
    for node in ast.walk(tree):
        if isinstance(node, (ast.List, ast.Tuple)):
            words = [item.value if isinstance(item, ast.Constant) else None for item in node.elts]
            if any(first == "dotnet" and second in DOTNET_BUILDS for first, second in zip(words, words[1:])):
                return True
        # A helper another test file defines around such a command.
        if isinstance(node, ast.Call) and getattr(node.func, "attr", None) == "build_host":
            return True
    return False


class ToolTestsRunnerTests(unittest.TestCase):
    def setUp(self):
        self.repo = os.path.realpath(tempfile.mkdtemp(prefix="tool-tests-"))
        self.addCleanup(shutil.rmtree, self.repo, True)
        os.makedirs(os.path.join(self.repo, "tools", "tests"))
        shutil.copy(RUNNER, os.path.join(self.repo, "tools", "tool-tests.py"))

    def write(self, name, body):
        with open(os.path.join(self.repo, "tools", "tests", name), "w", encoding="utf-8") as handle:
            handle.write(textwrap.dedent(body))

    def run_runner(self, *args):
        started = time.monotonic()
        done = subprocess.run(
            ["python3", os.path.join(self.repo, "tools", "tool-tests.py"), *args],
            cwd=self.repo,
            capture_output=True,
            text=True,
            timeout=120,
        )
        return done, time.monotonic() - started

    def test_runs_files_in_parallel_and_reports(self):
        self.write("test_a.py", SLOW_PASS)
        self.write("test_b.py", SLOW_PASS)
        self.write("test_c.py", FAILING)
        done, seconds = self.run_runner("--jobs", "3")
        self.assertEqual(1, done.returncode, done.stdout + done.stderr)
        self.assertRegex(done.stdout, r"(?m)^test_a\.py: ok 1 tests ")
        self.assertRegex(done.stdout, r"(?m)^test_b\.py: ok 1 tests ")
        self.assertRegex(done.stdout, r"(?m)^test_c\.py: FAIL 1 tests ")
        self.assertIn("Traceback", done.stdout)
        self.assertIn("deliberate failure marker", done.stdout)
        last = done.stdout.strip().splitlines()[-1]
        self.assertRegex(last, r"^tool tests: 3 tests in 3 files, 1 failed \(\d+(\.\d+)? s\)$")
        self.assertLess(seconds, 4)

    def test_passing_files_exit_zero(self):
        self.write("test_a.py", SLOW_PASS)
        self.write("test_b.py", SLOW_PASS)
        done, _ = self.run_runner()
        self.assertEqual(0, done.returncode, done.stdout + done.stderr)
        self.assertNotIn("Traceback", done.stdout)
        last = done.stdout.strip().splitlines()[-1]
        self.assertRegex(last, r"^tool tests: 2 tests in 2 files, 0 failed \(\d+(\.\d+)? s\)$")

    def test_named_files_run_alone(self):
        self.write("test_a.py", SLOW_PASS)
        self.write("test_c.py", FAILING)
        done, _ = self.run_runner("test_a.py")
        self.assertEqual(0, done.returncode, done.stdout + done.stderr)
        self.assertNotIn("test_c.py", done.stdout)
        self.assertRegex(done.stdout.strip().splitlines()[-1], r"^tool tests: 1 tests in 1 files, 0 failed ")

    def test_bad_arguments_exit_two(self):
        self.write("test_a.py", SLOW_PASS)
        for args in (("--jobs", "0"), ("--jobs", "x"), ("test_missing.py",)):
            with self.subTest(args=args):
                done, _ = self.run_runner(*args)
                self.assertEqual(2, done.returncode, done.stdout + done.stderr)

    def test_serial_files_run_one_at_a_time(self):
        serial = sorted(load_runner().SERIAL)[:2]
        for name in serial:
            self.write(name, SLOW_PASS)
        self.write("test_a.py", SLOW_PASS)
        done, seconds = self.run_runner("--jobs", "4")
        self.assertEqual(0, done.returncode, done.stdout + done.stderr)
        for name in serial + ["test_a.py"]:
            self.assertRegex(done.stdout, rf"(?m)^{re.escape(name)}: ok 1 tests ")
        self.assertRegex(done.stdout.strip().splitlines()[-1], r"^tool tests: 3 tests in 3 files, 0 failed ")
        self.assertGreaterEqual(seconds, 4)
        self.assertLess(seconds, 6)

    def test_every_file_that_builds_dotnet_runs_serially(self):
        serial = load_runner().SERIAL
        builders = sorted(
            os.path.basename(path)
            for path in glob.glob(os.path.join(ROOT, "tools", "tests", "test*.py"))
            if invokes_dotnet_build(path)
        )
        self.assertTrue(builders, "the scan found no file that builds .NET")
        self.assertEqual([], [name for name in builders if name not in serial], "add these files to SERIAL in tools/tool-tests.py")
        self.assertEqual([], sorted(name for name in serial if name not in builders), "stale SERIAL entries")

    def test_ci_runs_the_runner(self):
        with open(os.path.join(ROOT, ".github", "workflows", "portable-tests.yml"), encoding="utf-8") as handle:
            text = handle.read()
        step = re.search(r"- name: Tool tests\n\s+run: (.+)", text)
        self.assertIsNotNone(step, "no Tool tests step")
        self.assertEqual("python3 tools/tool-tests.py --part ${{ inputs.only || 'all' }}", step.group(1).strip())


if __name__ == "__main__":
    unittest.main()
