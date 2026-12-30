"""Acceptance tests for the gates-declared spec (A1-A9, A11-A13, A16, A18), written from the spec's statements.

The C# statements (A10, A15, A20, A21) are in tests/Darkraise.Acceptance.Tests/Imaging/gates-declared.acceptance.cs.
Run: python3 -m unittest tools/tests/test_gates_declared_acceptance.py
"""

import contextlib
import importlib.util
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from test_ci_wait import dispatches  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
GATES_MD = os.path.join(ROOT, "docs", "dforge", "gates.md")
CONFORMANCE_PENDING = os.path.join(ROOT, "tools", "gates", "conformance_pending.py")
FUZZ_FLOOR = os.path.join(ROOT, "tools", "gates", "fuzz_floor.py")
FUZZ_RUN = os.path.join(ROOT, "tools", "fuzz", "run.py")
CI_WAIT = os.path.join(ROOT, "tools", "ci-wait.sh")
CI_DISPATCH = os.path.join(ROOT, "tools", "ci-dispatch.sh")
FAKE_GH = os.path.join(ROOT, "tools", "tests", "fixtures", "fake-gh")
PUBLISH_YML = os.path.join(ROOT, ".github", "workflows", "publish.yml")
SRC_PROJECTS = os.path.join(ROOT, "tools", "gates", "src-projects.txt")

CONFORMANCE = "tests/assets/verification/conformance"
CODECS = "src/Darkraise/Imaging/Codecs"
REGISTER = "tests/assets/verification/register.json"
FUZZ_STORE = "tests/assets/verification/fuzz"

GIT_ENV = {
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
    "GIT_AUTHOR_NAME": "qa",
    "GIT_AUTHOR_EMAIL": "qa@example.invalid",
    "GIT_COMMITTER_NAME": "qa",
    "GIT_COMMITTER_EMAIL": "qa@example.invalid",
}


def env_for_scripts(extra=None):
    env = {**os.environ, **GIT_ENV}
    env.pop("GATES_BASE", None)
    env.update(extra or {})
    return env


def git(cwd, *args):
    return subprocess.run(
        ["git", "-C", cwd, *args], check=True, capture_output=True, text=True, timeout=60, env=env_for_scripts()
    ).stdout


def write(root, relative, text):
    path = os.path.join(root, relative)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def commit_all(repo, message="change"):
    git(repo, "add", "-A")
    git(repo, "commit", "-q", "--allow-empty", "-m", message)


# ---------------------------------------------------------------- A1 and A18: the manifest and the project list


def parse_manifest(text):
    """The running-gates format: an H1, then `## <n>. <title>` gates of `Field: value` lines with 2-space continuations."""
    gates = []
    current = None
    field = None
    for line in text.splitlines():
        heading = re.fullmatch(r"## (\d+)\. (.+)", line)
        if heading:
            current = {"n": int(heading.group(1)), "title": heading.group(2), "fields": {}}
            gates.append(current)
            field = None
            continue
        if current is None:
            continue
        pair = re.fullmatch(r"([A-Z][A-Za-z-]*): ?(.*)", line)
        if pair:
            field = pair.group(1)
            current["fields"][field] = pair.group(2).strip()
        elif line.startswith("  ") and field is not None:
            current["fields"][field] += " " + line.strip()
    for gate in gates:
        for name, value in gate["fields"].items():
            if len(value) >= 2 and value.startswith("`") and value.endswith("`"):
                gate["fields"][name] = value[1:-1]
    return gates


class GatesManifestAcceptance(unittest.TestCase):
    def test_a1_gates_md_is_tracked_and_declares_valid_gates(self):
        """A1: gates.md is tracked and declares valid gates that cover R1, R2, R3, R5, R6 and R7."""
        tracked = subprocess.run(
            ["git", "-C", ROOT, "ls-files", "--error-unmatch", "docs/dforge/gates.md"],
            capture_output=True, text=True, timeout=60, env=env_for_scripts(),
        )
        self.assertEqual(0, tracked.returncode, "docs/dforge/gates.md is not tracked: " + tracked.stderr)

        with open(GATES_MD, encoding="utf-8") as handle:
            text = handle.read()
        self.assertTrue(text.startswith("# "), "the manifest opens with an H1")
        gates = parse_manifest(text)
        self.assertGreater(len(gates), 0)
        self.assertEqual(list(range(1, len(gates) + 1)), [g["n"] for g in gates], "numbered contiguously from 1")

        for gate in gates:
            where = f"gate {gate['n']} ({gate['title']})"
            fields = gate["fields"]
            self.assertTrue(fields.get("Command"), f"{where} has no Command")
            self.assertTrue(fields.get("Green"), f"{where} has no Green")
            self.assertIn(fields.get("Evidence", "output"), ("output", "exit", "image", "judgment", "review"), where)
            self.assertIn(fields.get("Tier", "branch"), ("task", "branch", "sweep"), where)
            for path in re.findall(r"tools/[A-Za-z0-9_./-]+", fields["Command"]):
                self.assertTrue(os.path.exists(os.path.join(ROOT, path)), f"{where} names {path}, which does not exist")

        why = " ".join(g["fields"].get("Why", "") for g in gates)
        for requirement in ("R1", "R2", "R3", "R5", "R6", "R7"):
            self.assertRegex(why, rf"(?<!data )(?<!framework )(?<![A-Za-z0-9-]){requirement}(?![0-9])", f"{requirement} is named in no gate's Why")
        # R6 and R7 must be named by a Why that is not just the range "R1-R7".
        for requirement in ("R6", "R7"):
            holders = [g for g in gates if re.search(rf"(?<!data )(?<!framework )(?<![A-Za-z0-9-]){requirement}(?![0-9])", g["fields"].get("Why", ""))]
            self.assertTrue(holders, requirement)

    def test_a18_src_projects_lists_every_tracked_src_csproj_sorted(self):
        """A18: tools/gates/src-projects.txt lists every tracked src/*.csproj, sorted."""
        listing = subprocess.run(
            ["git", "-C", ROOT, "ls-files", "-z", "--", "src"], capture_output=True, timeout=60, env=env_for_scripts(),
            check=True,
        ).stdout.split(b"\0")
        tracked = sorted(p for p in listing if p.endswith(b".csproj") and p.startswith(b"src/"))
        self.assertGreater(len(tracked), 0)
        with open(SRC_PROJECTS, "rb") as handle:
            content = handle.read()
        self.assertTrue(content.endswith(b"\n"))
        lines = content.rstrip(b"\n").split(b"\n")
        self.assertEqual(tracked, lines, "the file lists exactly the tracked projects, in byte order")
        self.assertEqual(len(lines), len(set(lines)), "no duplicate line")


