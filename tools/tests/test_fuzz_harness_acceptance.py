"""Acceptance tests for the fuzz harness spec (A10-A15, A18), written from the spec's statements.

The run.py fixtures (fake clang, sharpfuzz, driver and darkraise-fuzz) come from test_fuzz_run.py.
"""
import contextlib
import hashlib
import io
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time
import unittest

from test_fuzz_run import (
    PREFIXES,
    ROOT,
    RUN,
    SOURCES,
    STORE,
    Fixture,
    load_run,
    package_references,
    projects,
)

WORKFLOW = os.path.join(ROOT, ".github", "workflows", "ci.yml")
CONCURRENCY_GROUP = (
    "ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}-${{ inputs.bench }}"
    "-${{ inputs.bench_rows }}-${{ inputs.bench_mode }}-${{ inputs.fuzz }}-${{ inputs.windows }}-${{ inputs.macos }}-${{ inputs.aot }}"
    "-${{ inputs.scenes }}-${{ inputs.scenes_args }}"
    "-${{ inputs.captures }}-${{ inputs.captures_args }}-${{ inputs.webview }}-${{ inputs.rest }}-${{ (inputs.fuzz != '' || inputs.bench) && github.run_id || '' }}"
)
PORTABLE_IF = (
    "github.event_name == 'push' || (inputs.references == '' && !inputs.bench && inputs.fuzz == '' && !inputs.scenes"
    " && (inputs.rest || inputs.corpus || inputs.aot || inputs.macos || inputs.captures == '' && !inputs.webview && !inputs.windows))"
)
BENCH_REFUSAL_IF = (
    "${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' || inputs.fuzz != '' || inputs.aot"
    " || inputs.scenes || inputs.captures != '' }}"
)
FUZZ_IF = "github.event_name != 'push' && inputs.fuzz != ''"


def workflow_lines():
    with open(WORKFLOW, encoding="utf-8") as handle:
        return handle.read().splitlines()


def fuzz_job_lines():
    lines = workflow_lines()
    start = next(i for i, line in enumerate(lines) if line == "  fuzz:")
    end = next((i for i in range(start + 1, len(lines)) if re.match(r"^  [A-Za-z_][\w-]*:", lines[i])), len(lines))
    return lines[start:end]


def fuzz_steps():
    """The fuzz job's steps as lists of lines, in order."""
    steps, current = [], None
    in_steps = False
    for line in fuzz_job_lines():
        if line == "    steps:":
            in_steps = True
            continue
        if not in_steps:
            continue
        if line.startswith("      - "):
            current = [line]
            steps.append(current)
        elif current is not None:
            current.append(line)
    return steps


def step_script(step):
    """The `run: |` script of a step, dedented."""
    start = next(i for i, line in enumerate(step) if line.strip() == "run: |")
    body = []
    for line in step[start + 1:]:
        if line.strip() and not line.startswith("          "):
            break
        body.append(line[10:] if line.startswith("          ") else "")
    return "\n".join(body) + "\n"


