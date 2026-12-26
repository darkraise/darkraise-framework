"""Acceptance tests of the Windows captures in CI spec (A1 to A13 and A17), written from the spec's text.

Run: python3 -m unittest discover -s tools/tests -p 'test_windows_captures_ci_acceptance.py'
"""

import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import unittest

import yaml

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from test_ci_wait import BRANCH, CiFixture, job  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CI_YML = os.path.join(ROOT, ".github", "workflows", "ci.yml")
TOOLS = os.path.join(ROOT, "tools")
CI_CAPTURE = os.path.join(TOOLS, "ci-capture.sh")
CI_DISPATCH = os.path.join(TOOLS, "ci-dispatch.sh")
FAKE_GH = os.path.join(ROOT, "tools", "tests", "fixtures", "fake-gh")
BASH = ["bash", "--noprofile", "--norc", "-e", "-o", "pipefail"]


# ---------------------------------------------------------------------------------------------------------------
# The workflow, read as data and evaluated for the subset of GitHub expressions the conditions use.
# ---------------------------------------------------------------------------------------------------------------

def workflow():
    with open(CI_YML, encoding="utf-8") as handle:
        return yaml.safe_load(handle)


def dispatch_inputs(wf):
    return (wf.get("on") or wf.get(True))["workflow_dispatch"]["inputs"]


def defaults(wf):
    return {name: spec.get("default") for name, spec in dispatch_inputs(wf).items()}


TOKEN = re.compile(r"\s*(\|\||&&|==|!=|!|\(|\)|'(?:[^']|'')*'|[A-Za-z_][A-Za-z0-9_.]*)")


def tokens_of(text):
    out, pos = [], 0
    text = text.strip()
    while pos < len(text):
        match = TOKEN.match(text, pos)
        if not match:
            raise ValueError(f"cannot read {text[pos:]!r} in {text!r}")
        out.append(match.group(1))
        pos = match.end()
    return out


def truthy(value):
    return bool(value) and value != "false"


def evaluate(expression, context):
    """GitHub's `||`, `&&`, `!`, `==`, `!=`, parentheses, strings and context names; `${{ }}` wrappers stripped."""
    text = expression.strip()
    if text.startswith("${{") and text.endswith("}}"):
        text = text[3:-2]
    toks = tokens_of(text)
    pos = [0]

    def peek():
        return toks[pos[0]] if pos[0] < len(toks) else None

    def take():
        pos[0] += 1
        return toks[pos[0] - 1]

    def primary():
        tok = take()
        if tok == "(":
            value = either()
            assert take() == ")"
            return value
        if tok.startswith("'"):
            return tok[1:-1].replace("''", "'")
        if tok == "true":
            return True
        if tok == "false":
            return False
        return context[tok]

    def unary():
        if peek() == "!":
            take()
            return not truthy(unary())
        return primary()

    def equality():
        left = unary()
        while peek() in ("==", "!="):
            op = take()
            right = unary()
            same = (left == right) or (str(left).lower() == str(right).lower())
            left = same if op == "==" else not same
        return left

    def both():
        left = equality()
        while peek() == "&&":
            take()
            right = equality()
            left = right if truthy(left) else left
        return left

    def either():
        left = both()
        while peek() == "||":
            take()
            right = both()
            left = left if truthy(left) else right
        return left

    result = either()
    assert peek() is None, f"unread tokens in {expression!r}"
    return result


def context(wf, event, **inputs):
    values = defaults(wf)
    values.update(inputs)
    unknown = set(inputs) - set(values)
    assert not unknown, unknown
    ctx = {f"inputs.{name}": value for name, value in values.items()}
    ctx["github.event_name"] = event
    return ctx


def named_step(job_spec, name):
    for step in job_spec["steps"]:
        if step.get("name") == name:
            return step
    raise AssertionError(f"no step named {name!r}")


def step_env(step, **values):
    """The environment GitHub builds from a step's `env:`, with the dispatch inputs substituted."""
    env = {}
    for key, raw in (step.get("env") or {}).items():
        text = str(raw)
        for name, value in values.items():
            text = text.replace("${{ " + name + " }}", value)
        env[key] = text
    return env


def run_script(script, cwd, env):
    full = {**os.environ, **env}
    return subprocess.run([*BASH, "-c", script], cwd=cwd, env=full, capture_output=True, text=True, timeout=120)


# ---------------------------------------------------------------------------------------------------------------
# Table of accepted and rejected values of the spec's 3.1, used for the workflow and for tools/ci-capture.sh.
# ---------------------------------------------------------------------------------------------------------------

ACCEPT = [
    ("Card", ""),
    ("Card,Margins & padding", ""),
    ("Image Editor: Surfaces", ""),
    ("12", ""),
    ("Card,12,Node graph", "--preset flat"),
    (" Card , Foo ", ""),
    ("a'b\"c$d`e", ""),
    ("--showcase", ""),
    ("Card", "--preset default"),
    ("Card", "--preset default,flat"),
    ("Card", "--density compact"),
    ("Card", "--density compact,comfortable,spacious"),
    ("Card", "--state dialog-ImageSize"),
    ("Card", "--state a,B_2.x-y,9z"),
    ("Card", "--size 1400x900"),
    ("Card", "--size 1x1"),
    ("Card", "--size 9999x9999"),
    ("Card", "--preset flat --density compact --state s1 --size 800x600"),
    ("Card", "--size 800x600 --state s1 --density compact --preset flat"),
]
# (captures, captures_args, only_for_the_workflow)
REJECT = [
    ("", "", False),
    ("Card,", "", False),
    (",Card", "", False),
    ("Card,,Foo", "", False),
    ("Card, ,Foo", "", False),
    ("-Card", "", False),
    ("Card,-x", "", False),
    ("--all", "", False),
    ("Card,--showcase", "", False),
    ("Café", "", False),
    ("日本", "", False),
    ("Card\tx", "", False),
    ("Card\nFoo", "", False),
    ("Card\x01", "", False),
    ("Card\x7f", "", False),
    ("--showcase", "--preset flat", False),
    ("--showcase", "--size 1x1", False),
    ("Card", "--mode dark", False),
    ("Card", "--timeout 5", False),
    ("Card", "--all", False),
    ("Card", "--bogus 1", False),
    ("Card", "--no-build", False),
    ("Card", "--out x", True),
    ("Card", "--preset default --preset flat", False),
    ("Card", "--size 1x1 --size 2x2", False),
    ("Card", "--preset", False),
    ("Card", "--preset purple", False),
    ("Card", "--preset default,", False),
    ("Card", "--preset Default", False),
    ("Card", "--density huge", False),
    ("Card", "--density compact,", False),
    ("Card", "--state", False),
    ("Card", "--state --out", False),
    ("Card", "--state -x", False),
    ("Card", "--state _x", False),
    ("Card", "--state a,,b", False),
    ("Card", "--size 1400", False),
    ("Card", "--size 1400x", False),
    ("Card", "--size x900", False),
    ("Card", "--size 12345x1", False),
    ("Card", "--size 1x12345", False),
    ("Card", "--size 1400X900", False),
    ("Card", "--size -1x5", False),
    ("Card", "--size 14 00x9", False),
    ("Card", "flat", True),
    ("Card", "--preset flat extra", True),
]


