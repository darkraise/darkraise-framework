"""Acceptance tests for the testing framework spec, written independently from its statements (QA seat).

Run: python3 -m unittest discover -s tools/tests -p test_testing_framework_qa_acceptance.py
"""

import os
import re
import subprocess
import unittest
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
BASE = "081837f2a"


def path(relative):
    return os.path.join(ROOT, relative)


def read(relative):
    with open(path(relative), encoding="utf-8") as handle:
        return handle.read()


def git(*args):
    return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, text=True, check=True, timeout=60).stdout


def branch_base():
    """The newest commit of master this branch contains.

    A CI checkout may have no local master, or a stale one left by a reused workspace, and a dev checkout may have a
    stale origin/master, so the newest merge base of the two wins.
    """
    bases = []
    for ref in ("master", "origin/master"):
        found = subprocess.run(
            ["git", "rev-parse", "--verify", "--quiet", ref + "^{commit}"], cwd=ROOT, capture_output=True, timeout=60
        )
        if found.returncode == 0:
            bases.append(git("merge-base", ref, "HEAD").strip())
    if not bases:
        raise AssertionError("neither master nor origin/master exists in this checkout")
    newest = bases[0]
    for base in bases[1:]:
        ancestor = subprocess.run(["git", "merge-base", "--is-ancestor", newest, base], cwd=ROOT, timeout=60)
        if ancestor.returncode == 0:
            newest = base
    return newest


def branch_changes(paths):
    """The branch's own commits that change paths, plus any uncommitted change to them.

    origin/master can lag the local master the branch merged, so a diff against a fork point would count that master's
    changes as the branch's. The branch's own line is its first-parent chain: each merge is compared with its second
    (master) side, any other commit with its parent.
    """
    changed = []
    for commit in git("rev-list", "--first-parent", branch_base() + "..HEAD").split():
        parents = git("rev-list", "--parents", "-n", "1", commit).split()[1:]
        side = parents[1] if len(parents) > 1 else parents[0]
        if git("diff", "--name-only", side, commit, "--", *paths).strip():
            changed.append(commit)
    if git("diff", "--name-only", "HEAD", "--", *paths).strip():
        changed.append("the working tree")
    return changed


def source_files(folder, suffixes):
    found = []
    for directory, names, files in os.walk(path(folder)):
        names[:] = [name for name in names if name not in ("bin", "obj")]
        for file in files:
            if file.endswith(suffixes):
                found.append(os.path.join(directory, file))
    return sorted(found)