class FuzzWorkflowAcceptance(unittest.TestCase):
    def test_a10_the_pinned_strings_are_exactly_the_specs(self):
        text = "\n".join(workflow_lines())
        self.assertIn(f'group: "{CONCURRENCY_GROUP}"', text)
        self.assertIn(f"    if: {PORTABLE_IF}\n    uses: ./.github/workflows/portable-tests.yml", text)
        self.assertIn(f"        if: {BENCH_REFUSAL_IF}", text)
        self.assertEqual(FUZZ_IF, next(line for line in fuzz_job_lines() if line.startswith("    if:"))[len("    if: "):])
        self.assertIn("github.run_id", CONCURRENCY_GROUP)

    def test_a10_the_dispatch_inputs_exist(self):
        text = "\n".join(workflow_lines())
        match = re.search(r"\n      fuzz:\n((?:        .*\n)+)", text)
        self.assertIsNotNone(match, "no fuzz input")
        self.assertIn("type: string", match.group(1))
        match = re.search(r"\n      fuzz_minutes:\n((?:        .*\n)+)", text)
        self.assertIsNotNone(match, "no fuzz_minutes input")
        self.assertIn("type: number", match.group(1))
        self.assertRegex(match.group(1), r"default: '?60'?")

    def test_a10_the_checks_come_before_any_build(self):
        steps = fuzz_steps()
        self.assertTrue(steps, "no steps found")
        first = "\n".join(steps[0])
        self.assertIn("name: Inputs", first)
        builders = [i for i, step in enumerate(steps) if re.search(r"dotnet (build|publish)|clang |tools/fuzz/run.py", "\n".join(step))]
        self.assertTrue(builders)
        self.assertGreater(min(builders), 0)

    def test_a10_every_other_dispatch_input_is_refused(self):
        combined = "\n".join(fuzz_steps()[0])
        for name in ("inputs.windows", "inputs.macos", "inputs.corpus", "inputs.references != ''", "inputs.bench"):
            self.assertIn(name, combined)

    def run_inputs_step(self, fuzz, minutes, combined="false"):
        script = step_script(fuzz_steps()[0])
        environment = dict(os.environ, FUZZ=fuzz, FUZZ_MINUTES=minutes, COMBINED=combined)
        result = subprocess.run(["bash", "-c", script], env=environment, capture_output=True, text=True, timeout=60)
        return result.returncode

    def test_a10_the_inputs_step_accepts_the_valid_and_refuses_the_rest(self):
        for fuzz, minutes in (("png-decode", "60"), ("a", "1"), ("self-test-crash", "300"), ("x9-y", "299")):
            with self.subTest(accepted=(fuzz, minutes)):
                self.assertEqual(0, self.run_inputs_step(fuzz, minutes))

        with self.subTest("combined with another dispatch input"):
            self.assertEqual(1, self.run_inputs_step("png-decode", "60", combined="true"))

        for fuzz in ("PNG", "png_decode", "png decode", "png;ls", "$(id)", "", "png-decode\nx", "../x", "png.decode"):
            with self.subTest(fuzz=fuzz):
                self.assertEqual(1, self.run_inputs_step(fuzz, "60"))

        for minutes in ("0", "301", "1000", "abc", "1.5", "", "-1", "60x", " 60", "6 0"):
            with self.subTest(minutes=minutes):
                self.assertEqual(1, self.run_inputs_step("png-decode", minutes))

    def test_a10_the_values_reach_the_shell_only_through_env(self):
        for step in fuzz_steps():
            script = step_script(step) if any(line.strip() == "run: |" for line in step) else ""
            self.assertNotIn("${{ inputs.fuzz", script)