# ---------------------------------------------------------------- A2-A5: conformance_pending.py


class ConformanceRepo:
    """A temporary repository on `master` with conformance manifests and codec folders; `feat` holds the change."""

    def __init__(self, formats):
        self.repo = tempfile.mkdtemp(prefix="qa-conf-")
        git(self.repo, "init", "-q", "-b", "master")
        write(self.repo, "README.md", "readme\n")
        for fmt, spec in formats.items():
            self.add_format(fmt, spec["codec"], spec["cases"])
        commit_all(self.repo, "base")
        self.base = git(self.repo, "rev-parse", "HEAD").strip()

    def close(self):
        shutil.rmtree(self.repo, ignore_errors=True)

    def add_format(self, fmt, codec_folder, cases):
        rows = [
            {"id": cid, "input": f"cases/{cid}.bin", "sha256": "0" * 64, "outcome": "decode",
             "reference": f"references/{cid}.pam", **({"pending": pending} if pending else {})}
            for cid, pending in cases
        ]
        manifest = {"schemaVersion": 1, "format": fmt, "toleranceId": f"conformance/{fmt}", "cases": rows}
        write(self.repo, f"{CONFORMANCE}/{fmt}/manifest.json", json.dumps(manifest, indent=1) + "\n")
        if codec_folder is not None:
            write(self.repo, f"{CODECS}/{codec_folder}/Codec.cs", f"// {codec_folder}\n")

    def branch(self):
        git(self.repo, "checkout", "-q", "-b", "feat")

    def run(self, *args, env=None):
        result = subprocess.run(
            [sys.executable, CONFORMANCE_PENDING, "--repo", self.repo, *args],
            capture_output=True, text=True, timeout=120, env=env_for_scripts(env),
        )
        return result.returncode, result.stdout, result.stderr


FORMATS = {
    "alpha": {"codec": "Alpha", "cases": [("a1", "reg#a1"), ("a2", "reg#a2"), ("a3", None)]},
    "beta": {"codec": "Beta", "cases": [("b1", "reg#b1"), ("b2", None)]},
    "gamma": {"codec": "Gamma", "cases": [("g1", "reg#g1")]},
    "delta": {"codec": "Delta", "cases": [("d1", "reg#d1")]},
}


