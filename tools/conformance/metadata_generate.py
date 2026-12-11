#!/usr/bin/env python3
"""Generates the metadata read corpus conformance/metadata from the pinned ExifTool, the rewrite corpus
conformance/metadata-rewrite and the raw corpus conformance/metadata-raw.

    metadata_generate.py --out <dir>
    metadata_generate.py --rewrite --out <dir>
    metadata_generate.py --raw --out <dir>
    metadata_generate.py --materialize-raw <dir>

writes the corpus into <dir>, which must not exist: the base images (cases/inputs, pinned in source.json and copied
from the committed corpus when it holds them), the read cases ExifTool writes metadata into, the synthetic shapes,
the trimmed raws of conformance/metadata-raw, the limit cases and the hand-written malformed list, cases.json and
source.json.

A base image missing from the committed corpus is built once (Pillow for the raster formats, heif-enc, avifenc and
cjxl for the rest) and recorded in source.json; a JPEG XL base also records its jxlinfo orientation, its djxl ICC
SHA-256 and, when lossless, its first-frame offset by metadata_spike.py's rule. A regeneration therefore needs only
ExifTool, Perl and the raws' cache.

A read case is {id, file, container, limits?, mode?, tags, expected, mwg, orientation?, jxl?, warnings?, exception?}:
expected is ExifTool's reading (metadata_tools.json's exiftoolOptions) of the groups EXPECTED_GROUPS names plus the
ICC profile's SHA-256 and the maker note's vendor group; mwg its MWG composites; tags the keys of expected.

--rewrite writes encode.json, source.json, sources/ (derived sources, built once and carried from the committed corpus
like the read corpus's inputs) and references/ (every case's output): each case's edit runs through the rewrite host
over a conformance/metadata file or a derived source, metadata_judge.py judges the output (and the case's own checks:
the ICC profile written, djxl's reading of a JPEG XL file) and any failure stops the generation; the case records the
output's hash. --raw writes metadata-raw's cases.json (read cases over each pinned raw and camera JPEG, their ExifTool
reading in references/<id>.json; rewrite cases judged the same way, hash only) beside its committed source.json;
--materialize-raw fetches those files by URL and SHA-256 into <dir>/cases.
"""

import argparse
import hashlib
import io
import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import metadata_spike  # noqa: E402
from generate import DEFAULT_ROOT, GenerateError, fetch, file_sha256, metadata_pins, metadata_tools, write_json  # noqa: E402

CORPUS = os.path.join(DEFAULT_ROOT, "metadata")
REWRITE_CORPUS = os.path.join(DEFAULT_ROOT, "metadata-rewrite")
RAW_CORPUS = os.path.join(DEFAULT_ROOT, "metadata-raw")
RAW_SOURCES = os.path.join(RAW_CORPUS, "source.json")
REWRITE_HOST = os.path.join(HERE, "metadata-rewrite-host")
JUDGE = os.path.join(HERE, "metadata_judge.py")
HOST_BUILD_TIMEOUT_SECONDS = 900
TOOL_TIMEOUT_SECONDS = 300
MAX_CORPUS_BYTES = 8 * 1024 * 1024
BASE_SIZE = 32
EXPECTED_PREFIXES = ("IFD0", "IFD1", "IFD2", "IFD3", "ExifIFD", "GPS", "InteropIFD", "SubIFD", "XMP-", "IPTC",
                     "Photoshop", "MPF0", "MPImage", "PNG-cICP")
EXPECTED_TAGS = ("QuickTime:Rotation", "QuickTime:Mirroring")
# Task 17's table: clockwise rotation in degrees to the EXIF orientation; a horizontal mirror gives the second value.
ROTATION_TO_ORIENTATION = {0: (1, 2), 90: (6, 7), 180: (3, 4), 270: (8, 5)}
TINY_FILL = 256
VENDOR_RAWS = {"canon": "raw-cr2", "nikon": "raw-nef", "sony": "raw-arw", "fujifilm": "raw-raf",
               "olympus": "raw-orf", "panasonic": "raw-rw2", "pentax": "raw-pef"}
TRIMMED_RAWS = ("dng", "cr2", "cr3", "nef", "arw", "raf", "orf", "rw2", "pef")
RAW_CONTAINERS = {"cr3": "cr3", "raf": "raf"}
# ToBlocks lays a TIFF raw's EXIF out under a new base: the ORF's old-style Olympus note counts its offsets from the
# TIFF header and its values lie outside it, so the module leaves it out with a warning (spec §3, A6).
TRIMMED_WARNINGS = {"orf": [{"kind": "Exif", "exceptionType": "MalformedFileException"}]}

TEXT = "Hồ Tây at dawn – café"
EXIF_TAGS = [
    "-IFD0:ImageDescription=" + TEXT, "-IFD0:Artist=Nguyễn Văn A", "-IFD0:Copyright=© 2026 Darkraise corpus",
    "-IFD0:Make=Darkraise", "-IFD0:Model=Corpus One", "-IFD0:Software=metadata_generate", "-IFD0:Orientation#=6",
    "-IFD0:ModifyDate=2026:12:11 10:20:30", "-ExifIFD:DateTimeOriginal=2026:12:10 08:15:00",
    "-ExifIFD:SubSecTimeOriginal=25", "-ExifIFD:OffsetTimeOriginal=+07:00", "-ExifIFD:CreateDate=2026:12:10 08:15:01",
    "-ExifIFD:OffsetTimeDigitized=+07:00", "-ExifIFD:ExposureTime=1/250", "-ExifIFD:FNumber=2.8", "-ExifIFD:ISO=200",
    "-ExifIFD:FocalLength=35", "-ExifIFD:LensModel=Prime 35", "-ExifIFD:BodySerialNumber=SN-0042",
    "-InteropIFD:InteropIndex=R98", "-GPS:GPSLatitude=21.0285", "-GPS:GPSLatitudeRef=N", "-GPS:GPSLongitude=105.8542",
    "-GPS:GPSLongitudeRef=E", "-GPS:GPSAltitude=12.5", "-GPS:GPSAltitudeRef=0",
]
XMP_TAGS = [
    "-XMP-dc:Description=" + TEXT, "-XMP-dc:Title=Dawn", "-XMP-dc:Creator=Nguyễn Văn A", "-XMP-dc:Creator=Bo Chen",
    "-XMP-dc:Rights=© 2026 Darkraise corpus", "-XMP-dc:Subject=lake", "-XMP-dc:Subject=dawn", "-XMP-dc:Subject=Hà Nội",
    "-XMP-xmp:Rating=4", "-XMP-xmp:CreateDate=2026:12:10 08:15:01+07:00", "-XMP-xmp:ModifyDate=2026:12:11 10:20:30+07:00",
    "-XMP-exif:DateTimeOriginal=2026:12:10 08:15:00.25+07:00", "-XMP-photoshop:DateCreated=2026:12:10 08:15:00+07:00",
    "-XMP-photoshop:City=Hà Nội", "-XMP-photoshop:State=HN", "-XMP-photoshop:Country=Việt Nam",
    "-XMP-iptcCore:Location=Hồ Tây", "-XMP-xmpRights:WebStatement=https://example.org/licence",
]
IPTC_TAGS = [
    "-IPTC:CodedCharacterSet=UTF8", "-IPTC:Caption-Abstract=" + TEXT, "-IPTC:ObjectName=Dawn",
    "-IPTC:By-line=Nguyễn Văn A", "-IPTC:By-line=Bo Chen", "-IPTC:CopyrightNotice=© 2026 Darkraise corpus",
    "-IPTC:Keywords=lake", "-IPTC:Keywords=dawn", "-IPTC:Keywords=Hà Nội", "-IPTC:DateCreated=2026:12:10",
    "-IPTC:TimeCreated=08:15:00+07:00", "-IPTC:City=Hà Nội", "-IPTC:Sub-location=Hồ Tây",
    "-IPTC:Province-State=HN", "-IPTC:Country-PrimaryLocationName=Việt Nam",
]


