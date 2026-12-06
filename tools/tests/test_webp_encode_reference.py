import json
import os
import re
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "conformance"))
import generate  # noqa: E402

ENCODE_SOURCE = os.path.join(generate.DEFAULT_ROOT, "webp-encode", "source.json")
DECODE_SOURCE = os.path.join(generate.DEFAULT_ROOT, "webp", "source.json")
CLOSED_LIST = os.path.join(generate.HERE, "webp_encode_files.json")
PORT_FILES = ("src/Darkraise/IO/Compression/BoolEncoder.LibWebP.cs", "src/Darkraise/IO/Compression/HuffmanCodeBuilder.LibWebP.cs")
LOG_LINE = re.compile(r"^(exp|log|pow) \S+:\d+ [0-9a-f]{16}( [0-9a-f]{16})? [0-9a-f]{16}$")
MAP_MEMBER = re.compile(r"libwebp\.a\(([^)]+)\.o\)")


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def linked_sources(map_path):
    """The libwebp sources whose objects the link map pulls from libwebp.a ('-' in a member name stands for '/')."""
    with open(map_path, encoding="utf-8", errors="replace") as f:
        return {member.replace("-", "/") for member in MAP_MEMBER.findall(f.read())}


class WebPEncodeRecipeTests(unittest.TestCase):
    def test_formats_entry_and_cap(self):
        self.assertEqual(
            generate.FORMATS["webp-encode"],
            {"source": "webp_encode_reference.c", "build": "libwebp-optroutines", "tolerance": "conformance/webp",
             "kind": "encode"},
        )
        self.assertEqual(generate.ENCODE_CASE_CAPS["webp-encode"], 600)

    def test_optroutines_build_flags(self):
        with tempfile.TemporaryDirectory() as work:
            tree = os.path.join(work, "libwebp")
            for directory in generate.LIBWEBP_LIBRARY_DIRS:
                os.makedirs(os.path.join(tree, directory))
                for name in ("a.c", "b.c", "c.h"):
                    open(os.path.join(tree, directory, name), "w").close()
            routines = os.path.join(work, "optimized-routines")
            simd_off = load(DECODE_SOURCE)["notes"]["simdOffFlags"]
            tool = os.path.join(work, "tools", "webp_encode_reference")
            commands = generate.libwebp_optroutines_commands(tree, routines, work, simd_off, tool, "v0")

        header = os.path.join(generate.HERE, "webp_maths_log.h")
        compiles = [c for c in commands if c[0] == "cc" and "-c" in c]
        self.assertTrue(compiles)
        for command in commands:
            self.assertFalse([arg for arg in command if arg.startswith("-march") or arg == "-mfma"], command)
        for command in compiles:
            self.assertIn("-O2", command)
            self.assertIn("-ffp-contract=off", command)

        library = {c[c.index("-c") + 1]: c for c in compiles if c[c.index("-c") + 1].startswith(tree)}
        self.assertEqual(len(library), 2 * len(generate.LIBWEBP_LIBRARY_DIRS))
        for source, command in library.items():
            for flag in simd_off:
                self.assertIn(flag, command)
            directory = os.path.relpath(os.path.dirname(source), tree)
            forced = "-include" in command and command[command.index("-include") + 1] == header
            self.assertEqual(forced, directory in ("src/enc", "src/mux", "src/utils", "src/dsp"), source)

        maths = [c for c in compiles if c[c.index("-c") + 1].startswith(routines)]
        self.assertEqual(
            sorted(os.path.relpath(c[c.index("-c") + 1], routines) for c in maths),
            sorted(f"math/{name}" for name in ("exp.c", "log.c", "pow.c", "exp_data.c", "log_data.c",
                                               "pow_log_data.c", "math_err.c")),
        )
        link = commands[-1]
        self.assertEqual(link[:3], ["cc", "-o", tool])
        self.assertIn(f"-Wl,-Map,{tool}.map", link)
        maths_objects = [c[c.index("-o") + 1] for c in maths]
        for obj in maths_objects:
            self.assertLess(link.index(obj), link.index("-lm"))
        self.assertTrue(any(c[0] == "ar" for c in commands))

    def test_source_pins(self):
        encode = {entry["name"]: entry for entry in load(ENCODE_SOURCE)["sources"]}
        decode = {entry["name"]: entry for entry in load(DECODE_SOURCE)["sources"]}
        self.assertEqual(encode["libwebp"], decode["libwebp"])
        routines = encode["optimized-routines"]
        self.assertTrue(routines["url"].startswith("https://"))
        self.assertTrue(routines["tag"])
        self.assertRegex(routines["sha256"], r"^[0-9a-f]{64}$")
        self.assertEqual(routines["licence"], "MIT")

    def test_closed_list_shape(self):
        closed = load(CLOSED_LIST)
        self.assertEqual(set(closed), {"files", "maths", "sorts", "records"})
        paths = set()
        for entry in closed["files"]:
            paths.add(entry["path"])
            if entry["port"] is None:
                self.assertTrue(entry["reason"], entry["path"])
            else:
                self.assertTrue(entry["port"].startswith("src/Darkraise/Imaging/Codecs/WebP/")
                                or entry["port"] in PORT_FILES, entry)
        for entry in closed["maths"]:
            self.assertIn(entry["site"].rsplit(":", 1)[0], paths, entry)
        for entry in closed["sorts"]:
            self.assertIs(entry["totalOrder"], True, entry)
            self.assertTrue(entry["why"], entry)
        self.assertEqual(set(closed["records"]), {"kminKmax", "identicalMerge", "firstFrameCrop", "bgraImport"})
        for record in closed["records"].values():
            self.assertTrue(record["quote"])
            self.assertTrue(record["source"])


