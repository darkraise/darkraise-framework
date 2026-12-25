import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(TOOLS, "ci-list-uids.py")


class CiListUidsTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)

    def listing(self, name, uids):
        path = os.path.join(self.dir, name)
        tests = [{"uid": uid, "displayName": uid.rsplit(".", 1)[-1]} for uid in uids]
        with open(path, "w", encoding="utf-8") as handle:
            json.dump({"schemaVersion": 1, "tests": tests}, handle)
        return path

    def run_script(self, *args):
        return subprocess.run([sys.executable, SCRIPT, *args], capture_output=True, text=True, timeout=60)

    def test_equal_and_different_uid_lists(self):
        uids = [f"N.C.T{i}" for i in range(6)]
        jit = self.listing("jit.json", uids)
        native = self.listing("native.json", uids)
        changed = self.listing("changed.json", uids[:3] + ["N.C.Other"] + uids[4:])
        shorter = self.listing("shorter.json", uids[:5])

        same = self.run_script(jit, native)
        self.assertEqual(0, same.returncode, same.stdout + same.stderr)

        differs = self.run_script(jit, changed)
        self.assertEqual(1, differs.returncode)
        self.assertIn("uid 3 differs: N.C.T3 != N.C.Other", differs.stdout + differs.stderr)

        counts = self.run_script(jit, shorter)
        self.assertEqual(1, counts.returncode)
        self.assertIn("uid counts differ: 6 != 5", counts.stdout + counts.stderr)

        longer = self.run_script(shorter, native)
        self.assertEqual(1, longer.returncode)
        self.assertIn("uid counts differ: 5 != 6", longer.stdout + longer.stderr)

        missing = self.run_script(jit, os.path.join(self.dir, "missing.json"))
        self.assertEqual(1, missing.returncode)

    def test_a_listing_in_parts(self):
        uids = [f"N.C.T{i}" for i in range(6)]
        jit = self.listing("jit.json", uids)
        first = self.listing("first.json", [uids[0], uids[3], uids[4]])
        for name, rest, expected in (
            ("whole", [uids[1], uids[2], uids[5]], None),
            ("overlap", [uids[1], uids[2], uids[3], uids[5]], "uid N.C.T3 is in two parts"),
            ("gap", [uids[1], uids[5]], "uid 2 differs: N.C.T2 != N.C.T3"),
            ("end", [uids[1], uids[2]], "uid counts differ: 6 != 5"),
            ("more", [uids[1], uids[2], uids[5], "N.C.Other"], "uid counts differ: 6 != 7"),
            ("turned", [uids[2], uids[1], uids[5]], "uid 1 differs: N.C.T1 != N.C.T2"),
            ("empty", [], "uid 1 differs: N.C.T1 != N.C.T3"),
        ):
            with self.subTest(second=name):
                result = self.run_script(jit, first, self.listing("second.json", rest))
                self.assertEqual(0 if expected is None else 1, result.returncode, result.stdout + result.stderr)
                self.assertIn(expected or "6 uids agree", result.stdout)
        self.assertEqual(1, self.run_script(jit, first).returncode)
        self.assertEqual(1, self.run_script(jit, first, first).returncode)
        self.assertEqual(1, self.run_script(jit).returncode)


if __name__ == "__main__":
    unittest.main()