class Generation:
    def __init__(self, out, committed):
        self.out = out
        self.cases_dir = os.path.join(out, "cases")
        self.inputs_dir = os.path.join(self.cases_dir, "inputs")
        os.makedirs(self.inputs_dir)
        self.work = tempfile.mkdtemp(prefix="metadata-generate-")
        self.committed = committed
        self.inputs = {}
        self.cases = []
        self.exiftool = metadata_tools("exiftool")["exiftool"]
        self.pins = metadata_pins()

    def close(self):
        shutil.rmtree(self.work, ignore_errors=True)

    # Tools ------------------------------------------------------------------------------------------------------

    def run(self, command, what):
        result = subprocess.run(command, capture_output=True, timeout=TOOL_TIMEOUT_SECONDS)
        if result.returncode != 0:
            raise GenerateError(f"{what} failed: {result.stderr.decode(errors='replace').strip()}")
        return result.stdout

    def et(self, *args):
        return self.run([*self.exiftool, *args], "exiftool " + " ".join(args[:3]))

    def write_tags(self, path, *assignments):
        self.et("-q", "-m", "-overwrite_original", "-charset", "iptc=UTF8", *assignments, path)

    def scratch(self, name):
        return os.path.join(self.work, name)

    # Inputs -----------------------------------------------------------------------------------------------------

    def input(self, name, build):
        """The path of a pinned base image: copied from the committed corpus, or built and recorded."""
        target = os.path.join(self.inputs_dir, name)
        pinned = (self.committed or {}).get("inputs", {}).get(name)
        committed_path = os.path.join(CORPUS, "cases", "inputs", name)
        if pinned and os.path.isfile(committed_path) and file_sha256(committed_path) == pinned["sha256"]:
            shutil.copyfile(committed_path, target)
            record = dict(pinned)
        else:
            if pinned:
                raise GenerateError(f"the committed input {name} is missing or differs from its pin {pinned['sha256']}"
                                    " (fetch conformance/metadata first)")
            record = build(target) or {}
            record["sha256"] = file_sha256(target)
        record["file"] = f"cases/inputs/{name}"
        self.inputs[name] = record
        return target

    def raster(self, kind):
        def build(target):
            from PIL import Image
            image = gradient_image(BASE_SIZE)
            if kind == "jpeg":
                image.save(target, "JPEG", quality=85)
            elif kind == "png":
                image.save(target, "PNG")
            elif kind == "apng":
                second = image.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
                image.save(target, "PNG", save_all=True, append_images=[second], duration=100, loop=0)
            elif kind == "webp":
                image.save(target, "WEBP", lossless=True)
            elif kind == "gif":
                image.convert("P").save(target, "GIF")
            elif kind == "tiff":
                image.resize((8, 8)).save(target, "TIFF")
            return {"producer": f"Pillow {__import__('PIL').__version__}, {BASE_SIZE}x{BASE_SIZE} gradient"}
        extension = {"jpeg": "jpg", "apng": "apng.png", "tiff": "tif"}.get(kind, kind)
        return self.input(f"base.{extension}", build)

    def heif_input(self, name, encoder, orientation=1):
        def build(target):
            jpeg = self.scratch(f"{name}.jpg")
            shutil.copyfile(self.raster("jpeg"), jpeg)
            self.write_tags(jpeg, f"-IFD0:Orientation#={orientation}", "-IFD0:Make=Darkraise",
                            "-IFD0:Model=Corpus One", f"-ICC_Profile<={self.profile('matrix')}")
            if encoder == "heif":
                self.run([*metadata_tools("libheif")["heif-enc"], jpeg, "-o", target], "heif-enc")
                version = self.pins["libheif"]["version"]
                return {"producer": f"heif-enc {version} of a JPEG with Orientation {orientation} and an ICC profile"}
            self.run([*metadata_tools("libavif")["avifenc"], jpeg, target], "avifenc")
            return {"producer": f"avifenc {self.pins['libavif']['version']} of a JPEG with an ICC profile"}
        return self.input(name, build)

    def profile(self, kind):
        path = self.scratch(f"{kind}.icc")
        if not os.path.isfile(path):
            with open(path, "wb") as f:
                f.write(matrix_profile() if kind == "matrix" else lut_profile())
        return path

    def jxl_input(self, name, mode):
        """mode: lossless (bare), lz77 (bare, the large LUT profile), xyb (container), brob (container, Exif in brob)."""
        def build(target):
            settings = self.pins["jxlSplice"]
            fields = {"WIDTH": str(BASE_SIZE), "HEIGHT": str(BASE_SIZE), "DEPTH": "3", "MAXVAL": "255",
                      "TUPLTYPE": "RGB"}
            samples = gradient_samples(BASE_SIZE, 1)
            other = gradient_samples(BASE_SIZE, 2)
            profile_kind = "lut" if mode == "lz77" else "matrix"
            with open(self.profile(profile_kind), "rb") as f:
                profile = f.read()
            with open(self.profile("lut" if profile_kind == "matrix" else "matrix"), "rb") as f:
                twin_profile = f.read()
            jxl = metadata_tools("libjxl")
            record = {}
            if mode in ("lossless", "lz77"):
                data = metadata_spike.encode(samples, fields, profile, self.work, name)
                metadata_spike.encode(samples, fields, twin_profile, self.work, name + "-twin")
                metadata_spike.encode(other, fields, profile, self.work, name + "-sibling")
                with open(target, "wb") as f:
                    f.write(data)
                offset = metadata_spike.jxl_offset(target, self.scratch(name + "-twin.jxl"),
                                                   self.scratch(name + "-sibling.jxl"), log=io.StringIO())
                record["producer"] = f"cjxl {self.pins['libjxl']['version']} {' '.join(settings['cjxl'])}"
                first = offset
            else:
                pam = self.scratch(name + ".pam")
                with open(pam, "wb") as f:
                    f.write(pam_bytes(fields, samples))
                options = ["-d", "1", "-e", "7", "--container=1", "-x", "icc_pathname=" + self.profile("matrix")]
                if mode == "brob":
                    exif = self.scratch("brob-exif.bin")
                    # cjxl takes the bare TIFF block and writes the Exif box's offset field itself.
                    with open(exif, "wb") as f:
                        f.write(tiff_block([(0x013B, 2, b"Brotli box\0"), (0x0112, 3, struct.pack("<H", 1))]))
                    options = ["-d", "0", "-e", "7", "--container=1", "--compress_boxes=1", "-x", "exif=" + exif,
                               "-x", "icc_pathname=" + self.profile("matrix")]
                self.run([*jxl["cjxl"], pam, target, *options], "cjxl")
                record["producer"] = f"cjxl {self.pins['libjxl']['version']} {' '.join(options[:-2])} with an ICC profile"
                first = None if mode == "xyb" else self.container_offset(target, samples, other, fields, profile,
                                                                         twin_profile)
            info = self.run([*jxl["jxlinfo"], target], "jxlinfo").decode()
            if "-byte ICC profile" not in info:
                raise GenerateError(f"cjxl did not keep the profile of {name} as an ICC stream: {info.strip()}")
            decoded = metadata_spike.decode(target, self.work, name + "-check")
            if decoded is None:
                raise GenerateError(f"djxl cannot decode {name}")
            stored = decoded[2]
            if mode == "xyb":
                # djxl writes the decoded data's profile for an XYB file, not the stored one: the stored profile is
                # the one cjxl was given, once jxlinfo confirms it kept a profile of that length.
                if jxlinfo_icc_size(info) != len(profile):
                    raise GenerateError(f"jxlinfo reports a {jxlinfo_icc_size(info)}-byte ICC profile in {name}, "
                                        f"not the {len(profile)} bytes given to cjxl")
                stored = profile
            record["jxl"] = {"orientation": jxlinfo_orientation(info), "firstFrameOffset": first,
                             "iccSha256": hashlib.sha256(stored).hexdigest() if stored else None}
            return record
        return self.input(name, build)

    def container_offset(self, path, samples, other, fields, profile, twin_profile):
        """A lossless container's first-frame offset in its codestream: the bare rule on the jxlc payload."""
        with open(path, "rb") as f:
            data = f.read()
        codestream = jxl_codestream(data)
        bare = self.scratch("container-bare.jxl")
        with open(bare, "wb") as f:
            f.write(codestream)
        metadata_spike.encode(samples, fields, twin_profile, self.work, "container-twin")
        metadata_spike.encode(other, fields, profile, self.work, "container-sibling")
        return metadata_spike.jxl_offset(bare, self.scratch("container-twin.jxl"), self.scratch("container-sibling.jxl"),
                                         log=io.StringIO())

    # Cases ------------------------------------------------------------------------------------------------------

    def case_file(self, case_id, extension, source=None, data=None):
        name = f"{case_id}.{extension}"
        path = os.path.join(self.cases_dir, name)
        if data is not None:
            with open(path, "wb") as f:
                f.write(data)
        else:
            shutil.copyfile(source, path)
        return path

    def add(self, case_id, path, container, *, drop=(), limits=None, mode=None, warnings=None, exception=None,
            jxl=None, read=True, read_from=None):
        """read_from: a file with the same metadata that ExifTool reads where it cannot read the case's own."""
        case = {"id": case_id, "file": os.path.relpath(path, self.out).replace(os.sep, "/"), "container": container}
        if limits:
            case["limits"] = limits
        if mode:
            case["mode"] = mode
        expected, mwg = ({}, {}) if not read or exception else self.read(read_from or path, container)
        expected = {key: value for key, value in expected.items() if not any(key.startswith(p) for p in drop)}
        if drop:
            mwg = {}
        if container in ("heif", "avif"):
            orientation = heif_orientation(expected)
            case["orientation"] = orientation
            exif = expected.get("IFD0:Orientation")
            if exif is not None and exif.get("num", exif.get("val")) != orientation and not exception:
                warnings = (warnings or []) + [{"kind": "Orientation"}]
        if jxl is not None:
            case["jxl"] = jxl
            exif = expected.get("IFD0:Orientation")
            if exif is not None and exif.get("num", exif.get("val")) != jxl["orientation"] and not exception:
                warnings = (warnings or []) + [{"kind": "Orientation"}]
            if jxl["iccSha256"]:
                expected["ICC_Profile:SHA256"] = jxl["iccSha256"]
        case["tags"] = sorted(expected)
        case["expected"] = expected
        case["mwg"] = mwg
        if warnings:
            case["warnings"] = warnings
        if exception:
            case["exception"] = exception
        self.cases.append(case)
        return case

    def pair(self, case_id, path, container, limits=None, lenient=None, strict=None, drop=()):
        """A case read in both modes: lenient's outcome is warnings (a list of kinds) or an exception, strict's an
        exception."""
        warnings = [{"kind": kind, "exceptionType": exception_type} if exception_type else {"kind": kind}
                    for kind, exception_type in (lenient or [])] if isinstance(lenient, list) else None
        malformed = case_id.startswith("bad-")
        self.add(case_id, path, container, limits=limits, mode="lenient", warnings=warnings,
                 exception=lenient if isinstance(lenient, str) else None, drop=drop, read=not malformed)
        self.add(case_id + "-strict", path, container, limits=limits, mode="strict", exception=strict, read=False)

    def read(self, path, container):
        options = self.pins["exiftoolOptions"]
        tags = json.loads(self.et(*options, path))[0]
        expected = {key: value for key, value in tags.items()
                    if key.startswith(EXPECTED_PREFIXES) or key in EXPECTED_TAGS}
        groups = json.loads(self.et("-j", "-G0:1", path))[0]
        vendors = sorted({key.split(":")[1] for key in groups if key.startswith("MakerNotes:")})
        if vendors:
            expected["MakerNotes:Vendor"] = vendors[0]
        icc = subprocess.run([*self.exiftool, "-b", "-ICC_Profile", path], capture_output=True,
                             timeout=TOOL_TIMEOUT_SECONDS).stdout
        if icc and container != "jxl":
            expected["ICC_Profile:SHA256"] = hashlib.sha256(icc).hexdigest()
        mwg = json.loads(self.et(*options, "-use", "MWG", "-MWG:all", path))[0]
        mwg.pop("SourceFile", None)
        return expected, mwg

    def tagged(self, case_id, base, extension, *assignments):
        path = self.case_file(case_id, extension, source=base)
        if assignments:
            self.write_tags(path, *assignments)
        return path


def generate(out):
    committed = None
    source_path = os.path.join(CORPUS, "source.json")
    if os.path.isfile(source_path):
        with open(source_path, encoding="utf-8") as f:
            committed = json.load(f)
    g = Generation(out, committed)
    try:
        build_cases(g)
    finally:
        g.close()
    g.cases.sort(key=lambda case: case["id"])
    write_json(os.path.join(out, "cases.json"), {
        "schemaVersion": 1,
        "exiftool": g.pins["exiftool"]["version"],
        "exiftoolOptions": g.pins["exiftoolOptions"],
        "note": "read cases: expected is ExifTool's reading of the listed groups (ICC as the profile's SHA-256, the "
                "maker note as its vendor group), mwg its MWG composites; warnings and exception are the module's "
                "outcomes in the case's mode (lenient when absent).",
        "cases": g.cases,
    })
    write_json(os.path.join(out, "source.json"), {
        "note": "Base images encoded once and committed under cases/inputs, pinned by SHA-256: a regeneration copies "
                "them. files pins every case file. The trimmed raws and maker-note donors come from "
                "conformance/metadata-raw/source.json.",
        "exiftool": g.pins["exiftool"]["version"],
        "inputs": {name: g.inputs[name] for name in sorted(g.inputs)},
        "files": {case["file"]: file_sha256(os.path.join(out, case["file"]))
                  for case in sorted(g.cases, key=lambda case: case["file"])},
        "raws": "conformance/metadata-raw/source.json",
    })
    total = sum(os.path.getsize(os.path.join(root, name)) for root, _, names in os.walk(out) for name in names)
    if total > MAX_CORPUS_BYTES:
        raise GenerateError(f"the corpus holds {total} bytes, over {MAX_CORPUS_BYTES}")


