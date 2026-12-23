import contextlib
import hashlib
import io
import json
import os
import shutil
import subprocess
import sys
import tarfile
import tempfile
import unittest
import zlib
from pathlib import Path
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
        generate.FORMATS["fx"] = {
            "source": "unused.c",
            "pkg_config": "none",
            "apt": "none",
            "tolerance": "conformance/fx",
            "kind": "decode",
        }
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


class MaterializeTests(unittest.TestCase):
    """generate.py <format> --materialize <dir> over the fx fixture of GenerateTests."""

    setUp_fixture = GenerateTests.setUp
    write_source = GenerateTests.write_source
    run_main = GenerateTests.run_main

    def setUp(self):
        self.setUp_fixture()
        self.corpus_cache = os.path.join(self.dir, "corpus-cache")
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CORPUS_CACHE": self.corpus_cache})
        patcher.start()
        self.addCleanup(patcher.stop)
        # The committed side: the manifest beside source.json, its cases and references not checked in.
        self.generated = os.path.join(self.dir, "generated")
        code, out, err = self.run_main("fx", self.generated, "--root", self.root, "--reference-tool", self.tool)
        self.assertEqual(code, 0, out + err)
        with open(os.path.join(self.generated, "manifest.json"), encoding="utf-8") as f:
            manifest = json.load(f)
        for case in manifest["cases"]:
            if case.get("reference"):
                case["referenceSha256"] = generate.file_sha256(os.path.join(self.generated, case["reference"]))
        self.manifest_path = os.path.join(self.root, "fx", "manifest.json")
        with open(self.manifest_path, "w", encoding="utf-8") as f:
            json.dump(manifest, f)
        self.entry = os.path.join(self.corpus_cache, "fx", generate.file_sha256(self.manifest_path))
        self.target = os.path.join(self.root, "fx")

    def materialize(self, tool):
        return self.run_main("fx", "--materialize", self.target, "--root", self.root, "--reference-tool", tool)

    def fill_cache(self):
        os.makedirs(self.entry)
        for sub in ("cases", "references"):
            shutil.copytree(os.path.join(self.generated, sub), os.path.join(self.entry, sub))

    def assert_copied(self):
        for rel in ("cases/a.png", "cases/b.png", "references/a.pam", "references/b.pam"):
            with open(os.path.join(self.target, rel), "rb") as copied, open(os.path.join(self.generated, rel), "rb") as f:
                self.assertEqual(copied.read(), f.read(), rel)

    def test_copies_from_cache(self):
        self.fill_cache()
        with mock.patch.object(generate, "generate", side_effect=AssertionError("generated although cached")):
            code, out, err = self.materialize(os.path.join(self.dir, "no-such-tool"))
        self.assertEqual(code, 0, out + err)
        self.assert_copied()

    def test_hash_mismatch_stops(self):
        self.fill_cache()
        reference = os.path.join(self.entry, "references", "a.pam")
        with open(reference, "ab") as f:
            f.write(b"!")
        actual = generate.file_sha256(reference)
        expected = generate.file_sha256(os.path.join(self.generated, "references", "a.pam"))

        code, out, err = self.materialize(self.tool)

        self.assertEqual(code, 1, out + err)
        self.assertIn(f"::error::references/a.pam has sha256 {actual}, the manifest says {expected}", err)
        self.assertFalse(os.path.exists(os.path.join(self.target, "cases")))
        self.assertFalse(os.path.exists(os.path.join(self.target, "references")))

    def test_frame_references_stop(self):
        with open(self.manifest_path, encoding="utf-8") as f:
            manifest = json.load(f)
        manifest["cases"][0]["frames"] = ["references/a-0.pam"]
        with open(self.manifest_path, "w", encoding="utf-8") as f:
            json.dump(manifest, f)
        self.entry = os.path.join(self.corpus_cache, "fx", generate.file_sha256(self.manifest_path))
        self.fill_cache()

        code, out, err = self.materialize(self.tool)

        self.assertEqual(code, 1, out + err)
        self.assertIn(f"::error::case {manifest['cases'][0]['id']} has frame references", err)

    def test_generates_when_absent(self):
        code, out, err = self.materialize(self.tool)

        self.assertEqual(code, 0, out + err)
        self.assertTrue(os.path.isfile(os.path.join(self.entry, "references", "a.pam")))
        self.assertEqual([name for name in os.listdir(os.path.dirname(self.entry)) if name.startswith(".")], [])
        self.assert_copied()


JPEG_STUB = """#!{python}
import os, shutil, sys
if sys.argv[1:] == ["--version"]:
    print("libjpeg-turbo 3.1.4.1")
    sys.exit(0)
args = sys.argv[1:]
scale = None
if args[0] == "--scale":
    scale, args = args[1], args[2:]
src, out = args
case = os.path.splitext(os.path.basename(src))[0]
if case == os.environ.get("STUB_BOUND"):
    sys.stderr.write("coefficient 1400 exceeds B\\n")
    sys.exit(3)
size = 8 // int(scale.split("/")[1]) if scale and case != os.environ.get("STUB_NO_SCALE") else 8
with open(src, "rb") as f:
    value = f.read()[0]
with open(out, "wb") as f:
    f.write(b"P7\\nWIDTH %d\\nHEIGHT %d\\nDEPTH 4\\nMAXVAL 65535\\nTUPLTYPE RGB_ALPHA\\nENDHDR\\n" % (size, size))
    f.write(bytes([0, value]) * 4 * size * size)
"""


GENERATOR_STUB = """#!{python}
import os, shutil, sys
assert sys.argv[1] == "--set" and len(sys.argv) == 5
for name in sorted(os.listdir(os.environ["STUB_GENERATED"])):
    shutil.copyfile(os.path.join(os.environ["STUB_GENERATED"], name), os.path.join(sys.argv[4], name))
"""
LIBJPEG_TURBO_SHA256 = "ecae8008e2cc9ade2f2c1bb9d5e6d4fb73e7c433866a056bd82980741571a022"
REAL_CACHE = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
STUB_PAM_HEADER = b"P7\nWIDTH 8\nHEIGHT 8\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n"


def segment(marker, payload):
    return bytes([0xFF, marker]) + (len(payload) + 2).to_bytes(2, "big") + payload


def stream(sof, restart_at=None, sos_at=200, entropy_length=88):
    """SOI, DQT, a one-component SOFn, a DHT padding the SOS header to sos_at, entropy data free of 0xFF except one
    FF D0 restart marker at entropy offset restart_at, and EOI."""
    head = b"\xff\xd8" + segment(0xDB, bytes(65)) + segment(sof, bytes([8, 0, 8, 0, 8, 1, 1, 0x11, 0]))
    head += segment(0xC4, bytes(sos_at - len(head) - 4))
    entropy = bytearray((i * 7 + 3) % 250 for i in range(entropy_length))
    if restart_at is not None:
        entropy[restart_at : restart_at + 2] = b"\xff\xd0"
    return head + segment(0xDA, bytes([1, 1, 0, 0, 63, 0])) + bytes(entropy) + b"\xff\xd9"


class JpegRecipeTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache")})
        patcher.start()
        self.addCleanup(patcher.stop)
        os.environ.pop("STUB_BOUND", None)
        os.environ.pop("STUB_NO_SCALE", None)
        self.generated = os.path.join(self.dir, "stub-generated")
        os.makedirs(self.generated)
        os.environ["STUB_GENERATED"] = self.generated
        self.generator = os.path.join(self.dir, "stub-jpeg-generate")
        with open(self.generator, "w", encoding="utf-8") as f:
            f.write(GENERATOR_STUB.replace("{python}", sys.executable))
        os.chmod(self.generator, 0o755)

        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "jpeg-full"))
        self.archive = os.path.join(self.dir, "photos.tgz")
        with tarfile.open(self.archive, "w:gz") as tar:
            for name, data in {"p.jpg": b"P-bytes", "x.jpg": b"X-bytes"}.items():
                info = tarfile.TarInfo(f"photos/{name}")
                info.size = len(data)
                tar.addfile(info, io.BytesIO(data))
        self.tool = os.path.join(self.dir, "stub-jpeg-reference")
        with open(self.tool, "w", encoding="utf-8") as f:
            f.write(JPEG_STUB.replace("{python}", sys.executable))
        os.chmod(self.tool, 0o755)

    def write_source(self, excluded=(), scales=None, member="*.jpg", set_name="full", byte_cap=1 << 20, scale_ids=None,
                     generator=False):
        with open(self.archive, "rb") as f:
            data = f.read()
        archive = {
            "name": "photos",
            "kind": "archive",
            "url": "file://" + self.archive,
            "sha256": sha256(data),
            "size": len(data),
            "version": "1",
            "origin": "test",
            "licence": "test",
            "member": member,
        }
        if scales:
            archive["scales"] = scales
        if scale_ids is not None:
            archive["scaleIds"] = scale_ids
        source = {"set": set_name, "byteCap": byte_cap, "excluded": list(excluded), "sources": [archive]}
        if generator:
            image = os.path.join(self.dir, "g.pam")
            with open(image, "wb") as f:
                f.write(b"P5\n1 1\n255\n\x80")
            source["sources"].append({"name": "g", "kind": "generator", "url": "file://" + image,
                                      "sha256": sha256(b"P5\n1 1\n255\n\x80"), "size": 12, "version": "1",
                                      "origin": "test", "licence": "test"})
        with open(os.path.join(self.root, "jpeg-full", "source.json"), "w", encoding="utf-8") as f:
            json.dump(source, f)

    def run_main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = generate.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def generate_into(self, name):
        out_dir = os.path.join(self.dir, name)
        code, out, err = self.run_main("jpeg-full", out_dir, "--root", self.root, "--reference-tool", self.tool,
                                       "--generator-tool", self.generator)
        return out_dir, code, out, err

    def write_generated(self, name, data):
        with open(os.path.join(self.generated, name), "wb") as f:
            f.write(data)

    @staticmethod
    def case_bytes(out_dir, case_id):
        with open(os.path.join(out_dir, "cases", f"{case_id}.jpg"), "rb") as f:
            return f.read()

    def test_derived_copies(self):
        data = stream(0xC0, restart_at=40)
        self.assertEqual(len(data), 300)
        self.write_generated("g.jpg", data)
        self.write_source(set_name="commit", generator=True)
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        entropy = [i for i in range(210, 298) if i not in (250, 251)]
        flip = entropy[len(entropy) // 2]
        expected = {
            "g-trunc-50": data[:150],
            "g-trunc-sos-header": data[:203],
            "g-trunc-after-sos": data[:210],
            "g-bad-restart": data[:251] + b"\xd3" + data[252:],
            "g-garbage-before-marker": data[:298] + b"\x00\x11\x22" + data[298:],
            "g-flip-huffman": data[:flip] + bytes([data[flip] ^ 1]) + data[flip + 1 :],
        }
        for case_id, content in expected.items():
            self.assertEqual(self.case_bytes(out_dir, case_id), content, case_id)

    def test_commit_derives_one_row_per_kind(self):
        self.write_generated("b.jpg", stream(0xC0, restart_at=40))
        self.write_generated("a.jpg", stream(0xC9))
        self.write_generated("c.jpg", stream(0xC0))
        self.write_source(set_name="commit", generator=True)
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        derived = sorted(c["id"] for c in self.manifest(out_dir)["cases"] if c["id"] not in ("a", "b", "c", "p", "x"))
        self.assertEqual(derived, sorted([
            "b-trunc-50", "b-trunc-sos-header", "b-trunc-after-sos", "b-bad-restart", "b-garbage-before-marker",
            "b-flip-huffman", "a-flip-arith",
        ]))

    def test_byte_cap(self):
        self.write_source(byte_cap=1000)
        out_dir, code, out, err = self.generate_into("out")
        total = 2 * (len(STUB_PAM_HEADER) + 8 * 8 * 8) + len(b"P-bytes") + len(b"X-bytes")
        self.assertEqual(code, 1, out + err)
        self.assertIn(f"::error::generated directory is {total} bytes; byteCap is 1000", err)
        self.assertFalse(os.path.exists(out_dir))

    def test_case_cap(self):
        os.makedirs(os.path.join(self.root, "jpeg"))
        self.write_source()
        for committed, expected in ((1999, 1), (1998, 0)):
            with self.subTest(committed=committed):
                with open(os.path.join(self.root, "jpeg", "manifest.json"), "w", encoding="utf-8") as f:
                    json.dump({"cases": [{"id": f"c{i}"} for i in range(committed)]}, f)
                out_dir, code, out, err = self.generate_into(f"out{committed}")
                self.assertEqual(code, expected, out + err)
                if expected:
                    self.assertIn("::error::the decode directories would hold 2001 cases; the cap is 2000", err)

    def test_png_source_becomes_pam(self):
        def chunk(kind, body):
            return len(body).to_bytes(4, "big") + kind + body + zlib.crc32(kind + body).to_bytes(4, "big")

        # 2x2 RGBA at depth 8: row 0 unfiltered, row 1 with the Up filter; the alpha channel is dropped.
        rows = b"\x00" + bytes([10, 20, 30, 255, 40, 50, 60, 0]) + b"\x02" + bytes([1, 2, 3, 0, 4, 5, 6, 0])
        png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", bytes([0, 0, 0, 2, 0, 0, 0, 2, 8, 6, 0, 0, 0]))
               + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b""))
        source, out = os.path.join(self.dir, "s.png"), os.path.join(self.dir, "s.pam")
        with open(source, "wb") as f:
            f.write(png)
        generate.write_pam(source, out)
        with open(out, "rb") as f:
            self.assertEqual(f.read(), b"P7\nWIDTH 2\nHEIGHT 2\nDEPTH 3\nMAXVAL 255\nENDHDR\n"
                             + bytes([10, 20, 30, 40, 50, 60, 11, 22, 33, 44, 55, 66]))

    def test_scale_ids_filter(self):
        self.write_source(scales=["1/2", "1/4", "1/8"], scale_ids=["p"])
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        self.assertEqual([c["id"] for c in self.manifest(out_dir)["cases"]], ["p", "p-scale2", "p-scale4", "p-scale8", "x"])

    @unittest.skipUnless(
        shutil.which("cmake") and os.path.isfile(os.path.join(REAL_CACHE, f"{LIBJPEG_TURBO_SHA256}.tar.gz")),
        "needs cmake and the libjpeg-turbo archive in the conformance cache",
    )
    def test_generator_deterministic(self):
        archive = os.path.join(REAL_CACHE, f"{LIBJPEG_TURBO_SHA256}.tar.gz")
        sources = [{"name": "libjpeg-turbo", "kind": "library", "url": "file://" + archive,
                    "sha256": LIBJPEG_TURBO_SHA256, "size": os.path.getsize(archive), "version": "3.1.4.1",
                    "origin": "test", "licence": "test"}]
        for name, channels in (("photo", 3), ("synthetic", 3), ("grayphoto", 1)):
            pixels = bytes((x * 5 + y * 3 + c * 70) % 256 for y in range(64) for x in range(64) for c in range(channels))
            data = b"P%d\n64 64\n255\n" % (6 if channels == 3 else 5) + pixels
            path = os.path.join(self.dir, f"{name}.pam")
            with open(path, "wb") as f:
                f.write(data)
            sources.append({"name": name, "kind": "generator", "url": "file://" + path, "sha256": sha256(data),
                            "size": len(data), "version": "1", "origin": "test", "licence": "test"})
        os.makedirs(os.path.join(self.root, "jpeg"))
        with open(os.path.join(self.root, "jpeg", "source.json"), "w", encoding="utf-8") as f:
            json.dump({"set": "commit", "byteCap": 1 << 26, "excluded": [], "sources": sources}, f)
        digests = []
        for name in ("one", "two"):
            out_dir = os.path.join(self.dir, name)
            code, out, err = self.run_main("jpeg", out_dir, "--root", self.root)
            self.assertEqual(code, 0, out + err)
            digests.append({
                os.path.relpath(os.path.join(top, f), out_dir): sha256(Path(top, f).read_bytes())
                for top, _, files in os.walk(out_dir) for f in files
            })
        self.assertEqual(digests[0], digests[1])
        ids = [c["id"] for c in self.manifest(os.path.join(self.dir, "one"))["cases"]]
        self.assertIn("synthetic-arith-seq-rst1", ids)
        self.assertIn("synthetic-arith-dac", ids)
        for case_id in ids:
            self.assertRegex(case_id, r"^(photo|synthetic|grayphoto)-[a-z0-9-]+$")

    def test_generator_reads_an_archive_member(self):
        pixels = b"P5\n2 2\n255\n\x00\x40\x80\xff"
        archive = os.path.join(self.dir, "images.tgz")
        with tarfile.open(archive, "w:gz") as tar:
            for name, data in (("top/images/a.pgm", pixels), ("top/other/a.pgm", b"P5\n1 1\n255\n\x00")):
                info = tarfile.TarInfo(name)
                info.size = len(data)
                tar.addfile(info, io.BytesIO(data))
        with open(archive, "rb") as f:
            digest = sha256(f.read())
        entry = {"name": "grayphoto", "kind": "generator", "url": "file://" + archive, "sha256": digest,
                 "size": os.path.getsize(archive), "member": "*/images/a.pgm"}
        tool = os.path.join(self.dir, "fake_generate")
        with open(tool, "w", encoding="utf-8") as f:
            f.write('#!/bin/sh\ncp "$3/grayphoto.pam" "$4/grayphoto-copy.jpg"\n')
        os.chmod(tool, 0o755)
        work = os.path.join(self.dir, "work")
        os.makedirs(work)
        with mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache")}):
            generated = generate.generator_inputs({"set": "commit"}, [entry], work, tool)
        self.assertEqual(list(generated), ["grayphoto-copy"])
        with open(generated["grayphoto-copy"], "rb") as f:
            self.assertEqual(f.read(), pixels)

    @staticmethod
    def manifest(directory):
        with open(os.path.join(directory, "manifest.json"), encoding="utf-8") as f:
            return json.load(f)

    def test_tools_line_names_cmake(self):
        code, out, err = self.run_main("jpeg", "--tools")
        self.assertEqual(code, 0, out + err)
        self.assertEqual(out, "cc=gcc cmake python3 curl git-lfs\n")

    def test_tolerance_from_entry(self):
        self.write_source()
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        manifest = self.manifest(out_dir)
        self.assertEqual(manifest["toleranceId"], "conformance/jpeg")
        self.assertEqual(manifest["format"], "jpeg-full")
        self.assertEqual(manifest["reference"]["library"], "libjpeg-turbo")
        self.assertEqual(manifest["reference"]["version"], "libjpeg-turbo 3.1.4.1")
        self.assertEqual([c["id"] for c in manifest["cases"]], ["p", "x"])

    def test_exit_3_fails_unless_excluded(self):
        self.write_source()
        with mock.patch.dict(os.environ, {"STUB_BOUND": "x"}):
            out_dir, code, out, err = self.generate_into("out")
            self.assertEqual(code, 1, out + err)
            self.assertIn("::error::x exceeds bound B", err)
            self.assertFalse(os.path.exists(out_dir))

            self.write_source(excluded=[{"id": "x", "reason": "coefficient over B"}])
            out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        cases = self.manifest(out_dir)["cases"]
        self.assertEqual([c["id"] for c in cases], ["p"])
        self.assertFalse(os.path.exists(os.path.join(out_dir, "cases", "x.jpg")))

    def test_excluded_case_is_left_out_whatever_its_reason(self):
        self.write_source(excluded=[{"id": "x", "reason": "licence"}])
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        self.assertEqual([c["id"] for c in self.manifest(out_dir)["cases"]], ["p"])
        self.assertEqual(os.listdir(os.path.join(out_dir, "cases")), ["p.jpg"])

    def test_member_glob_with_a_slash_matches_the_member_path(self):
        with tarfile.open(self.archive, "w:gz") as tar:
            for name in ("photos/p.jpg", "photos/deep/q.jpg", "other/y.jpg"):
                info = tarfile.TarInfo(f"top/{name}")
                info.size = 1
                tar.addfile(info, io.BytesIO(b"Y"))
        self.write_source(member="*/photos/*.jpg")
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        self.assertEqual([c["id"] for c in self.manifest(out_dir)["cases"]], ["p", "q"])

    def test_reference_hash_and_scale_rows(self):
        self.write_source(scales=["1/2", "1/4", "1/8"])
        out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        cases = {c["id"]: c for c in self.manifest(out_dir)["cases"]}
        self.assertEqual(sorted(cases), ["p", "p-scale2", "p-scale4", "p-scale8", "x", "x-scale2", "x-scale4", "x-scale8"])
        for case in cases.values():
            self.assertEqual(case["outcome"], "decode")
            with open(os.path.join(out_dir, case["reference"]), "rb") as f:
                self.assertEqual(case["referenceSha256"], sha256(f.read()))
        self.assertNotIn("decode", cases["p"])
        self.assertEqual(cases["p-scale4"]["decode"], {"scale": "1/4"})
        self.assertEqual(cases["p-scale4"]["input"], cases["p"]["input"])
        self.assertEqual(cases["p-scale4"]["reference"], "references/p-scale4.pam")
        with open(os.path.join(out_dir, "references", "p-scale4.pam"), "rb") as f:
            self.assertIn(b"WIDTH 2\nHEIGHT 2\n", f.read())

    def test_scale_rows_need_three_distinct_sizes(self):
        self.write_source(scales=["1/2", "1/4", "1/8"])
        with mock.patch.dict(os.environ, {"STUB_NO_SCALE": "x"}):
            out_dir, code, out, err = self.generate_into("out")
        self.assertEqual(code, 0, out + err)
        self.assertEqual([c["id"] for c in self.manifest(out_dir)["cases"]], ["p", "p-scale2", "p-scale4", "p-scale8", "x"])
        self.assertEqual(
            sorted(os.listdir(os.path.join(out_dir, "references"))),
            ["p-scale2.pam", "p-scale4.pam", "p-scale8.pam", "p.pam", "x.pam"],
        )

    def test_verify_strict_on_decode_fields(self):
        self.write_source(scales=["1/2", "1/4", "1/8"])
        first, code, out, err = self.generate_into("first")
        self.assertEqual(code, 0, out + err)
        second = os.path.join(self.dir, "second")
        shutil.copytree(first, second)
        manifest = self.manifest(second)
        for case in manifest["cases"]:
            if case["id"] == "p-scale4":
                case["decode"] = {"scale": "1/8"}
        with open(os.path.join(second, "manifest.json"), "w", encoding="utf-8") as f:
            f.write(json.dumps(manifest, indent=2) + "\n")
        code, out, err = self.run_main("jpeg-full", "--verify", first, second)
        self.assertEqual(code, 1, out + err)
        self.assertEqual([line for line in out.splitlines() if line.startswith("differs: ")], ["differs: p-scale4/decode"])

    def test_visits_per_block(self):
        frame = bytes([8, 0, 16, 0, 16, 2, 1, 0x22, 0, 2, 0x11, 1])
        stream = (
            b"\xff\xd8"
            + segment(0xC2, frame)
            + segment(0xDA, bytes([2, 1, 0x00, 2, 0x11, 0, 0, 0]))
            + b"\x12\xff\x00\x34"
            + segment(0xDA, bytes([1, 1, 0x00, 1, 63, 0]))
            + b"\x56\xff\xd0\x78"
            + segment(0xDA, bytes([1, 2, 0x00, 1, 63, 0]))
            + b"\x9a"
            + b"\xff\xd9"
        )
        path = os.path.join(self.dir, "visits.jpg")
        with open(path, "wb") as f:
            f.write(stream)
        self.assertEqual(generate.scan_visits(path), 2.0)


