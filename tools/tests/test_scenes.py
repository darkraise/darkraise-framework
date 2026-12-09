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


class ScenesScriptTests(unittest.TestCase):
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
