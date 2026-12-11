"""The metadata module's riskiest assumptions (spec section 10, step 1), checked on the prototypes of
tools/conformance/metadata_spike.py by the pinned references before any module code exists. Integration tests skip
where a reference is unavailable: ExifTool where it is neither cached nor reachable, libavif and libjxl off Linux
x86-64, libheif unless already built into the tool cache (its build takes minutes)."""

import hashlib
import json
import math
import os
import platform
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CONFORMANCE = os.path.join(os.path.dirname(HERE), "conformance")
SPIKE = os.path.join(CONFORMANCE, "metadata_spike.py")
JUDGE = os.path.join(CONFORMANCE, "metadata_judge.py")
RAW_SOURCES = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "metadata-raw", "source.json")
sys.path.insert(0, CONFORMANCE)

import generate  # noqa: E402
import metadata_spike  # noqa: E402

RAW_FORMATS = ("DNG", "CR2", "CR3", "NEF", "ARW", "RAF", "ORF", "RW2", "PEF")
CAMERA_IDS = ("camera-canon-jpeg", "camera-sony-jpeg")
LICENCES = ("CC0-1.0", "PDM-1.0")
TIMEOUT = 600


def linux_x64():
    return sys.platform.startswith("linux") and platform.machine() in ("x86_64", "AMD64")


def tools(test, name):
    """The recipe's commands, or a skip: libavif and libjxl ship Linux x86-64 tools only, and libheif is used only
    when its build is already in the tool cache."""
    if name in ("libavif", "libjxl", "libheif") and not linux_x64():
        test.skipTest(f"the pinned {name} tools run on Linux x86-64 only")
    try:
        if name == "libheif":
            with mock.patch.object(generate, "build_libheif",
                                   side_effect=generate.GenerateError("libheif is not built in the tool cache")):
                return generate.metadata_tools(name)
        return generate.metadata_tools(name)
    except (generate.GenerateError, OSError) as error:
        test.skipTest(f"the pinned {name} is unavailable: {error}")


def run(command, **kwargs):
    return subprocess.run(command, capture_output=True, timeout=TIMEOUT, **kwargs)


def judge(work, source, output, edit, tags=None, pixels="none"):
    edit_path = os.path.join(work, "edit.json")
    with open(edit_path, "w", encoding="utf-8") as f:
        json.dump(edit, f)
    command = [sys.executable, JUDGE, "--source", source, "--output", output, "--edit", edit_path, "--pixels", pixels]
    if tags:
        command += ["--tags", ",".join(tags)]
    result = run(command, text=True)
    return result.returncode, json.loads(result.stdout)


REWRITE_HOST = os.path.join(CONFORMANCE, "metadata-rewrite-host")
_rewrite_host = []


def rewrite_host(test):
    """The rewrite host's command, built once per run (under the dev host's memory cap outside CI), or a skip when
    no dotnet is installed."""
    if not _rewrite_host:
        if shutil.which("dotnet") is None:
            test.skipTest("dotnet is not installed")
        command = ["dotnet", "build", REWRITE_HOST, "-c", "Release", "-m:2", "--disable-build-servers", "-nologo",
                   "-v:q"]
        if shutil.which("systemd-run") and os.environ.get("CI") != "true" and not os.environ.get("DARKRAISE_TEST_CAPPED"):
            command = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--", *command]
        result = subprocess.run(command, capture_output=True, text=True, timeout=900, cwd=ROOT)
        test.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        _rewrite_host.append(["dotnet", os.path.join(REWRITE_HOST, "bin", "Release", "net10.0",
                                                     "metadata-rewrite-host.dll")])
    return _rewrite_host[0]


def jxl_box(kind, payload):
    return struct.pack(">I", 8 + len(payload)) + kind + payload


def jxl_wrap(codestream):
    """A bare codestream in a container: signature, ftyp and one jxlc box."""
    return (b"\x00\x00\x00\x0cJXL \r\n\x87\n" + jxl_box(b"ftyp", b"jxl \x00\x00\x00\x00jxl ")
            + jxl_box(b"jxlc", codestream))


