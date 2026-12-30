import hashlib
import json
import os
import re
import shlex
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
import zlib
import xml.etree.ElementTree as ElementTree

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PNG_BENCH = os.path.join(ROOT, "tools", "benchmarks", "png_bench.c")
GIF_BENCH = os.path.join(ROOT, "tools", "benchmarks", "gif_bench.c")
BENCH_PROJECT = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "Darkraise.Benchmarks.csproj")
BENCHMARK = os.path.join(ROOT, "tests", "assets", "verification", "benchmark", "png")
GIF_BENCHMARK = os.path.join(ROOT, "tests", "assets", "verification", "benchmark", "gif")
GIF_ENCODER = "Wu, 256 colours, no dither"
WEBP_BENCHMARK = os.path.join(ROOT, "tests", "assets", "verification", "benchmark", "webp")
JBIG2_BENCHMARK = os.path.join(ROOT, "tests", "assets", "verification", "benchmark", "jbig2")
JBIG2_PINS = os.path.join(ROOT, "tools", "conformance", "jbig2_tools.json")
SIMPLE_BENCH = os.path.join(ROOT, "tools", "benchmarks", "simple_bench.c")
SIMPLE_BENCHMARK = os.path.join(ROOT, "tests", "assets", "verification", "benchmark", "simple")
# Each extension of benchmark.simple: its codec id and the setting source.json's encoder line must name.
SIMPLE_FORMATS = {".bmp": ("bmp", "24-bit BMP"), ".tga": ("tga", "24-bit run-length TGA, top-left origin"),
                  ".ppm": ("pnm", "raw P6"), ".qoi": ("qoi", "3-channel sRGB QOI")}
LFS_VERSION = "version https://git-lfs.github.com/spec/v1"
ROWS = os.path.join(ROOT, "tests", "Darkraise.Benchmarks", "rows.json")
CORRUPT = "PNG_BENCH_CORRUPT_ENCODE"


def load_source():
    with open(os.path.join(BENCHMARK, "source.json"), encoding="utf-8") as f:
        return json.load(f)


class CorpusTests(unittest.TestCase):
    def test_every_image_matches_its_pin(self):
        pins = {entry["name"]: entry for entry in load_source()["files"]}
        images = os.path.join(BENCHMARK, "images")
        self.assertEqual(len(pins), 24)
        self.assertEqual(sorted(os.listdir(images)), sorted(pins))
        for name, pin in sorted(pins.items()):
            with self.subTest(name):
                with open(os.path.join(images, name), "rb") as f:
                    data = f.read()
                if data.startswith(LFS_VERSION.encode()):
                    fields = dict(line.split(" ", 1) for line in data.decode("ascii").splitlines() if " " in line)
                    self.assertEqual(fields["oid"], "sha256:" + pin["sha256"])
                    self.assertEqual(int(fields["size"]), pin["size"])
                else:
                    self.assertEqual(len(data), pin["size"])
                    self.assertEqual(hashlib.sha256(data).hexdigest(), pin["sha256"])

    def test_source_json(self):
        source = load_source()
        self.assertEqual(source["schemaVersion"], 1)
        self.assertEqual(source["licence"], "released by the Eastman Kodak Company for unrestricted usage")
        self.assertTrue(source["licenceSource"].startswith("secondary citation"), source["licenceSource"])
        names = [entry["name"] for entry in source["files"]]
        self.assertEqual(len(names), 24)
        self.assertEqual(names, sorted(names))
        self.assertEqual(sum(entry["size"] for entry in source["files"]), 15394305)

    def test_attributes(self):
        for relative, expected in (("images/kodim01.png", "lfs"), ("source.json", "unspecified")):
            with self.subTest(relative):
                path = os.path.relpath(os.path.join(BENCHMARK, relative), ROOT)
                proc = subprocess.run(["git", "check-attr", "filter", "--", path], cwd=ROOT, capture_output=True, text=True,
                                      timeout=60)
                self.assertEqual(proc.returncode, 0, proc.stderr)
                self.assertTrue(proc.stdout.strip().endswith(f"filter: {expected}"), proc.stdout)


def check_pin(case, path, pin):
    """A file matches its size and SHA-256 pin, read from its LFS pointer when the object is not fetched."""
    with open(path, "rb") as f:
        data = f.read()
    if data.startswith(LFS_VERSION.encode()):
        fields = dict(line.split(" ", 1) for line in data.decode("ascii").splitlines() if " " in line)
        case.assertEqual(fields["oid"], "sha256:" + pin["sha256"])
        case.assertEqual(int(fields["size"]), pin["size"])
    else:
        case.assertEqual(len(data), pin["size"])
        case.assertEqual(hashlib.sha256(data).hexdigest(), pin["sha256"])