@unittest.skipUnless(os.environ.get("WEBP_ENCODE_REFERENCE")
                     and os.path.isfile(os.environ["WEBP_ENCODE_REFERENCE"] + ".map"),
                     "WEBP_ENCODE_REFERENCE names no built webp_encode_reference with its link map")
class WebPEncodeReferenceTests(unittest.TestCase):
    def setUp(self):
        self.tool = os.environ["WEBP_ENCODE_REFERENCE"]
        self.work = tempfile.mkdtemp()
        self.addCleanup(lambda: subprocess.run(["rm", "-rf", self.work], check=False))

    def run_tool(self, *args):
        return subprocess.run([self.tool, *args], capture_output=True, text=True, timeout=120)

    def pam(self, name, width, height, pixels):
        with open(os.path.join(self.work, name), "wb") as f:
            f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode()
                    + bytes(pixels))
        return name

    def case(self, name, source, **options):
        path = os.path.join(self.work, name)
        with open(path, "w", encoding="utf-8") as f:
            json.dump({"source": source, "durationsMs": None, "options": options, "metadata": None}, f)
        return path

    def test_closed_list_equals_link_map(self):
        listed = {entry["path"] for entry in load(CLOSED_LIST)["files"]}
        self.assertEqual(linked_sources(self.tool + ".map"), listed)

    def test_reference_protocol(self):
        tag = {e["name"]: e for e in load(ENCODE_SOURCE)["sources"]}["optimized-routines"]["tag"]
        version = self.run_tool("--version")
        self.assertEqual(version.returncode, 0, version.stderr)
        self.assertEqual(version.stdout.strip(), f"libwebp 1.6.0 optimized-routines {tag}")

        pixels = [255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 0, 10, 20, 30, 255, 200, 100, 50, 1, 7, 7, 7, 255]
        lossless = self.case("lossless.json", self.pam("still.pam", 3, 2, pixels), lossless=True, quality=75, effort=4,
                             exact=True)
        outputs = []
        for k in range(2):
            out = os.path.join(self.work, f"out-{k}.webp")
            result = self.run_tool(lossless, out)
            self.assertEqual(result.returncode, 0, result.stderr)
            with open(out, "rb") as f:
                outputs.append(f.read())
        self.assertEqual(outputs[0], outputs[1])
        decoder = os.environ.get("WEBP_REFERENCE")
        if decoder:
            prefix = os.path.join(self.work, "decoded")
            decoded = subprocess.run([decoder, os.path.join(self.work, "out-0.webp"), prefix], capture_output=True,
                                     text=True, timeout=60)
            self.assertEqual(decoded.returncode, 0, decoded.stderr)
            with open(f"{prefix}-0.pam", "rb") as f:
                data = f.read()
            samples = data[data.index(b"ENDHDR\n") + 7:]
            self.assertEqual([int.from_bytes(samples[i:i + 2], "big") >> 8 for i in range(0, len(samples), 2)], pixels)

        photo = [(x * 7 + y * 3) % 256 if c < 3 else 255 for y in range(65) for x in range(33) for c in range(4)]
        lossy = self.case("lossy.json", self.pam("photo.pam", 33, 65, photo), lossless=False, quality=75, effort=4,
                          exact=False)
        log = os.path.join(self.work, "maths.log")
        result = self.run_tool("--log-maths", log, lossy, os.path.join(self.work, "lossy.webp"))
        self.assertEqual(result.returncode, 0, result.stderr)
        with open(log, encoding="utf-8") as f:
            lines = f.read().splitlines()
        self.assertTrue(lines)
        for line in lines:
            self.assertRegex(line, LOG_LINE)

        symbols = subprocess.run(["nm", self.tool], capture_output=True, text=True, timeout=60).stdout
        for name in ("exp", "log", "pow"):
            self.assertRegex(symbols, rf"(?m)^[0-9a-f]+ T {name}$")


if __name__ == "__main__":
    unittest.main()
