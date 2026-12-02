"""Acceptance tests for the register sweep 3 spec (A1-A10 and A14), written from its statements.

A11-A13 are demo statements and are not tested here.
"""
import hashlib
import importlib.util
import json
import os
import re
import shutil
import signal
import stat
import subprocess
import sys
import tempfile
import time
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
FUZZ_RUN = os.path.join(ROOT, "tools", "fuzz", "run.py")
FLOOR = os.path.join(ROOT, "tools", "gates", "fuzz_floor.py")
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
BASE = "96384ec4a"
GIT_ENV = {
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
    "GIT_AUTHOR_NAME": "qa",
    "GIT_AUTHOR_EMAIL": "qa@example.invalid",
    "GIT_COMMITTER_NAME": "qa",
    "GIT_COMMITTER_EMAIL": "qa@example.invalid",
}


def executable(path, text):
    with open(path, "w", encoding="utf-8") as f:
        f.write(text)
    os.chmod(path, os.stat(path).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)


def write_json(path, value):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(value, f)


def read_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def git(repo, *args):
    return subprocess.run(["git", "-C", repo, *args], check=True, capture_output=True, text=True, timeout=60,
                          env={**os.environ, **GIT_ENV}).stdout


def blob_hash(repo, paths):
    ids = [git(repo, "rev-parse", f"HEAD:{p}").strip() for p in paths]
    return hashlib.sha256("\n".join(ids).encode("utf-8")).hexdigest()


def alive(pid):
    try:
        with open(f"/proc/{pid}/stat", encoding="utf-8") as f:
            return f.read().rsplit(")", 1)[1].split()[0] != "Z"
    except OSError:
        return False


def wait_dead(test, pid, seconds=10):
    deadline = time.monotonic() + seconds
    while alive(pid) and time.monotonic() < deadline:
        time.sleep(0.1)
    test.assertFalse(alive(pid), f"process {pid} is still running")


# ---------------------------------------------------------------------------------------------------------------------
# A fuzz campaign driven through run.py's CLI with fake clang, sharpfuzz, driver and published tool
# ---------------------------------------------------------------------------------------------------------------------

LOG = """INFO: Seed: 1
#2\tINITED cov: 10 ft: 40 corp: 3/1Kb exec/s: 0 rss: 30Mb
#100\tNEW    cov: 12 ft: 70 corp: 4/2Kb lim: 4 exec/s: 0 rss: 31Mb
#500\tDONE   cov: 14 ft: 95 corp: 6/3Kb lim: 4 exec/s: 4 rss: 40Mb
Done 500 runs in 120 second(s)
stat::number_of_executed_units: 500
"""

PUBLISHED_TOOL = """#!{py}
import json, os, subprocess, sys
fake = os.environ["FAKE_DIR"]
if sys.argv[1:] == ["list"]:
    sys.stdout.write(open(os.path.join(fake, "list.json"), encoding="utf-8").read())
    sys.exit(0)
if sys.argv[1] == "replay":
    name = os.path.basename(sys.argv[3])
    mode = dict(item.split("=") for item in filter(None, os.environ.get("FAKE_REPLAY", "").split(","))).get(name, "ok")
    pid_file = os.environ.get("FAKE_REPLAY_SLEEPER")
    if pid_file and mode != "ok":
        sleeper = subprocess.Popen(["sleep", "300"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                                   stderr=subprocess.DEVNULL)
        open(pid_file, "w").write(str(sleeper.pid))
    if mode == "exit2":
        sys.stderr.write("replay-refusal-marker\\n")
        sys.exit(2)
    if mode == "noverdict":
        sys.stdout.write("this is not a verdict\\n")
        sys.exit(1)
    print(json.dumps({{"file": sys.argv[3], "kind": "crash", "message": "boom", "exceptionType": "T", "stackTrace": "s"}}))
    sys.exit(1)
sys.exit(2)
"""
DRIVER = """#!{py}
import os, subprocess, sys, time
fake = os.environ["FAKE_DIR"]
argv = sys.argv[1:]
if "-merge=1" in argv:
    corpus = argv[argv.index("-merge=1") + 1]
    with open(os.path.join(corpus, "merged0"), "wb") as handle:
        handle.write(b"\\x00")
    sys.exit(0)
prefix = next(a for a in argv if a.startswith("-artifact_prefix="))[len("-artifact_prefix="):]
for name in filter(None, os.environ.get("FAKE_FINDINGS", "").split(",")):
    with open(prefix + name, "wb") as handle:
        handle.write(name.encode())
pid_file = os.environ.get("FAKE_DRIVER_SLEEPER")
if pid_file:
    sleeper = subprocess.Popen(["sleep", "300"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                               stderr=subprocess.DEVNULL)
    open(pid_file, "w").write(str(sleeper.pid))
if os.environ.get("FAKE_DRIVER_REMOVE_SELF"):
    os.remove(sys.argv[0])
if os.environ.get("FAKE_DRIVER_HANG"):
    open(os.environ["FAKE_DRIVER_HANG"], "w").write("started")
    time.sleep(120)
sys.stderr.write(open(os.path.join(fake, "canned.txt"), encoding="utf-8").read())
sys.exit(0)
"""
CLANG = """#!{py}
import os, shutil, sys
if "--version" in sys.argv:
    print("clang version 99.0.0")
    sys.exit(0)
out = sys.argv[sys.argv.index("-o") + 1]
if os.environ.get("FAKE_CLANG_FAIL"):
    if os.environ.get("FAKE_CLANG_BLOCK_REPORT"):
        os.makedirs(os.path.join(os.path.dirname(out), "fuzz-report.json"), exist_ok=True)
    sys.stderr.write("clang-failure-marker\\n")
    sys.exit(1)
shutil.copy(os.path.join(os.environ["FAKE_DIR"], "driver"), out)
os.chmod(out, 0o755)
"""
SHARPFUZZ = """#!{py}
import sys
with open(sys.argv[1], "ab") as dll:
    dll.write(b" instrumented")
"""


