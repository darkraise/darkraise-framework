"""What a push to a feat/remote* branch runs, what a rest=true dispatch runs, and that nothing falls between the two."""
import glob
import importlib.util
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from test_nightly_sweep import call_with, evaluate, job_field  # noqa: E402
from test_workflows import ROOT, jobs, read, step_script, steps, top_level_block  # noqa: E402

REMOTE_REF = "feat/remote-fixture"
REMOTE = {"tools", "test-remote", "framework-jit", "framework-aot", "framework-agree", "aot-app", "remote"}
DATA = {"data-jit", "data-aot", "data-agree", "data-selection", "data-sample"}
REST = {"tools", "test", "framework-coverage", "webview"} | DATA
# Measured only on master: a Remote change cannot move it, and alone it takes up to 34 minutes.
MASTER_ONLY = {"serving-memory"}
# The tool tests of other areas (imaging, data, benchmarks, scenes, captures, assets). A file moves here only when it reads
# neither a workflow nor gates.md; a new file runs at every push.
REST_FILES = [
    "test_assets_fixtures.py",
    "test_avif_decode_generate.py",
    "test_avif_generate.py",
    "test_avif_roundtrip.py",
    "test_avif_tools.py",
    "test_bench_openssh.py",
    "test_bench_rows.py",
    "test_bench_run.py",
    "test_capture_statements.py",
    "test_conformance_attributes.py",
    "test_conformance_generate.py",
    "test_conformance_pending.py",
    "test_conformance_values.py",
    "test_data_base_exit_acceptance.py",
    "test_data_bench_acceptance.py",
    "test_data_postgres_sweep_acceptance.py",
    "test_data_servers.py",
    "test_heic_generate.py",
    "test_icc_generate.py",
    "test_image_metadata_acceptance.py",
    "test_jpeg_codec_acceptance.py",
    "test_metadata_generate.py",
    "test_metadata_judge.py",
    "test_metadata_riskiest.py",
    "test_resample_generate.py",
    "test_resampling_colour_qa_acceptance.py",
    "test_scenes_summary.py",
    "test_webp_codec_qa_acceptance.py",
    "test_webp_encode_corpus.py",
    "test_webp_encode_reference.py",
    "test_webp_generate.py",
    "test_webp_ruling17.py",
    "test_webp_suite.py",
    "test_webview_assets.py",
]


def inner_jobs(event, inputs, ref):
    """The jobs of portable-tests.yml that run when ci.yml calls it."""
    portable = call_with(jobs(read("ci.yml"))["portable"])
    values = {
        name: evaluate(portable[name].replace("true", "True") if portable[name] == "true" else portable[name], event, inputs, ref)
        for name in ("macos", "corpus", "only", "database", "remote")
    }
    running = {}
    for job, body in jobs(read("portable-tests.yml")).items():
        condition = job_field(body, "if")
        if condition is None or evaluate(condition, event, values, ref):
            running[job] = body
    return running


def outer_jobs(event, inputs, ref):
    return {
        job
        for job, body in jobs(read("ci.yml")).items()
        if job_field(body, "if") is None or evaluate(job_field(body, "if"), event, inputs, ref)
    }


def limit(lines, indent):
    return next(int(m.group(1)) for line in lines if (m := re.match(rf"^ {{{indent}}}timeout-minutes: (\d+)$", line)))


def named_step(body, name):
    return next(step for step in steps(body) if step[0] == f"      - name: {name}")


def read_file(path):
    with open(path, encoding="utf-8-sig") as handle:
        return handle.read()


