import os
import unittest
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FUZZ_PROJECT = "tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj"
DRIVER = os.path.join(ROOT, "tools", "fuzz", "libfuzzer-dotnet.cc")
NOTICES = os.path.join(ROOT, "THIRD-PARTY-NOTICES.md")


def projects():
    found = {}
    for base in ("src", "tests"):
        for dirpath, dirnames, filenames in os.walk(os.path.join(ROOT, base)):
            dirnames[:] = [d for d in dirnames if d not in ("bin", "obj")]
            for name in filenames:
                if name.endswith(".csproj"):
                    path = os.path.join(dirpath, name)
                    found[os.path.relpath(path, ROOT).replace(os.sep, "/")] = ET.parse(path).getroot()
    return found


def package_references(project):
    return [element for element in project.iter() if element.tag.endswith("PackageReference")]


class DependencyTests(unittest.TestCase):
    def test_sharpfuzz_only_in_the_fuzz_project(self):
        found = projects()
        for clean in ("src/Darkraise/Darkraise.csproj", "tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj"):
            self.assertIn(clean, found)
            self.assertEqual([], [r.get("Include") for r in package_references(found[clean])], clean)

        holders = {
            path: [r for r in package_references(project) if (r.get("Include") or "").lower().startswith("sharpfuzz")]
            for path, project in found.items()
        }
        holders = {path: refs for path, refs in holders.items() if refs}
        self.assertEqual([FUZZ_PROJECT], sorted(holders))
        self.assertEqual(["2.3.0"], [r.get("Version") for r in holders[FUZZ_PROJECT]])

        with open(NOTICES, encoding="utf-8") as handle:
            notices = handle.read()
        self.assertIn("SharpFuzz", notices)
        self.assertIn("libfuzzer-dotnet", notices)

        with open(DRIVER, encoding="utf-8") as handle:
            head = "".join(handle.readlines()[:15])
        self.assertIn("github.com/Metalnem/libfuzzer-dotnet", head)
        self.assertRegex(head, r"\b[0-9a-f]{40}\b")


if __name__ == "__main__":
    unittest.main()
