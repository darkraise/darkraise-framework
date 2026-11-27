import json
import os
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


if __name__ == "__main__":
    unittest.main()