class GifCorpusTests(unittest.TestCase):
    @staticmethod
    def load():
        with open(os.path.join(GIF_BENCHMARK, "source.json"), encoding="utf-8") as f:
            return json.load(f)

    def test_every_file_matches_its_pin(self):
        pins = {entry["name"]: entry for entry in self.load()["files"]}
        images = os.path.join(GIF_BENCHMARK, "images")
        self.assertEqual(sorted(os.listdir(images)), sorted(pins))
        for name, pin in sorted(pins.items()):
            with self.subTest(name):
                check_pin(self, os.path.join(images, name), pin)

    def test_source_json(self):
        source = self.load()
        png = load_source()
        self.assertEqual(source["schemaVersion"], 1)
        self.assertEqual(source["licence"], png["licence"])
        self.assertEqual(source["licenceSource"], png["licenceSource"])
        self.assertIn("Kodak", source["origin"])
        files = source["files"]
        names = [entry["name"] for entry in files]
        self.assertEqual(names, sorted(names))
        photographs = {f"benchmark/png/images/{entry['name']}" for entry in png["files"]}
        stills = [entry for entry in files if entry["frames"] == 1]
        self.assertEqual(len(stills), 24)
        self.assertEqual({entry["derivedFrom"] for entry in stills}, photographs)
        for entry in stills:
            with self.subTest(entry["name"]):
                self.assertEqual(entry["encoder"], GIF_ENCODER)
                self.assertEqual(entry["name"], os.path.basename(entry["derivedFrom"]).replace(".png", ".gif"))
        pans = [entry for entry in files if entry["name"].startswith("pan-")]
        self.assertEqual(len(pans), 3)
        for entry in pans:
            with self.subTest(entry["name"]):
                self.assertEqual(entry["frames"], 8)
                self.assertIn(entry["derivedFrom"], photographs)
                self.assertEqual(entry["encoder"], GIF_ENCODER)
                self.assertIn("384x384 window", entry["description"])
                self.assertIn("centre 512x512 crop", entry["description"])
                self.assertIn("reduced to 256 colours", entry["description"])
        sprites = [entry for entry in files if entry["name"].startswith("sprite")]
        self.assertEqual(len(sprites), 1)
        self.assertEqual(sprites[0]["frames"], 60)
        self.assertEqual(sprites[0]["derivedFrom"], "generated")
        self.assertEqual(sprites[0]["disposals"], [1, 2])
        self.assertEqual(len(files), 28)

    def test_attributes(self):
        source = self.load()
        image = next(entry["name"] for entry in source["files"])
        for relative, expected in ((f"images/{image}", "lfs"), ("source.json", "unspecified")):
            with self.subTest(relative):
                path = os.path.relpath(os.path.join(GIF_BENCHMARK, relative), ROOT)
                proc = subprocess.run(["git", "check-attr", "filter", "--", path], cwd=ROOT, capture_output=True, text=True,
                                      timeout=60)
                self.assertEqual(proc.returncode, 0, proc.stderr)
                self.assertTrue(proc.stdout.strip().endswith(f"filter: {expected}"), proc.stdout)


class SimpleCorpusTests(unittest.TestCase):
    @staticmethod
    def load():
        with open(os.path.join(SIMPLE_BENCHMARK, "source.json"), encoding="utf-8") as f:
            return json.load(f)

    def test_every_file_matches_its_pin(self):
        pins = {entry["name"]: entry for entry in self.load()["files"]}
        images = os.path.join(SIMPLE_BENCHMARK, "images")
        self.assertEqual(sorted(os.listdir(images)), sorted(pins))
        for name, pin in sorted(pins.items()):
            with self.subTest(name):
                check_pin(self, os.path.join(images, name), pin)

    def test_source_json(self):
        source = self.load()
        png = load_source()
        self.assertEqual(source["schemaVersion"], 1)
        self.assertEqual(source["licence"], png["licence"])
        self.assertEqual(source["licenceSource"], png["licenceSource"])
        self.assertIn("Kodak", source["origin"])
        self.assertEqual(sorted(source["encoders"]), sorted(codec for codec, _ in SIMPLE_FORMATS.values()))
        for codec, setting in SIMPLE_FORMATS.values():
            with self.subTest(codec):
                self.assertIn(setting, source["encoders"][codec])
        files = source["files"]
        names = [entry["name"] for entry in files]
        self.assertEqual(names, sorted(names))
        self.assertEqual(len(files), 96)
        photographs = [entry["name"] for entry in png["files"]]
        self.assertEqual(len(photographs), 24)
        self.assertEqual(sorted(names), sorted(os.path.splitext(photograph)[0] + extension
                                               for photograph in photographs for extension in SIMPLE_FORMATS))
        for entry in files:
            with self.subTest(entry["name"]):
                self.assertEqual(sorted(entry), ["derivedFrom", "format", "name", "sha256", "size"])
                stem, extension = os.path.splitext(entry["name"])
                self.assertEqual(entry["derivedFrom"], f"benchmark/png/images/{stem}.png")
                self.assertEqual(entry["format"], SIMPLE_FORMATS[extension][0])
                self.assertIsInstance(entry["size"], int)
                self.assertGreater(entry["size"], 0)
                self.assertRegex(entry["sha256"], r"\A[0-9a-f]{64}\Z")

    def test_attributes(self):
        for relative, expected in (("images/kodim01.bmp", "lfs"), ("images/kodim01.qoi", "lfs"),
                                   ("source.json", "unspecified")):
            with self.subTest(relative):
                path = os.path.relpath(os.path.join(SIMPLE_BENCHMARK, relative), ROOT)
                proc = subprocess.run(["git", "check-attr", "filter", "--", path], cwd=ROOT, capture_output=True, text=True,
                                      timeout=60)
                self.assertEqual(proc.returncode, 0, proc.stderr)
                self.assertTrue(proc.stdout.strip().endswith(f"filter: {expected}"), proc.stdout)


