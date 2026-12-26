"""tools/conformance/av1_headers.py and the AVIF decode references of avif_build.py (avif_reference planes and facts,
avif_decode_encode, libaom-inspect's inspect). The fixtures under fixtures/av1 were written by avif_decode_encode:
grain.obu a 10-bit still with libaom's film grain test vector 1, sequence-<n>.obu the samples of an all-intra
sequence, segments.obu a key frame with segmentation (aq-mode 1), still-alpha.avif a still with alpha. The tests that
run the references skip where they are not built."""

import json
import os
import struct
import subprocess
import sys
import tempfile
import unittest
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
FIXTURES = os.path.join(HERE, "fixtures", "av1")
TOOL = os.path.join(CONFORMANCE, "av1_headers.py")
sys.path.insert(0, CONFORMANCE)

import av1_headers  # noqa: E402
import avif_build  # noqa: E402


def fixture(name):
    return os.path.join(FIXTURES, name)


def references_built():
    return subprocess.run([sys.executable, os.path.join(CONFORMANCE, "avif_build.py"), "--check"],
                          capture_output=True, timeout=120).returncode == 0


def run(*args, ok=True):
    result = subprocess.run([sys.executable, TOOL, *args], capture_output=True, text=True, timeout=120)
    if ok and result.returncode != 0:
        raise AssertionError(result.stderr)
    return result


def write_recipe(work, units):
    path = os.path.join(work, "recipe.json")
    with open(path, "w", encoding="utf-8") as f:
        json.dump({"units": units}, f)
    return path


def frame_bits(payload, sequence):
    """(the header's bits as read, the same header written back)."""
    values = {}
    reader = av1_headers.BitReader(payload)
    av1_headers.Syntax(values, reader=reader).uncompressed_header(sequence, [None] * 8)
    writer = av1_headers.BitWriter()
    av1_headers.Syntax(dict(values), writer=writer).uncompressed_header(sequence, [None] * 8)
    read = [(payload[i >> 3] >> (7 - (i & 7))) & 1 for i in range(reader.position)]
    return read, writer.out