class ProjectShape(unittest.TestCase):
    def test_a1_project_files_declare_what_the_spec_states(self):
        testing = ET.parse(path("src/Darkraise.Testing/Darkraise.Testing.csproj")).getroot()
        generators = ET.parse(path("src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj")).getroot()
        win32ui = ET.parse(path("src/Darkraise.Win32UI.Generators/Darkraise.Win32UI.Generators.csproj")).getroot()

        def prop(root, name):
            values = [element.text for element in root.iter(name)]
            return values[-1] if values else None

        self.assertEqual("net10.0", prop(testing, "TargetFramework"))
        self.assertEqual([], list(testing.iter("PackageReference")))
        self.assertEqual([], list(testing.iter("ProjectReference")))
        self.assertEqual("true", prop(testing, "IsAotCompatible"))
        self.assertEqual("true", prop(testing, "TreatWarningsAsErrors"))
        self.assertEqual("latest-recommended", prop(testing, "AnalysisLevel"))

        self.assertEqual("netstandard2.0", prop(generators, "TargetFramework"))
        ours = {(e.get("Include"), e.get("Version")) for e in generators.iter("PackageReference")}
        theirs = {(e.get("Include"), e.get("Version")) for e in win32ui.iter("PackageReference")}
        self.assertTrue(ours, "the generator declares its Roslyn packages")
        self.assertTrue(ours <= theirs, f"packages the Win32UI generator lacks: {ours - theirs}")

        solution = read("Darkraise Framework.slnx")
        gates = read("tools/gates/src-projects.txt").splitlines()
        for project in (
            "src/Darkraise.Testing/Darkraise.Testing.csproj",
            "src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj",
        ):
            self.assertIn(f'Path="{project}"', solution)
            self.assertIn(project, gates)

    def test_a2_no_other_src_project_references_the_framework(self):
        offenders = []
        for project in source_files("src", (".csproj", ".props", ".targets")):
            relative = os.path.relpath(project, ROOT).replace(os.sep, "/")
            if relative.startswith(("src/Darkraise.Testing/", "src/Darkraise.Testing.Generators/")):
                continue
            with open(project, encoding="utf-8") as handle:
                if "Darkraise.Testing" in handle.read():
                    offenders.append(relative)
        self.assertEqual([], offenders)

    def test_a2_the_runtime_project_names_no_foreign_assembly(self):
        root = ET.parse(path("src/Darkraise.Testing/Darkraise.Testing.csproj")).getroot()
        self.assertEqual([], list(root.iter("Reference")))
        self.assertEqual([], list(root.iter("PackageReference")))
        self.assertEqual([], list(root.iter("ProjectReference")))
        self.assertEqual([], list(root.iter("FrameworkReference")))

    def test_a27_cs1591_is_an_error_in_both_projects(self):
        for folder in ("src/Darkraise.Testing", "src/Darkraise.Testing.Generators"):
            text = read(f"{folder}/.editorconfig")
            self.assertRegex(text, r"dotnet_diagnostic\.CS1591\.severity\s*=\s*error")

    def test_a35_no_il_suppression_in_the_framework_or_the_core_tests(self):
        files = source_files("src/Darkraise.Testing", (".csproj", ".props", ".cs")) + source_files(
            "tests/Darkraise.Core.Tests", (".csproj", ".props", ".cs")
        )
        files.append(path("tests/Directory.Build.props"))
        for file in files:
            with open(file, encoding="utf-8") as handle:
                text = handle.read()
            for match in re.finditer(r"<(NoWarn|WarningsNotAsErrors)>(.*?)</\1>", text, re.S):
                self.assertIsNone(re.search(r"\bIL[23]\d{3}\b", match.group(2)), f"{file}: {match.group(0)}")
            self.assertNotRegex(text, r"assembly:\s*(System\.Diagnostics\.CodeAnalysis\.)?UnconditionalSuppressMessage", file)


class SliceMove(unittest.TestCase):
    def test_a20_the_slice_moved_and_names_no_xunit(self):
        names = git("ls-tree", "-r", "--name-only", BASE, "tests/Darkraise.Tests/IO", "tests/Darkraise.Tests/Text").split()
        names = [n for n in names if n.endswith(".cs")]
        self.assertEqual(24, len(names))
        for name in names:
            moved = name.replace("tests/Darkraise.Tests/", "tests/Darkraise.Core.Tests/", 1)
            self.assertTrue(os.path.isfile(path(moved)), f"{moved} is missing")
        for old in ("tests/Darkraise.Tests/IO", "tests/Darkraise.Tests/Text"):
            leftovers = source_files(old, (".cs",)) if os.path.isdir(path(old)) else []
            self.assertEqual([], leftovers)
        for file in source_files("tests/Darkraise.Core.Tests", (".cs", ".csproj")):
            with open(file, encoding="utf-8") as handle:
                self.assertNotIn("Xunit", handle.read(), file)

    def test_a20_the_workflow_minimum_equals_the_registered_slice_count(self):
        register = read("docs/dforge/registers/2026-11-30-testing-framework.md")
        recorded = re.search(r"xUnit listed (\d+) cases for IO and Text", register)
        self.assertIsNotNone(recorded)
        for workflow in ("portable-tests.yml", "ci.yml"):
            minimums = [
                re.search(r"--minimum-expected-tests (\d+)", line).group(1)
                for line in read(f".github/workflows/{workflow}").splitlines()
                if "--minimum-expected-tests" in line and ("core-tests" in line or "tests_exe" in line)
            ]
            self.assertTrue(minimums, workflow)
            for value in minimums:
                self.assertEqual(recorded.group(1), value, workflow)


