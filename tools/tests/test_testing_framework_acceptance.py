"""Acceptance tests for the testing framework spec, written from the spec's statements.

Run: python3 -m unittest tools/tests/test_testing_framework_acceptance.py
"""

import glob
import os
import re
import subprocess
import unittest
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
TESTING = "src/Darkraise.Testing/Darkraise.Testing.csproj"
GENERATORS = "src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj"
PLATFORM = "src/Darkraise.Testing.Platform/Darkraise.Testing.Platform.csproj"
WIN32UI_GENERATORS = "src/Darkraise.Win32UI.Generators/Darkraise.Win32UI.Generators.csproj"
SOLUTION = "Darkraise Framework.slnx"
SRC_PROJECTS = "tools/gates/src-projects.txt"
XUNIT_SUITE = "tests/Darkraise.Tests/Darkraise.Tests.csproj"
README = "src/Darkraise.Testing/README.md"
REGISTER = "docs/dforge/registers/2026-11-30-testing-framework.md"
CENSUS_COLUMNS = ["Overload", "Core suite uses", "Slice uses", "Status"]


def path(relative):
    return os.path.normpath(os.path.join(ROOT, relative))


def read(relative):
    with open(path(relative), encoding="utf-8") as handle:
        return handle.read()


def project(relative):
    return ET.parse(path(relative)).getroot()


def property_value(root, name):
    values = [element.text for element in root.iter(name)]
    return values[-1] if values else None


def package_references(root):
    return {(element.get("Include"), element.get("Version")) for element in root.iter("PackageReference")}


def references_framework(text):
    return "Darkraise.Testing" in text


def census_rows(text):
    match = re.search(r"^## Assertion census\n(.*?)(?=^## |\Z)", text, re.M | re.S)
    if match is None:
        return None, []
    lines = [line for line in match.group(1).splitlines() if line.startswith("|")]
    if len(lines) < 2:
        return None, []
    header = [cell.strip() for cell in lines[0].strip("|").split("|")]
    rows = [[cell.strip() for cell in line.strip("|").split("|")] for line in lines[2:]]
    return header, rows


