import contextlib
import hashlib
import io
import json
import os
import shutil
import stat
import sys
import tarfile
import tempfile
import textwrap
import unittest
from unittest import mock

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(TOOLS, "conformance"))
sys.path.insert(0, os.path.join(TOOLS, "gates"))
import conformance_pending  # noqa: E402
import generate  # noqa: E402

SUITE_SOURCE = os.path.join(generate.DEFAULT_ROOT, "webp-suite", "source.json")
SUITE_MANIFEST = os.path.join(generate.DEFAULT_ROOT, "webp-suite", "manifest.json")
COMMIT = "06ddd96e276c2c638a72d39d3c0f340afd61978c"

# webp_reference stand-in: reads "<frames> <width> <height>" from the input file and writes one PAM per frame.
REFERENCE_STUB = textwrap.dedent("""\
    import json, sys
    if sys.argv[1] == "--version":
        print("libwebp 1.6.0")
        sys.exit(0)
    frames, width, height = (int(v) for v in open(sys.argv[1]).read().split())
    for k in range(frames):
        with open(f"{sys.argv[2]}-{k}.pam", "wb") as f:
            f.write(b"P7 stub %d %d %d" % (k, width, height))
    loop = 0 if frames > 1 else None
    print(json.dumps({"frames": frames, "width": width, "height": height, "loopCount": loop,
                      "durationsMs": [40] * frames if frames > 1 else [0]}))
    """)

# dwebp stand-in: writes "<format>:<input bytes>" to the -o path.
DWEBP_STUB = textwrap.dedent("""\
    import sys
    args = sys.argv[1:]
    fmt = next(a[1:] for a in args if a in ("-pam", "-ppm"))
    out = args[args.index("-o") + 1]
    data = open(args[-1], "rb").read()
    open(out, "wb").write(fmt.encode() + b":" + data)
    """)


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def md5(data):
    return hashlib.md5(data).hexdigest()


def run_main(*argv):
    out, err = io.StringIO(), io.StringIO()
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        code = generate.main(list(argv))
    return code, out.getvalue(), err.getvalue()


class SuiteFixture(unittest.TestCase):
    """A fake libwebp-test-data archive, a webp-suite source.json pinning it, and stub tools."""

    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir, ignore_errors=True)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache"),
                                               "DARKRAISE_CORPUS_CACHE": os.path.join(self.dir, "corpus")})
        patcher.start()
        self.addCleanup(patcher.stop)
        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "webp-suite"))
        self.reference = self.stub("webp_reference", REFERENCE_STUB)
        self.dwebp = self.stub("dwebp", DWEBP_STUB)

    def stub(self, name, body):
        path = os.path.join(self.dir, name)
        with open(path, "w", encoding="utf-8") as f:
            f.write(f"#!{sys.executable}\n{body}")
        os.chmod(path, os.stat(path).st_mode | stat.S_IEXEC)
        return path

    def write_suite(self, files, md5_lines=None, excluded=(), byte_cap=1 << 20, url=None):
        """files: {name: bytes}. md5_lines: the libwebp_tests.md5 text; by default every file's pam and ppm sums."""
        if md5_lines is None:
            md5_lines = "".join(f"{md5(fmt.encode() + b':' + data)}  {name}.{fmt}\n"
                                for name, data in sorted(files.items()) for fmt in ("pam", "ppm"))
        everything = dict(files, **{"libwebp_tests.md5": md5_lines.encode()})
        archive = os.path.join(self.dir, "suite.tar.gz")
        with tarfile.open(archive, "w:gz") as tar:
            for name, data in sorted(everything.items()):
                info = tarfile.TarInfo(f"libwebp-test-data-{COMMIT}/{name}")
                info.size = len(data)
                tar.addfile(info, io.BytesIO(data))
        pins = {name: sha256(data) for name, data in sorted(everything.items())}
        source = {
            "byteCap": byte_cap,
            "excluded": [{"id": case_id, "reason": reason} for case_id, reason in excluded],
            "libwebpPin": "webp",
            "suite": {
                "name": "libwebp-test-data",
                "commit": COMMIT,
                "url": url or "file://" + archive,
                "md5Formats": ["pam", "ppm"],
                "contentSha256": generate.suite_content_sha256(pins),
                "files": pins,
            },
        }
        with open(os.path.join(self.root, "webp-suite", "source.json"), "w", encoding="utf-8") as f:
            json.dump(source, f)
        return source

    def generate(self, out_name="out"):
        out = os.path.join(self.dir, out_name)
        code, stdout, err = run_main("webp-suite", out, "--root", self.root, "--reference-tool", self.reference,
                                     "--check-tool", self.dwebp)
        return code, out, stdout, err


