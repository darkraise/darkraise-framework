import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import struct
import unittest
import zlib

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance"))
import generate  # noqa: E402

FORMATS = ("bmp", "ico", "tga", "pnm", "qoi")
SIZES = {"size-1x1", "size-7x3", "size-33x65"}
COLOURS = {"photo", "colours-2", "colours-16", "colours-256", "colours-257", "alpha"}
ICONS = ["icon-16", "icon-32", "icon-48", "icon-256"]
BMP_DEPTHS = ("Auto", "Indexed1", "Indexed4", "Indexed8", "Rgb555", "Rgb565", "Rgb24", "Argb32")
ICON_DEPTHS = ("Argb32", "Rgb24", "Indexed8", "Indexed4", "Indexed1")
TGA_KINDS = ("Auto", "TrueColor16", "TrueColor24", "TrueColor32", "Gray8", "GrayAlpha16", "ColorMapped8")
PNM_FORMATS = ("Auto", "Pbm", "Pgm", "Ppm", "Pam", "Pfm")
QUANTIZERS = ("MedianCut", "Wu")
DITHERS = ("None", "FloydSteinberg", "Ordered")
TOOLS_DIR = os.environ.get("SIMPLE_TOOLS_DIR")
# tiff_reference, built by generate.py tiff-encode --build-only.
TIFF_TOOL = os.environ.get("TIFF_REFERENCE_TOOL")


def corpus(fmt):
    directory = os.path.join(generate.DEFAULT_ROOT, f"{fmt}-encode")
    with open(os.path.join(directory, "encode.json"), encoding="utf-8") as f:
        return directory, json.load(f)


def pam(path, width, height, pixels, maxval=255):
    """Writes an RGB_ALPHA PAM of (r, g, b, a) pixels."""
    size = 1 if maxval == 255 else 2
    with open(path, "wb") as f:
        f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL {maxval}\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode())
        f.write(b"".join(v.to_bytes(size, "big") for pixel in pixels for v in pixel))


