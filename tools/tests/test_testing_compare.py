import importlib.util
import json
import os
import re
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
COMPARE = os.path.join(ROOT, "tools", "testing", "compare.py")


def load_compare():
    spec = importlib.util.spec_from_file_location("compare", COMPARE)
    module = importlib.util.module_from_spec(spec)
    sys.modules["compare"] = module
    spec.loader.exec_module(module)
    return module


def project_items(text, item):
    return [element.get("Include") for element in ET.fromstring(text).iter(item)]


class CompareTests(unittest.TestCase):
    def setUp(self):
        self.compare = load_compare()

    def test_the_synthetic_suite_is_20000_empty_tests_in_400_classes(self):
        sources = self.compare.synthetic_sources()
        text = "\n".join(body for _, body in sources)

        classes = re.findall(r"^public sealed class (\w+)$", text, re.MULTILINE)
        self.assertEqual(400, len(classes))
        self.assertEqual(400, len(set(classes)))
        self.assertEqual(20000, len(re.findall(r"\[Fact\]", text)))
        self.assertEqual(20000, len(re.findall(r"\[Fact\]\s+public void \w+\(\) \{ \}", text)))
        for _, body in sources:
            self.assertEqual(50, len(re.findall(r"\[Fact\]", body)))
        self.assertNotRegex(text, r"(?m)^using Xunit")
        self.assertNotRegex(text, r"(?m)^using Darkraise\.Testing")

    def test_the_xunit_copy_differs_only_in_its_project_file(self):
        with tempfile.TemporaryDirectory() as work:
            sources = os.path.join(work, "src")
            os.makedirs(os.path.join(sources, "Nested"))
            for name in ("A.cs", os.path.join("Nested", "B.cs")):
                with open(os.path.join(sources, name), "w", encoding="utf-8") as handle:
                    handle.write("namespace N;\n")

            projects = self.compare.write_projects(sources, work, "sample-tests")
            with open(projects["framework"], encoding="utf-8") as handle:
                framework = handle.read()
            with open(projects["xunit"], encoding="utf-8") as handle:
                xunit = handle.read()

            self.assertEqual(["Darkraise.Testing"], project_items(framework, "Using"))
            self.assertEqual(["Xunit"], project_items(xunit, "Using"))
            references = [os.path.normpath(path) for path in project_items(framework, "ProjectReference")]
            self.assertIn(os.path.join(ROOT, "src", "Darkraise.Testing", "Darkraise.Testing.csproj"), references)
            self.assertIn(
                os.path.join(ROOT, "src", "Darkraise.Testing.Generators", "Darkraise.Testing.Generators.csproj"), references
            )
            self.assertNotIn("xunit.v3", project_items(framework, "PackageReference"))

            props = ET.parse(os.path.join(ROOT, "tests", "Directory.Build.props")).getroot()
            version = props.find("./PropertyGroup/XunitV3Version").text
            packages = {
                element.get("Include"): element.get("Version") for element in ET.fromstring(xunit).iter("PackageReference")
            }
            self.assertEqual(version, packages["xunit.v3"])
            self.assertNotIn("Darkraise.Testing", xunit)

            for text in (framework, xunit):
                self.assertIn("<AssemblyName>sample-tests</AssemblyName>", text)
            self.assertEqual(
                ["A.cs", os.path.join("Nested", "B.cs")], self.compare.compiled_sources(projects["framework"])
            )
            self.assertEqual(
                self.compare.compiled_sources(projects["framework"]), self.compare.compiled_sources(projects["xunit"])
            )

    def test_a_kept_directory_with_special_characters_makes_a_well_formed_project(self):
        text = self.compare.project_text("framework", "suite", "/tmp/a&b $(x);c")
        compile_item = ET.fromstring(text).find("./ItemGroup/Compile")
        self.assertEqual("/tmp/a&b %24(x)%3Bc/**/*.cs", compile_item.get("Include"))

    def test_the_median_of_five(self):
        self.assertEqual(3, self.compare.median([5, 1, 4, 2, 3]))

    def medians(self, synthetic_jit, one_jit=0.4, one_aot=0.05):
        return {
            "synthetic suite": {"framework-jit": synthetic_jit, "framework-aot": 1.0, "xunit-jit": 1.0},
            "one synthetic test": {"framework-jit": one_jit, "framework-aot": one_aot, "xunit-jit": 1.0},
            "slice": {"framework-jit": 9.0, "framework-aot": 9.0, "xunit-jit": 1.0},
        }

    def test_the_gates_and_the_exit_code(self):
        lines, code = self.compare.evaluate(self.medians(0.25))
        self.assertEqual(0, code)
        self.assertEqual(
            "synthetic suite: framework-jit 0.25 s, framework-aot 1.00 s, xunit-jit 1.00 s"
            " — framework-jit ratio 0.250 (limit 0.25): ok",
            lines[0],
        )
        self.assertEqual(
            "one synthetic test: framework-jit 0.40 s, framework-aot 0.05 s, xunit-jit 1.00 s"
            " — framework-jit ratio 0.400 (limit 0.5): ok — framework-aot ratio 0.050 (limit 0.1): ok",
            lines[1],
        )
        self.assertEqual("slice: framework-jit 9.00 s, framework-aot 9.00 s, xunit-jit 1.00 s", lines[2])

        lines, code = self.compare.evaluate(self.medians(0.26))
        self.assertEqual(1, code)
        self.assertTrue(lines[0].endswith("framework-jit ratio 0.260 (limit 0.25): FAILED"))

        self.assertEqual(1, self.compare.evaluate(self.medians(0.25, one_jit=0.51))[1])
        self.assertEqual(0, self.compare.evaluate(self.medians(0.25, one_jit=0.5))[1])
        lines, code = self.compare.evaluate(self.medians(0.25, one_aot=0.11))
        self.assertEqual(1, code)
        self.assertTrue(lines[1].endswith("framework-aot ratio 0.110 (limit 0.1): FAILED"))
        self.assertEqual(0, self.compare.evaluate(self.medians(0.25, one_aot=0.1))[1])

        only_slice = {"slice": self.medians(0.25)["slice"]}
        self.assertEqual((["slice: framework-jit 9.00 s, framework-aot 9.00 s, xunit-jit 1.00 s"], 0),
                         self.compare.evaluate(only_slice))

    @mock.patch("platform.system", return_value="Linux")
    def test_builds_run_under_the_memory_cap(self, _system):
        cap = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--"]
        with mock.patch.object(self.compare.shutil, "which", return_value="/usr/bin/systemd-run"):
            commands = [
                self.compare.build_command("/w/p.csproj"),
                self.compare.publish_command("/w/p.csproj", "linux-x64", "/w/out"),
            ]
        for command in commands:
            self.assertEqual(cap, command[: len(cap)])
            self.assertIn("-m:2", command)
            self.assertIn("-nodeReuse:false", command)
            rest = command[len(cap):]
            self.assertEqual("timeout", rest[0])
            self.assertGreater(int(rest[1]), 0)
            self.assertEqual("dotnet", rest[2])
        self.assertEqual("build", commands[0][len(cap) + 3])
        self.assertEqual("publish", commands[1][len(cap) + 3])
        self.assertIn("-r", commands[1])

        with mock.patch.object(self.compare.shutil, "which", return_value=None):
            command = self.compare.build_command("/w/p.csproj")
        self.assertEqual("dotnet", command[0])
        self.assertIn("-m:2", command)

    def test_windows_and_macos_build_commands_can_run_without_gnu_timeout(self):
        for system, rid in (("Windows", "win-x64"), ("Darwin", "osx-x64")):
            with self.subTest(system=system), mock.patch("platform.system", return_value=system), \
                    mock.patch("shutil.which", return_value="timeout.exe"):
                self.assertEqual(["dotnet", "build"], self.compare.build_command("p")[:2])
                self.assertEqual(["dotnet", "publish"], self.compare.publish_command("p", rid, "out")[:2])

    def test_baseline_and_candidate_share_slice_sources_and_embedded_test_data(self):
        with tempfile.TemporaryDirectory() as work:
            baseline = os.path.join(work, "old")
            with open(os.path.join(work, "Example.cs"), "w", encoding="utf-8") as handle:
                handle.write("class Example {}")
            projects = self.compare.write_projects(work, work, self.compare.SLICE_NAME, baseline)
            self.assertEqual({"framework", "baseline"}, set(projects))
            for name, root in (("framework", ROOT), ("baseline", baseline)):
                document = ET.parse(projects[name])
                self.assertEqual(["Example.cs"], self.compare.compiled_sources(projects[name]))
                references = [item.get("Include") for item in document.iter("ProjectReference")]
                self.assertIn(self.compare.CORE, references)
                for module in ("Darkraise.Testing", "Darkraise.Testing.Generators"):
                    self.assertIn(os.path.join(root, "src", module, module + ".csproj"), references)
                resource = document.find(".//EmbeddedResource")
                self.assertTrue(os.path.isfile(resource.get("Include")))
                self.assertEqual("Darkraise.Tests.IO.Compression.libwebp-writers.json", resource.get("LogicalName"))

    def test_baseline_does_not_reuse_stale_sources_under_keep(self):
        with tempfile.TemporaryDirectory() as work:
            directory = os.path.join(work, "slice", "src")
            os.makedirs(directory)
            with open(os.path.join(directory, "gone.cs"), "w", encoding="utf-8") as handle:
                handle.write("class Removed {}")
            with mock.patch.object(self.compare, "run_step"):
                with self.assertRaisesRegex(self.compare.ToolFailure, "fresh"):
                    self.compare.prepare("slice", work, [("New.cs", "class New {}")], baseline="old")

    def test_baseline_mode_validates_each_engine_and_selection(self):
        with tempfile.TemporaryDirectory() as work:
            program = (
                "import sys; "
                "items = ['Synthetic.Class000.Test00', 'Synthetic.Class000.Test01']; "
                "active = items[:1] if '--filter' in sys.argv else items; "
                "print('\\n'.join(active) if '--list' in sys.argv else f'result: {len(active)} passed, 0 failed')"
            )
            hosts = {f"{name}-{engine}": [sys.executable, "-c", program]
                     for name in ("baseline", "framework") for engine in ("jit", "aot")}
            with mock.patch.object(self.compare, "prepare", return_value=hosts), \
                    mock.patch.multiple(self.compare, CLASSES=1, TESTS_PER_CLASS=2):
                medians = self.compare.measure_all(None, 1, work, baseline="old")
            self.assertEqual({"synthetic suite", "one synthetic test", "slice"}, set(medians))
            for row in medians.values():
                self.assertEqual(set(hosts), set(row))
                self.assertTrue(all(duration > 0 for duration in row.values()))

    def test_baseline_gates_each_workload_and_engine_independently(self):
        times = {"baseline-jit": 1.0, "baseline-aot": 0.1, "framework-jit": 0.9, "framework-aot": 0.1}
        for name in self.compare.MEASUREMENTS:
            for engine in ("jit", "aot"):
                with self.subTest(name=name, engine=engine):
                    slow = dict(times)
                    slow["framework-" + engine] = 1.02 * times["baseline-" + engine]
                    lines, code = self.compare.evaluate_baseline({name: slow}, 0)
                    self.assertEqual(1, code)
                    self.assertIn("FAILED", "\n".join(lines))
                    self.assertEqual(0, self.compare.evaluate_baseline({name: slow}, 3)[1])

    def test_warmup_is_excluded_and_baseline_rounds_alternate(self):
        commands = {"baseline-jit": ["b"], "framework-jit": ["f"]}
        with tempfile.TemporaryDirectory() as work, \
                mock.patch.object(self.compare, "timed", side_effect=[9, 8, 1, 2, 4, 3]) as timed:
            times = self.compare.measure("synthetic suite", commands, 2, work)
            with open(os.path.join(work, "runs", "synthetic-suite-seconds.json"), encoding="utf-8") as data:
                self.assertEqual({"baseline-jit": [1, 3], "framework-jit": [2, 4]}, json.load(data))
        self.assertEqual(["b", "f", "b", "f", "f", "b"], [call.args[0][0] for call in timed.call_args_list])
        self.assertEqual({"baseline-jit": 2, "framework-jit": 3}, times)

    def test_workload_changes_are_not_speedups(self):
        command = [sys.executable, "-c"]
        hosts = {"baseline-jit": command + ["print('A\\nB')"], "framework-jit": command + ["print('B\\nA')"]}
        self.assertEqual(2, self.compare.check_listings(hosts))
        for changed in ("A", "A\\nA", "A\\nC"):
            with self.subTest(changed=changed):
                hosts["framework-jit"] = command + [f"print('{changed}')"]
                with self.assertRaises(self.compare.ToolFailure):
                    self.compare.check_listings(hosts)

    def test_timed_posix_runs_keep_a_watchdog_without_polling(self):
        with tempfile.TemporaryDirectory() as work, mock.patch("platform.system", return_value="Linux"), \
                mock.patch.object(self.compare, "RUN_TIMEOUT", 0.1):
            with self.assertRaises(self.compare.subprocess.TimeoutExpired):
                self.compare.timed([sys.executable, "-c", "import time; time.sleep(5)"], os.path.join(work, "run.log"))

    def test_a_successful_run_cannot_skip_a_benchmarked_case(self):
        with tempfile.TemporaryDirectory() as work:
            out = os.path.join(work, "result.log")
            with self.assertRaises(self.compare.ToolFailure):
                self.compare.timed([sys.executable, "-c", "print('result: 1 passed, 0 failed, 1 skipped')"], out, 2)
            self.assertGreater(self.compare.timed([sys.executable, "-c", "print('result: 2 passed, 0 failed')"], out, 2), 0)


if __name__ == "__main__":
    unittest.main()
