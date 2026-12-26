"""What a push to a feat/remote* branch runs, what a rest=true dispatch runs, and that nothing falls between the two."""
import glob
import importlib.util
import json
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
WINDOWS_SAMPLE = "samples/Darkraise.Remote.WindowsSample/Darkraise.Remote.WindowsSample.csproj"
REMOTE = {"tools", "test-remote", "framework-jit", "framework-aot", "framework-agree", "aot-app"}
REMOTE |= {"remote", "remote-sample", "remote-windows", "remote-sample-windows"}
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
        # test-remote runs a part of test, so a full run leaves it out; those named remote need a Remote ref.
        alone = {"test-remote", "remote", "remote-sample", "remote-windows", "remote-sample-windows"}
        self.assertEqual((REMOTE | REST | MASTER_ONLY) - alone, full)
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
        builders = ["test-remote", "framework-jit", "remote", "remote-sample", "framework-aot", "aot-app", "remote-sample-windows"]
        for job in builders:
            for step in steps(portable[job]):
                if "          DOTNET_TieredPGO: 0" in step:
                    without.append(job)
                    self.assertTrue(any(re.search(r"dotnet (build|publish) ", line) for line in step), step[0])
                    self.assertFalse(any(re.search(r"dotnet test|--minimum-expected", line) for line in step), step[0])
        self.assertEqual(sorted([*builders, "aot-app"]), sorted(without))
        self.assertEqual(8, sum(line.count("TieredPGO") for line in read("portable-tests.yml")))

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
        self.assertEqual({"framework-aot": 1, "aot-app": 2, "remote-sample": 1, "remote-sample-windows": 1}, skipping)
        for job, build in analyzed.items():
            self.assertTrue(any(build in line for line in portable[job]), job)
        with open(os.path.join(ROOT, "tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj"), encoding="utf-8") as handle:
            self.assertIn("Darkraise.Tests.csproj", handle.read())
        with open(os.path.join(ROOT, "tests/Darkraise.Tests/Darkraise.Tests.csproj"), encoding="utf-8") as handle:
            tests = handle.read()
        self.assertIn("Darkraise.AotTests.csproj", tests)
        self.assertIn("Darkraise.Remote.Sample.csproj", tests)
        # No other build of the run has the Windows sample, so its project wins over the variable, for itself alone.
        self.assertIn("<RunAnalyzers>true</RunAnalyzers>", read_file(os.path.join(ROOT, WINDOWS_SAMPLE)))


class RemoteGuardTests(unittest.TestCase):
    """test-remote runs every xUnit test that can turn red by a change to the Remote module."""

    def setUp(self):
        body = jobs(read("portable-tests.yml"))["test-remote"]
        self.step = named_step(body, "Test (remote)")
        self.script = step_script(self.step)
        legs = "\n".join(body).split("\n          - part: ")[1:]
        self.parts = {leg.split("\n")[0]: dict(re.findall(r"(?m)^            ([\w-]+): (.+)$", leg)) for leg in legs}
        self.trees = [name for part in self.parts.values() for name in part["namespaces"].split()]
        self.alone = [name for part in self.parts.values() for name in part["alone"].strip("'").split()]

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
        self.assertEqual({"fuzzing", "guards"}, set(self.parts))
        for name in ("alone", "namespaces", "core-minimum", "acceptance-minimum"):
            self.assertIn(f"          {name.upper().replace('-', '_')}: ${{{{ matrix.{name} }}}}", self.step)
        self.assertIn('for name in $ALONE; do filters+=(--filter-namespace "$name"); done', self.script)
        self.assertIn('for name in $NAMESPACES; do filters+=(--filter-namespace "$name" --filter-namespace "$name.*"); done', self.script)
        # The guards in these namespaces, without the namespaces below them.
        self.assertEqual(["Darkraise.Tests", "Darkraise.Tests.Testing", "Darkraise.Acceptance.Tests"], self.alone)
        for assembly in ("Darkraise.Tests", "Darkraise.Acceptance.Tests"):
            self.assertIn(f"dotnet tests/{assembly}/bin/Release/net10.0/{assembly}.dll", self.script)
        self.assertEqual(2, self.script.count('"${filters[@]}"'))
        self.assertEqual(["ACCEPTANCE_MINIMUM", "CORE_MINIMUM"], re.findall(r'--minimum-expected-tests "\$(\w+)" ', self.script))
        # The two parts together ask for at least what the one job asked for before it was split.
        for name, least in (("core-minimum", 33000), ("acceptance-minimum", 400)):
            floors = [int(part[name]) for part in self.parts.values()]
            self.assertGreater(min(floors), 0)
            self.assertGreaterEqual(sum(floors), least)

    def test_the_step_is_red_when_either_program_is(self):
        # The acceptance program runs in the background, where its exit code is lost unless the step waits for it.
        for red, code in (("", 0), ("Darkraise.Tests.dll", 1), ("Darkraise.Acceptance.Tests.dll", 1)):
            with self.subTest(red=red), tempfile.TemporaryDirectory() as work:
                stub = 'dotnet() { local name="${1##*/}"; echo "ran $name"; [ "$name" != "$RED" ]; }\n'
                env = dict(os.environ, RED=red, GITHUB_WORKSPACE=work, RUNNER_TEMP=work, ALONE="A", NAMESPACES="B C")
                env |= {"CORE_MINIMUM": "1", "ACCEPTANCE_MINIMUM": "1"}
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