class Jbig2Corpus(unittest.TestCase):
    PAGES = ("article", "letter", "table")
    KINDS = ("generic", "mmr", "symbol")

    def setUp(self):
        with open(os.path.join(JBIG2_BENCHMARK, "source.json"), encoding="utf-8") as f:
            self.source = json.load(f)

    def test_every_file_matches_its_pin(self):
        images = os.path.join(JBIG2_BENCHMARK, "images")
        pins = {entry["name"]: entry for entry in self.source["files"]}
        self.assertEqual(sorted(os.listdir(images)), sorted(pins))
        for name, pin in sorted(pins.items()):
            with self.subTest(name):
                check_pin(self, os.path.join(images, name), pin)

    def test_every_page_has_its_three_codings(self):
        self.assertEqual(self.source["schemaVersion"], 1)
        files = {entry["name"]: entry for entry in self.source["files"]}
        self.assertEqual(list(files), [f"{page}-{kind}.jb2" for page in self.PAGES for kind in self.KINDS])
        for page in self.PAGES:
            for kind in self.KINDS:
                self.assertEqual(files[f"{page}-{kind}.jb2"]["kind"], kind)
            # The symbol coder replaces a letter by a similar one; the other two codings keep the page.
            self.assertEqual(files[f"{page}-generic.jb2"]["pageSha256"], files[f"{page}-mmr.jb2"]["pageSha256"])

    def test_the_tools_are_the_pinned_ones(self):
        with open(JBIG2_PINS, encoding="utf-8") as f:
            pins = json.load(f)
        with open(ROWS, encoding="utf-8") as f:
            build = json.load(f)["natives"]["pdfium"]["build"]
        self.assertIn(f"jbig2enc {pins['jbig2enc']['version']} with Leptonica {pins['leptonica']['version']}",
                      self.source["encoder"])
        version = re.search(r"PDFium ([0-9.]+)", pins["pdfium"]["version"]).group(1)
        self.assertIn(f"-DPDFIUM_VERSION='\"{version}\"'", build)


class WebPCorpus(unittest.TestCase):
    @staticmethod
    def load():
        with open(os.path.join(WEBP_BENCHMARK, "source.json"), encoding="utf-8") as f:
            return json.load(f)

    def test_every_file_matches_its_pin(self):
        source = self.load()
        photographs = {f"benchmark/png/images/{entry['name']}" for entry in load_source()["files"]}
        pins = {entry["name"]: entry for entry in source["files"]}
        images = os.path.join(WEBP_BENCHMARK, "images")
        self.assertEqual(sorted(os.listdir(images)), sorted(pins))
        for name, pin in sorted(pins.items()):
            with self.subTest(name):
                check_pin(self, os.path.join(images, name), pin)
                self.assertIn(pin["derivedFrom"], photographs)

    def test_source_json(self):
        source = self.load()
        png = load_source()
        self.assertEqual(source["schemaVersion"], 1)
        self.assertEqual(source["licence"], png["licence"])
        self.assertEqual(source["licenceSource"], png["licenceSource"])
        self.assertIn("Kodak", source["origin"])
        self.assertTrue(source["encoder"].startswith("libwebp 1.6.0"), source["encoder"])
        files = source["files"]
        names = [entry["name"] for entry in files]
        self.assertEqual(names, sorted(names))
        photographs = {f"benchmark/png/images/{entry['name']}" for entry in png["files"]}
        for kind, lossless in (("lossy", False), ("lossless", True), ("alpha", False)):
            stills = [entry for entry in files if entry["kind"] == kind]
            self.assertEqual(len(stills), 24, kind)
            self.assertEqual({entry["derivedFrom"] for entry in stills}, photographs)
            for entry in stills:
                with self.subTest(entry["name"]):
                    self.assertEqual(entry["frames"], 1)
                    self.assertEqual(entry["name"], os.path.basename(entry["derivedFrom"]).replace(".png", f"-{kind}.webp"))
                    self.assertEqual((entry["options"]["lossless"], entry["options"]["quality"], entry["options"]["effort"]),
                                     (lossless, 75, 4))
        for entry in (entry for entry in files if entry["kind"] == "alpha"):
            self.assertIn("alpha mask", entry["description"])
        pans = [entry for entry in files if entry["kind"] == "pan"]
        self.assertEqual(len(pans), 3)
        for entry in pans:
            with self.subTest(entry["name"]):
                self.assertEqual(entry["frames"], 8)
                self.assertEqual(entry["durationsMs"], [100] * 8)
                self.assertIn("384x384 window", entry["description"])
        sprites = [entry for entry in files if entry["kind"] == "sprite"]
        self.assertEqual(len(sprites), 1)
        self.assertEqual(sprites[0]["frames"], 60)
        self.assertEqual(sprites[0]["durationsMs"], [40] * 60)
        self.assertEqual(len(files), 76)

    def test_attributes(self):
        image = self.load()["files"][0]["name"]
        for relative, expected in ((f"images/{image}", "lfs"), ("source.json", "unspecified")):
            with self.subTest(relative):
                path = os.path.relpath(os.path.join(WEBP_BENCHMARK, relative), ROOT)
                proc = subprocess.run(["git", "check-attr", "filter", "--", path], cwd=ROOT, capture_output=True, text=True,
                                      timeout=60)
                self.assertEqual(proc.returncode, 0, proc.stderr)
                self.assertTrue(proc.stdout.strip().endswith(f"filter: {expected}"), proc.stdout)