class WebPSuiteGenerateTests(SuiteFixture):
    def test_generates_pinned_cases(self):
        self.write_suite({"a.webp": b"1 4 3", "b.webp": b"1 2 2"})
        code, out, _, err = self.generate()
        self.assertEqual(code, 0, err)
        with open(os.path.join(out, "manifest.json"), encoding="utf-8") as f:
            manifest = json.load(f)
        self.assertEqual([c["id"] for c in manifest["cases"]], ["a", "b"])
        case = manifest["cases"][0]
        self.assertEqual(case["sha256"], sha256(b"1 4 3"))
        self.assertEqual(case["reference"], "references/a-0.pam")
        self.assertNotIn("pending", case)
        self.assertEqual(manifest["toleranceId"], "conformance/webp")

    def test_fetch_failure_is_distinct(self):
        source = self.write_suite({"a.webp": b"1 4 3"}, url="file:///nonexistent/libwebp-test-data.tar.gz")
        code, _, _, err = self.generate()
        self.assertEqual(code, 1)
        self.assertIn("file:///nonexistent/libwebp-test-data.tar.gz", err)
        self.assertIn(source["suite"]["contentSha256"], err)
        self.assertIn("fetch", err)
        self.assertNotIn("conformance", err)

    def test_fetched_file_hash_mismatch_is_a_fetch_failure(self):
        source = self.write_suite({"a.webp": b"1 4 3"})
        source["suite"]["files"]["a.webp"] = sha256(b"other")
        source["suite"]["contentSha256"] = generate.suite_content_sha256(source["suite"]["files"])
        with open(os.path.join(self.root, "webp-suite", "source.json"), "w", encoding="utf-8") as f:
            json.dump(source, f)
        code, _, _, err = self.generate()
        self.assertEqual(code, 1)
        self.assertIn("fetch", err)
        self.assertIn(sha256(b"other"), err)
        self.assertIn("a.webp", err)
        self.assertNotIn("conformance", err)

    def test_md5_mismatch_stops(self):
        files = {"a.webp": b"1 4 3", "b.webp": b"1 2 2"}
        lines = "".join(f"{md5(fmt.encode() + b':' + data)}  {name}.{fmt}\n"
                        for name, data in sorted(files.items()) for fmt in ("pam", "ppm"))
        lines = lines.replace(md5(b"ppm:1 2 2"), "0" * 32)
        self.write_suite(files, md5_lines=lines)
        code, _, _, err = self.generate()
        self.assertEqual(code, 1)
        self.assertIn("b.webp", err)
        self.assertIn("ppm", err)
        self.assertIn("libwebp_tests.md5", err)

    def test_byte_cap_and_pixel_bound(self):
        with open(SUITE_SOURCE, encoding="utf-8") as f:
            committed = json.load(f)
        self.assertIsInstance(committed["byteCap"], int)
        self.assertTrue(all(entry["reason"] for entry in committed["excluded"]))

        big = {"a.webp": b"1 4 3", "big.webp": b"2 4096 2049"}
        self.write_suite(big)
        code, _, _, err = self.generate()
        self.assertEqual(code, 1)
        self.assertIn("big", err)
        self.assertIn("16 Mi pixels", err)

        self.write_suite(big, excluded=[("big", "over 16 Mi pixels")])
        code, out, stdout, err = self.generate("out2")
        self.assertEqual(code, 0, err)
        with open(os.path.join(out, "manifest.json"), encoding="utf-8") as f:
            self.assertEqual([c["id"] for c in json.load(f)["cases"]], ["a"])
        self.assertIn("big excluded: over 16 Mi pixels", stdout)

        self.write_suite({"a.webp": b"1 64 64"}, byte_cap=10)
        code, _, _, err = self.generate("out3")
        self.assertEqual(code, 1)
        self.assertIn("byteCap", err)

    def test_animated_case_carries_frame_hashes(self):
        self.write_suite({"anim.webp": b"3 2 2"})
        code, out, _, err = self.generate()
        self.assertEqual(code, 0, err)
        with open(os.path.join(out, "manifest.json"), encoding="utf-8") as f:
            case = json.load(f)["cases"][0]
        self.assertEqual(case["frames"], [f"references/anim-{k}.pam" for k in range(3)])
        self.assertEqual(case["frameSha256"],
                         [generate.file_sha256(os.path.join(out, rel)) for rel in case["frames"]])
        self.assertEqual(case["loopCount"], 0)
        self.assertEqual(case["delayTicks"], [400_000] * 3)


class MaterializeFramesTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir, ignore_errors=True)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CORPUS_CACHE": os.path.join(self.dir, "corpus")})
        patcher.start()
        self.addCleanup(patcher.stop)
        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "fmt"))

    def write(self, case):
        files = {"cases/x.webp": b"input", "references/x-0.pam": b"frame0", "references/x-1.pam": b"frame1"}
        manifest = os.path.join(self.root, "fmt", "manifest.json")
        with open(manifest, "w", encoding="utf-8") as f:
            json.dump({"schemaVersion": 1, "format": "fmt", "cases": [case]}, f)
        entry = os.path.join(self.dir, "corpus", "fmt", generate.file_sha256(manifest))
        for rel, data in files.items():
            os.makedirs(os.path.dirname(os.path.join(entry, rel)), exist_ok=True)
            with open(os.path.join(entry, rel), "wb") as f:
                f.write(data)
        return files

    def materialize(self):
        target = os.path.join(self.dir, "target")
        with mock.patch.object(generate, "generate", side_effect=AssertionError("generated although cached")):
            generate.materialize("fmt", {}, target, self.root, None)
        return target

    def test_materialize_frames(self):
        files = self.write({"id": "x", "input": "cases/x.webp", "sha256": sha256(b"input"), "outcome": "decode",
                            "frames": ["references/x-0.pam", "references/x-1.pam"],
                            "frameSha256": [sha256(b"frame0"), sha256(b"frame1")], "loopCount": 0,
                            "delayTicks": [0, 0]})
        target = self.materialize()
        for rel, data in files.items():
            with open(os.path.join(target, rel), "rb") as f:
                self.assertEqual(f.read(), data)

    def test_frames_without_hashes_are_refused(self):
        self.write({"id": "x", "input": "cases/x.webp", "sha256": sha256(b"input"), "outcome": "decode",
                    "frames": ["references/x-0.pam", "references/x-1.pam"], "loopCount": 0, "delayTicks": [0, 0]})
        with self.assertRaisesRegex(generate.GenerateError, "carry no hash to materialize them by"):
            self.materialize()

    def test_wrong_frame_hash_is_refused(self):
        self.write({"id": "x", "input": "cases/x.webp", "sha256": sha256(b"input"), "outcome": "decode",
                    "frames": ["references/x-0.pam", "references/x-1.pam"],
                    "frameSha256": [sha256(b"frame0"), sha256(b"other")], "loopCount": 0, "delayTicks": [0, 0]})
        with self.assertRaisesRegex(generate.GenerateError, "references/x-1.pam has sha256"):
            self.materialize()


class CommittedSuiteTests(unittest.TestCase):
    def test_source_pins_the_commit_and_every_case(self):
        with open(SUITE_SOURCE, encoding="utf-8") as f:
            source = json.load(f)
        suite = source["suite"]
        self.assertEqual(suite["commit"], COMMIT)
        self.assertIn(COMMIT, suite["url"])
        self.assertEqual(sum(name.endswith(".webp") for name in suite["files"]), 131)
        self.assertIn("libwebp_tests.md5", suite["files"])
        self.assertEqual(suite["contentSha256"], generate.suite_content_sha256(suite["files"]))
        with open(SUITE_MANIFEST, encoding="utf-8") as f:
            cases = json.load(f)["cases"]
        excluded = {entry["id"] for entry in source["excluded"]}
        pinned = {name[:-len(".webp")]: digest for name, digest in suite["files"].items() if name.endswith(".webp")}
        self.assertEqual({c["id"] for c in cases} | excluded, set(pinned))
        for case in cases:
            self.assertEqual(case["sha256"], pinned[case["id"]])
            self.assertNotIn("pending", case)

    def test_gate_maps_the_suite_to_the_webp_codec(self):
        self.assertEqual(conformance_pending.codec_folder("webp-suite", {"webp": "WebP"}), "WebP")


if __name__ == "__main__":
    unittest.main()