class RemoteWindowsTests(unittest.TestCase):
    """The job of the module's Windows half: the quick check with both halves, the real programs, and the half natively."""

    HOST = "tests/Darkraise.Win32UI.Remote.Dev/bin/Release/net10.0-windows/Darkraise.Win32UI.Remote.Dev.dll"
    BUILT_IF = "${{ !cancelled() && matrix.leg == 'check' && hashFiles('" + HOST + "') != '' }}"

    def setUp(self):
        self.jobs = jobs(read("portable-tests.yml"))
        self.body = self.jobs["remote-windows"]
        self.steps = {step[0].split("name: ")[1]: step for step in steps(self.body) if "- name: " in step[0]}

    def test_it_has_two_legs_on_windows_and_runs_where_the_job_remote_does(self):
        self.assertEqual("windows-latest", job_field(self.body, "runs-on"))
        self.assertEqual(job_field(self.jobs["remote"], "if"), job_field(self.body, "if"))
        self.assertIn("        leg: [check, native]", self.body)
        self.assertIn("      fail-fast: false", self.body)
        self.assertNotIn("lfs", "\n".join(self.body))
        self.assertIn("        run: tools/remote-check.sh", self.steps["Remote check"])

    def test_it_alone_lets_tests_reach_the_credential_manager(self):
        self.assertIn("      DARKRAISE_CREDENTIAL_TESTS: 1", self.body)
        for name in ("ci.yml", "portable-tests.yml", "publish.yml", "nightly.yml"):
            for job, body in jobs(read(name)).items():
                if job != "remote-windows":
                    code = [line for line in body if not line.lstrip().startswith("#")]
                    self.assertNotIn("DARKRAISE_CREDENTIAL_TESTS", "\n".join(code), f"{name} {job}")

    def test_the_real_programs_run_whenever_the_half_was_built_and_first_without_the_agent(self):
        order = ["Real programs", "Windows' SSH agent off", "Runner tests (agent off)", "Windows' SSH agent on", "Runner tests"]
        order.append("Windows' SSH agent off again")
        self.assertEqual(order, [name for name in self.steps if name in order])
        for name in order[:4]:
            self.assertIn(f"        if: {self.BUILT_IF}", self.steps[name], name)
        # Without its agent the other real programs still run; the tests of the agent are red then.
        self.assertIn(f"        if: {self.BUILT_IF}", self.steps["Runner tests"])
        self.assertIn("        if: ${{ always() && matrix.leg == 'check' }}", self.steps[order[-1]])
        self.assertIn("--trait Agent=off", step_script(self.steps["Runner tests (agent off)"]))
        self.assertIn("--filter .Runner --filter .CredentialManagerTests --not-trait Agent=off", step_script(self.steps["Runner tests"]))
        for name in ("Runner tests (agent off)", "Runner tests"):
            self.assertIn("          DARKRAISE_RUNNER_PROGRAMS: ${{ runner.temp }}/remote-programs", self.steps[name])

    def test_every_class_of_runner_tests_is_in_one_of_the_two_steps(self):
        folder = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Tests", "Remote")
        users = []
        for name in sorted(os.listdir(folder)):
            text = read_file(os.path.join(folder, name)) if name.endswith("Tests.cs") else ""
            if "RunnerMachine.IsHere" in text:
                users.append(name)
                self.assertRegex(name, "^Runner", "the step takes the runner tests by this name")
                self.assertEqual(name == "RunnerAgentOffTests.cs", '[Trait("Agent", "off")]' in text, name)
        self.assertIn("RunnerAgentOffTests.cs", users)
        self.assertGreater(len(users), 3)

    def test_a_skipped_runner_test_is_red_but_for_a_port(self):
        skip = "skip Darkraise.Win32UI.Tests.Remote.{}: why"
        port, other = skip.format("RunnerPortTests.A_port"), skip.format("RunnerPageantTests.A_key")
        for name, said, status, red in (
            ("Runner tests", port, 0, False),
            ("Runner tests", other, 0, True),
            ("Runner tests", port + "\n" + other, 0, True),
            ("Runner tests", "result: 9 passed, 0 failed", 0, False),
            ("Runner tests", "FAIL x", 1, True),
            ("Runner tests (agent off)", "result: 1 passed, 0 failed", 0, False),
            ("Runner tests (agent off)", port, 0, True),
            ("Runner tests (agent off)", "FAIL x", 1, True),
        ):
            with self.subTest(step=name, said=said), tempfile.TemporaryDirectory() as work:
                os.makedirs(os.path.join(work, "artifacts", "remote-check"))
                stub = 'timeout() { printf "%s\\n" "$SAID"; return "$STATUS"; }\n'
                env = dict(os.environ, SAID=said, STATUS=str(status))
                command = [shutil.which("bash"), "-e", "-o", "pipefail", "-c", stub + step_script(self.steps[name])]
                run = subprocess.run(command, cwd=work, env=env, capture_output=True, text=True, timeout=30)
                self.assertEqual(red, run.returncode != 0, run.stdout + run.stderr)

    def test_the_program_is_pinned_and_a_wrong_hash_is_red(self):
        with open(os.path.join(ROOT, "tools", "remote", "windows.json"), encoding="utf-8") as handle:
            pin = json.load(handle)
        self.assertEqual({"name", "version", "url", "sha256", "file"}, set(pin))
        self.assertRegex(pin["sha256"], "^[0-9a-f]{64}$")
        self.assertIn(f"/{pin['version']}/", pin["url"])
        self.assertTrue(pin["url"].startswith("https://") and pin["url"].endswith("/" + pin["file"]))
        script = step_script(self.steps["Real programs"])
        self.assertIn("tools/remote/windows.json", script)
        self.assertLess(script.index("Get-FileHash"), script.index("throw"))

    def test_the_native_leg_builds_with_the_same_script_and_runs_all_but_timing(self):
        self.assertIn("        run: tools/remote-check.sh --windows --list", self.steps["Build what it refers to"])
        publish = "\n".join(self.steps["Publish the Windows half"])
        self.assertIn("-r win-x64", publish)
        self.assertIn("-p:RemoteCheckPart=native", publish)
        self.assertIn("--not-trait Category=Timing", step_script(self.steps["Windows half (win-x64)"]))
        for name in ("Build what it refers to", "Publish the Windows half", "Windows half (win-x64)"):
            self.assertIn("matrix.leg == 'native'", "\n".join(self.steps[name]))


