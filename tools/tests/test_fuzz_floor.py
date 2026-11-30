import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "gates", "fuzz_floor.py")
RUN = os.path.join(ROOT, "tools", "fuzz", "run.py")
REGISTER = os.path.join("tests", "assets", "verification", "register.json")
STORE = os.path.join("tests", "assets", "verification", "fuzz")
SOURCES = ["a.cs", "b.cs"]
GIT_ENV = {
    "GIT_CONFIG_GLOBAL": os.devnull,
    "GIT_CONFIG_NOSYSTEM": "1",
    "GIT_AUTHOR_NAME": "gates",
    "GIT_AUTHOR_EMAIL": "gates@example.invalid",
    "GIT_COMMITTER_NAME": "gates",
    "GIT_COMMITTER_EMAIL": "gates@example.invalid",
}


def load_run():
    spec = importlib.util.spec_from_file_location("fuzz_run_for_floor", RUN)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class FloorFixture:
    def __init__(self, targets=("t1",)):
        self.repo = tempfile.mkdtemp(prefix="fuzz-floor-")
        self.targets = list(targets)
        self.write(REGISTER, json.dumps({"schemaVersion": 1, "assets": [
            {"id": "tolerances", "pathGlob": "tolerances.json", "storage": "git", "gate": "commit"},
            *({"id": f"fuzz.{t}", "pathGlob": f"fuzz/{t}/**", "storage": "git", "gate": "commit"} for t in self.targets),
        ]}))
        for name in SOURCES:
            self.write(name, f"// {name}\n")
        self.git("init", "-q")
        self.commit()

    def close(self):
        shutil.rmtree(self.repo, ignore_errors=True)

    def git(self, *args):
        return subprocess.run(["git", "-C", self.repo, *args], check=True, capture_output=True, text=True, timeout=60,
                              env={**os.environ, **GIT_ENV}).stdout

    def commit(self):
        self.git("add", "-A")
        self.git("commit", "-q", "--allow-empty", "-m", "fixture")

    def write(self, relative, text):
        path = os.path.join(self.repo, relative)
        os.makedirs(os.path.dirname(path) or self.repo, exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(text)

    def code_hash(self, paths=SOURCES):
        with mock.patch.dict(os.environ, GIT_ENV):
            return load_run().code_hash(self.repo, paths)

    def line(self, run_id, cpu_seconds, findings=0, source_paths=SOURCES, code_hash=None):
        line = {"runId": run_id, "commit": "0" * 40, "codeHash": code_hash or self.code_hash(),
                "startedAt": "2026-11-29T00:00:00Z", "seconds": cpu_seconds, "workers": 1,
                "cpuSeconds": cpu_seconds, "execs": 10, "featuresFinal": 5, "findings": findings, "host": "cpu"}
        if source_paths is not None:
            line["sourcePaths"] = list(source_paths)
        return line

    def ledger(self, target, *lines, raw=None):
        text = "".join(json.dumps(line) + "\n" for line in lines) + (raw or "")
        self.write(os.path.join(STORE, target, "campaigns.jsonl"), text)

    def run(self):
        result = subprocess.run([sys.executable, SCRIPT, "--repo", self.repo], capture_output=True, text=True,
                                timeout=120, env={**os.environ, **GIT_ENV})
        return result.returncode, result.stdout.splitlines(), result.stderr


class FuzzFloorTests(unittest.TestCase):
    def fixture(self, targets=("t1",)):
        fixture = FloorFixture(targets)
        self.addCleanup(fixture.close)
        return fixture

    def test_met_when_every_target_has_an_hour(self):
        f = self.fixture(("t1", "t2"))
        f.ledger("t1", f.line("r1", 1800.0), f.line("r2", 1800.5))
        f.ledger("t2", f.line("r3", 1800.0), f.line("r4", 1800.5))
        code, out, err = f.run()
        self.assertEqual(0, code, err)
        hash7 = f.code_hash()[:7]
        self.assertEqual([f"t1: 3600.5 s at {hash7}", f"t2: 3600.5 s at {hash7}", "fuzz floor: met (2 targets)"], out)

    def test_below_floor_reasons(self):
        def short(f):
            f.ledger("t1", f.line("r1", 3599.9))

        def edited(f):
            f.ledger("t1", f.line("r1", 3600.0))
            f.write("a.cs", "// changed\n")
            f.commit()

        def found(f):
            f.ledger("t1", f.line("r1", 3600.0), f.line("r2", 10.0, findings=1))

        def unlisted(f):
            f.ledger("t1", f.line("r1", 3600.0, source_paths=None))

        def deleted(f):
            f.ledger("t1", f.line("r1", 3600.0))
            os.remove(os.path.join(f.repo, "a.cs"))
            f.commit()

        cases = [
            (short, ["t1: below floor — 3599 s of 3600"]),
            (edited, ["t1: below floor — no valid ledger line"]),
            (found, ["t1: below floor — findings at the current hash"]),
            (unlisted, ["t1: below floor — no valid ledger line"]),
            (deleted, ["t1: a.cs missing at HEAD (line r1 not counted)", "t1: below floor — no valid ledger line"]),
        ]
        for arrange, expected in cases:
            with self.subTest(arrange.__name__):
                f = self.fixture()
                arrange(f)
                code, out, err = f.run()
                self.assertEqual(1, code, err)
                self.assertEqual(expected, out)

    def test_harness_errors_exit_2(self):
        def conflict(f):
            f.ledger("t1", f.line("r1", 1800.0), f.line("r1", 1900.0))

        def uncommitted(f):
            f.ledger("t1", f.line("r1", 3600.0))
            f.write("b.cs", "// edited, not committed\n")

        def no_fuzz_asset(f):
            f.write(REGISTER, json.dumps({"schemaVersion": 1, "assets": [{"id": "tolerances"}]}))

        def register_not_json(f):
            f.write(REGISTER, "{not json")

        def ledger_not_json(f):
            f.ledger("t1", f.line("r1", 3600.0), raw="{not json\n")

        cases = [
            (conflict, "runId r1"),
            (uncommitted, "b.cs"),
            (no_fuzz_asset, "no fuzz. asset"),
            (register_not_json, "register.json"),
            (ledger_not_json, "campaigns.jsonl"),
        ]
        for arrange, reason in cases:
            with self.subTest(arrange.__name__):
                f = self.fixture()
                arrange(f)
                code, out, err = f.run()
                self.assertEqual(2, code, out)
                self.assertIn(reason, err)
                self.assertTrue(err.startswith("fuzz_floor: "), err)

    def test_a_run_id_counts_once(self):
        f = self.fixture()
        line = f.line("r1", 1800.0)
        f.ledger("t1", line, line)
        code, out, err = f.run()
        self.assertEqual(1, code, err)
        self.assertEqual(["t1: below floor — 1800 s of 3600"], out)


if __name__ == "__main__":
    unittest.main()