class SyntaxTests(unittest.TestCase):
    def test_headers_write_back_bit_exactly(self):
        for name in ("grain.obu", "segments.obu", "sequence-0.obu", "sequence-1.obu", "sequence-2.obu"):
            with self.subTest(name=name):
                sequence = None
                for item in av1_headers.split_obus(av1_headers.read_units(fixture(name))[0]):
                    if item["type"] == av1_headers.OBU_SEQUENCE_HEADER:
                        sequence = av1_headers.parse_sequence(item["payload"])
                        self.assertEqual(item["payload"], av1_headers.write_sequence(sequence))
                    elif item["type"] == av1_headers.OBU_FRAME:
                        read, written = frame_bits(item["payload"], sequence)
                        self.assertEqual(read, written)

    def test_primitive_codings_round_trip(self):
        for n in range(1, 40):
            for value in range(n):
                writer = av1_headers.BitWriter()
                av1_headers.Syntax({"x": value}, writer=writer).ns("x", n)
                values = {}
                av1_headers.Syntax(values, reader=av1_headers.BitReader(writer.bytes())).ns("x", n)
                self.assertEqual(value, values["x"], (n, value))
        for value in (-64, -1, 0, 1, 63):
            writer = av1_headers.BitWriter()
            av1_headers.Syntax({"x": value}, writer=writer).su("x", 7)
            values = {}
            av1_headers.Syntax(values, reader=av1_headers.BitReader(writer.bytes())).su("x", 7)
            self.assertEqual(value, values["x"])
        for value in (0, 1, 2, 6, 1000, 2 ** 31):
            writer = av1_headers.BitWriter()
            av1_headers.Syntax({"x": value}, writer=writer).uvlc("x")
            values = {}
            av1_headers.Syntax(values, reader=av1_headers.BitReader(writer.bytes())).uvlc("x")
            self.assertEqual(value, values["x"])
        for value in (0, 127, 128, 300, 2 ** 32):
            self.assertEqual((value, len(av1_headers.leb128(value))),
                             av1_headers.read_leb128(av1_headers.leb128(value), 0))

    def test_record_holds_the_frame_level_tools(self):
        grain = json.loads(run("read", fixture("grain.obu")).stdout)
        self.assertEqual(10, grain["sequence"]["BitDepth"])
        self.assertEqual(1, grain["sequence"]["reduced_still_picture_header"])
        self.assertEqual(1, grain["frames"][0]["film_grain_params"]["apply_grain"])
        self.assertGreater(grain["frames"][0]["film_grain_params"]["num_y_points"], 0)
        segments = json.loads(run("read", fixture("segments.obu")).stdout)["frames"][0]
        self.assertEqual(1, segments["segmentation_enabled"])
        self.assertEqual(7, segments["LastActiveSegId"])
        self.assertTrue(all(row[0] for row in segments["FeatureEnabled"]))
        frame = json.loads(run("read", fixture("sequence-1.obu")).stdout)["frames"][0]
        self.assertEqual((0, 1, 1, 0), (frame["frame_type"], frame["show_frame"], frame["tile_groups"], frame["unit"]))

    def test_compose_hides_and_shows_frames(self):
        with tempfile.TemporaryDirectory() as work:
            recipe = write_recipe(work, [
                [{"frame": fixture("sequence-0.obu")}],
                [{"frame": fixture("sequence-1.obu"), "hidden": 2}, {"show_existing": 1}],
                [{"frame": fixture("sequence-2.obu"), "hidden": 4}, {"frame": fixture("sequence-0.obu")}],
                [{"frame": fixture("sequence-1.obu"), "loop_filter_deltas": {"ref": [3]}}],
            ])
            out = os.path.join(work, "out.ivf")
            run("compose", recipe, "--out", out)
            record = json.loads(run("read", out).stdout)
        frames = [(f["unit"], f["frame_type"], f.get("show_frame"), f["show_existing_frame"], f["refresh_frame_flags"])
                  for f in record["frames"]]
        self.assertEqual([(0, 0, 1, 0, 255), (1, 2, 0, 0, 2), (1, 2, None, 1, 0), (2, 2, 0, 0, 4), (2, 0, 1, 0, 255),
                          (3, 0, 1, 0, 255)], frames)
        self.assertEqual(1, record["frames"][1]["showable_frame"])
        self.assertEqual(3, record["frames"][-1]["loop_filter_ref_deltas"][0])
        self.assertEqual(4, record["units"])

    def test_compose_refuses_what_would_break_the_stream(self):
        cases = {
            "an emptied slot": [[{"frame": fixture("sequence-1.obu"), "hidden": 4},
                                 {"frame": fixture("sequence-0.obu")}], [{"show_existing": 2}]],
            "a shown key frame": [[{"frame": fixture("sequence-0.obu")}], [{"show_existing": 0}]],
            "every slot": [[{"frame": fixture("sequence-0.obu"), "hidden": 255}]],
            "a reduced header": [[{"frame": fixture("grain.obu"), "hidden": 1}]],
            "pre-skip segment ids": [[{"frame": fixture("segments.obu"), "segment_features": {"3": {"5": 1}}}]],
            "another sequence header": [[{"frame": fixture("sequence-0.obu")}, {"frame": fixture("segments.obu")}]],
        }
        with tempfile.TemporaryDirectory() as work:
            for name, units in cases.items():
                with self.subTest(case=name):
                    result = run("compose", write_recipe(work, units), "--out", os.path.join(work, "x.ivf"), ok=False)
                    self.assertEqual(1, result.returncode, result.stdout)
                    self.assertTrue(result.stderr.startswith("av1_headers: "), result.stderr)

    def test_ivf_and_extract(self):
        with tempfile.TemporaryDirectory() as work:
            out = os.path.join(work, "s.ivf")
            names = [fixture(f"sequence-{i}.obu") for i in range(3)]
            run("ivf", "--out", out, *names)
            units = av1_headers.read_units(out)
            self.assertEqual([av1_headers.read_units(name)[0] for name in names], units)
            with open(out, "rb") as f:
                self.assertEqual((b"DKIF", 32, b"AV01", 32, 24, 3), struct.unpack_from("<4s2xH4sHH8xI", f.read(32)))
            listed = json.loads(run("extract", fixture("still-alpha.avif"), "--out", work).stdout)
            self.assertEqual(["item-1.obu", "item-2.obu"], listed)
            for name in listed:
                record = json.loads(run("read", os.path.join(work, name)).stdout)
                self.assertEqual(1, len(record["frames"]))