class Campaign:
    def __init__(self, test, log=LOG, with_dll=True):
        self.test = test
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="sweep3-fuzz-"))
        test.addCleanup(shutil.rmtree, self.dir, True)
        self.bin = os.path.join(self.dir, "bin")
        self.published = os.path.join(self.dir, "published")
        self.repo = os.path.join(self.dir, "repo")
        self.out = os.path.join(self.dir, "out")
        self.summary = os.path.join(self.dir, "summary.md")
        for path in (self.bin, self.published, self.repo):
            os.makedirs(path)
        budgets = {"maxRequest": 1, "identifyBudget": 1, "bufferBudget": 1, "heapCeiling": 1}
        write_json(os.path.join(self.dir, "list.json"), [
            {"id": "png-decode", "instrumentPrefixes": ["Darkraise.Imaging.Codecs"], "sourcePaths": ["src/a.cs"],
             "budgets": budgets, "dictionary": None, "selfTest": False}])
        with open(os.path.join(self.dir, "canned.txt"), "w", encoding="utf-8") as f:
            f.write(log)
        if with_dll:
            with open(os.path.join(self.published, "Darkraise.dll"), "wb") as f:
                f.write(b"MZ original")
        py = sys.executable
        executable(os.path.join(self.published, "darkraise-fuzz"), PUBLISHED_TOOL.format(py=py))
        executable(os.path.join(self.dir, "driver"), DRIVER.format(py=py))
        executable(os.path.join(self.bin, "clang"), CLANG.format(py=py))
        self.sharpfuzz = os.path.join(self.bin, "sharpfuzz")
        executable(self.sharpfuzz, SHARPFUZZ.format(py=py))
        os.makedirs(os.path.join(self.repo, "src"))
        with open(os.path.join(self.repo, "src", "a.cs"), "w", encoding="utf-8") as f:
            f.write("// a\n")
        git(self.repo, "init", "-q")
        git(self.repo, "add", ".")
        git(self.repo, "commit", "-q", "-m", "fixture")
        os.makedirs(os.path.join(self.repo, "tests", "assets", "verification", "fuzz", "png-decode", "corpus"))

    def env(self, **extra):
        env = dict(os.environ, FAKE_DIR=self.dir, PATH=self.bin + os.pathsep + os.environ["PATH"])
        for name in ("GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT", "FUZZ_RESOURCE_DIR", "FAKE_FINDINGS", "FAKE_REPLAY"):
            env.pop(name, None)
        env.update(extra)
        return env

    def argv(self):
        return [sys.executable, FUZZ_RUN, "--target", "png-decode", "--minutes", "2", "--published", self.published,
                "--sharpfuzz", self.sharpfuzz, "--out", self.out, "--repo", self.repo, "--summary", self.summary]

    def run(self, **extra):
        return subprocess.run(self.argv(), capture_output=True, text=True, timeout=300, env=self.env(**extra))

    def report(self):
        return read_json(os.path.join(self.out, "fuzz-report.json"))

    def take(self, *flags, lines=()):
        store = os.path.join(self.dir, "store")
        shutil.rmtree(store, ignore_errors=True)
        os.makedirs(os.path.join(store, "png-decode", "corpus"))
        campaigns = os.path.join(store, "png-decode", "campaigns.jsonl")
        with open(campaigns, "w", encoding="utf-8") as f:
            f.write("".join(json.dumps(line) + "\n" for line in lines))
        proc = subprocess.run([sys.executable, FUZZ_RUN, "take", self.out, "--store", store, *flags], capture_output=True,
                              text=True, timeout=120)
        with open(campaigns, encoding="utf-8") as f:
            return proc, [json.loads(line) for line in f if line.strip()]


