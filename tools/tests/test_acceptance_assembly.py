import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from test_workflows import SHARD_TEST, job_with_step, steps  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FIXTURES = "tests/Darkraise.Tests/Data/Guards/AcceptanceFixtures/"
COPIED = ("tools/test.sh", "tools/lib.sh")
# test.sh asks for the program's file name of the system it runs on.
SUFFIX = ".exe" if os.name == "nt" else ""
EXECUTABLES = (
    "tests/Darkraise.Tests/bin/Debug/net11.0/Darkraise.Tests",
    "tests/Darkraise.Acceptance.Tests/bin/Debug/net11.0/Darkraise.Acceptance.Tests",
    "tests/Darkraise.Core.Tests/bin/Debug/net11.0/darkraise-core-tests",
)
EXECUTABLE_STUB = """#!/bin/sh
echo "$(basename "$0" .exe)" >> "{log}"
echo "  total: 1"
echo "  failed: 0"
echo "  succeeded: 1"
echo "  skipped: 0"
"""
DOTNET_STUB = """#!/bin/sh
echo "$*" >> "{log}"
exit 0
"""
SKIPPED = "core (acceptance): skipped — the filter text names no Acceptance test"


def git(*args, cwd):
    subprocess.run(
        ["git", "-c", "user.name=t", "-c", "user.email=t@example.com", *args],
        cwd=cwd,
        check=True,
        capture_output=True,
        timeout=60,
    )


def write_executable(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(text)
    os.chmod(path, 0o755)


def read_lines(path):
    if not os.path.exists(path):
        return []
    with open(path, encoding="utf-8") as handle:
        return [line.rstrip("\n") for line in handle]


class AcceptanceAssemblyTests(unittest.TestCase):
    def test_no_acceptance_file_left_in_darkraise_tests(self):
        listed = subprocess.run(
            ["git", "ls-files", "tests/Darkraise.Tests"], cwd=ROOT, capture_output=True, text=True, check=True, timeout=60
        ).stdout.splitlines()
        left = [
            path
            for path in listed
            if path.endswith(".cs") and "acceptance" in os.path.basename(path).lower() and not path.startswith(FIXTURES)
        ]
        self.assertEqual([], left)

    def test_the_script_needs_no_bash_4_case_conversion(self):
        with open(os.path.join(ROOT, "tools", "test.sh"), encoding="utf-8") as handle:
            text = handle.read()
        self.assertIsNone(re.search(r"\$\{\w+(,,?|\^\^?)\}", text), "macOS /bin/bash 3.2 has no ${var,,} or ${var^^}")

class CoreRunTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="acceptance-run-"))
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.repo = os.path.join(self.dir, "repo")
        for relative in COPIED:
            target = os.path.join(self.repo, relative)
            os.makedirs(os.path.dirname(target), exist_ok=True)
            shutil.copy2(os.path.join(ROOT, relative), target)
        git("init", "-q", "-b", "main", cwd=self.repo)
        git("add", "-A", cwd=self.repo)
        git("commit", "-q", "-m", "init", cwd=self.repo)
        self.ran = os.path.join(self.dir, "ran.log")
        for relative in EXECUTABLES:
            write_executable(os.path.join(self.repo, relative + SUFFIX), EXECUTABLE_STUB.format(log=self.ran))
        self.bin = os.path.join(self.dir, "stub-bin")
        self.builds = os.path.join(self.dir, "dotnet.log")
        write_executable(os.path.join(self.bin, "dotnet"), DOTNET_STUB.format(log=self.builds))

    def run_core(self, *args, exit_code=0):
        for log in (self.ran, self.builds):
            if os.path.exists(log):
                os.remove(log)
        env = dict(os.environ, CI="1", PATH=self.bin + os.pathsep + os.environ.get("PATH", ""))
        env.pop("DARKRAISE_TEST_CAPPED", None)
        result = subprocess.run(
            ["bash", "tools/test.sh", "--project", "core", *args],
            cwd=self.repo,
            env=env,
            capture_output=True,
            text=True,
            timeout=120,
        )
        self.assertEqual(exit_code, result.returncode, result.stdout + result.stderr)
        self.err = result.stderr
        return result.stdout, read_lines(self.ran), read_lines(self.builds)

    def test_core_runs_both_assemblies(self):
        _, ran, _ = self.run_core("--no-build")
        self.assertEqual(["Darkraise.Tests", "Darkraise.Acceptance.Tests", "darkraise-core-tests"], ran)

        out, ran, builds = self.run_core("FooTests")
        self.assertNotIn("Darkraise.Acceptance.Tests", ran)
        self.assertFalse([call for call in builds if "Darkraise.Acceptance.Tests" in call], builds)
        self.assertIn(SKIPPED, out)

        for text in ("GifCodecQaAcceptance", "Foo|data_ACCEPTANCE_x"):
            with self.subTest(text=text):
                out, ran, builds = self.run_core(text)
                self.assertIn("Darkraise.Acceptance.Tests", ran)
                self.assertTrue([call for call in builds if "Darkraise.Acceptance.Tests.csproj" in call], builds)
                self.assertNotIn(SKIPPED, out)

    def test_a_program_runs_alone_and_asks_for_no_other(self):
        programs = {"tests": EXECUTABLES[0], "acceptance": EXECUTABLES[1], "framework": EXECUTABLES[2]}
        for program, relative in programs.items():
            for other in EXECUTABLES:
                if other != relative:
                    os.remove(os.path.join(self.repo, other + SUFFIX))
            with self.subTest(program=program):
                out, ran, builds = self.run_core("--program", program, "--no-build", "--exclude-trait", "Category=Corpus")
                self.assertEqual([os.path.basename(relative)], ran)
                self.assertEqual([], builds)
                self.assertIn("core: passed", out)
            os.remove(os.path.join(self.repo, relative + SUFFIX))
            with self.subTest(program=program, missing=True):
                self.assertEqual([], self.run_core("--program", program, "--no-build", exit_code=1)[1])
            for each in EXECUTABLES:
                write_executable(os.path.join(self.repo, each + SUFFIX), EXECUTABLE_STUB.format(log=self.ran))

    def test_a_wrong_use_of_program_runs_nothing(self):
        for args in (
            ["--no-build", "--program"],
            ["--no-build", "--program", ""],
            ["--no-build", "--program", "native"],
            ["--program", "tests"],
            ["--no-build", "--program", "acceptance", "FooAcceptance"],
            ["--no-build", "--program", "tests", "--project", "all"],
            ["--no-build", "--program", "tests", "--project", "win32ui"],
        ):
            with self.subTest(args=args):
                _, ran, builds = self.run_core(*args, exit_code=2)
                self.assertEqual(([], []), (ran, builds))
                self.assertRegex(self.err, "^--program (needs|takes|goes)")


