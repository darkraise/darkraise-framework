"""Acceptance tests A1, A2, A14 to A17 of the aot-matrix spec.

Written from the spec's text. The expected outcomes are literals here; the repository files read are the files under test.
A1's publish is slow (a clean NativeAOT publish of all of core), so it runs only when DARKRAISE_ACCEPTANCE_PUBLISH=1.
A3 to A13 and A19 are in tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs.
"""

import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

import yaml

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import test_gates_declared_acceptance as gd  # noqa: E402  (helpers only: CiRepo, job)

ROOT = os.path.dirname(os.path.dirname(HERE))
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
APP_DIR = os.path.join(ROOT, "tests", "Darkraise.AotTests")
APP_PROJECT = os.path.join(APP_DIR, "Darkraise.AotTests.csproj")
CORE_DIR = os.path.join(ROOT, "src", "Darkraise")
CORE_PROJECT = os.path.join(CORE_DIR, "Darkraise.csproj")
TESTING_DIR = os.path.join(ROOT, "src", "Darkraise.Testing")
TESTING_PROJECT = os.path.join(TESTING_DIR, "Darkraise.Testing.csproj")
PUBLISH_FLAG = "DARKRAISE_ACCEPTANCE_PUBLISH"


def workflow(name):
    with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as f:
        return yaml.safe_load(f)


def condition(step_or_job):
    return " ".join(str(step_or_job.get("if", "")).split())


def named(steps, name):
    found = [s for s in steps if s.get("name") == name]
    assert len(found) == 1, f"{len(found)} steps are named {name!r}"
    return found[0]


def index_of(steps, name):
    return steps.index(named(steps, name))


# ---------------------------------------------------------------- project files


def project_xml(path):
    return ET.parse(path).getroot()


def elements(root, tag):
    return [e for e in root.iter() if e.tag == tag]


def nearest_props(directory):
    current = directory
    while True:
        candidate = os.path.join(current, "Directory.Build.props")
        if os.path.exists(candidate):
            return candidate
        parent = os.path.dirname(current)
        if parent == current:
            return None
        current = parent


def imports_of(path, seen):
    """The MSBuild files `path` imports by a literal path or GetPathOfFileAbove, recursively."""
    if path in seen or not os.path.exists(path):
        return
    seen.append(path)
    here = os.path.dirname(path)
    for node in elements(project_xml(path), "Import"):
        target = node.get("Project", "")
        above = re.search(r"GetPathOfFileAbove\('([^']+)'", target)
        if above:
            start = os.path.normpath(os.path.join(here, ".."))
            while True:
                candidate = os.path.join(start, above.group(1))
                if os.path.exists(candidate):
                    imports_of(candidate, seen)
                    break
                parent = os.path.dirname(start)
                if parent == start:
                    break
                start = parent
            continue
        resolved = target.replace("$(MSBuildThisFileDirectory)", here + os.sep)
        if "$(" not in resolved:
            imports_of(os.path.normpath(os.path.join(here, resolved)), seen)


def msbuild_files(project):
    files = []
    imports_of(project, files)
    props = nearest_props(os.path.dirname(project))
    if props:
        imports_of(props, files)
    return files


def source_files(directory):
    for base, dirs, names in os.walk(directory):
        dirs[:] = [d for d in dirs if d not in ("bin", "obj")]
        for name in names:
            if name.endswith(".cs"):
                yield os.path.join(base, name)