class RunAttemptTests(unittest.TestCase):
    def test_a1_attempt_2_is_written_to_the_report_and_the_ledger_line(self):
        for run_id in (None, "9001"):
            with self.subTest(run_id=run_id):
                campaign = Campaign(self)
                extra = {"GITHUB_RUN_ATTEMPT": "2"}
                if run_id:
                    extra["GITHUB_RUN_ID"] = run_id
                proc = campaign.run(**extra)
                self.assertEqual(0, proc.returncode, proc.stderr)
                report = campaign.report()
                self.assertEqual(2, report["runAttempt"])
                self.assertIsNotNone(report["ledger"])
                self.assertEqual(2, report["ledger"]["runAttempt"])
                if run_id:
                    self.assertEqual(run_id, report["ledger"]["runId"])

    def test_a1_an_unset_zero_negative_or_non_numeric_attempt_is_null_in_both(self):
        for label, extra in (("unset", {}), ("0", {"GITHUB_RUN_ATTEMPT": "0"}), ("-1", {"GITHUB_RUN_ATTEMPT": "-1"}),
                             ("x", {"GITHUB_RUN_ATTEMPT": "x"})):
            with self.subTest(label):
                campaign = Campaign(self)
                proc = campaign.run(**extra)
                self.assertEqual(0, proc.returncode, proc.stderr)
                report = campaign.report()
                self.assertIn("runAttempt", report)
                self.assertIsNone(report["runAttempt"])
                self.assertIsNotNone(report["ledger"])
                self.assertIn("runAttempt", report["ledger"])
                self.assertIsNone(report["ledger"]["runAttempt"])


# ---------------------------------------------------------------------------------------------------------------------
# run.py take, from hand-written artifacts
# ---------------------------------------------------------------------------------------------------------------------


def ledger(run_id, attempt="absent", findings=0):
    line = {"runId": run_id, "commit": "0" * 40, "codeHash": "a" * 64, "startedAt": "2026-11-30T00:00:00Z",
            "seconds": 100.0, "workers": 1, "cpuSeconds": 100.0, "execs": 10, "featuresFinal": 5, "findings": findings,
            "host": "cpu", "sourcePaths": ["src/a.cs"]}
    if attempt != "absent":
        line["runAttempt"] = attempt
    return line


class Store:
    """An artifact directory and a store, for run.py take."""

    def __init__(self, test, ledger_line, harness_error=None, with_finding=True):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="sweep3-take-"))
        test.addCleanup(shutil.rmtree, self.dir, True)
        self.artifact = os.path.join(self.dir, "artifact")
        self.store = os.path.join(self.dir, "store")
        os.makedirs(os.path.join(self.artifact, "findings"))
        os.makedirs(os.path.join(self.artifact, "corpus"))
        findings = []
        if with_finding:
            with open(os.path.join(self.artifact, "findings", "crash-a"), "wb") as f:
                f.write(b"crash-a")
            findings = [{"kind": "crash", "artifactKind": "crash", "file": "findings/crash-a", "sha256": "0" * 64,
                         "message": "boom", "exceptionType": None, "stackTrace": None}]
        with open(os.path.join(self.artifact, "corpus", "new-unit"), "wb") as f:
            f.write(b"new")
        write_json(os.path.join(self.artifact, "fuzz-report.json"), {
            "schemaVersion": 1, "target": "png-decode", "runId": (ledger_line or {}).get("runId"),
            "findings": findings, "slowUnits": [], "cancelled": False, "harnessError": harness_error,
            "ledger": ledger_line})
        os.makedirs(os.path.join(self.store, "png-decode", "corpus"))
        os.makedirs(os.path.join(self.store, "png-decode", "repros"))
        with open(os.path.join(self.store, "png-decode", "corpus", "old-unit"), "wb") as f:
            f.write(b"old")
        self.campaigns = os.path.join(self.store, "png-decode", "campaigns.jsonl")

    def seed(self, *lines):
        with open(self.campaigns, "w", encoding="utf-8") as f:
            f.write("".join(json.dumps(line) + "\n" for line in lines))

    def snapshot(self):
        state = {}
        for base, _dirs, files in os.walk(self.store):
            for name in files:
                path = os.path.join(base, name)
                with open(path, "rb") as f:
                    state[os.path.relpath(path, self.store)] = f.read()
        return state

    def take(self, *flags):
        return subprocess.run([sys.executable, FUZZ_RUN, "take", self.artifact, "--store", self.store, *flags],
                              capture_output=True, text=True, timeout=120)

    def lines(self):
        with open(self.campaigns, encoding="utf-8") as f:
            return [json.loads(line) for line in f if line.strip()]


