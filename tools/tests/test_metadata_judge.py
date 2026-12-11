"""Tests of tools/conformance/metadata_judge.py against ExifTool's own edits. Integration: skipped where the pinned
ExifTool is neither cached nor reachable."""

import json
import os
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
JUDGE = os.path.join(CONFORMANCE, "metadata_judge.py")
sys.path.insert(0, CONFORMANCE)

# An 8x8 mid-grey baseline JPEG with a JFIF header and no metadata.
GREY_JPEG = bytes.fromhex(
    "ffd8ffe000104a46494600010100000100010000ffdb0043000302020302020303030304030304050805050404050a070706080c0a0c0c0b0a"
    "0b0b0d0e12100d0e110e0b0b1016101113141515150c0f171816141812141514ffc0000b080008000801011100ffc4001f00000105010101"
    "01010100000000000000000102030405060708090a0bffc400b5100002010303020403050504040000017d010203000411051221314106"
    "13516107227114328191a1082342b1c11552d1f02433627282090a161718191a25262728292a3435363738393a434445464748494a5354"
    "55565758595a636465666768696a737475767778797a838485868788898a92939495969798999aa2a3a4a5a6a7a8a9aab2b3b4b5b6b7b8"
    "b9bac2c3c4c5c6c7c8c9cad2d3d4d5d6d7d8d9dae1e2e3e4e5e6e7e8e9eaf1f2f3f4f5f6f7f8f9faffda0008010100003f002bffd9")


class JudgeTests(unittest.TestCase):
    def setUp(self):
        from generate import GenerateError, metadata_tools
        try:
            self.exiftool = metadata_tools("exiftool")["exiftool"]
        except (GenerateError, OSError) as error:
            self.skipTest(f"the pinned ExifTool is neither cached nor reachable: {error}")
        work = tempfile.TemporaryDirectory(prefix="metadata-judge-test-")
        self.addCleanup(work.cleanup)
        self.work = work.name

    def path(self, name):
        return os.path.join(self.work, name)

    def run_exiftool(self, *args):
        result = subprocess.run([*self.exiftool, *args], capture_output=True, text=True, timeout=120)
        self.assertEqual(result.returncode, 0, result.stderr)
        return result.stdout

    def jpeg(self, name, *assignments):
        path = self.path(name)
        with open(path, "wb") as f:
            f.write(GREY_JPEG)
        self.run_exiftool("-overwrite_original", *assignments, path)
        return path

    def rewritten(self, source, name, *assignments):
        output = self.path(name)
        self.run_exiftool(*assignments, "-o", output, source)
        return output

    def judge(self, source, output, edit):
        edit_path = self.path("edit.json")
        with open(edit_path, "w", encoding="utf-8") as f:
            json.dump(edit, f)
        result = subprocess.run([sys.executable, JUDGE, "--source", source, "--output", output, "--edit", edit_path],
                                capture_output=True, text=True, timeout=300)
        return result.returncode, json.loads(result.stdout)

    def test_judge_accepts_exiftool_edit(self):
        source = self.jpeg("source.jpg", "-IFD0:Artist=A")
        output = self.rewritten(source, "output.jpg", "-IFD0:Artist=B")

        code, report = self.judge(source, output, {"set": {"IFD0:Artist": "B"}, "remove": []})

        self.assertEqual(report, {"ok": True, "failures": []})
        self.assertEqual(code, 0)

    def test_judge_rejects_wrong_value(self):
        source = self.jpeg("source.jpg", "-IFD0:Artist=A")
        output = self.rewritten(source, "output.jpg", "-IFD0:Artist=B")

        code, report = self.judge(source, output, {"set": {"IFD0:Artist": "C"}, "remove": []})

        self.assertEqual(code, 1)
        self.assertFalse(report["ok"])
        self.assertEqual(len(report["failures"]), 1, report["failures"])
        self.assertIn("IFD0:Artist", report["failures"][0])

    def test_judge_finds_removed_bytes(self):
        source = self.jpeg("source.jpg", "-GPSLatitude=35.5", "-GPSLatitudeRef=N", "-GPSLongitude=139.25",
                           "-GPSLongitudeRef=E")
        latitude = json.loads(self.run_exiftool("-j", "-G1", "-D", "-l", "-api", "SaveBin=1", "-api",
                                                "LimitLongValues=1000000", "-GPS:GPSLatitude", source))[0]["GPS:GPSLatitude"]
        stored = bytes.fromhex(latitude["hex"].replace(" ", ""))
        self.assertGreaterEqual(len(stored), 8)
        stripped = self.rewritten(source, "stripped.jpg", "-GPS:all=")
        with open(stripped, "rb") as f:
            data = f.read()
        # The source's GPS rational bytes, smuggled into a comment segment right after SOI.
        comment = b"\xff\xfe" + (len(stored) + 2).to_bytes(2, "big") + stored
        output = self.path("output.jpg")
        with open(output, "wb") as f:
            f.write(data[:2] + comment + data[2:])

        code, report = self.judge(source, output, {"set": {}, "remove": ["GPS"]})

        self.assertEqual(code, 1)
        self.assertTrue(any(failure.startswith("removed-bytes-present") for failure in report["failures"]),
                        report["failures"])


if __name__ == "__main__":
    unittest.main()