class ProjectAcceptance(unittest.TestCase):
    def test_a1_project_declares_the_rooted_nativeaot_publish(self):
        """A1: PublishAot, TreatWarningsAsErrors and TrimmerRootAssembly Darkraise, net10.0, no package."""
        root = project_xml(APP_PROJECT)
        properties = {e.tag: (e.text or "").strip() for e in root.iter() if e.tag in ("PublishAot", "TreatWarningsAsErrors", "TargetFramework", "OutputType")}
        self.assertEqual("true", properties["PublishAot"])
        self.assertEqual("true", properties["TreatWarningsAsErrors"])
        self.assertEqual("net10.0", properties["TargetFramework"])
        self.assertEqual("Exe", properties["OutputType"])
        roots = [e.get("Include") for e in elements(root, "TrimmerRootAssembly")]
        self.assertEqual(["Darkraise"], roots)
        for file in msbuild_files(APP_PROJECT):
            for flag in elements(project_xml(file), "TreatWarningsAsErrors"):
                self.assertNotEqual("false", (flag.text or "").strip().lower(), file)

    def test_a1_the_app_is_in_the_solution(self):
        """§3.1: the project is added to the solution."""
        with open(os.path.join(ROOT, "Darkraise Framework.slnx"), encoding="utf-8") as f:
            self.assertIn("tests/Darkraise.AotTests/Darkraise.AotTests.csproj", f.read().replace("\\", "/"))

    @unittest.skipUnless(os.environ.get(PUBLISH_FLAG) == "1", f"set {PUBLISH_FLAG}=1 to run the NativeAOT publish")
    def test_a1_publish_for_linux_x64_produces_a_binary_and_prints_no_warning(self):
        """A1: dotnet publish -r linux-x64 exits 0, writes darkraise-aot, and prints no warning."""
        out = tempfile.mkdtemp(prefix="qa-aot-publish-")
        self.addCleanup(shutil.rmtree, out, True)
        command = ["dotnet", "publish", APP_PROJECT, "-c", "Release", "-r", "linux-x64", "-o", out, "-m:2", "-nologo"]
        if shutil.which("systemd-run"):
            command = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--"] + command
        try:
            result = subprocess.run(["timeout", "1200"] + command, capture_output=True, text=True, cwd=ROOT)
        finally:
            subprocess.run(["dotnet", "build-server", "shutdown"], capture_output=True, cwd=ROOT)
        log = result.stdout + result.stderr
        self.assertEqual(0, result.returncode, log[-3000:])
        binary = os.path.join(out, "darkraise-aot")
        self.assertTrue(os.path.isfile(binary), os.listdir(out))
        self.assertTrue(os.access(binary, os.X_OK))
        warnings = [l for l in log.splitlines() if re.search(r"\bwarning\b\s*[A-Za-z]*\d*", l, re.I) and not re.search(r"\b0 warning", l, re.I)]
        self.assertEqual([], warnings)

    def test_a2_no_package_no_other_project_no_instruction_set(self):
        """A2: no PackageReference, two ProjectReferences (src/Darkraise, src/Darkraise.Testing), no IlcInstructionSet anywhere it imports."""
        root = project_xml(APP_PROJECT)
        self.assertEqual([], elements(root, "PackageReference"))
        references = [os.path.normpath(os.path.join(APP_DIR, e.get("Include").replace("\\", "/"))) for e in elements(root, "ProjectReference")]
        self.assertEqual([os.path.normpath(CORE_PROJECT), os.path.normpath(TESTING_PROJECT)], references)
        for file in msbuild_files(APP_PROJECT):
            with open(file, encoding="utf-8") as f:
                self.assertNotIn("IlcInstructionSet", f.read(), file)
            self.assertEqual([], elements(project_xml(file), "PackageReference"), file)

    def test_a2_no_warning_is_hidden_in_either_project_or_the_props_they_import(self):
        """A2: no IL2xxx/IL3xxx in NoWarn or WarningsNotAsErrors; none of the five analysis properties is set."""
        forbidden_properties = (
            "SuppressTrimAnalysisWarnings", "EnableTrimAnalyzer", "EnableAotAnalyzer", "IlcTreatWarningsAsErrors",
            "ILLinkTreatWarningsAsErrors",
        )
        files = set(msbuild_files(APP_PROJECT)) | set(msbuild_files(CORE_PROJECT)) | set(msbuild_files(TESTING_PROJECT))
        self.assertGreaterEqual(len(files), 3, files)
        for file in sorted(files):
            root = project_xml(file)
            for tag in ("NoWarn", "WarningsNotAsErrors"):
                for node in elements(root, tag):
                    self.assertIsNone(re.search(r"\bIL[23]\d{3}\b", node.text or ""), f"{file}: {tag} = {node.text}")
            for tag in forbidden_properties:
                self.assertEqual([], elements(root, tag), f"{file} sets {tag}")
            for node in elements(root, "AssemblyAttribute"):
                self.assertNotIn("UnconditionalSuppressMessage", node.get("Include", ""), file)

    def test_a2_no_assembly_or_module_level_suppression_in_the_sources(self):
        """A2: no [assembly: UnconditionalSuppressMessage] or [module: ...] in the sources of the app, src/Darkraise or src/Darkraise.Testing."""
        pattern = re.compile(r"\[\s*(?:assembly|module)\s*:")
        for directory in (APP_DIR, CORE_DIR, TESTING_DIR):
            for path in source_files(directory):
                with open(path, encoding="utf-8-sig") as f:
                    text = f.read()
                for match in pattern.finditer(text):
                    window = text[match.start(): match.start() + 400].split(";")[0]
                    self.assertNotIn("UnconditionalSuppressMessage", window, path)