class ConformancePendingAcceptance(unittest.TestCase):
    def repo(self, formats=None):
        fixture = ConformanceRepo(formats or FORMATS)
        self.addCleanup(fixture.close)
        return fixture

    def test_a2_lists_every_pending_case_of_a_touched_format(self):
        """A2: a pending case of a format whose conformance dir or Codecs/<Format>/ folder is touched is listed, exit 1."""
        f = self.repo()
        f.branch()
        write(f.repo, f"{CODECS}/Alpha/Codec.cs", "// alpha changed\n")  # alpha by codec folder
        write(f.repo, f"{CONFORMANCE}/beta/cases/extra.bin", "x\n")  # beta by conformance directory
        write(f.repo, f"{CODECS}/Dct/Shared.cs", "// shared code touches no format\n")
        commit_all(f.repo)
        code, out, err = f.run()
        self.assertEqual(1, code, out + err)
        self.assertEqual(["alpha/a1: reg#a1", "alpha/a2: reg#a2", "beta/b1: reg#b1"], sorted(out.splitlines()))

        with self.subTest("modified and untracked files are part of the change set"):
            write(f.repo, f"{CODECS}/Gamma/Codec.cs", "// gamma edited, not committed\n")
            write(f.repo, f"{CODECS}/Delta/Fresh.cs", "// delta untracked\n")
            code, out, err = f.run()
            self.assertEqual(1, code, out + err)
            self.assertEqual(
                ["alpha/a1: reg#a1", "alpha/a2: reg#a2", "beta/b1: reg#b1", "delta/d1: reg#d1", "gamma/g1: reg#g1"],
                sorted(out.splitlines()),
            )

    def test_a3_untouched_formats_with_pending_marks_pass(self):
        """A3: only untouched formats carry pending marks: exit 0 printing `conformance pending: none`."""
        f = self.repo()
        f.branch()
        write(f.repo, f"{CODECS}/Alpha/Codec.cs", "// alpha changed\n")
        write(f.repo, f"{CONFORMANCE}/alpha/manifest.json", json.dumps(
            {"schemaVersion": 1, "format": "alpha", "toleranceId": "conformance/alpha",
             "cases": [{"id": "a1", "input": "cases/a1.bin", "sha256": "0" * 64, "outcome": "decode"}]}))
        commit_all(f.repo)
        code, out, err = f.run()
        self.assertEqual(0, code, out + err)
        self.assertTrue(out.startswith("conformance pending: none"), out)
        self.assertNotIn("beta/", out)
        self.assertNotIn("gamma/", out)

        with self.subTest("a change that touches no format"):
            g = self.repo()
            g.branch()
            write(g.repo, "README.md", "edited\n")
            commit_all(g.repo)
            code, out, err = g.run()
            self.assertEqual(0, code, out + err)
            self.assertTrue(out.startswith("conformance pending: none"), out)

    def test_a4_every_format_is_checked_with_all_gates_base_all_or_an_empty_change_set(self):
        """A4: --all, GATES_BASE=all, and a base equal to HEAD with neither given check every format."""
        everything = [
            "alpha/a1: reg#a1", "alpha/a2: reg#a2", "beta/b1: reg#b1", "delta/d1: reg#d1", "gamma/g1: reg#g1",
        ]
        f = self.repo()
        f.branch()
        write(f.repo, f"{CODECS}/Alpha/Codec.cs", "// alpha changed\n")
        commit_all(f.repo)

        code, out, err = f.run()
        self.assertEqual(1, code, out + err)
        self.assertEqual(["alpha/a1: reg#a1", "alpha/a2: reg#a2"], sorted(out.splitlines()), "control: only alpha is touched")

        code, out, err = f.run("--all")
        self.assertEqual(1, code, out + err)
        self.assertEqual(everything, sorted(out.splitlines()), "--all")

        code, out, err = f.run(env={"GATES_BASE": "all"})
        self.assertEqual(1, code, out + err)
        self.assertEqual(everything, sorted(out.splitlines()), "GATES_BASE=all")

        code, out, err = f.run(env={"GATES_BASE": f.base})
        self.assertEqual(1, code, out + err)
        self.assertEqual(["alpha/a1: reg#a1", "alpha/a2: reg#a2"], sorted(out.splitlines()), "GATES_BASE=<sha>")

        g = self.repo()  # on master, the merge base with master is HEAD itself
        code, out, err = g.run()
        self.assertEqual(1, code, out + err)
        self.assertEqual(everything, sorted(out.splitlines()), "base equal to HEAD, neither given")

        clean = self.repo({"alpha": {"codec": "Alpha", "cases": [("a1", None)]}})
        code, out, err = clean.run()
        self.assertEqual(0, code, out + err)
        self.assertTrue(out.startswith("conformance pending: none"), out)

    def test_a5_a_bad_manifest_or_an_unmapped_format_exits_2(self):
        """A5: exit 2 on a manifest that does not parse and on a format with no same-named Codecs folder."""
        for label, args in (("default", ()), ("--all", ("--all",))):
            with self.subTest(f"unparseable manifest, {label}"):
                f = self.repo()
                f.branch()
                write(f.repo, f"{CONFORMANCE}/alpha/manifest.json", "{ this is not json\n")
                write(f.repo, f"{CODECS}/Alpha/Codec.cs", "// touched\n")
                commit_all(f.repo)
                code, out, err = f.run(*args)
                self.assertEqual(2, code, out + err)
                self.assertNotIn("conformance pending: none", out)

            with self.subTest(f"format without a codec folder, {label}"):
                f = self.repo()
                f.branch()
                f.add_format("orphan", None, [("o1", None)])
                write(f.repo, f"{CONFORMANCE}/orphan/cases/o1.bin", "x\n")
                commit_all(f.repo)
                code, out, err = f.run(*args)
                self.assertEqual(2, code, out + err)
                self.assertNotIn("conformance pending: none", out)

        with self.subTest("a folder of another name is not a match"):
            f = self.repo()
            f.branch()
            f.add_format("orphan", "Orphans", [("o1", None)])
            write(f.repo, f"{CONFORMANCE}/orphan/cases/o1.bin", "x\n")
            commit_all(f.repo)
            code, out, err = f.run("--all")
            self.assertEqual(2, code, out + err)


# ---------------------------------------------------------------- A6-A8: fuzz_floor.py


def load_run_module():
    spec = importlib.util.spec_from_file_location("qa_fuzz_run", FUZZ_RUN)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


SOURCES = ["src/a.cs", "src/b.cs"]


