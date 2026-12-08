import json
import os
import re
import struct
import subprocess
import sys
import tempfile
import unittest
import zlib

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance"))
import generate  # noqa: E402

GENERATE = os.path.join(generate.HERE, "generate.py")
FORMATS = ("bmp", "ico", "tga", "pnm", "qoi")
RECIPES = ("libnsbmp", "libnsbmp-libpng", "stb", "netpbm", "qoi")
TOOLS_DIR = os.environ.get("SIMPLE_TOOLS_DIR")
HEX64 = re.compile(r"^[0-9a-f]{64}$")
HEX40 = re.compile(r"^[0-9a-f]{40}$")
RED, BLUE = (65535, 0, 0, 65535), (0, 0, 65535, 65535)


def load_source(fmt):
    with open(os.path.join(generate.DEFAULT_ROOT, fmt, "source.json"), encoding="utf-8") as f:
        return json.load(f)


def read_pam(path):
    """(width, height, [(r, g, b, a), ...]) of a canonical RGBA16 PAM."""
    with open(path, "rb") as f:
        data = f.read()
    end = data.index(b"ENDHDR\n") + len(b"ENDHDR\n")
    fields = dict(line.split(" ", 1) for line in data[:end].decode().splitlines()[1:-1])
    if (fields["DEPTH"], fields["MAXVAL"], fields["TUPLTYPE"]) != ("4", "65535", "RGB_ALPHA"):
        raise AssertionError(f"not a canonical RGBA16 PAM: {fields}")
    width, height = int(fields["WIDTH"]), int(fields["HEIGHT"])
    samples = struct.unpack(f">{width * height * 4}H", data[end:])
    return width, height, [samples[i:i + 4] for i in range(0, len(samples), 4)]


def canonical_pam(width, height, pixels):
    header = f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode()
    return header + b"".join(struct.pack(">4H", *p) for p in pixels)


def bmp_24bit_red_blue():
    row = bytes((0, 0, 255, 255, 0, 0)) + bytes(2)
    info = struct.pack("<IiiHHIIiiII", 40, 2, 1, 1, 24, 0, len(row), 2835, 2835, 0, 0)
    return b"BM" + struct.pack("<IHHI", 14 + len(info) + len(row), 0, 0, 14 + len(info)) + info + row


def tga_24bit_red_blue():
    header = struct.pack("<BBBHHBHHHHBB", 0, 0, 2, 0, 0, 0, 0, 0, 2, 1, 24, 0x20)
    return header + bytes((0, 0, 255, 255, 0, 0))


def qoi_red_blue():
    end = bytes(7) + b"\x01"
    return b"qoif" + struct.pack(">IIBB", 2, 1, 4, 0) + bytes((0xFE, 255, 0, 0, 0xFE, 0, 0, 255)) + end