# ---------------------------------------------------------------- workflows


def eval_condition(expression, event, **inputs):
    """Evaluate a GitHub Actions `if` expression for the given event and inputs."""
    text = expression.strip()
    if text.startswith("${{") and text.endswith("}}"):
        text = text[3:-2].strip()
    text = text.replace("&&", " and ").replace("||", " or ")
    text = re.sub(r"!(?!=)", " not ", text)
    text = re.sub(r"github\.event_name", "EVENT", text)
    text = re.sub(r"inputs\.([a-z_]+)", lambda m: f"INPUTS.get('{m.group(1)}')", text)
    text = text.replace("true", "True").replace("false", "False")
    # The expressions come from the repository's own workflow files and the evaluation has no builtins.
    return bool(eval(text, {"EVENT": event, "INPUTS": inputs, "__builtins__": {}}))


class PoolWorkflowAcceptance(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.portable = workflow("portable-tests.yml")
        cls.steps = cls.portable["jobs"]["linux"]["steps"]

    def test_a14_publish_step(self):
        """A14: the pool job publishes the app for linux-x64 under the build's success, after Corpus tests."""
        step = named(self.steps, "Publish the AOT test app")
        self.assertEqual("aot", step.get("id"))
        self.assertEqual(15, step.get("timeout-minutes"))
        self.assertNotIn("continue-on-error", step)
        self.assertIn("steps.build.outcome == 'success'", condition(step))
        self.assertIn("!cancelled()", condition(step))
        run = step["run"]
        self.assertIn("tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev", run)
        self.assertIn("dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj", run)
        self.assertRegex(run, r"-c Release")
        self.assertRegex(run, r"-r linux-x64")
        self.assertRegex(run, r'-o "\$RUNNER_TEMP/aot"')
        self.assertRegex(run, r"-m:2")
        self.assertLess(run.index("tools/ci-tool-check.sh"), run.index("dotnet publish"))

    def test_a14_run_step(self):
        """A14: `AOT tests (linux-x64)` runs with --expect v128 and a results file, only after a green publish."""
        step = named(self.steps, "AOT tests (linux-x64)")
        self.assertEqual(10, step.get("timeout-minutes"))
        self.assertIn("steps.aot.outcome == 'success'", condition(step))
        self.assertIn("--expect v128", step["run"])
        self.assertNotIn("v128,v256", step["run"])
        self.assertRegex(step["run"], r"--minimum-expected-checks \d+")
        self.assertIn('--results "$GITHUB_WORKSPACE/test-results/aot/aot.trx"', step["run"])
        self.assertIn('"$RUNNER_TEMP/aot/darkraise-aot"', step["run"])

    def test_a14_order_relative_to_the_data_steps(self):
        """A14: both steps come after Corpus tests and before the data app's publish and the database servers."""
        names = [s.get("name") for s in self.steps]
        publish = names.index("Publish the AOT test app")
        run = names.index("AOT tests (linux-x64)")
        self.assertLess(names.index("Corpus tests"), publish)
        self.assertLess(publish, run)
        self.assertLess(run, names.index("Publish the data test app"))
        self.assertLess(run, names.index("Start database servers"))

    def test_a14_summary_has_an_aot_row_when_the_publish_succeeded(self):
        """A14: Summary adds --suite aot=test-results/aot whenever the publish step succeeded."""
        text = named(self.steps, "Summary")["run"]
        self.assertIn("--suite aot=test-results/aot", text)
        before = text[: text.index("--suite aot=test-results/aot")]
        self.assertIn("steps.aot.outcome", before.splitlines()[-1] if before.splitlines() else before)

    def test_a14_a_failed_publish_skips_only_the_run_step(self):
        """A14: no step but the run step (and the summary row) is conditioned on the publish succeeding."""
        dependants = [s.get("name") for s in self.steps if "steps.aot." in json.dumps(s) and s.get("id") != "aot"]
        self.assertEqual(["AOT tests (linux-x64)", "Summary"], dependants)
        for step in self.steps:
            if step.get("name") in ("Publish the data test app", "Start database servers", "Data tests", "Test", "Corpus tests"):
                self.assertNotIn("steps.aot", json.dumps(step), step.get("name"))
        self.assertNotIn("continue-on-error", named(self.steps, "Publish the AOT test app"))
        self.assertNotIn("continue-on-error", named(self.steps, "AOT tests (linux-x64)"))
        rebuild = named(self.steps, "Rebuild reports from journals")
        self.assertNotIn("steps.aot", json.dumps(rebuild))
        self.assertIn("steps.core-tests.outcome == 'success'", condition(rebuild))

    def test_a14_publish_yml_calls_the_pool_workflow(self):
        """§3.7: publish.yml gets the same two steps through portable-tests.yml."""
        publish = workflow("publish.yml")
        uses = [j.get("uses", "") for j in publish["jobs"].values()]
        self.assertTrue(any(u.endswith("portable-tests.yml") for u in uses), uses)

    def test_a14_the_checks_summary_reads_the_row_from_the_apps_results(self):
        """A14: ci-summary prints an `aot` row for a directory holding the app's TRX results."""
        out = subprocess.run(
            [sys.executable, os.path.join(ROOT, "tools", "ci-summary.py"), "--suite", "aot=" + os.path.join(HERE, "fixtures", "trx")],
            capture_output=True, text=True, timeout=60,
        )
        self.assertEqual(0, out.returncode, out.stderr)
        self.assertRegex(out.stdout, r"(?m)^\| aot \| \d+ \|")


class HostedWorkflowAcceptance(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.ci = workflow("ci.yml")
        cls.inputs = cls.ci[True]["workflow_dispatch"]["inputs"]
        cls.job = cls.ci["jobs"]["aot"]

    def legs(self):
        return {leg["rid"]: leg for leg in self.job["strategy"]["matrix"]["include"]}

    def rendered_steps(self, rid):
        """The step names (with the leg's id substituted) whose condition does not exclude the leg."""
        rendered = []
        for step in self.job["steps"]:
            cond = condition(step)
            match = re.search(r"matrix\.rid == '([^']+)'", cond)
            if match and match.group(1) != rid:
                continue
            if step.get("name"):
                rendered.append(step["name"].replace("${{ matrix.rid }}", rid))
        return rendered

    def test_a15_the_input(self):
        """A15: ci.yml has the boolean input aot."""
        self.assertIn("aot", self.inputs)
        self.assertEqual("boolean", self.inputs["aot"]["type"])
        self.assertIn("NativeAOT test app on win-x64, linux-arm64 and osx-arm64", self.inputs["aot"]["description"])

    def test_a15_the_job_runs_under_the_portable_jobs_condition(self):
        """A15: aot runs on a dispatch with aot set exactly when the portable job runs; references, bench and fuzz stop it."""
        portable_if = condition(self.ci["jobs"]["portable"])
        aot_if = condition(self.job)
        for references in ("", "png"):
            for bench in (False, True):
                for fuzz in ("", "decode"):
                    for aot in (False, True):
                        for extra in (False, True):
                            inputs = {"references": references, "bench": bench, "fuzz": fuzz, "aot": aot, "windows": extra, "macos": extra, "corpus": extra, "captures": ""}
                            expected = aot and eval_condition(portable_if, "workflow_dispatch", **inputs)
                            self.assertEqual(expected, eval_condition(aot_if, "workflow_dispatch", **inputs), inputs)
        self.assertFalse(eval_condition(aot_if, "push"))
        self.assertTrue(eval_condition(aot_if, "workflow_dispatch", references="", bench=False, fuzz="", aot=True, windows=True, macos=True, corpus=True, captures=""))

    def test_a15_the_three_legs(self):
        """A15: win-x64 on windows-latest, linux-arm64 on ubuntu-24.04-arm, osx-arm64 on macos-latest; 45 minutes."""
        self.assertEqual(45, self.job["timeout-minutes"])
        self.assertEqual({"win-x64": "windows-latest", "linux-arm64": "ubuntu-24.04-arm", "osx-arm64": "macos-latest"}, {rid: leg["os"] for rid, leg in self.legs().items()})
        self.assertIn("matrix.os", str(self.job["runs-on"]))

    def test_a15_steps_per_leg_and_the_gates_step_names(self):
        """A15: the rendered run-step names are the ones gate 10 expects, in the legs that publish them."""
        win = self.rendered_steps("win-x64")
        self.assertIn("AOT tests (win-x64)", win)
        self.assertIn("AOT tests (win-x64, x86-64-v3)", win)
        self.assertIn("AOT tests (linux-arm64)", self.rendered_steps("linux-arm64"))
        self.assertIn("AOT tests (osx-arm64)", self.rendered_steps("osx-arm64"))
        self.assertNotIn("AOT tests (win-x64, x86-64-v3)", self.rendered_steps("linux-arm64"))
        self.assertNotIn("AOT tests (win-x64, x86-64-v3)", self.rendered_steps("osx-arm64"))

    def test_a15_publishes_runs_results_and_suites(self):
        """A15: every publish and run uses its own directory, widths, timeouts, results path and summary suite."""
        text = json.dumps(self.job["steps"])
        steps = self.job["steps"]
        publish = [s for s in steps if "dotnet publish tests/Darkraise.AotTests/" in s.get("run", "")]
        self.assertEqual(2, len(publish))
        plain = [s for s in publish if "IlcInstructionSet" not in s["run"]]
        v3 = [s for s in publish if "-p:IlcInstructionSet=x86-64-v3" in s["run"]]
        self.assertEqual(1, len(plain))
        self.assertEqual(1, len(v3))
        self.assertIn("-r ${{ matrix.rid }}", plain[0]["run"])
        self.assertIn("aot-${{ matrix.rid }}", plain[0]["run"])
        self.assertIn("-r win-x64", v3[0]["run"])
        self.assertIn("aot-win-x64-v3", v3[0]["run"])
        for step in publish:
            self.assertEqual(15, step["timeout-minutes"])
            self.assertIn("tests/Darkraise.AotTests/Darkraise.AotTests.csproj", step["run"])
            self.assertIn("-m:2", step["run"])

        runs = [s for s in steps if "--minimum-expected-checks" in s.get("run", "")]
        self.assertEqual(2, len(runs))
        for step in runs:
            self.assertEqual(10, step["timeout-minutes"])
            self.assertRegex(step["run"], r"--results .*test-results/aot/")
        plain_run = next(s for s in runs if "v128,v256" not in s["run"])
        v3_run = next(s for s in runs if "v128,v256" in s["run"])
        self.assertRegex(plain_run["run"], r"--expect v128 ")
        self.assertIn("test-results/aot/${{ matrix.rid }}/aot.trx", plain_run["run"])
        self.assertIn("test-results/aot/win-x64-v3/aot.trx", v3_run["run"])
        self.assertIn("aot-win-x64-v3", v3_run["run"])

        self.assertIn("aot-${{ matrix.rid }}", json.dumps([s for s in steps if s.get("uses", "").startswith("actions/upload-artifact")]))
        self.assertIn("test-results/aot", json.dumps([s for s in steps if s.get("uses", "").startswith("actions/upload-artifact")]))
        summary = named(steps, "Summary")["run"]
        self.assertIn("--suite aot-${{ matrix.rid }}=test-results/aot/${{ matrix.rid }}", summary)
        self.assertIn("--suite aot-win-x64-v3=test-results/aot/win-x64-v3", summary)
        self.assertIn("build-server shutdown", text)

    def test_a15_setup_and_link_tools(self):
        """A15: no LFS, actions/setup-dotnet@v4 with 10.0.x (not the composite), clang checked on linux-arm64."""
        steps = self.job["steps"]
        checkout = next(s for s in steps if s.get("uses", "").startswith("actions/checkout"))
        self.assertFalse(checkout.get("with", {}).get("lfs", False))
        setup = next(s for s in steps if "setup-dotnet" in s.get("uses", ""))
        self.assertEqual("actions/setup-dotnet@v4", setup["uses"])
        self.assertEqual("10.0.x", setup["with"]["dotnet-version"])
        tool = next(s for s in steps if "tools/ci-tool-check.sh clang" in s.get("run", ""))
        self.assertIn("linux-arm64", condition(tool))

    def test_a15_bench_and_fuzz_refuse_it(self):
        """A15: a bench or fuzz dispatch with aot set fails before any work."""
        bench = self.ci["jobs"]["bench"]["steps"]
        refuse = next(s for s in bench if "inputs.aot" in json.dumps(s))
        self.assertIn("exit 1", refuse["run"])
        self.assertTrue(eval_condition(refuse["if"], "workflow_dispatch", aot=True, windows=False, macos=False, corpus=False, references="", fuzz="", captures=""))
        self.assertFalse(eval_condition(refuse["if"], "workflow_dispatch", aot=False, windows=False, macos=False, corpus=False, references="", fuzz="", captures=""))

        fuzz = self.ci["jobs"]["fuzz"]["steps"]
        guard = next(s for s in fuzz if "COMBINED" in json.dumps(s))
        combined = guard["env"]["COMBINED"]
        self.assertIn("inputs.aot", combined)
        self.assertIn('"$COMBINED" = true', guard["run"])
        self.assertIn("exit 1", guard["run"])

    def test_a15_the_concurrency_group_includes_the_input(self):
        """A15: the concurrency group names inputs.aot."""
        self.assertIn("inputs.aot", self.ci["concurrency"]["group"])


# ---------------------------------------------------------------- A16


class ExpectStepAcceptance(unittest.TestCase):
    def repo(self, *jobs):
        fixture = gd.CiRepo()
        self.addCleanup(fixture.close)
        fixture.scenario_with([], [fixture.record(22, "workflow_dispatch", jobs=list(jobs))])
        return fixture

    @staticmethod
    def steps(*pairs):
        return [{"name": name, "conclusion": conclusion} for name, conclusion in pairs]

    def test_a16_every_named_step_succeeded_in_some_job_exits_0(self):
        """A16: repeated --expect-step, each step green in some (different) job."""
        f = self.repo(
            gd.job("pool", steps=self.steps(("Build", "success"), ("AOT tests (linux-x64)", "success"))),
            gd.job("win", steps=self.steps(("AOT tests (win-x64)", "success"), ("AOT tests (win-x64, x86-64-v3)", "success"))),
            gd.job("arm", steps=self.steps(("AOT tests (linux-arm64)", "success"))),
        )
        code, out, err = f.run(
            gd.CI_DISPATCH,
            "--expect-step", "AOT tests (linux-x64)", "--expect-step", "AOT tests (win-x64)",
            "--expect-step", "AOT tests (win-x64, x86-64-v3)", "--expect-step", "AOT tests (linux-arm64)", "aot=true",
        )
        self.assertEqual(0, code, out + err)
        self.assertEqual(1, len(f.dispatched()))
        self.assertIn("aot=true", f.dispatched()[0])

    def test_a16_one_missing_step_exits_1_and_names_it(self):
        """A16: with any one named step absent, skipped or failed, exit 1."""
        green = [("A", "success"), ("B", "success"), ("C", "success")]
        for position in range(3):
            for bad in (None, "skipped", "failure", "cancelled"):
                with self.subTest(position=position, bad=bad):
                    pairs = [p if i != position else (p[0], bad) for i, p in enumerate(green)]
                    pairs = [p for p in pairs if p[1] is not None]
                    f = self.repo(gd.job("one", steps=self.steps(*pairs[:2])), gd.job("two", steps=self.steps(*pairs[2:])))
                    code, out, err = f.run(gd.CI_DISPATCH, "--expect-step", "A", "--expect-step", "B", "--expect-step", "C", "aot=true")
                    self.assertEqual(1, code, out + err)
                    self.assertIn(green[position][0], err + out)

    def test_a16_a_step_name_matches_exactly(self):
        """A16: a step whose name only contains or starts with a named step does not count."""
        f = self.repo(gd.job("win", steps=self.steps(("AOT tests (win-x64)", "success"), ("AOT tests (win-x64, x86-64-v3) extra", "success"))))
        code, out, err = f.run(gd.CI_DISPATCH, "--expect-step", "AOT tests (win-x64)", "--expect-step", "AOT tests (win-x64, x86-64-v3)", "aot=true")
        self.assertEqual(1, code, out + err)

    def test_a16_a_single_expect_step_and_none_still_work(self):
        """A16: one --expect-step as before; no --expect-step leaves the exit code to the run."""
        def fresh():
            return self.repo(gd.job("pool", steps=self.steps(("Corpus tests", "success"))))

        self.assertEqual(0, fresh().run(gd.CI_DISPATCH, "--expect-step", "Corpus tests", "corpus=true")[0])
        self.assertEqual(1, fresh().run(gd.CI_DISPATCH, "--expect-step", "Other", "corpus=true")[0])
        self.assertEqual(0, fresh().run(gd.CI_DISPATCH, "corpus=true")[0])

    def test_a16_a_red_run_keeps_its_own_exit_code_whatever_the_steps(self):
        """A16: the run's red conclusion is not turned green by the steps."""
        f = gd.CiRepo()
        self.addCleanup(f.close)
        f.scenario_with([], [f.record(22, "workflow_dispatch", "failure", jobs=[gd.job("x", "failure", self.steps(("A", "success")))])])
        self.assertEqual(1, f.run(gd.CI_DISPATCH, "--expect-step", "A", "aot=true")[0])

    def test_a16_a_missing_value_is_a_usage_error(self):
        """A16: --expect-step with no value exits 2 without dispatching."""
        f = self.repo(gd.job("x", steps=self.steps(("A", "success"))))
        code, out, err = f.run(gd.CI_DISPATCH, "--expect-step")
        self.assertEqual(2, code, out + err)
        self.assertEqual([], f.dispatched())


# ---------------------------------------------------------------- A17


def gate_sections():
    with open(os.path.join(ROOT, "docs", "dforge", "gates.md"), encoding="utf-8") as f:
        text = f.read()
    sections = {}
    for match in re.finditer(r"(?ms)^## (\d+)\. (.+?)\n(.*?)(?=^## |\Z)", text):
        sections[int(match.group(1))] = (match.group(2).strip(), match.group(3))
    return sections


EXPECTED_COMMAND = (
    'tools/ci-dispatch.sh --expect-step "AOT tests (linux-x64)" --expect-step "AOT tests (win-x64)"'
    ' --expect-step "AOT tests (win-x64, x86-64-v3)" --expect-step "AOT tests (linux-arm64)"'
    ' --expect-step "AOT tests (osx-arm64)" aot=true'
)


class GateAcceptance(unittest.TestCase):
    def aot_gate(self):
        found = [(n, body) for n, (title, body) in gate_sections().items() if title == "NativeAOT matrix"]
        self.assertEqual(1, len(found), "exactly one gate is titled NativeAOT matrix")
        return found[0]

    def test_a17_gate_declares_what_section_3_8_gives(self):
        """A17: the command on one line in backticks, Green exit 0, Evidence exit, Applies at a milestone close, Why R58."""
        _, body = self.aot_gate()
        self.assertIn("Command: `" + EXPECTED_COMMAND + "`\n", body)
        self.assertRegex(body, r"(?m)^Green: exit 0$")
        self.assertRegex(body, r"(?m)^Evidence: exit$")
        self.assertRegex(body, r"(?m)^Applies: a milestone close \(`GATES_BASE=all`\)$")
        why = " ".join(body.split("Why:", 1)[1].split())
        self.assertIn("R58", why)
        self.assertIn("four platforms", why)
        self.assertIn("(gate 5)", why)

    def test_a17_the_gate_is_numbered_10(self):
        """A17: the gate is number 10 (9 until the master merge gave 9 to the data review)."""
        number, _ = self.aot_gate()
        self.assertEqual(10, number)


if __name__ == "__main__":
    unittest.main()