class Workflows(unittest.TestCase):
    def steps(self, workflow, job=None):
        text = read(f".github/workflows/{workflow}")
        if job is not None:
            text = re.split(rf"^  {job}:\s*$", text, flags=re.M)[1]
            text = re.split(r"^  [a-z][a-z0-9-]*:\s*$", text, flags=re.M)[0]
        parts = re.split(r"^\s+- name: ", text, flags=re.M)[1:]
        return {part.splitlines()[0].strip(): part for part in parts}

    def test_a22_the_pool_job_builds_runs_publishes_runs_and_compares(self):
        steps = self.steps("portable-tests.yml", "linux")
        self.assertIn("dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj", steps["Build the framework tests"])
        jit = steps["Framework tests (JIT)"]
        self.assertIn("darkraise-core-tests.dll", jit)
        publish = steps["Publish the framework tests"]
        self.assertIn("dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj", publish)
        self.assertIn("-r linux-x64", publish)
        self.assertNotRegex(publish, r"NoWarn|TrimmerSingleWarn|-p:.*(IL2|IL3)|warnaserror-")
        native = steps["Framework tests (linux-x64)"]
        self.assertIn("/darkraise-core-tests", native)
        agree = steps["Framework runs agree"]
        self.assertIn("--same-counts", agree)
        self.assertRegex(agree, r"cmp\s+\S*core-tests\.list\S*\s+\S*core-tests-aot\.list")
        order = list(steps)
        for earlier, later in [
            ("Build the framework tests", "Framework tests (JIT)"),
            ("Framework tests (JIT)", "Publish the framework tests"),
            ("Publish the framework tests", "Framework tests (linux-x64)"),
            ("Framework tests (linux-x64)", "Framework runs agree"),
        ]:
            self.assertLess(order.index(earlier), order.index(later))

    def test_a23_hosted_legs_publish_and_run_the_framework_tests_and_macos_runs_the_jit(self):
        text = read(".github/workflows/ci.yml")
        for rid in ("win-x64", "linux-arm64", "osx-arm64"):
            self.assertRegex(text, rf"rid:\s*{rid}\b")
        self.assertRegex(text, r"dotnet publish tests/Darkraise\.Core\.Tests/Darkraise\.Core\.Tests\.csproj -c Release -r \$\{\{ matrix\.rid \}\}")
        self.assertIn("darkraise-core-tests.exe", text)
        self.assertRegex(text, r"Framework tests \(\$\{\{ matrix\.rid \}\}\)")
        mac = self.steps("portable-tests.yml", "macos")
        self.assertIn("darkraise-core-tests.dll", mac["Framework tests (JIT)"])
        self.assertIn("dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj", mac["Build the framework tests"])

    def test_a34_a_failed_run_without_a_trx_is_followed_by_a_rebuild_step_and_the_summary_reads_it(self):
        steps = self.steps("portable-tests.yml", "linux")
        rebuild = steps["Rebuild reports from journals"]
        self.assertIn("--report-from", rebuild)
        self.assertRegex(rebuild, r"\[ ! -f \"\$report\" \]")
        self.assertIn("!cancelled()", rebuild)
        self.assertNotIn("success()", rebuild.splitlines()[1] if len(rebuild.splitlines()) > 1 else "")
        for journal in ("aot.trx.journal", "core-tests.journal", "core-tests-aot.journal"):
            self.assertIn(journal, rebuild)
        order = list(steps)
        self.assertLess(order.index("Framework tests (linux-x64)"), order.index("Rebuild reports from journals"))
        self.assertLess(order.index("AOT tests (linux-x64)"), order.index("Rebuild reports from journals"))
        self.assertLess(order.index("Rebuild reports from journals"), order.index("Summary"))
        summary = steps["Summary"]
        self.assertIn("test-results/core-tests", summary)
        self.assertIn("--suite aot=test-results/aot", summary)
        self.assertIn("always()", summary)
        tool_tests = read("tools/tests/test_workflows.py")
        self.assertIn("Rebuild reports from journals", tool_tests)
        self.assertIn("--report-from", tool_tests)