class WorkflowFixture(unittest.TestCase):
    def setUp(self):
        self.wf = workflow()
        self.captures = self.wf["jobs"]["captures"]

    def condition(self, job_name, event, **inputs):
        return truthy(evaluate(self.wf["jobs"][job_name]["if"], context(self.wf, event, **inputs)))

    def tmp(self):
        path = os.path.realpath(tempfile.mkdtemp(prefix="qa-captures-"))
        self.addCleanup(shutil.rmtree, path, True)
        return path


# ---------------------------------------------------------------------------------------------------------------
# A1, A2, A3 (static part), A5, A6, A7
# ---------------------------------------------------------------------------------------------------------------

class WorkflowShapeTests(WorkflowFixture):
    def test_a1_inputs_and_job_declared(self):
        inputs = dispatch_inputs(self.wf)
        for name in ("captures", "captures_args"):
            self.assertIn(name, inputs)
            self.assertEqual("string", inputs[name]["type"], name)
            self.assertEqual("", inputs[name]["default"], name)
        self.assertEqual("windows-latest", self.captures["runs-on"])
        self.assertEqual(60, self.captures["timeout-minutes"])
        self.assertTrue(self.condition("captures", "workflow_dispatch", captures="Card"))
        self.assertTrue(self.condition("captures", "workflow_dispatch", captures="--showcase"))
        self.assertFalse(self.condition("captures", "workflow_dispatch", captures=""))

    def test_a1_script_steps_run_under_bash(self):
        default_shell = ((self.captures.get("defaults") or {}).get("run") or {}).get("shell")
        scripts = [step for step in self.captures["steps"] if "run" in step]
        self.assertGreaterEqual(len(scripts), 4)
        for step in scripts:
            self.assertEqual("bash", step.get("shell", default_shell), step.get("name"))

    def test_a2_a_push_never_runs_the_captures_job(self):
        for captures in ("", "Card", "--showcase"):
            for args in ("", "--size 1x1"):
                with self.subTest(captures=captures, args=args):
                    self.assertFalse(self.condition("captures", "push", captures=captures, captures_args=args))
        triggers = self.wf.get("on") or self.wf.get(True)
        self.assertIn("push", triggers)
        self.assertNotIn("pull_request", triggers)

    def test_a2_a_dispatch_with_empty_captures_skips_the_job(self):
        for extra in ({}, {"windows": True}, {"macos": True}, {"aot": True}, {"captures_args": "--size 1x1"},
                      {"corpus": True}, {"scenes": True}):
            with self.subTest(extra=extra):
                self.assertFalse(self.condition("captures", "workflow_dispatch", captures="", **extra))

    def test_a3_the_job_uploads_the_output_directory_as_captures_even_after_a_failure(self):
        steps = self.captures["steps"]
        uploads = [s for s in steps if str(s.get("uses", "")).startswith("actions/upload-artifact")]
        self.assertEqual(1, len(uploads))
        upload = uploads[0]
        self.assertEqual("captures", upload["with"]["name"])
        self.assertEqual("${{ runner.temp }}/captures", upload["with"]["path"])
        self.assertEqual("always()", str(upload["if"]).replace("${{", "").replace("}}", "").strip())
        runs = [i for i, s in enumerate(steps) if "tools/capture.sh" in str(s.get("run", ""))]
        self.assertEqual(1, len(runs))
        self.assertLess(runs[0], steps.index(upload))
        self.assertFalse(steps[runs[0]].get("continue-on-error"))

    def test_a5_windows_macos_and_aot_may_share_the_run(self):
        for shared in ({"windows": True}, {"macos": True}, {"aot": True},
                       {"windows": True, "macos": True, "aot": True}):
            with self.subTest(shared=shared):
                self.assertTrue(self.condition("captures", "workflow_dispatch", captures="Card", **shared))
                refuse = named_step(self.captures, "Refuse combined inputs")
                ctx = context(self.wf, "workflow_dispatch", captures="Card", **shared)
                self.assertFalse(truthy(evaluate(refuse["if"], ctx)))
        self.assertTrue(self.condition("windows", "workflow_dispatch", captures="Card", windows=True))
        self.assertTrue(self.condition("aot", "workflow_dispatch", captures="Card", aot=True))
        self.assertTrue(self.condition("portable", "workflow_dispatch", captures="Card", macos=True))

    def test_a5_other_inputs_fail_in_a_refusal_step(self):
        refuse = named_step(self.captures, "Refuse combined inputs")
        self.assertIs(refuse, self.captures["steps"][0])
        for name, value in (("references", "png"), ("corpus", True), ("bench", True), ("fuzz", "icc-profile"),
                            ("scenes", True)):
            with self.subTest(name):
                ctx = context(self.wf, "workflow_dispatch", captures="Card", **{name: value})
                self.assertTrue(truthy(evaluate(refuse["if"], ctx)))
                work = self.tmp()
                result = run_script(refuse["run"], work, {})
                self.assertEqual(1, result.returncode)
                self.assertIn("::error::", result.stdout)

    def test_a5_the_bench_fuzz_and_scenes_refusals_include_captures(self):
        wf = self.wf
        bench = named_step(wf["jobs"]["bench"], "Refuse combined inputs")
        scenes = named_step(wf["jobs"]["scenes"], "Refuse combined inputs")
        fuzz = named_step(wf["jobs"]["fuzz"], "Inputs")
        fuzz_env = fuzz["env"]["COMBINED"]
        cases = (
            ("bench", bench["if"], {"bench": True}, bench["run"], {}),
            ("scenes", scenes["if"], {"scenes": True}, scenes["run"], {}),
            ("fuzz", fuzz_env, {"fuzz": "icc-profile"}, fuzz["run"], {"FUZZ": "icc-profile", "FUZZ_MINUTES": "5"}),
        )
        for name, expression, own, script, env in cases:
            with self.subTest(name):
                alone = context(wf, "workflow_dispatch", **own)
                self.assertFalse(truthy(evaluate(expression, alone)), "refuses a run of its own input")
                beside = context(wf, "workflow_dispatch", captures="Card", **own)
                refused = evaluate(expression, beside)
                self.assertTrue(truthy(refused))
                if name == "fuzz":
                    work = self.tmp()
                    result = run_script(script, work, {**env, "COMBINED": "true"})
                    self.assertEqual(1, result.returncode)
                    self.assertIn("captures", result.stdout)
                else:
                    work = self.tmp()
                    result = run_script(script, work, {})
                    self.assertEqual(1, result.returncode)
                    self.assertIn("captures", result.stdout)

    def test_a6_a_captures_only_dispatch_skips_portable(self):
        self.assertFalse(self.condition("portable", "workflow_dispatch", captures="Card"))
        self.assertFalse(self.condition("portable", "workflow_dispatch", captures="--showcase"))
        self.assertFalse(self.condition("portable", "workflow_dispatch", captures="Card", captures_args="--size 1x1"))
        self.assertFalse(self.condition("portable", "workflow_dispatch", captures="Card", windows=True))
        for shared in ("macos", "aot"):
            with self.subTest(shared):
                self.assertTrue(self.condition("portable", "workflow_dispatch", captures="Card", **{shared: True}))

    def test_a6_the_other_dispatches_and_pushes_keep_their_portable_behaviour(self):
        self.assertTrue(self.condition("portable", "push"))
        self.assertTrue(self.condition("portable", "workflow_dispatch"))
        self.assertTrue(self.condition("portable", "workflow_dispatch", corpus=True))
        self.assertFalse(self.condition("portable", "workflow_dispatch", windows=True))
        for name, value in (("references", "png"), ("bench", True), ("fuzz", "icc-profile"), ("scenes", True)):
            with self.subTest(name):
                self.assertFalse(self.condition("portable", "workflow_dispatch", **{name: value}))

    def test_a7_the_concurrency_group_includes_both_inputs(self):
        group = self.wf["concurrency"]["group"]
        self.assertIn("${{ inputs.captures }}", group)
        self.assertIn("${{ inputs.captures_args }}", group)

        def rendered(captures, args):
            return re.sub(r"\$\{\{\s*inputs\.captures\s*\}\}", captures, re.sub(
                r"\$\{\{\s*inputs\.captures_args\s*\}\}", args, group))

        self.assertNotEqual(rendered("Card", ""), rendered("Foo", ""))
        self.assertNotEqual(rendered("Card", ""), rendered("Card", "--size 1x1"))


