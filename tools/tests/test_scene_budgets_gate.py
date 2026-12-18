import importlib.util
import os
import re
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "tools" / "gates" / "scene_budgets.py"
ARGS = ["--expect-step", "Fixed scenes", "--expect-step", "Scene budgets", "scenes=true"]
OVER = "scenes\tScene budgets\t2026-12-11T10:00:00.0000000Z budget: over 2 (fallback)\n"

FAKE = r"""#!/usr/bin/env bash
dir="$(cd "$(dirname "$0")/.." && pwd)"
log="$dir/calls.log"
printf '%s\t' "$@" >> "$log"
printf '%s\n' "$CI_DISPATCH_BRANCH" >> "$log"
k=$(wc -l < "$log" | tr -d ' ')
[ -f "$dir/out-$k.txt" ] && cat "$dir/out-$k.txt"
[ -f "$dir/err-$k.txt" ] && cat "$dir/err-$k.txt" >&2
[ -f "$dir/sig-$k.txt" ] && kill -TERM $$
exit "$(cat "$dir/rc-$k.txt" 2>/dev/null || echo 0)"
"""

EXCLUDED_ROOTS = ("Darkraise.Imaging", "Darkraise.Data", "Darkraise.Win32UI.Imaging")
NAME = re.compile(r"Darkraise(?:\.\w+)+")
NAMESPACE = re.compile(r"^\s*namespace\s+([\w.]+)", re.MULTILINE)


def cs_files(base, skipped):
    if not base.is_dir():
        return []
    found = []
    for path in sorted(base.rglob("*.cs")):
        parts = path.relative_to(base).parts[:-1]
        if not parts or parts[0] not in skipped:
            if "bin" not in parts and "obj" not in parts:
                found.append(path)
    return found


def named_members(text, members):
    names = set()
    for token in NAME.findall(text):
        for member in members:
            if token == member or token.startswith(member + "."):
                names.add(member)
    return names


def reaching_files(root):
    """(the namespaces that reach the excluded code, {path: names} for each Win32UI or scene file naming one)."""
    members = set(EXCLUDED_ROOTS)
    sources = cs_files(root / "src/Darkraise", ("Imaging", "Data"))
    core = [(path, path.read_text(encoding="utf-8", errors="replace")) for path in sources]
    grown = True
    while grown:
        grown = False
        for _, text in core:
            declared = NAMESPACE.search(text)
            if declared and declared.group(1) not in members and named_members(text, members):
                members.add(declared.group(1))
                grown = True
    reaching = {}
    win32 = root / "src/Darkraise.Win32UI"
    # The WebView and its builder draw pages whose images the engine decodes; no fixed scene shows one (webview plan,
    # decision 9).
    checked = [
        path
        for path in cs_files(win32, ("Imaging",))
        if not path.relative_to(win32).as_posix().startswith(("Controls/Web/", "Builder/WebViewBuilder.cs"))
    ]
    checked += cs_files(root / "tests/Darkraise.Win32UI.Scenes", ())
    for path in checked:
        names = named_members(path.read_text(encoding="utf-8", errors="replace"), members)
        if names:
            reaching[path.relative_to(root).as_posix()] = sorted(names)
    return members, reaching


class SceneBudgetsGateTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.dir = Path(tmp.name)
        fake = self.dir / "tools" / "ci-dispatch.sh"
        fake.parent.mkdir()
        fake.write_text(FAKE, encoding="utf-8")
        fake.chmod(0o755)

    def call(self, k, out=None, err=None, rc=0, sig=False):
        if isinstance(out, bytes):
            (self.dir / f"out-{k}.txt").write_bytes(out)
        elif out is not None:
            (self.dir / f"out-{k}.txt").write_text(out, encoding="utf-8")
        if err is not None:
            (self.dir / f"err-{k}.txt").write_text(err, encoding="utf-8")
        if sig:
            (self.dir / f"sig-{k}.txt").write_text("", encoding="utf-8")
        (self.dir / f"rc-{k}.txt").write_text(str(rc), encoding="utf-8")

    def run_gate(self):
        env = dict(os.environ, CI_DISPATCH_BRANCH="feat/x")
        return subprocess.run(
            [sys.executable, str(SCRIPT), "--repo", str(self.dir)], capture_output=True, text=True, env=env, timeout=60
        )

    def calls(self):
        log = self.dir / "calls.log"
        if not log.exists():
            return []
        return [line.split("\t") for line in log.read_text(encoding="utf-8").splitlines()]

    def lines(self, result):
        return result.stdout.splitlines()

    def test_output_that_is_not_utf8_passes_through(self):
        self.call(1, out=b"log \xff\xfe bytes\n" + OVER.encode(), rc=1)
        self.call(2, out=b"\xff\n", rc=0)
        result = self.run_gate()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(len(self.calls()), 2)
        self.assertEqual(self.lines(result)[-1], "scene budgets: within on the rerun (first run over)")

    def test_within(self):
        self.call(1, out="run ok\n", rc=0)
        result = self.run_gate()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.calls(), [ARGS + ["feat/x"]])
        lines = self.lines(result)
        self.assertEqual(lines[-1], "scene budgets: within")
        self.assertIn("run ok", lines[:-1])

    def test_over_then_within(self):
        self.call(1, out=OVER, rc=1)
        self.call(2, rc=0)
        result = self.run_gate()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.calls(), [ARGS + ["feat/x"]] * 2)
        lines = self.lines(result)
        self.assertIn("scene budgets: over on the first run, dispatching once more", lines)
        self.assertEqual(lines[-1], "scene budgets: within on the rerun (first run over)")
        self.assertLess(lines.index("scene budgets: over on the first run, dispatching once more"), len(lines) - 1)

    def test_over_twice(self):
        self.call(1, out=OVER, rc=1)
        self.call(2, out=OVER, rc=1)
        self.call(3, rc=0)
        result = self.run_gate()
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertEqual(len(self.calls()), 2)
        self.assertEqual(self.lines(result)[-1], "scene budgets: over twice")

    def test_other_failures_are_not_rerun(self):
        cases = [
            ("a failed step", dict(out="step 'Scene budgets' concluded success in no job\n", rc=1), 1, 1),
            ("exit 2", dict(rc=2), 2, 2),
            ("over only on stderr", dict(err=OVER, rc=1), 1, 1),
            # Git Bash reports a death by SIGTERM as exit 15 << 8, which the gate passes through as a failure.
            ("a signal", dict(out="started\n", sig=True), *((3840, 3840) if os.name == "nt" else (-15, 1))),
        ]
        for name, call, shown, code in cases:
            with self.subTest(case=name):
                for leftover in self.dir.glob("*.txt"):
                    leftover.unlink()
                (self.dir / "calls.log").unlink(missing_ok=True)
                self.call(1, **call)
                self.call(2, rc=0)
                result = self.run_gate()
                self.assertEqual(result.returncode, code, result.stdout + result.stderr)
                self.assertEqual(len(self.calls()), 1)
                self.assertEqual(self.lines(result)[-1], f"scene budgets: dispatch failed (exit {shown})")

    def test_second_dispatch_failure(self):
        for name, second, code in (
            ("exit 2", dict(rc=2), 2),
            ("exit 1 without an over line", dict(out="step 'Fixed scenes' failed\n", rc=1), 1),
        ):
            with self.subTest(case=name):
                for leftover in self.dir.glob("*.txt"):
                    leftover.unlink()
                (self.dir / "calls.log").unlink(missing_ok=True)
                self.call(1, out=OVER, rc=1)
                self.call(2, **second)
                self.call(3, rc=0)
                result = self.run_gate()
                self.assertEqual(result.returncode, code, result.stdout + result.stderr)
                self.assertEqual(len(self.calls()), 2)
                self.assertEqual(self.lines(result)[-1], f"scene budgets: dispatch failed (exit {code})")