class TakeAttemptTests(unittest.TestCase):
    def test_a2_another_attempt_of_a_taken_run_id_is_appended_and_named(self):
        cases = (
            ("committed attempt 1, report attempt 2", ledger("r1", 1), ledger("r1", 2), "2"),
            ("committed line with no attempt, report attempt 2", ledger("r1"), ledger("r1", 2), "2"),
            ("committed attempt 2, report attempt 3", ledger("r1", 2), ledger("r1", 3), "3"),
        )
        for label, committed, report_line, attempt in cases:
            with self.subTest(label):
                s = Store(self, report_line)
                s.seed(committed)
                proc = s.take()
                self.assertEqual(0, proc.returncode, proc.stderr)
                self.assertEqual([committed, report_line], s.lines())
                self.assertRegex(proc.stderr, r"r1.*\b" + attempt + r"\b")

    def test_a2_a_run_id_and_attempt_already_taken_is_refused_without_changing_the_file(self):
        cases = (
            ("same attempt 2", ledger("r1", 2), ledger("r1", 2), "2"),
            ("same attempt 1", ledger("r1", 1), ledger("r1", 1), "1"),
            ("committed line has no attempt, report attempt 1", ledger("r1"), ledger("r1", 1), "1"),
            ("committed attempt 1, report has no attempt", ledger("r1", 1), ledger("r1"), "1"),
            ("committed attempt null, report attempt null", ledger("r1", None), ledger("r1", None), "1"),
            ("neither has an attempt", ledger("r1"), ledger("r1"), "1"),
        )
        for label, committed, report_line, attempt in cases:
            with self.subTest(label):
                s = Store(self, report_line)
                s.seed(committed)
                before = s.snapshot()
                proc = s.take("--repros")
                self.assertEqual(2, proc.returncode, proc.stderr)
                self.assertIn("r1", proc.stderr)
                self.assertRegex(proc.stderr, r"\b" + attempt + r"\b")
                self.assertNotIn("Traceback", proc.stderr)
                self.assertEqual(before, s.snapshot())

    def test_a3_an_invalid_attempt_on_the_ledger_line_is_refused_and_nothing_is_written(self):
        cases = (("0", 0, r"\b0\b"), ("-1", -1, r"-1\b"), ('"2"', "2", r"""['"]2['"]"""), ("true", True, r"(?i)\btrue\b"),
                 ("1.0", 1.0, r"1\.0"))
        for label, value, pattern in cases:
            with self.subTest(label):
                s = Store(self, ledger("r9", value))
                s.seed(ledger("r1", 1))
                before = s.snapshot()
                proc = s.take("--repros")
                self.assertEqual(2, proc.returncode, proc.stderr)
                self.assertRegex(proc.stderr, pattern)
                self.assertNotIn("Traceback", proc.stderr)
                self.assertEqual(before, s.snapshot())
                self.assertEqual([], os.listdir(os.path.join(s.store, "png-decode", "repros")))

    def test_a3_a_valid_attempt_and_a_null_one_are_not_refused(self):
        for value in (1, 5, None):
            with self.subTest(value):
                s = Store(self, ledger("r9", value))
                s.seed()
                proc = s.take()
                self.assertEqual(0, proc.returncode, proc.stderr)
                self.assertEqual([ledger("r9", value)], s.lines())


# ---------------------------------------------------------------------------------------------------------------------
# Gate 4
# ---------------------------------------------------------------------------------------------------------------------

SOURCES = ["a.cs", "b.cs"]


class Floor:
    def __init__(self, test, target="t1"):
        self.repo = os.path.realpath(tempfile.mkdtemp(prefix="sweep3-floor-"))
        test.addCleanup(shutil.rmtree, self.repo, True)
        self.target = target
        self.write(os.path.join("tests", "assets", "verification", "register.json"), json.dumps({
            "schemaVersion": 1, "assets": [{"id": f"fuzz.{target}", "pathGlob": f"fuzz/{target}/**", "storage": "git",
                                            "gate": "commit"}]}))
        for name in SOURCES:
            self.write(name, f"// {name}\n")
        git(self.repo, "init", "-q")
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "fixture")
        self.hash = blob_hash(self.repo, SOURCES)

    def write(self, relative, text):
        path = os.path.join(self.repo, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)

    def line(self, run_id, cpu, attempt="absent", findings=0, code_hash=None):
        line = {"runId": run_id, "commit": "0" * 40, "codeHash": code_hash or self.hash,
                "startedAt": "2026-11-30T00:00:00Z", "seconds": cpu, "workers": 1, "cpuSeconds": cpu, "execs": 10,
                "featuresFinal": 5, "findings": findings, "host": "cpu", "sourcePaths": list(SOURCES)}
        if attempt != "absent":
            line["runAttempt"] = attempt
        return line

    def ledger(self, *lines):
        self.write(os.path.join("tests", "assets", "verification", "fuzz", self.target, "campaigns.jsonl"),
                   "".join(json.dumps(line) + "\n" for line in lines))

    def run(self, script=FLOOR):
        proc = subprocess.run([sys.executable, script, "--repo", self.repo], capture_output=True, text=True, timeout=120,
                              env={**os.environ, **GIT_ENV})
        return proc.returncode, proc.stdout, proc.stderr