# ---------------------------------------------------------------------------------------------------------------
# A3 and A4: the validation step and the Captures step, run through bash from the workflow's text.
# ---------------------------------------------------------------------------------------------------------------

class ValidationStepTests(WorkflowFixture):
    def validate(self, captures, args):
        step = named_step(self.captures, "Validate the capture inputs")
        env = step_env(step, **{"inputs.captures": captures, "inputs.captures_args": args})
        self.assertEqual({"CAPTURES", "CAPTURES_ARGS", "LC_ALL"}, set(env) & {"CAPTURES", "CAPTURES_ARGS", "LC_ALL"})
        self.assertEqual(captures, env["CAPTURES"])
        self.assertEqual(args, env["CAPTURES_ARGS"])
        self.assertEqual("C", env["LC_ALL"])
        return run_script(step["run"], self.tmp(), env)

    def test_a4_neither_input_is_interpolated_into_script_text(self):
        for step in self.captures["steps"]:
            if "run" in step:
                self.assertNotIn("${{", step["run"], step.get("name"))
                self.assertNotRegex(step["run"], r"inputs\.captures", step.get("name"))
        marker_dir = self.tmp()
        marker = os.path.join(marker_dir, "injected")
        for captures in (f"$(touch {marker})", f"`touch {marker}`", f"Card;touch {marker}", f"Card' ; touch {marker} ; '"):
            with self.subTest(captures):
                result = self.validate(captures, "")
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertFalse(os.path.exists(marker))

    def test_a4_accepts_every_form_of_the_table(self):
        for captures, args in ACCEPT:
            with self.subTest(captures=captures, args=args):
                result = self.validate(captures, args)
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)

    def test_a4_refuses_every_rejected_value(self):
        for captures, args, _workflow_only in REJECT:
            with self.subTest(captures=captures, args=args):
                result = self.validate(captures, args)
                self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                self.assertIn("::error::", result.stdout)

    def test_a4_a_part_with_a_newline_cannot_start_a_second_workflow_command(self):
        result = self.validate("Card\n::error::forged", "")
        self.assertEqual(1, result.returncode)
        lines = [line for line in result.stdout.splitlines() if line.startswith("::")]
        self.assertEqual(1, len(lines), result.stdout)


MANIFEST_HEAD = "default\tcomfortable"


def page_row(mode, index, label, file=None, extra="center=#112233"):
    file = file if file is not None else f"{mode}-{index}.png"
    return f"{MANIFEST_HEAD}\t{mode}\t{index}\t{label}\t{file}" + (f"\t{extra}" if extra else "")


def error_row(mode, index, label, message="boom"):
    return f"{MANIFEST_HEAD}\t{mode}\t{index}\t{label}\tERROR: {message}"


def showcase_row(target, mode):
    return f"{target}\t{mode}\t{target.lower()}-{mode}.png\tcenter=#112233"