def build_cases(g):
    full = EXIF_TAGS + XMP_TAGS + IPTC_TAGS
    jpeg, png, apng, webp, gif, tiff = (g.raster(kind) for kind in ("jpeg", "png", "apng", "webp", "gif", "tiff"))
    icc = "-ICC_Profile<=" + g.profile("matrix")

    jpeg_full = g.tagged("jpeg-full", jpeg, "jpg", *full, icc)
    g.add("jpeg-full", jpeg_full, "jpeg")
    g.add("jpeg-conflict", g.tagged("jpeg-conflict", jpeg, "jpg", *full, "-IFD0:ImageDescription=EXIF says lake",
                                     "-IPTC:Caption-Abstract=IPTC says river", "-IFD0:Artist=EXIF Artist",
                                     "-IFD0:Orientation#=3"), "jpeg")
    g.add("iptc-digest-match", g.tagged("iptc-digest-match", jpeg, "jpg", *XMP_TAGS, *IPTC_TAGS, "-Photoshop:IPTCDigest=new"),
          "jpeg")
    g.add("iptc-digest-mismatch", g.tagged("iptc-digest-mismatch", jpeg, "jpg", *XMP_TAGS, *IPTC_TAGS,
                                           "-Photoshop:IPTCDigest=00112233445566778899aabbccddeeff",
                                           "-IPTC:Caption-Abstract=Changed after the digest"), "jpeg")
    g.add("iptc-no-digest-xmp", g.tagged("iptc-no-digest-xmp", jpeg, "jpg", *XMP_TAGS, *IPTC_TAGS,
                                         "-Photoshop:IPTCDigest="), "jpeg")
    g.add("iptc-only", g.tagged("iptc-only", jpeg, "jpg", *IPTC_TAGS, "-Photoshop:IPTCDigest="), "jpeg")
    g.add("jpeg-extended-xmp", g.tagged("jpeg-extended-xmp", jpeg, "jpg", *XMP_TAGS,
                                        "-XMP-dc:Description=" + ("Extended XMP text. " * 4000)), "jpeg")
    g.add("jpeg-mpf-two-images", g.case_file("jpeg-mpf-two-images", "jpg", data=mpf_jpeg(jpeg_full, jpeg)), "jpeg")

    g.add("png-full", g.tagged("png-full", png, "png", *EXIF_TAGS, *XMP_TAGS, icc), "png")
    with open(png, "rb") as f:
        plain_png = f.read()
    raw_profiles = g.case_file("png-raw-profiles", "png", data=png_raw_profiles(plain_png))
    g.write_tags(raw_profiles, "-IPTC:By-line=Raw profile writer", "-IPTC:Keywords=raw")
    g.add("png-raw-profiles", raw_profiles, "png")
    g.add("png-cicp", g.case_file("png-cicp", "png", data=png_insert(plain_png, b"cICP", bytes((1, 13, 0, 1)))), "png")
    g.add("apng-xmp", g.tagged("apng-xmp", apng, "png", *EXIF_TAGS[:8], *XMP_TAGS[:6]), "png")
    g.add("webp-full", g.tagged("webp-full", webp, "webp", *EXIF_TAGS, *XMP_TAGS, icc), "webp")
    g.add("gif-xmp", g.tagged("gif-xmp", gif, "gif", *XMP_TAGS, icc), "gif")

    tiff_full = g.tagged("tiff-full", tiff, "tif", *full, icc)
    g.add("tiff-full", tiff_full, "tiff")
    g.add("bigtiff-tile-tables", g.case_file("bigtiff-tile-tables", "tif", data=bigtiff_tiles()), "tiff")
    g.add("dng-original-raw", g.case_file("dng-original-raw", "dng", data=dng_original_raw()), "tiff")
    over = g.tagged("tiff-xmp-over-cap", tiff, "tif", *EXIF_TAGS[:6],
                    "-XMP-dc:Description=" + ("Over the cap. " * 900))
    g.pair("tiff-xmp-over-cap", over, "tiff", limits={"MaxBlockBytes": 8192},
           lenient=[("Xmp", "ImageLimitExceededException")], strict="ImageLimitExceededException", drop=("XMP-",))

    heic = g.heif_input("base.heic", "heif")
    irot = g.heif_input("base-irot.heic", "heif", orientation=6)
    avif = g.heif_input("base.avif", "avif")
    heic_full = g.tagged("heic-full", heic, "heic", *EXIF_TAGS[:8], *XMP_TAGS)
    g.add("heic-full", heic_full, "heif")
    disagree = g.tagged("heic-irot-disagree", irot, "heic", "-IFD0:Orientation#=1")
    g.add("heic-irot-disagree", disagree, "heif")
    with open(heic_full, "rb") as f:
        heic_bytes = f.read()
    # ExifTool reads nothing from an extent of length 0 (to the end of the file), so expected comes from the same file
    # before its length is zeroed.
    shifted = metadata_spike.heif_shift(heic_bytes, 8, "Zero-length extent")
    sized = g.scratch("heif-sized-extent.heic")
    with open(sized, "wb") as f:
        f.write(shifted)
    zero = g.case_file("heif-zero-length-extent", "heic", data=zero_length_extent(shifted))
    g.add("heif-zero-length-extent", zero, "heif", read_from=sized)
    g.add("heif-major-msf1", g.case_file("heif-major-msf1", "heic", data=major_brand(heic_bytes, b"msf1")), "heif")
    avif_full = g.tagged("avif-full", avif, "avif", *EXIF_TAGS[:8], *XMP_TAGS)
    g.add("avif-full", avif_full, "avif")
    with open(avif_full, "rb") as f:
        avif_bytes = f.read()
    g.add("avif-major-mif1", g.case_file("avif-major-mif1", "avif", data=major_brand(avif_bytes, b"mif1")), "avif")

    for name, mode in (("base-lossless.jxl", "lossless"), ("base-lz77.jxl", "lz77"), ("base-xyb.jxl", "xyb"),
                       ("base-brob.jxl", "brob")):
        g.jxl_input(name, mode)
    lossless = g.inputs["base-lossless.jxl"]
    g.add("jxl-bare-lossless", g.case_file("jxl-bare-lossless", "jxl", source=os.path.join(g.out, lossless["file"])),
          "jxl", jxl=lossless["jxl"])
    lz77 = g.inputs["base-lz77.jxl"]
    g.add("jxl-lz77-icc", g.case_file("jxl-lz77-icc", "jxl", source=os.path.join(g.out, lz77["file"])), "jxl",
          jxl=lz77["jxl"])
    xyb = g.inputs["base-xyb.jxl"]
    box_xyb = g.tagged("jxl-box-xyb", os.path.join(g.out, xyb["file"]), "jxl", *EXIF_TAGS[:8], *XMP_TAGS[:6])
    g.add("jxl-box-xyb", box_xyb, "jxl", jxl=xyb["jxl"])
    brob = g.inputs["base-brob.jxl"]
    g.add("jxl-brob", g.case_file("jxl-brob", "jxl", source=os.path.join(g.out, brob["file"])), "jxl", jxl=brob["jxl"])
    with open(box_xyb, "rb") as f:
        g.add("jxl-jxlp-header", g.case_file("jxl-jxlp-header", "jxl", data=jxlp_split(f.read(), 9)), "jxl",
              jxl=xyb["jxl"])

    raws = raw_paths()
    for vendor, raw in VENDOR_RAWS.items():
        path = g.case_file(f"makernote-{vendor}", "jpg", source=jpeg)
        g.write_tags(path, "-tagsfromfile", raws[raw], "-MakerNotes", "-IFD0:Make", "-IFD0:Model")
        g.add(f"makernote-{vendor}", path, "jpeg")
    for kind in TRIMMED_RAWS:
        with open(raws["raw-" + kind], "rb") as f:
            data = f.read()
        trimmed = trim_raw(kind, data)
        g.add(f"{kind}-trimmed", g.case_file(f"{kind}-trimmed", kind, data=trimmed), RAW_CONTAINERS.get(kind, "tiff"),
              warnings=TRIMMED_WARNINGS.get(kind))

    limit_cases(g, jpeg_full, tiff_full, heic_full)
    malformed_cases(g, jpeg_full, tiff_full, heic_full, png, box_xyb, webp)