def jxl_codestream(container):
    """The payload of a container's jxlc box (32-bit box sizes only, as the corpus files have)."""
    at = 12
    while at < len(container):
        size, kind = struct.unpack(">I4s", container[at:at + 8])
        if kind == b"jxlc":
            return container[at + 8:at + size]
        at += size
    raise AssertionError("no jxlc box")


def spike(*args):
    return run([sys.executable, SPIKE, *args], text=True)


def pattern(size, seed):
    """size x size RGB samples: gradients with a little seeded noise, so X and Y differ in every row."""
    state = seed
    samples = bytearray()
    for y in range(size):
        for x in range(size):
            state = (state * 1103515245 + 12345) & 0x7FFFFFFF
            noise = state >> 27
            samples += bytes(((x * 4 + noise) & 255, (y * 4 + seed) & 255, ((x + y) * 2 + noise * seed) & 255))
    return bytes(samples)


# ICC profiles that no JPEG XL enum colour encoding expresses ----------------------------------------------------


def s15(value):
    return struct.pack(">i", round(value * 65536))


def mluc(text):
    encoded = text.encode("utf-16-be")
    return b"mluc" + bytes(4) + struct.pack(">II2s2sII", 1, 12, b"en", b"US", len(encoded), 28) + encoded


def xyz(x, y, z):
    return b"XYZ " + bytes(4) + s15(x) + s15(y) + s15(z)


D50 = (0.9642, 1.0, 0.8249)


def profile(tags):
    """A version 4.3 RGB display profile with a D50 PCS illuminant from (signature, data) tags."""
    table, body = b"", b""
    offset = 128 + 4 + 12 * len(tags)
    for signature, data in tags:
        data += bytes(-len(data) % 4)
        table += struct.pack(">4sII", signature, offset + len(body), len(data))
        body += data
    size = offset + len(body)
    header = struct.pack(">I4sI4s4s4s", size, b"\0\0\0\0", 0x04300000, b"mntr", b"RGB ", b"XYZ ")
    header += struct.pack(">6H", 2026, 12, 11, 0, 0, 0) + b"acsp" + bytes(4) + struct.pack(">I", 0) + bytes(8)
    header += bytes(8) + struct.pack(">I", 0) + s15(D50[0]) + s15(D50[1]) + s15(D50[2]) + bytes(4) + bytes(16)
    header += bytes(128 - len(header))
    return header + struct.pack(">I", len(tags)) + table + body


def primaries_matrix(primaries):
    """Columns rXYZ, gXYZ, bXYZ of an RGB space with the given xy primaries and the D50 white point."""
    columns = [(x / y, 1.0, (1 - x - y) / y) for x, y in primaries]
    det = (columns[0][0] * (columns[1][1] * columns[2][2] - columns[2][1] * columns[1][2])
           - columns[1][0] * (columns[0][1] * columns[2][2] - columns[2][1] * columns[0][2])
           + columns[2][0] * (columns[0][1] * columns[1][2] - columns[1][1] * columns[0][2]))
    scales = []
    for i in range(3):
        replaced = [list(column) for column in columns]
        replaced[i] = list(D50)
        a, b, c = replaced
        scales.append((a[0] * (b[1] * c[2] - c[1] * b[2]) - b[0] * (a[1] * c[2] - c[1] * a[2])
                       + c[0] * (a[1] * b[2] - b[1] * a[2])) / det)
    return [tuple(v * s for v in column) for column, s in zip(columns, scales)]