class RunPyAcceptance(unittest.TestCase):
    def setUp(self):
        self.fixture = Fixture()
        self.addCleanup(self.fixture.close)

    # ------------------------------------------------------------ A10 (run.py half)

    def test_a10_a_target_the_driver_does_not_list_fails_before_the_driver_is_built(self):
        code, _, stderr = self.fixture.run(target="not-listed")
        self.assertEqual(2, code)
        self.assertTrue(stderr.strip())
        self.assertEqual([], self.fixture.builds())
        self.assertEqual([], self.fixture.log("driver"))
        self.assertEqual([], self.fixture.log("sharpfuzz"))

        listing = [entry for entry in json.load(open(os.path.join(self.fixture.dir, "list.json"))) if entry["id"] != "png-decode"]
        with open(os.path.join(self.fixture.dir, "list.json"), "w", encoding="utf-8") as handle:
            json.dump(listing, handle)
        code, _, _ = self.fixture.run(target="png-decode")
        self.assertEqual(2, code)
        self.assertEqual([], self.fixture.builds())

    def test_a10_minutes_outside_1_to_300_fail_before_any_build(self):
        for minutes in ("0", "301", "-5", "abc", "2.5", ""):
            with self.subTest(minutes=minutes):
                code, _, _ = self.fixture.run(minutes=minutes)
                self.assertEqual(2, code)
                self.assertEqual([], self.fixture.builds())

    # ------------------------------------------------------------ A11

    @staticmethod
    def directories(argv):
        return [a for a in argv if not a.startswith("-")]

    def test_a11_the_libfuzzer_command(self):
        for minutes in ("1", "3", "300"):
            with self.subTest(minutes=minutes):
                self.fixture.forget("driver.log")
                with open(os.path.join(self.fixture.seeds, "a.png"), "wb") as handle:
                    handle.write(b"AAAA")
                with open(os.path.join(self.fixture.seeds, "b.png"), "wb") as handle:
                    handle.write(b"BB")
                code, _, stderr = self.fixture.run("--seeds", self.fixture.seeds, minutes=minutes)
                self.assertEqual(0, code, stderr)
                [call] = self.fixture.campaigns()
                argv = call["argv"]
                store = os.path.join(self.fixture.repo, STORE, "png-decode")
                out = self.fixture.out

                self.assertEqual(["--target_arg=run=png-decode"], [a for a in argv if a.startswith("--target_arg")])
                self.assertIn("-timeout=10", argv)
                self.assertIn("-max_len=1048576", argv)
                self.assertIn(f"-max_total_time={int(minutes) * 60}", argv)
                self.assertIn(f"-dict={os.path.join(store, 'png-decode.dict')}", argv)
                self.assertEqual(
                    [os.path.join(out, "new"), os.path.join(store, "corpus"), os.path.join(out, "seeds")],
                    self.directories(argv[1:]),
                )
                self.assertEqual("0x40000000", call["env"]["DOTNET_GCHeapHardLimit"])
                self.assertEqual([], os.listdir(os.path.join(out, "new")) if os.path.isdir(os.path.join(out, "new")) else [])

    def test_a11_each_seed_file_becomes_three_with_selector_bytes_3_4_5(self):
        contents = {"a.png": b"AAAA\x00\xff", "b.png": b"BB"}
        for name, data in contents.items():
            with open(os.path.join(self.fixture.seeds, name), "wb") as handle:
                handle.write(data)
        code, _, stderr = self.fixture.run("--seeds", self.fixture.seeds)
        self.assertEqual(0, code, stderr)
        directory = os.path.join(self.fixture.out, "seeds")
        found = []
        for name in os.listdir(directory):
            with open(os.path.join(directory, name), "rb") as handle:
                found.append(handle.read())
        expected = [bytes([selector]) + data for data in contents.values() for selector in (3, 4, 5)]
        self.assertEqual(sorted(expected), sorted(found))

    def test_a11_a_self_test_target_gets_the_output_directory_alone(self):
        with open(os.path.join(self.fixture.seeds, "a.png"), "wb") as handle:
            handle.write(b"AAAA")
        code, _, stderr = self.fixture.run("--seeds", self.fixture.seeds, target="self-test-crash")
        self.assertEqual(0, code, stderr)
        [call] = self.fixture.campaigns()
        self.assertEqual([os.path.join(self.fixture.out, "new")], self.directories(call["argv"][1:]))
        self.assertFalse([a for a in call["argv"] if a.startswith("-dict")])
        self.assertEqual("0x40000000", call["env"]["DOTNET_GCHeapHardLimit"])

    def test_a11_only_the_targets_prefixes_are_instrumented(self):
        code, _, stderr = self.fixture.run()
        self.assertEqual(0, code, stderr)
        [call] = self.fixture.log("sharpfuzz")
        self.assertTrue(call["argv"][0].endswith("Darkraise.dll"))
        self.assertEqual(PREFIXES, call["argv"][1:])
        self.assertNotEqual(os.path.dirname(call["argv"][0]), self.fixture.published, "the published copy was instrumented in place")
        with open(os.path.join(self.fixture.published, "Darkraise.dll"), "rb") as handle:
            self.assertEqual(b"MZ original", handle.read())

    def test_a11_a_failing_or_ineffective_sharpfuzz_exits_2_before_the_campaign(self):
        for name, env in (("fails", {"FAKE_SHARPFUZZ_EXIT": "3"}), ("leaves the dll", {"FAKE_SHARPFUZZ_TOUCH": "0"})):
            with self.subTest(name):
                self.fixture.forget("driver.log")
                code, _, stderr = self.fixture.run(env=env)
                self.assertEqual(2, code)
                self.assertTrue(stderr.strip())
                self.assertEqual([], self.fixture.log("driver"))

    # ------------------------------------------------------------ A12

    def plans(self, plans, findings, canned=None):
        with open(os.path.join(self.fixture.dir, "replay.json"), "w", encoding="utf-8") as handle:
            json.dump(plans, handle)
        if canned is not None:
            with open(os.path.join(self.fixture.dir, "canned.txt"), "w", encoding="utf-8") as handle:
                handle.write(canned)
        return {"FAKE_FINDINGS": ",".join(findings)}

    def test_a12_each_finding_is_classified_by_its_own_replay(self):
        plans = {
            "crash-1": {"exit": 1, "kind": "crash", "exceptionType": "System.IOException", "stackTrace": "at X"},
            "timeout-2": {"exit": 1, "kind": "hang"},
            "oom-3": {"exit": 1, "kind": "overcap"},
            "crash-4": {"exit": 1, "kind": "contract"},
            "crash-5": {"exit": 0},
            "crash-6": {"abort": True},
            "crash-7": {"exit": 3, "kind": "pass"},
            "slow-unit-8": {"exit": 1, "kind": "hang"},
        }
        env = self.plans(plans, list(plans))
        code, _, stderr = self.fixture.run(env=env)

        self.assertEqual(1, code, stderr)
        report = self.fixture.report()
        found = {os.path.basename(f["file"]): f for f in report["findings"]}
        self.assertEqual(sorted(plans), sorted(found))
        expected = {
            "crash-1": ("crash", "crash"),
            "timeout-2": ("hang", "timeout"),
            "oom-3": ("overcap", "oom"),
            "crash-4": ("contract", "crash"),
            "crash-5": ("unconfirmed", "crash"),
            "crash-6": ("crash", "crash"),
            "crash-7": ("crash", "crash"),
            "slow-unit-8": ("hang", "slow-unit"),
        }
        for name, (kind, artifact) in expected.items():
            with self.subTest(name):
                self.assertEqual(kind, found[name]["kind"])
                self.assertEqual(artifact, found[name]["artifactKind"])
                self.assertEqual(hashlib.sha256(name.encode()).hexdigest(), found[name]["sha256"])
                self.assertTrue(os.path.isfile(os.path.join(self.fixture.out, "findings", name)), "the input is not in findings/")
        self.assertRegex(found["crash-6"]["message"], r"SIGABRT|signal 6|\b-6\b")
        self.assertTrue(found["crash-6"]["stackTrace"].rstrip().endswith("frame 49"))
        self.assertIn("3", found["crash-7"]["message"])

        replays = [c["argv"] for c in self.fixture.log("darkraise-fuzz") if c["argv"][:1] == ["replay"]]
        self.assertEqual(len(plans), len(replays))
        self.assertEqual(sorted(plans), sorted(os.path.basename(argv[-1]) for argv in replays))
        self.assertEqual([], report["slowUnits"])

    def test_a12_a_passing_slow_unit_is_listed_and_is_not_a_finding(self):
        env = self.plans({"slow-unit-1": {"exit": 0}}, ["slow-unit-1"])
        code, _, stderr = self.fixture.run(env=env)

        self.assertEqual(0, code, stderr)
        report = self.fixture.report()
        self.assertEqual([], report["findings"])
        self.assertEqual(["slow-unit-1"], [os.path.basename(u["file"]) for u in report["slowUnits"]])
        self.assertEqual(0, report["ledger"]["findings"])

    def test_a12_a_single_finding_fails_the_job_and_no_finding_passes_it(self):
        for name, findings, expected in (("none", [], 0), ("one", ["crash-1"], 1)):
            with self.subTest(name):
                env = self.plans({"crash-1": {"exit": 1, "kind": "crash"}}, findings)
                code, _, stderr = self.fixture.run(env=env)
                self.assertEqual(expected, code, stderr)
                self.assertEqual(len(findings), len(self.fixture.report()["findings"]))

    # ------------------------------------------------------------ A13

    def test_a13_the_report_has_every_field_and_its_own_clock(self):
        code, _, stderr = self.fixture.run()
        self.assertEqual(0, code, stderr)
        report = self.fixture.report()
        for field in (
            "schemaVersion", "target", "runId", "commit", "codeHash", "host", "startedAt", "seconds", "libFuzzerSeconds",
            "workers", "execs", "featuresInit", "featuresFinal", "corpusUnits", "corpusIn", "corpusOut", "findings",
            "slowUnits", "versions", "libFuzzerExit", "mergeError", "cancelled", "ledger",
        ):
            self.assertIn(field, report)
        self.assertEqual("png-decode", report["target"])
        self.assertEqual(40, report["featuresInit"])
        self.assertEqual(95, report["featuresFinal"])
        self.assertEqual(120, report["libFuzzerSeconds"])
        self.assertLess(report["seconds"], 60, "seconds came from libFuzzer's Done line, not run.py's own clock")
        self.assertGreaterEqual(report["seconds"], 0)
        self.assertEqual(6, report["corpusUnits"])
        self.assertEqual(500, report["execs"])
        self.assertEqual(1, report["workers"])
        self.assertRegex(report["codeHash"], r"^[0-9a-f]{64}$")
        self.assertEqual(
            self.fixture_head(), report["commit"]
        )

    def fixture_head(self):
        return subprocess.run(["git", "-C", self.fixture.repo, "rev-parse", "HEAD"], capture_output=True, text=True,
                              check=True, timeout=60).stdout.strip()

    def test_a13_the_ledger_line_has_the_code_hash_and_no_hostname(self):
        code, _, stderr = self.fixture.run()
        self.assertEqual(0, code, stderr)
        report = self.fixture.report()
        ledger = report["ledger"]
        self.assertEqual(
            sorted(["runId", "runAttempt", "commit", "codeHash", "startedAt", "seconds", "workers", "cpuSeconds", "execs",
                    "featuresFinal", "findings", "host", "sourcePaths"]),
            sorted(ledger),
        )
        self.assertEqual(report["codeHash"], ledger["codeHash"])
        self.assertEqual(report["commit"], ledger["commit"])
        self.assertEqual(ledger["seconds"] * ledger["workers"], ledger["cpuSeconds"])
        self.assertIsInstance(ledger["host"], str)
        self.assertNotIn(socket.gethostname(), json.dumps(ledger))
        self.assertNotIn("hostname", json.dumps(ledger).lower())

    def test_a13_the_code_hash_follows_the_target_sources_alone(self):
        def run_hash():
            self.assertEqual(0, self.fixture.run()[0])
            return self.fixture.report()["codeHash"]

        def commit(path, text):
            with open(os.path.join(self.fixture.repo, path), "a", encoding="utf-8") as handle:
                handle.write(text)
            subprocess.run(["git", "-C", self.fixture.repo, "add", "."], check=True, timeout=60)
            subprocess.run(["git", "-C", self.fixture.repo, "-c", "user.email=a@example.invalid", "-c", "user.name=a",
                            "commit", "-q", "-m", "change"], check=True, capture_output=True, timeout=60)

        first = run_hash()
        with open(os.path.join(self.fixture.repo, "unrelated.txt"), "w", encoding="utf-8") as handle:
            handle.write("x")
        commit("unrelated.txt", "")
        self.assertEqual(first, run_hash())
        commit(SOURCES[0], "// edited\n")
        self.assertNotEqual(first, run_hash())

    def test_a13_uncommitted_source_changes_null_the_ledger_line(self):
        with open(os.path.join(self.fixture.repo, SOURCES[1]), "a", encoding="utf-8") as handle:
            handle.write("// dirty\n")
        code, _, stderr = self.fixture.run()
        self.assertEqual(0, code, stderr)
        report = self.fixture.report()
        self.assertIsNone(report["ledger"])

    def test_a13_the_report_is_written_before_the_merge_and_with_a_finding(self):
        env = self.plans({"crash-1": {"exit": 1, "kind": "overcap"}}, ["crash-1"])
        code, _, stderr = self.fixture.run(env=env)

        self.assertEqual(1, code, stderr)
        report = self.fixture.report()
        self.assertEqual(["overcap"], [f["kind"] for f in report["findings"]])
        self.assertEqual(2, report["corpusOut"])
        self.assertTrue(os.path.isdir(os.path.join(self.fixture.out, "corpus")))
        [merge] = self.fixture.merges()
        self.assertIn(os.path.join(self.fixture.out, "corpus"), merge["argv"])
        with open(os.path.join(self.fixture.dir, "merge-saw.json"), encoding="utf-8") as handle:
            saw = json.load(handle)
        self.assertTrue(saw["report"], "the merge ran before fuzz-report.json existed")

    def test_a13_a_merge_failure_keeps_the_ledger_and_exits_2(self):
        code, _, stderr = self.fixture.run(env={"FAKE_MERGE_EXIT": "1"})

        self.assertEqual(2, code)
        self.assertTrue(stderr.strip())
        report = self.fixture.report()
        self.assertTrue(report["mergeError"])
        self.assertIsNone(report["corpusOut"])
        self.assertIsNotNone(report["ledger"])

    # ------------------------------------------------------------ A14

    def no_ledger_no_finding(self):
        report = self.fixture.report()
        if report is not None:
            self.assertEqual([], report["findings"])
            self.assertIsNone(report["ledger"])
        self.assertFalse(os.path.exists(os.path.join(self.fixture.repo, STORE, "png-decode", "campaigns.jsonl")))

    def test_a14_a_harness_error_exits_2_with_its_own_message(self):
        messages = {}
        for name, env in (
            ("driver build", {"FAKE_CLANG_EXIT": "1"}),
            ("instrumentation", {"FAKE_SHARPFUZZ_EXIT": "1"}),
            ("libFuzzer exit with neither a finding nor the time limit", {"FAKE_DRIVER_EXIT": "1", "FAKE_NO_DONE": "1"}),
        ):
            with self.subTest(name):
                code, _, stderr = self.fixture.run(env=env)
                self.assertEqual(2, code)
                self.assertTrue(stderr.strip())
                messages[name] = stderr.strip()
                self.no_ledger_no_finding()
        self.assertEqual(3, len(set(messages.values())), messages)

    def alive(self, pgid):
        deadline = time.monotonic() + 5
        while True:
            try:
                os.killpg(pgid, 0)
            except ProcessLookupError:
                return False
            if time.monotonic() > deadline:
                return True
            time.sleep(0.1)

    def driver_pgid(self):
        with open(os.path.join(self.fixture.dir, "driver-pgid"), encoding="utf-8") as handle:
            pgid = int(handle.read())
        # Killing the test's own group would end the test run itself.
        self.assertNotEqual(os.getpgrp(), pgid, "the driver runs in the test's process group")

        def kill():
            with contextlib.suppress(ProcessLookupError, PermissionError):
                os.killpg(pgid, signal.SIGKILL)

        self.addCleanup(kill)
        return pgid

    def test_a14_no_process_of_its_own_groups_outlives_a_campaign(self):
        code, _, stderr = self.fixture.run(env={"FAKE_DRIVER_CHILD": "1"})
        self.assertEqual(0, code, stderr)
        self.assertFalse(self.alive(self.driver_pgid()))

        self.fixture.forget("driver-pgid")
        code, _, _ = self.fixture.run(env={"FAKE_DRIVER_CHILD": "1", "FAKE_DRIVER_EXIT": "1", "FAKE_NO_DONE": "1"})
        self.assertEqual(2, code)
        self.assertFalse(self.alive(self.driver_pgid()))

    def test_a14_sigterm_exits_2_with_a_cancelled_report_and_leaves_no_process(self):
        environment = dict(os.environ, **self.fixture.environment({"FAKE_DRIVER_SLEEP": "120"}))
        environment.pop("FUZZ_RESOURCE_DIR", None)
        proc = subprocess.Popen([sys.executable, RUN, *self.fixture.argv()], env=environment, stdout=subprocess.PIPE,
                                stderr=subprocess.PIPE, text=True)
        self.addCleanup(lambda: proc.poll() is None and proc.kill())
        sleeping = os.path.join(self.fixture.dir, "driver-sleeping")
        deadline = time.monotonic() + 60
        while not os.path.exists(sleeping) and time.monotonic() < deadline:
            self.assertIsNone(proc.poll(), "run.py ended before the campaign slept")
            time.sleep(0.05)
        self.assertTrue(os.path.exists(sleeping))
        pgid = self.driver_pgid()

        proc.send_signal(signal.SIGTERM)
        _, stderr = proc.communicate(timeout=60)

        self.assertEqual(2, proc.returncode, stderr)
        self.assertTrue(stderr.strip())
        report = self.fixture.report()
        self.assertTrue(report["cancelled"])
        self.assertEqual([], report["findings"])
        self.assertIsNone(report["ledger"])
        self.assertFalse(self.alive(pgid))
        self.no_ledger_no_finding()


