import glob
import json
import os
import re
import struct
import subprocess
import sys
import unittest
from html.parser import HTMLParser

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ROOT = os.path.dirname(TOOLS)
sys.path.insert(0, os.path.join(TOOLS, "webview"))

import make_assets  # noqa: E402
import make_box_font  # noqa: E402

VERIFICATION = os.path.join(ROOT, "tests", "assets", "verification")
WEBVIEW = os.path.join(VERIFICATION, "webview")
PAGES = os.path.join(WEBVIEW, "pages")
BLIND = os.path.join(WEBVIEW, "blind")
ASSETS = os.path.join(WEBVIEW, "assets")
FONT = os.path.join(WEBVIEW, "WebBox.ttf")

CORPUS = [
    "gallery-grid", "side-by-side", "before-after-slider", "ab-toggle", "lightbox", "pixel-art", "transparency",
    "metrics-table", "cards-from-data", "tabs", "sticky-long", "colour-managed", "network-refs", "review-notes",
    "dense-2000",
]
NOT_COMPARED = ["script-error", "report-worst"]
BLIND_PAGES = ["render-grid", "sprite-compare", "contact-sheet", "variant-picker", "export-metrics", "turntable-strip"]
STEP_KINDS = {"click", "hover", "key", "type", "range", "scroll", "advance"}
# Local files a page names on purpose without their existing (the broken-image and missing-file cases).
MISSING_ON_PURPOSE = {
    ("gallery-grid", "../assets/renders/render-99.png"),
    ("report-worst", "missing.css"),
    ("report-worst", "missing-import.css"),
    ("report-worst", "missing-font.woff2"),
    ("report-worst", "missing.swf"),
}
GLYPHS = {"box": 1, "blank": 2, "zero": 3}


def read(path, mode="r"):
    with open(path, mode, **({} if "b" in mode else {"encoding": "utf-8"})) as handle:
        return handle.read()


def compared_pages():
    return [(name, os.path.join(PAGES, name + ".html")) for name in CORPUS] + [
        (name, os.path.join(BLIND, name + ".html")) for name in BLIND_PAGES]


def sfnt_tables(data):
    count = struct.unpack(">H", data[4:6])[0]
    tables = {}
    for i in range(count):
        tag, _, offset, length = struct.unpack(">4sIII", data[12 + 16 * i:28 + 16 * i])
        tables[tag.decode("ascii")] = data[offset:offset + length]
    return tables


def cmap_subtables(cmap):
    count = struct.unpack(">H", cmap[2:4])[0]
    out = {}
    for i in range(count):
        platform, encoding, offset = struct.unpack(">HHI", cmap[4 + 8 * i:12 + 8 * i])
        out[(platform, encoding)] = cmap[offset:]
    return out


def format4_map(table):
    assert struct.unpack(">H", table[0:2])[0] == 4
    segments = struct.unpack(">H", table[6:8])[0] // 2
    ends = struct.unpack(f">{segments}H", table[14:14 + 2 * segments])
    base = 16 + 2 * segments
    starts = struct.unpack(f">{segments}H", table[base:base + 2 * segments])
    deltas = struct.unpack(f">{segments}h", table[base + 2 * segments:base + 4 * segments])
    range_base = base + 4 * segments
    offsets = struct.unpack(f">{segments}H", table[range_base:range_base + 2 * segments])
    mapping = {}
    for k in range(segments):
        for code in range(starts[k], ends[k] + 1):
            if code == 0xFFFF:
                continue
            if offsets[k] == 0:
                glyph = (code + deltas[k]) & 0xFFFF
            else:
                at = range_base + 2 * k + offsets[k] + 2 * (code - starts[k])
                glyph = struct.unpack(">H", table[at:at + 2])[0]
                glyph = (glyph + deltas[k]) & 0xFFFF if glyph else 0
            if glyph:
                mapping[code] = glyph
    return mapping


