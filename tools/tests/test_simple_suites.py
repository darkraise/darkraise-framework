import contextlib
import hashlib
import io
import json
import os
import shutil
import stat
import subprocess
import sys
import tempfile
import textwrap
import unittest
import zipfile
from unittest import mock

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = os.path.dirname(TOOLS)
sys.path.insert(0, os.path.join(TOOLS, "conformance"))
import generate  # noqa: E402

SUITES = {"bmp-suite": "conformance/bmp", "qoi-suite": "conformance/qoi"}
REGISTER = os.path.join(REPO, "tests", "assets", "verification", "register.json")
LISTS = os.path.join(TOOLS, "conformance", "simple_lists.json")
PAM_HEADER = b"P7\nWIDTH 1\nHEIGHT 1\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n"

# qoi_reference stand-in: the pixel is the eight bytes after the 14-byte header.
REFERENCE_STUB = textwrap.dedent("""\
    import sys
    if sys.argv[1] == "--version":
        print("qoi.h stub")
        sys.exit(0)
    data = open(sys.argv[1], "rb").read()
    open(sys.argv[2], "wb").write(PAM_HEADER + data[14:22])
    """)

# png_reference stand-in: the pixel is the twin's first eight bytes.
TWIN_STUB = textwrap.dedent("""\
    import sys
    data = open(sys.argv[1], "rb").read()
    open(sys.argv[2], "wb").write(PAM_HEADER + data[:8])
    """)


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def run_main(*argv):
    out, err = io.StringIO(), io.StringIO()
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        code = generate.main(list(argv))
    return code, out.getvalue(), err.getvalue()


