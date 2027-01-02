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

        self.assertEqual("net11.0", prop(testing, "TargetFramework"))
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
            "src/Darkraise.Testing.Platform/Darkraise.Testing.Platform.csproj",
        ):
            self.assertIn(f'Path="{project}"', solution)
            self.assertIn(project, gates)

    def test_a2_no_other_src_project_references_the_framework(self):
        offenders = []
        for project in source_files("src", (".csproj", ".props", ".targets")):
            relative = os.path.relpath(project, ROOT).replace(os.sep, "/")
            if relative.startswith(
                ("src/Darkraise.Testing/", "src/Darkraise.Testing.Generators/", "src/Darkraise.Testing.Platform/")
            ):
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

    def test_a20_the_workflow_minimum_covers_the_registered_slice_count(self):
        # The minimum may rise as tests are added to the suite, never below the slice that moved; every host agrees.
        register = read("docs/dforge/registers/2026-11-30-testing-framework.md")
        recorded = re.search(r"xUnit listed (\d+) cases for IO and Text", register)
        self.assertIsNotNone(recorded)
        minimums, sums = set(), []
        for workflow in ("portable-tests.yml", "ci.yml"):
            text = read(f".github/workflows/{workflow}")
            found = [
                re.search(r"--minimum-expected-tests (\d+|\$\{\{ matrix\.minimum \}\})", line).group(1)
                for line in text.splitlines()
                if "--minimum-expected-tests" in line
                and any(host in line for host in ("core-tests", "tests_exe", "Darkraise.Core.Tests.csproj"))
                # The webview job runs its own slice of the suite, and the inference-vulkan job one namespace.
                and " --trait Category=" not in line
                and " --filter Inference.Vulkan " not in line
            ]
            whole = [int(number) for number in found if number.isdigit()]
            # A native run is in three parts, whose floors together hold the one of a whole run.
            self.assertEqual(1, len(found) - len(whole), workflow)
            parts = re.findall(r"\n          - part: \w+\n            minimum: (\d+)", text)
            self.assertEqual(3, len(parts), workflow)
            sums.append(sum(map(int, parts)))
            minimums.update(whole)
        self.assertTrue(minimums)
        self.assertGreaterEqual(min(sums), max(minimums))
        self.assertEqual(1, len(minimums), f"the framework hosts' minimums differ: {sorted(minimums)}")
        self.assertGreaterEqual(minimums.pop(), int(recorded.group(1)))