def format12_map(table):
    assert struct.unpack(">H", table[0:2])[0] == 12
    groups = struct.unpack(">I", table[12:16])[0]
    mapping = {}
    for g in range(groups):
        first, last, glyph = struct.unpack(">III", table[16 + 12 * g:28 + 12 * g])
        for code in range(first, last + 1):
            mapping[code] = glyph + code - first
    return mapping


def jpeg_segments(data):
    assert data[:2] == b"\xff\xd8"
    pos = 2
    while pos < len(data):
        marker = data[pos + 1]
        if marker == 0xDA:
            return
        length = struct.unpack(">H", data[pos + 2:pos + 4])[0]
        yield marker, data[pos + 4:pos + 2 + length]
        pos += 2 + length


def image_info(path):
    """(format, width, height, frame delays in ms or None) read from the file's own headers."""
    data = read(path, "rb")
    if data[:8] == b"\x89PNG\r\n\x1a\n":
        width, height = struct.unpack(">II", data[16:24])
        return "png", width, height, None
    if data[:2] == b"\xff\xd8":
        for marker, body in jpeg_segments(data):
            if marker in (0xC0, 0xC1, 0xC2):
                height, width = struct.unpack(">HH", body[1:5])
                return "jpeg", width, height, None
        raise AssertionError(f"{path}: no SOF segment")
    if data[:6] in (b"GIF87a", b"GIF89a"):
        width, height, packed = struct.unpack("<HHB", data[6:11])
        pos = 13 + (3 * 2 ** ((packed & 7) + 1) if packed & 0x80 else 0)
        delays, pending = [], None
        while data[pos] != 0x3B:
            if data[pos] == 0x21:
                if data[pos + 1] == 0xF9:
                    pending = struct.unpack("<H", data[pos + 4:pos + 6])[0] * 10
                pos += 2
            else:
                packed = data[pos + 9]
                pos += 10 + (3 * 2 ** ((packed & 7) + 1) if packed & 0x80 else 0) + 1
                delays.append(pending)
            while data[pos]:
                pos += data[pos] + 1
            pos += 1
        return "gif", width, height, delays
    if data[:4] == b"RIFF" and data[8:12] == b"WEBP":
        pos, width, height, delays = 12, None, None, []
        while pos < len(data):
            tag, size = data[pos:pos + 4], struct.unpack("<I", data[pos + 4:pos + 8])[0]
            body = data[pos + 8:pos + 8 + size]
            if tag == b"VP8X":
                width = int.from_bytes(body[4:7], "little") + 1
                height = int.from_bytes(body[7:10], "little") + 1
            elif tag == b"ANMF":
                delays.append(int.from_bytes(body[12:15], "little"))
            pos += 8 + size + (size & 1)
        return "webp", width, height, delays
    raise AssertionError(f"{path}: unknown format")


class ElementCounter(HTMLParser):
    def __init__(self):
        super().__init__()
        self.count = 0

    def handle_starttag(self, tag, attrs):
        self.count += 1

    def handle_startendtag(self, tag, attrs):
        self.count += 1


