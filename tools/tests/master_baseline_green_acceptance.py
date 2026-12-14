"""Acceptance QA tests for the master baseline green spec (docs/dforge/specs/2026-12-11-master-baseline-green-design.md).

A4's fixture test and A5 are C# tests: tests/Darkraise.Acceptance.Tests/Imaging/Formats/master-baseline-green.acceptance.cs. A9 (a push run
of the branch) has no surface a checkout can reach and is not tested here; the push-run half of A7 likewise.

Kept out of `tools/tests/test_*.py` on purpose, as core_suite_migration_acceptance.py is: CI's "Tool tests" step discovers
`test_*.py`, and these tests build and run the core suites under the memory cap, run other tool tests (one of which discovers
the whole folder) and clone the repository. Run one at a time, e.g.:
    python3 -m unittest tools/tests/master_baseline_green_acceptance.py -k a10 -v

Environment:
  QA_RUNTIME_10_0_16   a folder holding a `dotnet` host and the 10.0.16 shared frameworks only (A4's second runtime)
  QA_LFS_ROOT          a checkout of this repository whose commit-gate LFS objects are fetched (A8's fetched half)
  QA_A10_END           the range end A10 judges (default: the epic's tip, so later commits are not judged as its own)
"""

import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CAP = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--"]
DOTNET = shutil.which("dotnet") is not None
NESTED = os.environ.get("QA_MBG_NESTED") == "1"
XUNIT_BIN = "tests/Darkraise.Tests/bin/Debug/net10.0"

# The epic's own range: the commit before its first one, and its tip.
EPIC_BASE = "825d0d552"
EPIC_TIP = "cec3e05f3"

QA_CLASSES = "|".join(
    f"FullyQualifiedName~{name}"
    for name in (
        "SimpleFormatsQaAcceptanceTests",
        "PngApngQaAcceptanceTests",
        "WebPCodecQaAcceptanceTests",
        "GifCodecQaAcceptanceTests",
    )
)

AUTHOR = {
    "GIT_AUTHOR_NAME": "qa",
    "GIT_AUTHOR_EMAIL": "qa@example.invalid",
    "GIT_COMMITTER_NAME": "qa",
    "GIT_COMMITTER_EMAIL": "qa@example.invalid",
}


def capped(command):
    if shutil.which("systemd-run") and subprocess.run([*CAP, "true"], capture_output=True, timeout=60).returncode == 0:
        return [*CAP, *command]
    return command


def run(command, seconds, cwd=ROOT, env=None, check_cap=False):
    merged = {**os.environ, "QA_MBG_NESTED": "1", **(env or {})}
    return subprocess.run(
        capped(command) if check_cap else command,
        cwd=cwd,
        env=merged,
        capture_output=True,
        encoding="utf-8",
        errors="replace",
        timeout=seconds,
    )


def git(cwd, *args, env=None, input=None, check=True):
    result = subprocess.run(
        ["git", *args],
        cwd=cwd,
        env={**os.environ, **AUTHOR, "GIT_LFS_SKIP_SMUDGE": "1", **(env or {})},
        capture_output=True,
        encoding="utf-8",
        errors="replace",
        input=input,
        timeout=600,
    )
    if check and result.returncode != 0:
        raise AssertionError(f"git {' '.join(args)}: {result.stderr}")
    return result.stdout


def text(result):
    return f"exit {result.returncode}\n{result.stdout[-6000:]}\n{result.stderr[-3000:]}"


def summary(output):
    """The (total, failed, succeeded, skipped) line of a Microsoft Testing Platform run."""
    values = {key: int(re.search(rf"^\s+{key}: (\d+)", output, re.M).group(1)) for key in ("total", "failed", "succeeded", "skipped")}
    return values["total"], values["failed"], values["succeeded"], values["skipped"]


def failed_tests(output):
    return {re.sub(r" \(\d+ms\)$", "", line[len("failed ") :]) for line in output.splitlines() if line.startswith("failed ")}


