import glob
import json
import os
import subprocess
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CONFORMANCE = "tests/assets/verification/conformance"


def filter_attributes(paths):
    result = subprocess.run(
        ["git", "check-attr", "filter", "--", *paths],
        cwd=ROOT,
        capture_output=True,
        text=True,
        timeout=60,
        check=True,
    )
    values = {}
    for line in result.stdout.splitlines():
        path, _, value = line.rpartition(": filter: ")
        values[path] = value.strip()
    if set(values) != set(paths):
        raise AssertionError(f"git check-attr answered for {sorted(values)}, asked for {sorted(paths)}")
    return values


class ConformanceAttributesTests(unittest.TestCase):
    def test_cases_and_references_are_lfs(self):
        manifests = sorted(glob.glob(os.path.join(ROOT, CONFORMANCE, "*", "manifest.json")))
        self.assertTrue(manifests, "no conformance manifest")

        text_paths = [f"{CONFORMANCE}/README.md"]
        for manifest_path in manifests:
            format_name = os.path.basename(os.path.dirname(manifest_path))
            format_dir = f"{CONFORMANCE}/{format_name}"
            text_paths += [f"{format_dir}/manifest.json", f"{format_dir}/source.json"]
            with open(manifest_path, encoding="utf-8") as f:
                cases = json.load(f)["cases"]
            self.assertTrue(cases, f"{format_dir}/manifest.json has no cases")

            binary_paths = []
            for case in cases:
                binary_paths.append(f"{format_dir}/{case['input']}")
                if case.get("reference"):
                    binary_paths.append(f"{format_dir}/{case['reference']}")
            for path, value in filter_attributes(binary_paths).items():
                self.assertEqual(value, "lfs", path)

        for path, value in filter_attributes(text_paths).items():
            self.assertEqual(value, "unspecified", path)


if __name__ == "__main__":
    unittest.main()
