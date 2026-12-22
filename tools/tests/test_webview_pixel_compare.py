import json
import os
import struct
import subprocess
import sys
import tempfile
import unittest
import zlib

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(TOOLS, "webview"))

import pixel_compare  # noqa: E402

SCRIPT = os.path.join(TOOLS, "webview", "pixel_compare.py")


def frame(width, height, rgb=(200, 200, 200)):
    return pixel_compare.Image(width, height, bytearray(bytes(rgb) * (width * height)))


def put(image, x, y, rgb):
    i = (y * image.width + x) * 3
    image.rgb[i : i + 3] = bytes(rgb)


def encode(width, height, rows, colour_type, filters):
    """A PNG whose rows (bytes per pixel 3 or 4) use the given filter types, as Chrome's encoder may."""
    bpp = 3 if colour_type == 2 else 4
    raw = bytearray()
    previous = bytes(width * bpp)
    for y, row in enumerate(rows):
        kind = filters[y % len(filters)]
        out = bytearray()
        for i, value in enumerate(row):
            a = row[i - bpp] if i >= bpp else 0
            b = previous[i]
            c = previous[i - bpp] if i >= bpp else 0
            if kind == 0:
                predictor = 0
            elif kind == 1:
                predictor = a
            elif kind == 2:
                predictor = b
            elif kind == 3:
                predictor = (a + b) // 2
            else:
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                predictor = a if pa <= pb and pa <= pc else b if pb <= pc else c
            out.append((value - predictor) & 0xFF)
        raw.append(kind)
        raw += out
        previous = row

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    header = struct.pack(">IIBBBBB", width, height, 8, colour_type, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(bytes(raw))) + chunk(b"IEND", b"")


class PngTests(unittest.TestCase):
    def test_every_filter_type_decodes_in_rgb_and_rgba(self):
        width, height = 7, 10
        pixels = [[(x * 37 + y * 11) % 256, (x * 5 + y * 29) % 256, (x * y * 13) % 256] for y in range(height) for x in range(width)]
        for colour_type, bpp in ((2, 3), (6, 4)):
            rows = []
            for y in range(height):
                row = bytearray()
                for x in range(width):
                    row += bytes(pixels[y * width + x]) + (b"\x80" if bpp == 4 else b"")
                rows.append(bytes(row))
            with self.subTest(colour_type=colour_type), tempfile.TemporaryDirectory() as tmp:
                path = os.path.join(tmp, "f.png")
                with open(path, "wb") as f:
                    f.write(encode(width, height, rows, colour_type, [0, 1, 2, 3, 4]))
                image = pixel_compare.read_png(path)
                self.assertEqual((width, height), (image.width, image.height))
                self.assertEqual(bytes(sum(pixels, [])), bytes(image.rgb))

    def test_written_pngs_read_back(self):
        image = frame(5, 4)
        put(image, 4, 3, (1, 2, 3))
        with tempfile.TemporaryDirectory() as tmp:
            path = os.path.join(tmp, "w.png")
            pixel_compare.write_png(path, image)
            self.assertEqual(bytes(image.rgb), bytes(pixel_compare.read_png(path).rgb))

    def test_interlaced_and_sixteen_bit_files_are_refused(self):
        header = struct.pack(">IIBBBBB", 1, 1, 16, 2, 0, 0, 0)
        data = b"\x89PNG\r\n\x1a\n" + struct.pack(">I", 13) + b"IHDR" + header + b"\0\0\0\0"
        with tempfile.TemporaryDirectory() as tmp:
            path = os.path.join(tmp, "x.png")
            with open(path, "wb") as f:
                f.write(data)
            with self.assertRaisesRegex(ValueError, "8-bit"):
                pixel_compare.read_png(path)


