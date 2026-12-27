import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "tools" / "ci-journal-outcomes.py"
HEADER = "darkraise-journal\t1\t2\ncase\tA\tFirst\ncase\tB\tSecond\n"
COMPLETE = HEADER + "start\tA\nend\tA\tPassed\t1\t\t\nend\tB\tSkipped\t0\toffline\t\n"


class JournalOutcomeTests(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.root = Path(scratch.name)

    def compare(self, first, second):
        paths = [self.root / name for name in ("core-tests.journal", "core-tests-aot.journal")]
        for path, data in zip(paths, (first, second)):
            if data is not None:
                path.write_bytes(data.encode("utf-8"))
        return subprocess.run(
            [sys.executable, SCRIPT, *paths], capture_output=True, text=True, timeout=30, env={**os.environ, "PYTHONUTF8": "1"}
        )

    def test_disordered_completion_escaped_fields_and_runtime_skips(self):
        first = COMPLETE.replace("\tA", "\tA\\t\\n\\r\\\\α")
        second = (HEADER + "start\tB\nend\tB\tSkipped\t12\t\\t\\n\\r\\\\\t\n"
                  "start\tA\nend\tA\tPassed\t1234\t\toutput\n").replace("\tA", "\tA\\t\\n\\r\\\\α")
        result = self.compare(first, second)
        self.assertEqual(0, result.returncode, result.stderr)

    def test_identical_counts_with_different_skips_do_not_match(self):
        second = HEADER + "start\tB\nend\tA\tSkipped\t0\t\t\nend\tB\tPassed\t4\t\t\n"
        result = self.compare(COMPLETE, second)
        self.assertEqual(1, result.returncode)
        self.assertIn("A", result.stderr)
        self.assertIn("Passed", result.stderr)
        self.assertIn("Skipped", result.stderr)

    def test_selection_must_match(self):
        result = self.compare(COMPLETE, COMPLETE.replace("\tB\t", "\tC\t"))
        self.assertEqual(1, result.returncode)
        self.assertIn("missing", result.stderr)

    def test_a_native_run_in_parts(self):
        first = "darkraise-journal\t1\t1\ncase\tA\tFirst\nstart\tA\nend\tA\tPassed\t1\t\t\n"
        second = "darkraise-journal\t1\t1\ncase\tB\tSecond\nend\tB\tSkipped\t0\toffline\t\n"
        for name, parts, expected in (
            ("whole", (first, second), None),
            ("overlap", (first, COMPLETE), "'A' is in"),
            ("gap", (first,), "'B' differs: JIT Skipped, NativeAOT missing"),
            ("outcome", (first.replace("Passed", "Failed"), second), "'A' differs: JIT Passed, NativeAOT Failed"),
            ("empty", (first, ""), "cannot compare"),
        ):
            with self.subTest(parts=name):
                paths = [self.root / f"{i}.journal" for i in range(len(parts) + 1)]
                for path, data in zip(paths, (COMPLETE, *parts)):
                    path.write_bytes(data.encode("utf-8"))
                result = subprocess.run([sys.executable, SCRIPT, *paths], capture_output=True, text=True, timeout=30)
                self.assertEqual(0 if expected is None else 1, result.returncode, result.stderr)
                self.assertIn(expected or "", result.stderr)

    def test_rejects_both_journals_being_identically_broken(self):
        for data in (
            None,
            "",
            COMPLETE.replace("\t1\t2\n", "\t1\t3\n"),
            COMPLETE.replace("case\tB", "case\tA"),
            COMPLETE.replace("start\tA\n", ""),
            COMPLETE.replace("start\tA\n", "start\tA\nstart\tA\n"),
            COMPLETE + "end\tA\tPassed\t1\t\t\n",
            COMPLETE + "start\tB\n",
            COMPLETE.replace("end\tB", "end\tC"),
            COMPLETE.replace("Passed", "Bogus"),
            COMPLETE.replace("Skipped", "NotRun"),
            COMPLETE.replace("offline", "bad\\q"),
            COMPLETE.replace("Passed\t1", "Passed\t-1"),
            COMPLETE[:-1],
            HEADER + "start\tA\n",
        ):
            with self.subTest(data=data):
                result = self.compare(data, data)
                self.assertEqual(1, result.returncode, result.stderr)
                self.assertNotIn("Traceback", result.stderr)


if __name__ == "__main__":
    unittest.main()