class CapturesStepTests(WorkflowFixture):
    FAKE_CAPTURE = r"""#!/usr/bin/env bash
printf '%s\n' "$@" >"$FAKE_ARGV"
out=""
while [ $# -gt 0 ]; do
  if [ "$1" = --out ]; then out=$2; fi
  shift
done
mkdir -p "$out" .superpowers/run
if [ -n "${FAKE_MANIFEST:-}" ]; then cp "$FAKE_MANIFEST" "$out/manifest.tsv"; fi
echo build >.superpowers/run/capture-build.log
echo run >.superpowers/run/capture-run.log
exit "${FAKE_RC:-0}"
"""

    def run_step(self, captures, args, manifest_lines=None, rc=0, newline="\r\n"):
        work = self.tmp()
        os.makedirs(os.path.join(work, "tools"))
        script = os.path.join(work, "tools", "capture.sh")
        with open(script, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(self.FAKE_CAPTURE)
        os.chmod(script, os.stat(script).st_mode | stat.S_IXUSR)
        runner_temp = os.path.join(work, "runner-temp")
        os.makedirs(runner_temp)
        summary = os.path.join(work, "summary.md")
        open(summary, "w").close()
        argv = os.path.join(work, "argv.txt")
        env = step_env(named_step(self.captures, "Captures"),
                       **{"inputs.captures": captures, "inputs.captures_args": args})
        env.update({"RUNNER_TEMP": runner_temp, "GITHUB_STEP_SUMMARY": summary, "FAKE_ARGV": argv,
                    "FAKE_RC": str(rc)})
        if manifest_lines is not None:
            manifest = os.path.join(work, "manifest.fake")
            with open(manifest, "w", encoding="utf-8", newline="") as handle:
                handle.write("".join(line + newline for line in manifest_lines))
            env["FAKE_MANIFEST"] = manifest
        result = run_script(named_step(self.captures, "Captures")["run"], work, env)
        with open(summary, encoding="utf-8") as handle:
            summary_text = handle.read()
        calls = []
        if os.path.exists(argv):
            with open(argv, encoding="utf-8") as handle:
                calls = handle.read().splitlines()
        return result, summary_text, calls, os.path.join(runner_temp, "captures")

    def test_a3_pages_run_with_both_modes_the_options_and_the_output_under_runner_temp(self):
        rows = [page_row("dark", "003", "Card"), page_row("light", "003", "Card")]
        result, _summary, argv, out = self.run_step("Card", "--preset flat --size 1400x900", rows)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["--mode", "dark,light", "--preset", "flat", "--size", "1400x900", "--out", out, "Card"], argv)

    def test_a3_several_pages_stay_one_argument(self):
        rows = [page_row("dark", "003", "Card"), page_row("dark", "012", "Margins & padding"),
                page_row("light", "003", "Card"), page_row("light", "012", "Margins & padding")]
        result, _summary, argv, out = self.run_step("Card,Margins & padding", "", rows)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["--mode", "dark,light", "--out", out, "Card,Margins & padding"], argv)

    def test_a3_showcase_runs_capture_sh_showcase(self):
        rows = [showcase_row("Launcher", "dark"), showcase_row("Launcher", "light")]
        result, _summary, argv, out = self.run_step("--showcase", "", rows)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["--showcase", "--out", out], argv)

    def test_a3_capture_logs_come_back_in_the_uploaded_directory_even_after_a_failure(self):
        rows = [page_row("dark", "003", "Card")]
        for rc in (0, 3):
            with self.subTest(rc=rc):
                _result, _summary, _argv, out = self.run_step("Card", "", rows, rc=rc)
                self.assertTrue(os.path.isfile(os.path.join(out, "capture-build.log")))
                self.assertTrue(os.path.isfile(os.path.join(out, "capture-run.log")))
                self.assertTrue(os.path.isfile(os.path.join(out, "manifest.tsv")))

    def test_a8_a_complete_capture_passes_and_the_summary_lists_each_row(self):
        rows = [page_row("dark", "003", "Card"), page_row("light", "003", "Card"),
                page_row("dark", "012", "Image Editor: Surfaces [dialog-X]"),
                page_row("light", "012", "Image Editor: Surfaces [dialog-X]")]
        result, summary, _argv, _out = self.run_step("card,12 ,Image Editor: Surfaces", "", rows)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("## Captures", summary)
        self.assertEqual(2, summary.count("Card"))
        self.assertEqual(2, summary.count("Image Editor: Surfaces"))
        self.assertIn("dark", summary)
        self.assertIn("light", summary)
        self.assertNotIn("\r", summary)

    def test_a8_a_non_zero_exit_of_capture_sh_fails_the_step_and_keeps_the_summary(self):
        rows = [page_row("dark", "003", "Card"), page_row("light", "003", "Card")]
        result, summary, _argv, _out = self.run_step("Card", "", rows, rc=7)
        self.assertNotEqual(0, result.returncode)
        self.assertIn("## Captures", summary)
        self.assertIn("Card", summary)

    def test_a8_an_error_row_fails_the_step_and_the_summary_lists_it(self):
        rows = [page_row("dark", "003", "Card"), error_row("light", "003", "Card", "kaboom"),
                page_row("dark", "004", "Foo"), page_row("light", "004", "Foo")]
        result, summary, _argv, _out = self.run_step("Card,Foo", "", rows)
        self.assertNotEqual(0, result.returncode)
        self.assertIn("kaboom", summary)
        self.assertIn("Foo", summary)
        self.assertNotIn("\r", summary)

    def test_a8_a_requested_page_without_a_row_fails_the_step_and_is_named(self):
        rows = [page_row("dark", "003", "Card"), page_row("light", "003", "Card")]
        result, summary, _argv, _out = self.run_step("Card,Nonesuch", "", rows)
        self.assertNotEqual(0, result.returncode)
        self.assertIn("Nonesuch", result.stdout + result.stderr)
        self.assertNotIn("Card ", (result.stdout + result.stderr).replace("::error::", ""))
        self.assertIn("## Captures", summary)
        self.assertIn("Card", summary)

    def test_a8_an_index_without_a_row_and_a_label_prefix_fail_while_state_labels_match(self):
        rows = [page_row("dark", "003", "Image Editor: Surfaces [dialog-X]")]
        for captures, passes in (("3", True), ("03", True), ("Image Editor: Surfaces", True),
                                 ("IMAGE EDITOR: SURFACES", True), ("4", False), ("13", False),
                                 ("Image", False), ("Image Editor", False)):
            with self.subTest(captures):
                result, _summary, _argv, _out = self.run_step(captures, "", rows)
                if passes:
                    self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                else:
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn(captures, result.stdout + result.stderr)

    def test_a8_a_missing_manifest_fails_a_page_capture(self):
        result, _summary, _argv, _out = self.run_step("Card", "", None)
        self.assertNotEqual(0, result.returncode)
        self.assertIn("Card", result.stdout + result.stderr)

    def test_a8_the_showcase_fails_on_an_error_row_or_a_non_zero_exit_and_lists_its_rows(self):
        rows = [showcase_row("Launcher", "dark"), showcase_row("Launcher", "light")]
        result, summary, _argv, _out = self.run_step("--showcase", "", rows)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("## Captures", summary)
        self.assertEqual(2, summary.count("Launcher"))

        rows = [showcase_row("Launcher", "dark"), "Launcher\tlight\tERROR: kaboom"]
        result, summary, _argv, _out = self.run_step("--showcase", "", rows)
        self.assertNotEqual(0, result.returncode)
        self.assertIn("kaboom", summary)

        rows = [showcase_row("Launcher", "dark"), showcase_row("Launcher", "light")]
        result, summary, _argv, _out = self.run_step("--showcase", "", rows, rc=9)
        self.assertNotEqual(0, result.returncode)
        self.assertIn("Launcher", summary)