class BoxFontTests(unittest.TestCase):
    def setUp(self):
        self.tables = sfnt_tables(read(FONT, "rb"))

    def test_metrics_are_ahems(self):
        head, hhea, os2 = self.tables["head"], self.tables["hhea"], self.tables["OS/2"]
        self.assertEqual(1000, struct.unpack(">H", head[18:20])[0])
        self.assertEqual((800, -200, 0), struct.unpack(">hhh", hhea[4:10]))
        typo_ascender, typo_descender, typo_gap, win_ascent, win_descent = struct.unpack(">hhhHH", os2[68:78])
        self.assertEqual((800, -200, 0, 800, 200), (typo_ascender, typo_descender, typo_gap, win_ascent, win_descent))
        self.assertTrue(struct.unpack(">H", os2[62:64])[0] & 0x80, "USE_TYPO_METRICS")
        self.assertEqual((800, 800), struct.unpack(">hh", os2[86:90]))

    def test_glyphs_are_boxes_blanks_and_zero_width(self):
        hmtx, maxp, head = self.tables["hmtx"], self.tables["maxp"], self.tables["head"]
        self.assertEqual(4, struct.unpack(">H", maxp[4:6])[0])
        advances = [struct.unpack(">H", hmtx[4 * g:4 * g + 2])[0] for g in range(4)]
        self.assertEqual([1000, 1000, 1000, 0], advances)
        long_loca = struct.unpack(">h", head[50:52])[0] == 1
        loca = self.tables["loca"]
        offsets = (struct.unpack(">5I", loca[:20]) if long_loca
                   else tuple(2 * v for v in struct.unpack(">5H", loca[:10])))
        glyf = self.tables["glyf"]
        for glyph in (0, 1):
            contours, x_min, y_min, x_max, y_max = struct.unpack(">hhhhh", glyf[offsets[glyph]:offsets[glyph] + 10])
            self.assertEqual((1, 0, -200, 1000, 800), (contours, x_min, y_min, x_max, y_max))
        self.assertEqual(offsets[2], offsets[3], "blank has no outline")
        self.assertEqual(offsets[3], offsets[4], "zero has no outline")

    def test_cmaps_cover_the_ranges(self):
        subtables = cmap_subtables(self.tables["cmap"])
        bmp, full = format4_map(subtables[(3, 1)]), format12_map(subtables[(3, 10)])
        expected = {code: GLYPHS[make_box_font.glyph_for(code)] for code in make_box_font.covered_codes()}
        self.assertEqual(expected, full)
        self.assertEqual({c: g for c, g in expected.items() if c <= 0xFFFF}, bmp)
        for code in (0x41, 0x4E2D, 0x30A2, 0xFFFD, 0x1F600, 0x2192, 0x2605):
            self.assertEqual(1, full[code], hex(code))
        for code in (0x20, 0xA0, 0x3000):
            self.assertEqual(2, full[code], hex(code))
        for code in (0x200B, 0xAD):
            self.assertEqual(3, full[code], hex(code))
        self.assertNotIn(0x0300, full)

    @unittest.skipUnless(make_box_font.cached_venv_python(), "the pinned fontTools environment is not built here")
    def test_font_rebuilds_byte_for_byte(self):
        result = subprocess.run([sys.executable, os.path.join(TOOLS, "webview", "make_box_font.py"), "--check"],
                                capture_output=True, text=True, timeout=300)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)


def pillow_version():
    try:
        import PIL
    except ImportError:
        return None
    return PIL.__version__