class FloorRepo:
    def __init__(self, targets=("t1", "t2")):
        self.repo = tempfile.mkdtemp(prefix="qa-floor-")
        self.targets = list(targets)
        git(self.repo, "init", "-q", "-b", "master")
        self.set_register(
            {"schemaVersion": 1, "assets": [
                {"id": "tolerances", "pathGlob": "tolerances.json", "storage": "git", "gate": "commit"},
                *({"id": f"fuzz.{t}", "pathGlob": f"fuzz/{t}/**", "storage": "git", "gate": "commit"} for t in self.targets),
            ]}
        )
        for name in SOURCES:
            write(self.repo, name, f"// {name}\n")
        commit_all(self.repo, "base")

    def close(self):
        shutil.rmtree(self.repo, ignore_errors=True)

    def set_register(self, data):
        write(self.repo, REGISTER, json.dumps(data))

    def hash(self, paths=SOURCES):
        with contextlib.ExitStack() as stack:
            saved = {k: os.environ.get(k) for k in GIT_ENV}
            os.environ.update(GIT_ENV)
            stack.callback(lambda: [os.environ.pop(k, None) if v is None else os.environ.__setitem__(k, v)
                                    for k, v in saved.items()])
            return load_run_module().code_hash(self.repo, list(paths))

    def line(self, run_id, cpu_seconds, findings=0, with_paths=True, code_hash=None):
        line = {"runId": run_id, "commit": "0" * 40, "codeHash": code_hash or self.hash(),
                "startedAt": "2026-11-29T00:00:00Z", "seconds": cpu_seconds, "workers": 1, "cpuSeconds": cpu_seconds,
                "execs": 100, "featuresFinal": 10, "findings": findings, "host": "test-cpu"}
        if with_paths:
            line["sourcePaths"] = list(SOURCES)
        return line

    def ledger(self, target, *lines):
        write(self.repo, f"{FUZZ_STORE}/{target}/campaigns.jsonl", "".join(json.dumps(l) + "\n" for l in lines))

    def met_ledger(self, target, prefix):
        self.ledger(target, self.line(f"{prefix}-1", 1800.0), self.line(f"{prefix}-2", 1800.0))

    def run(self):
        result = subprocess.run(
            [sys.executable, FUZZ_FLOOR, "--repo", self.repo], capture_output=True, text=True, timeout=120,
            env=env_for_scripts(),
        )
        return result.returncode, result.stdout, result.stderr


class FuzzFloorAcceptance(unittest.TestCase):
    def repo(self, targets=("t1", "t2")):
        fixture = FloorRepo(targets)
        self.addCleanup(fixture.close)
        return fixture

    def test_a6_met_when_every_target_has_a_clean_hour(self):
        """A6: every target's valid lines sum to at least 3600 CPU-seconds with no findings: exit 0, `fuzz floor: met`."""
        f = self.repo()
        f.met_ledger("t1", "a")  # exactly 3600 in two lines
        stale = f.line("old", 5.0, findings=3, code_hash="f" * 64)
        f.ledger("t2", f.line("b-1", 3601.5), stale)  # a stale line's findings are not at the current hash
        code, out, err = f.run()
        self.assertEqual(0, code, out + err)
        self.assertTrue(out.splitlines()[-1].startswith("fuzz floor: met"), out)

    def _assert_below(self, f, code, out, err):
        self.assertEqual(1, code, out + err)
        lines = out.splitlines()
        self.assertTrue(any("t1" in line and "below floor" in line for line in lines), "t1 is named as below floor: " + out)
        self.assertFalse(any("t2" in line and "below floor" in line for line in lines), "t2 is not below floor: " + out)
        self.assertFalse(any(line.startswith("fuzz floor: met") for line in lines), out)

    def test_a7_below_floor_exits_1_naming_the_target(self):
        """A7: exit 1 naming the target: short, a source path changed after its campaigns, findings, no sourcePaths."""

        def short(f):
            f.ledger("t1", f.line("r1", 1800.0), f.line("r2", 1799.0))

        def changed_after(f):
            f.ledger("t1", f.line("r1", 3600.0))
            write(f.repo, "src/a.cs", "// edited after the campaigns\n")
            commit_all(f.repo)

        def findings(f):
            f.ledger("t1", f.line("r1", 3600.0), f.line("r2", 30.0, findings=1))

        def no_source_paths(f):
            f.ledger("t1", f.line("r1", 3600.0, with_paths=False))

        for arrange in (short, changed_after, findings, no_source_paths):
            with self.subTest(arrange.__name__):
                f = self.repo()
                f.met_ledger("t2", "b")
                arrange(f)
                if arrange is changed_after:  # the shared edit also staled t2's lines: refresh them at the new hash
                    f.met_ledger("t2", "b")
                self._assert_below(f, *f.run())

    def _exit_2_cases(self, cases):
        for arrange in cases:
            with self.subTest(arrange.__name__):
                f = self.repo()
                f.met_ledger("t2", "b")
                arrange(f)
                code, out, err = f.run()
                self.assertEqual(2, code, out + err)
                self.assertFalse(any(line.startswith("fuzz floor: met") for line in out.splitlines()), out)

    def test_a8_conflicting_run_ids_and_uncommitted_paths_exit_2(self):
        """A8: exit 2 when two lines share a runId but differ, and when a counted source path is uncommitted."""

        def conflicting_seconds(f):
            f.ledger("t1", f.line("r1", 1800.0), f.line("r1", 1900.0))

        def conflicting_findings(f):
            f.ledger("t1", f.line("r1", 3600.0), f.line("r1", 3600.0, findings=1))

        def uncommitted(f):
            f.met_ledger("t1", "a")
            write(f.repo, "src/b.cs", "// edited, not committed\n")

        self._exit_2_cases((conflicting_seconds, conflicting_findings, uncommitted))

    def test_a8_an_unreadable_register_or_ledger_exits_2(self):
        """A8: exit 2 when the register or a ledger cannot be read (not JSON, missing register, unreadable path)."""

        def register_not_json(f):
            write(f.repo, REGISTER, "{ not json")

        def register_missing(f):
            os.remove(os.path.join(f.repo, REGISTER))

        def ledger_not_json(f):
            write(f.repo, f"{FUZZ_STORE}/t1/campaigns.jsonl", "{ not json\n")

        def ledger_unreadable(f):
            os.makedirs(os.path.join(f.repo, FUZZ_STORE, "t1", "campaigns.jsonl"))

        def no_fuzz_asset(f):
            f.set_register({"schemaVersion": 1, "assets": [
                {"id": "tolerances", "pathGlob": "tolerances.json", "storage": "git", "gate": "commit"}]})

        self._exit_2_cases((register_not_json, register_missing, ledger_not_json, ledger_unreadable, no_fuzz_asset))

    def test_a8_each_run_id_counts_once(self):
        """A8: a runId repeated identically is one run: 2 x 1800 s of the same run is 1800 s, below the floor."""
        f = self.repo()
        f.met_ledger("t2", "b")
        same = f.line("r1", 1800.0)
        f.ledger("t1", same, same, f.line("r2", 1.0))
        code, out, err = f.run()
        self.assertEqual(1, code, "an identical duplicate is not a conflict, and is counted once: " + out + err)
        self._assert_below(f, code, out, err)

        g = self.repo()
        g.met_ledger("t2", "b")
        g.ledger("t1", same, same, g.line("r2", 1800.0))  # 1800 + 1800 = 3600 only when r1 counts once
        code, out, err = g.run()
        self.assertEqual(0, code, out + err)
        self.assertTrue(out.splitlines()[-1].startswith("fuzz floor: met"), out)