def load_gate():
    spec = importlib.util.spec_from_file_location("scene_budgets", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class WindowsBashTests(unittest.TestCase):
    def setUp(self):
        self.gate = load_gate()
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name) / "Git"
        self.exec_path = self.root / "ucrt64" / "libexec" / "git-core"
        self.exec_path.mkdir(parents=True)

    def add(self, relative):
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(b"")
        return path

    def test_git_bash_is_bin_bash_under_the_git_root(self):
        self.add("usr/bin/bash.exe")
        bash = self.add("bin/bash.exe")
        self.assertEqual(self.gate.git_bash(str(self.exec_path)), bash)

    def test_git_bash_is_none_without_bin_bash(self):
        self.add("usr/bin/bash.exe")
        self.assertIsNone(self.gate.git_bash(str(self.exec_path)))
        self.assertIsNone(self.gate.git_bash("git-core"))

    def test_windows_starts_the_script_through_git_bash(self):
        bash = self.add("bin/bash.exe")
        repo = Path(tempfile.gettempdir()) / "repo"
        command = self.gate.dispatch_command(repo, True, find_bash=lambda: bash)
        self.assertEqual(command, [str(bash), (repo / "tools" / "ci-dispatch.sh").as_posix(), *ARGS])

    def test_other_systems_start_the_script_itself(self):
        repo = Path(tempfile.gettempdir()) / "repo"
        command = self.gate.dispatch_command(repo, False, find_bash=lambda: self.fail("no bash lookup off Windows"))
        self.assertEqual(command, [str(repo / "tools" / "ci-dispatch.sh"), *ARGS])

    def test_windows_without_git_bash_dispatches_nothing(self):
        self.assertIsNone(self.gate.dispatch_command(Path("repo"), True, find_bash=lambda: None))

    @unittest.skipUnless(os.name == "nt", "the installed Git for Windows exists only on Windows")
    def test_the_installed_git_has_a_bash(self):
        bash = self.gate.windows_bash()
        self.assertIsNotNone(bash)
        self.assertNotIn("system32", str(bash).lower())


class ExcludedFoldersGuardTests(unittest.TestCase):
    def test_guard_reports_a_reaching_file(self):
        reached = {"tests/Darkraise.Win32UI.Scenes/S.cs": ["Darkraise.IO"]}
        for using, expected in (("using Darkraise.IO;\n", reached), ("", {})):
            with self.subTest(using=using), tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                (root / "src/Darkraise/IO").mkdir(parents=True)
                core = "using Darkraise.Imaging;\nnamespace Darkraise.IO;\n"
                (root / "src/Darkraise/IO/A.cs").write_text(core, encoding="utf-8")
                (root / "tests/Darkraise.Win32UI.Scenes").mkdir(parents=True)
                scene = root / "tests/Darkraise.Win32UI.Scenes/S.cs"
                scene.write_text(using + "namespace Scenes;\n", encoding="utf-8")
                members, reaching = reaching_files(root)
                self.assertIn("Darkraise.IO", members)
                self.assertEqual(reaching, expected)

    def test_scenes_reach_no_excluded_namespace(self):
        members, reaching = reaching_files(ROOT)
        self.assertEqual(reaching, {})
        self.assertIn("Darkraise.IO", members)


if __name__ == "__main__":
    unittest.main()