class HarnessProjectTests(unittest.TestCase):
    HARNESS = "tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj"

    def test_solution_lists_the_harness(self):
        solution = ElementTree.parse(os.path.join(ROOT, "Darkraise Framework.slnx"))
        self.assertIn(self.HARNESS, [project.get("Path") for project in solution.iter("Project")])

    def test_harness_references_only_core(self):
        harness = ElementTree.parse(os.path.join(ROOT, self.HARNESS))
        self.assertEqual([r.get("Include") for r in harness.iter("ProjectReference")], ["../../src/Darkraise/Darkraise.csproj"])
        self.assertEqual(list(harness.iter("PackageReference")), [])
        tests = ElementTree.parse(os.path.join(ROOT, "tests", "Darkraise.Tests", "Darkraise.Tests.csproj"))
        self.assertIn("../Darkraise.Benchmarks/Darkraise.Benchmarks.csproj", [r.get("Include") for r in tests.iter("ProjectReference")])


class PngBenchSourceTests(unittest.TestCase):
    def test_encode_sets_every_deflate_setting(self):
        with open(PNG_BENCH, encoding="utf-8") as f:
            source = f.read()
        for pattern in (
            r"png_set_compression_level\(\s*\w+\s*,\s*Z_DEFAULT_COMPRESSION\s*\)",
            r"png_set_compression_strategy\(\s*\w+\s*,\s*Z_DEFAULT_STRATEGY\s*\)",
            r"png_set_compression_window_bits\(\s*\w+\s*,\s*15\s*\)",
            r"png_set_compression_mem_level\(\s*\w+\s*,\s*8\s*\)",
            r"png_set_compression_buffer_size\(\s*\w+\s*,\s*1048576\s*\)",
            r"png_set_filter\(\s*\w+\s*,\s*0\s*,\s*PNG_ALL_FILTERS\s*\)",
        ):
            with self.subTest(pattern=pattern):
                self.assertRegex(source, pattern)

    def test_corrupt_define_is_never_built(self):
        with open(PNG_BENCH, encoding="utf-8") as f:
            self.assertIn(CORRUPT, f.read())
        workflows = os.path.join(ROOT, ".github", "workflows")
        paths = [ROWS, os.path.join(ROOT, "tools", "benchmarks", "run.py")]
        paths += [os.path.join(workflows, name) for name in sorted(os.listdir(workflows))]
        for path in paths:
            with self.subTest(path=os.path.relpath(path, ROOT)):
                with open(path, encoding="utf-8") as f:
                    self.assertNotIn(CORRUPT, f.read())


def chunk(kind, data, crc=None):
    body = kind + data
    return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) if crc is None else crc)


def png(width, height, depth, colour, rows, before_idat=()):
    header = struct.pack(">IIBBBBB", width, height, depth, colour, 0, 0, 0)
    raw = b"".join(b"\x00" + row for row in rows)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + b"".join(before_idat)
            + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b""))


def bench_tools():
    if not (shutil.which("cc") and shutil.which("pkg-config")):
        return False
    return subprocess.run(["pkg-config", "--exists", "libpng", "zlib"], timeout=60).returncode == 0


