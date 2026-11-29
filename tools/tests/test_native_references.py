import os
import re
import subprocess
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
IMPORT = re.compile(r"\b(?:DllImport|LibraryImport)\s*\(((?:[^()]|\([^()]*\))*)\)")
LITERAL = re.compile(r'"libpng', re.IGNORECASE)


def tracked(*patterns):
    result = subprocess.run(
        ["git", "ls-files", "-z", "--", *patterns], cwd=ROOT, capture_output=True, timeout=60, check=True
    )
    return [path for path in result.stdout.decode("utf-8").split("\0") if path]


def read(path):
    with open(os.path.join(ROOT, path), encoding="utf-8", errors="replace") as f:
        return f.read()


def offenders(path, text):
    """Each native import naming png, and each "libpng literal outside tests/ or in a file that imports."""

    def line(offset):
        return f"{path}:{text.count(chr(10), 0, offset) + 1}"

    imports = list(IMPORT.finditer(text))
    found = [line(match.start()) for match in imports if "png" in match.group(1).lower()]
    if not path.startswith("tests/") or imports:
        for match in LITERAL.finditer(text):
            if not any(i.start() <= match.start() < i.end() for i in imports):
                found.append(line(match.start()))
    return found


class NativeReferenceTests(unittest.TestCase):
    def test_no_project_names_libpng(self):
        projects = tracked("*.csproj", "*.props", "*.targets")
        sources = tracked("*.cs")
        self.assertTrue(projects, "no project files found")
        self.assertTrue(sources, "no C# sources found")

        found = [path for path in projects if "libpng" in read(path).lower()]
        for path in sources:
            found += offenders(path, read(path))
        self.assertEqual(found, [], "native PNG references: " + ", ".join(found))

    def test_offenders(self):
        cases = [
            ("src/A.cs", 'using System;\n\n[DllImport(\n    "libpng16")]\nstatic extern void F();\n', ["src/A.cs:3"]),
            ("src/B.cs", 'class B {\n    var n = "libpng";\n}\n', ["src/B.cs:2"]),
            ("tests/C.cs", 'class C {\n    var n = "libpng";\n}\n', []),
            ("tests/D.cs", '[DllImport("kernel32")]\nstatic extern void G();\n\nclass D {\n    var n = "libpng";\n}\n',
             ["tests/D.cs:5"]),
            ("src/E.cs", '[DllImport(nameof(Lib), EntryPoint = "png_read")]\nstatic extern void H();\n', ["src/E.cs:1"]),
        ]
        for path, text, expected in cases:
            with self.subTest(path=path):
                self.assertEqual(offenders(path, text), expected)


if __name__ == "__main__":
    unittest.main()
