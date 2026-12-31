import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

SCRIPT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "lfs-include.py")
PREFIX = "tests/assets/verification/"


def asset(asset_id, storage, gate, glob):
    return {"id": asset_id, "storage": storage, "gate": gate, "pathGlob": glob}


class LfsIncludeTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)

    def register(self, assets):
        path = os.path.join(self.dir, f"register-{len(os.listdir(self.dir))}.json")
        with open(path, "w", encoding="utf-8") as f:
            json.dump({"schemaVersion": 1, "assets": assets}, f)
        return path

    def run_script(self, *args):
        return subprocess.run([sys.executable, SCRIPT, *args], capture_output=True, text=True, timeout=60)

    def test_commit_gate_globs(self):
        register = self.register(
            [
                asset("git.one", "git", "commit", "g/*.png"),
                asset("lfs.a", "lfs", "commit", "a/**"),
                asset("lfs.b", "lfs", "nightly", "b/*.psd"),
                asset("lfs.c", "lfs", "commit", "c/*.dfp"),
            ]
        )
        result = self.run_script("--register", register, "--gate", "commit")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, f"{PREFIX}a/**,{PREFIX}c/*.dfp\n")

        result = self.run_script("--register", register, "--gate", "commit", "--gate", "nightly")
        self.assertEqual(result.stdout, f"{PREFIX}a/**,{PREFIX}b/*.psd,{PREFIX}c/*.dfp\n")

        result = self.run_script("--register", register, "--all")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, f"{PREFIX}a/**,{PREFIX}b/*.psd,{PREFIX}c/*.dfp\n")

        none = self.register([asset("git.one", "git", "commit", "g/*.png")])
        result = self.run_script("--register", none, "--gate", "commit")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, "\n")

        result = self.run_script("--register", register)
        self.assertEqual(result.returncode, 2, result.stdout + result.stderr)

    def test_all_takes_generated_assets_and_gate_does_not(self):
        # A generated corpus can commit LFS files beside what it rebuilds (metadata-raw's references/).
        register = self.register(
            [
                asset("lfs.a", "lfs", "nightly", "a/**"),
                asset("gen.r", "generated", "nightly", "r/**"),
                asset("git.one", "git", "nightly", "g/*.png"),
            ]
        )
        result = self.run_script("--register", register, "--all")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, f"{PREFIX}a/**,{PREFIX}r/**\n")

        result = self.run_script("--register", register, "--gate", "nightly")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, f"{PREFIX}a/**\n")

    def asset_register(self):
        return self.register(
            [
                asset("lfs.a", "lfs", "commit", "a/**"),
                asset("git.one", "git", "commit", "g/*.png"),
                asset("bench.x", "lfs", "milestone", "benchmark/x/**"),
            ]
        )

    def test_asset_selects_named_lfs_assets(self):
        register = self.asset_register()
        result = self.run_script("--register", register, "--asset", "bench.x", "--asset", "lfs.a")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, f"{PREFIX}a/**,{PREFIX}benchmark/x/**\n")

        result = self.run_script("--register", register, "--asset", "git.one")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, "\n")

    def test_unknown_asset_exits_two(self):
        result = self.run_script("--register", self.asset_register(), "--asset", "nope")
        self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
        self.assertEqual(result.stderr.strip(), "unknown asset nope")

    def test_asset_excludes_gate_and_all(self):
        register = self.asset_register()
        for other in (["--gate", "commit"], ["--all"]):
            with self.subTest(other[0]):
                result = self.run_script("--register", register, "--asset", "lfs.a", *other)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                self.assertIn("not allowed with argument", result.stderr)

    def test_real_register_selects_the_benchmark_by_asset_only(self):
        result = self.run_script("--asset", "benchmark.png")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, f"{PREFIX}benchmark/png/**\n")
        result = self.run_script("--gate", "commit")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertNotIn("benchmark/", result.stdout)

    def test_the_framework_jobs_fetch_every_corpus_the_framework_tests_read(self):
        root = os.path.dirname(os.path.dirname(SCRIPT))
        with open(os.path.join(root, PREFIX, "register.json"), encoding="utf-8") as f:
            stored = {item["id"] for item in json.load(f)["assets"] if item["storage"] == "lfs"}
        read_by_tests = set()
        for folder, _, files in os.walk(os.path.join(root, "tests", "Darkraise.Core.Tests")):
            if {"bin", "obj"} & set(os.path.relpath(folder, root).split(os.sep)):
                continue
            for name in files:
                if name.endswith(".cs"):
                    with open(os.path.join(folder, name), encoding="utf-8") as f:
                        found = re.findall(r'verification(?:/|", ")conformance(?:/|", ")([\w-]+)', f.read())
                    read_by_tests |= {f"conformance.{corpus}" for corpus in found}
        for workflow, jobs in (("portable-tests.yml", 3), ("ci.yml", 1)):
            with open(os.path.join(root, ".github", "workflows", workflow), encoding="utf-8") as f:
                fetched = re.findall(r"lfs-include\.py((?: --asset conformance\.[\w-]+){2,})", f.read())
            self.assertEqual(jobs, len(fetched), workflow)
            for assets in fetched:
                self.assertEqual(read_by_tests & stored, set(assets.split()[1::2]), workflow)


if __name__ == "__main__":
    unittest.main()
