import os
import re
import unittest
import xml.etree.ElementTree as ElementTree

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PROJECT = os.path.join(ROOT, "tests", "Darkraise.Remote.Testing", "Darkraise.Remote.Testing.csproj")
CORE = "../../src/Darkraise/Darkraise.csproj"


def check_project(text):
    """What breaks the support project's rules (spec §3.4): no package, one reference to the core, AOT, no warnings."""
    root = ElementTree.fromstring(text)
    problems = []
    if root.findall(".//PackageReference"):
        problems.append("a PackageReference")
    references = [element.get("Include", "").replace("\\", "/") for element in root.findall(".//ProjectReference")]
    if references != [CORE]:
        problems.append(f"project references {references}, not only {CORE}")
    for name in ("IsAotCompatible", "TreatWarningsAsErrors"):
        if [element.text for element in root.findall(f".//{name}")] != ["true"]:
            problems.append(f"{name} is not true")
    return problems


class ProjectTests(unittest.TestCase):
    def test_the_project_file_keeps_its_rules(self):
        self.assertTrue(os.path.isfile(PROJECT), f"{PROJECT} is missing")
        with open(PROJECT, encoding="utf-8") as f:
            text = f.read()
        self.assertEqual(check_project(text), [])

        reference = f'<ProjectReference Include="{CORE}" />'
        altered = {
            "a package": text.replace(reference, reference + '<PackageReference Include="xunit" Version="2.9.3" />'),
            "a second reference": text.replace(reference, reference + '<ProjectReference Include="../X/X.csproj" />'),
            "no IsAotCompatible": re.sub(r"<IsAotCompatible>true</IsAotCompatible>", "", text),
            "no TreatWarningsAsErrors": re.sub(r"<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", "", text),
        }
        for name, copy in altered.items():
            with self.subTest(name):
                self.assertNotEqual(copy, text)
                self.assertNotEqual(check_project(copy), [])


if __name__ == "__main__":
    unittest.main()