def load_tool_tests():
    spec = importlib.util.spec_from_file_location("tool_tests", os.path.join(ROOT, "tools", "tool-tests.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class RemotePushTests(unittest.TestCase):
    def test_a_push_to_a_remote_branch_runs_the_short_set(self):
        self.assertEqual(REMOTE, set(inner_jobs("push", {}, REMOTE_REF)))
        self.assertEqual({"portable"}, outer_jobs("push", {}, REMOTE_REF))

    def test_the_rest_dispatch_runs_what_the_short_set_leaves_out(self):
        for ref in (REMOTE_REF, "feat/fixture"):
            self.assertEqual(REST, set(inner_jobs("workflow_dispatch", {"rest": True}, ref)), ref)
            self.assertEqual({"portable"}, outer_jobs("workflow_dispatch", {"rest": True}, ref), ref)

    def test_every_job_of_a_full_run_is_in_one_of_the_two(self):
        full = set(inner_jobs("push", {}, "feat/fixture"))
        self.assertEqual({"portable", "scenes"}, outer_jobs("push", {}, "feat/fixture"))
        # test-remote runs a part of test, so a full run leaves it out; remote needs a Remote ref.
        self.assertEqual((REMOTE | REST | MASTER_ONLY) - {"test-remote", "remote"}, full)
        # master runs all of them: publish.yml names no part.
        self.assertNotIn("only", call_with(jobs(read("publish.yml"))["portable"]))

    def test_the_input_is_declared_for_both_callers_and_keeps_dispatches_apart(self):
        on = "\n".join(top_level_block(read("ci.yml"), "on"))
        self.assertEqual(2, len(re.findall(r"\n      rest:\n        description: .+\n        type: boolean\n        default: false", on)))
        self.assertIn("-${{ inputs.rest }}-", "\n".join(top_level_block(read("ci.yml"), "concurrency")))

    def test_the_job_limits_of_the_short_set(self):
        limits = {job: limit(body, 4) for job, body in inner_jobs("push", {}, REMOTE_REF).items()}
        self.assertEqual(dict.fromkeys(REMOTE, 15) | {"remote": 20, "framework-agree": 5}, limits)

    def test_a_hang_in_framework_aot_leaves_time_for_its_journal(self):
        body = jobs(read("portable-tests.yml"))["framework-aot"]
        bounded = [limit(step, 8) for step in steps(body) if any(line.startswith("        timeout-minutes:") for line in step)]
        self.assertEqual(2, len(bounded))
        # Three minutes for the checkout, the setup and the upload.
        self.assertLessEqual(sum(bounded) + 3, limit(body, 4))

    def test_the_builds_of_the_short_set_run_without_the_tiered_profile_and_the_tests_with_it(self):
        portable, without = jobs(read("portable-tests.yml")), []
        for job in ("test-remote", "framework-jit", "remote", "framework-aot", "aot-app"):
            for step in steps(portable[job]):
                if "          DOTNET_TieredPGO: 0" in step:
                    without.append(job)
                    self.assertTrue(any(re.search(r"dotnet (build|publish) ", line) for line in step), step[0])
                    self.assertFalse(any(re.search(r"dotnet test|--minimum-expected", line) for line in step), step[0])
        self.assertEqual(["test-remote", "framework-jit", "remote", "framework-aot", "aot-app", "aot-app"], without)
        self.assertEqual(6, sum(line.count("TieredPGO") for line in read("portable-tests.yml")))

    def test_only_the_native_publishes_skip_the_analyzers(self):
        # What they compile is analyzed in the same run, so these builds must not skip them too.
        analyzed = {
            "framework-jit": "dotnet build tests/Darkraise.Core.Tests/",
            "test-remote": "dotnet build tests/Darkraise.Acceptance.Tests/",
            "test": "dotnet build tests/Darkraise.Acceptance.Tests/",
        }
        portable, skipping = jobs(read("portable-tests.yml")), {}
        for job, body in portable.items():
            for step in steps(body):
                if any("RunAnalyzers" in line for line in step):
                    self.assertIn("          RunAnalyzers: false", step)
                    self.assertTrue(any("dotnet publish" in line for line in step), step[0])
                    skipping[job] = skipping.get(job, 0) + 1
            outside = [line for line in body[: next(i for i, line in enumerate(body) if line == "    steps:")] if "RunAnalyzers" in line]
            self.assertEqual([], outside, job)
        self.assertEqual({"framework-aot": 1, "aot-app": 2}, skipping)
        for job, build in analyzed.items():
            self.assertTrue(any(build in line for line in portable[job]), job)
        with open(os.path.join(ROOT, "tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj"), encoding="utf-8") as handle:
            self.assertIn("Darkraise.Tests.csproj", handle.read())
        with open(os.path.join(ROOT, "tests/Darkraise.Tests/Darkraise.Tests.csproj"), encoding="utf-8") as handle:
            self.assertIn("Darkraise.AotTests.csproj", handle.read())


class RemoteGuardTests(unittest.TestCase):
    """test-remote runs every xUnit test that can turn red by a change to the Remote module."""

    def setUp(self):
        self.script = step_script(named_step(jobs(read("portable-tests.yml"))["test-remote"], "Test (remote)"))
        self.trees = re.search(r"for name in ([^;]+); do", self.script).group(1).split()
        self.alone = re.findall(r"--filter-namespace (\S+)", re.search(r"(?m)^ *filters=\((.*)\)$", self.script).group(1))

    def runs(self, namespace):
        return namespace in self.alone or any(namespace == tree or namespace.startswith(tree + ".") for tree in self.trees)

    def test_it_runs_the_namespaces_of_the_plan(self):
        self.assertEqual(
            sorted(
                ["Darkraise.Tests.Remote", "Darkraise.Tests.Aot", "Darkraise.Tests.Portability", "Darkraise.Tests.Benchmarks"]
                + ["Darkraise.Imaging.Tests.Fuzzing", "Darkraise.Imaging.Tests.Architecture"]
            ),
            sorted(self.trees),
        )
        self.assertIn('filters+=(--filter-namespace "$name" --filter-namespace "$name.*")', self.script)
        # The guards in these namespaces, without the namespaces below them.
        self.assertEqual(["Darkraise.Tests", "Darkraise.Tests.Testing", "Darkraise.Acceptance.Tests"], self.alone)
        for assembly in ("Darkraise.Tests", "Darkraise.Acceptance.Tests"):
            self.assertIn(f"dotnet tests/{assembly}/bin/Release/net10.0/{assembly}.dll", self.script)
        self.assertEqual(2, self.script.count('"${filters[@]}"'))
        self.assertEqual(2, len(re.findall(r"--minimum-expected-tests [1-9]\d+ ", self.script)))

    def test_the_step_is_red_when_either_program_is(self):
        # The acceptance program runs in the background, where its exit code is lost unless the step waits for it.
        for red, code in (("", 0), ("Darkraise.Tests.dll", 1), ("Darkraise.Acceptance.Tests.dll", 1)):
            with self.subTest(red=red), tempfile.TemporaryDirectory() as work:
                stub = 'dotnet() { local name="${1##*/}"; echo "ran $name"; [ "$name" != "$RED" ]; }\n'
                env = dict(os.environ, RED=red, GITHUB_WORKSPACE=work, RUNNER_TEMP=work)
                # Not plain "bash": from Python on Windows that is the launcher of WSL.
                command = [shutil.which("bash"), "-e", "-c", stub + self.script]
                run = subprocess.run(command, env=env, capture_output=True, text=True, timeout=30)
                self.assertEqual(code, run.returncode, run.stdout + run.stderr)
                for name in ("Darkraise.Tests.dll", "Darkraise.Acceptance.Tests.dll"):
                    self.assertIn(f"ran {name}", run.stdout)

    def test_every_xunit_file_that_names_the_module_is_in_it(self):
        found, outside = 0, []
        for assembly in ("Darkraise.Tests", "Darkraise.Acceptance.Tests"):
            top = os.path.join(ROOT, "tests", assembly)
            for directory, folders, files in os.walk(top):
                folders[:] = [name for name in folders if name not in ("bin", "obj")]
                for name in files:
                    if not name.endswith(".cs"):
                        continue
                    with open(os.path.join(directory, name), encoding="utf-8-sig") as handle:
                        text = handle.read()
                    if not re.search(r"\bDarkraise\.Remote\b", text):
                        continue
                    found += 1
                    if not all(self.runs(namespace) for namespace in re.findall(r"(?m)^namespace ([\w.]+)", text)):
                        outside.append(os.path.relpath(os.path.join(directory, name), ROOT))
        self.assertGreater(found, 10)
        self.assertEqual([], outside, "add the namespace to test-remote, or a Remote change turns these red only in gate 20")


    def test_every_xunit_file_that_reads_the_modules_tests_is_in_it(self):
        # What reads tests/Darkraise.Core.Tests can turn red by a file under its Remote folder, and need not name the module.
        others = {
            "Data/Jobs/ContractCoverageTests.cs": "reads its Jobs folder",
            "Testing/Census/CallSiteCensusTests.cs": "reads two named files, and only when asked for a census",
            "Testing/Census/SliceSources.cs": "reads its IO and Text folders",
            "Testing/Platform/CoreTestsAdoptionTests.cs": "reads its project file; the uids that it lists are compared by framework-agree",
            "Testing/Platform/MigrationBaselineTests.cs": "holds the lists of the moved tests, which MovedTestsGuardAcceptanceTests reads",
            "Testing/Platform/SessionFailureTests.cs": "starts its program with a filter",
            "testing-platform-tooling.acceptance.cs": "tests the generator, through the lines that it writes for each test",
        }
        outside = {}
        for assembly in ("Darkraise.Tests", "Darkraise.Acceptance.Tests"):
            top = os.path.join(ROOT, "tests", assembly)
            for path in glob.glob(os.path.join(top, "**", "*.cs"), recursive=True):
                name = os.path.relpath(path, top).replace(os.sep, "/")
                if name.split("/")[0] in ("bin", "obj"):
                    continue
                with open(path, encoding="utf-8-sig") as handle:
                    text = handle.read()
                if "Darkraise.Core.Tests" in text and not all(self.runs(space) for space in re.findall(r"(?m)^namespace ([\w.]+)", text)):
                    outside[name] = path
        self.assertEqual(sorted(others), sorted(outside), "add the namespace to test-remote, or say here why no Remote change turns it red")
        # The two guards that a change to the module's tests can turn red.
        for path, space in (("Darkraise.Tests/Testing/SliceGuardTests.cs", "Darkraise.Tests.Testing"),
                            ("Darkraise.Acceptance.Tests/AcceptanceNamingTests.cs", "Darkraise.Acceptance.Tests")):
            self.assertIn(f"\nnamespace {space};", read_file(os.path.join(ROOT, "tests", path)))
            self.assertTrue(self.runs(space), space)


class ToolTestSplitTests(unittest.TestCase):
    def setUp(self):
        self.runner = load_tool_tests()
        self.every = sorted(os.path.basename(path) for path in glob.glob(os.path.join(ROOT, "tools", "tests", "test*.py")))

    def test_the_parts_are_the_whole_and_share_nothing(self):
        parts = {part: self.runner.files_of(part) for part in ("all", "remote", "rest")}
        self.assertEqual(self.every, parts["all"])
        self.assertEqual(self.every, sorted(parts["remote"] + parts["rest"]))
        self.assertEqual(sorted(REST_FILES), parts["rest"])

    def test_no_file_of_the_rest_holds_a_workflow_or_the_gates(self):
        for name in REST_FILES:
            with open(os.path.join(ROOT, "tools", "tests", name), encoding="utf-8") as handle:
                self.assertNotRegex(handle.read(), r"test_workflows|portable-tests\.yml|\bci\.yml|nightly\.yml|gates\.md", name)

    def test_the_job_names_its_part(self):
        step = "\n".join(named_step(jobs(read("portable-tests.yml"))["tools"], "Tool tests"))
        self.assertIn("run: python3 tools/tool-tests.py --part ${{ inputs.only || 'all' }}", step)


if __name__ == "__main__":
    unittest.main()