class SimpleEncodeCorpusTests(unittest.TestCase):
    def test_formats_registered(self):
        for fmt in FORMATS:
            row = generate.FORMATS[f"{fmt}-encode"]
            self.assertEqual("encode", row["kind"], fmt)
            self.assertEqual("simple-encode-host", row["host"], fmt)
            self.assertEqual(generate.FORMATS[fmt]["build"], row["build"], fmt)
            self.assertEqual(300, generate.ENCODE_CASE_CAPS[f"{fmt}-encode"], fmt)

    def test_case_matrix(self):
        cases = {}
        for fmt in FORMATS:
            directory, document = corpus(fmt)
            cases[fmt] = document["cases"]
            self.assertLessEqual(len(cases[fmt]), 300, fmt)
            self.assertEqual(len(cases[fmt]), len({case["id"] for case in cases[fmt]}), fmt)
            size = sum(os.path.getsize(os.path.join(root, name)) for root, _, names in os.walk(directory) for name in names)
            self.assertLessEqual(size, 2_097_152, fmt)
            listed = {source["name"] for source in document["sources"]}
            used = {name for case in cases[fmt] for name in case["sources"]}
            self.assertEqual(listed, used, f"{fmt}: every source has a case")
            for source in document["sources"]:
                self.assertTrue(os.path.isfile(os.path.join(directory, source["file"])), source["file"])
            self.assertTrue(all(len(case["sha256"]) == 64 and "pending" not in case for case in cases[fmt]), fmt)

        def has(fmt, sources=None, **options):
            return any(all(case["options"].get(key) == value for key, value in options.items())
                       and (sources is None or case["sources"] == sources) for case in cases[fmt])

        for fmt in ("bmp", "tga", "qoi"):
            self.assertLessEqual(SIZES | COLOURS, {case["sources"][0] for case in cases[fmt]}, fmt)
        self.assertLessEqual(SIZES | {"photo", "wide", "float-gray", "float-rgb"},
                             {case["sources"][0] for case in cases["pnm"]})

        for depth in BMP_DEPTHS:
            self.assertTrue(has("bmp", depth=depth), depth)
        for depth in ("Indexed4", "Indexed8"):
            self.assertTrue(has("bmp", depth=depth, rle=True), depth)
            self.assertTrue(any(case["icc"] and case["options"]["depth"] == depth for case in cases["bmp"]), depth)
        self.assertTrue(any(case["icc"] for case in cases["bmp"]) and any(not case["icc"] for case in cases["bmp"]))
        self.assertTrue(any(case["icc"] and case["options"]["depth"] == "Argb32" for case in cases["bmp"]))

        for depth in ICON_DEPTHS:
            self.assertTrue(has("ico", sources=ICONS, depth=depth), depth)
        for threshold in (None, 48, 256):
            self.assertTrue(has("ico", sources=ICONS, pngThreshold=threshold), threshold)
        cursors = [case for case in cases["ico"] if case["codec"] == "cur"]
        self.assertTrue(any(case["options"]["hotspots"] and case["sources"] == ICONS for case in cursors))
        self.assertTrue(any(not case["options"]["hotspots"] for case in cursors))
        self.assertTrue(all(case["codec"] in ("ico", "cur") for case in cases["ico"]))

        for kind in TGA_KINDS:
            for rle in (False, True):
                for bottom_up in (False, True):
                    self.assertTrue(has("tga", kind=kind, rle=rle, bottomUp=bottom_up), (kind, rle, bottom_up))

        def pnm(name, plain, suffix):
            return any(case["options"] == {"format": name, "plain": plain} and case["frameFormat"].endswith(suffix)
                       for case in cases["pnm"])

        self.assertTrue(pnm("Pbm", False, "8") and pnm("Pbm", True, "8"))
        for name in ("Pgm", "Ppm"):
            for plain in (False, True):
                for suffix in ("8", "16"):
                    self.assertTrue(pnm(name, plain, suffix), (name, plain, suffix))
        for suffix in ("8", "16"):
            self.assertTrue(pnm("Pam", False, suffix) and pnm("Auto", False, suffix), suffix)
        for name in ("Pfm", "Auto"):
            self.assertTrue(pnm(name, False, "GrayFloat32") and pnm(name, False, "RgbFloat32"), name)
        self.assertEqual({"Gray8", "GrayAlpha8", "Rgb8", "Rgba8", "Bgra8", "Gray16", "GrayAlpha16", "Rgb16", "Rgba16",
                          "GrayFloat32", "RgbFloat32"}, {case["frameFormat"] for case in cases["pnm"]})

        for frame in ("Rgb8", "Rgba8", "Bgra8"):
            for linear in (False, True):
                self.assertTrue(any(case["frameFormat"] == frame and case["options"]["linearColorspace"] == linear
                                    for case in cases["qoi"]), (frame, linear))

        for fmt in ("bmp", "ico", "tga"):
            for quantizer in QUANTIZERS:
                for dither in DITHERS:
                    self.assertTrue(has(fmt, sources=["colours-257"], quantizer=quantizer, dither=dither),
                                    (fmt, quantizer, dither))

    def test_lossless_cases_are_marked(self):
        # Every corpus has cases that must decode back to their frame, and the formats that reduce colours have
        # cases that need not.
        for fmt in FORMATS:
            _, document = corpus(fmt)
            exact = {case["exact"] for case in document["cases"]}
            self.assertEqual({True} if fmt in ("pnm", "qoi") else {True, False}, exact, fmt)

    @unittest.skipUnless(TOOLS_DIR, "SIMPLE_TOOLS_DIR is not set")
    def test_reference_checks_reject_a_wrong_output(self):
        tools = {name: os.path.join(TOOLS_DIR, name) for name in os.listdir(TOOLS_DIR)}
        pixels = [(10, 20, 30, 255), (10, 20, 30, 255), (200, 100, 0, 255), (0, 0, 0, 255)]
        work = tempfile.mkdtemp(prefix="simple-encode-check-", dir=os.environ.get("TMPDIR"))
        try:
            os.makedirs(os.path.join(work, "sources"))
            pam(os.path.join(work, "sources", "four.pam"), 2, 2, pixels)
            sources = [{"name": "four", "file": "sources/four.pam", "width": 2, "height": 2}]
            managed = os.path.join(work, "managed")
            pam(f"{managed}-0.pam", 2, 2, [tuple(v * 257 for v in pixel) for pixel in pixels], maxval=65535)

            def check(fmt, case, output):
                document = {"sources": sources, "cases": [case]}
                return generate.simple_encode_check(f"{fmt}-encode", document, case, work, output, managed, tools,
                                                    os.path.join(work, "scratch"), set())

            # Two PNM cases: a raw pixmap written by hand.
            ppm = os.path.join(work, "four.pnm")
            body = b"".join(bytes(pixel[:3]) for pixel in pixels)
            with open(ppm, "wb") as f:
                f.write(b"P6\n2 2\n255\n" + body)
            lossless = {"id": "four", "sources": ["four"], "frameFormat": "Rgb8", "exact": True,
                        "options": {"format": "Ppm", "plain": False}}
            reduced = dict(lossless, id="four-reduced", exact=False)
            self.assertEqual([], check("pnm", lossless, ppm))
            self.assertEqual([], check("pnm", reduced, ppm))

            # One output's pixels are changed: the reference no longer reads what the managed decoder read.
            changed = os.path.join(work, "changed.pnm")
            with open(changed, "wb") as f:
                f.write(b"P6\n2 2\n255\n" + bytes([body[0] ^ 1]) + body[1:])
            for case in (lossless, reduced):
                failures = check("pnm", case, changed)
                self.assertEqual(1, len(failures), failures)
                self.assertIn("pnm_reference", failures[0])

            # The output and the managed decode agree with each other and not with the source.
            other = [(11, 20, 30, 255)] + pixels[1:]
            pam(f"{managed}-0.pam", 2, 2, [tuple(v * 257 for v in pixel) for pixel in other], maxval=65535)
            failures = check("pnm", lossless, changed)
            self.assertEqual(1, len(failures), failures)
            self.assertIn("source", failures[0])
            self.assertEqual([], check("pnm", reduced, changed))
            pam(f"{managed}-0.pam", 2, 2, [tuple(v * 257 for v in pixel) for pixel in pixels], maxval=65535)

            # QOI: the bytes are qoi.h's, and one other byte is a failure though the pixels are the same.
            qoi = os.path.join(work, "four.qoi")
            canonical = os.path.join(work, "four-canonical.pam")
            shutil.copy(f"{managed}-0.pam", canonical)
            subprocess.run([tools["qoi_reference"], "--encode", canonical, "4", qoi], check=True, timeout=60)
            case = {"id": "four", "sources": ["four"], "frameFormat": "Rgba8", "exact": True,
                    "options": {"linearColorspace": False}}
            self.assertEqual([], check("qoi", case, qoi))
            with open(qoi, "rb") as f:
                data = bytearray(f.read())
            data[13] = 1
            linear = os.path.join(work, "four-linear.qoi")
            with open(linear, "wb") as f:
                f.write(data)
            failures = check("qoi", case, linear)
            self.assertEqual(1, len(failures), failures)
            self.assertIn("qoi_encode", failures[0])
            self.assertEqual([], check("qoi", dict(case, options={"linearColorspace": True}), linear))
        finally:
            shutil.rmtree(work, ignore_errors=True)