class FrameRuleTests(unittest.TestCase):
    def test_at_most_half_a_percent_may_differ_by_more_than_32_levels(self):
        chrome = frame(100, 100)
        ours = frame(100, 100)
        for i in range(50):
            put(ours, i % 100, i // 100, (233, 200, 200))
        self.assertTrue(pixel_compare.compare(ours, chrome, {}).passed)
        put(ours, 50, 0, (200, 200, 167))
        verdict = pixel_compare.compare(ours, chrome, {})
        self.assertFalse(verdict.passed)
        self.assertIn("51 pixels (0.51 %)", "\n".join(verdict.failures))

    def test_a_difference_of_exactly_32_levels_is_within(self):
        chrome = frame(20, 20)
        ours = frame(20, 20, (232, 168, 200))
        self.assertTrue(pixel_compare.compare(ours, chrome, {}).passed)

    def test_frames_of_different_sizes_fail(self):
        verdict = pixel_compare.compare(frame(10, 10), frame(10, 11), {})
        self.assertFalse(verdict.passed)
        self.assertIn("10x10", verdict.failures[0])


class RegionRuleTests(unittest.TestCase):
    def regions(self, mode, box):
        return {"checks": [{"path": "/html[1]/body[1]/img[1]", "mode": mode, "box": box}]}

    def test_an_exact_region_allows_no_difference(self):
        chrome, ours = frame(40, 40), frame(40, 40)
        put(ours, 12, 12, (201, 200, 200))
        verdict = pixel_compare.compare(ours, chrome, self.regions("exact", [10, 10, 8, 8]))
        self.assertFalse(verdict.passed)
        self.assertIn("exact", verdict.failures[0])
        self.assertTrue(pixel_compare.compare(ours, chrome, self.regions("exact", [20, 20, 8, 8])).passed)

    def test_a_close_region_allows_two_levels(self):
        chrome, ours = frame(40, 40), frame(40, 40)
        put(ours, 12, 12, (202, 198, 200))
        self.assertTrue(pixel_compare.compare(ours, chrome, self.regions("close", [10, 10, 8, 8])).passed)
        put(ours, 13, 12, (203, 200, 200))
        self.assertFalse(pixel_compare.compare(ours, chrome, self.regions("close", [10, 10, 8, 8])).passed)

    def test_only_whole_pixels_inside_a_fractional_box_count(self):
        chrome, ours = frame(40, 40), frame(40, 40)
        put(ours, 10, 10, (0, 0, 0))  # the partly covered edge pixel of a box starting at 10.5
        self.assertTrue(pixel_compare.compare(ours, chrome, self.regions("exact", [10.5, 10.5, 8, 8])).passed)
        put(ours, 11, 11, (0, 0, 0))
        self.assertFalse(pixel_compare.compare(ours, chrome, self.regions("exact", [10.5, 10.5, 8, 8])).passed)

    def test_a_region_outside_the_frame_is_clipped(self):
        self.assertTrue(pixel_compare.compare(frame(40, 40), frame(40, 40), self.regions("exact", [30, -10, 50, 20])).passed)

    def test_an_unknown_mode_is_refused(self):
        with self.assertRaisesRegex(ValueError, "mode"):
            pixel_compare.compare(frame(4, 4), frame(4, 4), self.regions("near", [0, 0, 2, 2]))


class ProbeRuleTests(unittest.TestCase):
    def test_a_probe_is_within_two_levels_of_chromes_value(self):
        ours = frame(30, 30)
        put(ours, 15, 7, (100, 150, 202))
        probe = {"path": "/html[1]/body[1]/div[1]", "x": 15.5, "y": 7.9, "rgb": [102, 148, 200]}
        self.assertTrue(pixel_compare.compare(ours, frame(30, 30), {"probes": [probe]}).passed)
        probe["rgb"] = [103, 150, 202]
        verdict = pixel_compare.compare(ours, frame(30, 30), {"probes": [probe]})
        self.assertFalse(verdict.passed)
        self.assertIn("probe /html[1]/body[1]/div[1]", verdict.failures[0])

    def test_a_probe_outside_the_frame_fails(self):
        probe = {"path": "/html[1]/body[1]/p[1]", "x": 50, "y": 5, "rgb": [0, 0, 0]}
        self.assertFalse(pixel_compare.compare(frame(30, 30), frame(30, 30), {"probes": [probe]}).passed)


class VariantTests(unittest.TestCase):
    def test_the_variants_of_the_corpus_and_blind_pages_are_compared(self):
        found = {f"{v.folder}/{v.page}.{v.name}": v for v in pixel_compare.all_variants()}
        for name, scripts in (
            ("pages/gallery-grid.hover-1280", False),
            ("pages/side-by-side.dark-800", False),
            ("blind/export-metrics.light-800", False),
            ("pages/tabs.light-1280", False),
            ("pages/tabs.tab-fbx", True),
            ("blind/variant-picker.picked", True),
        ):
            with self.subTest(name):
                self.assertEqual(scripts, found[name].scripts)
        self.assertFalse(any(v.folder.startswith("units") for v in found.values()))

    def test_a_variant_selection_by_page_name(self):
        found = list(pixel_compare.all_variants(["pixel-art.html"]))
        self.assertEqual(["pages/pixel-art.light-1280"], [f"{v.folder}/{v.page}.{v.name}" for v in found])
        with self.assertRaisesRegex(ValueError, "nope.html"):
            list(pixel_compare.all_variants(["nope.html"]))

    def test_a_variant_goes_on_from_the_longest_beginning_of_its_steps(self):
        found = pixel_compare.all_variants()
        named = {f"{v.page}.{v.name}": v for v in found}
        for name, before in (
            ("lightbox.light-1280", None),
            ("lightbox.open-3", "light-1280"),
            ("lightbox.open-3-escape", "open-3"),
            ("sprite-compare.scripted-1280", "light-1280"),
            ("sprite-compare.range-25", "scripted-1280"),
            ("review-notes.dark-1280", None),
        ):
            with self.subTest(name):
                earlier = pixel_compare.goes_on_from(named[name], found)
                self.assertEqual(before, earlier and earlier.name)


FAKE_VIEWER = r"""
import json, sys
sys.path.insert(0, sys.argv[1])
import pixel_compare
args = sys.argv[2:]
with open(args[args.index("--log") + 1], "a", encoding="utf-8") as log:
    log.write(json.dumps(args) + "\n")
out = args[args.index("--capture") + 1]
width, height = map(int, args[args.index("--size") + 1].split("x"))
scenario = args[args.index("--scenario") + 1] if "--scenario" in args else None
steps = json.load(open(scenario))["steps"] if scenario else []
image = pixel_compare.Image(width, height, bytearray(b"\x10\x20\x30" * (width * height)))
if any("hover" in s for s in steps):
    image.rgb[:] = b"\xff" * len(image.rgb)
pixel_compare.write_png(out, image)
"""


class RunTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.dir = self.tmp.name
        self.viewer = os.path.join(self.dir, "viewer.py")
        with open(self.viewer, "w", encoding="utf-8") as f:
            f.write(FAKE_VIEWER)
        self.log = os.path.join(self.dir, "viewer.log")
        self.chrome = os.path.join(self.dir, "chrome")
        os.makedirs(self.chrome)

    def tearDown(self):
        self.tmp.cleanup()

    def chrome_shot(self, stem, width, height, rgb=(0x10, 0x20, 0x30)):
        pixel_compare.write_png(os.path.join(self.chrome, f"{stem}.png"), frame(width, height, rgb))
        with open(os.path.join(self.chrome, f"{stem}.regions.json"), "w", encoding="utf-8") as f:
            json.dump({"checks": [], "probes": []}, f)

    def run_pages(self, pages, real_fonts=False):
        viewer = [sys.executable, self.viewer, os.path.join(TOOLS, "webview"), "--log", self.log]
        out = os.path.join(self.dir, "out")
        return pixel_compare.run(viewer, self.chrome, out, pages, real_fonts=real_fonts), out

    def calls(self):
        with open(self.log, encoding="utf-8") as f:
            return [json.loads(line) for line in f]

    def test_each_variant_is_captured_with_its_size_scheme_box_font_and_steps(self):
        self.chrome_shot("gallery-grid.light-1280", 1280, 800)
        self.chrome_shot("gallery-grid.light-800", 800, 600)
        self.chrome_shot("gallery-grid.hover-1280", 1280, 800, (255, 255, 255))
        failed, out = self.run_pages(["gallery-grid.html"])
        self.assertEqual(0, failed)
        calls = self.calls()
        self.assertEqual(3, len(calls))
        first = calls[0]
        self.assertEqual("1280x800", first[first.index("--size") + 1])
        self.assertEqual("light", first[first.index("--color-scheme") + 1])
        self.assertTrue(first[first.index("--font-override") + 1].endswith("WebBox.ttf"))
        self.assertTrue(first[-1].endswith(os.path.join("pages", "gallery-grid.html")))
        self.assertNotIn("--scenario", first)
        self.assertIn("--no-scripts", first)
        hover = calls[2]
        with open(hover[hover.index("--scenario") + 1], encoding="utf-8") as f:
            self.assertEqual({"steps": [{"hover": "#card-3"}]}, json.load(f))
        with open(os.path.join(out, "summary.txt"), encoding="utf-8") as f:
            self.assertIn("3 of 3 variants pass", f.read())

    def test_a_scripted_variant_runs_the_scripts_and_its_steps(self):
        self.chrome_shot("before-after-slider.light-1280", 1280, 800)
        self.chrome_shot("before-after-slider.slider-30", 1280, 800, (255, 255, 255))
        self.run_pages(["before-after-slider.html"])
        static, scripted = self.calls()
        self.assertIn("--no-scripts", static)
        self.assertNotIn("--no-scripts", scripted)
        with open(scripted[scripted.index("--scenario") + 1], encoding="utf-8") as f:
            self.assertEqual({"steps": [{"range": {"selector": "#slider", "value": 30}}]}, json.load(f))

    def test_a_variant_that_shows_nothing_its_steps_change_fails(self):
        self.chrome_shot("before-after-slider.light-1280", 1280, 800)
        self.chrome_shot("before-after-slider.slider-30", 1280, 800)
        failed, out = self.run_pages(["before-after-slider.html"])
        self.assertEqual(1, failed)
        with open(os.path.join(out, "summary.txt"), encoding="utf-8") as f:
            self.assertIn("proves nothing: Chrome's own light-1280 passes in its place", f.read())

    def test_a_differing_variant_fails_and_leaves_a_difference_image(self):
        self.chrome_shot("pixel-art.light-1280", 1280, 800, (0, 0, 0))
        failed, out = self.run_pages(["pixel-art.html"])
        self.assertEqual(1, failed)
        self.assertTrue(os.path.exists(os.path.join(out, "diff", "pixel-art.light-1280.png")))

    def test_a_missing_chrome_capture_fails_the_variant(self):
        failed, _ = self.run_pages(["pixel-art.html"])
        self.assertEqual(1, failed)

    def test_real_fonts_capture_without_the_box_font_and_compare_nothing(self):
        failed, out = self.run_pages(["pixel-art.html"], real_fonts=True)
        self.assertEqual(0, failed)
        self.assertNotIn("--font-override", self.calls()[0])
        self.assertTrue(os.path.exists(os.path.join(out, "real-fonts", "pixel-art.light-1280.png")))


class CommandLineTests(unittest.TestCase):
    def test_compare_exits_1_on_a_failure_and_0_on_a_pass(self):
        with tempfile.TemporaryDirectory() as tmp:
            a, b = os.path.join(tmp, "a.png"), os.path.join(tmp, "b.png")
            pixel_compare.write_png(a, frame(10, 10))
            pixel_compare.write_png(b, frame(10, 10, (0, 0, 0)))
            same = subprocess.run([sys.executable, SCRIPT, "compare", a, a], capture_output=True, text=True, timeout=60)
            self.assertEqual(0, same.returncode, same.stderr)
            differ = subprocess.run([sys.executable, SCRIPT, "compare", a, b], capture_output=True, text=True, timeout=60)
            self.assertEqual(1, differ.returncode)
            self.assertIn("100 pixels", differ.stdout)

    def test_pages_lists_each_compared_page_once(self):
        result = subprocess.run([sys.executable, SCRIPT, "pages"], capture_output=True, text=True, timeout=60)
        self.assertEqual(0, result.returncode, result.stderr)
        names = result.stdout.split()
        self.assertEqual(len(names), len(set(names)))
        self.assertIn("gallery-grid.html", names)
        self.assertIn("contact-sheet.html", names)
        self.assertNotIn("report-worst.html", names)

    def test_no_arguments_print_usage_and_exit_2(self):
        result = subprocess.run([sys.executable, SCRIPT], capture_output=True, text=True, timeout=60)
        self.assertEqual(2, result.returncode)


if __name__ == "__main__":
    unittest.main()
