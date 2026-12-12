import json
import os
import subprocess
import sys
import tempfile
import unittest

CONFORMANCE_TOOLS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance")
RECORD = os.path.join(CONFORMANCE_TOOLS, "webp_ruling17.json")
ROWS = [*"abcdefghijklm", "n-still", "n-anim", "o", "p"]
VERDICTS = ("as expected", "excluded", "owner")


def tools_dir():
    reference = os.environ.get("WEBP_REFERENCE")
    return os.path.dirname(reference) if reference else None


def generate_probes(out):
    result = subprocess.run([sys.executable, os.path.join(CONFORMANCE_TOOLS, "webp_generate.py"), "--probes", "--out",
                             out, "--tools", tools_dir()], capture_output=True, text=True, timeout=600)
    if result.returncode != 0:
        raise AssertionError(result.stderr)
    with open(os.path.join(out, "cases.json"), encoding="utf-8") as f:
        return json.load(f)


class WebPRuling17RecordTests(unittest.TestCase):
    def setUp(self):
        with open(RECORD, encoding="utf-8") as f:
            self.record = json.load(f)

    def test_every_row_recorded(self):
        self.assertEqual(sorted(self.record), sorted([*ROWS, "ruling14"]))
        for key in ROWS:
            row = self.record[key]
            for field in ("expected", "libwebp", "source"):
                self.assertTrue(row[field], f"row {key} {field}")
            self.assertIn(row["verdict"], VERDICTS)
            self.assertEqual(sorted(row["outcomes"]), sorted(row["probes"]))
        self.assertTrue(self.record["l"]["lastY"])
        self.assertEqual(sorted(self.record["p"]["maxSide"]), ["canvas", "vp8", "vp8l"])
        self.assertTrue(self.record["ruling14"]["gif2webpLines"])
        self.assertIn(self.record["ruling14"]["verdict"], ("as expected", "owner"))

    @unittest.skipUnless(tools_dir(), "WEBP_REFERENCE names no built webp_reference")
    def test_probe_ids_exist(self):
        with tempfile.TemporaryDirectory() as out:
            ids = {entry["id"] for entry in generate_probes(out)}
        listed = {probe for key in ROWS for probe in self.record[key]["probes"]}
        self.assertEqual(listed, ids)

    @unittest.skipUnless(tools_dir(), "WEBP_REFERENCE names no built webp_reference")
    def test_probes_are_deterministic(self):
        with tempfile.TemporaryDirectory() as first, tempfile.TemporaryDirectory() as second:
            generate_probes(first)
            generate_probes(second)
            self.assertEqual(sorted(os.listdir(first)), sorted(os.listdir(second)))
            for name in os.listdir(first):
                with open(os.path.join(first, name), "rb") as a, open(os.path.join(second, name), "rb") as b:
                    self.assertEqual(a.read(), b.read(), name)

    @unittest.skipUnless(tools_dir(), "WEBP_REFERENCE names no built webp_reference")
    def test_record_matches_reference(self):
        with tempfile.TemporaryDirectory() as out:
            cases = {entry["id"]: entry for entry in generate_probes(out)}
            for key in ROWS:
                for probe, want in self.record[key]["outcomes"].items():
                    args = [os.environ["WEBP_REFERENCE"], os.path.join(out, f"{probe}.webp"),
                            os.path.join(out, f"out-{probe}")]
                    if cases[probe]["incremental"]:
                        args.append("--incremental")
                    result = subprocess.run(args, capture_output=True, text=True, timeout=60)
                    self.assertEqual(result.returncode, want["exit"], probe)
                    if want["exit"] == 0:
                        line = json.loads(result.stdout)
                        self.assertEqual((line["frames"], line["lastY"]), (want["frames"], want["lastY"]), probe)
                    else:
                        self.assertEqual(result.stderr.strip(), want["message"], probe)


if __name__ == "__main__":
    unittest.main()