class AssetTests(unittest.TestCase):
    def test_every_file_has_its_format_size_and_frames(self):
        for entry in make_assets.SPEC:
            with self.subTest(entry["path"]):
                fmt, width, height, delays = image_info(os.path.join(ASSETS, entry["path"]))
                self.assertEqual((entry["format"], entry["width"], entry["height"]), (fmt, width, height))
                if entry["frames"] > 1:
                    self.assertEqual(make_assets.GIF_DELAYS, delays)

    def test_the_folder_holds_the_spec_alone(self):
        found = {os.path.relpath(p, ASSETS).replace(os.sep, "/")
                 for p in glob.glob(os.path.join(ASSETS, "**", "*"), recursive=True) if os.path.isfile(p)}
        self.assertEqual({e["path"] for e in make_assets.SPEC}, found)

    def test_colour_cases(self):
        large = os.path.join(ASSETS, "colour", "large-4000x3000.jpg")
        self.assertLess(os.path.getsize(large), make_assets.LARGE_LIMIT)
        segments = list(jpeg_segments(read(os.path.join(ASSETS, "colour", "p3-swatches.jpg"), "rb")))
        icc = b"".join(body[14:] for marker, body in segments if marker == 0xE2 and body.startswith(b"ICC_PROFILE\0"))
        self.assertEqual(make_assets.display_p3_profile(), icc)
        self.assertIn("Display P3".encode("utf-16-be"), icc)
        exif = [body for marker, body in jpeg_segments(read(os.path.join(ASSETS, "colour", "exif-rotated.jpg"), "rb"))
                if marker == 0xE1 and body.startswith(b"Exif\0\0")]
        self.assertEqual(1, len(exif))
        tiff = exif[0][6:]
        endian = "<" if tiff[:2] == b"II" else ">"
        ifd = struct.unpack(endian + "I", tiff[4:8])[0]
        entries = struct.unpack(endian + "H", tiff[ifd:ifd + 2])[0]
        tags = {}
        for k in range(entries):
            tag, kind, _, value = struct.unpack(endian + "HHI4s", tiff[ifd + 2 + 12 * k:ifd + 14 + 12 * k])
            tags[tag] = struct.unpack(endian + "H", value[:2])[0] if kind == 3 else value
        self.assertEqual(6, tags[0x0112])

    @unittest.skipUnless(pillow_version() == make_assets.PILLOW, f"Pillow {make_assets.PILLOW} is not installed")
    def test_assets_rebuild_byte_for_byte(self):
        result = subprocess.run([sys.executable, os.path.join(TOOLS, "webview", "make_assets.py"), "--check"],
                                capture_output=True, text=True, timeout=600)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)