class TakeAcceptance(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp(prefix="fuzz-take-acceptance-")
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.store = os.path.join(self.dir, "store")
        self.target = os.path.join(self.store, "png-decode")
        for part in ("corpus", "repros"):
            os.makedirs(os.path.join(self.target, part))
            open(os.path.join(self.target, part, ".gitkeep"), "w").close()
        with open(os.path.join(self.target, "corpus", "previous"), "wb") as handle:
            handle.write(b"previous")
        open(os.path.join(self.target, "campaigns.jsonl"), "w").close()

    INPUTS = {"crash-aaa": b"first input", "timeout-bbb": b"second input"}

    def artifact(self, name, corpus_bytes=None, **changes):
        root = os.path.join(self.dir, name)
        os.makedirs(os.path.join(root, "findings"))
        findings = []
        for file_name, data in self.INPUTS.items():
            with open(os.path.join(root, "findings", file_name), "wb") as handle:
                handle.write(data)
            kind = "crash" if file_name.startswith("crash") else "hang"
            findings.append({"kind": kind, "artifactKind": kind if kind == "crash" else "timeout",
                             "file": f"findings/{file_name}", "sha256": hashlib.sha256(data).hexdigest(), "message": "m",
                             "exceptionType": None, "stackTrace": None})
        ledger = {"runId": name, "commit": "a" * 40, "codeHash": "b" * 64, "startedAt": "2026-11-28T00:00:00Z",
                  "seconds": 12.5, "workers": 1, "cpuSeconds": 12.5, "execs": 99, "featuresFinal": 7, "findings": 2,
                  "host": "cpu"}
        report = {"schemaVersion": 1, "target": "png-decode", "runId": name, "cancelled": False, "ledger": ledger,
                  "findings": findings}
        report.update(changes)
        with open(os.path.join(root, "fuzz-report.json"), "w", encoding="utf-8") as handle:
            json.dump(report, handle)
        if corpus_bytes is not None:
            os.makedirs(os.path.join(root, "corpus"))
            with open(os.path.join(root, "corpus", "unit"), "wb") as handle:
                handle.write(b"u" * corpus_bytes)
        return root, report

    def take(self, *argv):
        stderr = io.StringIO()
        with contextlib.redirect_stderr(stderr), contextlib.redirect_stdout(io.StringIO()):
            code = load_run().main(["take", *argv, "--store", self.store])
        return code, stderr.getvalue()

    def lines(self):
        with open(os.path.join(self.target, "campaigns.jsonl"), encoding="utf-8") as handle:
            return handle.read().splitlines()

    def listing(self, part):
        return sorted(os.listdir(os.path.join(self.target, part)))

    def test_a15_a_report_is_appended_and_nothing_else_moves_without_repros(self):
        root, report = self.artifact("run-one")

        code, stderr = self.take(root)

        self.assertEqual(0, code, stderr)
        self.assertEqual([report["ledger"]], [json.loads(line) for line in self.lines()])
        self.assertEqual([".gitkeep"], self.listing("repros"))
        self.assertEqual([".gitkeep", "previous"], self.listing("corpus"))

        second, other = self.artifact("run-two")
        self.assertEqual(0, self.take(second)[0])
        self.assertEqual([report["ledger"], other["ledger"]], [json.loads(line) for line in self.lines()])

    def test_a15_findings_are_copied_by_kind_and_hash_only_with_repros(self):
        root, _ = self.artifact("run-one")

        code, stderr = self.take(root, "--repros")

        self.assertEqual(0, code, stderr)
        expected = {
            f"crash-{hashlib.sha256(self.INPUTS['crash-aaa']).hexdigest()[:12]}": self.INPUTS["crash-aaa"],
            f"hang-{hashlib.sha256(self.INPUTS['timeout-bbb']).hexdigest()[:12]}": self.INPUTS["timeout-bbb"],
        }
        self.assertEqual(sorted([".gitkeep", *expected]), self.listing("repros"))
        for name, data in expected.items():
            with open(os.path.join(self.target, "repros", name), "rb") as handle:
                self.assertEqual(data, handle.read())

    def test_a15_a_duplicate_run_id_is_refused(self):
        root, _ = self.artifact("run-one")
        self.assertEqual(0, self.take(root)[0])
        before = self.lines()

        code, stderr = self.take(root, "--repros")

        self.assertNotEqual(0, code)
        self.assertIn("run-one", stderr)
        self.assertEqual(before, self.lines())
        self.assertEqual([".gitkeep"], self.listing("repros"))

    def test_a15_cancelled_self_test_and_null_ledger_reports_are_refused(self):
        for name, changes in (("cancelled", {"cancelled": True}), ("self-test", {"target": "self-test-crash"}),
                              ("null ledger", {"ledger": None})):
            with self.subTest(name):
                root, _ = self.artifact("refused-" + name.replace(" ", "-"), corpus_bytes=8, **changes)
                code, _ = self.take(root, "--repros")
                self.assertNotEqual(0, code)
                self.assertEqual([], self.lines())
                self.assertEqual([".gitkeep"], self.listing("repros"))
                self.assertEqual([".gitkeep", "previous"], self.listing("corpus"))

    def test_a15_the_corpus_is_replaced_only_under_8_mib(self):
        root, _ = self.artifact("small", corpus_bytes=1024)
        self.assertEqual(0, self.take(root)[0])
        self.assertEqual([".gitkeep", "unit"], self.listing("corpus"))
        with open(os.path.join(self.target, "corpus", "unit"), "rb") as handle:
            self.assertEqual(b"u" * 1024, handle.read())

        big, _ = self.artifact("big", corpus_bytes=8 * 1024 * 1024 + 1)
        code, stderr = self.take(big)
        self.assertEqual(0, code, stderr)
        with open(os.path.join(self.target, "corpus", "unit"), "rb") as handle:
            self.assertEqual(1024, len(handle.read()))
        self.assertEqual(2, len(self.lines()))

        none, _ = self.artifact("no-corpus")
        self.assertEqual(0, self.take(none)[0])
        self.assertEqual([".gitkeep", "unit"], self.listing("corpus"))


class DependencyAcceptance(unittest.TestCase):
    FUZZ_PROJECT = "tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj"

    def test_a18_no_package_reference_reaches_core_or_the_imaging_testing_project(self):
        found = projects()
        for clean in (
            "src/Darkraise/Darkraise.csproj",
            "tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj",
        ):
            self.assertIn(clean, found)
            self.assertEqual([], [r.get("Include") for r in package_references(found[clean])], clean)

    def test_a18_sharpfuzz_is_referenced_only_by_the_fuzz_project_at_2_3_0(self):
        holders = {}
        for base, _, names in os.walk(ROOT):
            if re.search(r"(^|[\\/])(\.git|bin|obj|node_modules|\.dforge)([\\/]|$)", os.path.relpath(base, ROOT)):
                continue
            for name in names:
                if name.endswith((".csproj", ".props", ".targets")):
                    path = os.path.join(base, name)
                    with open(path, encoding="utf-8", errors="replace") as handle:
                        text = handle.read()
                    if re.search(r"sharpfuzz", text, re.IGNORECASE):
                        holders[os.path.relpath(path, ROOT).replace(os.sep, "/")] = text
        self.assertEqual([self.FUZZ_PROJECT], sorted(holders), "SharpFuzz is named outside the fuzz project")
        self.assertRegex(holders[self.FUZZ_PROJECT], r'Include="SharpFuzz"[^>]*Version="2\.3\.0"')

    def test_a18_the_notices_name_both_and_the_driver_names_its_upstream_commit(self):
        with open(os.path.join(ROOT, "THIRD-PARTY-NOTICES.md"), encoding="utf-8") as handle:
            notices = handle.read()
        self.assertIn("SharpFuzz", notices)
        self.assertIn("libfuzzer-dotnet", notices)

        with open(os.path.join(ROOT, "tools", "fuzz", "libfuzzer-dotnet.cc"), encoding="utf-8") as handle:
            header = "".join(handle.readlines()[:12])
        self.assertIn("libfuzzer-dotnet", header)
        self.assertRegex(header, r"\b[0-9a-f]{40}\b")
        for word in ("Origin", "Licence"):
            self.assertIn(word, header)

    def test_fuzzing_project_pins_no_trim_and_no_ready_to_run(self):
        listed = subprocess.run(["git", "-C", ROOT, "ls-files", "*Darkraise.Fuzzing.csproj"], check=True,
                                capture_output=True, text=True, timeout=60).stdout.split()
        self.assertEqual(1, len(listed), listed)
        project = projects()[listed[0]]
        for name in ("PublishTrimmed", "PublishReadyToRun"):
            with self.subTest(name):
                values = [element.text for element in project.iter() if element.tag.endswith(name)]
                self.assertEqual(["false"], values)


if __name__ == "__main__":
    unittest.main()