def scratch_commit(repo, parent, files, message):
    """A commit on top of parent that adds files ({path: content}), built without touching the work tree or any ref."""
    index = tempfile.mktemp(prefix="qa-index-")
    env = {"GIT_INDEX_FILE": index}
    try:
        git(repo, "read-tree", parent, env=env)
        for path, content in files.items():
            blob = git(repo, "hash-object", "-w", "--stdin", input=content).strip()
            git(repo, "update-index", "--add", "--cacheinfo", f"100644,{blob},{path}", env=env)
        tree = git(repo, "write-tree", env=env).strip()
        return git(repo, "commit-tree", tree, "-p", parent, "-m", message).strip()
    finally:
        if os.path.exists(index):
            os.remove(index)


def scratch_clone(workdir):
    """A local clone at this checkout's HEAD with no LFS download, and the built Darkraise.Tests copied in."""
    clone = os.path.join(workdir, "clone")
    head = git(ROOT, "rev-parse", "HEAD").strip()
    git(workdir, "clone", "-q", "--local", "--no-checkout", ROOT, clone)
    git(clone, "checkout", "-q", "--detach", head)
    return clone, head


NEW_PROJECT = '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>\n</Project>\n'
UNDOCUMENTED = "namespace Darkraise;\n\npublic sealed class QaScratchUndocumented\n{\n    public int Value { get; set; }\n}\n"
SCRATCH_FILES = {
    "tests/QaScratch/QaScratch.csproj": NEW_PROJECT,
    "src/Darkraise/QaScratch/QaScratchUndocumented.cs": UNDOCUMENTED,
}


