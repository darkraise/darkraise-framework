import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "lfs-pointers.py")
POINTER = (
    "version https://git-lfs.github.com/spec/v1\n"
    "oid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\n"
    "size 12345\n"
)
COPIED = ("tools/test.sh", "tools/lib.sh", "tools/lfs-include.py", "tools/lfs-pointers.py")


def write(root, relative, content):
    path = os.path.join(root, relative)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as handle:
        handle.write(content.encode() if isinstance(content, str) else content)
    return path


def lay_out_assets(root):
    register = {
        "schemaVersion": 1,
        "assets": [
            {"id": "a", "storage": "lfs", "gate": "commit", "pathGlob": "a/**"},
            {"id": "b", "storage": "lfs", "gate": "nightly", "pathGlob": "b/**"},
            {"id": "g", "storage": "git", "gate": "commit", "pathGlob": "g/*.txt"},
        ],
    }
    write(root, "tests/assets/verification/register.json", json.dumps(register))
    write(root, "tests/assets/verification/a/x.bin", POINTER)
    write(root, "tests/assets/verification/a/y.bin", b"\x89PNG real bytes")
    write(root, "tests/assets/verification/b/z.bin", POINTER)
    write(root, "tests/assets/verification/g/w.txt", POINTER)


class LfsPointersTests(unittest.TestCase):
    def setUp(self):
        self.root = os.path.realpath(tempfile.mkdtemp(prefix="lfs-pointers-"))
        self.addCleanup(shutil.rmtree, self.root, True)
        lay_out_assets(self.root)

    def run_script(self, *args):
        return subprocess.run([sys.executable, SCRIPT, *args], capture_output=True, text=True, timeout=60)

    def test_lists_pointer_files_of_the_gate(self):
        result = self.run_script("--root", self.root, "--gate", "commit")
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertEqual("tests/assets/verification/a/x.bin\n", result.stdout)

        write(self.root, "tests/assets/verification/a/x.bin", b"real bytes")
        result = self.run_script("--root", self.root, "--gate", "commit")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual("", result.stdout)

    def test_gates_add_up(self):
        result = self.run_script("--root", self.root, "--gate", "commit", "--gate", "nightly")
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertEqual(
            ["tests/assets/verification/a/x.bin", "tests/assets/verification/b/z.bin"], result.stdout.splitlines()
        )

    def test_a_file_pattern_matches_one_level(self):
        register = {"schemaVersion": 1, "assets": [{"id": "c", "storage": "lfs", "gate": "commit", "pathGlob": "c/*.dfp"}]}
        write(self.root, "tests/assets/verification/register.json", json.dumps(register))
        write(self.root, "tests/assets/verification/c/one.dfp", POINTER)
        write(self.root, "tests/assets/verification/c/two.txt", POINTER)
        write(self.root, "tests/assets/verification/c/deep/three.dfp", POINTER)
        result = self.run_script("--root", self.root, "--gate", "commit")
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertEqual("tests/assets/verification/c/one.dfp\n", result.stdout)

    def test_bad_arguments_exit_two(self):
        self.assertEqual(2, self.run_script("--root", self.root).returncode)
        self.assertEqual(2, self.run_script("--root", self.root, "--gate", "weekly").returncode)


