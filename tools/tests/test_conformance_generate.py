import contextlib
import hashlib
import io
import json
import os
import shutil
import sys
import tarfile
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance"))
try:
    import generate  # noqa: E402
except ImportError:
    generate = None

CASES = {"a.png": b"A-bytes", "b.png": b"B-bytes", "x.png": b"X-bytes"}
PENDING = "docs/dforge/registers/r.md#3"
TOOLS_LINE = "cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev python3 curl git-lfs"
REFERENCE_FIELDS = {"library", "version", "compiler", "os", "canonical"}

STUB = """#!{python}
import os, sys
if sys.argv[1:] == ["--version"]:
    print("9.9.9")
    sys.exit(0)
src, out = sys.argv[1], sys.argv[2]
case = os.path.splitext(os.path.basename(src))[0]
if case == os.environ.get("STUB_CRASH"):
    sys.stderr.write("stub crashed\\n")
    sys.exit(139)
if case == "x":
    sys.stderr.write("bad crc\\n")
    sys.exit(2)
with open(src, "rb") as f:
    value = f.read()[0]
with open(out, "wb") as f:
    f.write(b"P7\\nWIDTH 1\\nHEIGHT 1\\nDEPTH 4\\nMAXVAL 65535\\nTUPLTYPE RGB_ALPHA\\nENDHDR\\n" + bytes([0, value] * 4))
"""


def sha256(data):
    return hashlib.sha256(data).hexdigest()


class GenerateTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        generate.FORMATS["fx"] = {"source": "unused.c", "pkg_config": "none", "apt": "none"}
        self.addCleanup(generate.FORMATS.pop, "fx")
        self.cache = os.path.join(self.dir, "cache")
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": self.cache})
        patcher.start()
        self.addCleanup(patcher.stop)
        os.environ.pop("STUB_CRASH", None)

        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "fx"))
        self.archive = os.path.join(self.dir, "fx.tgz")
        with tarfile.open(self.archive, "w:gz") as tar:
            for name, data in CASES.items():
                info = tarfile.TarInfo(name)
                info.size = len(data)
                tar.addfile(info, io.BytesIO(data))
        with open(self.archive, "rb") as f:
            self.archive_bytes = f.read()
        self.write_source("file://" + self.archive, sha256(self.archive_bytes))

        self.tool = os.path.join(self.dir, "stub-reference")
        with open(self.tool, "w", encoding="utf-8") as f:
            f.write(STUB.replace("{python}", sys.executable))
        os.chmod(self.tool, 0o755)

    def write_source(self, url, digest):
        source = {
            "url": url,
            "sha256": digest,
            "size": len(self.archive_bytes),
            "version": "1",
            "origin": "test",
            "licence": "test",
            "member": "*.png",
        }
        with open(os.path.join(self.root, "fx", "source.json"), "w", encoding="utf-8") as f:
            json.dump(source, f)

    def run_main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = generate.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def generate_into(self, name, *extra):
        out_dir = os.path.join(self.dir, name)
        code, out, err = self.run_main("fx", out_dir, "--root", self.root, "--reference-tool", self.tool, *extra)
        return out_dir, code, out, err

    @staticmethod
    def manifest(directory):
        with open(os.path.join(directory, "manifest.json"), encoding="utf-8") as f:
            return json.load(f)

    def test_refuses_a_mismatched_archive(self):
        self.write_source("file://" + self.archive, sha256(b"other bytes"))
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 1, out + err)
        self.assertIn("does not match the pin", err)
        self.assertFalse(os.path.exists(out_dir))

    def test_writes_a_sorted_manifest(self):
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        manifest = self.manifest(out_dir)
        cases = manifest["cases"]
        self.assertEqual([c["id"] for c in cases], ["a", "b", "x"])
        for case in cases:
            data = CASES[case["id"] + ".png"]
            self.assertEqual(case["sha256"], sha256(data))
            self.assertEqual(case["input"], f"cases/{case['id']}.png")
            with open(os.path.join(out_dir, case["input"]), "rb") as f:
                self.assertEqual(f.read(), data)
        for case in cases[:2]:
            self.assertEqual(case["outcome"], "decode")
            self.assertEqual(case["reference"], f"references/{case['id']}.pam")
            self.assertTrue(os.path.isfile(os.path.join(out_dir, case["reference"])))
        self.assertEqual(cases[2]["outcome"], "refuse")
        self.assertEqual(cases[2]["referenceMessage"], "bad crc")
        self.assertNotIn("reference", cases[2])
        self.assertFalse(os.path.exists(os.path.join(out_dir, "references", "x.pam")))
        self.assertEqual(manifest["schemaVersion"], 1)
        self.assertEqual(manifest["toleranceId"], "conformance/fx")
        self.assertEqual(set(manifest["reference"]), REFERENCE_FIELDS)
        self.assertEqual(manifest["reference"]["library"], "none")
        self.assertEqual(manifest["reference"]["version"], "9.9.9")
        self.assertEqual(manifest["reference"]["canonical"], "rgba16")
        self.assertTrue(manifest["reference"]["compiler"])
        self.assertTrue(manifest["reference"]["os"])
        with open(os.path.join(out_dir, "manifest.json"), encoding="utf-8") as f:
            text = f.read()
        self.assertEqual(text, json.dumps(manifest, indent=2) + "\n")

    def test_carries_pending_marks(self):
        carry = os.path.join(self.dir, "committed")
        os.makedirs(carry)
        with open(os.path.join(carry, "manifest.json"), "w", encoding="utf-8") as f:
            json.dump(
                {
                    "cases": [
                        {"id": "b", "input": "cases/b.png", "sha256": "0", "outcome": "decode", "pending": PENDING},
                        {"id": "z", "input": "cases/z.png", "sha256": "0", "outcome": "decode", "pending": PENDING},
                    ]
                },
                f,
            )
        out_dir, code, out, err = self.generate_into("out", "--carry-from", carry)
        self.assertEqual(code, 0, out + err)
        cases = {c["id"]: c for c in self.manifest(out_dir)["cases"]}
        self.assertEqual(sorted(cases), ["a", "b", "x"])
        self.assertEqual(cases["b"]["pending"], PENDING)
        self.assertNotIn("pending", cases["a"])

    def test_aborts_on_an_unexpected_exit(self):
        with mock.patch.dict(os.environ, {"STUB_CRASH": "b"}):
            out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 1, out + err)
        self.assertIn("::error::reference tool failed on b: exit 139: stub crashed", out + err)
        self.assertFalse(os.path.exists(out_dir))

    def test_falls_back_to_committed_cases(self):
        committed, code, out, err = self.generate_into("committed")
        self.assertEqual(code, 0, out + err)
        shutil.rmtree(self.cache)
        self.write_source("file:///nonexistent", sha256(self.archive_bytes))

        out_dir, code, out, err = self.generate_into("out", "--carry-from", committed)
        self.assertEqual(code, 0, out + err)
        self.assertIn("committed cases", out)
        self.assertEqual([c["id"] for c in self.manifest(out_dir)["cases"]], ["a", "b", "x"])

        with open(os.path.join(committed, "cases", "b.png"), "wb") as f:
            f.write(b"altered")
        out_dir, code, out, err = self.generate_into("out2", "--carry-from", committed)
        self.assertEqual(code, 1, out + err)
        self.assertFalse(os.path.exists(out_dir))

    def test_verify_reports_strict_and_notice_differences(self):
        first, code, out, err = self.generate_into("first")
        self.assertEqual(code, 0, out + err)
        second = os.path.join(self.dir, "second")
        shutil.copytree(first, second)
        manifest = self.manifest(second)
        manifest["cases"][2]["referenceMessage"] = "another message"
        manifest["reference"]["os"] = "Another OS"
        with open(os.path.join(second, "manifest.json"), "w", encoding="utf-8") as f:
            f.write(json.dumps(manifest, indent=2) + "\n")

        code, out, err = self.run_main("fx", "--verify", first, second)
        self.assertEqual(code, 0, out + err)
        notices = [line for line in out.splitlines() if line.startswith("::notice::")]
        self.assertEqual(len(notices), 2, out)
        self.assertFalse([line for line in out.splitlines() if line.startswith("differs: ")], out)

        pam = os.path.join(second, "references", "a.pam")
        with open(pam, "rb") as f:
            data = bytearray(f.read())
        data[-1] ^= 0xFF
        with open(pam, "wb") as f:
            f.write(data)
        code, out, err = self.run_main("fx", "--verify", first, second)
        self.assertEqual(code, 1, out + err)
        self.assertIn("differs: references/a.pam", out.splitlines())

        pam = os.path.join(second, "references", "b.pam")
        with open(pam, "rb") as f:
            data = bytearray(f.read())
        data[-1] ^= 0xFF
        with open(pam, "wb") as f:
            f.write(data)
        code, out, err = self.run_main("fx", "--verify", first, second)
        self.assertEqual(code, 1, out + err)
        lines = out.splitlines()
        self.assertIn("differs: references/a.pam", lines)
        self.assertIn("differs: references/b.pam", lines)

    def test_cache_is_keyed_by_hash(self):
        os.makedirs(self.cache)
        cached = os.path.join(self.cache, sha256(self.archive_bytes) + ".tgz")
        with open(cached, "wb") as f:
            f.write(b"stale bytes")
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        with open(cached, "rb") as f:
            self.assertEqual(f.read(), self.archive_bytes)

        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 1, out + err)
        self.assertIn("out-dir exists", err)

    def test_tools_line_for_png(self):
        code, out, err = self.run_main("png", "--tools")
        self.assertEqual(code, 0, out + err)
        self.assertEqual(out, TOOLS_LINE + "\n")


if __name__ == "__main__":
    unittest.main()
