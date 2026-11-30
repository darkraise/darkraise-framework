import os
import re
import subprocess
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
IMPORT = re.compile(r"DllImport|LibraryImport")


def tracked(*patterns):
    result = subprocess.run(
        ["git", "ls-files", "-z", "--", *patterns], cwd=ROOT, capture_output=True, timeout=60, check=True
    )
    return [path for path in result.stdout.decode("utf-8").split("\0") if path]


def read(path):
    with open(os.path.join(ROOT, path), encoding="utf-8", errors="replace") as f:
        return f.read()


class NativeReferenceTests(unittest.TestCase):
    def test_no_project_names_libpng(self):
        projects = tracked("*.csproj", "*.props", "*.targets")
        sources = tracked("*.cs")
        self.assertTrue(projects, "no project files found")
        self.assertTrue(sources, "no C# sources found")

        offenders = [path for path in projects if "libpng" in read(path).lower()]
        for path in sources:
            for number, line in enumerate(read(path).splitlines(), start=1):
                if IMPORT.search(line) and "png" in line.lower():
                    offenders.append(f"{path}:{number}")
        self.assertEqual(offenders, [], "native PNG references: " + ", ".join(offenders))


if __name__ == "__main__":
    unittest.main()