class FullCoreRunTests(unittest.TestCase):
    def setUp(self):
        self.repo = os.path.realpath(tempfile.mkdtemp(prefix="lfs-core-run-"))
        self.addCleanup(shutil.rmtree, self.repo, True)
        for relative in COPIED:
            target = os.path.join(self.repo, relative)
            os.makedirs(os.path.dirname(target), exist_ok=True)
            shutil.copy2(os.path.join(ROOT, relative), target)
        lay_out_assets(self.repo)
        subprocess.run(["git", "init", "-q", self.repo], check=True, timeout=60)
        self.bin = os.path.join(self.repo, "stub-bin")
        self.dotnet_log = os.path.join(self.repo, "dotnet.log")
        self.lfs_log = os.path.join(self.repo, "git-lfs.log")
        self.stub_git_lfs("exit 1")
        write(self.repo, "stub-bin/dotnet", f'#!/bin/sh\necho "$*" >> "{self.dotnet_log}"\nexit 0\n')
        os.chmod(os.path.join(self.bin, "dotnet"), 0o755)

    def stub_git_lfs(self, body):
        """A git-lfs that logs its arguments, one call per line, then runs body."""
        path = write(self.repo, "stub-bin/git-lfs", f'#!/bin/sh\necho "$*" >> "{self.lfs_log}"\n{body}\n')
        os.chmod(path, 0o755)

    def lfs_calls(self):
        if not os.path.exists(self.lfs_log):
            return []
        with open(self.lfs_log, encoding="utf-8") as handle:
            return handle.read().splitlines()

    def run_core(self, *extra):
        env = dict(os.environ, CI="1", PATH=self.bin + os.pathsep + os.environ.get("PATH", ""))
        env.pop("DARKRAISE_TEST_CAPPED", None)
        started = time.monotonic()
        result = subprocess.run(
            ["bash", "tools/test.sh", "--project", "core", *extra],
            cwd=self.repo,
            env=env,
            capture_output=True,
            text=True,
            timeout=120,
        )
        return result, time.monotonic() - started

    def dotnet_builds(self):
        if not os.path.exists(self.dotnet_log):
            return []
        with open(self.dotnet_log, encoding="utf-8") as handle:
            return [line for line in handle if line.startswith("build ")]

    def test_full_core_run_stops_on_pointers(self):
        result, seconds = self.run_core()
        output = result.stdout + result.stderr
        self.assertEqual(1, result.returncode, output)
        self.assertLess(seconds, 10)
        self.assertIn("core: LFS assets not fetched: 1 pointer files (first: tests/assets/verification/a/x.bin)", output)
        self.assertIn('run git lfs pull --include "tests/assets/verification/a/**"', output)
        self.assertEqual([], self.dotnet_builds())
        self.assertEqual(["pull --include tests/assets/verification/a/**"], self.lfs_calls())

    def test_full_core_run_builds_once_the_pull_fetched_the_assets(self):
        pointer = os.path.join(self.repo, "tests", "assets", "verification", "a", "x.bin")
        self.stub_git_lfs(f"printf 'real bytes' > '{pointer}'\nexit 0")
        result, _ = self.run_core()
        output = result.stdout + result.stderr
        self.assertEqual(["pull --include tests/assets/verification/a/**"], self.lfs_calls())
        self.assertNotIn("LFS assets not fetched", output)
        self.assertNotIn("LFS check failed", output)
        self.assertNotEqual([], self.dotnet_builds(), output)

    def test_a_failing_pointer_scan_is_not_reported_as_pointers(self):
        for body in ("import sys\nsys.exit(3)\n", "raise RuntimeError('scan broke')\n"):
            with self.subTest(body=body):
                write(self.repo, "tools/lfs-pointers.py", "import sys\nprint('scan failure marker', file=sys.stderr)\n" + body)
                result, _ = self.run_core()
                output = result.stdout + result.stderr
                self.assertEqual(1, result.returncode, output)
                self.assertIn("core: the LFS check failed: tools/lfs-pointers.py exited", output)
                self.assertIn("scan failure marker", output)
                self.assertNotIn("LFS assets not fetched", output)
                self.assertEqual([], self.dotnet_builds())

    def test_no_commit_gate_globs_skip_the_pull(self):
        register = {"schemaVersion": 1, "assets": [{"id": "b", "storage": "lfs", "gate": "nightly", "pathGlob": "b/**"}]}
        write(self.repo, "tests/assets/verification/register.json", json.dumps(register))
        result, _ = self.run_core()
        output = result.stdout + result.stderr
        self.assertEqual([], self.lfs_calls())
        self.assertNotIn("LFS assets not fetched", output)
        self.assertNotEqual([], self.dotnet_builds(), output)

    def test_focused_run_skips_the_check(self):
        result, _ = self.run_core("Foo")
        output = result.stdout + result.stderr
        self.assertNotIn("LFS assets not fetched", output)
        self.assertNotEqual([], self.dotnet_builds(), output)

    def test_no_build_run_skips_the_check(self):
        result, _ = self.run_core("--no-build")
        output = result.stdout + result.stderr
        self.assertNotIn("LFS assets not fetched", output)


if __name__ == "__main__":
    unittest.main()