# ---------------------------------------------------------------------------------------------------------------
# A9: tools/ci-dispatch.sh and CI_DISPATCH_RUN_FILE
# ---------------------------------------------------------------------------------------------------------------

WATCH_WRAPPER = """#!/usr/bin/env bash
# Records the run file's content the first time gh is asked about the dispatched run (the waiting phase).
case "$*" in
  *actions/runs/*|"run watch"*|"run view"*)
    if [ -n "${WATCH_RUN_FILE:-}" ] && [ ! -e "$WATCH_SEEN" ]; then
      if [ -f "$WATCH_RUN_FILE" ]; then cp "$WATCH_RUN_FILE" "$WATCH_SEEN"; else : >"$WATCH_SEEN.absent"; fi
    fi ;;
esac
exec "$FAKE_GH_REAL" "$@"
"""


class CiFixtureCase(unittest.TestCase):
    def fixture(self):
        fixture = CiFixture()
        self.addCleanup(fixture.close)
        return fixture


class DispatchRunFileTests(CiFixtureCase):
    def test_a9_the_run_file_holds_the_id_before_the_wait_begins(self):
        f = self.fixture()
        wrapper_dir = os.path.join(f.dir, "wrapper")
        os.makedirs(wrapper_dir)
        wrapper = os.path.join(wrapper_dir, "gh")
        with open(wrapper, "w", encoding="utf-8") as handle:
            handle.write(WATCH_WRAPPER)
        os.chmod(wrapper, 0o755)
        run_file = os.path.join(f.dir, "run-id")
        seen = os.path.join(f.dir, "seen")
        f.scenario_with([], [f.run_record(4242, "workflow_dispatch")])
        code, out, err = f.run(CI_DISPATCH, "captures=Card", env={
            "PATH": wrapper_dir + os.pathsep + FAKE_GH + os.pathsep + os.environ["PATH"],
            "FAKE_GH_REAL": os.path.join(FAKE_GH, "gh"), "CI_DISPATCH_RUN_FILE": run_file,
            "WATCH_RUN_FILE": run_file, "WATCH_SEEN": seen})
        self.assertEqual(0, code, out + err)
        self.assertFalse(os.path.exists(seen + ".absent"), "the run file did not exist when the wait began")
        with open(seen, encoding="utf-8") as handle:
            self.assertEqual("4242\n", handle.read())
        with open(run_file, encoding="utf-8") as handle:
            self.assertEqual("4242\n", handle.read())

    def test_a9_the_file_is_written_whatever_the_run_concluded(self):
        f = self.fixture()
        run_file = os.path.join(f.dir, "run-id")
        f.scenario_with([], [f.run_record(77, "workflow_dispatch", "failure")])
        code, out, err = f.run(CI_DISPATCH, "captures=Card", env={"CI_DISPATCH_RUN_FILE": run_file})
        self.assertEqual(1, code, out + err)
        with open(run_file, encoding="utf-8") as handle:
            self.assertEqual("77\n", handle.read())

    def test_a9_unset_or_empty_the_output_and_exit_codes_do_not_change(self):
        def scenario(f):
            f.scenario_with([f.run_record(5, "workflow_dispatch")], [f.run_record(6, "workflow_dispatch")])

        for conclusion, expected in (("success", 0), ("failure", 1)):
            with self.subTest(conclusion):
                results = []
                for env in (None, {"CI_DISPATCH_RUN_FILE": ""},
                            {"CI_DISPATCH_RUN_FILE": os.path.join(tempfile.gettempdir(), "qa-never-used-run-file")}):
                    f = self.fixture()
                    f.scenario_with([f.run_record(5, "workflow_dispatch")],
                                    [f.run_record(6, "workflow_dispatch", conclusion)])
                    results.append(f.run(CI_DISPATCH, "captures=Card", env=env))
                    if env and env["CI_DISPATCH_RUN_FILE"]:
                        os.path.exists(env["CI_DISPATCH_RUN_FILE"]) and os.remove(env["CI_DISPATCH_RUN_FILE"])
                self.assertEqual(expected, results[0][0], results[0][1] + results[0][2])
                self.assertEqual(results[0], results[1])
                self.assertEqual(results[0], results[2])

    def test_a9_a_refused_dispatch_writes_no_run_file(self):
        f = self.fixture()
        run_file = os.path.join(f.dir, "run-id")
        f.scenario_with([], [f.run_record(5, "workflow_dispatch")])
        f.git(f.work, "commit", "-q", "--allow-empty", "-m", "ahead")
        code, out, err = f.run(CI_DISPATCH, "captures=Card", env={"CI_DISPATCH_RUN_FILE": run_file})
        self.assertEqual(2, code, out + err)
        self.assertFalse(os.path.exists(run_file))


# ---------------------------------------------------------------------------------------------------------------
# A10, A11, A12, A17: tools/ci-capture.sh on the CiFixture git origin and the fake gh
# ---------------------------------------------------------------------------------------------------------------

def png_names(rows):
    return {row.split("\t")[-2 if "center=" in row else -1] for row in rows}