def limit_cases(g, jpeg_full, tiff_full, heic_full):
    blocks = jpeg_block_sizes(jpeg_full)
    others = max(size for kind, size in blocks.items() if kind != "Icc")
    if blocks["Icc"] <= others + 512:
        raise GenerateError(f"the ICC block must be the largest of jpeg-full by a margin: {blocks}")
    over = "ImageLimitExceededException"
    g.pair("limit-block-bytes", jpeg_full, "jpeg", limits={"MaxBlockBytes": (others + blocks["Icc"]) // 2},
           lenient=[("Icc", over)], strict=over, drop=("ICC_Profile",))
    g.pair("limit-exif-entries", jpeg_full, "jpeg", limits={"MaxEntriesPerIfd": 4}, lenient=[("Exif", over)],
           strict=over, drop=("IFD0", "IFD1", "ExifIFD", "GPS", "InteropIFD"))
    g.pair("limit-ifd0-entries", tiff_full, "tiff", limits={"MaxEntriesPerIfd": 8}, lenient=over, strict=over)
    g.pair("limit-xmp-elements", jpeg_full, "jpeg", limits={"MaxXmpElements": 10}, lenient=[("Xmp", over)],
           strict=over, drop=("XMP-",))
    g.pair("limit-xmp-depth", jpeg_full, "jpeg", limits={"MaxXmpDepth": 3}, lenient=[("Xmp", over)], strict=over,
           drop=("XMP-",))
    g.pair("limit-iptc-datasets", jpeg_full, "jpeg", limits={"MaxIptcDataSets": 4}, lenient=[("Iptc", over)],
           strict=over, drop=("IPTC",))
    g.pair("limit-total-bytes", jpeg_full, "jpeg", limits={"MaxTotalBytes": 1024}, lenient=over, strict=over)
    g.pair("limit-ifds", tiff_full, "tiff", limits={"MaxIfds": 2}, lenient=over, strict=over)
    g.pair("limit-nesting", jpeg_full, "jpeg", limits={"MaxNestingDepth": 1}, lenient=over, strict=over)
    g.pair("limit-boxes", heic_full, "heif", limits={"MaxBoxes": 4}, lenient=over, strict=over)
    g.pair("limit-items", heic_full, "heif", limits={"MaxItems": 1}, lenient=over, strict=over)
    for case_id, path, container, limits in (
            ("limit-near-xmp-elements", jpeg_full, "jpeg", {"MaxXmpElements": 1000}),
            ("limit-near-iptc-datasets", jpeg_full, "jpeg", {"MaxIptcDataSets": 64}),
            ("limit-near-ifds", tiff_full, "tiff", {"MaxIfds": 16}),
            ("limit-near-boxes", heic_full, "heif", {"MaxBoxes": 1000, "MaxItems": 64}),
            ("limit-loaded-value", jpeg_full, "jpeg", {"MaxLoadedValueBytes": 16})):
        g.add(case_id, path, container, limits=limits)


def malformed_cases(g, jpeg_full, tiff_full, heic_full, png, box_xyb, webp):
    bad = "MalformedFileException"

    def data(path):
        with open(path, "rb") as f:
            return f.read()

    def case(case_id, extension, content, container, lenient, strict=bad):
        g.pair(case_id, g.case_file(case_id, extension, data=content), container, lenient=lenient, strict=strict)

    jpeg = data(jpeg_full)
    case("bad-jpeg-truncated-segment", "jpg", truncate_in_segment(jpeg, 0xED), "jpeg", [("Container", bad)])
    case("bad-exif-not-tiff", "jpg", patch_exif(jpeg, lambda t: b"XX*\0" + t[4:]), "jpeg", [("Exif", bad)])
    case("bad-exif-ifd-loop", "jpg", patch_exif(jpeg, exif_loop), "jpeg", [("Exif", bad)])
    case("bad-exif-value-past-end", "jpg", patch_exif(jpeg, exif_value_past_end), "jpeg", [("Exif", bad)])
    case("bad-exif-oversized-count", "jpg", patch_exif(jpeg, exif_oversized_count), "jpeg", [("Exif", bad)])
    case("bad-xmp-xml", "jpg", patch_xmp(jpeg, lambda x: x.replace(b"</rdf:RDF>", b"</rdf:RDX>", 1)), "jpeg",
         [("Xmp", bad)])
    case("bad-xmp-dtd", "jpg", patch_xmp(jpeg, xmp_with_dtd), "jpeg", [("Xmp", bad)])
    case("bad-xmp-rdf-literal", "jpg", patch_xmp(jpeg, xmp_with_literal), "jpeg", [("Xmp", bad)])
    case("bad-irb-signature", "jpg", patch_irb(jpeg, lambda irb: irb.replace(b"8BIM", b"8BIX", 1)), "jpeg",
         [("Iptc", bad)])
    case("bad-irb-length", "jpg", patch_irb(jpeg, irb_length_past_end), "jpeg", [("Iptc", bad)])
    case("bad-tiff-ifd0-past-end", "tif", tiff_ifd0_past_end(data(tiff_full)), "tiff", bad)
    heic = data(heic_full)
    case("bad-iloc-extent-past-end", "heic", iloc_exif_past_end(heic), "heif", [("Exif", bad)])
    case("bad-iloc-truncated", "heic", iloc_truncated(heic), "heif", bad)
    png_full = data(os.path.join(g.cases_dir, "png-full.png"))
    case("bad-png-chunk-length", "png", png_bad_length_after(png_full, b"eXIf"), "png", [("Container", bad)])
    webp_full = data(os.path.join(g.cases_dir, "webp-full.webp"))
    case("bad-webp-chunk-size", "webp", webp_bad_chunk(webp_full, b"XMP "), "webp", [("Container", bad)])
    # The generator does not read malformed cases, so the disagreement of box-xyb's EXIF Orientation (6) with its
    # codestream header's (1) is declared here.
    case("bad-jxl-box-size", "jxl", jxl_bad_box(data(box_xyb), b"xml "), "jxl", [("Container", bad), ("Orientation", None)])


# Raster and profile builders ------------------------------------------------------------------------------------


def gradient_samples(size, seed):
    samples = bytearray()
    for y in range(size):
        for x in range(size):
            samples += bytes(((x * 8 + seed * 31) & 255, (y * 8) & 255, ((x + y) * 4 + seed * 17) & 255))
    return bytes(samples)


def gradient_image(size):
    from PIL import Image
    return Image.frombytes("RGB", (size, size), gradient_samples(size, 1))


def pam_bytes(fields, samples):
    header = "P7\n" + "".join(f"{key} {fields[key]}\n" for key in ("WIDTH", "HEIGHT", "DEPTH", "MAXVAL", "TUPLTYPE"))
    return header.encode("ascii") + b"ENDHDR\n" + samples


def s15(value):
    return struct.pack(">i", round(value * 65536))


def mluc(text):
    encoded = text.encode("utf-16-be")
    return b"mluc" + bytes(4) + struct.pack(">II2s2sII", 1, 12, b"en", b"US", len(encoded), 28) + encoded


def xyz(x, y, z):
    return b"XYZ " + bytes(4) + s15(x) + s15(y) + s15(z)


D50 = (0.9642, 1.0, 0.8249)


def icc_profile(tags):
    table, body = b"", b""
    offset = 128 + 4 + 12 * len(tags)
    for signature, data in tags:
        data += bytes(-len(data) % 4)
        table += struct.pack(">4sII", signature, offset + len(body), len(data))
        body += data
    header = struct.pack(">I4sI4s4s4s", offset + len(body), b"\0\0\0\0", 0x04300000, b"mntr", b"RGB ", b"XYZ ")
    header += struct.pack(">6H", 2026, 12, 11, 0, 0, 0) + b"acsp" + bytes(16)
    header += bytes(8) + bytes(4) + s15(D50[0]) + s15(D50[1]) + s15(D50[2]) + bytes(20)
    return header.ljust(128, b"\0") + struct.pack(">I", len(tags)) + table + body


def determinant(a, b, c):
    return (a[0] * (b[1] * c[2] - c[1] * b[2]) - b[0] * (a[1] * c[2] - c[1] * a[2])
            + c[0] * (a[1] * b[2] - b[1] * a[2]))


def primaries_columns(primaries):
    """rXYZ, gXYZ and bXYZ of the xy primaries scaled so that their sum is D50 (Cramer's rule)."""
    columns = [(x / y, 1.0, (1 - x - y) / y) for x, y in primaries]
    whole = determinant(*columns)
    scales = [determinant(*[D50 if i == k else columns[k] for k in range(3)]) / whole for i in range(3)]
    return [tuple(v * s for v in column) for column, s in zip(columns, scales)]


def matrix_profile():
    """Custom primaries, a D50 white point and a gamma of 2.1 as a sampled curve: no JPEG XL enum expresses it."""
    red, green, blue = primaries_columns(((0.66, 0.32), (0.24, 0.69), (0.155, 0.07)))
    curve = b"curv" + bytes(4) + struct.pack(">I", 1024) + b"".join(
        struct.pack(">H", round(65535 * (i / 1023) ** 2.1)) for i in range(1024))
    return icc_profile([(b"desc", mluc("Corpus matrix gamma 2.1")), (b"cprt", mluc("No copyright, use freely")),
                        (b"wtpt", xyz(*D50)), (b"rXYZ", xyz(*red)), (b"gXYZ", xyz(*green)), (b"bXYZ", xyz(*blue)),
                        (b"rTRC", curve), (b"gTRC", curve), (b"bTRC", curve)])


def lut_profile():
    """About 300 KB of lut16 CLUTs (a repetitive stream, so libjxl's ICC encoder finds LZ77 matches)."""
    def lut16(grid, function):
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

    def to_xyz(r, g, b):
        lr, lg, lb = r ** 2.3, g ** 2.3, b ** 2.3
        return [(0.4361 * lr + 0.3851 * lg + 0.1431 * lb) / 2, (0.2225 * lr + 0.7169 * lg + 0.0606 * lb) / 2,
                (0.0139 * lr + 0.0971 * lg + 0.7141 * lb) / 2]

    def to_rgb(x, y, z):
        x, y, z = 2 * x, 2 * y, 2 * z
        rgb = (3.1339 * x - 1.6169 * y - 0.4906 * z, -0.9788 * x + 1.9161 * y + 0.0335 * z,
               0.0719 * x - 0.2290 * y + 1.4052 * z)
        return [v ** (1 / 2.3) if v > 0 else 0.0 for v in rgb]

    return icc_profile([(b"desc", mluc("Corpus lut16")), (b"cprt", mluc("No copyright, use freely")),
                        (b"wtpt", xyz(*D50)), (b"A2B0", lut16(33, to_xyz)), (b"B2A0", lut16(25, to_rgb))])


# TIFF builders --------------------------------------------------------------------------------------------------

TYPE_SIZES = {1: 1, 2: 1, 3: 2, 4: 4, 5: 8, 6: 1, 7: 1, 8: 2, 9: 4, 10: 8, 11: 4, 12: 8, 13: 4, 16: 8}


def tiff_block(entries, order="<"):
    """A little-endian TIFF block with one IFD of (tag, type, value bytes) entries, values after the IFD."""
    entries = sorted(entries)
    at = 8 + 2 + 12 * len(entries) + 4
    directory, values = struct.pack(order + "H", len(entries)), b""
    for tag, kind, value in entries:
        count = len(value) // TYPE_SIZES[kind]
        if len(value) <= 4:
            field = value.ljust(4, b"\0")
        else:
            field = struct.pack(order + "I", at + len(values))
            values += value + b"\0" * (len(value) & 1)
        directory += struct.pack(order + "HHI", tag, kind, count) + field
    return b"II*\0" + struct.pack(order + "I", 8) + directory + b"\0\0\0\0" + values


def bigtiff_tiles():
    """A 1024x1024 grey BigTIFF of 4,096 16x16 tiles, each tile entry pointing at one shared tile."""
    tiles = 4096
    entries = [(256, 3, [1024]), (257, 3, [1024]), (258, 3, [8]), (259, 3, [1]), (262, 3, [1]), (277, 3, [1]),
               (315, 2, b"BigTIFF tile tables\0"), (322, 3, [16]), (323, 3, [16])]
    head = 16
    count = len(entries) + 2
    ifd_size = 8 + 20 * count + 8
    offsets_at = head + ifd_size
    counts_at = offsets_at + 8 * tiles
    tile_at = counts_at + 8 * tiles
    fields = []
    for tag, kind, value in entries:
        if kind == 2:
            fields.append((tag, kind, len(value), value))
        else:
            fields.append((tag, kind, len(value), b"".join(struct.pack("<H", v) for v in value)))
    fields.append((324, 16, tiles, struct.pack("<Q", offsets_at)))
    fields.append((325, 16, tiles, struct.pack("<Q", counts_at)))
    extra = b""
    directory = struct.pack("<Q", count)
    for tag, kind, n, value in sorted(fields):
        if kind == 2 and len(value) > 8:
            field = struct.pack("<Q", tile_at + 256 + len(extra))
            extra += value + b"\0" * (len(value) & 1)
        else:
            field = value.ljust(8, b"\0")
        directory += struct.pack("<HHQ", tag, kind, n) + field
    directory += struct.pack("<Q", 0)
    data = b"II+\0" + struct.pack("<HHQ", 8, 0, head) + directory
    data += struct.pack("<" + "Q" * tiles, *([tile_at] * tiles)) + struct.pack("<" + "Q" * tiles, *([256] * tiles))
    return data + bytes(range(256)) + extra


def dng_original_raw():
    """An 8x8 RGB DNG whose OriginalRawFileData (0xC68B) holds a 512-byte stand-in for the original raw."""
    strip = bytes((i * 7) & 255 for i in range(192))
    original = bytes((i * 13 + 5) & 255 for i in range(512))
    entries = [(254, 4, struct.pack("<I", 0)), (256, 3, struct.pack("<H", 8)), (257, 3, struct.pack("<H", 8)),
               (258, 3, struct.pack("<HHH", 8, 8, 8)), (259, 3, struct.pack("<H", 1)), (262, 3, struct.pack("<H", 2)),
               (271, 2, b"Darkraise\0"), (272, 2, b"Corpus DNG\0"), (273, 4, b"STRP"), (277, 3, struct.pack("<H", 3)),
               (278, 3, struct.pack("<H", 8)), (279, 4, struct.pack("<I", len(strip))), (284, 3, struct.pack("<H", 1)),
               (0xC612, 1, bytes((1, 4, 0, 0))), (0xC614, 2, b"Darkraise Corpus DNG\0"),
               (0xC68A, 2, b"original.CR2\0"), (0xC68B, 7, original)]
    block = tiff_block(entries)
    strip_at = len(block) + (len(block) & 1)
    return block.replace(b"STRP", struct.pack("<I", strip_at), 1) + b"\0" * (strip_at - len(block)) + strip


# JPEG, PNG, WebP and JPEG XL patches ----------------------------------------------------------------------------


def jpeg_segment_list(data):
    return metadata_spike.jpeg_segments(data)


def jpeg_block_sizes(path):
    with open(path, "rb") as f:
        data = f.read()
    sizes = {"Exif": 0, "Xmp": 0, "Iptc": 0, "Icc": 0}
    for marker, start, length in jpeg_segment_list(data):
        body = data[start + 4:start + 2 + length]
        if marker == 0xE1 and body.startswith(b"Exif\0\0"):
            sizes["Exif"] += len(body) - 6
        elif marker == 0xE1 and body.startswith(b"http://ns.adobe.com/xap/1.0/\0"):
            sizes["Xmp"] += len(body) - 29
        elif marker == 0xED:
            sizes["Iptc"] += len(body)
        elif marker == 0xE2 and body.startswith(b"ICC_PROFILE\0"):
            sizes["Icc"] += len(body) - 14
    return sizes


def replace_segment(data, marker, prefix, change):
    for found, start, length in jpeg_segment_list(data):
        body = data[start + 4:start + 2 + length]
        if found == marker and body.startswith(prefix):
            new = change(body)
            return data[:start] + bytes((0xFF, marker)) + struct.pack(">H", len(new) + 2) + new + data[start + 2 + length:]
    raise GenerateError(f"no APP{marker - 0xE0} segment starting {prefix!r}")


def patch_exif(data, change):
    return replace_segment(data, 0xE1, b"Exif\0\0", lambda body: b"Exif\0\0" + change(body[6:]))


def patch_xmp(data, change):
    prefix = b"http://ns.adobe.com/xap/1.0/\0"
    return replace_segment(data, 0xE1, prefix, lambda body: prefix + change(body[len(prefix):]))


def patch_irb(data, change):
    prefix = b"Photoshop 3.0\0"
    return replace_segment(data, 0xED, prefix, lambda body: prefix + change(body[len(prefix):]))


def ifd_entry(tiff, ifd, tag):
    order = metadata_spike.tiff_order(tiff)
    (count,) = struct.unpack_from(order + "H", tiff, ifd)
    for i in range(count):
        at = ifd + 2 + 12 * i
        if struct.unpack_from(order + "H", tiff, at)[0] == tag:
            return at
    raise GenerateError(f"no tag {tag:#06x} in the IFD at {ifd}")


def exif_loop(tiff):
    order = metadata_spike.tiff_order(tiff)
    ifd0 = struct.unpack_from(order + "I", tiff, 4)[0]
    exif = struct.unpack_from(order + "I", tiff, ifd_entry(tiff, ifd0, 0x8769) + 8)[0]
    patched = bytearray(tiff)
    struct.pack_into(order + "I", patched, ifd_entry(tiff, exif, 0xA005) + 8, ifd0)
    return bytes(patched)


def exif_value_past_end(tiff):
    order = metadata_spike.tiff_order(tiff)
    ifd0 = struct.unpack_from(order + "I", tiff, 4)[0]
    patched = bytearray(tiff)
    struct.pack_into(order + "I", patched, ifd_entry(tiff, ifd0, 0x013B) + 8, len(tiff) + 4096)
    return bytes(patched)


def exif_oversized_count(tiff):
    order = metadata_spike.tiff_order(tiff)
    ifd0 = struct.unpack_from(order + "I", tiff, 4)[0]
    patched = bytearray(tiff)
    struct.pack_into(order + "I", patched, ifd_entry(tiff, ifd0, 0x013B) + 4, 0x7FFFFFF0)
    return bytes(patched)


def xmp_with_dtd(xmp):
    at = xmp.index(b"<x:xmpmeta")
    return xmp[:at] + b'<!DOCTYPE x [<!ENTITY e SYSTEM "file:///etc/hostname">]>' + xmp[at:]


def xmp_with_literal(xmp):
    marker = b"<dc:title>"
    if marker not in xmp:
        raise GenerateError("the XMP has no dc:title element")
    end = xmp.index(b"</dc:title>")
    return xmp[:xmp.index(marker)] + b'<dc:title rdf:parseType="Literal"><b>Dawn</b></dc:title>' + xmp[end + 11:]


def irb_length_past_end(irb):
    at = irb.index(b"8BIM\x04\x04")
    name_length = irb[at + 6]
    size_at = at + 6 + name_length + 1 + ((name_length + 1) & 1)
    patched = bytearray(irb)
    struct.pack_into(">I", patched, size_at, len(irb) * 4)
    return bytes(patched)


def truncate_in_segment(data, marker):
    for found, start, length in jpeg_segment_list(data):
        if found == marker:
            return data[:start + 2 + length // 2]
    raise GenerateError(f"no segment {marker:#x}")


def mpf_jpeg(primary_path, second_path):
    """The primary JPEG with an MPF APP2 indexing it and a second JPEG appended after its EOI."""
    with open(primary_path, "rb") as f:
        primary = f.read()
    with open(second_path, "rb") as f:
        second = f.read()
    mp_entries_at = 8 + 2 + 12 * 3 + 4
    directory = struct.pack(">H", 3)
    directory += struct.pack(">HHI4s", 0xB000, 7, 4, b"0100")
    directory += struct.pack(">HHII", 0xB001, 4, 1, 2)
    directory += struct.pack(">HHII", 0xB002, 7, 32, mp_entries_at)
    directory += struct.pack(">I", 0)
    body_size = len(b"MPF\0") + 8 + len(directory) + 32
    insert_at = 2
    for marker, start, length in jpeg_segment_list(primary):
        if 0xE0 <= marker <= 0xEF:
            insert_at = start + 2 + length
    first_size = len(primary) + 4 + body_size
    mpf_header_at = insert_at + 8
    entries = struct.pack(">IIIHH", 0x030000, first_size, 0, 0, 0)
    entries += struct.pack(">IIIHH", 0, len(second), first_size - mpf_header_at, 0, 0)
    body = b"MPF\0" + b"MM\0*" + struct.pack(">I", 8) + directory + entries
    segment = b"\xff\xe2" + struct.pack(">H", len(body) + 2) + body
    return primary[:insert_at] + segment + primary[insert_at:] + second


def png_chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)


def png_insert(png, kind, data):
    """png with one chunk inserted right after IHDR."""
    at = 8 + 8 + struct.unpack_from(">I", png, 8)[0] + 4
    return png[:at] + png_chunk(kind, data) + png[at:]


def raw_profile(name, payload):
    hexed = payload.hex()
    lines = "\n".join(hexed[i:i + 72] for i in range(0, len(hexed), 72))
    text = f"\n{name}\n{len(payload):8d}\n{lines}\n".encode("latin-1")
    return b"Raw profile type " + name.encode("latin-1") + b"\0\0" + zlib.compress(text, 9)


def png_raw_profiles(png):
    exif = b"Exif\0\0" + tiff_block([(0x013B, 2, b"Raw profile artist\0"), (0x010F, 2, b"Darkraise\0")])
    return png_insert(png, b"zTXt", raw_profile("exif", exif))


def png_bad_length_after(png, kind):
    at = 8
    while at < len(png):
        (length,) = struct.unpack_from(">I", png, at)
        if png[at + 4:at + 8] == kind:
            next_at = at + 12 + length
            patched = bytearray(png)
            struct.pack_into(">I", patched, next_at, len(png) * 2)
            return bytes(patched)
        at += 12 + length
    raise GenerateError(f"no {kind!r} chunk")


def webp_bad_chunk(webp, kind):
    at = 12
    while at + 8 <= len(webp):
        (size,) = struct.unpack_from("<I", webp, at + 4)
        if webp[at:at + 4] == kind:
            patched = bytearray(webp)
            struct.pack_into("<I", patched, at + 4, len(webp) * 2)
            return bytes(patched)
        at += 8 + size + (size & 1)
    raise GenerateError(f"no {kind!r} chunk")


def jxl_boxes(data):
    return metadata_spike.boxes(data, 0, len(data))


def jxl_codestream(data):
    if data[:2] == b"\xff\x0a":
        return data
    parts = []
    for kind, at, header, size, _ in jxl_boxes(data):
        if kind == "jxlc":
            return data[at + header:at + size]
        if kind == "jxlp":
            parts.append(data[at + header + 4:at + size])
    if not parts:
        raise GenerateError("no codestream box")
    return b"".join(parts)


def jxlp_split(data, split):
    """The container with its jxlc box replaced by two jxlp boxes, the first ending split bytes into the header."""
    for kind, at, header, size, _ in jxl_boxes(data):
        if kind == "jxlc":
            codestream = data[at + header:at + size]
            first = struct.pack(">I4sI", 12 + split, b"jxlp", 0) + codestream[:split]
            rest = codestream[split:]
            second = struct.pack(">I4sI", 12 + len(rest), b"jxlp", 0x80000001) + rest
            return data[:at] + first + second + data[at + size:]
    raise GenerateError("no jxlc box to split")


def jxl_bad_box(data, kind):
    for found, at, header, size, width in jxl_boxes(data):
        if found == kind.decode("latin-1"):
            patched = bytearray(data)
            struct.pack_into(">I", patched, at, len(data) * 2)
            return bytes(patched)
    raise GenerateError(f"no {kind!r} box")


def jxlinfo_orientation(info):
    for line in info.splitlines():
        line = line.strip()
        if line.startswith("Orientation: "):
            return int(line.split()[1])
    return 1


def jxlinfo_icc_size(info):
    """The byte count of jxlinfo's `<n>-byte ICC profile` line, or None."""
    for line in info.splitlines():
        if "-byte ICC profile" in line:
            return int(line.split("-byte ICC profile")[0].split()[-1])
    return None


# HEIF patches ---------------------------------------------------------------------------------------------------


def heif_parts(data):
    top = metadata_spike.boxes(data, 0, len(data))
    meta = next(box for box in top if box[0] == "meta")
    iloc = metadata_spike.child(data, meta, "iloc", True)
    iinf = metadata_spike.child(data, meta, "iinf", True)
    exif_id = metadata_spike.exif_item_id(data, iinf)
    items = metadata_spike.parse_iloc(data, iloc)
    return top, meta, iloc, next(item for item in items if item["id"] == exif_id)


def zero_length_extent(shifted):
    """A HEIF whose Exif item is the last mdat's payload (metadata_spike's shift) with its extent length written as 0:
    to the end of the file."""
    _, _, _, exif = heif_parts(shifted)
    patched = bytearray(shifted)
    (offset, length) = exif["extents"][0]
    metadata_spike.write_uint(patched, length, 0, "the Exif extent length")
    return bytes(patched)


def major_brand(data, brand):
    if data[4:8] != b"ftyp":
        raise GenerateError("no ftyp box first")
    return data[:8] + brand + data[12:]


def iloc_exif_past_end(heic):
    _, _, _, exif = heif_parts(heic)
    patched = bytearray(heic)
    offset, _ = exif["extents"][0]
    metadata_spike.write_uint(patched, offset, len(heic) + 4096 - exif["base"][2], "the Exif extent offset")
    return bytes(patched)


def iloc_truncated(heic):
    _, _, iloc, _ = heif_parts(heic)
    _, start, header, _, _ = iloc
    version = heic[start + header]
    at = start + header + 4 + 2
    patched = bytearray(heic)
    if version == 2:
        struct.pack_into(">I", patched, at, 0xFFFF)
    else:
        struct.pack_into(">H", patched, at, 0xFFFF)
    return bytes(patched)


def tiff_ifd0_past_end(tiff):
    order = metadata_spike.tiff_order(tiff)
    patched = bytearray(tiff)
    struct.pack_into(order + "I", patched, 4, len(tiff) + 1024)
    return bytes(patched)


# Raws -----------------------------------------------------------------------------------------------------------


def raw_paths():
    with open(RAW_SOURCES, encoding="utf-8") as f:
        entries = json.load(f)["files"]
    return {entry["id"]: fetch(entry) for entry in entries}


TINY_JPEG = bytes.fromhex(
    "ffd8ffdb0043000302020302020303030304030304050805050404050a070706080c0a0c0c0b0a0b0b0d0e12100d0e110e0b0b1016"
    "101113141515150c0f171816141812141514ffc0000b080008000801011100ffc4001f0000010501010101010100000000000000000102"
    "030405060708090a0bffc400b5100002010303020403050504040000017d01020300041105122131410613516107227114328191a10823"
    "42b1c11552d1f02433627282090a161718191a25262728292a3435363738393a434445464748494a535455565758595a636465666768"
    "696a737475767778797a838485868788898a92939495969798999aa2a3a4a5a6a7a8a9aab2b3b4b5b6b7b8b9bac2c3c4c5c6c7c8c9ca"
    "d2d3d4d5d6d7d8d9dae1e2e3e4e5e6e7e8e9eaf1f2f3f4f5f6f7f8f9faffda0008010100003f002bffd9")


def trim_jpeg(jpeg):
    """A JPEG's segments before its frame (APPn, COM: its EXIF and maker notes) before a tiny 8x8 grey image."""
    if jpeg[:2] != b"\xff\xd8":
        print("::warning::an embedded image is not a JPEG; it is replaced by the tiny grey JPEG", file=sys.stderr)
        return TINY_JPEG
    kept = b"\xff\xd8"
    try:
        segments = metadata_spike.jpeg_segments(jpeg)
    except metadata_spike.Refusal as e:
        print(f"::warning::an embedded JPEG does not walk ({e}); it is replaced by the tiny grey JPEG", file=sys.stderr)
        return TINY_JPEG
    for marker, start, length in segments:
        if 0xE0 <= marker <= 0xEF or marker == 0xFE:
            kept += jpeg[start:start + 2 + length]
    return kept + TINY_JPEG[2:]


def trim_raw(kind, data):
    if kind == "cr3":
        return trim_cr3(data)
    if kind == "raf":
        return trim_raf(data)
    return trim_tiff(data)


POINTER_TAGS = {0x8769, 0x8825, 0xA005, 0x014A}
DATA_PAIRS = ((0x0111, 0x0117), (0x0144, 0x0145), (0x0201, 0x0202))


def trim_tiff(data):
    """A TIFF-family raw with every strip, tile and JPEG stream past its metadata cut: metadata keeps its offsets,
    data past the last IFD or value is replaced by a tiny JPEG (JPEG data) or TINY_FILL bytes, offsets and counts
    patched. The RW2 JpgFromRaw value (0x002E) is replaced by its trimmed JPEG."""
    order = "<" if data[:2] == b"II" else ">"
    out = bytearray(data)
    ifds, seen = [], set()
    queue = [struct.unpack_from(order + "I", data, 4)[0]]
    while queue:
        ifd = queue.pop(0)
        if ifd in seen or ifd == 0 or ifd + 2 > len(data):
            continue
        seen.add(ifd)
        (count,) = struct.unpack_from(order + "H", data, ifd)
        if ifd + 2 + 12 * count + 4 > len(data):
            raise GenerateError(f"the IFD at {ifd} runs past the end of the raw")
        entries = {}
        for i in range(count):
            at = ifd + 2 + 12 * i
            tag, kind, n = struct.unpack_from(order + "HHI", data, at)
            size = TYPE_SIZES.get(kind, 1) * n
            value_at = at + 8 if size <= 4 else struct.unpack_from(order + "I", data, at + 8)[0]
            entries[tag] = (at, kind, n, size, value_at)
            if tag in POINTER_TAGS:
                width = 2 if kind == 3 else 4
                queue += [int.from_bytes(data[value_at + width * k:value_at + width * (k + 1)],
                                         "little" if order == "<" else "big") for k in range(n)]
        ifds.append((ifd, count, entries))
        queue.append(struct.unpack_from(order + "I", data, ifd + 2 + 12 * count)[0])

    def values(entry):
        at, kind, n, size, value_at = entry
        width = 2 if kind == 3 else 4
        return [int.from_bytes(data[value_at + width * k:value_at + width * (k + 1)],
                               "little" if order == "<" else "big") for k in range(n)]

    meta_end = 8
    for ifd, count, entries in ifds:
        meta_end = max(meta_end, ifd + 2 + 12 * count + 4)
        for tag, (at, kind, n, size, value_at) in entries.items():
            if size > 4 and tag != 0x002E and value_at + size <= len(data):
                meta_end = max(meta_end, value_at + size)
    out = out[:meta_end] + bytes(meta_end & 1)

    def put(entry, numbers):
        at, kind, n, size, value_at = entry
        width = 2 if kind == 3 else 4
        for k, number in enumerate(numbers):
            if value_at + width * (k + 1) <= len(out):
                out[value_at + width * k:value_at + width * (k + 1)] = number.to_bytes(
                    width, "little" if order == "<" else "big")

    for ifd, count, entries in ifds:
        if 0x002E in entries:
            at, kind, n, size, value_at = entries[0x002E]
            jpeg = trim_jpeg(data[value_at:value_at + size])
            new_at = len(out)
            out += jpeg + bytes(len(jpeg) & 1)
            struct.pack_into(order + "II", out, at + 4, len(jpeg), new_at)
        jpeg_ifd = entries.get(0x0103) and values(entries[0x0103])[0] in (6, 7)
        for offsets_tag, counts_tag in DATA_PAIRS:
            if offsets_tag not in entries or counts_tag not in entries:
                continue
            starts = values(entries[offsets_tag])
            sizes = values(entries[counts_tag])
            if not starts or min(starts) < meta_end:
                continue
            is_jpeg = offsets_tag == 0x0201 or (jpeg_ifd and offsets_tag == 0x0111) or \
                data[starts[0]:starts[0] + 2] == b"\xff\xd8"
            replacement = trim_jpeg(data[starts[0]:starts[0] + sizes[0]]) if is_jpeg else bytes(
                (k * 37) & 255 for k in range(TINY_FILL))
            new_at = len(out)
            out += replacement + bytes(len(replacement) & 1)
            put(entries[offsets_tag], [new_at] * len(starts))
            put(entries[counts_tag], [len(replacement)] * len(sizes))
    return bytes(out)


def trim_raf(data):
    """A RAF with its JPEG kept to its metadata segments and its CFA data cut to TINY_FILL bytes."""
    if data[:16] != b"FUJIFILMCCD-RAW ":
        raise GenerateError("not a RAF")
    jpeg_at, jpeg_size, header_at, header_size, cfa_at, cfa_size = struct.unpack_from(">6I", data, 0x54)
    prefix = bytearray(data[:jpeg_at])
    jpeg = trim_jpeg(data[jpeg_at:jpeg_at + jpeg_size])
    out = prefix + jpeg + bytes(-len(jpeg) % 4)
    new_header = len(out)
    out += data[header_at:header_at + header_size] + bytes(-header_size % 4)
    new_cfa = len(out)
    out += bytes((k * 37) & 255 for k in range(TINY_FILL))
    struct.pack_into(">6I", out, 0x54, jpeg_at, len(jpeg), new_header, header_size, new_cfa, TINY_FILL)
    return bytes(out)


def trim_cr3(data):
    """A CR3 with its PRVW preview and every mdat chunk replaced (tiny JPEG or TINY_FILL bytes), chunk offsets and
    sample sizes patched."""
    top = metadata_spike.boxes(data, 0, len(data))
    out = bytearray()
    chunk_fields = []
    for kind, at, header, size, width in top:
        if kind == "mdat":
            continue
        box = bytearray(data[at:at + size])
        if kind == "uuid" and b"PRVW" in box[24:32]:
            prvw = box.index(b"PRVW") - 4
            jpeg_size_at = prvw + 8 + 4 + 2 + 2 + 2 + 2
            (jpeg_size,) = struct.unpack_from(">I", box, jpeg_size_at)
            body = box[jpeg_size_at + 4:jpeg_size_at + 4 + jpeg_size]
            jpeg = trim_jpeg(bytes(body))
            box = box[:jpeg_size_at] + struct.pack(">I", len(jpeg)) + jpeg + box[jpeg_size_at + 4 + jpeg_size:]
            struct.pack_into(">I", box, prvw, len(box) - prvw)
            struct.pack_into(">I", box, 0, len(box))
        out += box
    mdat = [box for box in top if box[0] == "mdat"]
    if len(mdat) != 1:
        raise GenerateError("a CR3 holds one mdat")
    moov = next(box for box in metadata_spike.boxes(out, 0, len(out)) if box[0] == "moov")
    traks = [box for box in metadata_spike.boxes(out, moov[1] + moov[2], moov[1] + moov[3]) if box[0] == "trak"]
    pieces = []
    for trak in traks:
        stbl = find_box(out, trak, ("mdia", "minf", "stbl"))
        if stbl is None:
            continue
        stsz = metadata_spike.child(out, stbl, "stsz")
        co64 = metadata_spike.child(out, stbl, "co64") or metadata_spike.child(out, stbl, "stco")
        if stsz is None or co64 is None:
            continue
        (count,) = struct.unpack_from(">I", out, co64[1] + co64[2] + 4)
        wide = co64[0] == "co64"
        for k in range(count):
            field = co64[1] + co64[2] + 8 + (8 if wide else 4) * k
            old = int.from_bytes(out[field:field + (8 if wide else 4)], "big")
            (sample_size,) = struct.unpack_from(">I", out, stsz[1] + stsz[2] + 4)
            size_field = stsz[1] + stsz[2] + 4 if sample_size else stsz[1] + stsz[2] + 12 + 4 * k
            old_size = struct.unpack_from(">I", out, size_field)[0]
            chunk = data[old:old + old_size]
            replacement = trim_jpeg(chunk) if chunk[:2] == b"\xff\xd8" else bytes(
                (j * 37) & 255 for j in range(TINY_FILL))
            pieces.append((field, wide, size_field, replacement))
    mdat_start = len(out)
    body = b""
    for field, wide, size_field, replacement in pieces:
        position = mdat_start + 8 + len(body)
        out[field:field + (8 if wide else 4)] = position.to_bytes(8 if wide else 4, "big")
        struct.pack_into(">I", out, size_field, len(replacement))
        body += replacement
    return bytes(out) + struct.pack(">I4s", 8 + len(body), b"mdat") + body


def find_box(data, parent, path):
    box = parent
    for kind in path:
        box = metadata_spike.child(data, box, kind)
        if box is None:
            return None
    return box


def heif_orientation(expected):
    rotation = expected.get("QuickTime:Rotation")
    if expected.get("QuickTime:Mirroring") is not None:
        raise GenerateError("a mirrored HEIF case needs the mirror axis mapped; no case uses imir")
    if rotation is None:
        return 1
    angle = rotation.get("num", rotation.get("val")) if isinstance(rotation, dict) else rotation
    quarter_turns = int(angle)
    sense = metadata_pins()["rotationSense"]
    clockwise = (4 - quarter_turns) % 4 * 90 if sense == "clockwise" else quarter_turns * 90
    return ROTATION_TO_ORIENTATION[clockwise][0]


# The rewrite corpus (spec section 8) ---------------------------------------------------------------------------------

DC = "http://purl.org/dc/elements/1.1/"
VENDORS = ("canon", "nikon", "sony", "fujifilm", "olympus", "panasonic", "pentax")
GROW_ARTIST = "x" * 200
DESCRIPTION = "A description written by the module"
EXTENDED_DESCRIPTION = "Extended XMP written by the module. " * 3000
# Values the writer derives from an edit rather than takes from it: the judge is told the output's value.
DERIVED_TAGS = ("Photoshop:IPTCDigest", "XMP-xmpNote:HasExtendedXMP")
EXIF_GROUPS = ("IFD0", "IFD1", "ExifIFD", "GPS", "InteropIFD")
GPS_TAGS = ["-GPS:GPSLatitude=21.0285", "-GPS:GPSLatitudeRef=N", "-GPS:GPSLongitude=105.8542",
            "-GPS:GPSLongitudeRef=E", "-GPS:GPSAltitude=12.5", "-GPS:GPSAltitudeRef=0"]
JXL_SIGNATURE = b"\0\0\0\x0cJXL \r\n\x87\n"
JXL_FTYP = b"\0\0\0\x14ftypjxl \0\0\0\0jxl "
RAW_EXTENSIONS = {"JPEG": "jpg"}


def artist(text):
    data = text.encode("ascii") + b"\0"
    return {"op": "SetExifEntry", "args": ["Ifd0", 0x013B, 2, len(data), data.hex()]}


def description(text):
    return {"op": "SetXmpProperty", "args": [DC, "description", {"langAlt": text}]}


def icc_op(profile):
    return {"op": "SetIccProfile", "args": [profile.hex()]}


def rewrite_profile():
    """A matrix profile no corpus file holds: sRGB-like primaries and a gamma of 2.2 as a 256-entry curve."""
    red, green, blue = primaries_columns(((0.64, 0.33), (0.30, 0.60), (0.15, 0.06)))
    curve = b"curv" + bytes(4) + struct.pack(">I", 256) + b"".join(
        struct.pack(">H", round(65535 * (i / 255) ** 2.2)) for i in range(256))
    return icc_profile([(b"desc", mluc("Corpus rewrite gamma 2.2")), (b"cprt", mluc("No copyright, use freely")),
                        (b"wtpt", xyz(*D50)), (b"rXYZ", xyz(*red)), (b"gXYZ", xyz(*green)), (b"bXYZ", xyz(*blue)),
                        (b"rTRC", curve), (b"gTRC", curve), (b"bTRC", curve)])


def jxl_wrap(codestream):
    return JXL_SIGNATURE + JXL_FTYP + struct.pack(">I", 8 + len(codestream)) + b"jxlc" + codestream


def output_hash(data, mode):
    """MetadataRewriteCorpus.Hash: the SHA-256 of the file, or for "inflated" of a PNG's signature and each chunk's type
    and data with the zlib stream of iCCP, zTXt and compressed iTXt inflated, lengths and CRCs left out."""
    if mode == "sha256":
        return hashlib.sha256(data).hexdigest()
    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
        raise GenerateError("the inflated hash reads a PNG")
    digest = hashlib.sha256(data[:8])
    offset = 8
    while offset + 12 <= len(data):
        length, kind = struct.unpack(">I4s", data[offset:offset + 8])
        payload = data[offset + 8:offset + 8 + length]
        digest.update(kind)
        start = compressed_start(kind, payload)
        if start < 0:
            digest.update(payload)
        else:
            digest.update(payload[:start])
            digest.update(zlib.decompress(payload[start:]))
        offset += 12 + length
    return digest.hexdigest()


def compressed_start(kind, payload):
    keyword = payload.find(b"\0")
    if keyword < 0:
        return -1
    if kind in (b"iCCP", b"zTXt"):
        return keyword + 2
    if kind != b"iTXt" or keyword + 2 >= len(payload) or payload[keyword + 1] != 1:
        return -1
    language = payload.find(b"\0", keyword + 3)
    translated = payload.find(b"\0", language + 1) if language >= 0 else -1
    return -1 if translated < 0 else translated + 1


def rewrite_host():
    """Builds tools/conformance/metadata-rewrite-host (under the dev host's memory cap outside CI) and returns the
    command that runs it."""
    command = ["dotnet", "build", REWRITE_HOST, "-c", "Release", "-m:2", "--disable-build-servers", "-nologo", "-v:q"]
    if shutil.which("systemd-run") and os.environ.get("CI") != "true" and not os.environ.get("DARKRAISE_TEST_CAPPED"):
        command = ["systemd-run", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "CPUQuota=800%", "--", *command]
    result = subprocess.run(command, capture_output=True, text=True, timeout=HOST_BUILD_TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise GenerateError(f"building the rewrite host failed: {result.stdout}{result.stderr}")
    return ["dotnet", os.path.join(REWRITE_HOST, "bin", "Release", "net10.0", "metadata-rewrite-host.dll")]


class Rewrites:
    """Runs, judges and records rewrite cases; out is the corpus being written, committed the corpus a derived
    source is carried from."""

    def __init__(self, out, committed):
        self.out = out
        self.committed = committed
        self.scratch_root = tempfile.mkdtemp(prefix="metadata-rewrite-")
        self.g = Generation(os.path.join(self.scratch_root, "tools"), None)
        self.host = rewrite_host()
        self.judge_options = self.g.pins["exiftoolOptions"]
        self.cases = []
        self.sources = {}
        self.profile = rewrite_profile()

    def close(self):
        self.g.close()
        shutil.rmtree(self.scratch_root, ignore_errors=True)

    def work(self, name):
        return os.path.join(self.scratch_root, name)

    def derived(self, name, build):
        """sources/<name>: copied from the committed corpus when pinned there, else built and pinned."""
        target = os.path.join(self.out, "sources", name)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        pinned = (self.committed or {}).get("sources", {}).get(name)
        committed_path = os.path.join(REWRITE_CORPUS, "sources", name)
        if pinned and os.path.isfile(committed_path) and file_sha256(committed_path) == pinned["sha256"]:
            shutil.copyfile(committed_path, target)
            record = dict(pinned)
        else:
            if pinned:
                raise GenerateError(f"the committed source {name} is missing or differs from its pin {pinned['sha256']}"
                                    " (fetch conformance/metadata-rewrite first)")
            record = {"producer": build(target), "sha256": file_sha256(target)}
        self.sources[name] = record
        return f"metadata-rewrite/sources/{name}", target

    def tag_keys(self, path):
        return set(json.loads(self.g.et(*self.judge_options, path))[0]) - {"SourceFile"}

    def maker_note_tags(self, path):
        listed = json.loads(self.g.et("-j", "-G0:1", path))[0]
        tags = sorted({key.split(":", 1)[1] for key in listed if key.split(":")[0] == "MakerNotes"})
        if not tags:
            raise GenerateError(f"{os.path.basename(path)} has no maker notes")
        return tags

    def case(self, case_id, source, container, ops, judge_set, *, remove=(), pixels="none", exclude=(), tags=None,
             command="rewrite", hash_mode="sha256", check=None, references=True):
        """source is (path relative to the conformance root, local path). exclude: groups (prefixes) the judge leaves
        out of its comparison, given as the explicit tag list of every other source tag."""
        rel, path = source
        extension = "jpg" if command == "blocks-to-jpeg" else os.path.splitext(path)[1].lstrip(".")
        output = (os.path.join(self.out, "references", f"{case_id}.{extension}") if references
                  else self.work(f"{case_id}.{extension}"))
        os.makedirs(os.path.dirname(output), exist_ok=True)
        edit = {"ops": ops}
        if command == "blocks-to-jpeg":
            result = subprocess.run([*self.host, "--blocks-to-jpeg", path, output], capture_output=True, text=True,
                                    timeout=TOOL_TIMEOUT_SECONDS)
        else:
            edit_path = self.work(f"{case_id}-edit.json")
            with open(edit_path, "w", encoding="utf-8") as f:
                json.dump(edit, f)
            result = subprocess.run([*self.host, "--rewrite", path, output, edit_path], capture_output=True, text=True,
                                    timeout=TOOL_TIMEOUT_SECONDS)
        if result.returncode != 0:
            raise GenerateError(f"{case_id}: the rewrite host failed: {result.stdout}{result.stderr}")
        written = json.loads(result.stdout)

        judge_set = dict(judge_set)
        source_tags = json.loads(self.g.et(*self.judge_options, path))[0]
        output_tags = json.loads(self.g.et(*self.judge_options, output))[0]
        for key in DERIVED_TAGS:
            if key in output_tags and output_tags.get(key) != source_tags.get(key):
                value = output_tags[key]
                judge_set[key] = value.get("val") if isinstance(value, dict) else value
        removes = list(remove)
        if "XMP-x:XMPToolkit" in source_tags and any(op["op"] in ("SetXmpProperty", "SetDescription") for op in ops):
            removes.append("XMP-x:XMPToolkit")
        judge = {"set": judge_set, "remove": removes}
        # A *Start tag is a file position like the *Offset tags the judge leaves out (the Nikon preview's
        # PreviewImageStart moves with a grown APP1); the data it points at is still compared through its image tag.
        keys = (set(source_tags) | set(output_tags)) - {"SourceFile"}
        moved = any(key.endswith("Start") and source_tags.get(key) != output_tags.get(key) for key in keys)
        if tags is None and (exclude or moved):
            tags = sorted(key for key in keys
                          if not key.startswith(exclude or ("\0",)) and key.split(":", 1)[0] not in
                          ("System", "File", "ExifTool", "Composite")
                          and not key.split(":", 1)[-1].endswith(("Offset", "Offsets", "Start"))
                          and key not in ("QuickTime:MediaDataSize",))
        judge_path = self.work(f"{case_id}-judge.json")
        with open(judge_path, "w", encoding="utf-8") as f:
            json.dump(judge, f)
        judge_command = [sys.executable, JUDGE, "--source", path, "--output", output, "--edit", judge_path,
                         "--pixels", pixels]
        if tags:
            judge_command += ["--tags", ",".join(tags)]
        verdict = subprocess.run(judge_command, capture_output=True, text=True, timeout=TOOL_TIMEOUT_SECONDS * 4)
        report = json.loads(verdict.stdout) if verdict.stdout.strip() else {"ok": False, "failures": [verdict.stderr]}
        # A JPEG built from a TIFF's blocks lacks the JPEG-only tags ToBlocks leaves out as image structure; the
        # source's validation does not apply to it, so only those lines are accepted, and recorded.
        accepted = [failure for failure in report["failures"]
                    if command == "blocks-to-jpeg" and failure.startswith("validate: Missing required JPEG")]
        failures = [failure for failure in report["failures"] if failure not in accepted]
        if failures or ("failures" not in report):
            raise GenerateError(f"{case_id}: the judge failed: {'; '.join(failures or [verdict.stderr])}")
        if check:
            check(path, output)
        with open(output, "rb") as f:
            data = f.read()
        case = {"id": case_id, "source": rel, "container": container}
        if command != "rewrite":
            case["command"] = command
        case.update({"edit": edit, "judge": judge, "pixels": pixels, "tags": tags or []})
        if accepted:
            case["judgeAccepted"] = accepted
        if hash_mode != "sha256":
            case["hashMode"] = hash_mode
        case["hash"] = output_hash(data, hash_mode)
        if written.get("makerNote"):
            case["makerNote"] = written["makerNote"]
        if references:
            case["reference"] = os.path.relpath(output, self.out).replace(os.sep, "/")
        self.cases.append(case)
        return output

    def icc_written(self, source, output):
        stored = subprocess.run([*self.g.exiftool, "-b", "-ICC_Profile", output], capture_output=True,
                                timeout=TOOL_TIMEOUT_SECONDS).stdout
        if stored != self.profile:
            raise GenerateError(f"{os.path.basename(output)}: ExifTool reads {len(stored)} ICC bytes, not the "
                                f"{len(self.profile)}-byte profile written")

    def jxl_lossless_icc(self, source, output):
        decoded = metadata_spike.decode(output, self.scratch_root, os.path.basename(output) + "-out")
        if decoded is None or decoded[2] != self.profile:
            raise GenerateError(f"{os.path.basename(output)}: djxl does not report the profile written")

    def jxl_xyb_icc(self, source, output):
        info = self.g.run([*metadata_tools("libjxl")["jxlinfo"], output], "jxlinfo").decode()
        if f"Color space: {len(self.profile)}-byte ICC profile" not in info:
            raise GenerateError(f"{os.path.basename(output)}: jxlinfo does not report the profile written: {info}")


def corpus_file(name):
    rel = f"metadata/cases/{name}"
    path = os.path.join(CORPUS, "cases", name)
    with open(path, "rb") as f:
        if f.read(len(b"version https://git-lfs")) == b"version https://git-lfs":
            raise GenerateError(f"conformance/metadata is not fetched from Git LFS ({rel})")
    return rel, path


def generate_rewrite(out):
    committed = None
    committed_source = os.path.join(REWRITE_CORPUS, "source.json")
    if os.path.isfile(committed_source):
        with open(committed_source, encoding="utf-8") as f:
            committed = json.load(f)
    os.makedirs(out)
    r = Rewrites(out, committed)
    try:
        build_rewrites(r)
    finally:
        r.close()
    r.cases.sort(key=lambda case: case["id"])
    write_json(os.path.join(out, "encode.json"), {
        "schemaVersion": 1,
        "exiftool": r.g.pins["exiftool"]["version"],
        "note": "rewrite cases: the rewrite host's edit over source (relative to the conformance root), judged by "
                "metadata_judge.py with judge, tags and pixels; hash is the output's SHA-256 (hashMode inflated: of "
                "the PNG with its zlib streams inflated, MetadataRewriteCorpus.Hash); reference is the judged output.",
        "cases": r.cases,
    })
    write_json(os.path.join(out, "source.json"), {
        "note": "Derived sources built once and committed under sources/, pinned by SHA-256: a regeneration copies "
                "them. Every other source is a file of conformance/metadata.",
        "exiftool": r.g.pins["exiftool"]["version"],
        "sources": {name: r.sources[name] for name in sorted(r.sources)},
    })


def build_rewrites(r):
    profile = r.profile
    for vendor in VENDORS:
        r.case(f"jpeg-grow-makernote-{vendor}", corpus_file(f"makernote-{vendor}.jpg"), "jpeg", [artist(GROW_ARTIST)],
               {"IFD0:Artist": GROW_ARTIST})
    # The CR2's Canon note counts its offsets from the TIFF header and parses as an IFD: carried into a JPEG it moves.
    cr2 = corpus_file("cr2-trimmed.cr2")
    r.case("tiff-makernote-shift-to-jpeg", cr2, "jpeg", [], {}, command="blocks-to-jpeg",
           tags=r.maker_note_tags(cr2[1]))
    r.case("jpeg-extended-xmp-write", corpus_file("jpeg-full.jpg"), "jpeg", [description(EXTENDED_DESCRIPTION)],
           {"XMP-dc:Description": EXTENDED_DESCRIPTION})

    full = [artist("Module artist"), description(DESCRIPTION), icc_op(profile)]
    full_set = {"IFD0:Artist": "Module artist", "XMP-dc:Description": DESCRIPTION}
    r.case("heic-exif-xmp-icc", corpus_file("heic-full.heic"), "heif", full, full_set, pixels="heif", exclude=("ICC",),
           check=r.icc_written)
    r.case("avif-still-exif-xmp-icc", corpus_file("avif-full.avif"), "avif", full, full_set, pixels="avif",
           exclude=("ICC",), check=r.icc_written)

    def avif_sequence(target):
        frames = r.work("sequence.y4m")
        header = f"YUV4MPEG2 W{BASE_SIZE} H{BASE_SIZE} F10:1 Ip A1:1 C444\n".encode()
        with open(frames, "wb") as f:
            f.write(header)
            for index in range(3):
                plane = bytes((x * 7 + y * 3 + index * 40) & 0xFF for y in range(BASE_SIZE) for x in range(BASE_SIZE))
                f.write(b"FRAME\n" + plane + bytes([128]) * (2 * BASE_SIZE * BASE_SIZE))
        r.g.run([*metadata_tools("libavif")["avifenc"], frames, target], "avifenc")
        return f"avifenc {r.g.pins['libavif']['version']} of a three-frame {BASE_SIZE}x{BASE_SIZE} sequence"
    r.case("avif-sequence-moov", r.derived("avif-sequence.avif", avif_sequence), "avif", full,
           {"IFD0:Artist": "Module artist", "XMP-dc:Description": DESCRIPTION}, pixels="avif", exclude=("ICC",),
           check=r.icc_written)
    # ExifTool reads no EXIF from the source's zero-length extent, so only the other blocks are compared.
    r.case("heif-zero-length-extent-rewrite", corpus_file("heif-zero-length-extent.heic"), "heif", full, full_set,
           pixels="heif", exclude=("ICC",) + EXIF_GROUPS, check=r.icc_written)

    _, lossless_path = corpus_file("jxl-bare-lossless.jxl")
    _, xyb_path = corpus_file("jxl-box-xyb.jxl")
    with open(lossless_path, "rb") as f:
        lossless = f.read()
    with open(xyb_path, "rb") as f:
        xyb = f.read()

    def write(data, what):
        def build(target):
            with open(target, "wb") as f:
                f.write(data)
            return what
        return build
    r.case("jxl-lossless-icc-bare", corpus_file("jxl-bare-lossless.jxl"), "jxl", [icc_op(profile)], {}, pixels="jxl",
           check=r.jxl_lossless_icc)
    r.case("jxl-lossless-icc-box", r.derived("jxl-lossless-box.jxl", write(jxl_wrap(lossless),
                                                                          "jxl-bare-lossless.jxl in a container")),
           "jxl", [icc_op(profile)], {}, pixels="jxl", check=r.jxl_lossless_icc)
    r.case("jxl-xyb-icc-bare", r.derived("jxl-xyb-bare.jxl", write(jxl_codestream(xyb),
                                                                   "the codestream of jxl-box-xyb.jxl")),
           "jxl", [icc_op(profile)], {}, check=r.jxl_xyb_icc)
    r.case("jxl-xyb-icc-box", corpus_file("jxl-box-xyb.jxl"), "jxl", [icc_op(profile)], {}, check=r.jxl_xyb_icc)
    r.case("jxl-bare-add-exif-xmp", corpus_file("jxl-bare-lossless.jxl"), "jxl",
           [artist("Module artist"), description(DESCRIPTION)],
           # A bare codestream holds no box: the edit wraps it in a container, whose ftyp ExifTool reports.
           dict(full_set, **{"Jpeg2000:MajorBrand": "JPEG XL Image (.JXL)", "Jpeg2000:MinorVersion": "0.0.0",
                             "Jpeg2000:CompatibleBrands": ["jxl "]}), pixels="jxl")

    # A replaced profile's iCCP chunk carries the writer's profile name.
    r.case("png-exif-xmp-icc", corpus_file("png-full.png"), "png", full, dict(full_set, **{"PNG:ProfileName": "ICC Profile"}),
           exclude=("ICC",),
           hash_mode="inflated", check=r.icc_written)

    def webp(kind):
        def build(target):
            from PIL import Image
            image = gradient_image(BASE_SIZE)
            if kind == "vp8":
                image.save(target, "WEBP", quality=80)
            else:
                image.putalpha(Image.linear_gradient("L").resize((BASE_SIZE, BASE_SIZE)))
                image.save(target, "WEBP", lossless=True)
            with open(target, "rb") as f:
                chunk = f.read(16)[12:16]
            if chunk != {"vp8": b"VP8 ", "vp8l": b"VP8L"}[kind]:
                raise GenerateError(f"Pillow wrote a {chunk!r} WebP, not a simple {kind} file")
            return f"Pillow {__import__('PIL').__version__}, {BASE_SIZE}x{BASE_SIZE} gradient, simple {kind.upper()}"
        return build
    # A simple file becomes an extended one: its VP8X flags name the EXIF chunk (and the alpha a VP8L holds).
    r.case("webp-vp8-add-exif", r.derived("webp-vp8.webp", webp("vp8")), "webp", [artist("Module artist")],
           {"IFD0:Artist": "Module artist", "RIFF:WebP_Flags": "EXIF"})
    r.case("webp-vp8l-alpha-add-exif", r.derived("webp-vp8l-alpha.webp", webp("vp8l")), "webp",
           [artist("Module artist")], {"IFD0:Artist": "Module artist", "RIFF:WebP_Flags": "EXIF, Alpha"})
    r.case("gif-xmp-icc", corpus_file("gif-xmp.gif"), "gif", [description(DESCRIPTION), icc_op(profile)],
           {"XMP-dc:Description": DESCRIPTION}, exclude=("ICC",), check=r.icc_written)

    r.case("tiff-description", corpus_file("tiff-full.tif"), "tiff",
           [{"op": "SetDescription", "args": [DESCRIPTION]}],
           {"IFD0:ImageDescription": DESCRIPTION, "XMP-dc:Description": DESCRIPTION,
            "IPTC:Caption-Abstract": DESCRIPTION})

    def tagged(name, base):
        def build(target):
            shutil.copyfile(base, target)
            r.g.write_tags(target, *GPS_TAGS)
            return f"{os.path.basename(base)} with GPS tags written by ExifTool {r.g.pins['exiftool']['version']}"
        return build
    r.case("dng-remove-gps", r.derived("dng-gps.dng", tagged("dng-gps.dng", corpus_file("dng-trimmed.dng")[1])),
           "tiff", [{"op": "RemoveGps"}], {}, remove=("GPS",))
    r.case("heic-remove-gps", r.derived("heic-gps.heic", tagged("heic-gps.heic", corpus_file("heic-full.heic")[1])),
           "heif", [{"op": "RemoveGps"}], {}, remove=("GPS",), pixels="heif")


# The raw corpus ----------------------------------------------------------------------------------------------------

def raw_name(entry):
    return f"{entry['id']}.{RAW_EXTENSIONS.get(entry['format'], entry['format'].lower())}"


def raw_container(entry):
    return "jpeg" if entry["format"] == "JPEG" else RAW_CONTAINERS.get(entry["format"].lower(), "tiff")


def generate_raw(out):
    with open(RAW_SOURCES, encoding="utf-8") as f:
        source = json.load(f)
    os.makedirs(os.path.join(out, "references"))
    shutil.copyfile(RAW_SOURCES, os.path.join(out, "source.json"))
    r = Rewrites(out, None)
    cases = []
    try:
        for entry in source["files"]:
            path = fetch(entry)
            container = raw_container(entry)
            expected, mwg = r.g.read(path, container)
            reference = f"references/{entry['id']}.json"
            write_json(os.path.join(out, reference), {"tags": sorted(expected), "expected": expected, "mwg": mwg})
            case = {"id": entry["id"], "file": f"cases/{raw_name(entry)}", "container": container,
                    "reference": reference, "sha256": entry["sha256"]}
            warnings = TRIMMED_WARNINGS.get(entry["format"].lower())
            if warnings:
                case["warnings"] = warnings
            cases.append(case)
        by_id = {entry["id"]: entry for entry in source["files"]}
        for camera in ("canon", "sony"):
            entry = by_id[f"camera-{camera}-jpeg"]
            r.case(f"camera-{camera}-grow", (f"metadata-raw/cases/{raw_name(entry)}", fetch(entry)), "jpeg",
                   [artist(GROW_ARTIST)], {"IFD0:Artist": GROW_ARTIST}, references=False)
    finally:
        r.close()
    write_json(os.path.join(out, "cases.json"), {
        "schemaVersion": 1,
        "exiftool": r.g.pins["exiftool"]["version"],
        "exiftoolOptions": r.g.pins["exiftoolOptions"],
        "note": "read cases over the files of source.json (cases/ is fetched by generate.py metadata-raw "
                "--materialize, never committed): reference holds ExifTool's reading as conformance/metadata's read "
                "cases do; rewrite cases as conformance/metadata-rewrite's encode.json, hash only.",
        "cases": sorted(cases + r.cases, key=lambda case: case["id"]),
    })


def materialize_raw(target):
    with open(RAW_SOURCES, encoding="utf-8") as f:
        source = json.load(f)
    for entry in source["files"]:
        path = fetch(entry)
        if file_sha256(path) != entry["sha256"]:
            raise GenerateError(f"{entry['id']} has sha256 {file_sha256(path)}, source.json says {entry['sha256']}")
        destination = os.path.join(target, "cases", raw_name(entry))
        os.makedirs(os.path.dirname(destination), exist_ok=True)
        shutil.copyfile(path, destination)
    print(f"::notice::materialized {len(source['files'])} files of metadata-raw into {target}")


def main(argv):
    parser = argparse.ArgumentParser(prog="metadata_generate.py")
    parser.add_argument("--out")
    parser.add_argument("--rewrite", action="store_true")
    parser.add_argument("--raw", action="store_true")
    parser.add_argument("--materialize-raw", metavar="DIR")
    args = parser.parse_args(argv)
    try:
        if args.materialize_raw:
            materialize_raw(args.materialize_raw)
            return 0
        if not args.out:
            print("metadata_generate.py: --out is required", file=sys.stderr)
            return 2
        out = os.path.abspath(args.out)
        if os.path.lexists(out):
            print(f"metadata_generate.py: out-dir exists: {out}", file=sys.stderr)
            return 2
        if args.rewrite:
            generate_rewrite(out)
        elif args.raw:
            generate_raw(out)
        else:
            generate(out)
    except (GenerateError, OSError, subprocess.TimeoutExpired, metadata_spike.Refusal) as error:
        print(f"::error::metadata_generate.py: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