class RemoteSampleWindowsTests(unittest.TestCase):
    """The job of the Windows sample: one native publish and one script, each with a limit of its own."""

    def setUp(self):
        portable = jobs(read("portable-tests.yml"))
        self.body, self.half = portable["remote-sample-windows"], portable["remote-windows"]
        self.steps = {step[0].split("name: ")[1]: step for step in steps(self.body) if "- name: " in step[0]}

    def test_it_runs_where_the_half_does_and_leaves_room_for_the_setup(self):
        for key in ("runs-on", "if"):
            self.assertEqual(job_field(self.half, key), job_field(self.body, key), key)
        self.assertEqual(["Publish the Windows sample", "Windows sample (win-x64)"], list(self.steps))
        self.assertEqual([7, 3], [limit(step, 8) for step in self.steps.values()])
        self.assertEqual(15, limit(self.body, 4))

    def test_it_publishes_and_starts_the_program_of_the_project(self):
        publish = "\n".join(self.steps["Publish the Windows sample"])
        self.assertIn(f"dotnet publish {WINDOWS_SAMPLE} -c Release -r win-x64", publish)
        self.assertIn("        shell: pwsh", publish)
        self.assertIn("-o artifacts/windows-sample ", publish)
        name = re.search("<AssemblyName>(.+)</AssemblyName>", read_file(os.path.join(ROOT, WINDOWS_SAMPLE))).group(1)
        run = "\n".join(self.steps["Windows sample (win-x64)"])
        self.assertIn(f"run: python tools/remote/windows_sample.py --sample artifacts/windows-sample/{name}.exe", run)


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