@unittest.skipUnless(DOTNET, "dotnet is needed")
@unittest.skipIf(NESTED, "run by another test of this module")
class SuiteStatements(unittest.TestCase):

    def test_a2_a_project_and_an_undocumented_public_type_added_on_a_branch_turn_no_qa_test_red(self):
        workdir = tempfile.mkdtemp(prefix="qa-a2-")
        try:
            clone, head = scratch_clone(workdir)
            shutil.copytree(os.path.join(ROOT, XUNIT_BIN), os.path.join(clone, XUNIT_BIN), symlinks=True)
            exe = os.path.join(clone, XUNIT_BIN, "Darkraise.Tests")
            command = [exe, "--filter", QA_CLASSES, "--progress", "off"]

            baseline = run(command, 1500, cwd=clone, check_cap=True)
            self.assertGreater(summary(baseline.stdout)[2], 2000, text(baseline))
            before = failed_tests(baseline.stdout)

            scratch = scratch_commit(clone, head, SCRATCH_FILES, "scratch: a project and an undocumented public type")
            git(clone, "checkout", "-q", "--detach", scratch)
            self.assertTrue(os.path.isfile(os.path.join(clone, "tests/QaScratch/QaScratch.csproj")))
            self.assertTrue(os.path.isfile(os.path.join(clone, "src/Darkraise/QaScratch/QaScratchUndocumented.cs")))

            after = run(command, 1500, cwd=clone, check_cap=True)
            self.assertEqual(summary(baseline.stdout)[0], summary(after.stdout)[0])
            self.assertEqual(set(), failed_tests(after.stdout) - before, text(after))
        finally:
            shutil.rmtree(workdir, ignore_errors=True)

    def test_a3_each_epic_scoped_check_fails_against_a_scratch_range_holding_its_own_fault(self):
        workdir = tempfile.mkdtemp(prefix="qa-a3-")
        try:
            clone, head = scratch_clone(workdir)
            simple = os.path.join(clone, "tests/Darkraise.Acceptance.Tests/Imaging/simple-formats-qa.acceptance.cs")
            png = os.path.join(clone, "tests/Darkraise.Acceptance.Tests/Imaging/png-apng-qa.acceptance.cs")
            with open(simple, encoding="utf-8") as handle:
                simple_source = handle.read()
            with open(png, encoding="utf-8") as handle:
                png_source = handle.read()
            simple_end = re.search(r'public const string End = "([0-9a-f]{40})";', simple_source).group(1)
            png_end = re.search(r'public const string End = "([0-9a-f]{40})";', png_source).group(1)

            simple_scratch = scratch_commit(clone, simple_end, {"tests/QaScratch/QaScratch.csproj": NEW_PROJECT}, "scratch project")
            png_scratch = scratch_commit(
                clone, png_end, {"src/Darkraise/QaScratch/QaScratchUndocumented.cs": UNDOCUMENTED}, "scratch public type"
            )
            with open(simple, "w", encoding="utf-8") as handle:
                handle.write(simple_source.replace(simple_end, simple_scratch))
            with open(png, "w", encoding="utf-8") as handle:
                handle.write(png_source.replace(png_end, png_scratch))

            build = run(
                ["dotnet", "build", "tests/Darkraise.Tests/Darkraise.Tests.csproj", "-c", "Debug", "--disable-build-servers", "-m:2", "--nologo", "-v", "q"],
                1700,
                cwd=clone,
                check_cap=True,
            )
            self.assertEqual(0, build.returncode, text(build))
            exe = os.path.join(clone, XUNIT_BIN, "Darkraise.Tests")
            result = run(
                [
                    exe,
                    "--filter",
                    "FullyQualifiedName~SimpleFormatsQaAcceptanceTests.a29_no_project|FullyQualifiedName~PngApngQaAcceptanceTests.a27_every",
                    "--progress",
                    "off",
                ],
                1500,
                cwd=clone,
                check_cap=True,
            )
            failed = failed_tests(result.stdout)
            self.assertTrue(
                any("SimpleFormatsQaAcceptanceTests.a29_no_project" in name for name in failed), f"a29 stayed green\n{text(result)}"
            )
            self.assertTrue(
                any("PngApngQaAcceptanceTests.a27_every_added_public_declaration_has_a_doc_comment" in name for name in failed),
                f"a27 stayed green\n{text(result)}",
            )
            self.assertIn("QaScratch.csproj", result.stdout)
            self.assertIn("QaScratchUndocumented.cs", result.stdout)
        finally:
            shutil.rmtree(workdir, ignore_errors=True)

    def _run_mimetype_test(self, dotnet_root):
        filt = "FullyQualifiedName~MalformedCorpusTests.MimetypeDeclaresUndersized_RejectedByReadCappedOvershootGuard|FullyQualifiedName~MasterBaselineGreenAcceptance.a4"
        env = {"DOTNET_ROOT": dotnet_root} if dotnet_root else {}
        return run([os.path.join(ROOT, XUNIT_BIN, "Darkraise.Tests"), "--filter", filt, "--progress", "off"], 600, env=env, check_cap=True)

    def test_a4_the_mimetype_test_passes_on_runtime_10_0_15(self):
        result = self._run_mimetype_test(None)
        self.assertEqual(0, result.returncode, text(result))
        self.assertEqual((2, 0, 2, 0), summary(result.stdout), text(result))

    def test_a4_the_mimetype_test_passes_on_runtime_10_0_16(self):
        private = os.environ.get("QA_RUNTIME_10_0_16")
        if not private:
            self.skipTest("QA_RUNTIME_10_0_16 names a folder with the 10.0.16 runtime")
        runtimes = subprocess.run([os.path.join(private, "dotnet"), "--list-runtimes"], capture_output=True, text=True).stdout
        self.assertIn("Microsoft.NETCore.App 10.0.16", runtimes)
        self.assertNotIn("Microsoft.NETCore.App 10.0.15", runtimes)
        result = self._run_mimetype_test(private)
        self.assertEqual(0, result.returncode, text(result))
        self.assertEqual((2, 0, 2, 0), summary(result.stdout), text(result))


MODULES = [
    # (module, selectors, rows)
    ("tools.tests.core_suite_migration_acceptance", ["-k", "A3_", "-k", "A4_", "-k", "A7_", "-k", "A9_"], "row 6"),
    ("tools.tests.test_jpeg_codec_acceptance", ["-k", "a1"], "row 8"),
    ("tools.tests.test_data_base_exit", [], "row 9"),
    ("tools.tests.test_data_base_exit_acceptance", ["-k", "A18", "-k", "A19"], "row 9"),
    ("tools.tests.test_simple_generate", [], "row 10"),
]
LFS_POINTER = b"version https://git-lfs.github.com/spec/v1"


def is_pointer(path):
    with open(path, "rb") as handle:
        return handle.readline().rstrip(b"\r\n") == LFS_POINTER


