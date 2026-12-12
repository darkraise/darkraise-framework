import contextlib
import io
import json
import os
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance"))
import generate  # noqa: E402

SOURCE_JSON = os.path.join(generate.DEFAULT_ROOT, "webp", "source.json")


def run_main(*argv):
    out, err = io.StringIO(), io.StringIO()
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        code = generate.main(list(argv))
    return code, out.getvalue(), err.getvalue()


def read_pam_header(path):
    with open(path, "rb") as f:
        data = f.read()
    header = data[:data.index(b"ENDHDR\n")].decode("ascii")
    return dict(line.split(" ", 1) for line in header.splitlines()[1:])


class WebPFormatsTests(unittest.TestCase):
    def test_formats_entries(self):
        self.assertEqual(generate.FORMATS["webp"],
                         {"source": "webp_reference.c", "build": "libwebp", "tolerance": "conformance/webp",
                          "kind": "decode"})
        suite = generate.FORMATS["webp-suite"]
        self.assertEqual(suite["build"], "libwebp")
        self.assertEqual(suite["source"], "webp_reference.c")
        self.assertEqual(suite["suite"], "libwebp-test-data")

    def test_build_only_refuses_other_recipes(self):
        code, _, err = run_main("jpeg", "--build-only")
        self.assertEqual(code, 2)
        for recipe in ("libpng-apng", "libnsgif-giflib", "libwebp", "libwebp-optroutines"):
            self.assertIn(recipe, err)
        self.assertIn("jpeg does not use it", err)

    def test_tools_line(self):
        code, out, _ = run_main("webp", "--tools")
        self.assertEqual(code, 0)
        self.assertEqual(out.strip(), "cc=gcc python3 curl git-lfs")

    def test_libwebp_build_flags(self):
        with open(SOURCE_JSON, encoding="utf-8") as f:
            flags = json.load(f)["notes"]["simdOffFlags"]
        self.assertTrue(flags)
        command = generate.libwebp_compile_command("fake.c", "/tree", "fake.o", flags)
        self.assertIn("-O2", command)
        self.assertIn("-ffp-contract=off", command)
        for flag in flags:
            self.assertIn(flag, command)
        self.assertFalse([arg for arg in command if arg.startswith("-march")])


@unittest.skipUnless(os.environ.get("WEBP_REFERENCE"), "WEBP_REFERENCE names no built webp_reference")
class WebPReferenceTests(unittest.TestCase):
    def setUp(self):
        self.tool = os.environ["WEBP_REFERENCE"]
        self.tools = os.path.dirname(self.tool)
        self.work = tempfile.mkdtemp()
        self.addCleanup(lambda: subprocess.run(["rm", "-rf", self.work], check=False))

    def pam(self, name, pixels):
        path = os.path.join(self.work, name)
        with open(path, "wb") as f:
            f.write(b"P7\nWIDTH 2\nHEIGHT 2\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n" + bytes(pixels))
        return path

    def run_tool(self, *args):
        return subprocess.run(list(args), capture_output=True, text=True, timeout=60)

    def test_reference_decodes_a_still_and_an_animation(self):
        first = self.pam("a.pam", [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 9, 9, 9, 128])
        second = self.pam("b.pam", [1, 2, 3, 255] * 4)
        still = os.path.join(self.work, "still.webp")
        made = self.run_tool(os.path.join(self.tools, "cwebp"), "-quiet", "-lossless", first, "-o", still)
        self.assertEqual(made.returncode, 0, made.stderr)
        anim = os.path.join(self.work, "anim.webp")
        made = self.run_tool(os.path.join(self.tools, "img2webp"), "-loop", "3", "-lossless", "-d", "40", first,
                             "-d", "70", second, "-o", anim)
        self.assertEqual(made.returncode, 0, made.stderr)

        result = self.run_tool(self.tool, still, os.path.join(self.work, "s"))
        self.assertEqual(result.returncode, 0, result.stderr)
        line = json.loads(result.stdout)
        self.assertEqual((line["frames"], line["width"], line["height"]), (1, 2, 2))
        self.assertIsNone(line["loopCount"])
        self.assertEqual(line["durationsMs"], [0])
        self.assertEqual(read_pam_header(os.path.join(self.work, "s-0.pam"))["MAXVAL"], "65535")
        with open(os.path.join(self.work, "s-0.pam"), "rb") as f:
            samples = f.read().split(b"ENDHDR\n", 1)[1]
        self.assertEqual(samples[:8], bytes([255, 255, 0, 0, 0, 0, 255, 255]))
        self.assertFalse(os.path.exists(os.path.join(self.work, "s-1.pam")))

        result = self.run_tool(self.tool, anim, os.path.join(self.work, "a"))
        self.assertEqual(result.returncode, 0, result.stderr)
        line = json.loads(result.stdout)
        self.assertEqual(line["frames"], 2)
        self.assertEqual(line["loopCount"], 3)
        self.assertEqual(line["durationsMs"], [40, 70])
        for k in (0, 1):
            self.assertEqual(read_pam_header(os.path.join(self.work, f"a-{k}.pam"))["MAXVAL"], "65535")

        symbols = subprocess.run(["nm", "-u", self.tool], capture_output=True, text=True, timeout=60)
        self.assertEqual(symbols.returncode, 0, symbols.stderr)
        names = {line.split()[-1].split("@")[0] for line in symbols.stdout.splitlines() if line.strip()}
        self.assertFalse(names & {"exp", "log", "pow"}, sorted(names & {"exp", "log", "pow"}))

    def test_reference_refuses_with_a_status_name(self):
        bad = os.path.join(self.work, "bad.webp")
        with open(bad, "wb") as f:
            f.write(b"RIFF\x0c\x00\x00\x00WEBPVP8 \x00\x00\x00\x00")
        result = self.run_tool(self.tool, bad, os.path.join(self.work, "x"))
        self.assertEqual(result.returncode, 2)
        self.assertRegex(result.stderr.strip(), r"^libwebp: (VP8_STATUS_[A-Z_]+|demux failed)$")

    def test_version(self):
        result = self.run_tool(self.tool, "--version")
        self.assertEqual((result.returncode, result.stdout), (0, "libwebp 1.6.0\n"))



class WebPCorpusCapTests(unittest.TestCase):
    def test_byte_cap(self):
        with open(SOURCE_JSON, encoding="utf-8") as f:
            self.assertEqual(json.load(f)["byteCap"], 4_194_304)

    @unittest.skipUnless(os.environ.get("WEBP_REFERENCE"), "WEBP_REFERENCE names no built webp_reference")
    def test_corpus_under_cap(self):
        with open(SOURCE_JSON, encoding="utf-8") as f:
            cap = json.load(f)["byteCap"]
        with tempfile.TemporaryDirectory() as work:
            out = os.path.join(work, "webp")
            code, _, err = run_main("webp", out, "--reference-tool", os.environ["WEBP_REFERENCE"])
            self.assertEqual(code, 0, err)
            size = sum(os.path.getsize(os.path.join(out, sub, name))
                       for sub in ("cases", "references") for name in os.listdir(os.path.join(out, sub)))
            self.assertGreater(size, 0)
            self.assertLessEqual(size, cap)


if __name__ == "__main__":
    unittest.main()