ENCODE_STUB = """#!{python}
import os, sys
if sys.argv[1:] == ["--version"]:
    print("libjpeg-turbo 3.1.4.1")
    sys.exit(0)
args, out = sys.argv[1:-1], sys.argv[-1]
with open(out, "wb") as f:
    f.write(b"\\xff\\xd8" + " ".join(os.path.basename(a) for a in args).encode())
"""
ENCODE_SIZES = {(1, 1), (7, 3), (17, 9), (33, 65)}
ENCODE_QUALITIES = {1, 25, 50, 75, 90, 95, 100}
ENCODE_MODES = {"baseline", "optimized", "progressive"}


def pam_header(path):
    with open(path, "rb") as f:
        head = f.read(200).split(b"ENDHDR")[0].decode()
    fields = dict(line.split(" ", 1) for line in head.splitlines()[1:] if " " in line)
    return int(fields["WIDTH"]), int(fields["HEIGHT"]), fields["TUPLTYPE"]


def exif_orientation(data):
    order = "little" if data[:2] == b"II" else "big"
    ifd = int.from_bytes(data[4:8], order)
    for i in range(int.from_bytes(data[ifd : ifd + 2], order)):
        entry = data[ifd + 2 + 12 * i : ifd + 14 + 12 * i]
        if int.from_bytes(entry[0:2], order) == 0x0112:
            return int.from_bytes(entry[8:10], order)
    return None


class EncodeTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache")})
        patcher.start()
        self.addCleanup(patcher.stop)
        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "jpeg-encode"))
        self.tool = os.path.join(self.dir, "stub-jpeg-encode-reference")
        with open(self.tool, "w", encoding="utf-8") as f:
            f.write(ENCODE_STUB.replace("{python}", sys.executable))
        os.chmod(self.tool, 0o755)
        sources = []
        for name, tuple_type, depth in (("photo", "RGB", 3), ("grayphoto", "GRAYSCALE", 1)):
            pixels = bytes((x * 5 + y * 3 + c * 70) % 256 for y in range(70) for x in range(40) for c in range(depth))
            data = (f"P7\nWIDTH 40\nHEIGHT 70\nDEPTH {depth}\nMAXVAL 255\nTUPLTYPE {tuple_type}\nENDHDR\n".encode()
                    + pixels)
            path = os.path.join(self.dir, f"{name}.pam")
            with open(path, "wb") as f:
                f.write(data)
            sources.append({"name": name, "kind": "generator", "url": "file://" + path, "sha256": sha256(data),
                            "size": len(data), "version": "1", "origin": "test", "licence": "test"})
        with open(os.path.join(self.root, "jpeg-encode", "source.json"), "w", encoding="utf-8") as f:
            json.dump({"set": "encode", "byteCap": 1 << 26, "excluded": [], "sources": sources}, f)

    def run_main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = generate.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def test_a_pnm_header_cut_after_its_last_token_is_refused(self):
        path = os.path.join(self.dir, "cut.pgm")
        with open(path, "wb") as f:
            f.write(b"P5\n1 1 255")
        with self.assertRaisesRegex(generate.GenerateError, "ends early"):
            generate.read_pnm(path)

    def generate_into(self, name):
        out_dir = os.path.join(self.dir, name)
        code, out, err = self.run_main("jpeg-encode", out_dir, "--root", self.root, "--reference-tool", self.tool)
        self.assertEqual(code, 0, out + err)
        with open(os.path.join(out_dir, "encode.json"), encoding="utf-8") as f:
            return out_dir, json.load(f)

    def test_writes_encode_json(self):
        out_dir, manifest = self.generate_into("out")
        self.assertFalse(os.path.exists(os.path.join(out_dir, "manifest.json")))
        self.assertEqual(manifest["schemaVersion"], 1)
        self.assertEqual(manifest["reference"]["version"], "libjpeg-turbo 3.1.4.1")
        self.assertLessEqual({"library", "version", "compiler", "os"}, set(manifest["reference"]))
        files = [s["file"] for s in manifest["sources"]]
        self.assertEqual(files, sorted(files))
        self.assertEqual(sorted(files), sorted(f"cases/{n}" for n in os.listdir(os.path.join(out_dir, "cases"))))
        for entry in manifest["sources"]:
            self.assertEqual(set(entry), {"file", "sha256"})
            self.assertEqual(entry["sha256"], generate.file_sha256(os.path.join(out_dir, entry["file"])))
        ids = [c["id"] for c in manifest["cases"]]
        self.assertEqual(ids, sorted(ids))
        self.assertEqual(len(ids), len(set(ids)))
        self.assertEqual(sorted(f"references/{i}.jpg" for i in ids),
                         sorted(f"references/{n}" for n in os.listdir(os.path.join(out_dir, "references"))))
        with_metadata = 0
        for case in manifest["cases"]:
            allowed = {"id", "source", "quality", "subsampling", "mode", "metadata", "orientation", "expected", "sha256"}
            self.assertLessEqual(set(case), allowed, case["id"])
            self.assertEqual(case["expected"], f"references/{case['id']}.jpg")
            expected = os.path.join(out_dir, case["expected"])
            self.assertEqual(case["sha256"], generate.file_sha256(expected))
            _, _, tuple_type = pam_header(os.path.join(out_dir, case["source"]))
            self.assertEqual("subsampling" in case, tuple_type == "RGB", case["id"])
            with open(expected, "rb") as f:
                written = f.read()
            self.assertTrue(written.startswith(b"\xff\xd8"))
            arguments = written[2:].decode().split(" ")
            self.assertIn(f"--quality {case['quality']}", " ".join(arguments))
            self.assertIn(f"--mode {case['mode']}", " ".join(arguments))
            if "subsampling" in case:
                self.assertIn(f"--subsampling {case['subsampling']}", " ".join(arguments))
            self.assertEqual(arguments[-1], os.path.basename(case["source"]))
            if "metadata" in case:
                with_metadata += 1
                for kind, rel in case["metadata"].items():
                    self.assertIn(kind, ("exif", "xmp", "icc", "iptc"))
                    self.assertTrue(rel.startswith("cases/") and os.path.isfile(os.path.join(out_dir, rel)), rel)
                    self.assertIn(f"--{kind} {os.path.basename(rel)}", " ".join(arguments))
        self.assertEqual(with_metadata, 5)

    def test_verify_strict_on_every_case_field(self):
        out_dir, _ = self.generate_into("one")
        copy = os.path.join(self.dir, "two")
        shutil.copytree(out_dir, copy)
        code, out, err = self.run_main("jpeg-encode", "--verify", out_dir, copy)
        self.assertEqual(code, 0, out + err)
        path = os.path.join(copy, "encode.json")
        with open(path, encoding="utf-8") as f:
            manifest = json.load(f)
        changed = manifest["cases"][3]
        changed["quality"] += 1
        with open(path, "w", encoding="utf-8") as f:
            json.dump(manifest, f)
        code, out, err = self.run_main("jpeg-encode", "--verify", out_dir, copy)
        self.assertEqual(code, 1, out + err)
        self.assertIn(f"differs: {changed['id']}/quality", out.splitlines())

    def test_verify_strict_on_maths_log_and_simd_record(self):
        out_dir, _ = self.generate_into("one")
        copy = os.path.join(self.dir, "two")
        shutil.copytree(out_dir, copy)
        for root in (out_dir, copy):
            with open(os.path.join(root, "maths.log"), "w", encoding="utf-8") as f:
                f.write("log src/dsp/lossless_enc.c:280 40f0000000000000 40262e42fefa39ef\n")
            with open(os.path.join(root, "source.json"), "w", encoding="utf-8") as f:
                json.dump({"simdOnMatches": True, "simdOnChecked": "2026-12-05"}, f)
        with open(os.path.join(copy, "source.json"), "w", encoding="utf-8") as f:
            json.dump({"simdOnMatches": True, "simdOnChecked": "2026-12-07"}, f)
        code, out, err = self.run_main("jpeg-encode", "--verify", out_dir, copy)
        self.assertEqual(code, 0, out + err)

        with open(os.path.join(copy, "maths.log"), "a", encoding="utf-8") as f:
            f.write("pow src/enc/picture_csp_enc.c:113 0000000000000000 3fe999999999999a 00\n")
        with open(os.path.join(copy, "source.json"), "w", encoding="utf-8") as f:
            json.dump({"simdOnMatches": False}, f)
        code, out, err = self.run_main("jpeg-encode", "--verify", out_dir, copy)
        self.assertEqual(code, 1, out + err)
        self.assertIn("differs: maths.log", out.splitlines())
        self.assertIn("differs: source.json/simdOnMatches", out.splitlines())

        os.remove(os.path.join(copy, "maths.log"))
        code, out, err = self.run_main("jpeg-encode", "--verify", out_dir, copy)
        self.assertEqual(code, 1, out + err)
        self.assertIn("differs: maths.log", out.splitlines())

    def test_case_matrix(self):
        out_dir, manifest = self.generate_into("out")
        plain, metadata = set(), []
        for case in manifest["cases"]:
            width, height, tuple_type = pam_header(os.path.join(out_dir, case["source"]))
            size = (width, height) if (width, height) in ENCODE_SIZES else "photo"
            if size == "photo":
                self.assertEqual((width, height), (40, 70))
            columns = case.get("subsampling", "grayscale")
            if "metadata" in case:
                metadata.append(case)
            else:
                plain.add((size, case["quality"], columns, case["mode"]))
            exif = case.get("metadata", {}).get("exif")
            if exif is None:
                self.assertEqual(case["orientation"], 1, case["id"])
            else:
                with open(os.path.join(out_dir, exif), "rb") as f:
                    self.assertEqual(exif_orientation(f.read()), case["orientation"], case["id"])
        want = {(size, q, column, mode) for size in ENCODE_SIZES | {"photo"} for q in ENCODE_QUALITIES
                for column in ("4:4:4", "4:2:2", "4:2:0", "grayscale") for mode in ENCODE_MODES}
        self.assertEqual(plain, want)
        kinds = sorted(tuple(sorted(case["metadata"])) for case in metadata)
        self.assertEqual(kinds, sorted([("exif",), ("xmp",), ("icc",), ("iptc",), ("exif", "icc", "iptc", "xmp")]))
        for case in metadata:
            if "icc" in case["metadata"]:
                self.assertGreater(os.path.getsize(os.path.join(out_dir, case["metadata"]["icc"])), 65519)
        self.assertTrue(any(case["orientation"] != 1 for case in metadata))