@unittest.skipUnless(references_built(), "the AV1 references are not built (python3 tools/conformance/avif_build.py)")
class ReferenceTests(unittest.TestCase):
    def planes(self, path, decoder, *flags):
        result = subprocess.run([avif_build.reference_path(), "planes", path, "--decoder", decoder, *flags],
                                capture_output=True, text=True, timeout=120)
        self.assertIn(result.returncode, (0, 3), result.stderr)
        return json.loads(result.stdout)

    def frames(self, path, *flags):
        """Each frame's MD5, after checking that dav1d and libaom agree on every plane."""
        dav1d, aom = self.planes(path, "dav1d", *flags), self.planes(path, "aom", *flags)
        self.assertNotIn("error", dav1d)
        self.assertEqual(dav1d, aom)
        return [frame["frame"] for frame in dav1d["frames"]]

    def test_composed_frames_decode_as_their_key_frames(self):
        alone = [self.frames(fixture(f"sequence-{i}.obu"))[0] for i in range(3)]
        with tempfile.TemporaryDirectory() as work:
            recipe = write_recipe(work, [
                [{"frame": fixture("sequence-0.obu")}],
                [{"frame": fixture("sequence-1.obu"), "hidden": 2}, {"show_existing": 1}],
                [{"frame": fixture("sequence-2.obu"), "hidden": 4}, {"frame": fixture("sequence-0.obu")}],
                [{"frame": fixture("sequence-1.obu"), "hidden": 8}, {"show_existing": 3}],
                [{"frame": fixture("sequence-1.obu"), "loop_filter_deltas": {"ref": [6]}}],
            ])
            out = os.path.join(work, "out.ivf")
            run("compose", recipe, "--out", out)
            composed = self.frames(out)
            changed = {"frame": fixture("segments.obu"),
                       "segment_features": {str(i): {"0": 40, "1": 20} for i in range(8)}}
            run("compose", write_recipe(work, [[{"frame": fixture("segments.obu")}], [changed]]), "--out", out)
            segments = self.frames(out)
        self.assertEqual([alone[0], alone[1], alone[0], alone[1]], composed[:4])
        self.assertNotEqual(alone[1], composed[4])
        self.assertEqual(self.frames(fixture("segments.obu")), segments[:1])
        self.assertNotEqual(segments[0], segments[1])

    def test_grain_is_applied_unless_skipped(self):
        on, off = self.frames(fixture("grain.obu")), self.frames(fixture("grain.obu"), "--no-grain")
        self.assertNotEqual(on, off)
        plain = self.frames(fixture("sequence-0.obu"))
        self.assertEqual(plain, self.frames(fixture("sequence-0.obu"), "--no-grain"))

    def test_facts_and_planes_agree(self):
        result = subprocess.run([avif_build.reference_path(), "facts", fixture("still-alpha.avif")],
                                capture_output=True, text=True, timeout=120)
        self.assertEqual(0, result.returncode, result.stderr)
        facts = json.loads(result.stdout)
        self.assertEqual((32, 24, 8, "420", True, 1), (facts["width"], facts["height"], facts["depth"],
                                                       facts["layout"], facts["alpha"], facts["frames"]))
        with tempfile.TemporaryDirectory() as work:
            run("extract", fixture("still-alpha.avif"), "--out", work)
            colour = self.planes(os.path.join(work, "item-1.obu"), "dav1d")["frames"][0]
            alpha = self.planes(os.path.join(work, "item-2.obu"), "dav1d")["frames"][0]
        planes = facts["planes"][0]
        self.assertEqual((colour["y"], colour["u"], colour["v"], alpha["y"]),
                         (planes["y"], planes["u"], planes["v"], planes["a"]))
        broken = subprocess.run([avif_build.reference_path(), "facts", fixture("grain.obu")], capture_output=True,
                                text=True, timeout=120)
        self.assertEqual(3, broken.returncode)
        self.assertEqual("parse", json.loads(broken.stdout)["stage"])

    def test_encoder_forces_screen_content_and_inspect_counts_it(self):
        with tempfile.TemporaryDirectory() as work:
            source = os.path.join(work, "source.png")
            rows = bytearray()
            for y in range(64):
                rows.append(0)
                for x in range(64):
                    rows += bytes((255, 255, 255) if (x // 4 + y // 4) % 3 else (20, 40, 200))

            def chunk(kind, data):
                return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

            with open(source, "wb") as f:
                f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 64, 64, 8, 2, 0, 0, 0))
                        + chunk(b"IDAT", zlib.compress(bytes(rows))) + chunk(b"IEND", b""))
            encoded = os.path.join(work, "screen.avif")
            result = subprocess.run([avif_build.tool_path("avif_decode_encode"), "--out", encoded, "--depth", "8",
                                     "--yuv", "444", "--quality", "60", "--aom", "enable-palette=1",
                                     "--aom", "tune-content=screen", source], capture_output=True, text=True,
                                    timeout=300)
            self.assertEqual(0, result.returncode, result.stderr)
            run("extract", encoded, "--out", work)
            ivf = os.path.join(work, "screen.ivf")
            run("ivf", "--out", ivf, os.path.join(work, "item-1.obu"))
            inspected = subprocess.run([avif_build.inspect_path(), ivf], capture_output=True, text=True, timeout=120)
        self.assertEqual(0, inspected.returncode, inspected.stderr)
        # inspect prints one object per decoded frame and a closing null.
        frames = [frame for frame in json.loads(inspected.stdout) if frame is not None]
        self.assertEqual(1, len(frames))
        counts = frames[0]["tools"]
        self.assertEqual(40, len(counts))
        self.assertGreater(counts[0], 0)
        self.assertGreater(counts[1], 0, "no luma palette block")
        if counts[0] > counts[6]:
            self.assertGreater(sum(counts[10:26]) + counts[32], 0, "non-skip blocks but no transform block")


if __name__ == "__main__":
    unittest.main()
