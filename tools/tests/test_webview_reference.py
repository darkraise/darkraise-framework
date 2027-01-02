import json
import os
import re
import shutil
import struct
import subprocess
import tempfile
import unittest
import zlib

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ROOT = os.path.dirname(TOOLS)
REFERENCE = os.path.join(TOOLS, "webview", "reference.mjs")
JS_EXPECTED = os.path.join(TOOLS, "webview", "js_expected.mjs")
WEBVIEW = os.path.join(ROOT, "tests", "assets", "verification", "webview")
UNITS = os.path.join(WEBVIEW, "units")
FOLDERS = ["pages", "blind"] + sorted(
    f"units/{name}" for name in os.listdir(UNITS) if os.path.isdir(os.path.join(UNITS, name)))
CHROME = os.environ.get("CHROME", "/usr/bin/google-chrome")
NODE = shutil.which("node")
PATH = re.compile(r"^/html\[1\](/[a-z][a-z0-9-]*\[[1-9][0-9]*\])*$")


def variants_files():
    for folder in FOLDERS:
        directory = os.path.join(WEBVIEW, folder)
        for name in sorted(os.listdir(directory)):
            if name.endswith(".variants.json"):
                page = name[: -len(".variants.json")]
                with open(os.path.join(directory, name), encoding="utf-8") as f:
                    yield folder, page, json.load(f)["variants"]


def has_text(folder, page):
    with open(os.path.join(WEBVIEW, folder, f"{page}.html"), encoding="utf-8") as f:
        body = re.sub(r"(?s)^.*</head>|<!--.*?-->|<(title|style|script)\b.*?</\1>", "", f.read())
    return re.sub(r"(?s)<[^>]*>", "", body).strip() != ""


def reference(folder, page, variant):
    with open(os.path.join(WEBVIEW, folder, f"{page}.{variant}.boxes.json"), encoding="utf-8") as f:
        return json.load(f)


def recorded_chrome():
    folder, page, variants = next(variants_files())
    return reference(folder, page, variants[0]["name"])["chrome"]


def node(script, *args):
    return subprocess.run([NODE, "--input-type=module", "-e", script, *args], capture_output=True, text=True, timeout=60)