APNG_STUB = """#!{python}
import json, os, sys
args = sys.argv[1:]
if args == ["--version"]:
    print("libpng 1.6.48+apng")
    sys.exit(0)
prefix = args[-1]
header = b"P7\\nWIDTH 1\\nHEIGHT 1\\nDEPTH 4\\nMAXVAL 65535\\nTUPLTYPE RGB_ALPHA\\nENDHDR\\n"
if args[0] == "--still":
    with open(args[1], "rb") as f:
        value = f.read()[0]
    with open(prefix + "-0.pam", "wb") as f:
        f.write(header + bytes([value]) * 8)
    print(json.dumps({"frames": 1, "fallback": True}))
    sys.exit(0)
if os.environ.get("STUB_APNG") == "fallback":
    with open(prefix + "-0.pam", "wb") as f:
        f.write(header + bytes(8))
    print(json.dumps({"frames": 1, "fallback": True}))
    sys.exit(0)
for i in range(2):
    with open(prefix + "-%d.pam" % i, "wb") as f:
        f.write(header + bytes([i]) * 8)
print(json.dumps({"frames": 2, "loopCount": 0, "delayTicks": [1000000, 500000]}))
"""


class ApngRecipeTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache")})
        patcher.start()
        self.addCleanup(patcher.stop)
        os.environ.pop("STUB_APNG", None)
        self.tool = os.path.join(self.dir, "stub-apng-reference")
        with open(self.tool, "w", encoding="utf-8") as f:
            f.write(APNG_STUB.replace("{python}", sys.executable))
        os.chmod(self.tool, 0o755)
        self.tree = os.path.join(self.dir, "tree")
        for sub in ("cases", "references"):
            os.makedirs(os.path.join(self.tree, sub))
        self.input = os.path.join(self.dir, "anim.png")
        with open(self.input, "wb") as f:
            f.write(b"\x89PNG-stub")

    def run_main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = generate.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def test_tools_line(self):
        for name in ("png-apng", "png-encode"):
            code, out, err = self.run_main(name, "--tools")
            self.assertEqual(code, 0, out + err)
            self.assertEqual(out, "cc=gcc c++ python3 curl git-lfs patch\n")

    def test_sources_from_source_json(self):
        entries = []
        for name, kind in (("libpng", "library"), ("apng-patch", "patch"), ("apngdis", "archive")):
            data = f"{name}-bytes".encode()
            path = os.path.join(self.dir, f"{name}.bin")
            with open(path, "wb") as f:
                f.write(data)
            entries.append({"name": name, "kind": kind, "url": "file://" + path, "sha256": sha256(data),
                            "size": len(data), "version": "1", "origin": "test", "licence": "test"})
        paths = generate.fetch_sources({"sources": entries})
        self.assertEqual(sorted(paths), ["apng-patch", "apngdis", "libpng"])
        for name, path in paths.items():
            with open(path, "rb") as f:
                self.assertEqual(f.read(), f"{name}-bytes".encode())
        entries[1]["sha256"] = "0" * 64
        with self.assertRaises(generate.GenerateError) as raised:
            generate.fetch_sources({"sources": entries})
        self.assertIn("apng-patch", str(raised.exception))

    def test_animated_case_fields(self):
        case = generate.apng_case(self.tool, "anim", self.input, self.tree)
        self.assertEqual(case["frames"], ["references/anim-0.pam", "references/anim-1.pam"])
        self.assertEqual(case["loopCount"], 0)
        self.assertEqual(case["delayTicks"], [1000000, 500000])
        self.assertEqual((case["outcome"], case["input"]), ("decode", "cases/anim.png"))
        self.assertNotIn("warnings", case)
        for rel in case["frames"]:
            self.assertTrue(os.path.isfile(os.path.join(self.tree, rel)), rel)
        self.assertEqual(generate.FORMATS["png-apng"]["tolerance"], "conformance/png")

    def test_fallback_case_fields(self):
        with mock.patch.dict(os.environ, {"STUB_APNG": "fallback"}):
            case = generate.apng_case(self.tool, "anim", self.input, self.tree)
        self.assertEqual(case["reference"], "references/anim-0.pam")
        self.assertEqual(case["warnings"], ["png.animation-ignored"])
        for field in ("frames", "loopCount", "delayTicks"):
            self.assertNotIn(field, case)
        with open(os.path.join(self.tree, case["reference"]), "rb") as f:
            self.assertEqual(case["referenceSha256"], sha256(f.read()))

    def test_verify_strict_on_frame_fields(self):
        directories = []
        for name, ticks in (("first", [1000000, 500000]), ("second", [1000000, 400000])):
            directory = os.path.join(self.dir, name)
            for sub in ("cases", "references"):
                os.makedirs(os.path.join(directory, sub))
            case = {"id": "anim", "input": "cases/anim.png", "sha256": "0" * 64, "outcome": "decode",
                    "frames": ["references/anim-0.pam"], "loopCount": 0, "delayTicks": ticks}
            manifest = {"schemaVersion": 1, "format": "png-apng", "toleranceId": "conformance/png", "cases": [case]}
            with open(os.path.join(directory, "manifest.json"), "w", encoding="utf-8") as f:
                json.dump(manifest, f)
            directories.append(directory)
        code, out, err = self.run_main("png-apng", "--verify", *directories)
        self.assertEqual(code, 1, out + err)
        self.assertEqual([line for line in out.splitlines() if line.startswith("differs: ")], ["differs: anim/delayTicks"])

    def test_verify_strict_on_simple_format_fields(self):
        base = {"id": "a", "input": "cases/a.ico", "sha256": "0" * 64, "outcome": "decode",
                "frames": ["references/a-0.pam"], "frameSizes": [[2, 2]], "pixelFormat": "Bgra8", "groups": ["ico"],
                "oracle": "generator", "oracleCheck": "libpng"}
        changes = {"pixelFormat": "Rgba8", "frameSizes": [[1, 1]], "groups": ["cur"], "oracle": None,
                   "oracleCheck": "stb"}
        for field, value in changes.items():
            directories = []
            for name in ("first", "second"):
                directory = os.path.join(self.dir, field, name)
                for sub in ("cases", "references"):
                    os.makedirs(os.path.join(directory, sub))
                case = dict(base)
                if name == "second":
                    if value is None:
                        del case[field]
                    else:
                        case[field] = value
                manifest = {"schemaVersion": 1, "format": "ico", "toleranceId": "conformance/ico", "cases": [case]}
                with open(os.path.join(directory, "manifest.json"), "w", encoding="utf-8") as f:
                    json.dump(manifest, f)
                directories.append(directory)
            code, out, err = self.run_main("ico", "--verify", *directories)
            self.assertEqual(code, 1, (field, out + err))
            self.assertEqual([line for line in out.splitlines() if line.startswith("differs: ")], [f"differs: a/{field}"],
                             field)

    def test_delay_ticks_rule(self):
        self.assertEqual(generate.delay_ticks(1, 0), 100_000)
        self.assertEqual(generate.delay_ticks(1, 3), 3_333_333)
        self.assertEqual(generate.delay_ticks(1, 256), 39_063)
        self.assertEqual(generate.delay_ticks(0, 0), 0)


APNGDIS_STUB = """#!{python}
import os, sys
src, prefix = sys.argv[1], sys.argv[2]
if os.environ.get("STUB_DIS_FAIL"):
    print("Error: frames not found")
    sys.exit(1)
for i in range(2):
    value = 9 if i == 1 and os.environ.get("STUB_DIS_DIFF") else i
    with open(os.path.join(os.path.dirname(src), prefix + "%d.png" % (i + 1)), "wb") as f:
        f.write(bytes([value]))
"""
APNG_GENERATOR_STUB = """#!{python}
import json, os, sys
out = sys.argv[2]
os.makedirs(out, exist_ok=True)
for name in ("anim", "seed1"):
    with open(os.path.join(out, name + ".png"), "wb") as f:
        f.write(name.encode())
with open(os.path.join(out, "cases.json"), "w") as f:
    json.dump([{"id": "anim", "expect": "animated"}, {"id": "seed1", "expect": "seed"}], f)
"""
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance"))
try:
    import apng_generate  # noqa: E402
