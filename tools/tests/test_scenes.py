import importlib.util
import json
import os
import re
import stat
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from test_aot_matrix_acceptance import eval_condition  # noqa: E402  (helper only)
from test_workflows import job_value, jobs, read, step_script, steps, top_level_block  # noqa: E402  (helpers only)

ROOT = os.path.dirname(os.path.dirname(HERE))
SCRIPT = os.path.join(ROOT, "tools", "scenes.sh")
SCENES_IF = "github.event_name == 'workflow_dispatch' && inputs.scenes"
REFUSAL_IF = (
    "${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' || inputs.bench"
    " || inputs.fuzz != '' || inputs.aot }}"
)
REFUSAL_ERROR = "::error::scenes runs alone: unset windows, macos, corpus, references, bench, fuzz and aot"
ARGS_ENV = "SCENES_ARGS: ${{ inputs.scenes_args }}"
ARGS_PATTERN = "^([a-z0-9][a-z0-9-]*(,[a-z0-9][a-z0-9-]*)*)?( ?--frames [0-9]+)?$"


KEEP = os.path.join(ROOT, "tools", "scenes", "keep.py")
CATALOG = os.path.join(ROOT, "tests", "Darkraise.Win32UI.Scenes", "Scenes", "SceneCatalog.cs")
SCENE_FRAMES = (("cards-50", 200), ("list-scroll", 200), ("animation", 200), ("code-edit-10mb", 50), ("grid-sort-100k", 50))