class TestingFrameworkAcceptance(unittest.TestCase):
    def test_a1_the_two_projects_have_their_settings(self):
        testing = project(TESTING)
        self.assertEqual(property_value(testing, "TargetFramework"), "net11.0")
        self.assertEqual(list(testing.iter("PackageReference")), [])
        self.assertEqual(list(testing.iter("ProjectReference")), [])
        self.assertEqual(property_value(testing, "IsAotCompatible"), "true")
        self.assertEqual(property_value(testing, "TreatWarningsAsErrors"), "true")
        self.assertEqual(property_value(testing, "AnalysisLevel"), "latest-recommended")

        generators = project(GENERATORS)
        self.assertEqual(property_value(generators, "TargetFramework"), "netstandard2.0")
        known = package_references(project(WIN32UI_GENERATORS))
        own = package_references(generators)
        self.assertTrue(own)
        self.assertLessEqual(own, known)

        solution = {element.get("Path") for element in project(SOLUTION).iter("Project")}
        gate = read(SRC_PROJECTS).splitlines()
        for relative in (TESTING, GENERATORS, PLATFORM):
            self.assertIn(relative, solution)
            self.assertIn(relative, gate)

    def test_a2_no_other_src_project_references_the_framework(self):
        own = {path(TESTING), path(GENERATORS), path(PLATFORM)}
        projects = [p for p in glob.glob(path("src/**/*.csproj"), recursive=True) if p not in own]
        self.assertTrue(projects)
        offenders = [p for p in projects if references_framework(read(p))]
        self.assertEqual(offenders, [])

        planted = '<Project><ItemGroup><ProjectReference Include="../Darkraise.Testing/Darkraise.Testing.csproj" /></ItemGroup></Project>'
        self.assertTrue(references_framework(planted))

    def test_a18_the_xunit_suite_never_runs_the_generator(self):
        references = {
            element.get("Include").replace("\\", "/"): element for element in project(XUNIT_SUITE).iter("ProjectReference")
        }
        for name in ("Darkraise.Testing", "Darkraise.Testing.Generators"):
            include = f"../../src/{name}/{name}.csproj"
            self.assertIn(include, references)
            self.assertIsNone(references[include].get("OutputItemType"))

    def test_a27_cs1591_is_an_error_in_both_folders(self):
        for relative in (TESTING, GENERATORS):
            folder = os.path.dirname(relative)
            lines = [line.strip() for line in read(f"{folder}/.editorconfig").splitlines() if line.strip()]
            self.assertIn("[*.cs]", lines)
            self.assertIn("dotnet_diagnostic.CS1591.severity = error", lines)
            self.assertLess(lines.index("[*.cs]"), lines.index("dotnet_diagnostic.CS1591.severity = error"))
            self.assertEqual(property_value(project(relative), "GenerateDocumentationFile"), "true")

    def test_the_census_table_is_well_formed(self):
        header, rows = census_rows(read(README))
        self.assertEqual(header, CENSUS_COLUMNS)
        self.assertGreaterEqual(len(rows), 19)
        for overload, core_uses, slice_uses, status in rows:
            self.assertRegex(overload, r"^`[^`]+`$")
            self.assertTrue(core_uses.isdigit() and slice_uses.isdigit(), overload)
            self.assertRegex(status, r"^(pending|implemented|excluded: \S.*)$", overload)
            if int(slice_uses) > 0:
                self.assertFalse(status.startswith("excluded"), overload)

    def test_a41_test_sh_runs_the_second_core_host(self):
        text = read("tools/test.sh")
        self.assertRegex(text, r"tests/Darkraise\.Core\.Tests/bin/[^/]+/net11\.0/darkraise-core-tests\$EXE_SUFFIX")
        self.assertRegex(text, r"(dotnet build|projects\+=\()[^\n]*tests/Darkraise\.Core\.Tests/Darkraise\.Core\.Tests\.csproj")
        for option in ("--filter", "--not-trait", "--results", "--junit"):
            self.assertIn(option, text)
        self.assertIn("core-native.trx", text)
        self.assertIn("core-native.xml", text)
        self.assertNotIn("run_native", text)
        self.assertNotRegex(text, r"-eq 3\b")
        self.assertRegex(text, r"run_process\(\) \{\n  local label=\$1 trx=\$2 exe=\$3 style=\$4")
        run_core = re.search(r"\nrun_core\(\) \{\n(.*?)\n\}", text, re.S)
        self.assertIsNotNone(run_core)
        self.assertRegex(run_core.group(1), r'run_process "[^"]*" core-native\.trx "\$native" darkraise')
        self.assertIn("[ $xunit -eq 8 ] && [ $native_rc -eq 8 ]", run_core.group(1))
        self.assertIn('--junit "$JUNIT_DIR/core-native.xml"', text)
        self.assertIn("--report-xunit-junit", text)
        self.assertIn('journal="$RUN_DIR/core-native.journal"', text)
        self.assertIn('--journal "$(winpath "$journal")"', text)
        self.assertIn("last started:", text)
        cleanup = re.search(r"\ncleanup\(\) \{\n(.*?)\n\}", text, re.S)
        self.assertIsNotNone(cleanup)
        images = re.search(r'\nIMAGES=.*?(?=\n# |\ncleanup)', text, re.S)
        self.assertIsNotNone(images)
        self.assertIn("darkraise-core-tests", images.group(0) + cleanup.group(1))

    def test_a41_test_sh_parses(self):
        result = subprocess.run(["bash", "-n", path("tools/test.sh")], capture_output=True, text=True, timeout=60)
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_a20_the_minimum_is_the_recorded_slice_count(self):
        register = read(REGISTER)
        row = next(line for line in register.splitlines() if re.match(r"^\| 5 \|", line))
        recorded = re.findall(r"framework-host minimum is (\d+)", row)
        if recorded:
            expected = recorded[-1]
        else:
            match = re.search(r"darkraise-core-tests --list prints (\d+)", row)
            self.assertIsNotNone(match, row)
            expected = match.group(1)
        minimums, checks = [], []
        for name in ("portable-tests.yml", "ci.yml"):
            text = read(f".github/workflows/{name}")
            for command in re.split(r"\n\s*\n", text):
                # The webview job runs the Webview slice alone; test_webview_ci.py guards its minimum.
                if "--trait Category=Webview" in command:
                    continue
                # The Remote tests steps run the RemoteServer suite against servers, with a floor of their own.
                if "--trait Category=RemoteServer" in command:
                    continue
                # The inference-vulkan job runs one namespace, with a floor of its own.
                if " --filter Inference.Vulkan " in command:
                    continue
                if "darkraise-core-tests" in command or "matrix.tests_exe" in command or "Darkraise.Core.Tests.csproj" in command:
                    minimums += re.findall(r"--minimum-expected-tests (\d+)", command)
            checks += re.findall(r"--minimum-expected-checks (\d+)", text)
        # The native runs, in three parts each, have floors of their own: test_workflows.py holds their sum to this one.
        self.assertGreaterEqual(len(minimums), 3, minimums)
        self.assertEqual(set(minimums), {expected})
        self.assertTrue(checks)
        # The value itself must equal CheckRegistry.All.Count, which AotWorkflowTests guards; it rises with every epic.
        self.assertEqual(len(set(checks)), 1, checks)


if __name__ == "__main__":
    unittest.main()