class Workflows(unittest.TestCase):
    def steps(self, workflow, job=None):
        text = read(f".github/workflows/{workflow}")
        if job is not None:
            text = re.split(rf"^  {job}:\s*$", text, flags=re.M)[1]
            text = re.split(r"^  [a-z][a-z0-9-]*:\s*$", text, flags=re.M)[0]
        parts = re.split(r"^\s+- name: ", text, flags=re.M)[1:]
        return {part.splitlines()[0].strip(): part for part in parts}

    def test_a22_the_pool_jobs_build_run_publish_run_and_compare(self):
        # A job for each host, and one that compares what the two uploaded.
        by_job = {job: self.steps("portable-tests.yml", job) for job in ("framework-jit", "framework-aot", "framework-agree")}
        steps = {name: part for named in by_job.values() for name, part in named.items()}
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
        self.assertRegex(agree, r"ci-list-uids\.py\s+\S*core-tests\.list\.json\S*(\s+\\)?(\s+\S*core-tests-aot\.list\.json(\s+\\)?){3}")
        for job, earlier, later in [
            ("framework-jit", "Build the framework tests", "Framework tests (JIT)"),
            ("framework-jit", "Framework tests (JIT)", "Upload core-tests-results"),
            ("framework-aot", "Publish the framework tests", "Framework tests (linux-x64)"),
            ("framework-aot", "Framework tests (linux-x64)", "Upload core-tests-aot-results"),
            ("framework-agree", "Download core-tests-results", "Framework runs agree"),
            ("framework-agree", "Download core-tests-aot-results (ssh)", "Framework runs agree"),
            ("framework-agree", "Download core-tests-aot-results (remote)", "Framework runs agree"),
            ("framework-agree", "Download core-tests-aot-results (others)", "Framework runs agree"),
        ]:
            order = list(by_job[job])
            self.assertLess(order.index(earlier), order.index(later))
        text = read(".github/workflows/portable-tests.yml")
        self.assertRegex(text, r"\n  framework-agree:\n    runs-on: \S+\n    needs: \[framework-jit, framework-aot\]\n")

    def test_a23_hosted_legs_publish_and_run_the_framework_tests_and_macos_runs_the_jit(self):
        text = read(".github/workflows/ci.yml")
        for rid in ("win-x64", "linux-arm64", "osx-arm64"):
            self.assertRegex(text, rf"rid:\s*{rid}\b")
        self.assertRegex(text, r"dotnet publish tests/Darkraise\.Core\.Tests/Darkraise\.Core\.Tests\.csproj -c Release -r \$\{\{ matrix\.rid \}\}")
        self.assertIn("darkraise-core-tests.exe", text)
        self.assertRegex(text, r"Framework tests \(\$\{\{ matrix\.rid \}\}\)")
        mac = self.steps("portable-tests.yml", "macos")
        self.assertIn("dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj", mac["Framework tests (JIT)"])
        self.assertIn("dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj", mac["Build the framework tests"])

    def test_a34_a_failed_run_without_a_trx_is_followed_by_a_rebuild_step_and_the_summary_reads_it(self):
        for job, run, rebuild_name, journals, suite in (
            (
                "framework-jit",
                "Framework tests (JIT)",
                "Rebuild reports from journals",
                ("core-tests.journal",),
                "--suite core-tests=test-results/core-tests",
            ),
            (
                "framework-aot",
                "Framework tests (linux-x64)",
                "Rebuild the native report from its journal",
                ("core-tests-aot.journal",),
                "--suite core-tests-aot-${{ matrix.part }}=test-results/core-tests-aot",
            ),
            (
                "aot-app",
                "AOT tests (linux-x64)",
                "Rebuild the AOT app report from its journal",
                ("test-results/aot/aot.trx", "$report.journal"),
                "--suite aot=test-results/aot",
            ),
        ):
            with self.subTest(job=job):
                steps = self.steps("portable-tests.yml", job)
                rebuild = steps[rebuild_name]
                self.assertIn("--report-from", rebuild)
                self.assertIn("! grep -qs '<UnitTestResult ' \"$report\"", rebuild)
                self.assertIn("!cancelled()", rebuild)
                self.assertNotIn("success()", rebuild.splitlines()[1] if len(rebuild.splitlines()) > 1 else "")
                for journal in journals:
                    self.assertIn(journal, rebuild)
                order = list(steps)
                self.assertLess(order.index(run), order.index(rebuild_name))
                self.assertLess(order.index(rebuild_name), order.index("Summary"))
                summary = steps["Summary"]
                self.assertIn(suite, summary)
                self.assertIn("always()", summary)
        tool_tests = read("tools/tests/test_workflows.py")
        self.assertIn("Rebuild reports from journals", tool_tests)
        self.assertIn("--report-from", tool_tests)


class ToolScript(unittest.TestCase):
    def test_a41_test_sh_carries_the_second_executable_and_the_tool_test_pins_it(self):
        script = read("tools/test.sh")
        for needle in (
            "tests/Darkraise.Core.Tests/bin/$config/net11.0/darkraise-core-tests$EXE_SUFFIX",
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
        self.assertNotIn("run_native", script)
        self.assertNotRegex(script, r"-eq 3\b")
        self.assertRegex(script, r"run_process\(\) \{\n  local label=\$1 trx=\$2 exe=\$3 style=\$4")
        run_core = re.search(r"\nrun_core\(\) \{\n(.*?)\n\}", script, re.S)
        self.assertIsNotNone(run_core)
        self.assertRegex(run_core.group(1), r'run_process "[^"]*" core-native\.trx "\$native" darkraise')
        self.assertIn("[ $xunit -eq 8 ] && [ $native_rc -eq 8 ]", run_core.group(1))
        self.assertIn('--junit "$JUNIT_DIR/core-native.xml"', script)
        self.assertIn("--report-xunit-junit", script)
        self.assertIn('journal="$RUN_DIR/core-native.journal"', script)
        self.assertIn('--journal "$(winpath "$journal")"', script)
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
    def test_a24_trx_report_and_file_access(self):
        self.assertFalse(os.path.exists(path("tests/Darkraise.AotTests/TrxReport.cs")))
        for file in source_files("tests/Darkraise.AotTests", (".cs",)):
            with open(file, encoding="utf-8") as handle:
                text = handle.read()
            if file.endswith("Check.cs"):
                continue
            self.assertIsNone(
                re.search(r"(?<!\.)\b(File|Directory)\.|System\.IO\.(File|Directory)|FileStream|StreamWriter|StreamReader|FileInfo|DirectoryInfo", text),
                file,
            )
        check = read("tests/Darkraise.AotTests/Check.cs")
        # CreateTempDirectory, WriteFile's parent folder (a fixture file below a directory the context made) and Dispose.
        self.assertEqual(3, len(re.findall(r"\bDirectory\.", check)))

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