def icon_bmp_entry(width, height, bgra_rows):
    """A 32-bit BMP icon payload: BITMAPINFOHEADER with the doubled height, the rows bottom-up, a zero AND mask, and
    zero padding to 54 bytes: libnsbmp 0.1.7 measures an entry as if it held a 14-byte file header
    (src/libnsbmp.c bmp_info_header_parse) and refuses a shorter one with BMP_INSUFFICIENT_DATA."""
    info = struct.pack("<IiiHHIIiiII", 40, width, height * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    mask_row = bytes(((width + 31) // 32) * 4)
    payload = info + b"".join(bytes(r) for r in reversed(bgra_rows)) + mask_row * height
    return payload + bytes(max(0, 54 - len(payload)))


def png_rgba_1x1(rgba):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    ihdr = struct.pack(">IIBBBBB", 1, 1, 8, 6, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(b"\x00" + bytes(rgba)))
            + chunk(b"IEND", b""))


def icon(entries):
    """An icon file of (width, height, bits, payload) entries, payloads in directory order."""
    offset = 6 + 16 * len(entries)
    directory, payloads = b"", b""
    for width, height, bits, payload in entries:
        directory += struct.pack("<BBBBHHII", width, height, 0, 0, 1, bits, len(payload), offset + len(payloads))
        payloads += payload
    return struct.pack("<HHH", 0, 1, len(entries)) + directory + payloads


class RecipeTests(unittest.TestCase):
    def test_formats_registered(self):
        for fmt, recipe in zip(FORMATS, RECIPES):
            spec = generate.FORMATS[fmt]
            self.assertEqual(spec["source"], f"{fmt}_reference.c", fmt)
            self.assertEqual(spec["tolerance"], f"conformance/{fmt}", fmt)
            self.assertEqual(spec["kind"], "decode", fmt)
            self.assertEqual(spec["build"], recipe, fmt)
            self.assertIn(recipe, generate.BUILD_ONLY_RECIPES)

    def test_sources_pinned(self):
        sources = {fmt: load_source(fmt)["sources"] for fmt in FORMATS}
        for fmt, entries in sources.items():
            self.assertTrue(entries, fmt)
            for entry in entries:
                for field in ("name", "kind", "url", "version", "origin", "licence"):
                    self.assertTrue(isinstance(entry.get(field), str) and entry[field], (fmt, field))
                self.assertRegex(entry["sha256"], HEX64, fmt)
                self.assertIsInstance(entry["size"], int)
                self.assertGreater(entry["size"], 0, fmt)

        (bmp,), (ico,) = sources["bmp"], sources["ico"]
        self.assertEqual((bmp["name"], ico["name"]), ("libnsbmp", "libnsbmp"))
        self.assertEqual(bmp["sha256"], ico["sha256"])
        self.assertGreaterEqual(tuple(int(part) for part in bmp["version"].split(".")), (0, 1, 7))

        self.assertEqual(sorted(e["name"] for e in sources["tga"]), ["stb_image.h", "stb_image_write.h"])
        self.assertEqual(len({e["version"] for e in sources["tga"]}), 1)
        self.assertRegex(sources["tga"][0]["version"], HEX40)

        (qoi,) = sources["qoi"]
        self.assertEqual(qoi["name"], "qoi.h")
        self.assertRegex(qoi["version"], HEX40)

        (netpbm,) = sources["pnm"]
        self.assertRegex(netpbm["url"], r"/netpbm-[0-9.]+\.tgz$")

    def test_tools_lines(self):
        def tools_line(fmt):
            result = subprocess.run([sys.executable, GENERATE, fmt, "--tools"], capture_output=True, text=True,
                                    timeout=60)
            self.assertEqual(result.returncode, 0, result.stderr)
            return result.stdout.strip()

        for fmt in ("bmp", "tga", "pnm", "qoi"):
            self.assertEqual(tools_line(fmt), "cc=gcc python3 curl git-lfs", fmt)
        self.assertEqual(tools_line("ico"), tools_line("png"))
        self.assertIn("pkg:libpng=libpng-dev", tools_line("ico"))


@unittest.skipUnless(TOOLS_DIR, "SIMPLE_TOOLS_DIR names the directory of the built reference tools")
class ToolTests(unittest.TestCase):
    def tool(self, name):
        path = os.path.join(TOOLS_DIR, name)
        self.assertTrue(os.access(path, os.X_OK), path)
        return path

    def run_tool(self, *args):
        return subprocess.run(list(args), capture_output=True, text=True, timeout=60)

    def write(self, work, name, data):
        path = os.path.join(work, name)
        with open(path, "wb") as f:
            f.write(data)
        return path

    def test_each_tool_decodes_a_hand_written_file(self):
        bgra_row = [(0, 0, 255, 255), (255, 0, 0, 255)]
        inputs = {
            "bmp_reference": bmp_24bit_red_blue(),
            "tga_reference": tga_24bit_red_blue(),
            "pnm_reference": b"P6 2 1 255\n" + bytes((255, 0, 0, 0, 0, 255)),
            "qoi_reference": qoi_red_blue(),
            "ico_reference": icon([(2, 1, 32, icon_bmp_entry(2, 1, [sum(bgra_row, ())]))]),
        }
        with tempfile.TemporaryDirectory() as work:
            for name, data in inputs.items():
                source = self.write(work, f"{name}.in", data)
                if name == "ico_reference":
                    prefix = os.path.join(work, "icon")
                    result = self.run_tool(self.tool(name), source, prefix)
                    out = f"{prefix}-0.pam"
                else:
                    out = os.path.join(work, f"{name}.pam")
                    result = self.run_tool(self.tool(name), source, out)
                self.assertEqual(result.returncode, 0, (name, result.stderr))
                self.assertEqual(read_pam(out), (2, 1, [RED, BLUE]), name)

    def test_each_tool_refuses_garbage(self):
        with tempfile.TemporaryDirectory() as work:
            garbage = self.write(work, "garbage", bytes(64))
            for name in ("bmp_reference", "ico_reference", "tga_reference", "pnm_reference", "qoi_reference"):
                out = os.path.join(work, f"{name}-out")
                result = self.run_tool(self.tool(name), garbage, out)
                self.assertEqual(result.returncode, 3, (name, result.stdout, result.stderr))
                self.assertTrue(result.stderr.strip(), name)
                self.assertEqual([f for f in os.listdir(work) if f.startswith(f"{name}-out")], [], name)
                self.assertEqual(self.run_tool(self.tool(name)).returncode, 2, name)

    def test_ico_reference_lists_entries(self):
        data = icon([(1, 1, 32, icon_bmp_entry(1, 1, [(10, 20, 30, 255)])), (1, 1, 32, png_rgba_1x1((30, 20, 10, 255)))])
        with tempfile.TemporaryDirectory() as work:
            prefix = os.path.join(work, "icon")
            result = self.run_tool(self.tool("ico_reference"), self.write(work, "two.ico", data), prefix)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(result.stdout.splitlines(), ["0 1 1 32 bmp 0 0", "1 1 1 32 png 0 0"])
            expected = (30 * 257, 20 * 257, 10 * 257, 65535)
            self.assertEqual(read_pam(f"{prefix}-0.pam"), (1, 1, [expected]))
            self.assertEqual(read_pam(f"{prefix}-1.pam"), (1, 1, [expected]))

    def test_pnm_reference_scales_to_the_delivered_depth(self):
        cases = ((b"P2 1 1 7\n1\n", 9252), (b"P2 1 1 1023\n512\n", 32800))
        with tempfile.TemporaryDirectory() as work:
            for index, (data, sample) in enumerate(cases):
                out = os.path.join(work, f"{index}.pam")
                result = self.run_tool(self.tool("pnm_reference"), self.write(work, f"{index}.pgm", data), out)
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertEqual(read_pam(out), (1, 1, [(sample, sample, sample, 65535)]), data)

    def test_qoi_reference_encodes(self):
        pam = canonical_pam(2, 1, [RED, BLUE])
        with tempfile.TemporaryDirectory() as work:
            source = self.write(work, "in.pam", pam)
            encoded = os.path.join(work, "out.qoi")
            result = self.run_tool(self.tool("qoi_reference"), "--encode", source, "4", encoded)
            self.assertEqual(result.returncode, 0, result.stderr)
            with open(encoded, "rb") as f:
                self.assertEqual(f.read(4), b"qoif")
            decoded = os.path.join(work, "back.pam")
            result = self.run_tool(self.tool("qoi_reference"), encoded, decoded)
            self.assertEqual(result.returncode, 0, result.stderr)
            with open(decoded, "rb") as f:
                self.assertEqual(f.read(), pam)

    def test_qoi_reference_encodes_samples_that_are_white_space(self):
        # The raster starts right after the header's newline, with samples whose bytes are a line feed, a tab and a
        # space.
        pam = canonical_pam(2, 1, [(10 * 257, 9 * 257, 32 * 257, 65535), (13 * 257, 11 * 257, 12 * 257, 65535)])
        with tempfile.TemporaryDirectory() as work:
            encoded, decoded = os.path.join(work, "out.qoi"), os.path.join(work, "back.pam")
            result = self.run_tool(self.tool("qoi_reference"), "--encode", self.write(work, "in.pam", pam), "4", encoded)
            self.assertEqual(result.returncode, 0, result.stderr)
            result = self.run_tool(self.tool("qoi_reference"), encoded, decoded)
            self.assertEqual(result.returncode, 0, result.stderr)
            with open(decoded, "rb") as f:
                self.assertEqual(f.read(), pam)


if __name__ == "__main__":
    unittest.main()