class PageTests(unittest.TestCase):
    def test_every_page_is_there(self):
        names = {os.path.basename(p)[:-5] for p in glob.glob(os.path.join(PAGES, "*.html"))}
        self.assertEqual(set(CORPUS) | set(NOT_COMPARED), names)
        self.assertEqual(set(BLIND_PAGES), {os.path.basename(p)[:-5] for p in glob.glob(os.path.join(BLIND, "*.html"))})
        for name in NOT_COMPARED:
            self.assertFalse(os.path.exists(os.path.join(PAGES, name + ".variants.json")), name)

    def test_variants_follow_the_light_checks(self):
        for name, path in compared_pages():
            with self.subTest(name):
                page = read(path)
                variants = json.loads(read(path[:-5] + ".variants.json"))["variants"]
                self.assertEqual(len(variants), len({v["name"] for v in variants}))
                scripted = "<script" in page or re.search(r"\son[a-z]+=", page) is not None
                width_query = re.search(r"@media[^{]*\b(max-|min-)?width", page) is not None
                scheme_query = "prefers-color-scheme" in page
                interactive = scripted or "sticky" in page or ":hover" in page
                self.assertTrue(any(v["viewport"] == {"width": 1280, "height": 800} and v["colorScheme"] == "light"
                                    and not v["scripts"] and not v.get("steps") for v in variants))
                for variant in variants:
                    self.assertIn(variant["viewport"], [{"width": 1280, "height": 800}, {"width": 800, "height": 600}])
                    self.assertIn(variant["colorScheme"], ("light", "dark"))
                    self.assertIsInstance(variant["scripts"], bool)
                    if variant["viewport"]["width"] == 800:
                        self.assertTrue(width_query, variant["name"])
                    if variant["colorScheme"] == "dark":
                        self.assertTrue(scheme_query, variant["name"])
                    if variant["scripts"]:
                        self.assertTrue(scripted, variant["name"])
                    steps = variant.get("steps", [])
                    if steps:
                        self.assertTrue(interactive, variant["name"])
                    for step in steps:
                        self.assertEqual(1, len(step))
                        self.assertIn(next(iter(step)), STEP_KINDS)

    def test_local_references_resolve(self):
        pattern = re.compile(r"""(?:\s(?:src|href|data)="([^"]+)")|url\(["']?([^"')]+)""")
        for name, path in compared_pages() + [(n, os.path.join(PAGES, n + ".html")) for n in NOT_COMPARED]:
            for match in pattern.finditer(read(path)):
                target = match.group(1) or match.group(2)
                if re.match(r"^(https?:|#|data:|about:|mailto:)", target) or "${" in target:
                    continue
                if (name, target) in MISSING_ON_PURPOSE or "/missing/" in target:
                    continue
                with self.subTest(page=name, target=target):
                    self.assertTrue(os.path.isfile(os.path.join(os.path.dirname(path), target)))

    def test_only_the_network_pages_fetch_remote_files(self):
        fetch = re.compile(r"""<(?:link|script|img)\b[^>]*\s(?:src|href)="(https?://[^"]+)"|url\(["']?(https?://[^"')]+)""")
        for name, path in compared_pages() + [(n, os.path.join(PAGES, n + ".html")) for n in NOT_COMPARED]:
            remote = sorted(m.group(1) or m.group(2) for m in fetch.finditer(read(path)))
            with self.subTest(name):
                if name == "network-refs":
                    self.assertEqual(["https://cdn.jsdelivr.net/npm/chart.js", "https://fonts.googleapis.com/css2?family=Inter",
                                      "https://picsum.photos/400"], remote)
                elif name != "report-worst":
                    self.assertEqual([], remote)

    def test_network_page_ignores_two_declarations_and_runs_nothing_local(self):
        page = read(os.path.join(PAGES, "network-refs.html"))
        self.assertEqual(1, page.count("transition:"))
        self.assertEqual(1, page.count("-webkit-font-smoothing:"))
        self.assertEqual(1, page.count("<script"))

    def test_every_character_is_in_the_box_font(self):
        covered = set(make_box_font.covered_codes()) | {0x09, 0x0A, 0x0D}
        for name, path in compared_pages() + [(n, os.path.join(PAGES, n + ".html")) for n in NOT_COMPARED]:
            outside = sorted({hex(ord(c)) for c in read(path) if ord(c) not in covered})
            self.assertEqual([], outside, name)

    def test_marks(self):
        def count(name, text):
            return read(os.path.join(PAGES, name + ".html")).count(text)

        self.assertEqual(4, count("pixel-art", 'data-check="exact"'))
        self.assertEqual(4, count("colour-managed", "data-probe"))
        self.assertEqual(6, count("transparency", "data-probe"))
        self.assertEqual(4, count("transparency", 'data-check="close"'))
        self.assertEqual(2, count("side-by-side", "data-probe"))

    def test_dense_page_has_2000_elements(self):
        counter = ElementCounter()
        counter.feed(read(os.path.join(PAGES, "dense-2000.html")))
        self.assertEqual(2000, counter.count)

    def test_script_error_is_at_14_22(self):
        line = read(os.path.join(PAGES, "script-error.html")).split("\n")[13]
        self.assertEqual(".name", line[20:25])

    def test_worst_report_lists_forty_issues(self):
        page = read(os.path.join(PAGES, "report-worst.html"))
        comment = page[page.index("<!--"):page.index("-->")]
        self.assertEqual(list(range(1, 41)), [int(m) for m in re.findall(r"^\s+(\d+)\. ", comment, re.M)])
        self.assertEqual(1000, page.count('style="-webkit-box-reflect: below"'))
        self.assertTrue(any(len(src) == 200 for src in re.findall(r'<img src="([^"]+)"', page)))

    def test_registered(self):
        register = json.loads(read(os.path.join(VERIFICATION, "register.json")))
        entry = next(a for a in register["assets"] if a["id"] == "webview.pages")
        self.assertEqual(("corpus", "webview/**", "git", "commit"),
                         (entry["kind"], entry["pathGlob"], entry["storage"], entry["gate"]))
        self.assertTrue(os.path.isfile(os.path.join(VERIFICATION, entry["owningDoc"])))


if __name__ == "__main__":
    unittest.main()