class SuiteTests(unittest.TestCase):
    def test_materialized_files_are_ignored(self):
        def ignored(rel):
            return subprocess.run(["git", "check-ignore", "-q", f"tests/assets/verification/conformance/{rel}"],
                                  cwd=REPO, timeout=60).returncode

        for rel in ("bmp-suite/cases/x.bmp", "bmp-suite/references/x.pam", "qoi-suite/cases/x.qoi",
                    "qoi-suite/references/x.pam"):
            self.assertEqual(ignored(rel), 0, rel)
        for suite in SUITES:
            for name in ("manifest.json", "source.json"):
                self.assertEqual(ignored(f"{suite}/{name}"), 1, f"{suite}/{name}")

    def test_suites_registered(self):
        assets = {asset["id"]: asset for asset in load(REGISTER)["assets"]}
        for name, tolerance in SUITES.items():
            spec = generate.FORMATS[name]
            self.assertIn("suite", spec, name)
            self.assertEqual(spec["kind"], "decode", name)
            self.assertEqual(spec["tolerance"], tolerance, name)
            suite = load(os.path.join(generate.DEFAULT_ROOT, name, "source.json"))["suite"]
            for field in ("url", "files", "licence"):
                self.assertTrue(suite.get(field), f"{name} suite.{field}")
            self.assertTrue(suite.get("sha256") or (suite.get("commit") and suite.get("contentSha256")), name)
            asset = assets[f"conformance.{name}"]
            self.assertEqual((asset["storage"], asset["gate"]), ("generated", "nightly"), name)
            self.assertEqual(asset["pathGlob"], f"conformance/{name}/**", name)

    def test_tools_lines_name_libpng(self):
        for name in SUITES:
            code, out, err = run_main(name, "--tools")
            self.assertEqual(code, 0, err)
            self.assertEqual(out.strip(), "cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev python3 curl git-lfs", name)

    def test_bmp_suite_outcomes_follow_list_b_i(self):
        directory = os.path.join(generate.DEFAULT_ROOT, "bmp-suite")
        source = load(os.path.join(directory, "source.json"))
        cases = {case["id"]: case for case in load(os.path.join(directory, "manifest.json"))["cases"]}
        row = next(row for row in load(LISTS) if (row["list"], row["row"]) == ("B", "i"))
        files = row["files"]
        pinned = sorted(name for name in source["suite"]["files"] if name.endswith(".bmp"))
        self.assertEqual(sorted(files), pinned)
        self.assertEqual({name[0] for name in pinned}, set("gqbx"))
        excluded = {entry["id"]: entry for entry in source["excluded"]}
        malformed, unsupported, limit = "MalformedFileException", "UnsupportedFormatException", "ImageLimitExceededException"
        for name in pinned:
            entry, case_id = files[name], name[:-len(".bmp")].replace("/", "-")
            self.assertIn(entry["outcome"], ("decode", "refuse", "excluded"), name)
            self.assertTrue(entry.get("reason"), name)
            if entry["outcome"] == "excluded":
                self.assertNotIn(case_id, cases, name)
                self.assertEqual(excluded[case_id]["reason"], entry["reason"], name)
                self.assertIsInstance(excluded[case_id]["register"], int, name)
                continue
            self.assertNotIn(case_id, excluded, name)
            case = cases[case_id]
            self.assertEqual(case["sha256"], source["suite"]["files"][name], name)
            self.assertEqual(case["outcome"], entry["outcome"], name)
            self.assertEqual(case.get("exception"), entry.get("exception"), name)
            folder = name[0]
            if case["outcome"] == "decode":
                self.assertIsInstance(case["warnings"], list, name)
                self.assertEqual(case["warnings"], entry.get("warnings", []), name)
                self.assertEqual(case["pixelFormat"], "Bgra8", name)
                self.assertNotEqual(folder, "x", name)
            elif folder == "q":
                self.assertEqual(case["exception"], unsupported, name)
            elif folder == "b":
                # A declared size past the limits is refused by the limits, before the header is judged (spec §4).
                self.assertIn(case["exception"], (malformed, limit), name)
            else:
                self.assertEqual(folder, "x", name)
                self.assertIn(case["exception"], (malformed, unsupported), name)
        self.assertEqual(set(cases) | set(excluded), {name[:-len(".bmp")].replace("/", "-") for name in pinned})
        # A g/ file left out of the manifest, or kept on other pixels than libnsbmp's, is the owner's to rule on.
        ruled = [name for name in pinned if name[0] == "g"
                 and (files[name]["outcome"] != "decode" or files[name].get("pixels") != "libnsbmp")]
        if ruled:
            self.assertEqual(row["verdict"], "owner", ruled)
            self.assertTrue(row.get("ruling"), ruled)

    def test_qoi_suite_pins_every_image(self):
        directory = os.path.join(generate.DEFAULT_ROOT, "qoi-suite")
        suite = load(os.path.join(directory, "source.json"))["suite"]
        cases = {case["id"]: case for case in load(os.path.join(directory, "manifest.json"))["cases"]}
        images = sorted(name[:-len(".qoi")] for name in suite["files"] if name.endswith(".qoi"))
        self.assertEqual(sorted(cases), images)
        for case_id in images:
            self.assertIn(f"{case_id}.png", suite["files"], case_id)
            case = cases[case_id]
            self.assertEqual(case["sha256"], suite["files"][f"{case_id}.qoi"], case_id)
            self.assertEqual((case["outcome"], case["warnings"]), ("decode", []), case_id)
            self.assertIn(case["pixelFormat"], ("Rgb8", "Rgba8"), case_id)