def tiff_file(strips, compression=8, level=6):
    """A classic little-endian gray TIFF, 4 pixels wide, of the given strips: each a list of rows, stored compressed by
    zlib at level (compression 8) or as they are (1); StripOffsets and StripByteCounts are LONG arrays."""
    stored = [zlib.compress(b"".join(rows), level) if compression == 8 else b"".join(rows) for rows in strips]
    rows = sum(len(strip) for strip in strips)
    entries = [(256, 4, 1, 4), (257, 4, 1, rows), (258, 3, 1, 8), (259, 3, 1, compression), (262, 3, 1, 1),
               (273, 4, len(stored), None), (277, 3, 1, 1), (278, 4, 1, len(strips[0])), (279, 4, len(stored), None)]
    ifd = 8
    arrays = ifd + 2 + 12 * len(entries) + 4
    data = arrays + 8 * len(stored)
    offsets, at = [], data
    for strip in stored:
        offsets.append(at)
        at += len(strip)
    out = bytearray(b"II*\0" + struct.pack("<I", ifd) + struct.pack("<H", len(entries)))
    for tag, kind, count, value in entries:
        if tag == 273:
            value = arrays if len(stored) > 1 else offsets[0]
        elif tag == 279:
            value = arrays + 4 * len(stored) if len(stored) > 1 else len(stored[0])
        out += struct.pack("<HHII", tag, kind, count, value) if kind == 4 else struct.pack("<HHIHH", tag, kind, count, value, 0)
    out += struct.pack("<I", 0)
    out += struct.pack(f"<{len(stored)}I", *offsets) + struct.pack(f"<{len(stored)}I", *(len(s) for s in stored))
    return bytes(out + b"".join(stored))