class GateFourTests(unittest.TestCase):
    def test_a4_findings_at_one_attempt_put_the_target_below_the_floor(self):
        for label, first in (("attempts 1 and 2", 1), ("no attempt and attempt 2", "absent")):
            with self.subTest(label):
                f = Floor(self)
                f.ledger(f.line("r1", 3600.0, attempt=first), f.line("r1", 100.0, attempt=2, findings=1))
                code, out, err = f.run()
                self.assertEqual(1, code, err)
                self.assertIn("t1: below floor — findings at the current hash", out)

    def test_a4_two_clean_attempts_of_one_run_id_both_count_toward_the_floor(self):
        for label, first in (("attempts 1 and 2", 1), ("no attempt and attempt 2", "absent")):
            with self.subTest(label):
                f = Floor(self)
                f.ledger(f.line("r1", 1800.0, attempt=first), f.line("r1", 1800.0, attempt=2))
                code, out, err = f.run()
                self.assertEqual(0, code, err)
                self.assertIn(f"t1: 3600.0 s at {f.hash[:7]}", out)
                self.assertIn("fuzz floor: met (1 targets)", out)

    def test_a4_one_attempt_alone_is_still_short_of_the_floor(self):
        f = Floor(self)
        f.ledger(f.line("r1", 1800.0, attempt=2))
        code, out, err = f.run()
        self.assertEqual(1, code, err)
        self.assertIn("t1: below floor — 1800 s of 3600", out)

    def test_a5_two_lines_of_one_run_id_and_attempt_that_disagree_are_a_harness_error(self):
        disagreements = {
            "codeHash": lambda f, attempt: f.line("r1", 1800.0, attempt=attempt, code_hash="f" * 64),
            "cpuSeconds": lambda f, attempt: f.line("r1", 1700.0, attempt=attempt),
            "findings": lambda f, attempt: f.line("r1", 1800.0, attempt=attempt, findings=1),
        }
        for field, other in disagreements.items():
            for attempt, expected in ((2, "2"), (1, "1"), ("absent", "1")):
                with self.subTest(field=field, attempt=attempt):
                    f = Floor(self)
                    f.ledger(f.line("r1", 1800.0, attempt=attempt), other(f, attempt))
                    code, out, err = f.run()
                    self.assertEqual(2, code, out)
                    self.assertIn("r1", err)
                    self.assertRegex(err, r"\b" + expected + r"\b")
                    self.assertNotIn("Traceback", err)

    def test_a5_a_present_and_invalid_attempt_is_a_harness_error_naming_target_and_line(self):
        for label, value, pattern in (("0", 0, r"\b0\b"), ("-1", -1, r"-1\b"), ('"2"', "2", r"""['"]2['"]"""),
                                      ("true", True, r"(?i)\btrue\b"), ("1.0", 1.0, r"1\.0")):
            with self.subTest(label):
                f = Floor(self)
                f.ledger(f.line("r0", 1800.0, attempt=1), f.line("r1", 1800.0, attempt=value))
                code, out, err = f.run()
                self.assertEqual(2, code, out)
                self.assertIn("t1", err)
                self.assertRegex(err, r"(?i)line\W*2\b|:2\b")
                self.assertNotIn("Traceback", err)

    def test_a5_a_null_attempt_is_valid(self):
        f = Floor(self)
        f.ledger(f.line("r1", 3600.0, attempt=None))
        code, out, err = f.run()
        self.assertEqual(0, code, err)

    def test_a5_lines_without_an_attempt_keep_their_old_verdicts(self):
        f = Floor(self)
        f.ledger(f.line("r1", 1800.0), f.line("r1", 1800.0))
        code, out, err = f.run()
        self.assertEqual(1, code, err)
        self.assertIn("t1: below floor — 1800 s of 3600", out)
        f.ledger(f.line("r1", 1800.0), f.line("r2", 1800.0))
        code, out, err = f.run()
        self.assertEqual(0, code, err)
        f.ledger(f.line("r1", 1800.0), f.line("r1", 1700.0))
        code, out, err = f.run()
        self.assertEqual(2, code, out)
        self.assertIn("r1", err)

    def test_a5_the_committed_ledgers_give_the_verdicts_the_base_gave(self):
        base = os.path.realpath(tempfile.mkdtemp(prefix="sweep3-base-"))
        self.addCleanup(shutil.rmtree, base, True)
        archive = subprocess.run(["git", "-C", ROOT, "archive", BASE, "tools/gates", "tools/fuzz"], capture_output=True,
                                 timeout=60)
        if archive.returncode != 0:
            self.skipTest(f"{BASE} is not in this clone")
        subprocess.run(["tar", "-x", "-C", base], input=archive.stdout, check=True, timeout=60)

        def verdict(script):
            proc = subprocess.run([sys.executable, script, "--repo", ROOT], capture_output=True, text=True, timeout=120,
                                  env={**os.environ, **GIT_ENV})
            return proc.returncode, proc.stdout

        self.assertEqual(verdict(os.path.join(base, "tools", "gates", "fuzz_floor.py")), verdict(FLOOR))


# ---------------------------------------------------------------------------------------------------------------------
# run.py after a harness error
# ---------------------------------------------------------------------------------------------------------------------


