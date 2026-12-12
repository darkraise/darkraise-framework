"""The AV1 references of the AVIF encoder (libavif with libaom and dav1d, built from source by
tools/conformance/avif_build.py). The integration test skips where the references are not built."""

import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
BUILD = os.path.join(CONFORMANCE, "avif_build.py")
sys.path.insert(0, CONFORMANCE)

import avif_build  # noqa: E402

VECTORS = os.path.join(CONFORMANCE, "av1_vectors.py")
ROOT = os.path.dirname(os.path.dirname(HERE))


def references_built():
    return subprocess.run([sys.executable, BUILD, "--check"], capture_output=True, timeout=120).returncode == 0


def write_png(path, width, height):
    """An 8-bit RGB PNG with gradients in each channel and a hard edge, so every plane carries detail."""
    rows = bytearray()
    for y in range(height):
        rows.append(0)
        for x in range(width):
            edge = 200 if (x // 8 + y // 8) % 2 else 40
            rows += bytes(((x * 255) // (width - 1), (y * 255) // (height - 1), edge))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    header = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(bytes(rows)))
                + chunk(b"IEND", b""))


class AvifToolsTests(unittest.TestCase):
    def test_tools_pinned(self):
        with open(os.path.join(CONFORMANCE, "avif_tools.json"), encoding="utf-8") as f:
            pins = json.load(f)
        for name in ("libavif", "libaom", "dav1d"):
            with self.subTest(name=name):
                self.assertIn(name, pins)
                self.assertTrue(pins[name]["url"].startswith("https://"), pins[name]["url"])
                self.assertRegex(pins[name]["sha256"], r"^[0-9a-f]{64}$")
                self.assertTrue(pins[name]["version"])
        self.assertEqual("1.4.2", pins["libavif"]["version"])

        tags = avif_build.libavif_ext_tags(pins)
        if tags is None:
            self.skipTest("the libavif 1.4.2 source archive is not in the cache")
        self.assertEqual(tags["libaom"], pins["libaom"]["version"])
        self.assertEqual(tags["dav1d"], pins["dav1d"]["version"])

    def test_reference_roundtrip_of_avifenc(self):
        if not references_built():
            self.skipTest("the AV1 references are not built (python3 tools/conformance/avif_build.py)")
        tool = avif_build.reference_path()

        with tempfile.TemporaryDirectory() as work:
            source = os.path.join(work, "source.png")
            encoded = os.path.join(work, "out.avif")
            write_png(source, 64, 48)
            result = subprocess.run(
                [tool, "avifenc", source, "--speed", "9", "--quality", "60", "--depth", "8", "--yuv", "420",
                 "--matrix", "bt601", "--range", "full", "--out", encoded, "--psnr"],
                capture_output=True, text=True, timeout=600)
            self.assertEqual(0, result.returncode, result.stderr)
            report = json.loads(result.stdout)
            self.assertEqual({"bytes", "psnr_y", "psnr_cb", "psnr_cr"}, set(report))
            self.assertEqual(os.path.getsize(encoded), report["bytes"])
            for key in ("psnr_y", "psnr_cb", "psnr_cr"):
                self.assertGreater(report[key], 20.0, key)
                self.assertLess(report[key], 100.0, key)

            decoded = {}
            for decoder in ("dav1d", "aom"):
                out = os.path.join(work, f"{decoder}.y4m")
                result = subprocess.run([tool, "decode", encoded, "--decoder", decoder, "--out", out],
                                        capture_output=True, text=True, timeout=600)
                self.assertEqual(0, result.returncode, result.stderr)
                with open(out, "rb") as f:
                    decoded[decoder] = f.read()
            header = decoded["dav1d"].split(b"\n", 1)[0].decode()
            self.assertRegex(header, r"^YUV4MPEG2 W64 H48 F25:1 Ip A0:0 C420jpeg XYSCSS=420JPEG XCOLORRANGE=FULL$")
            self.assertEqual(len(header) + 1 + len(b"FRAME\n") + 64 * 48 + 2 * 32 * 24, len(decoded["dav1d"]))
            self.assertEqual(decoded["dav1d"], decoded["aom"])

    def vectors(self, kernel, work):
        result = subprocess.run([sys.executable, VECTORS, kernel, "--out", work], capture_output=True, text=True,
                                timeout=3600)
        self.assertEqual(0, result.returncode, result.stderr)
        with open(os.path.join(work, f"{kernel}.json"), encoding="utf-8") as f:
            vectors = json.load(f)
        self.assertEqual(kernel, vectors["kernel"])
        self.assertEqual(avif_build.load_pins()["libaom"]["version"], vectors["libaom"])
        return vectors["cases"]

    def test_vectors_entenc(self):
        if not references_built():
            self.skipTest("the AV1 references are not built (python3 tools/conformance/avif_build.py)")
        with tempfile.TemporaryDirectory() as work:
            for kernel, minimum in (("entenc", 64), ("obu-header", 24)):
                with self.subTest(kernel=kernel):
                    cases = self.vectors(kernel, work)
                    self.assertGreaterEqual(len(cases), minimum)
                    for case in cases:
                        self.assertRegex(case["out"], r"^([0-9a-f]{2})*$")
                    self.assertGreater(len({case["out"] for case in cases}), minimum // 2, "the outputs barely vary")

    def test_vectors_speed_features(self):
        if not references_built():
            self.skipTest("the AV1 references are not built (python3 tools/conformance/avif_build.py)")
        with tempfile.TemporaryDirectory() as work:
            cases = self.vectors("speed-features", work)
        for speed in (6, 9):
            self.assertTrue(any(case["in"]["speed"] == speed for case in cases), speed)
        for case in cases:
            self.assertEqual(0, case["out"]["allow_screen_content_tools"], "the screen-content edit is not applied")
        def fields(speed):
            return {json.dumps({k: v for k, v in case["out"].items() if k != "base_qindex"}, sort_keys=True)
                    for case in cases if case["in"]["speed"] == speed and case["in"]["width"] == 1280
                    and case["in"]["cq"] == 10}
        self.assertNotEqual(fields(6), fields(9))

    def test_roundtrip_runner_writes_cases(self):
        if not shutil.which("dotnet"):
            # CI's Tool tests step has no dotnet on PATH; the dev host builds and runs the host.
            self.skipTest("dotnet is needed")
        result = subprocess.run([sys.executable, "-m", "unittest", "tools.tests.test_avif_roundtrip"],
                                capture_output=True, text=True, timeout=600, cwd=ROOT)
        self.assertEqual(0, result.returncode, result.stderr)
        sys.path.insert(0, HERE)
        import test_avif_roundtrip
        with tempfile.TemporaryDirectory() as work:
            host = test_avif_roundtrip.build_host(os.path.join(work, "host"))
            cases = os.path.join(work, "cases.json")
            with open(cases, "w", encoding="utf-8") as f:
                json.dump([{"id": "first", "width": 9, "height": 7, "layout": "mono", "qindex": 128},
                           {"id": "second", "width": 16, "height": 8, "layout": "420", "qindex": 60}], f)
            result = subprocess.run(host + ["--cases", cases, "--out", os.path.join(work, "out")],
                                    capture_output=True, text=True, timeout=600)
            written = sorted(os.listdir(os.path.join(work, "out")))
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual([{"id": "first", "status": "Written"}, {"id": "second", "status": "Written"}],
                         [json.loads(line) for line in result.stdout.splitlines()])
        self.assertEqual(["first.avif", "first.y4m", "second.avif", "second.y4m"], written)


if __name__ == "__main__":
    unittest.main()