@unittest.skipUnless(bench_tools(), "needs cc, pkg-config and the libpng and zlib development files")
class PngBenchBuildTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.dir = tempfile.mkdtemp(prefix="png-bench-")
        with open(ROWS, encoding="utf-8") as f:
            build = json.load(f)["natives"]["png"]["build"]
        cls.normal = cls.build(build, "png_bench")
        cls.corrupt = cls.build(build + " -D" + CORRUPT, "png_bench_corrupt")
        cls.inputs = {}
        for name, data in {
            "palette": png(2, 2, 8, 3, [b"\x00\x01", b"\x01\x00"], [chunk(b"PLTE", b"\xff\x00\x00\x00\x00\xff")]),
            "grey4": png(2, 2, 4, 0, [b"\x12", b"\x34"]),
            "rgb-trns": png(2, 2, 8, 2, [bytes(range(6)), bytes(range(6, 12))], [chunk(b"tRNS", b"\x00\x00\x00\x01\x00\x02")]),
            "grey": png(2, 2, 8, 0, [b"\x10\x20", b"\x30\x40"]),
            "rgb": png(2, 2, 8, 2, [bytes(range(6)), bytes(range(6, 12))]),
            "rgba": png(2, 2, 8, 6, [bytes(range(8)), bytes(range(8, 16))]),
            "bad-text-crc": png(2, 2, 8, 6, [bytes(range(8)), bytes(range(8, 16))], [chunk(b"tEXt", b"Comment\x00hi", crc=0)]),
        }.items():
            cls.inputs[name] = os.path.join(cls.dir, name + ".png")
            with open(cls.inputs[name], "wb") as f:
                f.write(data)

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.dir, ignore_errors=True)

    @classmethod
    def build(cls, template, name):
        out = os.path.join(cls.dir, name)
        command = template.replace("{out}", shlex.quote(out)).replace("{source}", shlex.quote(PNG_BENCH))
        result = subprocess.run(["bash", "-c", command], cwd=ROOT, capture_output=True, text=True, timeout=300)
        if result.returncode != 0:
            raise AssertionError(f"{command} exited {result.returncode}: {result.stderr}")
        return out

    def bench(self, binary, operation, *arguments, passes="1"):
        argv = [binary, operation, "--warmup", "0", "--passes", passes, "--options", "{}", *arguments]
        return subprocess.run(argv, capture_output=True, text=True, timeout=120)

    def result(self, binary, operation, name):
        run = self.bench(binary, operation, self.inputs[name])
        self.assertEqual(0, run.returncode, run.stderr)
        return json.loads(run.stdout)

    def test_decode_refuses_inputs_the_timed_decode_would_not_expand(self):
        for name, word in (("palette", "palette"), ("grey4", "bit depth"), ("rgb-trns", "tRNS")):
            with self.subTest(name):
                run = self.bench(self.normal, "decode", self.inputs[name])
                self.assertNotEqual(0, run.returncode, run.stdout)
                self.assertIn(word, run.stderr)
        for name in ("grey", "rgb", "rgba"):
            with self.subTest(name):
                self.result(self.normal, "decode", name)

    def test_arguments_are_refused_before_any_file_is_read(self):
        missing = os.path.join(self.dir, "missing.png")
        run = self.bench(self.normal, "decode", missing, passes="4611686018427387904")
        self.assertNotEqual(0, run.returncode)
        self.assertIn("--passes", run.stderr)
        self.assertNotIn(missing, run.stderr)
        run = self.bench(self.normal, "decode", "--passes", "2", self.inputs["rgba"])
        self.assertNotEqual(0, run.returncode)
        self.assertIn("repeated option --passes", run.stderr)

    def test_libpng_warnings_reach_stderr(self):
        run = self.bench(self.normal, "decode", self.inputs["bad-text-crc"], passes="3")
        self.assertEqual(0, run.returncode, run.stderr)
        warnings = [line for line in run.stderr.splitlines() if line.startswith("libpng warning: ")]
        # The untimed decode prints its warning; the three timed passes print one count line after the loop.
        self.assertEqual(2, len(warnings), run.stderr)
        self.assertTrue(warnings[-1].endswith("(3 during the timed passes)"), run.stderr)

    def test_encode_settings_and_checksum_cover_the_encoded_output(self):
        encoded = self.result(self.normal, "encode", "rgba")
        self.assertEqual({"level": -1, "strategy": 0, "windowBits": 15, "memLevel": 8, "bufferSize": 1048576},
                         encoded["settings"]["deflate"])
        self.assertEqual(self.result(self.normal, "decode", "rgba")["checksum"], encoded["checksum"])
        self.assertNotEqual(encoded["checksum"], self.result(self.corrupt, "encode", "rgba")["checksum"])