class CiCaptureCase(CiFixtureCase):
    RUN_ID = 101

    def artifact(self, f, files, run_id=None, record=None, dispatch_conclusion="success"):
        run_id = run_id or self.RUN_ID
        f.scenario_with([], [record or f.run_record(run_id, "workflow_dispatch", dispatch_conclusion)])
        with open(f.scenario, encoding="utf-8") as handle:
            scenario = json.load(handle)
        if files is not None:
            scenario["artifacts"] = {str(run_id): {"captures": files}}
        with open(f.scenario, "w", encoding="utf-8") as handle:
            json.dump(scenario, handle)

    def out_dir(self, f):
        return os.path.join(f.dir, "out")

    @staticmethod
    def manifest(rows):
        return "".join(row + "\r\n" for row in rows)

    def dispatches(self, f):
        return [call for call in f.gh_calls() if call[:2] == ["workflow", "run"]]

    def downloads(self, f):
        return [call for call in f.gh_calls() if call[:2] == ["run", "download"]]


class CiCaptureDispatchTests(CiCaptureCase):
    PAGES = [page_row("dark", "003", "Card"), page_row("light", "003", "Card"),
             page_row("dark", "012", "Margins & padding"), page_row("light", "012", "Margins & padding")]

    def files_for(self, rows):
        files = {"manifest.tsv": self.manifest(rows)}
        for row in rows:
            fields = row.split("\t")
            if not fields[5].startswith("ERROR"):
                files[fields[5]] = "png"
        return files

    def test_a10_pages_dispatch_the_joined_list_download_the_artifact_and_print_each_png(self):
        f = self.fixture()
        self.artifact(f, self.files_for(self.PAGES))
        out = self.out_dir(f)
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", out, "Card", "Margins & padding")
        self.assertEqual(0, code, stdout + stderr)
        self.assertEqual([["workflow", "run", "ci.yml", "--ref", BRANCH, "-f", "captures=Card,Margins & padding"]],
                         self.dispatches(f))
        downloads = self.downloads(f)
        self.assertEqual(1, len(downloads))
        self.assertEqual(["run", "download", "101"], downloads[0][:3])
        self.assertEqual("captures", downloads[0][downloads[0].index("-n") + 1])
        self.assertEqual(os.path.realpath(out), os.path.realpath(downloads[0][downloads[0].index("-D") + 1]))
        real = os.path.realpath(out)
        self.assertNotIn("\r", stdout)
        lines = stdout.splitlines()
        self.assertIn("captured 4 page(s):", lines)
        start = lines.index("captured 4 page(s):")
        expected = [
            "  default/comfortable/dark  #003  Card", os.path.join(real, "dark-003.png"),
            "  default/comfortable/light  #003  Card", os.path.join(real, "light-003.png"),
            "  default/comfortable/dark  #012  Margins & padding", os.path.join(real, "dark-012.png"),
            "  default/comfortable/light  #012  Margins & padding", os.path.join(real, "light-012.png"),
        ]
        self.assertEqual(expected, lines[start + 1:start + 9])
        for path in expected[1::2]:
            self.assertTrue(os.path.isabs(path) and os.path.isfile(path), path)
        self.assertIn("https://github.com/owner/repo/actions/runs/101", "\n".join(lines[:start]))

    def test_a10_options_travel_in_captures_args_and_only_when_given(self):
        f = self.fixture()
        self.artifact(f, self.files_for(self.PAGES))
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "--size", "1400x900", "--preset", "flat",
                                     "--density", "compact", "--state", "s1", "Card")
        self.assertEqual(0, code, stdout + stderr)
        calls = self.dispatches(f)
        self.assertEqual(1, len(calls))
        call = calls[0]
        self.assertEqual(["workflow", "run", "ci.yml", "--ref", BRANCH], call[:5])
        fields = [call[i + 1] for i, v in enumerate(call) if v == "-f"]
        self.assertEqual(2, len(fields), call)
        self.assertEqual("captures=Card", fields[0])
        self.assertTrue(fields[1].startswith("captures_args="))
        tokens = fields[1][len("captures_args="):].split(" ")
        self.assertEqual(8, len(tokens))
        self.assertEqual({"--size": "1400x900", "--preset": "flat", "--density": "compact", "--state": "s1"},
                         dict(zip(tokens[0::2], tokens[1::2])))

    def test_a10_the_showcase_dispatches_captures_showcase_alone(self):
        f = self.fixture()
        rows = ["Launcher\tdark\tlauncher-dark.png\tcenter=#112233", "Launcher\tlight\tlauncher-light.png\tcenter=#112233"]
        self.artifact(f, {"manifest.tsv": self.manifest(rows), "launcher-dark.png": "x", "launcher-light.png": "x"})
        out = self.out_dir(f)
        code, stdout, stderr = f.run(CI_CAPTURE, "--showcase", "--out", out)
        self.assertEqual(0, code, stdout + stderr)
        self.assertEqual([["workflow", "run", "ci.yml", "--ref", BRANCH, "-f", "captures=--showcase"]],
                         self.dispatches(f))
        real = os.path.realpath(out)
        lines = stdout.splitlines()
        start = lines.index("captured 2 page(s):")
        self.assertEqual(["  Launcher/dark", os.path.join(real, "launcher-dark.png"),
                          "  Launcher/light", os.path.join(real, "launcher-light.png")], lines[start + 1:start + 5])

    def test_a10_ci_dispatch_branch_reaches_the_dispatch(self):
        f = self.fixture()
        f.git(f.work, "switch", "-q", "-c", "auto/local-name")
        self.artifact(f, self.files_for(self.PAGES))
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "Card")
        self.assertEqual(2, code, stdout + stderr)
        self.assertEqual([], self.dispatches(f))
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "Card",
                                     env={"CI_DISPATCH_BRANCH": BRANCH})
        self.assertEqual(0, code, stdout + stderr)
        self.assertEqual([["workflow", "run", "ci.yml", "--ref", BRANCH, "-f", "captures=Card"]], self.dispatches(f))

    def test_a10_the_default_output_directory_is_under_the_checkouts_run_directory(self):
        f = self.fixture()
        tree = os.path.join(f.dir, "checkout")
        os.makedirs(os.path.join(tree, "tools"))
        for name in os.listdir(TOOLS):
            if name.endswith(".sh"):
                shutil.copy(os.path.join(TOOLS, name), os.path.join(tree, "tools", name))
        self.artifact(f, self.files_for(self.PAGES))
        code, stdout, stderr = f.run(os.path.join(tree, "tools", "ci-capture.sh"), "Card")
        self.assertEqual(0, code, stdout + stderr)
        run_dir = os.path.join(os.path.realpath(tree), ".superpowers", "run")
        made = [name for name in os.listdir(run_dir) if re.fullmatch(r"ci-capture-\d{8}-\d{6}", name)]
        self.assertEqual(1, len(made), os.listdir(run_dir))
        png = os.path.join(run_dir, made[0], "dark-003.png")
        self.assertTrue(os.path.isfile(png))
        self.assertIn(png, stdout.splitlines())