class HarnessErrorReportTests(unittest.TestCase):
    def test_a6_a_replay_that_exits_2_leaves_a_report_with_the_earlier_findings(self):
        campaign = Campaign(self)
        proc = campaign.run(FAKE_FINDINGS="crash-a,crash-b,crash-c", FAKE_REPLAY="crash-c=exit2")
        self.assertEqual(2, proc.returncode, proc.stderr)
        self.assertIn("replay-refusal-marker", proc.stderr)
        report = campaign.report()
        self.assertTrue(report["harnessError"])
        self.assertIn("replay-refusal-marker", report["harnessError"])
        self.assertIsNone(report["ledger"])
        self.assertEqual(500, report["execs"])
        self.assertEqual(95, report["featuresFinal"])
        self.assertEqual(0, report["libFuzzerExit"])
        self.assertEqual(["findings/crash-a", "findings/crash-b"], [f["file"] for f in report["findings"]])
        self.assertFalse(report["cancelled"])

    def test_a6_a_replay_that_exits_1_with_no_verdict_line_leaves_a_report_with_the_earlier_findings(self):
        campaign = Campaign(self)
        proc = campaign.run(FAKE_FINDINGS="crash-a,crash-b", FAKE_REPLAY="crash-b=noverdict")
        self.assertEqual(2, proc.returncode, proc.stderr)
        report = campaign.report()
        self.assertTrue(report["harnessError"])
        self.assertIn("1", report["harnessError"])
        self.assertIsNone(report["ledger"])
        self.assertEqual(500, report["execs"])
        self.assertEqual(95, report["featuresFinal"])
        self.assertEqual(0, report["libFuzzerExit"])
        self.assertEqual(["findings/crash-a"], [f["file"] for f in report["findings"]])

    def test_a6_the_first_artifact_failing_leaves_no_findings(self):
        campaign = Campaign(self)
        proc = campaign.run(FAKE_FINDINGS="crash-a", FAKE_REPLAY="crash-a=exit2")
        self.assertEqual(2, proc.returncode, proc.stderr)
        report = campaign.report()
        self.assertEqual([], report["findings"])
        self.assertTrue(report["harnessError"])
        self.assertEqual(500, report["execs"])

    def test_a7_an_unexpected_exception_before_the_ledger_line_leaves_a_report(self):
        # The published directory has no Darkraise.dll, so instrumenting it raises a FileNotFoundError, not a HarnessError.
        campaign = Campaign(self, with_dll=False)
        proc = campaign.run()
        self.assertEqual(2, proc.returncode, proc.stderr)
        report = campaign.report()
        self.assertTrue(report["harnessError"])
        self.assertIsNone(report["ledger"])
        self.assertIn("harness error", proc.stderr)

    def test_a7_a_failed_driver_build_leaves_a_report_with_a_null_run_id(self):
        campaign = Campaign(self)
        proc = campaign.run(FAKE_CLANG_FAIL="1", GITHUB_RUN_ID="9001")
        self.assertEqual(2, proc.returncode, proc.stderr)
        report = campaign.report()
        self.assertTrue(report["harnessError"])
        self.assertIn("clang-failure-marker", report["harnessError"])
        self.assertIsNone(report["ledger"])
        self.assertIsNone(report["runId"])

    def test_a7_a_merge_that_cannot_start_leaves_the_ledger_line_and_a_report_take_accepts(self):
        campaign = Campaign(self)
        proc = campaign.run(FAKE_DRIVER_REMOVE_SELF="1", GITHUB_RUN_ID="9001", GITHUB_RUN_ATTEMPT="1")
        self.assertEqual(2, proc.returncode, proc.stderr)
        report = campaign.report()
        self.assertTrue(report["harnessError"])
        self.assertIsNotNone(report["ledger"])
        self.assertEqual("9001", report["ledger"]["runId"])
        taken, lines = campaign.take()
        self.assertEqual(0, taken.returncode, taken.stderr)
        self.assertEqual([report["ledger"]], lines)

    def test_a8_take_refuses_a_null_ledger_report_with_a_harness_error_and_writes_nothing(self):
        s = Store(self, None, harness_error="boom-marker-xyz")
        s.seed(ledger("r1", 1))
        before = s.snapshot()
        proc = s.take("--repros")
        self.assertEqual(2, proc.returncode, proc.stderr)
        self.assertIn("boom-marker-xyz", proc.stderr)
        self.assertNotIn("Traceback", proc.stderr)
        self.assertEqual(before, s.snapshot())
        self.assertEqual([], os.listdir(os.path.join(s.store, "png-decode", "repros")))

    def test_a8_take_refuses_the_report_a_campaign_left_after_a_replay_error(self):
        campaign = Campaign(self)
        proc = campaign.run(FAKE_FINDINGS="crash-a,crash-b", FAKE_REPLAY="crash-b=exit2")
        self.assertEqual(2, proc.returncode, proc.stderr)
        taken, lines = campaign.take("--repros", lines=[ledger("r1", 1)])
        self.assertEqual(2, taken.returncode, taken.stderr)
        self.assertIn("replay-refusal-marker", taken.stderr)
        self.assertEqual([ledger("r1", 1)], lines)
        repros = os.path.join(campaign.dir, "store", "png-decode", "repros")
        self.assertFalse(os.path.isdir(repros) and os.listdir(repros))

    def test_a8_take_still_refuses_a_null_ledger_report_with_no_harness_error(self):
        s = Store(self, None)
        s.seed()
        proc = s.take()
        self.assertEqual(2, proc.returncode, proc.stderr)
        self.assertNotIn("Traceback", proc.stderr)
        self.assertEqual([], s.lines())

    def test_a8_a_cancelled_campaign_still_writes_a_cancelled_report_with_no_harness_error(self):
        campaign = Campaign(self)
        marker = os.path.join(campaign.dir, "driver-started")
        env = campaign.env(FAKE_DRIVER_HANG=marker)
        proc = subprocess.Popen(campaign.argv(), stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, env=env)
        try:
            deadline = time.monotonic() + 60
            while not os.path.exists(marker) and time.monotonic() < deadline and proc.poll() is None:
                time.sleep(0.1)
            self.assertTrue(os.path.exists(marker), "the fake driver never started")
            proc.send_signal(signal.SIGTERM)
            _out, err = proc.communicate(timeout=60)
        finally:
            if proc.poll() is None:
                proc.kill()
                proc.communicate()
        self.assertEqual(2, proc.returncode, err)
        report = campaign.report()
        self.assertTrue(report["cancelled"])
        self.assertIsNone(report["harnessError"])
        self.assertIsNone(report["ledger"])

    def test_a8_no_process_of_the_campaigns_process_groups_survives_a_harness_error(self):
        campaign = Campaign(self)
        replay_pids = os.path.join(campaign.dir, "replay.pid")
        driver_pids = os.path.join(campaign.dir, "driver.pid")
        proc = campaign.run(FAKE_FINDINGS="crash-a", FAKE_REPLAY="crash-a=exit2", FAKE_REPLAY_SLEEPER=replay_pids,
                            FAKE_DRIVER_SLEEPER=driver_pids)
        self.assertEqual(2, proc.returncode, proc.stderr)
        for path in (replay_pids, driver_pids):
            with open(path, encoding="utf-8") as f:
                wait_dead(self, int(f.read()))

    def test_a8_a_failing_report_write_leaves_the_original_error_on_stderr_and_exit_2(self):
        campaign = Campaign(self)
        proc = campaign.run(FAKE_CLANG_FAIL="1", FAKE_CLANG_BLOCK_REPORT="1")
        self.assertTrue(os.path.isdir(os.path.join(campaign.out, "fuzz-report.json")), "the report path was not blocked")
        self.assertEqual(2, proc.returncode, proc.stderr)
        self.assertIn("clang-failure-marker", proc.stderr)
        self.assertNotIn("Traceback", proc.stderr)