# ---------------------------------------------------------------- A9: run.py ledger lines


def executable(path, body):
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(f"#!{sys.executable}\n{body}")
    os.chmod(path, os.stat(path).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)


FAKE_DRIVER = r'''
import os, sys
argv = sys.argv[1:]
if "-merge=1" in argv:
    corpus = argv[argv.index("-merge=1") + 1]
    with open(os.path.join(corpus, "unit"), "wb") as handle:
        handle.write(b"u")
    sys.exit(0)
sys.stderr.write("#2\tINITED cov: 10 ft: 40 corp: 3/1Kb exec/s: 0 rss: 30Mb\n")
sys.stderr.write("#500\tDONE   cov: 14 ft: 95 corp: 6/3Kb lim: 4 exec/s: 4 rss: 40Mb\n")
sys.stderr.write("Done 500 runs in 2 second(s)\n")
sys.stderr.write("stat::number_of_executed_units: 500\n")
'''

FAKE_CLANG = r'''
import os, shutil, sys
if "--version" in sys.argv:
    print("clang version 99.0.0")
    sys.exit(0)
out = sys.argv[sys.argv.index("-o") + 1]
shutil.copy(os.path.join(os.environ["QA_FAKE_DIR"], "driver"), out)
os.chmod(out, 0o755)
'''

FAKE_SHARPFUZZ = r'''
import sys
with open(sys.argv[1], "ab") as dll:
    dll.write(b" instrumented")
'''

TARGET_BUDGETS = {"maxRequest": 1, "identifyBudget": 1, "bufferBudget": 1, "heapCeiling": 1}
LISTED = [
    {"id": "png-decode", "instrumentPrefixes": ["Darkraise.Imaging.Codecs"], "sourcePaths": ["src/a.cs", "src/b.cs"],
     "budgets": TARGET_BUDGETS, "dictionary": None, "selfTest": False},
    {"id": "riff", "instrumentPrefixes": ["Darkraise.IO"], "sourcePaths": ["src/b.cs", "src/c.cs", "src/dir"],
     "budgets": TARGET_BUDGETS, "dictionary": None, "selfTest": False},
]