def gif_bench_tools():
    if not all(shutil.which(tool) for tool in ("cc", "curl", "dotnet", "sha256sum")):
        return False
    # The libnsgif and libnsbmp archives come from NetSurf's host or, when it does not answer, a mirror.
    hosts = ("https://download.netsurf-browser.org/libs/releases/", "https://distfiles.gentoo.org/distfiles/")
    return any(subprocess.run(["curl", "-fsSI", "--max-time", "20", host], capture_output=True, timeout=60).returncode == 0
               for host in hosts)


class GifBenchBuildTests(unittest.TestCase):
    FILE = os.path.join(GIF_BENCHMARK, "images", "sprite.gif")

    @classmethod
    def setUpClass(cls):
        if not gif_bench_tools():
            raise unittest.SkipTest("needs cc, curl, dotnet, sha256sum and the network")
        with open(cls.FILE, "rb") as f:
            if f.read(len(LFS_VERSION)) == LFS_VERSION.encode():
                raise unittest.SkipTest("benchmark/gif/images/sprite.gif is not fetched")
        cls.dir = tempfile.mkdtemp(prefix="gif-bench-")
        # Class cleanups run when setUpClass raises too, where tearDownClass would not.
        cls.addClassCleanup(shutil.rmtree, cls.dir, ignore_errors=True)
        with open(ROWS, encoding="utf-8") as f:
            build = json.load(f)["natives"]["gif"]["build"]
        cls.native = os.path.join(cls.dir, "gif_bench")
        command = build.replace("{out}", shlex.quote(cls.native)).replace("{source}", shlex.quote(GIF_BENCH))
        result = subprocess.run(["bash", "-c", command], cwd=ROOT, capture_output=True, text=True, timeout=600)
        if result.returncode != 0:
            raise AssertionError(f"{command} exited {result.returncode}: {result.stderr}")
        harness = os.path.join(cls.dir, "harness")
        result = subprocess.run(["dotnet", "build", BENCH_PROJECT, "-c", "Release", "-o", harness, "-m:2", "-nologo",
                                 "-v:q", "--disable-build-servers"], cwd=ROOT, capture_output=True, text=True, timeout=900)
        if result.returncode != 0:
            raise AssertionError(f"dotnet build exited {result.returncode}: {result.stdout}{result.stderr}")
        cls.managed = ["dotnet", os.path.join(harness, "darkraise-bench.dll")]

    def run_side(self, argv):
        result = subprocess.run(argv + ["--warmup", "0", "--passes", "1", "--options", "{}", self.FILE],
                                capture_output=True, text=True, timeout=600)
        self.assertEqual(result.returncode, 0, result.stderr)
        return json.loads(result.stdout.strip().splitlines()[-1])

    def test_both_sides_agree(self):
        for operation in ("decode", "encode"):
            with self.subTest(operation):
                native = self.run_side([self.native, operation])
                managed = self.run_side(self.managed + ["run", f"gif.{operation}"])
                self.assertEqual(native["row"], f"gif.{operation}")
                self.assertEqual(native["library"], "libnsgif 1.0.0; giflib 5.2.2")
                self.assertEqual(native["checksum"], managed["checksum"])


SIMPLE_ROWS = ("bmp.decode", "tga.decode", "pnm.decode", "qoi.decode", "bmp.encode", "tga.encode", "pnm.encode",
               "qoi.encode")
CONFORMANCE = os.path.join(ROOT, "tests", "assets", "verification", "conformance")


