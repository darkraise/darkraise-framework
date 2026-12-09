import contextlib
import io
import os
import shutil
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "conformance"))

import generate  # noqa: E402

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

    def test_inputs_lists_the_corpus(self):
        for name in ("icc", "resample"):
            with self.subTest(name=name):
                status, out, _ = call(name, "--inputs")
                self.assertEqual(0, status)
                self.assertEqual(f"{CORPUS}/{name}/cases/**,{CORPUS}/{name}/references/**\n", out)


if __name__ == "__main__":
    unittest.main()