# ---------------------------------------------------------------------------------------------------------------------
# Workflows
# ---------------------------------------------------------------------------------------------------------------------


def read_text(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def job_text(text, job):
    match = re.search(rf"^  {re.escape(job)}:\n(.*?)(?=^  [A-Za-z0-9_-]+:\n|\Z)", text, re.MULTILINE | re.DOTALL)
    if match is None:
        raise AssertionError(f"no job {job}")
    return match.group(1)


def steps_of(job):
    """The job's steps as (name, block) in order; an unnamed step is named by its uses line."""
    parts = re.split(r"^      - (?=\S)", job, flags=re.MULTILINE)[1:]
    steps = []
    for part in parts:
        match = re.match(r"name: (.*)", part)
        steps.append((match.group(1).strip() if match else part.splitlines()[0].strip(), part))
    return steps


def step(steps, name):
    found = [block for step_name, block in steps if step_name == name]
    if len(found) != 1:
        raise AssertionError(f"{len(found)} steps named {name!r}")
    return found[0]


def without_trailing_comments(block):
    lines = block.rstrip("\n").split("\n")
    while lines and (lines[-1].strip().startswith("#") or not lines[-1].strip()):
        lines.pop()
    return "\n".join(lines)


def field(block, key):
    match = re.search(rf"^        {re.escape(key)}: (.*)$", block, re.MULTILINE)
    return match.group(1).strip() if match else None


def run_text(block):
    match = re.search(r"^        run: (?:[>|]-?\n)?(.*?)(?=^        \S|^      \S|\Z)", block, re.MULTILINE | re.DOTALL)
    if match is None:
        return ""
    return " ".join(match.group(1).split())


def base_text(path):
    proc = subprocess.run(["git", "-C", ROOT, "show", f"{BASE}:{path}"], capture_output=True, text=True, timeout=60)
    if proc.returncode != 0:
        raise unittest.SkipTest(f"{BASE} is not in this clone")
    return proc.stdout


PORTABLE = ".github/workflows/portable-tests.yml"
PUBLISH_V3 = "Publish the AOT test app (x86-64-v3)"
TEST_V3 = "AOT tests (linux-x64, x86-64-v3)"
REBUILD = "Rebuild reports from journals"
PUBLISH = "Publish the AOT test app"
TEST = "AOT tests (linux-x64)"


class PortableWorkflowTests(unittest.TestCase):
    def setUp(self):
        self.text = read_text(os.path.join(ROOT, PORTABLE))
        self.steps = steps_of(job_text(self.text, "linux"))

    def test_a9_the_v3_publish_step(self):
        block = step(self.steps, PUBLISH_V3)
        self.assertEqual("aot-v3", field(block, "id"))
        self.assertEqual("${{ !cancelled() && steps.build.outcome == 'success' }}", field(block, "if"))
        self.assertEqual("15", field(block, "timeout-minutes"))
        run = run_text(block)
        self.assertIn("tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev", run)
        self.assertIn(
            'dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 '
            '-p:IlcInstructionSet=x86-64-v3 -o "$RUNNER_TEMP/aot-v3" -m:2', run)
        self.assertLess(run.index("ci-tool-check"), run.index("dotnet publish"))

    def test_a9_the_v3_test_step(self):
        block = step(self.steps, TEST_V3)
        self.assertEqual("${{ !cancelled() && steps.aot-v3.outcome == 'success' }}", field(block, "if"))
        self.assertEqual("10", field(block, "timeout-minutes"))
        run = run_text(block)
        self.assertIn('"$RUNNER_TEMP/aot-v3/darkraise-aot"', run)
        self.assertRegex(run, r"--expect v128,v256(\s|$)")
        self.assertRegex(run, r'--results "\$GITHUB_WORKSPACE/test-results/aot-v3/[^"/]+\.trx"')

    def test_a9_every_darkraise_aot_run_has_the_same_minimum_expected_checks(self):
        minimums = re.findall(r"--minimum-expected-checks (\d+)", self.text)
        self.assertGreaterEqual(len(minimums), 2)
        self.assertEqual(1, len(set(minimums)), minimums)
        self.assertIn(f"--minimum-expected-checks {minimums[0]}", run_text(step(self.steps, TEST_V3)))
        self.assertIn(f"--minimum-expected-checks {minimums[0]}", run_text(step(self.steps, TEST)))

    def test_a9_the_v3_steps_follow_the_default_run_and_precede_the_data_publish(self):
        names = [name for name, _ in self.steps]
        order = [names.index(n) for n in (TEST, PUBLISH_V3, TEST_V3, "Publish the data test app")]
        self.assertEqual(sorted(order), order)
        self.assertEqual(len(set(order)), 4)

    def test_a9_the_summary_adds_the_aot_v3_suite_when_aot_v3_succeeded(self):
        run = run_text(step(self.steps, "Summary"))
        self.assertRegex(run, r'if \[ "\$\{\{ steps\.aot-v3\.outcome \}\}" = "?success"? \]; then '
                              r'suites\+=\(--suite aot-v3=test-results/aot-v3\); fi')
        self.assertIn("--suite aot=test-results/aot)", run)

    def test_a9_aot_workflow_tests_require_two_legs_in_portable_tests(self):
        source = read_text(os.path.join(ROOT, "tests", "Darkraise.Tests", "Aot", "AotWorkflowTests.cs"))
        self.assertRegex(source, r'\[InlineData\("portable-tests\.yml", 2\)\]')

    def test_a10_the_default_publish_and_test_steps_are_unchanged(self):
        before = steps_of(job_text(base_text(PORTABLE), "linux"))
        # The check count rises with every epic that adds checks (AotWorkflowTests guards its value), so it is masked.
        def unchanged_part(block):
            return re.sub(r"--minimum-expected-checks \d+", "--minimum-expected-checks N", without_trailing_comments(block))
        for name in (PUBLISH, TEST):
            self.assertEqual(unchanged_part(step(before, name)), unchanged_part(step(self.steps, name)), name)
        publish = step(self.steps, PUBLISH)
        self.assertIn('-o "$RUNNER_TEMP/aot"', run_text(publish))
        self.assertNotIn("IlcInstructionSet", publish)
        test = run_text(step(self.steps, TEST))
        self.assertRegex(test, r"--expect v128 ")
        self.assertNotIn("v256", test)
        self.assertIn('--results "$GITHUB_WORKSPACE/test-results/aot/aot.trx"', test)

    def test_a10_no_v3_result_is_written_under_test_results_aot(self):
        for name in (PUBLISH_V3, TEST_V3):
            self.assertNotRegex(step(self.steps, name), r"test-results/aot(/|\b(?!-))")
        # The rebuild step names the default run's own report, which it writes only when that run left a journal alone.
        rebuild = step(self.steps, REBUILD)
        self.assertEqual(
            ["test-results/aot/aot.trx.journal", "test-results/aot/aot.trx"],
            re.findall(r'test-results/aot/[^"\s]*', rebuild),
        )
        results = re.findall(r"test-results/aot/", self.text.replace(rebuild, ""))
        self.assertEqual(1, len(results), "only the default AOT run writes under test-results/aot/")
        for name, block in self.steps:
            if name not in (TEST, "Summary", REBUILD):
                self.assertNotIn("test-results/aot/", block, name)
        self.assertEqual(1, len(re.findall(r"--results [^\n]*test-results/aot/", self.text)))


class FuzzArtifactNameTests(unittest.TestCase):
    def test_a14_the_fuzz_upload_is_named_by_target_and_attempt(self):
        ci = read_text(os.path.join(WORKFLOWS, "ci.yml"))
        uploads = [block for _, block in steps_of(job_text(ci, "fuzz")) if "actions/upload-artifact" in block]
        names = [re.search(r"^          name: (.*)$", block, re.MULTILINE).group(1).strip() for block in uploads]
        self.assertIn("fuzz-${{ inputs.fuzz }}-${{ github.run_attempt }}", names)
        self.assertNotIn("fuzz-${{ inputs.fuzz }}", names)

    def test_a14_the_readme_download_command_uses_target_and_attempt(self):
        readme = read_text(os.path.join(ROOT, "tests", "assets", "verification", "fuzz", "README.md"))
        self.assertRegex(readme, r"gh run download <run id> -n fuzz-<target>-<attempt>")
        self.assertNotRegex(readme, r"-n fuzz-<target>(?!-<attempt>)")


if __name__ == "__main__":
    unittest.main()