class SimpleBenchBuildTests(unittest.TestCase):
    FILES = [os.path.join(SIMPLE_BENCHMARK, "images", "kodim01" + extension) for extension in sorted(SIMPLE_FORMATS)]

    @classmethod
    def setUpClass(cls):
        if not gif_bench_tools():
            raise unittest.SkipTest("needs cc, curl, dotnet, sha256sum and the network")
        for path in cls.FILES:
            with open(path, "rb") as f:
                if f.read(len(LFS_VERSION)) == LFS_VERSION.encode():
                    raise unittest.SkipTest(f"{os.path.relpath(path, ROOT)} is not fetched")
        cls.dir = tempfile.mkdtemp(prefix="simple-bench-")
        cls.addClassCleanup(shutil.rmtree, cls.dir, ignore_errors=True)
        with open(ROWS, encoding="utf-8") as f:
            cls.table = json.load(f)
        build = cls.table["natives"]["simple"]["build"]
        cls.native = os.path.join(cls.dir, "simple_bench")
        command = build.replace("{out}", shlex.quote(cls.native)).replace("{source}", shlex.quote(SIMPLE_BENCH))
        result = subprocess.run(["bash", "-c", command], cwd=ROOT, capture_output=True, text=True, timeout=600)
        if result.returncode != 0:
            raise AssertionError(f"{command} exited {result.returncode}: {result.stderr}")
        harness = os.path.join(cls.dir, "harness")
        result = subprocess.run(["dotnet", "build", BENCH_PROJECT, "-c", "Release", "-o", harness, "-m:2", "-nologo",
                                 "-v:q", "--disable-build-servers"], cwd=ROOT, capture_output=True, text=True, timeout=900)
        if result.returncode != 0:
            raise AssertionError(f"dotnet build exited {result.returncode}: {result.stdout}{result.stderr}")
        cls.managed = ["dotnet", os.path.join(harness, "darkraise-bench.dll")]

    def run_side(self, argv, options):
        result = subprocess.run(argv + ["--warmup", "0", "--passes", "1", "--options", options, *self.FILES],
                                capture_output=True, text=True, timeout=600)
        self.assertEqual(result.returncode, 0, result.stderr)
        return json.loads(result.stdout.strip().splitlines()[-1])

    def test_both_sides_agree(self):
        versions = {}
        for corpus in ("bmp", "tga", "pnm", "qoi"):
            with open(os.path.join(CONFORMANCE, corpus, "source.json"), encoding="utf-8") as f:
                versions.update({entry["name"]: entry["version"] for entry in json.load(f)["sources"]})
        self.assertEqual(versions["stb_image.h"], versions["stb_image_write.h"])
        library = (f"libnsbmp {versions['libnsbmp']}; stb {versions['stb_image.h']}; netpbm {versions['netpbm']}; "
                   f"qoi {versions['qoi.h']}")
        rows = {row["id"]: row for row in self.table["rows"]}
        checksums = {}
        for row_id in SIMPLE_ROWS:
            with self.subTest(row_id):
                row = rows[row_id]
                options = json.dumps(row["options"], separators=(",", ":"))
                native = self.run_side([self.native, row["operation"]], options)
                managed = self.run_side(self.managed + ["run", row_id], options)
                self.assertEqual(native["row"], "simple." + row["operation"])
                self.assertEqual(managed["row"], row_id)
                self.assertEqual(native["library"], library)
                self.assertEqual(native["checksum"], managed["checksum"])
                checksums[row_id] = native["checksum"]
                if row_id.endswith(".encode"):
                    for side in (native, managed):
                        self.assertEqual(len(side["bytesOut"]), 1, side)
                        self.assertGreater(side["bytesOut"][0], 0)
                else:
                    self.assertIsNone(native["bytesOut"])
                    self.assertIsNone(managed["bytesOut"])
                if row_id == "qoi.encode":
                    self.assertEqual(native["bytesOut"], managed["bytesOut"])
        self.assertEqual(len(checksums), len(SIMPLE_ROWS))
        decoded = checksums["bmp.decode"]
        for row_id in ("tga.decode", "pnm.decode", "qoi.decode", "bmp.encode", "tga.encode", "pnm.encode"):
            with self.subTest(row_id):
                self.assertEqual(checksums[row_id], decoded)
        self.assertNotEqual(checksums["qoi.encode"], decoded)


RESAMPLE_COLOUR = os.path.join(ROOT, "tools", "benchmarks", "resample_colour_corpus.py")
ICC_PROFILES = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "icc", "cases", "profiles")
CONFORMANCE_CACHE = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
RESAMPLE_COLOUR_FILES = {
    "resample": {"rgba8-4000x3000.pam": (4000, 3000, 4, 255, "RGB_ALPHA"), "rgba8-800x600.pam": (800, 600, 4, 255, "RGB_ALPHA")},
    "colour": {"rgb8-4000x3000.pam": (4000, 3000, 3, 255, "RGB"), "cmyk8-4000x3000.pam": (4000, 3000, 4, 255, "CMYK"),
               "rgb16-4000x3000.pam": (4000, 3000, 3, 65535, "RGB"), "builtin-adobe-rgb.icc": None,
               "cmyk-lut16.icc": None, "rgb-lut16.icc": None},
}


