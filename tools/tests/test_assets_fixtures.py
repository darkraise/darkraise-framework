import os
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "assets", "fixtures.py")


def run(*args):
    return subprocess.run([sys.executable, SCRIPT, *args], capture_output=True, text=True, timeout=120)


class AssetFixturesTests(unittest.TestCase):
    def test_the_committed_fixtures_are_the_ones_the_script_makes(self):
        result = run("--check")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)

    def test_check_names_a_fixture_that_differs_and_one_that_is_missing(self):
        work = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, work)
        self.assertEqual(0, run("--out", work).returncode)
        self.assertEqual(0, run("--check", "--out", work).returncode)

        with open(os.path.join(work, "wav", "tone.wav"), "r+b") as handle:
            handle.seek(60)
            handle.write(b"\x7f")
        os.remove(os.path.join(work, "wavefront", "cube.mtl"))

        result = run("--check", "--out", work)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["differs: wav/tone.wav", "missing: wavefront/cube.mtl"], sorted(result.stdout.splitlines()))


if __name__ == "__main__":
    unittest.main()