class TiffEncodeCorpusTests(unittest.TestCase):
    def test_format_registered(self):
        row = generate.FORMATS["tiff-encode"]
        self.assertEqual(("encode", "simple-encode-host", "libtiff"), (row["kind"], row["host"], row["build"]))
        self.assertEqual(300, generate.ENCODE_CASE_CAPS["tiff-encode"])
        self.assertIn("tiff-encode", generate.SIMPLE_ENCODE)
        self.assertEqual(("tiff_reference",), generate.simple_encode_tool_names("libtiff"))

    def test_case_matrix(self):
        directory, document = corpus("tiff")
        cases = document["cases"]
        self.assertLessEqual(len(cases), 300)
        self.assertEqual(len(cases), len({case["id"] for case in cases}))
        size = sum(os.path.getsize(os.path.join(root, name)) for root, _, names in os.walk(directory) for name in names)
        self.assertLessEqual(size, 2_097_152)
        self.assertEqual({source["name"] for source in document["sources"]}, {n for case in cases for n in case["sources"]})
        for frame, _ in generate.TIFF_ENCODE_FRAMES:
            for compression in generate.TIFF_ENCODE_COMPRESSIONS:
                self.assertTrue(any(case["frameFormat"] == frame and case["options"] == {"compression": compression}
                                    for case in cases), (frame, compression))
        for case in cases:
            self.assertTrue(case["exact"] and len(case["sha256"]) == 64 and "pending" not in case, case["id"])
            zip_case = case["options"]["compression"] == "Zip"
            self.assertEqual("inflated" if zip_case else "file", case["hashMode"], case["id"])
        for frame in ("Rgba8", "Rgba16"):
            for compression in generate.TIFF_ENCODE_COMPRESSIONS:
                self.assertTrue(any(case["sources"] == ["strips"] and case["frameFormat"] == frame
                                    and case["options"]["compression"] == compression for case in cases))
        self.assertTrue(any(case["icc"] for case in cases))

    def test_inflated_hash_reads_the_strips_not_their_deflate_bytes(self):
        rows = [[bytes([i, i + 1, i + 2, i + 3]) for i in range(0, 12, 4)], [b"\x10\x20\x30\x40"]]
        expected = hashlib.sha256(b"".join(b"".join(strip) for strip in rows)).hexdigest()
        work = tempfile.mkdtemp(prefix="tiff-encode-hash-", dir=os.environ.get("TMPDIR"))
        try:
            # Stored blocks, the best compression, and one strip of every row: three files, one hash.
            files = [tiff_file(rows, level=0), tiff_file(rows, level=9), tiff_file([rows[0] + rows[1]])]
            self.assertNotEqual(files[0], files[1])
            for k, data in enumerate(files):
                path = os.path.join(work, f"{k}.tif")
                with open(path, "wb") as f:
                    f.write(data)
                self.assertEqual(expected, generate.tiff_inflated_sha256(path), k)
            with open(path, "wb") as f:
                f.write(b"MM\0*" + files[0][4:])
            with self.assertRaises(generate.GenerateError):
                generate.tiff_inflated_sha256(path)
        finally:
            shutil.rmtree(work, ignore_errors=True)

    @unittest.skipUnless(TIFF_TOOL and os.path.isfile(TIFF_TOOL), "TIFF_REFERENCE_TOOL is not set")
    def test_reference_check_rejects_a_file_libtiff_warns_about(self):
        work = tempfile.mkdtemp(prefix="tiff-encode-check-", dir=os.environ.get("TMPDIR"))
        try:
            pixels = [(v, v, v, 255) for v in (10, 20, 30, 40, 50, 60, 70, 80)]
            os.makedirs(os.path.join(work, "sources"))
            pam(os.path.join(work, "sources", "gray.pam"), 4, 2, pixels)
            sources = [{"name": "gray", "file": "sources/gray.pam", "width": 4, "height": 2}]
            managed = os.path.join(work, "managed")
            pam(f"{managed}-0.pam", 4, 2, [tuple(v * 257 for v in pixel) for pixel in pixels], maxval=65535)
            case = {"id": "gray", "sources": ["gray"], "frameFormat": "Gray8", "exact": True,
                    "options": {"compression": "None"}}

            def check(data):
                output = os.path.join(work, "out.tif")
                with open(output, "wb") as f:
                    f.write(data)
                document = {"sources": sources, "cases": [case]}
                return generate.simple_encode_check("tiff-encode", document, case, work, output, managed,
                                                    {"tiff_reference": TIFF_TOOL}, os.path.join(work, "scratch"), set())

            sound = tiff_file([[bytes([10, 20, 30, 40]), bytes([50, 60, 70, 80])]], compression=1)
            self.assertEqual([], check(sound))
            # The same file with its directory's entries out of order: libtiff warns, so the case fails.
            ifd = 8 + 2
            entries = [sound[ifd + 12 * i : ifd + 12 * (i + 1)] for i in range(9)]
            swapped = sound[:ifd] + b"".join([entries[1], entries[0]] + entries[2:]) + sound[ifd + 12 * 9 :]
            failures = check(swapped)
            self.assertEqual(1, len(failures), failures)
            self.assertIn("libtiff's messages", failures[0])
        finally:
            shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    unittest.main()