def file_digest(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


class ResampleColourCorpusTests(unittest.TestCase):
    """The generated benchmark.resample and benchmark.colour corpora (tools/benchmarks/resample_colour_corpus.py)."""

    @classmethod
    def setUpClass(cls):
        for name in ("builtin-adobe-rgb.icc", "cmyk-lut16.icc", "rgb-lut16.icc"):
            with open(os.path.join(ICC_PROFILES, name), "rb") as f:
                if f.read(len(LFS_VERSION)) == LFS_VERSION.encode():
                    raise unittest.SkipTest(f"{name} of conformance.icc is not fetched")
        cls.dir = tempfile.mkdtemp(prefix="resample-colour-corpus-")
        cls.addClassCleanup(shutil.rmtree, cls.dir, ignore_errors=True)
        cls.outs = []
        for run in ("a", "b"):
            out = os.path.join(cls.dir, run)
            result = subprocess.run([sys.executable, RESAMPLE_COLOUR, "--out", out, "--profiles", ICC_PROFILES, "--pin"],
                                    capture_output=True, text=True, timeout=600)
            if result.returncode != 0:
                raise AssertionError(f"resample_colour_corpus.py exited {result.returncode}: {result.stderr}")
            cls.outs.append(out)

    def test_corpus_is_deterministic(self):
        for asset, expected in RESAMPLE_COLOUR_FILES.items():
            first, second = (os.path.join(out, "benchmark", asset) for out in self.outs)
            with self.subTest(asset):
                self.assertEqual(sorted(os.listdir(os.path.join(first, "images"))), sorted(expected))
                self.assertEqual(sorted(os.listdir(os.path.join(second, "images"))), sorted(expected))
                for name, layout in expected.items():
                    path = os.path.join(first, "images", name)
                    self.assertEqual(file_digest(path), file_digest(os.path.join(second, "images", name)), name)
                    with open(path, "rb") as f:
                        data = f.read()
                    if layout is None:
                        with open(os.path.join(ICC_PROFILES, name), "rb") as f:
                            self.assertEqual(data, f.read(), name)
                        continue
                    width, height, depth, maxval, tupltype = layout
                    header = (f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH {depth}\nMAXVAL {maxval}\nTUPLTYPE {tupltype}\n"
                              "ENDHDR\n").encode()
                    self.assertTrue(data.startswith(header), name)
                    self.assertEqual(len(data), len(header) + width * height * depth * (2 if maxval > 255 else 1), name)
                    self.assertGreater(len(set(data[len(header):len(header) + 4096])), 64, name)
                with open(os.path.join(first, "source.json"), "rb") as f:
                    pins = f.read()
                with open(os.path.join(second, "source.json"), "rb") as f:
                    self.assertEqual(pins, f.read())
                files = {entry["name"]: entry for entry in json.loads(pins)["files"]}
                self.assertEqual(sorted(files), sorted(expected))
                for name, entry in files.items():
                    path = os.path.join(first, "images", name)
                    self.assertEqual((entry["size"], entry["sha256"]), (os.path.getsize(path), file_digest(path)), name)
                committed = os.path.join(ROOT, "tests", "assets", "verification", "benchmark", asset, "source.json")
                with open(committed, "rb") as f:
                    self.assertEqual(pins, f.read(), "the committed pins are this generator's output")

    def test_natives_build(self):
        stb = os.path.join(CONFORMANCE_CACHE, "9a653683b5fafba0f5c7911d163ede7d92c64dcd1e482407bd8b44aa155925ce.h")
        lcms = os.path.join(CONFORMANCE_CACHE, "bfc54f7bab59fbc921012014a8032e4cba4abd46db47d46b76416a8c0b2815c8.tar.gz")
        if shutil.which("cc") is None or not os.path.isfile(stb) or not os.path.isfile(lcms):
            self.skipTest("needs cc and the cached stb_image_resize2.h and Little CMS pins")
        with open(ROWS, encoding="utf-8") as f:
            table = json.load(f)
        for native, source in (("stb-resize", "resample_bench.c"), ("lcms2", "colour_bench.c")):
            out = os.path.join(self.dir, native)
            command = (table["natives"][native]["build"].replace("{out}", shlex.quote(out))
                       .replace("{source}", shlex.quote(os.path.join(ROOT, "tools", "benchmarks", source))))
            result = subprocess.run(["bash", "-c", command], cwd=ROOT, capture_output=True, text=True, timeout=900)
            self.assertEqual(result.returncode, 0, result.stderr)
            rows = [row for row in table["rows"] if row["native"] == native]
            self.assertEqual(len(rows), 3)
            asset = "resample" if native == "stb-resize" else "colour"
            images = os.path.join(self.outs[0], "benchmark", asset, "images")
            files = [os.path.join(images, name) for name in sorted(os.listdir(images))]
            for row in rows:
                with self.subTest(row["id"]):
                    options = json.dumps(row["options"], separators=(",", ":"))
                    checksums = []
                    for _ in range(2):
                        result = subprocess.run([out, row["operation"], "--warmup", "0", "--passes", "2", "--options",
                                                 options, *files], capture_output=True, text=True, timeout=600)
                        self.assertEqual(result.returncode, 0, result.stderr)
                        lines = result.stdout.strip().splitlines()
                        self.assertEqual(len(lines), 1, result.stdout)
                        printed = json.loads(lines[0])
                        self.assertEqual(printed["row"], f"{native}.{row['operation']}")
                        self.assertEqual(printed["side"], "native")
                        self.assertEqual(len(printed["passesMs"]), 2)
                        self.assertRegex(printed["checksum"], r"^[0-9a-f]{16}$")
                        self.assertIsNone(printed["bytesOut"])
                        checksums.append(printed["checksum"])
                    self.assertEqual(checksums[0], checksums[1])
                    refused = subprocess.run([out, row["operation"], "--warmup", "0", "--passes", "1", "--options", "{}",
                                              *files], capture_output=True, text=True, timeout=60)
                    self.assertEqual(refused.returncode, 2, refused.stderr)


if __name__ == "__main__":
    unittest.main()