class ReferenceFileTests(unittest.TestCase):
    def test_every_variant_has_its_reference_and_nothing_else(self):
        expected = set()
        for folder, page, variants in variants_files():
            for v in variants:
                expected.add(f"{folder}/{page}.{v['name']}.boxes.json")
        present = {
            f"{folder}/{name}"
            for folder in FOLDERS
            for name in os.listdir(os.path.join(WEBVIEW, folder))
            if name.endswith(".boxes.json")
        }
        self.assertEqual(expected, present)

    def test_headers_match_the_variants(self):
        for folder, page, variants in variants_files():
            for v in variants:
                with self.subTest(page=page, variant=v["name"]):
                    ref = reference(folder, page, v["name"])
                    self.assertEqual(f"{folder}/{page}.html", ref["page"])
                    self.assertEqual(v["name"], ref["variant"])
                    self.assertEqual([v["viewport"]["width"], v["viewport"]["height"]], ref["viewport"])
                    self.assertEqual(v["colorScheme"], ref["colorScheme"])
                    self.assertEqual(v["scripts"], ref["scripts"])
                    self.assertRegex(ref["chrome"], r"^\d+\.\d+\.\d+\.\d+$")
                    self.assertEqual(2, len(ref["scroll"]))

    def test_elements_are_well_formed(self):
        for folder, page, variants in variants_files():
            shows_text = has_text(folder, page)
            for v in variants:
                with self.subTest(page=page, variant=v["name"]):
                    elements = reference(folder, page, v["name"])["elements"]
                    paths = [e["path"] for e in elements]
                    self.assertEqual(["/html[1]", "/html[1]/body[1]"], paths[:2])
                    self.assertEqual(len(paths), len(set(paths)))
                    for e in elements:
                        self.assertRegex(e["path"], PATH)
                        self.assertNotIn("/head[", e["path"])
                        if e["box"] is None:
                            self.assertNotIn("lines", e)
                        else:
                            self.assertEqual(4, len(e["box"]))
                            self.assertGreaterEqual(min(e["box"][2:]), 0)
                        if "lines" in e:
                            self.assertIsInstance(e["lines"], int)
                            self.assertGreaterEqual(e["lines"], 0)
                    if shows_text:
                        self.assertTrue(any(e.get("lines", 0) > 0 for e in elements), "no text line at all")

    def test_probes_follow_the_pages(self):
        for folder, page, variants in variants_files():
            with open(os.path.join(WEBVIEW, folder, f"{page}.html"), encoding="utf-8") as f:
                marked = len(re.findall(r"<[^>]*\sdata-probe[\s>=]", f.read()))
            for v in variants:
                with self.subTest(page=page, variant=v["name"]):
                    ref = reference(folder, page, v["name"])
                    own = {f"{p['selector']} at {p['at'][0]}, {p['at'][1]}" for p in v.get("probes", [])}
                    self.assertEqual(marked + len(own), len(ref["probes"]))
                    paths = {e["path"] for e in ref["elements"]} | own
                    self.assertLessEqual(own, {p["path"] for p in ref["probes"]})
                    for p in ref["probes"]:
                        self.assertIn(p["path"], paths)
                        self.assertEqual(3, len(p["rgb"]))
                        self.assertTrue(all(isinstance(c, int) and 0 <= c <= 255 for c in p["rgb"]))

    def test_steps_change_what_they_should(self):
        anchor = reference("pages", "sticky-long", "anchor-performance")
        self.assertGreater(anchor["scroll"][1], 0, "the fragment link did not scroll the page")
        self.assertEqual([0, 2400], reference("pages", "sticky-long", "scrolled-2400")["scroll"])
        base = {e["path"]: e for e in reference("pages", "gallery-grid", "light-1280")["elements"]}
        hover = reference("pages", "gallery-grid", "hover-1280")["elements"]
        self.assertTrue(any(base[e["path"]] != e for e in hover), "hovering #card-3 changed no box")


def png(width, height, channels, pixels):
    """A PNG whose rows use filters 0-4 in turn, so the decoder meets each."""
    def paeth(a, b, c):
        p = a + b - c
        pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
        return a if pa <= pb and pa <= pc else b if pb <= pc else c

    stride = width * channels
    raw = bytearray()
    for y in range(height):
        row = pixels[y * stride:(y + 1) * stride]
        prev = pixels[(y - 1) * stride:y * stride] if y > 0 else bytes(stride)
        kind = y % 5
        raw.append(kind)
        for x in range(stride):
            a = row[x - channels] if x >= channels else 0
            b = prev[x]
            c = prev[x - channels] if x >= channels else 0
            predictor = [0, a, b, (a + b) // 2, paeth(a, b, c)][kind]
            raw.append((row[x] - predictor) & 0xFF)

    def chunk(kind, body):
        return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body))

    colour = 6 if channels == 4 else 2
    header = struct.pack(">IIBBBBB", width, height, 8, colour, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(bytes(raw))) + chunk(b"IEND", b"")