except ImportError:
    apng_generate = None


class ApngGenerateTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.assertIsNotNone(apng_generate, "tools/conformance/apng_generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache")})
        patcher.start()
        self.addCleanup(patcher.stop)
        for name in ("STUB_APNG", "STUB_DIS_FAIL", "STUB_DIS_DIFF"):
            os.environ.pop(name, None)
        self.tools = {}
        for name, text in (("reference", APNG_STUB), ("apngdis", APNGDIS_STUB), ("generator", APNG_GENERATOR_STUB)):
            path = os.path.join(self.dir, f"stub-{name}")
            with open(path, "w", encoding="utf-8") as f:
                f.write(text.replace("{python}", sys.executable))
            os.chmod(path, 0o755)
            self.tools[name] = path
        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "png-apng"))

    def write_source(self, excluded=()):
        source = {"set": "commit", "byteCap": 1 << 20, "excluded": list(excluded), "sources": []}
        with open(os.path.join(self.root, "png-apng", "source.json"), "w", encoding="utf-8") as f:
            json.dump(source, f)

    def generate_into(self, name):
        out_dir = os.path.join(self.dir, name)
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = generate.main(["png-apng", out_dir, "--root", self.root, "--reference-tool", self.tools["reference"],
                                  "--apngdis-tool", self.tools["apngdis"], "--generator-tool", self.tools["generator"]])
        return out_dir, code, out.getvalue(), err.getvalue()

    def run_generator(self, name):
        out = os.path.join(self.dir, name)
        self.assertEqual(apng_generate.main(["--out", out]), 0)
        with open(os.path.join(out, "cases.json"), encoding="utf-8") as f:
            return out, {entry["id"]: entry for entry in json.load(f)}

    def test_matrix_ids(self):
        out, cases = self.run_generator("gen")
        pairs = [("gray", d) for d in (1, 2, 4, 8, 16)] + [("rgb", 8), ("rgb", 16)] + [("pal", d) for d in (1, 2, 4, 8)]
        pairs += [("graya", 8), ("graya", 16), ("rgba", 8), ("rgba", 16)]
        self.assertEqual(len(pairs), 15)
        animated = [i for i, e in cases.items() if e["expect"] == "animated"]
        for colour, depth in pairs:
            for interlace in ("", "-i"):
                prefix = f"{colour}-{depth}{interlace}-"
                self.assertTrue(any(i.startswith(prefix) and i[len(prefix):].split("-")[0] in ("none", "background",
                                                                                               "previous")
                                    for i in animated), prefix)
        for depth in (8, 16):
            for dispose in ("none", "background", "previous"):
                for blend in ("source", "over"):
                    self.assertIn(f"rgba-{depth}-{dispose}-{blend}", animated)
        self.assertTrue(any(i.endswith("-idat-out") for i in animated))
        self.assertTrue(any(i.endswith("-one") for i in animated))
        for case_id in ("edge-1x1", "plays-3", "den-0", "den-256"):
            self.assertEqual(cases[case_id]["expect"], "animated", case_id)
        self.assertEqual(cases["fuzz-worst"]["expect"], "seed")
        defects = ("position", "length-fctl", "length-fdat", "crc-actl", "crc-fctl", "range-field", "range-region",
                   "range-frame0", "range-op", "sequence", "count-over", "count-under", "data-missing")
        for defect in defects:
            self.assertEqual(cases[f"fallback-{defect}"], {"id": f"fallback-{defect}", "expect": "fallback",
                                                           "defect": defect})
        self.assertEqual(sorted(name[:-4] for name in os.listdir(out) if name.endswith(".png")), sorted(cases))

    def test_count_defects_follow_the_spec(self):
        out, _ = self.run_generator("counts")
        for defect, compare in (("count-over", self.assertGreater), ("count-under", self.assertLess)):
            data = Path(out, f"fallback-{defect}.png").read_bytes()
            at, fctls, declared = 8, 0, None
            while at + 12 <= len(data):
                length = int.from_bytes(data[at:at + 4], "big")
                kind = data[at + 4:at + 8]
                if kind == b"acTL":
                    declared = int.from_bytes(data[at + 8:at + 12], "big")
                fctls += kind == b"fcTL"
                at += 12 + length
            compare(fctls, declared, defect)

    def test_deterministic(self):
        first, _ = self.run_generator("first")
        second, _ = self.run_generator("second")
        self.assertEqual(sorted(os.listdir(first)), sorted(os.listdir(second)))
        for name in os.listdir(first):
            with open(os.path.join(first, name), "rb") as a, open(os.path.join(second, name), "rb") as b:
                self.assertEqual(a.read(), b.read(), name)

    def test_crosscheck_reports_difference(self):
        self.write_source()
        out_dir, code, out, err = self.generate_into("agree")
        self.assertEqual(code, 0, out + err)
        manifest = generate.load_manifest(out_dir)
        self.assertEqual([c["id"] for c in manifest["cases"]], ["anim"])
        self.assertEqual(sorted(os.listdir(os.path.join(out_dir, "cases"))), ["anim.png"])

        with mock.patch.dict(os.environ, {"STUB_DIS_DIFF": "1"}):
            out_dir, code, out, err = self.generate_into("differ")
        self.assertEqual(code, 1, out + err)
        self.assertIn("::error::anim frame 1 differs from apngdis at (0, 0)", err)
        self.assertFalse(os.path.exists(out_dir))

        self.write_source(excluded=[{"id": "anim", "reason": "apngdis cannot read it"}])
        with mock.patch.dict(os.environ, {"STUB_DIS_FAIL": "1"}):
            out_dir, code, out, err = self.generate_into("excluded")
        self.assertEqual(code, 0, out + err)
        self.assertIn("::notice::anim excluded: apngdis cannot read it", out)
        self.assertEqual([c["id"] for c in generate.load_manifest(out_dir)["cases"]], ["anim"])


def png_chunk(kind, body):
    return len(body).to_bytes(4, "big") + kind + body + zlib.crc32(kind + body).to_bytes(4, "big")


def png_file(level, fdat_level=None):
    """A 2x2 RGBA8 APNG of two frames whose IDAT and fdAT data are deflated at the given levels."""
    rows = b"".join(b"\0" + bytes(range(y * 8, y * 8 + 8)) for y in range(2))
    ihdr = png_chunk(b"IHDR", (2).to_bytes(4, "big") * 2 + bytes([8, 6, 0, 0, 0]))
    actl = png_chunk(b"acTL", (2).to_bytes(4, "big") + bytes(4))
    fctl = [png_chunk(b"fcTL", seq.to_bytes(4, "big") + (2).to_bytes(4, "big") * 2 + bytes(8) + bytes([0, 1, 0, 0, 0, 0]))
            for seq in (0, 1)]
    idat = png_chunk(b"IDAT", zlib.compress(rows, level))
    fdat = png_chunk(b"fdAT", (2).to_bytes(4, "big") + zlib.compress(rows[::-1], level if fdat_level is None else fdat_level))
    return b"\x89PNG\r\n\x1a\n" + ihdr + actl + fctl[0] + idat + fctl[1] + fdat + png_chunk(b"IEND", b"")


class PngEncodeRecipeTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.tree = os.path.join(self.dir, "tree")
        for sub in ("cases", "references"):
            os.makedirs(os.path.join(self.tree, sub))

    def test_case_cap(self):
        source = {"byteCap": 4 * 1024 * 1024}
        generate.check_caps("png-encode", source, self.tree, 600, self.dir)
        with self.assertRaises(generate.GenerateError) as raised:
            generate.check_caps("png-encode", source, self.tree, 601, self.dir)
        self.assertEqual(str(raised.exception), "::error::png-encode holds 601 cases (cap 600)")

        with open(os.path.join(self.tree, "cases", "big.pam"), "wb") as f:
            f.write(bytes(4 * 1024 * 1024))
        generate.check_caps("png-encode", source, self.tree, 600, self.dir)
        with open(os.path.join(self.tree, "references", "one.png"), "wb") as f:
            f.write(b"x")
        with self.assertRaises(generate.GenerateError) as raised:
            generate.check_caps("png-encode", source, self.tree, 600, self.dir)
        self.assertEqual(str(raised.exception), f"::error::generated directory is {4 * 1024 * 1024 + 1} bytes; "
                                                f"byteCap is {4 * 1024 * 1024}")

    def test_hash_modes(self):
        paths = []
        for name, level, fdat_level in (("fast", 1, 1), ("best", 9, 0), ("other", 9, 9)):
            path = os.path.join(self.dir, f"{name}.png")
            with open(path, "wb") as f:
                f.write(png_file(level, fdat_level))
            paths.append(path)
        fast, best, _ = paths
        with open(fast, "rb") as f:
            self.assertEqual(generate.hash_case(fast, "file"), sha256(f.read()))
        self.assertNotEqual(generate.hash_case(fast, "file"), generate.hash_case(best, "file"))
        self.assertEqual(generate.hash_case(fast, "inflated"), generate.hash_case(best, "inflated"))

        rows = b"".join(b"\0" + bytes(range(y * 8, y * 8 + 8)) for y in range(2))
        with open(fast, "rb") as f:
            data = f.read()
        inflated, at = bytearray(data[:8]), 8
        while at < len(data):
            length, kind = int.from_bytes(data[at : at + 4], "big"), data[at + 4 : at + 8]
            if kind == b"IDAT":
                inflated += b"IDAT" + rows
            elif kind == b"fdAT":
                inflated += b"fdAT" + rows[::-1]
            else:
                inflated += data[at : at + 12 + length]
            at += 12 + length
        self.assertEqual(generate.hash_case(fast, "inflated"), sha256(bytes(inflated)))

        actl = png_chunk(b"acTL", (2).to_bytes(4, "big") + bytes(4))
        changed = data.replace(actl, png_chunk(b"acTL", (2).to_bytes(4, "big") + (3).to_bytes(4, "big")))
        self.assertNotEqual(changed, data)
        path = os.path.join(self.dir, "changed.png")
        with open(path, "wb") as f:
            f.write(changed)
        self.assertNotEqual(generate.hash_case(path, "inflated"), generate.hash_case(fast, "inflated"))
        with self.assertRaises(generate.GenerateError):
            generate.hash_case(fast, "deflated")

    def test_forced_forms(self):
        # Gray 0 and 255 at 8 bits: every gray depth, every palette depth and the 8-bit wider forms.
        two = [[(0, 0, 0, 255), (255, 255, 255, 255)]]
        self.assertEqual(generate.png_forms(two, 8), [("Gray", 1), ("Gray", 2), ("Gray", 4), ("Gray", 8), ("Palette", 1),
                                                     ("Palette", 2), ("Palette", 4), ("Palette", 8), ("Rgb", 8),
                                                     ("GrayAlpha", 8), ("Rgba", 8)])
        # 85 is on the 2-bit grid, not the 1-bit one.
        self.assertNotIn(("Gray", 1), generate.png_forms([[(85, 85, 85, 255)]], 8))
        self.assertIn(("Gray", 2), generate.png_forms([[(85, 85, 85, 255)]], 8))
        # A transparent key colour keeps gray and RGB; partial alpha drops them.
        keyed = [[(9, 9, 9, 0), (200, 200, 200, 255)]]
        self.assertIn(("Gray", 8), generate.png_forms(keyed, 8))
        self.assertNotIn(("Gray", 8), generate.png_forms([[(9, 9, 9, 0), (9, 9, 9, 255)]], 8))
        self.assertNotIn(("Rgb", 8), generate.png_forms([[(1, 2, 3, 128)]], 8))
        # Two transparent colours: no key.
        self.assertNotIn(("Rgb", 8), generate.png_forms([[(1, 2, 3, 0), (4, 5, 6, 0)]], 8))
        # 16-bit samples that are not multiples of 257: only the 16-bit forms; frames count together.
        wide = [[(1000, 2000, 3000, 65535)], [(1, 1, 1, 65535)]]
        self.assertEqual(generate.png_forms(wide, 16), [("Rgb", 16), ("Rgba", 16)])
        many = [[(i, i // 2, 0, 255) for i in range(256)] + [(0, 1, 2, 255)]]
        self.assertFalse([f for f in generate.png_forms(many, 8) if f[0] == "Palette"])

    def test_format_holds(self):
        gray = [[(5, 5, 5, 255)]]
        self.assertEqual([f for f in generate.PNG_ENCODE_FORMATS if generate.png_holds(gray, 8, f)],
                         list(generate.PNG_ENCODE_FORMATS))
        alpha = [[(5, 6, 7, 128)]]
        self.assertEqual([f for f in generate.PNG_ENCODE_FORMATS if generate.png_holds(alpha, 8, f)],
                         ["Rgba8", "Rgba16", "Bgra8", "Bgra16"])
        self.assertEqual([f for f in generate.PNG_ENCODE_FORMATS if generate.png_holds([[(257, 514, 0, 65535)]], 16, f)],
                         ["Rgb8", "Rgb16", "Rgba8", "Rgba16", "Bgra8", "Bgra16"])
        self.assertEqual([f for f in generate.PNG_ENCODE_FORMATS if generate.png_holds([[(1, 1, 1, 65535)]], 16, f)],
                         ["Gray16", "GrayAlpha16", "Rgb16", "Rgba16", "Bgra16"])



def gif_lzw_literal(indices, minimum_code_size):
    """LZW data that sends a clear code before every index, so the code width never grows: (code size byte, data)."""
    clear, end = 1 << minimum_code_size, (1 << minimum_code_size) + 1
    width = minimum_code_size + 1
    codes = [c for index in indices for c in (clear, index)] + [end]
    bits = sum(code << (width * i) for i, code in enumerate(codes))
    data = bits.to_bytes((width * len(codes) + 7) // 8, "little")
    return bytes([minimum_code_size]) + bytes([len(data)]) + data + b"\x00"


def gif_two_frames():
    """2x2: global table black, red, green, blue; frame 0 indices 1, 2, 3, 0 with disposal 1; frame 1 one pixel at
    (1, 1) of index 2."""
    header = b"GIF89a" + (2).to_bytes(2, "little") + (2).to_bytes(2, "little") + bytes([0xF1, 0, 0])
    table = bytes([0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255])
    gce = bytes([0x21, 0xF9, 4, 1 << 2, 0, 0, 0, 0])
    frame0 = b"\x2c" + bytes(4) + (2).to_bytes(2, "little") + (2).to_bytes(2, "little") + b"\x00"
    frame1 = b"\x2c" + (1).to_bytes(2, "little") * 2 + (1).to_bytes(2, "little") * 2 + b"\x00"
    return (header + table + gce + frame0 + gif_lzw_literal([1, 2, 3, 0], 2) + gce + frame1
            + gif_lzw_literal([2], 2) + b"\x3b")


class GifRecipeTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache")})
        patcher.start()
        self.addCleanup(patcher.stop)

    def run_main(self, *argv):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = generate.main(list(argv))
        return code, out.getvalue(), err.getvalue()

    def test_tools_line(self):
        for name in ("gif", "gif-encode"):
            code, out, err = self.run_main(name, "--tools")
            self.assertEqual(code, 0, out + err)
            self.assertEqual(out, "cc=gcc python3 curl git-lfs\n")

    def test_build_only_names_both_recipes(self):
        code, out, err = self.run_main("jpeg", "--build-only")
        self.assertEqual(code, 2, out + err)
        self.assertIn("--build-only builds the libpng-apng, libnsgif-giflib, libwebp, libwebp-optroutines, libnsbmp, "
                      "libnsbmp-libpng, stb, netpbm, qoi or libtiff recipe; jpeg does not use it", err)

    def test_sources_pinned(self):
        entries = []
        for name in ("libnsgif", "giflib"):
            data = f"{name}-bytes".encode()
            path = os.path.join(self.dir, f"{name}.tar.gz")
            with open(path, "wb") as f:
                f.write(data)
            entries.append({"name": name, "kind": "library", "url": "file://" + path, "sha256": sha256(data),
                            "size": len(data), "version": "1", "origin": "test", "licence": "MIT"})
        paths = generate.libnsgif_giflib_sources({"set": "commit", "sources": entries})
        self.assertEqual(sorted(paths), ["giflib", "libnsgif"])
        for name, path in paths.items():
            with open(path, "rb") as f:
                self.assertEqual(f.read(), f"{name}-bytes".encode())
        entries[1]["sha256"] = "0" * 64
        with self.assertRaises(generate.GenerateError) as raised:
            generate.libnsgif_giflib_sources({"sources": entries})
        self.assertIn("giflib", str(raised.exception))
        with self.assertRaises(generate.GenerateError):
            generate.libnsgif_giflib_sources({"sources": entries[:1]})


CONFORMANCE_TOOLS = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance")
GIF_PROBES = (
    "d7-a-notrans-global", "d7-a-notrans-noglobal", "d7-a-trans", "d7-b-previous-first", "d7-b-disposal-4",
    "d7-b-disposal-5", "d7-b-disposal-6", "d7-b-disposal-7", "d7-c-zero-width", "d7-c-zero-height", "d7-c-tiny-screen",
    "d7-d1-first-outside", "d7-d1-87a-not-screen", "d7-d2-later-outside", "d7-d3-zero-side", "d7-e-no-table",
    "d7-f-index-past", "d7-f-transparent-past", "d7-g-code-size-0", "d7-g-code-size-9", "d7-g-code-size-10",
    "d7-g-code-size-11", "d7-g-code-size-12", "d7-g-code-size-255", "d7-h-early-end", "d7-h-invalid-code",
    "d7-h-data-past-end", "d7-i-version-88a", "d7-i-version-90a", "d7-j-unknown-block", "d7-k-netscape-0",
    "d7-k-netscape-1", "d7-k-netscape-3", "d7-k-animexts-3", "d7-l-gce-no-image", "d7-l-plain-text",
    "d7-m-in-extension", "d7-m-in-local-table", "d7-m-before-code-size", "d7-m-in-data", "d7-m-partial-sub-block",
)


class GifProbeTests(unittest.TestCase):
    def setUp(self):
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)

    def probes(self, name):
        out = os.path.join(self.dir, name)
        result = subprocess.run([sys.executable, os.path.join(CONFORMANCE_TOOLS, "gif_generate.py"), "--out", out,
                                 "--probes"], capture_output=True, text=True, timeout=120)
        self.assertEqual(result.returncode, 0, result.stderr)
        return out

    def test_probe_ids(self):
        out = self.probes("probes")
        with open(os.path.join(out, "cases.json"), encoding="utf-8") as f:
            cases = json.load(f)
        self.assertEqual(sorted(c["id"] for c in cases), sorted(GIF_PROBES))
        self.assertEqual(len(GIF_PROBES), 41)
        for probe in GIF_PROBES:
            self.assertTrue(os.path.isfile(os.path.join(out, f"{probe}.gif")), probe)
        self.assertEqual(sorted(os.listdir(out)), sorted([f"{p}.gif" for p in GIF_PROBES] + ["cases.json"]))

    def test_deterministic(self):
        first, second = self.probes("first"), self.probes("second")
        self.assertEqual(sorted(os.listdir(first)), sorted(os.listdir(second)))
        for name in os.listdir(first):
            with open(os.path.join(first, name), "rb") as a, open(os.path.join(second, name), "rb") as b:
                self.assertEqual(a.read(), b.read(), name)


class GifRecordTests(unittest.TestCase):
    def test_decision7_record_complete(self):
        with open(os.path.join(CONFORMANCE_TOOLS, "gif_decision7.json"), encoding="utf-8") as f:
            record = json.load(f)
        self.assertEqual(set(record), {"a", "b", "c", "d1", "d2", "d3", "e", "f", "g", "h", "i", "j", "k", "l", "m"})
        for row, entry in record.items():
            self.assertTrue(entry.get("expected"), row)
            self.assertTrue(entry.get("libnsgif"), row)
            self.assertRegex(entry.get("source", ""), r"^src/[a-z_]+\.c:[a-z_0-9]+$", row)
            self.assertIn(entry.get("verdict"), ("as expected", "excluded", "owner"), row)
        loop_max = record["k"]["loopMax"]
        self.assertEqual(set(loop_max), {"none", "0", "1", "3"})
        for value in loop_max.values():
            self.assertIs(type(value), int)
        self.assertIs(type(record["k"]["delayIsStored"]), bool)


# The GIF stubs read the test's spec file (STUB_GIF_SPEC): the generator's cases, libnsgif's answer per case and
# giflib's answer per case. Every PAM a stub writes holds one colour per frame.
GIF_GENERATOR_STUB = """#!{python}
import json, os, sys
out = sys.argv[2]
os.makedirs(out, exist_ok=True)
with open(os.environ["STUB_GIF_SPEC"]) as f:
    spec = json.load(f)
for entry in spec["cases"]:
    with open(os.path.join(out, entry["id"] + ".gif"), "wb") as f:
        f.write(entry["id"].encode())
with open(os.path.join(out, "cases.json"), "w") as f:
    json.dump(spec["cases"], f)
"""
GIF_TOOL_STUB = """#!{python}
import json, os, sys
args = sys.argv[1:]
if args == ["--version"]:
    print("{version}")
    sys.exit(0)
with open(os.environ["STUB_GIF_SPEC"]) as f:
    answer = json.load(f)["{tool}"][os.path.basename(args[0])[:-4]]
if answer.get("exit"):
    sys.stderr.write(answer["message"] + "\\n")
    sys.exit(answer["exit"])
for k, (width, height) in enumerate(answer["sizes"]):
    header = "P7\\nWIDTH %d\\nHEIGHT %d\\nDEPTH 4\\nMAXVAL 65535\\nTUPLTYPE RGB_ALPHA\\nENDHDR\\n" % (width, height)
    pixel = b"".join(v.to_bytes(2, "big") for v in answer["colours"][k])
    with open("%s-%d.pam" % (args[1], k), "wb") as f:
        f.write(header.encode() + pixel * (width * height))
print(json.dumps(answer["report"]))
"""
RED16, GREEN16 = [65535, 0, 0, 65535], [0, 65535, 0, 65535]


class GifGenerateTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.tools = {}
        for name, text in (("generator", GIF_GENERATOR_STUB),
                           ("reference", GIF_TOOL_STUB.replace("{tool}", "nsgif").replace("{version}", "libnsgif 1.0.0")),
                           ("check", GIF_TOOL_STUB.replace("{tool}", "giflib").replace("{version}", "giflib 5.2.2"))):
            path = os.path.join(self.dir, f"stub-{name}")
            with open(path, "w", encoding="utf-8") as f:
                f.write(text.replace("{python}", sys.executable))
            os.chmod(path, 0o755)
            self.tools[name] = path
        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "gif"))
        self.record = os.path.join(self.dir, "decision7.json")
        with open(self.record, "w", encoding="utf-8") as f:
            json.dump({"k": {"loopMax": {"none": 1, "0": 0, "1": 1, "3": 3}, "delayIsStored": True}}, f)
        patcher = mock.patch.object(generate, "GIF_DECISION7", self.record)
        patcher.start()
        self.addCleanup(patcher.stop)

    def write_source(self, excluded=(), cap=2097152):
        with open(os.path.join(self.root, "gif", "source.json"), "w", encoding="utf-8") as f:
            json.dump({"set": "commit", "byteCap": cap, "excluded": list(excluded), "sources": []}, f)

    @staticmethod
    def spec():
        """Three cases: an animation whose fields agree, a damaged still, and a file libnsgif refuses."""
        return {
            "cases": [
                {"id": "anim", "loopField": 3, "delaysCs": [0, 1, 65535], "frames": 3, "expect": "decode", "warnings": []},
                {"id": "still", "loopField": None, "delaysCs": [0], "frames": 1, "expect": "decode",
                 "warnings": ["gif.truncated"]},
                {"id": "bad", "loopField": None, "delaysCs": [], "frames": 0, "expect": "refuse", "warnings": []},
            ],
            "nsgif": {
                "anim": {"sizes": [[2, 2]] * 3, "colours": [RED16] * 3,
                         "report": {"frames": 3, "width": 2, "height": 2, "loopMax": 3, "delaysCs": [0, 1, 65535],
                                    "frameErrors": []}},
                "still": {"sizes": [[2, 2]], "colours": [GREEN16],
                          "report": {"frames": 1, "width": 2, "height": 2, "loopMax": 1, "delaysCs": [0],
                                     "frameErrors": [0]}},
                "bad": {"exit": 2, "message": "libnsgif: the file holds no frame"},
            },
            "giflib": {
                "anim": {"sizes": [[1, 1]] * 3, "colours": [RED16] * 3,
                         "report": {"frames": 3, "regions": [[1, 1, 1, 1]] * 3, "xmpSha256": None, "iccSha256": None}},
                "still": {"exit": 2, "message": "giflib: Failed to read from given file"},
                "bad": {"exit": 2, "message": "giflib: No Image Descriptor detected"},
            },
        }

    def generate_into(self, name, spec):
        path = os.path.join(self.dir, f"{name}.json")
        with open(path, "w", encoding="utf-8") as f:
            json.dump(spec, f)
        out_dir = os.path.join(self.dir, name)
        out, err = io.StringIO(), io.StringIO()
        with mock.patch.dict(os.environ, {"STUB_GIF_SPEC": path}), contextlib.redirect_stdout(out), \
                contextlib.redirect_stderr(err):
            code = generate.main(["gif", out_dir, "--root", self.root, "--reference-tool", self.tools["reference"],
                                  "--check-tool", self.tools["check"], "--generator-tool", self.tools["generator"]])
        return out_dir, code, out.getvalue(), err.getvalue()

    def test_matrix_groups(self):
        out = os.path.join(self.dir, "matrix")
        result = subprocess.run([sys.executable, os.path.join(CONFORMANCE_TOOLS, "gif_generate.py"), "--out", out],
                                capture_output=True, text=True, timeout=300)
        self.assertEqual(result.returncode, 0, result.stderr)
        with open(os.path.join(out, "cases.json"), encoding="utf-8") as f:
            ids = [c["id"] for c in json.load(f)]
        for prefix in ("table-global-", "table-local-", "seq-h", "interlace-h", "dispose-", "region-edge-", "region-1x1",
                       "outside-partly", "outside-wholly", "codesize-growth-12", "clear-mid", "no-leading-clear",
                       "version-87a", "version-89a", "loop-none", "loop-0", "loop-3", "delay-0", "delay-1",
                       "delay-65535", "xmp-trailer", "xmp-no-trailer", "icc", "warn-truncated",
                       "warn-corrupt-frame-data", "warn-unknown-block"):
            self.assertTrue(any(i.startswith(prefix) for i in ids), prefix)
        for first in range(8):
            for second in range(8):
                for flag in (0, 1):
                    self.assertIn(f"dispose-{first}-{second}-t{flag}", ids)
        for kind in ("global", "local"):
            for entries in (2, 4, 8, 16, 32, 64, 128, 256):
                self.assertIn(f"table-{kind}-{entries}", ids)
        for height in (*range(1, 10), 33):
            self.assertIn(f"seq-h{height}", ids)
            self.assertIn(f"interlace-h{height}", ids)
        for probe in GIF_PROBES:
            self.assertIn(probe, ids)
        self.assertEqual(len(ids), len(set(ids)))
        self.assertEqual(sorted(name[:-4] for name in os.listdir(out) if name.endswith(".gif")), sorted(ids))

    def test_crosscheck(self):
        self.write_source()
        out_dir, code, out, err = self.generate_into("agree", self.spec())
        self.assertEqual(code, 0, out + err)
        self.assertIn("::notice::still giflib refused: Failed to read from given file", out)
        self.assertEqual([c["id"] for c in generate.load_manifest(out_dir)["cases"]], ["anim", "bad", "still"])

        spec = self.spec()
        spec["giflib"]["anim"]["colours"][0] = GREEN16
        out_dir, code, out, err = self.generate_into("differ", spec)
        self.assertEqual(code, 1, out + err)
        self.assertIn("::error::anim frame 0 differs from giflib at (1, 1)", err)
        self.assertFalse(os.path.exists(out_dir))

        self.write_source(excluded=[{"id": "anim", "reason": "libnsgif differs on purpose"}])
        out_dir, code, out, err = self.generate_into("excluded", spec)
        self.assertEqual(code, 0, out + err)
        self.assertIn("::notice::anim excluded: libnsgif differs on purpose", out)
        self.assertEqual([c["id"] for c in generate.load_manifest(out_dir)["cases"]], ["bad", "still"])
        self.assertNotIn("anim.gif", os.listdir(os.path.join(out_dir, "cases")))

    def test_fields_agree(self):
        self.write_source()
        spec = self.spec()
        spec["nsgif"]["anim"]["report"]["loopMax"] = 4
        out_dir, code, out, err = self.generate_into("loop", spec)
        self.assertEqual(code, 1, out + err)
        self.assertIn("::error::anim loop field", err)

        spec = self.spec()
        spec["nsgif"]["anim"]["report"]["delaysCs"] = [0, 2, 65535]
        out_dir, code, out, err = self.generate_into("delays", spec)
        self.assertEqual(code, 1, out + err)
        self.assertIn("::error::anim delays", err)

        # A frame libnsgif fails is a reference only where the truth names damage: "still" expects gif.truncated.
        spec = self.spec()
        spec["nsgif"]["anim"]["report"]["frameErrors"] = [1]
        out_dir, code, out, err = self.generate_into("frame-error", spec)
        self.assertEqual(code, 1, out + err)
        self.assertIn("::error::anim: libnsgif fails frames [1] where the generator expects no damage", err)

        out_dir, code, out, err = self.generate_into("agree", self.spec())
        self.assertEqual(code, 0, out + err)
        cases = {c["id"]: c for c in generate.load_manifest(out_dir)["cases"]}
        self.assertEqual(cases["anim"]["loopCount"], 4)
        self.assertEqual(cases["anim"]["delayTicks"], [0, 100000, 6553500000])
        self.assertEqual(cases["anim"]["frames"], [f"references/anim-{k}.pam" for k in range(3)])
        self.assertEqual(cases["still"]["reference"], "references/still-0.pam")
        self.assertEqual(cases["still"]["warnings"], ["gif.truncated"])
        self.assertNotIn("loopCount", cases["still"])
        self.assertEqual(cases["bad"]["outcome"], "refuse")
        self.assertEqual(cases["bad"]["referenceMessage"], "libnsgif: the file holds no frame")
        self.assertEqual([generate.gif_loop_count(f) for f in (None, 0, 3)], [1, 0, 4])

    def test_byte_cap_and_pending(self):
        self.write_source()
        out_dir, code, out, err = self.generate_into("pending", self.spec())
        self.assertEqual(code, 0, out + err)
        for case in generate.load_manifest(out_dir)["cases"]:
            if case["outcome"] == "decode":
                self.assertEqual(case["pending"], "docs/dforge/registers/2026-12-03-gif-codec.md#1", case["id"])
            else:
                self.assertNotIn("pending", case, case["id"])

        spec = self.spec()
        spec["nsgif"]["anim"]["sizes"] = [[300, 300]] * 3
        spec["nsgif"]["anim"]["report"].update(width=300, height=300)
        out_dir, code, out, err = self.generate_into("big", spec)
        self.assertEqual(code, 1, out + err)
        self.assertIn("::error::conformance/gif: generated directory is", err)
        self.assertIn("byteCap is 2097152", err)
        self.assertFalse(os.path.exists(out_dir))


@unittest.skipUnless(os.environ.get("GIF_TOOLS_DIR"), "GIF_TOOLS_DIR names no directory of built GIF tools")
class GifToolTests(unittest.TestCase):
    def setUp(self):
        self.tools = os.environ["GIF_TOOLS_DIR"]
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.input = os.path.join(self.dir, "two.gif")
        with open(self.input, "wb") as f:
            f.write(gif_two_frames())

    def tool(self, name, *argv):
        return subprocess.run([os.path.join(self.tools, name), *argv], capture_output=True, text=True, timeout=60)

    @staticmethod
    def pixel(path, x, y, width=2):
        data = generate.pam_pixels(path)
        at = (y * width + x) * 8
        return tuple(int.from_bytes(data[at + 2 * c : at + 2 * c + 2], "big") for c in range(4))

    def test_reference_and_check_on_two_frames(self):
        result = self.tool("gif_reference", self.input, os.path.join(self.dir, "ref"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(json.loads(result.stdout)["frames"], 2)
        frame1 = os.path.join(self.dir, "ref-1.pam")
        self.assertEqual(self.pixel(frame1, 1, 1), (0, 65535, 0, 65535))
        self.assertEqual(self.pixel(frame1, 0, 0), (65535, 0, 0, 65535))

        result = self.tool("gif_check", self.input, os.path.join(self.dir, "check"))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(json.loads(result.stdout)["regions"], [[0, 0, 2, 2], [1, 1, 1, 1]])

    def test_versions(self):
        self.assertTrue(self.tool("gif_reference", "--version").stdout.startswith("libnsgif "))
        self.assertEqual(self.tool("gif_check", "--version").stdout, "giflib 5.2.2\n")


GIF_ENCODE_SOURCES_STUB = """#!{python}
import json, os, sys
out = sys.argv[sys.argv.index("--out") + 1]
os.makedirs(out, exist_ok=True)
def pam(name, rgba):
    with open(os.path.join(out, name), "wb") as f:
        f.write(b"P7\\nWIDTH 1\\nHEIGHT 1\\nDEPTH 4\\nMAXVAL 255\\nTUPLTYPE RGB_ALPHA\\nENDHDR\\n" + bytes(rgba))
pam("metadata-0.pam", [255, 0, 0, 255])
pam("two-colour-0.pam", [0, 255, 0, 200])
for name, data in (("icc.icc", b"profile"), ("xmp.xml", b"<x/>")):
    with open(os.path.join(out, name), "wb") as f:
        f.write(data)
with open(os.path.join(out, "sources.json"), "w") as f:
    json.dump([{"name": "metadata", "frames": ["metadata-0.pam"], "delaysMs": [0], "icc": "icc.icc", "xmp": "xmp.xml"},
               {"name": "two-colour", "frames": ["two-colour-0.pam"], "delaysMs": [0], "icc": None, "xmp": None}], f)
"""
GIF_ENCODE_HOST_STUB = """#!{python}
import json, os, sys
args = sys.argv[1:]
if args == ["--version"]:
    print("10.0.0")
    sys.exit(0)
with open(os.environ["STUB_GIF_SPEC"]) as f:
    spec = json.load(f)
if args[0] == "encode":
    with open(args[1]) as f:
        case_id = json.load(f)["id"]
    with open(args[2], "wb") as f:
        f.write(b"GIF89a" + case_id.encode() + (b"\\0" * (4 * 1024 * 1024) if spec.get("big") else b""))
    sys.exit(0)
answer = spec["host"][os.path.basename(args[1])[:-4]]
for k, (width, height) in enumerate(answer["sizes"]):
    header = "P7\\nWIDTH %d\\nHEIGHT %d\\nDEPTH 4\\nMAXVAL 65535\\nTUPLTYPE RGB_ALPHA\\nENDHDR\\n" % (width, height)
    with open("%s-%d.pam" % (args[2], k), "wb") as f:
        f.write(header.encode() + b"".join(v.to_bytes(2, "big") for v in answer["colours"][k]) * (width * height))
print(json.dumps(answer["report"]))
"""


class GifEncodeGenerateTests(unittest.TestCase):
    XMP = hashlib.sha256(b"<x/>").hexdigest()
    ICC = hashlib.sha256(b"profile").hexdigest()

    def setUp(self):
        self.assertIsNotNone(generate, "tools/conformance/generate.py does not import")
        self.dir = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.tools = {}
        for name, text in (("generator", GIF_ENCODE_SOURCES_STUB), ("host", GIF_ENCODE_HOST_STUB),
                           ("reference", GIF_TOOL_STUB.replace("{tool}", "nsgif").replace("{version}", "libnsgif 1.0.0")),
                           ("check", GIF_TOOL_STUB.replace("{tool}", "giflib").replace("{version}", "giflib 5.2.2"))):
            path = os.path.join(self.dir, f"stub-{name}")
            with open(path, "w", encoding="utf-8") as f:
                f.write(text.replace("{python}", sys.executable))
            os.chmod(path, 0o755)
            self.tools[name] = path
        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "gif-encode"))
        with open(os.path.join(self.root, "gif-encode", "source.json"), "w", encoding="utf-8") as f:
            json.dump({"set": "commit", "byteCap": 4194304, "excluded": [], "sources": []}, f)

    def spec(self):
        """The two stub sources decoded as written: metadata a red pixel with its XMP and ICC, two-colour a green one."""
        red = {"sizes": [[1, 1]], "colours": [RED16]}
        green = {"sizes": [[1, 1]], "colours": [GREEN16]}
        return {
            "host": {"metadata": dict(red, report={"frames": 1, "xmpSha256": self.XMP, "iccSha256": self.ICC}),
                     "two-colour": dict(green, report={"frames": 1, "xmpSha256": None, "iccSha256": None})},
            "nsgif": {"metadata": dict(red, report={"frames": 1, "frameErrors": []}),
                      "two-colour": dict(green, report={"frames": 1, "frameErrors": []})},
            "giflib": {"metadata": dict(red, report={"frames": 1, "xmpSha256": self.XMP, "iccSha256": self.ICC}),
                       "two-colour": dict(green, report={"frames": 1, "xmpSha256": None, "iccSha256": None})},
        }

    def generate_into(self, spec):
        path = os.path.join(self.dir, "spec.json")
        with open(path, "w", encoding="utf-8") as f:
            json.dump(spec, f)
        out_dir = os.path.join(self.dir, "out")
        shutil.rmtree(out_dir, ignore_errors=True)
        out, err = io.StringIO(), io.StringIO()
        with mock.patch.dict(os.environ, {"STUB_GIF_SPEC": path}), contextlib.redirect_stdout(out), \
                contextlib.redirect_stderr(err):
            code = generate.main(["gif-encode", out_dir, "--root", self.root, "--reference-tool", self.tools["reference"],
                                  "--check-tool", self.tools["check"], "--generator-tool", self.tools["generator"],
                                  "--encoder-tool", self.tools["host"]])
        return out_dir, code, err.getvalue()

    def test_case_groups(self):
        import gif_generate
        ids = [case["id"] for case in generate.gif_encode_cases(gif_generate.encode_sources())]
        self.assertLessEqual(len(ids), 400)
        for prefix in ("photo", "colours257"):
            self.assertEqual(sorted(i for i in ids if i.startswith(prefix + "-")),
                             sorted(f"{prefix}-{q}-{d}-{n}" for q in ("mediancut", "wu")
                                    for d in ("none", "floydsteinberg", "ordered") for n in (2, 16, 256)))
        for name in ("sprite", "exact-max", "clearing-opaque", "clearing-256"):
            for palette in ("local", "global"):
                self.assertIn(f"anim-{name}-{palette}", ids)
        for single in ("colours-255", "colours-256", "colours-257", "two-colour", "transparent", "metadata",
                       "size-1x1", "size-7x3", "size-33x65"):
            self.assertIn(single, ids)

    def test_checks(self):
        out_dir, code, err = self.generate_into(self.spec())
        self.assertEqual(code, 0, err)
        with open(os.path.join(out_dir, "encode.json"), encoding="utf-8") as f:
            corpus = json.load(f)
        self.assertEqual([c["id"] for c in corpus["cases"]], ["metadata", "two-colour"])
        self.assertTrue(all(c["exact"] for c in corpus["cases"]))
        self.assertEqual(corpus["cases"][1]["sha256"], hashlib.sha256(b"GIF89atwo-colour").hexdigest())

        failures = []
        spec = self.spec()
        spec["nsgif"]["two-colour"]["colours"] = [RED16]
        failures.append((spec, "::error::two-colour libnsgif frame 0 differs from the managed decoder"))
        spec = self.spec()
        spec["nsgif"]["two-colour"]["report"]["frameErrors"] = [0]
        failures.append((spec, "::error::two-colour libnsgif fails frames [0]"))
        spec = self.spec()
        spec["nsgif"]["two-colour"]["colours"] = spec["host"]["two-colour"]["colours"] = [RED16]
        failures.append((spec, "::error::two-colour frame 0 differs from the thresholded source"))
        spec = self.spec()
        spec["giflib"]["two-colour"] = {"exit": 2, "message": "giflib: Failed to read from given file"}
        failures.append((spec, "::error::two-colour giflib: Failed to read from given file"))
        spec = self.spec()
        spec["host"]["metadata"]["report"]["xmpSha256"] = "0" * 64
        failures.append((spec, "::error::metadata xmp differs"))
        spec = self.spec()
        spec["giflib"]["metadata"]["report"]["iccSha256"] = None
        failures.append((spec, "::error::metadata icc differs"))
        spec = self.spec()
        spec["big"] = True
        failures.append((spec, "::error::conformance/gif-encode: generated directory is"))
        for spec, message in failures:
            with self.subTest(message=message):
                _, code, err = self.generate_into(spec)
                self.assertEqual(code, 1, err)
                self.assertIn(message, err)

if __name__ == "__main__":
    unittest.main()