@unittest.skipIf(NESTED, "run by another test of this module")
class ToolTestRows(unittest.TestCase):
    def run_module(self, root, module, selectors):
        return run([sys.executable, "-m", "unittest", module, "-v", *selectors], 3000, cwd=root)

    def test_a8_every_tool_test_of_rows_6_to_10_passes_or_skips_naming_the_fetch(self):
        pointers_seen = False
        for module, selectors, row in MODULES:
            with self.subTest(module=module, row=row):
                result = self.run_module(ROOT, module, selectors)
                self.assertEqual(0, result.returncode, text(result))
                self.assertRegex(result.stderr, r"\nOK( \(skipped=\d+\))?\n", text(result))
                for line in result.stderr.splitlines():
                    if "skipped" in line and " ... " in line:
                        if "LFS" in line or "fetch" in line:
                            pointers_seen = True
                            self.assertIn("git lfs pull", line, "a skip for unfetched objects must name the fetch")
        crate = os.path.join(ROOT, "tests/assets/verification/conformance/png/cases/basn6a08.png")
        if os.path.isfile(crate) and is_pointer(crate):
            self.assertTrue(pointers_seen, "the inputs are pointers here: rows 8 and 10 must skip naming the fetch")

    def test_a8_rows_8_and_10_pass_without_skipping_where_the_lfs_objects_are_fetched(self):
        fetched = os.environ.get("QA_LFS_ROOT")
        if not fetched:
            self.skipTest("QA_LFS_ROOT names a checkout with the commit gate's LFS objects fetched")
        self.assertFalse(is_pointer(os.path.join(fetched, "tests/assets/verification/conformance/png/cases/basn6a08.png")))
        for module, selectors, row in MODULES:
            if row not in ("row 8", "row 10"):
                continue
            with self.subTest(module=module, row=row):
                result = self.run_module(fetched, module, selectors)
                self.assertEqual(0, result.returncode, text(result))
                self.assertNotIn("skipped", result.stderr.splitlines()[-1], text(result))
                self.assertNotRegex(result.stderr, r"\.\.\. skipped", text(result))


SKIP_MARKERS = re.compile(r"\bSkip\b|Assert\.Skip|SkipWhen|skipTest|skipUnless|skipIf|unittest\.skip|\[Ignore|xfail|expectedFailure")
ASSERTION = re.compile(r"\bAssert\.|\bself\.assert|^\s*assert\b|\bAssert\(")
TEST_METHOD = re.compile(r"^\s*(?:public\s+)?(?:async\s+)?(?:Task|void)\s+([A-Za-z_]\w*)\s*\(|^\s*def\s+(test\w*)\s*\(")


@unittest.skipIf(NESTED, "run by another test of this module")
class RangeStatements(unittest.TestCase):
    @staticmethod
    def end():
        return os.environ.get("QA_A10_END", EPIC_TIP)

    def commits(self, end):
        return git(ROOT, "rev-list", "--reverse", f"{EPIC_BASE}..{end}").split()

    SCOPE = ["tests", "tools/tests"]

    def test_a10_no_test_file_or_test_method_is_deleted(self):
        end = self.end()
        deleted = git(ROOT, "diff", "--no-renames", "--diff-filter=D", "--name-only", EPIC_BASE, end, "--", *self.SCOPE).split()
        self.assertEqual([], deleted, "a test file was deleted")

        touched = git(ROOT, "diff", "--name-only", "--diff-filter=M", EPIC_BASE, end, "--", *self.SCOPE).split()
        for path in touched:
            if not path.endswith((".cs", ".py")):
                continue
            names = []
            for revision in (EPIC_BASE, end):
                found = set()
                for line in git(ROOT, "show", f"{revision}:{path}").splitlines():
                    match = TEST_METHOD.match(line)
                    if match:
                        found.add(match.group(1) or match.group(2))
                names.append(found)
            self.assertEqual(set(), names[0] - names[1], f"{path} lost a test method")

    def test_a10_the_only_skip_added_is_the_unfetched_lfs_skip_naming_the_fetch(self):
        added = [
            line
            for line in git(ROOT, "diff", "-U0", EPIC_BASE, self.end(), "--", *self.SCOPE).splitlines()
            if line.startswith("+") and not line.startswith("+++") and SKIP_MARKERS.search(line)
        ]
        # The gif and webp range checks skip when a revision is missing from the clone: that replaced a silent pass and
        # fires only in a shallow clone (register 2026-12-11-master-baseline-green row 17).
        stray = [line for line in added if "LFS_SKIP" not in line and "not in this clone\")" not in line]
        self.assertEqual([], stray, "a Skip was added that is not the skip of an unfetched LFS input naming the fetch")

    def test_a10_a_commit_that_changes_an_assertion_has_a_body_naming_why(self):
        end = self.end()
        for commit in self.commits(end):
            removed = [
                line
                for line in git(ROOT, "show", "--format=", "-U0", commit, "--", *self.SCOPE).splitlines()
                if line.startswith("-") and not line.startswith("---") and ASSERTION.search(line)
            ]
            if not removed:
                continue
            body = git(ROOT, "log", "-1", "--format=%b", commit).strip()
            self.assertTrue(body, f"{commit} changes an assertion and has no commit body")

    def test_a10_the_lfs_skip_names_the_fetch(self):
        for path in ("tools/tests/test_jpeg_codec_acceptance.py", "tools/tests/test_simple_generate.py"):
            with open(os.path.join(ROOT, path), encoding="utf-8") as handle:
                source = handle.read()
            self.assertRegex(source, r"LFS_SKIP = .*git lfs pull")