class ToolScript(unittest.TestCase):
    def test_a41_test_sh_carries_the_second_executable_and_the_tool_test_pins_it(self):
        script = read("tools/test.sh")
        for needle in (
            "tests/Darkraise.Core.Tests/bin/$config/net10.0/darkraise-core-tests.exe",
            "tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj",
            "--filter",
            "--not-trait",
            "--results",
            "--junit",
            "core-native.trx",
            "core-native.xml",
            "darkraise-core-tests",
        ):
            self.assertIn(needle, script)
        self.assertRegex(script, r"\$rc -eq 3 \]\s*&&\s*return 3")
        pins = "".join(read(os.path.relpath(f, ROOT)) for f in source_files("tools/tests", (".py",)) if not f.endswith("_qa_acceptance.py"))
        for needle in (
            "darkraise-core-tests.exe",
            "--not-trait",
            "core-native",
            "Darkraise.Core.Tests.csproj",
            "Publish the framework tests",
            "Framework tests (linux-x64)",
            "Framework tests (JIT)",
            "Framework runs agree",
            "Rebuild reports from journals",
        ):
            self.assertIn(needle, pins)

    def test_a41_bash_syntax_of_test_sh_is_valid(self):
        subprocess.run(["bash", "-n", path("tools/test.sh")], check=True, timeout=30)


class AotApp(unittest.TestCase):
    def test_a24_untouched_files_trx_report_and_file_access(self):
        untouched = [
            "tests/Darkraise.AotTests/Modules",
            "tests/Darkraise.AotTests/Simd",
            "tests/Darkraise.AotTests/Check.cs",
            "tests/Darkraise.AotTests/CheckRegistry.cs",
            "tests/Darkraise.AotTests/Platform.cs",
        ]
        self.assertEqual([], branch_changes(untouched))
        self.assertFalse(os.path.exists(path("tests/Darkraise.AotTests/TrxReport.cs")))
        for file in source_files("tests/Darkraise.AotTests", (".cs",)):
            with open(file, encoding="utf-8") as handle:
                text = handle.read()
            if file.endswith("Check.cs"):
                continue
            self.assertIsNone(
                re.search(r"\bFile\.|\bDirectory\.|System\.IO\.(File|Directory)|FileStream|StreamWriter|StreamReader|FileInfo|DirectoryInfo", text),
                file,
            )
        check = read("tests/Darkraise.AotTests/Check.cs")
        self.assertEqual(2, len(re.findall(r"\bDirectory\.", check)))

    def test_a24_the_minimum_expected_checks_value_is_unchanged(self):
        before = re.findall(r"--minimum-expected-checks (\d+)", git("show", f"{BASE}:.github/workflows/portable-tests.yml"))
        after = re.findall(r"--minimum-expected-checks (\d+)", read(".github/workflows/portable-tests.yml"))
        self.assertEqual(before, after)
        before_ci = re.findall(r"--minimum-expected-checks (\d+)", git("show", f"{BASE}:.github/workflows/ci.yml"))
        after_ci = re.findall(r"--minimum-expected-checks (\d+)", read(".github/workflows/ci.yml"))
        self.assertEqual(before_ci, after_ci)

    def test_a31_darkraise_aot_registers_no_signal_handler(self):
        for file in source_files("tests/Darkraise.AotTests", (".cs",)):
            with open(file, encoding="utf-8") as handle:
                text = handle.read()
            self.assertNotRegex(text, r"PosixSignalRegistration|CancelKeyPress|AppDomain\.CurrentDomain\.ProcessExit|SIGTERM|SIGINT", file)


class ReadmeSamples(unittest.TestCase):
    def test_a27_each_readme_sample_equals_the_fixture_body_between_its_markers(self):
        readme = read("src/Darkraise.Testing/README.md")
        samples = dict(re.findall(r"<!-- sample: ([\w-]+) -->\n```csharp\n(.*?)\n```", readme, re.S))
        self.assertTrue(samples, "the README has no samples")
        source = read("tests/Darkraise.Testing.Fixture/ReadmeSamples.cs").splitlines()
        bodies = {}
        name = None
        for line in source:
            marker = re.match(r"\s*// README:([\w-]+)\s*$", line)
            if marker and marker.group(1) != "end":
                name, bodies[name] = marker.group(1), []
            elif marker:
                name = None
            elif name is not None:
                bodies[name].append(line)

        def normal(lines):
            text = "\n".join(lines).strip("\n")
            indent = min((len(l) - len(l.lstrip()) for l in text.splitlines() if l.strip()), default=0)
            return "\n".join(l[indent:].rstrip() for l in text.splitlines())

        self.assertEqual(sorted(samples), sorted(bodies))
        for key, text in samples.items():
            self.assertEqual(normal(text.splitlines()), normal(bodies[key]), key)


if __name__ == "__main__":
    unittest.main()