class CiCaptureOutcomeTests(CiCaptureCase):
    def test_a12_a_red_run_still_downloads_and_prints_the_error_rows_and_exits_1(self):
        f = self.fixture()
        rows = [page_row("dark", "003", "Card"), error_row("light", "003", "Card", "kaboom")]
        self.artifact(f, {"manifest.tsv": self.manifest(rows), "dark-003.png": "x"}, dispatch_conclusion="failure")
        out = self.out_dir(f)
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", out, "Card")
        self.assertEqual(1, code, stdout + stderr)
        self.assertEqual(1, len(self.downloads(f)))
        lines = stdout.splitlines()
        self.assertIn("capture errors:", lines)
        self.assertTrue(any("ERROR: kaboom" in line for line in lines), stdout)
        self.assertIn("captured 1 page(s):", lines)
        start = lines.index("captured 1 page(s):")
        self.assertEqual(["  default/comfortable/dark  #003  Card", os.path.join(os.path.realpath(out), "dark-003.png")],
                         lines[start + 1:start + 3])
        self.assertNotIn("\r", stdout)

    def test_a12_a_green_run_with_an_error_row_prints_it_too(self):
        f = self.fixture()
        rows = [page_row("dark", "003", "Card"), error_row("light", "003", "Card", "kaboom")]
        self.artifact(f, {"manifest.tsv": self.manifest(rows), "dark-003.png": "x"})
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "Card")
        self.assertIn("capture errors:", stdout.splitlines())
        self.assertIn("ERROR: kaboom", stdout)

    def test_a12_an_artifact_without_a_manifest_prints_the_pngs_found_and_exits_1(self):
        f = self.fixture()
        self.artifact(f, {"dark-003.png": "x", "light-003.png": "x", "capture-run.log": "log"})
        out = self.out_dir(f)
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", out, "Card")
        self.assertEqual(1, code, stdout + stderr)
        lines = stdout.splitlines()
        self.assertIn("no manifest in the artifact", lines)
        real = os.path.realpath(out)
        self.assertIn(os.path.join(real, "dark-003.png"), lines)
        self.assertIn(os.path.join(real, "light-003.png"), lines)
        self.assertNotIn("no captures were downloaded from run 101", stdout)

    def test_a12_a_run_with_no_artifact_prints_that_nothing_was_downloaded_and_exits_1(self):
        for conclusion in ("success", "failure"):
            with self.subTest(conclusion):
                f = self.fixture()
                self.artifact(f, None, dispatch_conclusion=conclusion)
                code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "Card")
                self.assertEqual(1, code, stdout + stderr)
                self.assertIn("no captures were downloaded from run 101", stdout)

    def test_a12_an_artifact_with_no_png_prints_that_nothing_was_downloaded_and_exits_1(self):
        f = self.fixture()
        self.artifact(f, {"capture-run.log": "log", "manifest.tsv": self.manifest([page_row("dark", "003", "Card")])})
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "Card")
        self.assertEqual(1, code, stdout + stderr)
        self.assertIn("no captures were downloaded from run 101", stdout)

    def test_a12_a_manifest_of_no_good_row_prints_no_page_matched(self):
        f = self.fixture()
        self.artifact(f, {"manifest.tsv": self.manifest([error_row("dark", "003", "Card")]), "x.png": "x"})
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "Card")
        self.assertEqual(1, code, stdout + stderr)
        self.assertIn("no page matched: Card", stdout)

    def test_a12_a_refused_dispatch_prints_the_hint_and_exits_2(self):
        f = self.fixture()
        self.artifact(f, None)
        with open(f.scenario, encoding="utf-8") as handle:
            scenario = json.load(handle)
        scenario["refuse_dispatch"] = "Unexpected inputs provided: captures"
        with open(f.scenario, "w", encoding="utf-8") as handle:
            json.dump(scenario, handle)
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "Card")
        self.assertEqual(2, code, stdout + stderr)
        self.assertIn("no run was dispatched; if gh refused the dispatch, the branch's ci.yml may predate the captures input",
                      stdout + stderr)
        self.assertEqual([], self.downloads(f))