class MaterializeTests(unittest.TestCase):
    """A synthetic two-image QOI archive, a qoi-suite source.json pinning it, and stub tools."""

    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir, ignore_errors=True)
        patcher = mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": os.path.join(self.dir, "cache"),
                                               "DARKRAISE_CORPUS_CACHE": os.path.join(self.dir, "corpus")})
        patcher.start()
        self.addCleanup(patcher.stop)
        self.root = os.path.join(self.dir, "root")
        os.makedirs(os.path.join(self.root, "qoi-suite"))
        self.reference = self.stub("qoi_reference", REFERENCE_STUB)
        self.twin = self.stub("png_reference", TWIN_STUB)

    def stub(self, name, body):
        path = os.path.join(self.dir, name)
        with open(path, "w", encoding="utf-8") as f:
            f.write(f"#!{sys.executable}\nPAM_HEADER = {PAM_HEADER!r}\n{body}")
        os.chmod(path, os.stat(path).st_mode | stat.S_IEXEC)
        return path

    def write_suite(self, files, pins=None):
        archive = os.path.join(self.dir, "images.zip")
        with zipfile.ZipFile(archive, "w") as bundle:
            for name, data in sorted(files.items()):
                bundle.writestr(f"images/{name}", data)
        with open(archive, "rb") as f:
            content = f.read()
        source = {"byteCap": 1 << 20, "referencePin": "qoi",
                  "suite": {"name": "qoi-test-images", "url": "file://" + archive, "sha256": sha256(content),
                            "size": len(content), "top": "images", "licence": "synthetic",
                            "files": pins or {name: sha256(data) for name, data in sorted(files.items())}}}
        with open(os.path.join(self.root, "qoi-suite", "source.json"), "w", encoding="utf-8") as f:
            json.dump(source, f)

    def images(self):
        def qoi(channels, pixel):
            return b"qoif" + (1).to_bytes(4, "big") * 2 + bytes((channels, 0)) + pixel

        a, b = bytes(range(8)), bytes(range(8, 16))
        return {"a.qoi": qoi(3, a), "a.png": a, "b.qoi": qoi(4, b), "b.png": b}

    def tools(self):
        return ("--root", self.root, "--reference-tool", self.reference, "--check-tool", self.twin)

    def commit_manifest(self):
        out = os.path.join(self.dir, "out")
        code, _, err = run_main("qoi-suite", out, *self.tools())
        self.assertEqual(code, 0, err)
        shutil.copyfile(os.path.join(out, "manifest.json"), os.path.join(self.root, "qoi-suite", "manifest.json"))
        return load(os.path.join(out, "manifest.json"))

    def test_generates_the_pinned_images(self):
        files = self.images()
        self.write_suite(files)
        manifest = self.commit_manifest()
        self.assertEqual([case["id"] for case in manifest["cases"]], ["a", "b"])
        self.assertEqual([case["pixelFormat"] for case in manifest["cases"]], ["Rgb8", "Rgba8"])
        self.assertEqual(manifest["toleranceId"], "conformance/qoi")
        for case in manifest["cases"]:
            self.assertEqual(case["sha256"], sha256(files[f"{case['id']}.qoi"]))
            self.assertEqual(case["pending"], "docs/dforge/registers/2026-12-07-simple-formats.md#5")
            self.assertEqual(case["referenceSha256"], sha256(PAM_HEADER + files[f"{case['id']}.png"]))

    def test_twin_difference_stops(self):
        files = self.images()
        files["b.png"] = bytes(8)
        self.write_suite(files)
        code, _, err = run_main("qoi-suite", os.path.join(self.dir, "out"), *self.tools())
        self.assertEqual(code, 1)
        self.assertIn("b: qoi_reference's pixels are not those of its PNG twin", err)

    def test_changed_archive_file_stops(self):
        files = self.images()
        pins = {name: sha256(data) for name, data in files.items()}
        files["a.qoi"] = files["a.qoi"][:-1] + b"\xff"
        self.write_suite(files, pins)
        code, _, err = run_main("qoi-suite", os.path.join(self.dir, "out"), *self.tools())
        self.assertEqual(code, 1)
        self.assertIn("images/a.qoi has sha256", err)

    def test_materialize_checks_hashes(self):
        files = self.images()
        self.write_suite(files)
        manifest = self.commit_manifest()
        target = os.path.join(self.dir, "target")
        code, out, err = run_main("qoi-suite", "--materialize", target, *self.tools())
        self.assertEqual(code, 0, err)
        self.assertIn("materialized 4 files of qoi-suite", out)
        for case in manifest["cases"]:
            with open(os.path.join(target, case["input"]), "rb") as f:
                self.assertEqual(f.read(), files[f"{case['id']}.qoi"])
            self.assertEqual(generate.file_sha256(os.path.join(target, case["reference"])), case["referenceSha256"])
        self.assertFalse(os.path.exists(os.path.join(target, "manifest.json")))

        entry = os.path.join(self.dir, "corpus", "qoi-suite",
                             generate.file_sha256(os.path.join(self.root, "qoi-suite", "manifest.json")))
        with open(os.path.join(entry, "cases", "a.qoi"), "r+b") as f:
            f.seek(15)
            f.write(b"\xff")
        other = os.path.join(self.dir, "other")
        code, _, err = run_main("qoi-suite", "--materialize", other, *self.tools())
        self.assertEqual(code, 1)
        self.assertIn("cases/a.qoi has sha256", err)
        self.assertFalse(os.path.exists(other))


if __name__ == "__main__":
    unittest.main()
