import os
import subprocess
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FIXTURES = "tests/Darkraise.Tests/Data/Guards/AcceptanceFixtures/"


class AcceptanceAssemblyTests(unittest.TestCase):
    def test_no_acceptance_file_left_in_darkraise_tests(self):
        listed = subprocess.run(
            ["git", "ls-files", "tests/Darkraise.Tests"], cwd=ROOT, capture_output=True, text=True, check=True, timeout=60
        ).stdout.splitlines()
        left = [
            path
            for path in listed
            if path.endswith(".cs") and "acceptance" in os.path.basename(path).lower() and not path.startswith(FIXTURES)
        ]
        self.assertEqual([], left)


if __name__ == "__main__":
    unittest.main()