class SuppressionGuard(unittest.TestCase):
    """A11: core_suite_migration A3 against host files written into a scratch repository holding a copy of the module."""

    @staticmethod
    def a3(files):
        workdir = tempfile.mkdtemp(prefix="qa-a11-")
        try:
            os.makedirs(os.path.join(workdir, "tools/tests"))
            shutil.copy(os.path.join(ROOT, "tools/tests/core_suite_migration_acceptance.py"), os.path.join(workdir, "tools/tests"))
            for path, content in files.items():
                os.makedirs(os.path.dirname(os.path.join(workdir, path)), exist_ok=True)
                with open(os.path.join(workdir, path), "w", encoding="utf-8") as handle:
                    handle.write(content)
            git(workdir, "init", "-q")
            git(workdir, "add", "-A")
            result = subprocess.run(
                [sys.executable, "-m", "unittest", "tools.tests.core_suite_migration_acceptance", "-k", "test_A3_host_has_no_suppression"],
                cwd=workdir,
                capture_output=True,
                encoding="utf-8",
                timeout=300,
                env={**os.environ, "QA_MBG_NESTED": "1"},
            )
            return result
        finally:
            shutil.rmtree(workdir, ignore_errors=True)

    HOST_FILE = "tests/Darkraise.Core.Tests/Scratch/ScratchTests.cs"

    def test_a11_a_trim_aot_ca2_or_syslib_suppression_in_the_host_still_fails_a3(self):
        cases = {
            "pragma IL": "#pragma warning disable IL2026\npublic class T { }\n",
            "pragma AOT": "#pragma warning disable IL3050\npublic class T { }\n",
            "pragma CA2": "#pragma warning disable CA2000\npublic class T { }\n",
            "pragma SYSLIB": "#pragma warning disable SYSLIB0011\npublic class T { }\n",
            "pragma restore": "#pragma warning restore IL2026\npublic class T { }\n",
            "SuppressMessage trim": '[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026")]\npublic class T { }\n',
            "SuppressMessage CA2": '[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects")]\npublic class T { }\n',
            "SuppressMessage SYSLIB": '[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "SYSLIB0011")]\npublic class T { }\n',
            "SuppressMessage AOT": '[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050")]\npublic class T { }\n',
        }
        for name, source in cases.items():
            with self.subTest(case=name):
                result = self.a3({self.HOST_FILE: source})
                self.assertNotEqual(0, result.returncode, f"{name} did not fail A3\n{result.stderr}")
                self.assertIn("ScratchTests.cs", result.stderr)

    def test_a11_a_cs0618_suppression_around_an_obsolete_api_no_longer_fails_a3(self):
        cases = {
            "pragma": "#pragma warning disable CS0618\nvar x = Obsolete.Call();\n#pragma warning restore CS0618\n",
            "SuppressMessage": '[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CS0618")]\npublic class T { }\n',
        }
        for name, source in cases.items():
            with self.subTest(case=name):
                result = self.a3({self.HOST_FILE: source})
                self.assertEqual(0, result.returncode, f"{name} failed A3\n{result.stderr}")

    def test_a11_a_clean_host_passes_a3(self):
        result = self.a3({self.HOST_FILE: "public class T { }\n"})
        self.assertEqual(0, result.returncode, result.stderr)


if __name__ == "__main__":
    unittest.main()
