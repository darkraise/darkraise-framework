import argparse
import contextlib
import gzip
import hashlib
import io
import json
import os
import runpy
import shutil
import struct
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import generate  # noqa: E402
import jxl_generate  # noqa: E402

CORPUS = "tests/assets/verification/conformance"
STUB = """import argparse, os
parser = argparse.ArgumentParser()
parser.add_argument("--flavour")
parser.add_argument("--out", required=True)
args = parser.parse_args()
os.makedirs(os.path.join(args.out, "cases"))
os.makedirs(os.path.join(args.out, "references"))
for name, data in (("cases.json", b"{}\\n"), ("source.json", b"{}\\n"), ("cases/a.u8", bytes(range(16))),
                   ("references/a.u8", (args.flavour or "plain").encode())):
    with open(os.path.join(args.out, *name.split("/")), "wb") as f:
        f.write(data)
"""


def call(*argv):
    out, err = io.StringIO(), io.StringIO()
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        status = generate.main(list(argv))
    return status, out.getvalue(), err.getvalue()


class ValuesKindTests(unittest.TestCase):
    def setUp(self):
        self.work = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.work)

    def stub_format(self, arguments=()):
        script = os.path.join(self.work, "stub_generate.py")
        with open(script, "w", encoding="utf-8") as f:
            f.write(STUB)
        formats = dict(generate.FORMATS, stub={"kind": "values", "generator": script, "arguments": list(arguments)})
        patch = mock.patch.object(generate, "FORMATS", formats)
        patch.start()
        self.addCleanup(patch.stop)

    def test_formats_are_registered(self):
        for name, script in (("icc", "icc_generate.py"), ("resample", "resample_generate.py")):
            with self.subTest(name=name):
                spec = generate.FORMATS[name]
                self.assertEqual("values", spec["kind"])
                self.assertEqual(script, spec["generator"])
                self.assertTrue(os.path.isfile(os.path.join(os.path.dirname(generate.__file__), script)))
                status, out, _ = call(name, "--tools")
                self.assertEqual((0, "cc=gcc python3 curl git-lfs\n"), (status, out))

    def test_generates_through_the_corpus_generator(self):
        self.stub_format(arguments=("--flavour", "sweet"))
        first, second = os.path.join(self.work, "gen1"), os.path.join(self.work, "gen2")
        self.assertEqual(0, call("stub", first)[0])
        # A committed corpus makes the references job pass --carry-from; a values corpus carries nothing.
        self.assertEqual(0, call("stub", "--out", second, "--carry-from", first)[0])
        with open(os.path.join(first, "references", "a.u8"), "rb") as f:
            self.assertEqual(b"sweet", f.read())
        self.assertEqual([], generate.verify_values("stub", first, second))

        status, _, err = call("stub", first)
        self.assertEqual(1, status)
        self.assertIn("::error::", err)
        self.assertEqual(2, call("stub", first, "--out", second)[0])
        self.assertEqual(2, call("stub", "--materialize", os.path.join(self.work, "m"))[0])

    def test_verify_compares_byte_for_byte(self):
        self.stub_format()
        committed, generated = os.path.join(self.work, "committed"), os.path.join(self.work, "generated")
        self.assertEqual(0, call("stub", committed)[0])

        def regenerate():
            shutil.rmtree(generated, ignore_errors=True)
            self.assertEqual(0, call("stub", generated)[0])

        regenerate()
        self.assertEqual([], generate.verify_values("stub", committed, generated))
        self.assertEqual((0, ""), call("stub", "--verify", generated, committed)[:2])

        with open(os.path.join(generated, "cases", "a.u8"), "r+b") as f:
            f.seek(7)
            f.write(b"\xff")
        self.assertEqual(["differs: cases/a.u8"], generate.verify_values("stub", committed, generated))
        self.assertEqual((1, "differs: cases/a.u8\n"), call("stub", "--verify", generated, committed)[:2])

        regenerate()
        with open(os.path.join(generated, "cases.json"), "ab") as f:
            f.write(b" ")
        self.assertEqual(["differs: cases.json"], generate.verify_values("stub", committed, generated))

        regenerate()
        os.remove(os.path.join(generated, "references", "a.u8"))
        self.assertEqual(["missing: references/a.u8"], generate.verify_values("stub", committed, generated))

        regenerate()
        with open(os.path.join(generated, "references", "b.u8"), "wb") as f:
            f.write(b"x")
        self.assertEqual(["extra: references/b.u8"], generate.verify_values("stub", committed, generated))

    def test_verify_compares_gzip_files_unpacked(self):
        self.stub_format()
        committed, generated = os.path.join(self.work, "committed"), os.path.join(self.work, "generated")
        for directory in (committed, generated):
            self.assertEqual(0, call("stub", directory)[0])

        def write(directory, data):
            with open(os.path.join(directory, "references", "b.gz"), "wb") as f:
                f.write(data)

        text = b"0123456789" * 100
        write(committed, gzip.compress(text, 9, mtime=0))
        write(generated, gzip.compress(text, 0, mtime=0))
        self.assertEqual([], generate.verify_values("stub", committed, generated))
        for data in (gzip.compress(text[:-1], 9, mtime=0), gzip.compress(text, 9, mtime=0)[:-9], text):
            write(generated, data)
            self.assertEqual(["differs: references/b.gz"], generate.verify_values("stub", committed, generated))
        write(committed, generate.LFS_POINTER_PREFIX + b"\n")
        write(generated, gzip.compress(text, 9, mtime=0))
        self.assertEqual(
            ["differs: references/b.gz (the committed file is a Git LFS pointer: fetch conformance/stub first)"],
            generate.verify_values("stub", committed, generated),
        )

    def test_an_unfetched_committed_file_is_named(self):
        self.stub_format()
        committed, generated = os.path.join(self.work, "committed"), os.path.join(self.work, "generated")
        for directory in (committed, generated):
            self.assertEqual(0, call("stub", directory)[0])
        with open(os.path.join(committed, "cases", "a.u8"), "wb") as f:
            f.write(b"version https://git-lfs.github.com/spec/v1\noid sha256:" + b"0" * 64 + b"\nsize 16\n")
        self.assertEqual(
            ["differs: cases/a.u8 (the committed file is a Git LFS pointer: fetch conformance/stub first)"],
            generate.verify_values("stub", committed, generated),
        )

    def test_every_generator_takes_the_arguments_it_is_given(self):
        class Accepted(Exception):
            pass

        parse = argparse.ArgumentParser.parse_args

        def stop_after_parsing(parser, *arguments):
            raise Accepted(parse(parser, *arguments).out)

        for name, spec in generate.FORMATS.items():
            if spec["kind"] != "values":
                continue
            command = generate.values_command(spec, "somewhere")
            with self.subTest(name=name), mock.patch.object(sys, "argv", command[1:]), \
                    mock.patch.object(argparse.ArgumentParser, "parse_args", stop_after_parsing), \
                    contextlib.redirect_stderr(io.StringIO()) as err:
                try:
                    runpy.run_path(command[1], run_name="__main__")
                except Accepted as accepted:
                    self.assertEqual(("somewhere",), accepted.args)
                except SystemExit:
                    self.fail(err.getvalue())
                else:
                    self.fail(f"{command[1]} read no arguments")

    def test_inputs_lists_the_corpus(self):
        for name in ("icc", "resample"):
            with self.subTest(name=name):
                status, out, _ = call(name, "--inputs")
                self.assertEqual(0, status)
                self.assertEqual(f"{CORPUS}/{name}/cases/**,{CORPUS}/{name}/references/**\n", out)


