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
        manifests += sorted(glob.glob(os.path.join(ROOT, CONFORMANCE, "*", "encode.json")))
        self.assertTrue(manifests, "no conformance manifest")

        text_paths = [f"{CONFORMANCE}/README.md"]
        for manifest_path in manifests:
            manifest_name = os.path.basename(manifest_path)
            format_dir = f"{CONFORMANCE}/{os.path.basename(os.path.dirname(manifest_path))}"
            text_paths += [f"{format_dir}/{manifest_name}", f"{format_dir}/source.json"]
            with open(manifest_path, encoding="utf-8") as f:
                manifest = json.load(f)
            cases = manifest["cases"]
            self.assertTrue(cases, f"{format_dir}/{manifest_name} has no cases")

            binary_paths = []
            # metadata-rewrite's cases name their sources from the conformance root and their outputs in reference.
            if format_dir.endswith("/metadata-rewrite"):
                binary_paths += [f"{CONFORMANCE}/{case['source']}" for case in cases]
            elif manifest_name == "encode.json":
                sources = manifest["files"] if "files" in manifest else manifest["sources"]
                binary_paths += [f"{format_dir}/{source['file']}" for source in sources]
                binary_paths += [f"{format_dir}/{case['expected']}" if "expected" in case
                                 else f"{format_dir}/references/{case['id']}.gif" for case in cases]
            for case in cases:
                if "input" in case:
                    binary_paths.append(f"{format_dir}/{case['input']}")
                if case.get("reference"):
                    binary_paths.append(f"{format_dir}/{case['reference']}")
            for path, value in filter_attributes(sorted(set(binary_paths))).items():
                self.assertEqual(value, "lfs", path)

        for path, value in filter_attributes(text_paths).items():
            self.assertEqual(value, "unspecified", path)


if __name__ == "__main__":
    unittest.main()