def matrix_profile():
    """P2: custom primaries, a D50 white point and a gamma of 2.1 as a sampled curve."""
    red, green, blue = primaries_matrix(((0.66, 0.32), (0.24, 0.69), (0.155, 0.07)))
    curve = b"curv" + bytes(4) + struct.pack(">I", 1024) + b"".join(
        struct.pack(">H", round(65535 * (i / 1023) ** 2.1)) for i in range(1024))
    return profile([(b"desc", mluc("P2 matrix gamma 2.1")), (b"cprt", mluc("No copyright, use freely")),
                    (b"wtpt", xyz(*D50)), (b"rXYZ", xyz(*red)), (b"gXYZ", xyz(*green)), (b"bXYZ", xyz(*blue)),
                    (b"rTRC", curve), (b"gTRC", curve), (b"bTRC", curve)])


def lut16(grid, function):
    """A lut16Type of 3 inputs and 3 outputs: identity tables around a CLUT of function(a, b, c) in 0..1."""
    clut = bytearray()
    for i in range(grid):
        for j in range(grid):
            for k in range(grid):
                clut += b"".join(struct.pack(">H", max(0, min(65535, round(v * 65535))))
                                 for v in function(i / (grid - 1), j / (grid - 1), k / (grid - 1)))
    identity = b"".join(s15(1.0 if r == c else 0.0) for r in range(3) for c in range(3))
    table = b"".join(struct.pack(">H", round(65535 * i / 255)) for i in range(256))
    return (b"mft2" + bytes(4) + bytes((3, 3, grid, 0)) + identity + struct.pack(">HH", 256, 256) + table * 3
            + bytes(clut) + table * 3)


def lut_profile():
    """P1: about 300 KB of CLUTs between RGB and XYZ (encoded as lut16's u1Fixed15 halved) with a 2.3 gamma."""
    red, green, blue = primaries_matrix(((0.64, 0.33), (0.30, 0.60), (0.15, 0.06)))

    def to_xyz(r, g, b):
        lr, lg, lb = r ** 2.3, g ** 2.3, b ** 2.3
        return [(red[n] * lr + green[n] * lg + blue[n] * lb) * 32768 / 65535 for n in range(3)]

    def to_rgb(x, y, z):
        x, y, z = (v * 65535 / 32768 for v in (x, y, z))
        r = 3.1339 * x - 1.6169 * y - 0.4906 * z
        g = -0.9788 * x + 1.9161 * y + 0.0335 * z
        b = 0.0719 * x - 0.2290 * y + 1.4052 * z
        return [math.copysign(abs(v) ** (1 / 2.3), v) if v > 0 else 0.0 for v in (r, g, b)]

    return profile([(b"desc", mluc("P1 lut16 RGB")), (b"cprt", mluc("No copyright, use freely")),
                    (b"wtpt", xyz(*D50)), (b"A2B0", lut16(33, to_xyz)), (b"B2A0", lut16(25, to_rgb))])


class RawSourceTests(unittest.TestCase):
    def test_raw_sources_pinned(self):
        with open(RAW_SOURCES, encoding="utf-8") as f:
            files = json.load(f)["files"]
        raws = [entry for entry in files if entry["id"].startswith("raw-")]
        self.assertEqual(sorted(entry["format"] for entry in raws), sorted(RAW_FORMATS))
        self.assertEqual(sorted(entry["id"] for entry in files if entry["id"].startswith("camera-")), list(CAMERA_IDS))
        self.assertEqual(len({entry["id"] for entry in files}), len(files))
        for entry in files:
            with self.subTest(entry["id"]):
                self.assertTrue(entry["url"].startswith("https://"), entry["url"])
                self.assertRegex(entry["sha256"], r"^[0-9a-f]{64}$")
                self.assertIn(entry["licence"], LICENCES)
                self.assertTrue(entry["make"])


class RiskiestAssumptionTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory(prefix="metadata-riskiest-")
        self.addCleanup(work.cleanup)
        self.work = work.name

    def path(self, name):
        return os.path.join(self.work, name)

    def exiftool(self, *args):
        result = run([*tools(self, "exiftool")["exiftool"], *args])
        self.assertEqual(result.returncode, 0, result.stderr)
        return result.stdout

    def test_spike_maker_notes_survive(self):
        tools(self, "exiftool")
        with open(RAW_SOURCES, encoding="utf-8") as f:
            sources = {entry["id"]: entry for entry in json.load(f)["files"]}
        artist = "x" * 200
        for camera in CAMERA_IDS:
            with self.subTest(camera):
                try:
                    source = generate.fetch(sources[camera])
                except generate.GenerateError as error:
                    self.skipTest(f"{camera} is neither cached nor reachable: {error}")
                output = self.path(camera + ".jpg")
                result = spike("exif-grow", source, output, "--artist", artist)
                self.assertEqual(result.returncode, 0, result.stderr)

                listed = json.loads(self.exiftool("-j", "-G0:1", source))[0]
                groups = {key.split(":")[1] for key in listed if key.startswith("MakerNotes:")}
                self.assertTrue(groups, f"{camera} has no maker notes")
                tags = sorted({key.split(":", 1)[1] for key in listed if key.split(":")[0] == "MakerNotes"})
                code, report = judge(self.work, source, output, {"set": {"IFD0:Artist": artist}, "remove": []},
                                     tags + ["IFD0:Artist"])
                self.assertEqual(report, {"ok": True, "failures": []}, f"{camera}: {len(tags)} maker-note tags")
                self.assertEqual(code, 0)

                with open(source, "rb") as f:
                    before = metadata_spike.exif_segment(f.read())[1]
                with open(output, "rb") as f:
                    after = metadata_spike.exif_segment(f.read())[1]
                self.assertGreater(after, before)

    def test_module_maker_notes_survive(self):
        """The module's own JPEG rewrite (Task 19) repeats the exif-grow check: the grown EXIF keeps every maker-note
        tag where ExifTool reads it, and the result says the note was kept."""
        tools(self, "exiftool")
        with open(RAW_SOURCES, encoding="utf-8") as f:
            sources = {entry["id"]: entry for entry in json.load(f)["files"]}
        host = rewrite_host(self)
        artist = "x" * 200
        edit = {"ops": [{"op": "SetExifEntry",
                         "args": ["Ifd0", 0x013B, 2, len(artist) + 1, (artist + "\0").encode("ascii").hex()]}]}
        edit_path = self.path("rewrite.json")
        with open(edit_path, "w", encoding="utf-8") as f:
            json.dump(edit, f)
        for camera in CAMERA_IDS:
            with self.subTest(camera):
                try:
                    source = generate.fetch(sources[camera])
                except generate.GenerateError as error:
                    self.skipTest(f"{camera} is neither cached nor reachable: {error}")
                output = self.path(camera + "-module.jpg")
                result = run([*host, "--rewrite", source, output, edit_path], text=True)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(json.loads(result.stdout)["makerNote"], "Kept")

                listed = json.loads(self.exiftool("-j", "-G0:1", source))[0]
                tags = sorted({key.split(":", 1)[1] for key in listed if key.split(":")[0] == "MakerNotes"})
                self.assertTrue(tags, f"{camera} has no maker notes")
                code, report = judge(self.work, source, output, {"set": {"IFD0:Artist": artist}, "remove": []},
                                     tags + ["IFD0:Artist"])
                self.assertEqual(report, {"ok": True, "failures": []}, f"{camera}: {len(tags)} maker-note tags")
                self.assertEqual(code, 0)

    def jpeg_with_exif(self):
        """A 64x64 JPEG (through djxl) whose EXIF ExifTool wrote, so IFD0 already holds Artist."""
        jxl = tools(self, "libjxl")
        pam = self.path("pattern.pam")
        with open(pam, "wb") as f:
            f.write(b"P7\nWIDTH 64\nHEIGHT 64\nDEPTH 3\nMAXVAL 255\nTUPLTYPE RGB\nENDHDR\n" + pattern(64, 3))
        self.assertEqual(run([*jxl["cjxl"], pam, self.path("pattern.jxl"), "-d", "0"]).returncode, 0)
        jpeg = self.path("pattern.jpg")
        result = run([*jxl["djxl"], self.path("pattern.jxl"), jpeg])
        self.assertEqual(result.returncode, 0, result.stderr)
        self.exiftool("-overwrite_original", "-IFD0:Artist=A", "-IFD0:Make=Darkraise", "-IFD0:Model=Spike",
                      "-ExifIFD:DateTimeOriginal=2026:12:11 10:00:00", jpeg)
        return jpeg

    def test_spike_heif_offsets_shift(self):
        tools(self, "exiftool")
        jpeg = self.jpeg_with_exif()
        encoders = {"heif": lambda out: [*tools(self, "libheif")["heif-enc"], jpeg, "-o", out],
                    "avif": lambda out: [*tools(self, "libavif")["avifenc"], jpeg, out]}
        for kind, encoder in encoders.items():
            with self.subTest(kind):
                source = self.path(f"source.{kind}")
                result = run(encoder(source))
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertIn("IFD0:Artist", json.loads(self.exiftool("-j", "-G1", source))[0],
                              f"the {kind} source carries no EXIF")
                output = self.path(f"output.{kind}")
                result = spike("heif-shift", source, output, "--grow", "4096", "--artist", "B")
                self.assertEqual(result.returncode, 0, result.stderr)

                code, report = judge(self.work, source, output, {"set": {"IFD0:Artist": "B"}, "remove": []},
                                     pixels=kind)
                self.assertEqual(report, {"ok": True, "failures": []}, kind)
                self.assertEqual(code, 0)

    def test_module_heif_rewrite(self):
        """The module's own HEIF and AVIF rewrite (Task 22) repeats the heif-shift check on the corpus files: the meta
        box grows, the new EXIF and XMP land in an appended mdat, the decoders give the source's pixels and ExifTool
        reads the new values."""
        tools(self, "exiftool")
        tools(self, "libheif")
        tools(self, "libavif")
        host = rewrite_host(self)
        description = "A description written by the module"
        edit = {"ops": [{"op": "SetExifEntry", "args": ["Ifd0", 0x013B, 2, 2, b"B\0".hex()]},
                        {"op": "SetXmpProperty",
                         "args": ["http://purl.org/dc/elements/1.1/", "description", {"langAlt": description}]}]}
        edit_path = self.path("heif-rewrite.json")
        with open(edit_path, "w", encoding="utf-8") as f:
            json.dump(edit, f)
        cases = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "metadata", "cases")
        for kind, name in (("heif", "heic-full.heic"), ("avif", "avif-full.avif")):
            with self.subTest(kind):
                source = os.path.join(cases, name)
                output = self.path("module-" + name)
                result = run([*host, "--rewrite", source, output, edit_path], text=True)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertGreater(os.path.getsize(output), os.path.getsize(source))

                # The XMP writer leaves out x:xmptk (Task 20's ruling), so the toolkit tag is declared removed.
                code, report = judge(self.work, source, output,
                                     {"set": {"IFD0:Artist": "B", "XMP-dc:Description": description},
                                      "remove": ["XMP-x:XMPToolkit"]}, pixels=kind)
                self.assertEqual(report, {"ok": True, "failures": []}, f"owner stop: the module's {kind} rewrite")
                self.assertEqual(code, 0)

    def test_module_jxl_icc(self):
        """The module's own JPEG XL ICC rewrite (Task 23) on lossless and XYB files, bare and in a container: libjxl
        reads the module's ICC encoding, the file decodes, and a lossless file keeps the source's samples. For an XYB
        file djxl writes the decoded data's profile, not the stored one, so jxlinfo's profile size is the check."""
        jxl = tools(self, "libjxl")
        host = rewrite_host(self)
        icc = matrix_profile()
        edit_path = self.path("jxl-icc.json")
        with open(edit_path, "w", encoding="utf-8") as f:
            json.dump({"ops": [{"op": "SetIccProfile", "args": [icc.hex()]}]}, f)
        cases = os.path.join(ROOT, "tests", "assets", "verification", "conformance", "metadata", "cases")
        with open(os.path.join(cases, "jxl-bare-lossless.jxl"), "rb") as f:
            lossless = f.read()
        with open(os.path.join(cases, "jxl-box-xyb.jxl"), "rb") as f:
            xyb = f.read()
        sources = {"lossless-bare": lossless, "lossless-box": jxl_wrap(lossless), "xyb-box": xyb,
                   "xyb-bare": jxl_codestream(xyb)}
        for label, data in sources.items():
            with self.subTest(label):
                source, output = self.path(label + ".jxl"), self.path(label + "-icc.jxl")
                with open(source, "wb") as f:
                    f.write(data)
                result = run([*host, "--rewrite", source, output, edit_path], text=True)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                decoded = metadata_spike.decode(output, self.work, label + "-out")
                self.assertIsNotNone(decoded, f"owner stop: djxl cannot decode the module's {label} ICC rewrite")
                if label.startswith("lossless"):
                    original = metadata_spike.decode(source, self.work, label + "-in")
                    self.assertIsNotNone(original, f"djxl cannot decode the {label} source")
                    self.assertEqual(decoded[2], icc, f"owner stop: djxl reports another profile for {label}")
                    self.assertEqual(decoded[1], original[1], f"owner stop: {label}'s samples changed")
                else:
                    info = run([*jxl["jxlinfo"], output], text=True)
                    self.assertEqual(info.returncode, 0, info.stderr)
                    self.assertIn(f"Color space: {len(icc)}-byte ICC profile", info.stdout,
                                  f"owner stop: jxlinfo does not report the new profile for {label}")

    def test_spike_jxl_splice(self):
        jxl = tools(self, "libjxl")
        settings = generate.metadata_pins()["jxlSplice"]
        size = settings["size"]
        fields = {"WIDTH": str(size), "HEIGHT": str(size), "DEPTH": "3", "MAXVAL": "255", "TUPLTYPE": "RGB"}
        samples = {"X": pattern(size, 1), "Y": pattern(size, 2)}
        profiles = {"P1": lut_profile(), "P2": matrix_profile()}
        self.assertGreater(len(profiles["P1"]), 300_000)
        paths = {}
        for image, pixels in samples.items():
            for name, icc in profiles.items():
                label = f"{image}_{name}"
                data = metadata_spike.encode(pixels, fields, icc, self.work, label)
                self.assertEqual(data[:2], b"\xff\x0a", f"{label} is not a bare codestream")
                paths[label] = self.path(label + ".jxl")
                info = run([*jxl["jxlinfo"], paths[label]], text=True)
                self.assertEqual(info.returncode, 0, info.stderr)
                if not re.search(r"Color space: \d+-byte ICC profile", info.stdout):
                    self.fail(f"owner stop: cjxl did not keep {name} as an ICC stream for {label}, so the splice "
                              f"cannot be checked; jxlinfo says: {info.stdout.strip()}")

        output = self.path("splice.jxl")
        result = spike("jxl-splice", paths["X_P2"], paths["Y_P1"], output)
        print(result.stderr.strip(), file=sys.stderr)
        self.assertEqual(result.returncode, 0, result.stderr)
        decoded = metadata_spike.decode(output, self.work, "check")
        self.assertIsNotNone(decoded, "djxl cannot decode the splice")
        self.assertEqual(decoded[2], profiles["P2"], "the splice's ICC is not P2")
        self.assertEqual(decoded[1], samples["Y"], "the splice's samples are not Y's")
        self.assertEqual(hashlib.sha256(decoded[1]).hexdigest(), hashlib.sha256(samples["Y"]).hexdigest())

        result = spike("jxl-splice", "--offset", paths["X_P2"], paths["X_P1"], paths["Y_P2"])
        print(result.stderr.strip(), file=sys.stderr)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertGreater(int(result.stdout), 0)


if __name__ == "__main__":
    unittest.main()