@unittest.skipUnless(NODE, "Node is not installed")
class NodeToolTests(unittest.TestCase):
    def test_png_decoder_reads_every_filter(self):
        for channels in (3, 4):
            with self.subTest(channels=channels), tempfile.TemporaryDirectory() as tmp:
                width, height = 7, 10
                pixels = bytes((x * 37 + y * 91 + c * 53 + (x * y) % 7) & 0xFF
                               for y in range(height) for x in range(width) for c in range(channels))
                path = os.path.join(tmp, "image.png")
                with open(path, "wb") as f:
                    f.write(png(width, height, channels, pixels))
                result = node(
                    "import { decodePng } from " + json.dumps("file://" + REFERENCE) + ";"
                    "import { readFileSync } from 'node:fs';"
                    "const p = decodePng(readFileSync(process.argv[1]));"
                    "const out = [];"
                    "for (let y = 0; y < p.height; y++) for (let x = 0; x < p.width; x++) out.push(...p.pixel(x, y));"
                    "console.log(JSON.stringify(out));", path)
                self.assertEqual(0, result.returncode, result.stderr)
                rgb = [pixels[i + c] for i in range(0, len(pixels), channels) for c in range(3)]
                self.assertEqual(rgb, json.loads(result.stdout))

    def test_font_coverage_is_read_from_the_box_font(self):
        result = node(
            "import { fontCoverage } from " + json.dumps("file://" + REFERENCE) + ";"
            "import { readFileSync } from 'node:fs';"
            "const covered = fontCoverage(readFileSync(process.argv[1]));"
            "console.log(JSON.stringify([0x41, 0x24F, 0x250, 0x4E00, 0x1F600, 0x700, 0x10FFFF].map(covered)));",
            os.path.join(WEBVIEW, "WebBox.ttf"))
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual([True, True, False, True, True, False, False], json.loads(result.stdout))

    def test_expected_output_and_its_check(self):
        with tempfile.TemporaryDirectory() as tmp:
            shutil.copy(os.path.join(WEBVIEW, "scripts", "prelude.js"), tmp)
            with open(os.path.join(tmp, "sample.js"), "w", encoding="utf-8") as f:
                f.write("console.log('sin', fmt(Math.sin(1)), 0.1 + 0.2, [1, 2], typeof require, typeof setTimeout);\n"
                        "console.log(new Date(Date.UTC(2026, 11, 17, 9, 30)).toString());\n"
                        "console.log((1234567.891).toLocaleString());\n"
                        "Promise.resolve().then(() => console.log('microtask'));\n"
                        "Promise.reject(new RangeError('x'));\n"
                        "null.x;\n")
            run = lambda *a: subprocess.run([NODE, JS_EXPECTED, *a, "--dir", tmp],
                                            capture_output=True, text=True, timeout=60)
            self.assertEqual(0, run().returncode)
            with open(os.path.join(tmp, "sample.expected.txt"), encoding="utf-8") as f:
                self.assertEqual(
                    "sin 0.841470984808 0.30000000000000004 1,2 undefined undefined\n"
                    "Thu Dec 17 2026 09:30:00 GMT+0000 (Coordinated Universal Time)\n"
                    "1,234,567.891\n"
                    "uncaught: TypeError\n"
                    "microtask\n"
                    "uncaught: RangeError\n", f.read())
            self.assertEqual(0, run("--check").returncode)
            with open(os.path.join(tmp, "sample.expected.txt"), "a", encoding="utf-8") as f:
                f.write("more\n")
            self.assertEqual(1, run("--check").returncode)

    def test_committed_scripts_match_node(self):
        result = subprocess.run([NODE, JS_EXPECTED, "--check"], capture_output=True, text=True, timeout=300)
        self.assertEqual(0, result.returncode, result.stderr)


def installed_chrome():
    if not NODE or not os.path.exists(CHROME):
        return None
    result = subprocess.run([CHROME, "--version"], capture_output=True, text=True, timeout=30)
    match = re.search(r"\d+\.\d+\.\d+\.\d+", result.stdout)
    return match.group(0) if match else None


class ChromeTests(unittest.TestCase):
    @unittest.skipUnless(installed_chrome() == recorded_chrome(), "Chrome is missing or not the version that wrote the references")
    def test_gallery_grid_matches_its_references(self):
        result = subprocess.run([NODE, REFERENCE, "--check", "--page", "gallery-grid.html"],
                                capture_output=True, text=True, timeout=120)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)


if __name__ == "__main__":
    unittest.main()