class JpegXlCorpusTests(unittest.TestCase):
    def setUp(self):
        self.work = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.work)

    def test_formats_are_registered(self):
        for name in ("jpeg-xl", "jpeg-xl-full"):
            with self.subTest(name=name):
                spec = generate.FORMATS[name]
                self.assertEqual(("values", "jxl_generate.py", ["--corpus", name]),
                                 (spec["kind"], spec["generator"], spec["arguments"]))
                self.assertEqual((0, "cc=gcc python3 curl git-lfs\n"), call(name, "--tools")[:2])
        self.assertEqual(["--materialize", "jpeg-xl-full"], generate.FORMATS["jpeg-xl-full"]["materialize"])
        self.assertNotIn("materialize", generate.FORMATS["jpeg-xl"])

    def test_inputs_name_the_jbrd_sources(self):
        status, out, _ = call("jpeg-xl", "--inputs")
        self.assertEqual(0, status)
        paths = out.strip().split(",")
        self.assertEqual(f"{CORPUS}/jpeg-xl/cases/**", paths[0])
        self.assertIn(f"{CORPUS}/jpeg/cases/synthetic-huff-prog-420-q90.jpg", paths)
        self.assertIn("tests/assets/verification/icc/gamma-1.8.icc", paths)
        self.assertEqual((0, "\n"), call("jpeg-xl-full", "--inputs")[:2])

    def test_the_encode_corpus_names_its_tools_and_inputs(self):
        self.assertEqual("jxl_encode_generate.py", generate.FORMATS["jpeg-xl-encode"]["generator"])
        self.assertEqual((0, "cc=gcc python3 curl git-lfs c++ make patch\n"), call("jpeg-xl-encode", "--tools")[:2])
        status, out, _ = call("jpeg-xl-encode", "--inputs")
        self.assertEqual(0, status)
        paths = out.strip().split(",")
        self.assertEqual([f"{CORPUS}/jpeg-xl-encode/cases/**", f"{CORPUS}/jpeg-xl-encode/references/**"], paths[:2])
        self.assertIn(f"{CORPUS}/jpeg/cases/**", paths)
        self.assertIn("tests/assets/verification/benchmark/png/images/**", paths)
        self.assertIn("tests/assets/verification/icc/gray.icc", paths)

    def test_float16_rewrites_only_the_bit_depth(self):
        # A bare codestream: signature, SizeHeader (div8, 1:1), ImageMetadata of a 16-bit integer image with the
        # default colour encoding, the default transform data, padding, then the frame's bytes.
        bits = [int(b) for b in format(0x0AFF, "016b")[::-1]]
        bits += [1] + [0, 0, 0, 1, 0] + [1, 0, 0]
        bits += [0, 0]
        bits += [0] + [1, 1] + [int(b) for b in format(15, "06b")[::-1]]
        bits += [0] + [0, 0] + [0] + [1] + [0, 0] + [1]
        original = jxl_generate.pack_bits(bits) + b"FRAME"
        rewritten = jxl_generate.as_float16(original)
        self.assertTrue(rewritten.endswith(b"FRAME"))
        reader = jxl_generate.Bits(rewritten)
        reader.pos = 16 + 9 + 2
        self.assertEqual(1, reader.read(1))
        self.assertEqual(16, reader.u32(("val", 32, 0), ("val", 16, 0), ("val", 24, 0), ("bits", 6, 1)))
        self.assertEqual(5, reader.read(4) + 1)
        # modular_16bit_buffers, the extra channel count's selector, xyb_encoded, the default colour encoding, no
        # extensions, the default transform data: as the original wrote them.
        self.assertEqual([0, 0, 0, 1, 0, 1], [reader.read(1), reader.read(2), reader.read(1), reader.read(1),
                                              reader.read(2), reader.read(1)])
        with self.assertRaises(jxl_generate.CorpusError):
            jxl_generate.as_float16(rewritten)

    def test_jxlp_split_keeps_the_codestream_in_order(self):
        container = jxl_generate.box(b"JXL ", b"\r\n\x87\n") + jxl_generate.box(b"jxlc", bytes(range(100)))
        split = jxl_generate.split_jxlp(container, 3)
        parts = [payload for kind, payload in jxl_generate.boxes(split) if kind == b"jxlp"]
        self.assertEqual(["JXL ", "jxlp", "jxlp", "jxlp"], jxl_generate.box_kinds(split))
        self.assertEqual([0, 1, 0x80000002], [struct.unpack(">I", p[:4])[0] for p in parts])
        self.assertEqual(bytes(range(100)), b"".join(p[4:] for p in parts))

    def test_derived_jpegs(self):
        jpeg = b"\xff\xd8\xff\xe0\x00\x04JF\xff\xdb\x00\x02\xff\xd9"
        derived = jxl_generate.with_comment_and_tail(jpeg)
        self.assertTrue(derived.startswith(jpeg[:8] + b"\xff\xfe"))
        self.assertTrue(derived.endswith(b"\xff\xd9" + jxl_generate.JBRD_DERIVED_TAIL))
        with_icc = jxl_generate.with_icc(jpeg)
        self.assertEqual(b"\xff\xe2", with_icc[8:10])
        self.assertEqual(b"ICC_PROFILE\x00\x01\x01", with_icc[12:26])
        with self.assertRaises(jxl_generate.CorpusError):
            jxl_generate.with_icc(b"\xff\xd8\xff\xdb")

    def test_reads_jxlinfo_depths(self):
        text = ("JPEG XL image, 64x48, (possibly) lossless, 32-bit float (8 exponent bits) RGB+Depth\n"
                "extra channel 0:\n  type: Depth\n  bits_per_sample: 12\n")
        self.assertEqual(([32, 12], [8, 0]), jxl_generate.jxlinfo_depths(text))
        self.assertEqual(([10], [0]), jxl_generate.jxlinfo_depths("JPEG XL animation, 4x4, lossy, 10-bit RGB\n"))

    def test_npy_shape(self):
        header = b"{'descr': '<f4', 'fortran_order': False, 'shape': (1, 2, 3, 4), }"
        header += b" " * (63 - len(header)) + b"\n"
        data = b"\x93NUMPY\x01\x00" + struct.pack("<H", len(header)) + header + bytes(96)
        self.assertEqual([1, 2, 3, 4], jxl_generate.npy_shape(data))
        with self.assertRaises(jxl_generate.CorpusError):
            jxl_generate.npy_shape(data.replace(b"<f4", b"<f8"))

    def test_materialize_fetches_each_pinned_file(self):
        served = os.path.join(self.work, "served")
        os.makedirs(served)
        data = b"suite file"
        with open(os.path.join(served, "input.jxl"), "wb") as f:
            f.write(data)
        root = os.path.join(self.work, "root")
        os.makedirs(os.path.join(root, "jpeg-xl-full"))
        digest = hashlib.sha256(data).hexdigest()
        rows = [{"id": "a", "files": [{"name": "input.jxl", "sha256": digest, "bytes": len(data),
                                       "fetch": {"url": "file://" + os.path.join(served, "input.jxl")}}]}]
        with open(os.path.join(root, "jpeg-xl-full", "cases.json"), "w", encoding="utf-8") as f:
            json.dump({"schemaVersion": 1, "cases": rows}, f)
        cache = os.path.join(self.work, "cache")
        target = os.path.join(self.work, "target")
        with mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": cache}), \
                contextlib.redirect_stdout(io.StringIO()):
            jxl_generate.materialize("jpeg-xl-full", target, root)
        with open(os.path.join(target, "cases", "a", "input.jxl"), "rb") as f:
            self.assertEqual(data, f.read())
        rows[0]["files"][0]["sha256"] = "0" * 64
        with open(os.path.join(root, "jpeg-xl-full", "cases.json"), "w", encoding="utf-8") as f:
            json.dump({"schemaVersion": 1, "cases": rows}, f)
        with mock.patch.dict(os.environ, {"DARKRAISE_CONFORMANCE_CACHE": cache}), \
                self.assertRaises(generate.GenerateError):
            jxl_generate.materialize("jpeg-xl-full", os.path.join(self.work, "other"), root)


if __name__ == "__main__":
    unittest.main()
