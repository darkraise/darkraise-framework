import json
import os
import shutil
import sqlite3
import subprocess
import sys
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SCRIPT = os.path.join(ROOT, "tools", "data", "sqlite", "fixtures.py")


def run(*args):
    return subprocess.run([sys.executable, SCRIPT, *args], capture_output=True, text=True, timeout=300)


class SqliteFixturesTests(unittest.TestCase):
    """D15: fixtures.json says what Python reads from each committed fixture, and regenerating reads the same."""

    def test_the_committed_fixtures_read_as_fixtures_json_says(self):
        result = run("--check")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)

    def test_check_names_a_changed_fixture_a_missing_one_and_a_stale_entry(self):
        work = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, work)
        self.assertEqual(0, run("--out", work).returncode)

        connection = sqlite3.connect(os.path.join(work, "utf16le.db"), isolation_level=None)
        connection.execute("UPDATE t SET s = 'changed' WHERE id = 1")
        connection.close()
        os.remove(os.path.join(work, "empty.db"))
        path = os.path.join(work, "fixtures.json")
        with open(path, encoding="utf-8") as handle:
            document = json.load(handle)
        document["fixtures"]["freelist.db"]["freelistCount"] += 1
        with open(path, "w", encoding="utf-8") as handle:
            json.dump(document, handle)

        result = run("--check", "--out", work)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(
            [
                "committed file differs: freelist.db",
                "committed file differs: utf16le.db",
                "missing: empty.db",
                "regenerated differs: freelist.db",
            ],
            sorted(result.stdout.splitlines()),
        )


if __name__ == "__main__":
    unittest.main()