class StubDotnetTestCase(unittest.TestCase):
    """Puts a `dotnet` that only logs its arguments first on the path, so a test sees whether the script built."""

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.log = os.path.join(self.temp.name, "dotnet.log")
        stubs = os.path.join(self.temp.name, "bin")
        os.mkdir(stubs)
        stub = os.path.join(stubs, "dotnet")
        with open(stub, "w", encoding="utf-8", newline="\n") as f:
            f.write('#!/bin/sh\necho "$@" >>"$DOTNET_LOG"\n')
        os.chmod(stub, os.stat(stub).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
        self.env = dict(os.environ, PATH=stubs + os.pathsep + os.environ["PATH"], DOTNET_LOG=self.log)

    def run_script(self, *args):
        return subprocess.run(["bash", SCRIPT, *args], env=self.env, capture_output=True, text=True, timeout=120)


class ScenesScriptTests(StubDotnetTestCase):
    @unittest.skipIf(os.name == "nt", "on Windows the script runs the scenes")
    def test_off_windows_refuses_and_builds_nothing(self):
        out = os.path.join(self.temp.name, "out")
        for args in ([], ["cards-50", "--frames", "3"], ["--jit"], ["--out", out]):
            with self.subTest(args=args):
                result = self.run_script(*args)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertIn("scenes=true", result.stderr)
                self.assertFalse(os.path.exists(self.log), "dotnet was called")
                self.assertFalse(os.path.exists(out), "the output directory was created")

    def test_bad_usage_exits_2(self):
        for args, text in ((["--bogus"], "--bogus"), (["--frames"], "--frames")):
            with self.subTest(args=args):
                result = self.run_script(*args)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertIn(text, result.stderr)
                self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_script_is_executable_and_parses(self):
        parsed = subprocess.run(["bash", "-n", SCRIPT], capture_output=True, text=True, timeout=60)
        self.assertEqual(parsed.returncode, 0, parsed.stderr)
        listed = subprocess.run(
            ["git", "ls-files", "-s", "tools/scenes.sh"], cwd=ROOT, capture_output=True, text=True, timeout=60
        )
        self.assertTrue(listed.stdout.startswith("100755 "), listed.stdout)


def summary(median):
    return {"median": median, "p10": median * 0.9, "p90": median * 1.1}


def scene_report(scene_id, frames):
    return {
        "id": scene_id,
        "failed": False,
        "error": None,
        "controls": 100,
        "frames": frames,
        "warmup": 30,
        "partialShare": 0.0,
        "layoutPasses": 1.0,
        "layoutShare": 0.9 if scene_id == "cards-50" else None,
        "layout": summary(2.0),
        "record": summary(0.0),
        "paint": summary(3.0),
        "present": summary(1.0),
        "frame": summary(6.0),
        "action": summary(2.5),
    }


def report(commit="0123456789abcdef0123456789abcdef01234567"):
    return {
        "schema": 1,
        "build": "nativeaot",
        "machine": "hosted",
        "commit": commit,
        "clientWidth": 960,
        "clientHeight": 640,
        "scale": 1,
        "windows": "10.0.26100",
        "processor": "Example CPU",
        "processorCount": 4,
        "softwareRender": False,
        "scenes": [scene_report(scene_id, frames) for scene_id, frames in SCENE_FRAMES],
    }


def scene_of(document, scene_id):
    return next(scene for scene in document["scenes"] if scene["id"] == scene_id)


def load_keep():
    spec = importlib.util.spec_from_file_location("scenes_keep", KEEP)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class ScenesKeepTests(StubDotnetTestCase):
    def setUp(self):
        super().setUp()
        self.results = os.path.join(self.temp.name, "results.jsonl")
        self.env["DARKRAISE_SCENES_RESULTS"] = self.results

    def write(self, name, document):
        path = os.path.join(self.temp.name, name)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            if isinstance(document, str):
                f.write(document)
            else:
                json.dump(document, f, indent=2)
        return path

    def kept_lines(self):
        with open(self.results, encoding="utf-8") as f:
            return f.read().splitlines()

    def test_keep_from_appends_one_line(self):
        first = report()
        result = self.run_script("--keep", "--from", self.write("first.json", first))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = self.kept_lines()
        self.assertEqual(len(lines), 1)
        self.assertEqual(json.loads(lines[0]), first)

        second = report(commit="fedcba9876543210fedcba9876543210fedcba98")
        result = self.run_script("--keep", "--from", self.write("second.json", second))
        self.assertEqual(result.returncode, 0, result.stderr)
        lines_after = self.kept_lines()
        self.assertEqual(len(lines_after), 2)
        self.assertEqual(lines_after[0], lines[0])
        self.assertEqual(json.loads(lines_after[1]), second)
        self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_keep_refusals(self):
        def changed(edit):
            document = report()
            edit(document)
            return document

        cases = {
            "jit build": changed(lambda d: d.update(build="jit")),
            "failed scene": changed(lambda d: scene_of(d, "list-scroll").update(failed=True, error="boom")),
            "missing scene": changed(lambda d: d.update(scenes=[s for s in d["scenes"] if s["id"] != "animation"])),
            "short run": changed(lambda d: scene_of(d, "code-edit-10mb").update(frames=3)),
            "no warm-up": changed(lambda d: scene_of(d, "cards-50").update(warmup=0)),
            "no machine": changed(lambda d: d.update(machine="")),
            "schema 2": changed(lambda d: d.update(schema=2)),
            "not JSON": "this is not JSON\n",
        }
        good = self.write("good.json", report())
        for appended_first in (False, True):
            for name, document in [*cases.items(), ("no file", None)]:
                with self.subTest(name=name, appended_first=appended_first):
                    if os.path.exists(self.results):
                        os.remove(self.results)
                    before = None
                    if appended_first:
                        self.assertEqual(self.run_script("--keep", "--from", good).returncode, 0)
                        with open(self.results, "rb") as f:
                            before = f.read()
                    path = (
                        os.path.join(self.temp.name, "missing.json")
                        if document is None
                        else self.write(f"{name}.json", document)
                    )
                    result = self.run_script("--keep", "--from", path)
                    self.assertEqual(result.returncode, 1, result.stderr)
                    self.assertTrue(result.stderr.startswith("keep refused: "), result.stderr)
                    if before is None:
                        self.assertFalse(os.path.exists(self.results), "the results file was created")
                    else:
                        with open(self.results, "rb") as f:
                            self.assertEqual(f.read(), before)
        self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_keep_usage(self):
        path = self.write("report.json", report())
        result = self.run_script("--from", path)
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("--keep", result.stderr)
        self.assertFalse(os.path.exists(self.results), "the results file was created")
        if os.name != "nt":
            result = self.run_script("--keep")
            self.assertEqual(result.returncode, 2, result.stderr)
            self.assertIn("scenes=true", result.stderr)
        self.assertFalse(os.path.exists(self.log), "dotnet was called")

    def test_default_counts_match_the_catalog(self):
        with open(CATALOG, encoding="utf-8") as f:
            catalog = re.findall(r'new SceneDefinition\("([a-z0-9-]+)", (\d+),', f.read())
        keep = load_keep()
        self.assertEqual([(scene_id, int(frames)) for scene_id, frames in catalog], list(keep.DEFAULT_FRAMES.items()))
        self.assertEqual(list(keep.DEFAULT_FRAMES.items()), list(SCENE_FRAMES))
        self.assertEqual(keep.DEFAULT_WARMUP, 30)


def script_of(step):
    """A step's script: the `run: |` block, or the text of a one-line `run:`."""
    block = step_script(step)
    if block is not None:
        return block
    for line in step:
        m = re.match(r"^\s*(?:- )?run: (.+)$", line)
        if m:
            return m.group(1) + "\n"
    return None


def stripped(step):
    return [line.strip() for line in step]


class ScenesWorkflowTests(unittest.TestCase):
    def setUp(self):
        self.lines = read("ci.yml")
        self.ci = jobs(self.lines)
        self.body = self.ci.get("scenes")
        self.assertIsNotNone(self.body, "ci.yml has no scenes job")
        self.steps = steps(self.body)

    def input_block(self, name):
        text = "\n".join(top_level_block(self.lines, "on")) + "\n"
        block = re.search(rf"\n      {name}:\n((?:        .*\n)+)", text)
        self.assertIsNotNone(block, f"no {name} input")
        return [line.strip() for line in block.group(1).splitlines()]

    def test_inputs(self):
        scenes = self.input_block("scenes")
        self.assertIn("type: boolean", scenes)
        self.assertIn("default: false", scenes)
        arguments = self.input_block("scenes_args")
        self.assertIn("type: string", arguments)
        self.assertIn("default: ''", arguments)

    def test_job_runs_alone_on_windows(self):
        self.assertEqual(job_value(self.body, "if"), SCENES_IF)
        self.assertEqual(job_value(self.body, "runs-on"), "windows-latest")
        self.assertEqual(job_value(self.body, "timeout-minutes"), "60")
        first = self.steps[0]
        self.assertIn(f"if: {REFUSAL_IF}", stripped(first))
        self.assertIn("shell: bash", stripped(first))
        script = step_script(first)
        self.assertIsNotNone(script, first)
        self.assertIn(REFUSAL_ERROR, script)
        self.assertIn("exit 1", [line.strip() for line in script.splitlines()])
        self.assertFalse(eval_condition(job_value(self.body, "if"), "push"))
        self.assertFalse(eval_condition(job_value(self.body, "if"), "workflow_dispatch", scenes=False))
        self.assertTrue(eval_condition(job_value(self.body, "if"), "workflow_dispatch", scenes=True))
        for name in ("windows", "macos", "corpus", "bench", "aot"):
            self.assertTrue(eval_condition(REFUSAL_IF, "workflow_dispatch", references="", fuzz="", **{name: True}), name)
        self.assertTrue(eval_condition(REFUSAL_IF, "workflow_dispatch", references="png", fuzz=""))
        self.assertTrue(eval_condition(REFUSAL_IF, "workflow_dispatch", references="", fuzz="decode"))
        self.assertFalse(eval_condition(REFUSAL_IF, "workflow_dispatch", references="", fuzz="", scenes=True))

    def test_arguments_reach_the_script_through_the_environment(self):
        mentions = [line.strip() for line in self.body if "inputs.scenes_args" in line]
        self.assertTrue(mentions, "the job never reads inputs.scenes_args")
        for line in mentions:
            self.assertEqual(line, ARGS_ENV)
        checkout = next(i for i, step in enumerate(self.steps) if any("uses: actions/checkout@v4" in line for line in step))
        check = self.steps[checkout + 1]
        self.assertIn(ARGS_ENV, stripped(check))
        self.assertIn(ARGS_PATTERN, script_of(check))
        pattern = re.compile(ARGS_PATTERN)
        for accepted in ("", "cards-50", "code-edit-10mb,grid-sort-100k --frames 3", "--frames 3"):
            self.assertIsNotNone(pattern.match(accepted), accepted)
        for refused in ("--out x", "--keep", "--jit", "a;b", "$(x)"):
            self.assertIsNone(pattern.match(refused), refused)

    def test_fixed_scenes_step_and_upload(self):
        named = [step for step in self.steps if step[0].strip() == "- name: Fixed scenes"]
        self.assertEqual(len(named), 1)
        fixed = named[0]
        self.assertIn("shell: bash", stripped(fixed))
        self.assertIn(ARGS_ENV, stripped(fixed))
        runs = [line.strip() for line in script_of(fixed).splitlines() if "tools/scenes.sh" in line]
        self.assertEqual(len(runs), 1, fixed)
        self.assertTrue(runs[0].startswith("tools/scenes.sh "), runs[0])
        self.assertTrue(runs[0].endswith(' --out "$RUNNER_TEMP/scenes"'), runs[0])

        uploads = [step for step in self.steps if any("uses: actions/upload-artifact@v4" in line for line in step)]
        self.assertEqual(len(uploads), 1)
        upload = stripped(uploads[0])
        self.assertIn("if: always()", upload)
        self.assertIn("name: scenes-report", upload)
        self.assertIn("path: ${{ runner.temp }}/scenes", upload)
        self.assertLess(self.steps.index(fixed), self.steps.index(uploads[0]))

        last = self.steps[-1]
        self.assertIn("if: always()", stripped(last))
        self.assertEqual(script_of(last).strip(), "dotnet build-server shutdown || true")

    def test_bench_and_fuzz_refuse_a_scenes_dispatch(self):
        bench = steps(self.ci["bench"])[0]
        refusal = next(line.strip()[len("if: "):] for line in bench if line.strip().startswith("if: "))
        self.assertTrue(eval_condition(refusal, "workflow_dispatch", references="", fuzz="", scenes=True))
        self.assertRegex(step_script(bench), r"::error::bench runs alone: unset .*\bscenes\b")
        fuzz = steps(self.ci["fuzz"])[0]
        combined = next(line for line in fuzz if line.strip().startswith("COMBINED:"))
        self.assertIn("inputs.scenes", combined)
        self.assertRegex(step_script(fuzz), r"::error::fuzz runs alone: unset .*\bscenes\b")

    def test_nothing_runs_it_on_a_push(self):
        group = next(line for line in top_level_block(self.lines, "concurrency") if line.strip().startswith("group:"))
        self.assertIn("${{ inputs.scenes }}", group)
        self.assertIn("${{ inputs.scenes_args }}", group)
        self.assertIn("!inputs.scenes", job_value(self.ci["portable"], "if"))
        for name, body in self.ci.items():
            if name != "scenes":
                self.assertFalse(any("tools/scenes.sh" in line for line in body), name)
        for workflow in ("portable-tests.yml", "publish.yml"):
            self.assertFalse(any("tools/scenes.sh" in line for line in read(workflow)), workflow)


if __name__ == "__main__":
    unittest.main()