class CiCaptureRefusalTests(CiCaptureCase):
    def refused(self, f, *args, env=None):
        code, stdout, stderr = f.run(CI_CAPTURE, *args, env=env)
        self.assertEqual(2, code, f"{args}\n{stdout}{stderr}")
        self.assertEqual([], f.gh_calls(), f"{args} called gh")
        return stdout + stderr

    def test_a11_an_unpushed_head_exits_2_without_a_dispatch(self):
        for name, arrange in (
            ("ahead", lambda f: f.git(f.work, "commit", "-q", "--allow-empty", "-m", "ahead")),
            ("detached", lambda f: f.git(f.work, "switch", "-q", "--detach")),
        ):
            with self.subTest(name):
                f = self.fixture()
                self.artifact(f, {"manifest.tsv": "", "a.png": "x"})
                arrange(f)
                origin_before = f.git(f.dir, "--git-dir", f.origin, "rev-parse", BRANCH).strip()
                code, stdout, stderr = f.run(CI_CAPTURE, "--out", self.out_dir(f), "Card")
                self.assertEqual(2, code, stdout + stderr)
                self.assertEqual([], self.dispatches(f))
                self.assertEqual([], self.downloads(f))
                self.assertEqual(origin_before, f.git(f.dir, "--git-dir", f.origin, "rev-parse", BRANCH).strip())

    def test_a11_usage_errors_exit_2_with_no_gh_call(self):
        cases = [
            [], ["--showcase", "Card"], ["Card", "--showcase"], ["--showcase", "--size", "1x1"],
            ["--showcase", "--preset", "flat"], ["--bogus", "Card"], ["--size"], ["Card", "--preset"],
            ["--preset", "flat"], ["--out"], ["--mode", "dark", "Card"], ["--all"], ["--no-build", "Card"],
            ["Card,Foo"], ["Card", "Foo,Bar"], [","],
        ]
        for args in cases:
            with self.subTest(args=args):
                f = self.fixture()
                self.artifact(f, {"manifest.tsv": "", "a.png": "x"})
                self.refused(f, *args)

    def test_a11_every_value_the_validation_refuses_exits_2_with_no_gh_call(self):
        for captures, args, workflow_only in REJECT:
            if workflow_only:
                continue
            argv = [*args.split(), *(["--showcase"] if captures == "--showcase" else captures.split(","))]
            if captures == "--showcase":
                argv = [*args.split(), "--showcase"]
            with self.subTest(captures=captures, args=args):
                f = self.fixture()
                self.artifact(f, {"manifest.tsv": "", "a.png": "x"})
                self.refused(f, *argv)

    def test_a11_every_value_the_validation_accepts_reaches_the_dispatch(self):
        for captures, args in ACCEPT:
            if captures != captures.strip() or any(part != part.strip() for part in captures.split(",")):
                continue
            pages = ["--showcase"] if captures == "--showcase" else captures.split(",")
            with self.subTest(captures=captures, args=args):
                f = self.fixture()
                row = page_row("dark", "001", "Card")
                self.artifact(f, {"manifest.tsv": self.manifest([row]), "dark-001.png": "x"})
                f.run(CI_CAPTURE, "--out", self.out_dir(f), *args.split(), *pages)
                calls = self.dispatches(f)
                self.assertEqual(1, len(calls), calls)
                fields = [calls[0][i + 1] for i, v in enumerate(calls[0]) if v == "-f"]
                self.assertEqual(f"captures={','.join(pages)}", fields[0])
                if args:
                    self.assertEqual(sorted(args.split()), sorted(fields[1][len("captures_args="):].split(" ")))
                else:
                    self.assertEqual(1, len(fields))

    def test_a17_a_non_empty_out_directory_is_refused_and_left_alone(self):
        f = self.fixture()
        self.artifact(f, {"manifest.tsv": "", "a.png": "x"})
        out = self.out_dir(f)
        os.makedirs(out)
        stale = os.path.join(out, "stale.png")
        with open(stale, "w", encoding="utf-8") as handle:
            handle.write("old")
        message = self.refused(f, "--out", out, "Card")
        self.assertIn(out, message)
        self.assertEqual(["stale.png"], os.listdir(out))
        with open(stale, encoding="utf-8") as handle:
            self.assertEqual("old", handle.read())

    def test_a17_an_existing_empty_out_directory_is_accepted(self):
        f = self.fixture()
        row = page_row("dark", "003", "Card")
        self.artifact(f, {"manifest.tsv": self.manifest([row]), "dark-003.png": "x"})
        out = self.out_dir(f)
        os.makedirs(out)
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", out, "Card")
        self.assertEqual(0, code, stdout + stderr)

    def test_a17_a_stale_run_file_is_never_taken_for_this_dispatch(self):
        f = self.fixture()
        self.artifact(f, {"manifest.tsv": self.manifest([page_row("dark", "003", "Card")]), "dark-003.png": "x"},
                      run_id=999)
        with open(f.scenario, encoding="utf-8") as handle:
            scenario = json.load(handle)
        scenario["refuse_dispatch"] = "no"
        with open(f.scenario, "w", encoding="utf-8") as handle:
            json.dump(scenario, handle)
        out = self.out_dir(f)
        os.makedirs(out)
        with open(os.path.join(out, ".ci-dispatch-run"), "w", encoding="utf-8") as handle:
            handle.write("999\n")
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", out, "Card")
        self.assertEqual(2, code, stdout + stderr)
        self.assertEqual([], self.downloads(f))
        self.assertNotIn("captured", stdout)
        self.assertNotIn("dark-003.png", stdout)

    def test_a17_a_stale_picture_is_never_reported_as_this_runs(self):
        f = self.fixture()
        self.artifact(f, {"capture-run.log": "log"})
        out = self.out_dir(f)
        os.makedirs(out)
        with open(os.path.join(out, "dark-003.png"), "w", encoding="utf-8") as handle:
            handle.write("old")
        code, stdout, stderr = f.run(CI_CAPTURE, "--out", out, "Card")
        self.assertNotEqual(0, code, stdout + stderr)
        self.assertNotIn(os.path.join(os.path.realpath(out), "dark-003.png"), stdout)


# ---------------------------------------------------------------------------------------------------------------
# A13: tools/capture.sh off Windows
# ---------------------------------------------------------------------------------------------------------------

@unittest.skipIf(sys.platform.startswith(("win", "cygwin", "msys")), "the refusal is for hosts other than Windows")
class CaptureOffWindowsTests(unittest.TestCase):
    def tree(self):
        work = os.path.realpath(tempfile.mkdtemp(prefix="qa-capture-sh-"))
        self.addCleanup(shutil.rmtree, work, True)
        os.makedirs(os.path.join(work, "tools"))
        for name in ("capture.sh", "lib.sh"):
            shutil.copy(os.path.join(TOOLS, name), os.path.join(work, "tools", name))
        self.marker = os.path.join(work, "build-ran")
        build = os.path.join(work, "tools", "build.sh")
        with open(build, "w", encoding="utf-8") as handle:
            handle.write(f'#!/usr/bin/env bash\ntouch "{self.marker}"\nexit 1\n')
        os.chmod(build, 0o755)
        return work

    def run_capture(self, work, *args):
        return subprocess.run(["bash", os.path.join(work, "tools", "capture.sh"), *args], cwd=work,
                              capture_output=True, text=True, timeout=60)

    def test_a13_a_page_exits_2_before_building_and_names_the_wrapper(self):
        for args in (["Card"], ["Card", "Margins & padding"], ["--mode", "dark,light", "Card"], ["--no-build", "Card"]):
            with self.subTest(args=args):
                work = self.tree()
                result = self.run_capture(work, *args)
                self.assertEqual(2, result.returncode, result.stdout + result.stderr)
                self.assertIn("tools/ci-capture.sh", result.stdout + result.stderr)
                self.assertFalse(os.path.exists(self.marker), "the build started")

    def test_a13_help_still_prints_the_usage(self):
        for flag in ("--help", "-h"):
            with self.subTest(flag):
                work = self.tree()
                result = self.run_capture(work, flag)
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertIn("tools/capture.sh", result.stdout)
                self.assertIn("--showcase", result.stdout)
                self.assertFalse(os.path.exists(self.marker))


if __name__ == "__main__":
    unittest.main()