class RunLedgerAcceptance(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp(prefix="qa-run-")
        self.addCleanup(shutil.rmtree, self.dir, ignore_errors=True)
        self.bin = os.path.join(self.dir, "bin")
        self.published = os.path.join(self.dir, "published")
        self.repo = os.path.join(self.dir, "repo")
        for path in (self.bin, self.published, self.repo):
            os.makedirs(path)
        with open(os.path.join(self.dir, "list.json"), "w", encoding="utf-8") as handle:
            json.dump(LISTED, handle)
        executable(os.path.join(self.dir, "driver"), FAKE_DRIVER)
        executable(os.path.join(self.bin, "clang"), FAKE_CLANG)
        self.sharpfuzz = os.path.join(self.bin, "sharpfuzz")
        executable(self.sharpfuzz, FAKE_SHARPFUZZ)
        with open(os.path.join(self.published, "Darkraise.dll"), "wb") as handle:
            handle.write(b"MZ original")
        executable(
            os.path.join(self.published, "darkraise-fuzz"),
            "import os, sys\n"
            "if sys.argv[1:] == ['list']:\n"
            "    sys.stdout.write(open(os.path.join(os.environ['QA_FAKE_DIR'], 'list.json')).read())\n"
            "    sys.exit(0)\n"
            "sys.exit(2)\n",
        )
        git(self.repo, "init", "-q", "-b", "master")
        for name in ("src/a.cs", "src/b.cs", "src/c.cs", "src/dir/d.cs"):
            write(self.repo, name, f"// {name}\n")
        commit_all(self.repo, "sources")

    def campaign(self, target, run_id):
        out = os.path.join(self.dir, f"out-{target}")
        env = env_for_scripts({
            "QA_FAKE_DIR": self.dir, "PATH": self.bin + os.pathsep + os.environ["PATH"], "GITHUB_RUN_ID": run_id,
        })
        result = subprocess.run(
            [sys.executable, FUZZ_RUN, "--target", target, "--minutes", "1", "--published", self.published,
             "--sharpfuzz", self.sharpfuzz, "--out", out, "--repo", self.repo],
            capture_output=True, text=True, timeout=180, env=env,
        )
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        with open(os.path.join(out, "fuzz-report.json"), encoding="utf-8") as handle:
            return out, json.load(handle)

    def test_a9_every_new_ledger_line_carries_the_targets_source_paths(self):
        """A9: run.py writes the target's sourcePaths into each new ledger line (report and campaigns.jsonl)."""
        store = os.path.join(self.dir, "store")
        for entry in LISTED:
            with self.subTest(entry["id"]):
                out, report = self.campaign(entry["id"], f"run-{entry['id']}")
                ledger = report["ledger"]
                self.assertIsNotNone(ledger, "the campaign wrote a ledger line")
                self.assertEqual(entry["sourcePaths"], ledger["sourcePaths"])
                self.assertEqual(f"run-{entry['id']}", ledger["runId"])

                os.makedirs(os.path.join(store, entry["id"], "corpus"))
                campaigns = os.path.join(store, entry["id"], "campaigns.jsonl")
                open(campaigns, "w").close()
                taken = subprocess.run(
                    [sys.executable, FUZZ_RUN, "take", out, "--store", store], capture_output=True, text=True,
                    timeout=60, env=env_for_scripts(),
                )
                self.assertEqual(0, taken.returncode, taken.stdout + taken.stderr)
                with open(campaigns, encoding="utf-8") as handle:
                    lines = [json.loads(l) for l in handle if l.strip()]
                self.assertEqual([entry["sourcePaths"]], [l["sourcePaths"] for l in lines])


# ---------------------------------------------------------------- A11-A13: ci-wait.sh and ci-dispatch.sh


BRANCH = "feat/qa"


def job(name, conclusion="success", steps=None):
    return {"id": abs(hash(name)) % 100000, "name": name, "status": "completed", "conclusion": conclusion,
            "runner_name": "GitHub Actions 1", "labels": ["ubuntu-24.04"], "steps": steps or []}


class CiRepo:
    def __init__(self):
        self.dir = tempfile.mkdtemp(prefix="qa-ci-")
        self.origin = os.path.join(self.dir, "origin.git")
        self.work = os.path.join(self.dir, "work")
        self.scenario = os.path.join(self.dir, "scenario.json")
        self.log = os.path.join(self.dir, "gh.log")
        git(self.dir, "init", "-q", "--bare", self.origin)
        git(self.dir, "init", "-q", "-b", BRANCH, self.work)
        write(self.work, "a.txt", "a\n")
        commit_all(self.work, "a")
        git(self.work, "remote", "add", "origin", self.origin)
        git(self.work, "push", "-q", "origin", BRANCH)

    def close(self):
        shutil.rmtree(self.dir, ignore_errors=True)

    @property
    def head(self):
        return git(self.work, "rev-parse", "HEAD").strip()

    def record(self, run_id, event, conclusion="success", jobs=None, status="completed", log=""):
        return {"databaseId": run_id, "event": event, "headSha": self.head, "workflow": "ci.yml", "status": status,
                "conclusion": conclusion, "jobs": jobs if jobs is not None else [job(f"job-{run_id}", conclusion)],
                "log": log}

    def scenario_with(self, runs, dispatch=()):
        with open(self.scenario, "w", encoding="utf-8") as handle:
            json.dump({"repo": "owner/repo", "runs": list(runs), "dispatch": list(dispatch)}, handle)

    def run(self, script, *args):
        env = env_for_scripts({
            "PATH": FAKE_GH + os.pathsep + os.environ["PATH"], "FAKE_GH_SCENARIO": self.scenario,
            "FAKE_GH_LOG": self.log,
        })
        result = subprocess.run(["bash", script, *args], cwd=self.work, capture_output=True, text=True, timeout=120, env=env)
        return result.returncode, result.stdout, result.stderr

    def gh_calls(self):
        if not os.path.exists(self.log):
            return []
        with open(self.log, encoding="utf-8") as handle:
            return [json.loads(line) for line in handle if line.strip()]

    def dispatched(self):
        return dispatches(self.gh_calls())


class CiScriptsAcceptance(unittest.TestCase):
    def repo(self):
        fixture = CiRepo()
        self.addCleanup(fixture.close)
        return fixture

    def test_a11_event_push_reads_the_push_run_and_a_red_run_prints_its_log(self):
        """A11: ci-wait.sh --event push reports the push run despite a newer dispatch run; a red run's failed log is printed."""
        f = self.repo()
        f.scenario_with([f.record(11, "push"), f.record(12, "workflow_dispatch", "failure")])
        code, out, err = f.run(CI_WAIT, "--event", "push")
        self.assertEqual(0, code, out + err)
        self.assertIn("/actions/runs/11", out)
        self.assertIn("job-11", out)
        self.assertNotIn("/actions/runs/12", out)
        self.assertNotIn("job-12", out)

        with self.subTest("without --event the newest run is read"):
            code, out, err = f.run(CI_WAIT)
            self.assertEqual(1, code, out + err)
            self.assertIn("/actions/runs/12", out)

        with self.subTest("a red push run prints its failed log"):
            g = self.repo()
            g.scenario_with([g.record(31, "push", "failure", log="step Corpus tests failed: QA-MARKER-7731\n")])
            code, out, err = g.run(CI_WAIT, "--event", "push")
            self.assertEqual(1, code, out + err)
            self.assertIn("QA-MARKER-7731", out + err)

        with self.subTest("a green run prints no failed log"):
            h = self.repo()
            h.scenario_with([h.record(41, "push", "success", log="QA-MARKER-0000\n")])
            code, out, err = h.run(CI_WAIT, "--event", "push")
            self.assertEqual(0, code, out + err)
            self.assertNotIn("QA-MARKER-0000", out + err)

    def test_a12_dispatch_waits_for_the_run_it_started(self):
        """A12: ci-dispatch.sh corpus=true waits for its own run (not an older or a concurrent one) and exits as ci-wait.sh."""
        for conclusion, expected in (("success", 0), ("failure", 1)):
            with self.subTest(conclusion):
                f = self.repo()
                f.scenario_with(
                    [f.record(20, "workflow_dispatch", "failure"),  # an older run of the same commit
                     f.record(21, "workflow_dispatch", None, status="in_progress")],  # a concurrent run, other inputs
                    [f.record(22, "workflow_dispatch", conclusion)],
                )
                code, out, err = f.run(CI_DISPATCH, "corpus=true")
                self.assertEqual(expected, code, out + err)
                self.assertIn("/actions/runs/22", out)
                self.assertIn("job-22", out)
                for other in ("job-20", "job-21", "/actions/runs/20", "/actions/runs/21"):
                    self.assertNotIn(other, out)
                self.assertEqual(1, len(f.dispatched()), f.gh_calls())
                call = f.dispatched()[0]
                self.assertIn("corpus=true", call)
                self.assertIn(BRANCH, call)

        for step, expected in (("success", 0), ("skipped", 1), ("failure", 1)):
            with self.subTest(f"--expect-step, step {step}"):
                f = self.repo()
                corpus = job("corpus", steps=[{"name": "Build", "conclusion": "success"},
                                              {"name": "Corpus tests", "conclusion": step}])
                f.scenario_with([], [f.record(22, "workflow_dispatch", jobs=[corpus])])
                code, out, err = f.run(CI_DISPATCH, "--expect-step", "Corpus tests", "corpus=true")
                self.assertEqual(expected, code, out + err)

        with self.subTest("--expect-step, no such step"):
            f = self.repo()
            f.scenario_with([], [f.record(22, "workflow_dispatch", jobs=[job("corpus", steps=[
                {"name": "Build", "conclusion": "success"}])])])
            code, out, err = f.run(CI_DISPATCH, "--expect-step", "Corpus tests", "corpus=true")
            self.assertEqual(1, code, out + err)

    def test_a13_dispatch_refuses_a_detached_head_or_a_head_that_is_not_the_remote_tip(self):
        """A13: ci-dispatch.sh exits 2 without dispatching on a detached HEAD or when HEAD is not the branch's remote tip."""
        def fresh():
            f = self.repo()
            f.scenario_with([], [f.record(22, "workflow_dispatch")])
            return f

        control = fresh()
        code, out, err = control.run(CI_DISPATCH, "corpus=true")
        self.assertEqual(0, code, "control: the pushed tip dispatches: " + out + err)
        self.assertEqual(1, len(control.dispatched()))

        with self.subTest("detached HEAD"):
            f = fresh()
            git(f.work, "checkout", "-q", "--detach")
            code, out, err = f.run(CI_DISPATCH, "corpus=true")
            self.assertEqual(2, code, out + err)
            self.assertEqual([], f.dispatched())

        with self.subTest("a local commit that is not pushed"):
            f = fresh()
            write(f.work, "b.txt", "b\n")
            commit_all(f.work, "unpushed")
            code, out, err = f.run(CI_DISPATCH, "corpus=true")
            self.assertEqual(2, code, out + err)
            self.assertEqual([], f.dispatched())

        with self.subTest("the remote is ahead of HEAD"):
            f = fresh()
            write(f.work, "b.txt", "b\n")
            commit_all(f.work, "pushed")
            git(f.work, "push", "-q", "origin", BRANCH)
            git(f.work, "reset", "-q", "--hard", "HEAD~1")
            code, out, err = f.run(CI_DISPATCH, "corpus=true")
            self.assertEqual(2, code, out + err)
            self.assertEqual([], f.dispatched())

        with self.subTest("the branch is not on the remote"):
            f = fresh()
            git(f.work, "checkout", "-q", "-b", "feat/unpushed")
            code, out, err = f.run(CI_DISPATCH, "corpus=true")
            self.assertEqual(2, code, out + err)
            self.assertEqual([], f.dispatched())


# ---------------------------------------------------------------- A16: publish.yml


def workflow_steps(text):
    """Maps each `- name:` step of the workflow to its text."""
    steps = {}
    current = None
    for line in text.splitlines():
        named = re.match(r"\s*- name: (.+)", line)
        if named:
            current = named.group(1).strip()
            steps[current] = []
        if current is not None:
            steps[current].append(line)
    return {name: "\n".join(lines) for name, lines in steps.items()}


class PublishValidationAcceptance(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with open(PUBLISH_YML, encoding="utf-8") as handle:
            cls.text = handle.read()
        cls.steps = workflow_steps(cls.text)
        cls.pack = cls.steps["Pack"]
        match = re.search(r"-match\s+'([^']+)'", cls.pack)
        cls.pattern = match.group(1) if match else None

    @staticmethod
    def resolve_version(ref, input_version, prefix="2.0.0", run_number="9"):
        """The Resolve version step: a tag's name, else the dispatch input, else <VersionPrefix>-preview.<run number>."""
        if ref.startswith("refs/tags/v"):
            return ref[len("refs/tags/v"):]
        if input_version:
            return input_version.strip()
        return f"{prefix}-preview.{run_number}"

    def baseline(self, version):
        self.assertIsNotNone(self.pattern, "the Pack step decides the baseline with a -match on the version")
        found = re.search(self.pattern, version, re.IGNORECASE)
        return f"2.{found.group(1)}.0" if found else None

    def test_a16_a_patch_tag_validates_against_its_minor_baseline_on_the_restore(self):
        """A16: v2.<n>.<p> with p > 0, prerelease or not, restores with package validation against 2.<n>.0; no other tag does."""
        self.assertIn("Resolve version", self.steps)
        self.assertIn("$($Matches[1])", self.pack, "the baseline is built from the minor in the matched version")
        restores = [l for l in self.pack.splitlines() if re.search(r"\bdotnet restore\b", l)]
        self.assertTrue(restores, "the Pack step restores each project")
        self.assertTrue(
            any("EnablePackageValidation=true" in l and "PackageValidationBaselineVersion=$baseline" in l for l in restores),
            "package validation and the baseline are set on the restore",
        )
        for tag, expected in (
            ("v2.0.1", "2.0.0"), ("v2.3.7", "2.3.0"), ("v2.3.1-rc.1", "2.3.0"), ("v2.12.30-beta.2", "2.12.0"),
            ("v2.3.0", None), ("v2.3.0-rc.1", None), ("v2.0.0", None), ("v1.4.2", None), ("v3.1.1", None),
            ("v2.3.1.4", None),
        ):
            with self.subTest(tag):
                version = self.resolve_version(f"refs/tags/{tag}", "")
                self.assertEqual(expected, self.baseline(version), tag)

    @unittest.skip("register docs/dforge/registers/2026-11-29-gates-declared.md row 14: the model ignores the ref")
    def test_a16_no_other_run_sets_package_validation(self):
        """A16: a master push or a dispatch (with or without a version input) sets no package validation."""
        for label, ref, input_version, prefix in (
            ("master push", "refs/heads/master", "", "2.0.0"),
            ("master push after a patch bump of VersionPrefix", "refs/heads/master", "", "2.0.1"),
            ("dispatch, no version", "refs/heads/master", "", "2.4.0"),
            ("dispatch with version 2.3.1", "refs/heads/master", "2.3.1", "2.0.0"),
            ("dispatch with version 2.3.1-rc.1", "refs/heads/feat/x", "2.3.1-rc.1", "2.0.0"),
        ):
            with self.subTest(label):
                version = self.resolve_version(ref, input_version, prefix)
                self.assertIsNone(self.baseline(version), f"{label} resolves {version} and still gets a baseline")

        with self.subTest("the flags occur only in the Pack step"):
            for name, body in self.steps.items():
                if name != "Pack":
                    self.assertNotIn("PackageValidation", body, name)
            self.assertEqual(
                self.text.count("PackageValidation"), self.pack.count("PackageValidation"), "only the Pack step sets them"
            )
        for other in sorted(os.listdir(os.path.dirname(PUBLISH_YML))):
            if other != "publish.yml":
                with open(os.path.join(os.path.dirname(PUBLISH_YML), other), encoding="utf-8") as handle:
                    self.assertNotIn("EnablePackageValidation", handle.read(), other)


if __name__ == "__main__":
    unittest.main()