def step_text(name):
    for step in steps(job_with_step(name)):
        if step[0] == f"      - name: {name}":
            return "\n".join(step)
    raise AssertionError(f"no step {name}")


def run_lines(text, assembly):
    """Each command line of a step that starts the given test assembly's dll, its continuation lines joined."""
    commands, current = [], None
    for line in text.splitlines():
        stripped = line.strip()
        if stripped.startswith("dotnet tests/"):
            current = [stripped]
            commands.append(current)
        elif current is not None and stripped.startswith(("--", "${{")):
            current.append(stripped)
        else:
            current = None
    marker = f"tests/{assembly}/bin/Release/net11.0/{assembly}.dll"
    return [" ".join(command) for command in commands if command[0].startswith(f"dotnet {marker}")]


def trait_filters(command):
    words = command.split()
    return [f"{word} {words[i + 1]}" for i, word in enumerate(words[:-1]) if word.endswith("-trait")]


class WorkflowTests(unittest.TestCase):
    def test_ci_runs_the_acceptance_assembly(self):
        for name in (SHARD_TEST, "Corpus tests", "Test"):
            with self.subTest(step=name):
                text = step_text(name)
                core = run_lines(text, "Darkraise.Tests")
                acceptance = run_lines(text, "Darkraise.Acceptance.Tests")
                self.assertEqual(1, len(core), text)
                self.assertEqual(1, len(acceptance), text)
                self.assertEqual(trait_filters(core[0]), trait_filters(acceptance[0]))
                self.assertIn("--report-trx", acceptance[0])
        data = step_text("Data tests")
        self.assertEqual(1, len(run_lines(data, "Darkraise.Tests")), data)
        self.assertEqual([], run_lines(data, "Darkraise.Acceptance.Tests"), data)


if __name__ == "__main__":
    unittest.main()
