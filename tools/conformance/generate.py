#!/usr/bin/env python3
"""Generates a format's conformance corpus from its pinned archive and a reference decoder or encoder, or compares two
corpora.

generate.py <format> --tools
generate.py <format> --inputs
generate.py <format> <out-dir> [--carry-from <dir>] [--root <dir>] [--reference-tool <exe>] [--apngdis-tool <exe>]
            [--encoder-tool <exe>] [--check-tool <exe>]
generate.py <format> --out <out-dir> [...]
generate.py <format> --verify <generated-dir> <committed-dir>
generate.py <format> --materialize <dir> [--root <dir>] [--reference-tool <exe>] [--generator-tool <exe>]
            [--check-tool <exe>]
generate.py <format> --build-only [--root <dir>]

--inputs prints the comma-joined repository paths of the committed files of other corpora the format's generator reads
(empty for most formats): what a references run fetches from Git LFS beside the format's own corpus. For a values
corpus it prints the Git LFS patterns of the corpus's own cases and references.
A values corpus (icc, resample, metadata, serving, fonts, the AVIF, HEVC, HEIC, JPEG XL, shaping and unicode corpora;
kind "values") is written whole by its own generator script, which builds its pinned reference itself: no tool option
applies, nothing is carried, and --verify compares the two directories byte for byte, .gz files unpacked.
webp-encode: --reference-tool is the encode reference and --check-tool its SIMD-on build when generating; under
--verify, --reference-tool is webp_reference and --encoder-tool the webp-encode-host command.
bmp-suite, qoi-suite: --check-tool is png_reference, which reads the suite's own PNG reference images.
"""

import argparse
import datetime
import fnmatch
import gzip
import hashlib
import json
import os
import platform
import shlex
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
import urllib.parse
import urllib.request
import zipfile
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(os.path.dirname(HERE))
DEFAULT_ROOT = os.path.join(os.path.dirname(os.path.dirname(HERE)), "tests", "assets", "verification", "conformance")
RAW_VENDOR_PARTS = ("canon", "compact", "crx", "fujifilm", "gopro", "legacy", "libraw", "medium", "nikon-sony", "sigma")
FORMATS = {
    "png": {
        "source": "png_reference.c",
        "pkg_config": "libpng",
        "apt": "libpng-dev",
        "tolerance": "conformance/png",
        "kind": "decode",
    },
    "jpeg": {"source": "jpeg_reference.c", "build": "libjpeg-turbo", "tolerance": "conformance/jpeg", "kind": "decode"},
    "jpeg-full": {"source": "jpeg_reference.c", "build": "libjpeg-turbo", "tolerance": "conformance/jpeg", "kind": "decode"},
    "jpeg-encode": {
        "source": "jpeg_encode_reference.c",
        "build": "libjpeg-turbo",
        "tolerance": "conformance/jpeg",
        "kind": "encode",
    },
    # The JPEG XL decode corpora: jxl_generate.py encodes and decodes the commit set with libjxl 0.11.2's released
    # cjxl and djxl (metadata_tools.json); the nightly set is the libjxl conformance suite, of which only source.json
    # and cases.json are committed and --materialize fetches each file by its row's URL and SHA-256.
    "jpeg-xl": {"kind": "values", "generator": "jxl_generate.py", "arguments": ["--corpus", "jpeg-xl"]},
    "jpeg-xl-full": {"kind": "values", "generator": "jxl_generate.py", "arguments": ["--corpus", "jpeg-xl-full"],
                     "materialize": ["--materialize", "jpeg-xl-full"]},
    # The JPEG XL encoder's corpus: jxl_encode_generate.py builds libjxl 0.11.2 with its patches
    # (jxl_encode_build.py) and reads other corpora's photographs, JPEGs and profiles.
    "jpeg-xl-encode": {"kind": "values", "generator": "jxl_encode_generate.py", "timeout": 7200},
    "png-apng": {"source": "apng_reference.c", "build": "libpng-apng", "tolerance": "conformance/png", "kind": "decode"},
    "png-encode": {"source": "apng_reference.c", "build": "libpng-apng", "tolerance": "conformance/png", "kind": "encode"},
    "gif": {"source": "gif_reference.c", "build": "libnsgif-giflib", "tolerance": "conformance/gif", "kind": "decode"},
    "gif-encode": {"source": "gif_reference.c", "build": "libnsgif-giflib", "tolerance": "conformance/gif", "kind": "encode"},
    "webp": {"source": "webp_reference.c", "build": "libwebp", "tolerance": "conformance/webp", "kind": "decode"},
    "webp-suite": {
        "source": "webp_reference.c",
        "build": "libwebp",
        "tolerance": "conformance/webp",
        "kind": "decode",
        "suite": "libwebp-test-data",
    },
    "webp-encode": {
        "source": "webp_encode_reference.c",
        "build": "libwebp-optroutines",
        "tolerance": "conformance/webp",
        "kind": "encode",
    },
    "bmp": {"source": "bmp_reference.c", "build": "libnsbmp", "tolerance": "conformance/bmp", "kind": "decode"},
    "ico": {
        "source": "ico_reference.c",
        "build": "libnsbmp-libpng",
        "pkg_config": "libpng",
        "apt": "libpng-dev",
        "tolerance": "conformance/ico",
        "kind": "decode",
    },
    "tga": {"source": "tga_reference.c", "build": "stb", "tolerance": "conformance/tga", "kind": "decode"},
    "pnm": {"source": "pnm_reference.c", "build": "netpbm", "tolerance": "conformance/pnm", "kind": "decode"},
    "qoi": {"source": "qoi_reference.c", "build": "qoi", "tolerance": "conformance/qoi", "kind": "decode"},
    "bmp-suite": {
        "source": "bmp_reference.c",
        "build": "libnsbmp",
        "pkg_config": "libpng",
        "apt": "libpng-dev",
        "tolerance": "conformance/bmp",
        "kind": "decode",
        "suite": "bmpsuite",
    },
    "qoi-suite": {
        "source": "qoi_reference.c",
        "build": "qoi",
        "pkg_config": "libpng",
        "apt": "libpng-dev",
        "tolerance": "conformance/qoi",
        "kind": "decode",
        "suite": "qoi-test-images",
    },
    "bmp-encode": {
        "source": "bmp_reference.c",
        "build": "libnsbmp",
        "tolerance": "conformance/bmp",
        "kind": "encode",
        "host": "simple-encode-host",
    },
    "ico-encode": {
        "source": "ico_reference.c",
        "build": "libnsbmp-libpng",
        "pkg_config": "libpng",
        "apt": "libpng-dev",
        "tolerance": "conformance/ico",
        "kind": "encode",
        "host": "simple-encode-host",
    },
    "tga-encode": {
        "source": "tga_reference.c",
        "build": "stb",
        "tolerance": "conformance/tga",
        "kind": "encode",
        "host": "simple-encode-host",
    },
    "pnm-encode": {
        "source": "pnm_reference.c",
        "build": "netpbm",
        "tolerance": "conformance/pnm",
        "kind": "encode",
        "host": "simple-encode-host",
    },
    "qoi-encode": {
        "source": "qoi_reference.c",
        "build": "qoi",
        "tolerance": "conformance/qoi",
        "kind": "encode",
        "host": "simple-encode-host",
    },
    # TiffCodec's encoder, read back by tiff_reference: libtiff must read every output without a message.
    "tiff-encode": {
        "source": "tiff_reference.c",
        "build": "libtiff",
        "tolerance": "conformance/tiff",
        "kind": "encode",
        "host": "simple-encode-host",
    },
    "icc": {"kind": "values", "generator": "icc_generate.py"},
    "resample": {"kind": "values", "generator": "resample_generate.py"},
    "metadata": {"kind": "values", "generator": "metadata_generate.py"},
    # Values corpora: written whole by the generator and compared byte for byte, though the rewrite corpus's
    # references are the module's judged outputs and the raw corpus's cases are fetched (materialize) rather than
    # committed.
    "metadata-rewrite": {"kind": "values", "generator": "metadata_generate.py", "arguments": ["--rewrite"]},
    "metadata-raw": {"kind": "values", "generator": "metadata_generate.py", "arguments": ["--raw"],
                     "materialize": ["--materialize-raw"]},
    # The shaping corpora (the text shaping plan's D14): HarfBuzz 11.4.5's shaping tests and the Unicode 16.0.0 test
    # files. The nightly set commits only source.json and cases.json; its fonts are copied from the pinned archive.
    "shaping-nightly": {"kind": "values", "generator": "shaping_generate.py", "arguments": ["--nightly"],
                        "materialize": ["--materialize-nightly"]},
    "shaping": {"kind": "values", "generator": "shaping_generate.py"},
    "unicode": {"kind": "values", "generator": "shaping_generate.py", "arguments": ["--unicode"]},
    # The serving corpus's references are written by ServingConformanceTests, not by its generator, so --verify
    # compares everything else.
    "serving": {"kind": "values", "generator": "serving_generate.py", "test_written": ["references/"]},
    # The AVIF encoder's corpus: avif_generate.py builds the pinned libavif, libaom and dav1d (avif_build.py) and
    # avif-encode-host, and checks a seeded random batch it does not commit.
    "avif-encode": {"kind": "values", "generator": "avif_generate.py", "arguments": ["--random", "32", "--seed", "20261211"],
                    "timeout": 7200},
    # The fonts corpus: fonts_generate.py reads each case with the pinned fontTools in its own virtual environment
    # and checks the CFF and Type1 outlines against FreeType, which it builds with woff2.
    "fonts": {"kind": "values", "generator": "fonts_generate.py", "timeout": 3600},
    # The AVIF decode corpora: avif_decode_generate.py builds the same references as avif-encode and writes each
    # corpus from one pass over the generated cases, libavif's and av1-avif's files and the libaom test vectors. The
    # two nightly sets hold only source.json and cases.json; their files are fetched by each row's pin.
    "avif-decode": {"kind": "values", "generator": "avif_decode_generate.py", "arguments": ["--corpus", "avif-decode"],
                    "timeout": 7200},
    "av1-streams": {"kind": "values", "generator": "avif_decode_generate.py", "arguments": ["--corpus", "av1-streams"],
                    "timeout": 7200},
    "avif-decode-full": {"kind": "values", "generator": "avif_decode_generate.py",
                         "arguments": ["--corpus", "avif-decode-full"], "timeout": 7200,
                         "materialize": ["--materialize", "avif-decode-full"]},
    "av1-streams-full": {"kind": "values", "generator": "avif_decode_generate.py",
                         "arguments": ["--corpus", "av1-streams-full"], "timeout": 7200,
                         "materialize": ["--materialize", "av1-streams-full"]},
    # The HEVC stream corpus: hevc_generate.py encodes and checks every stream with the patched HM and dec265,
    # which hevc_build.py builds (HM with make and C++, libheif's libraries with the pinned cmake).
    "hevc": {"kind": "values", "generator": "hevc_generate.py", "timeout": 3600},
    # The JCT-VC conformance streams, cut to their intra pictures: only source.json and cases.json are committed, and
    # --materialize fetches each row's zip by its pin and cuts it again without HM.
    "hevc-jctvc": {"kind": "values", "generator": "hevc_jctvc_generate.py", "timeout": 3600,
                   "materialize": ["--materialize"]},
    # The HEIC corpus: heic_generate.py wraps HM streams in HEIF files and reads them back with dec265 and libheif.
    "heic": {"kind": "values", "generator": "heic_generate.py", "timeout": 3600},
    # The HEIC encoder's corpus: heic_encode_generate.py builds the pinned Kvazaar and libavif's plane converter
    # (heic_encode_build.py) beside the heic corpus's references, which judge every stream.
    "heic-encode": {"kind": "values", "generator": "heic_encode_generate.py", "timeout": 7200},
    # The TIFF corpora: tiff_generate.py writes the commit matrix through tiff_reference (libtiff 4.7.1 with the
    # pinned zlib and libjpeg-turbo, built by the libtiff recipe) and decodes it and the pinned archives' files.
    "tiff": {"source": "tiff_reference.c", "build": "libtiff", "tolerance": "conformance/tiff", "kind": "decode"},
    "tiff-full": {"source": "tiff_reference.c", "build": "libtiff", "tolerance": "conformance/tiff", "kind": "decode"},
    # The JBIG2 corpora: jbig2_generate.py writes every file and reads it back with PDFium and jbig2dec, which
    # jbig2_build.py builds with jbig2enc and Leptonica, and with poppler's pdfimages. The nightly set commits only
    # source.json and cases.json: its pages state no licence, and --materialize fetches them by their pins.
    "jbig2": {"kind": "values", "generator": "jbig2_generate.py", "timeout": 3600},
    "jbig2-full": {"kind": "values", "generator": "jbig2_generate.py", "arguments": ["--full"], "timeout": 3600,
                   "materialize": ["--full", "--materialize"]},
    # The DNG corpora: raw_generate.py writes one small file per feature of the format and raw_full.py describes whole camera
    # files, each with the stages of LibRaw and Adobe's dng_validate, which raw_build.py builds. The nightly set commits only
    # source.json and cases.json: --materialize fetches the files by their pins.
    "raw-dng": {"kind": "values", "generator": "raw_generate.py", "timeout": 3600},
    "raw-dng-full": {"kind": "values", "generator": "raw_full.py", "timeout": 3600, "materialize": ["--materialize"]},
    # The makers' raw files: raw_vendor_cut.py cuts whole camera files down to a few rows, a folder of cases for each part, and
    # raw_vendor_full.py describes the whole files; raw_vendor_build.py builds their judges, LibRaw and GoPro's gpr. The
    # nightly set commits only source.json and cases.json: --materialize fetches the files by their pins.
    **{f"raw-vendor-{part}": {"kind": "values", "generator": "raw_vendor_cut.py", "arguments": [part], "timeout": 7200}
       for part in RAW_VENDOR_PARTS},
    "raw-vendor-full": {"kind": "values", "generator": "raw_vendor_full.py", "timeout": 7200,
                        "materialize": ["--materialize"], "materialize-timeout": 5400},
    # The JPEG 2000 corpora: jpeg2000_generate.py builds OpenJPEG and OpenJPH (jpeg2000_build.py) and writes the commit
    # matrix, or decodes the T.803 codestreams, which source.json pins file by file and nobody may redistribute.
    # jpeg2000-encode holds the hashes of what opj_compress writes, which the managed encoder has to give.
    "jpeg2000": {"build": "openjpeg", "tolerance": "conformance/jpeg2000", "kind": "decode"},
    "jpeg2000-t803": {"build": "openjpeg", "tolerance": "conformance/jpeg2000", "kind": "decode"},
    "jpeg2000-encode": {"kind": "values", "generator": "jpeg2000_generate.py", "arguments": ["--encode"]},
}
AVIF_BUILD_FORMATS = ("avif-encode", "avif-decode", "av1-streams", "avif-decode-full", "av1-streams-full")
VALUES_TIMEOUT_SECONDS = 1800
LFS_POINTER_PREFIX = b"version https://git-lfs.github.com/spec/v1"
CASE_TIMEOUT_SECONDS = 60
LIBJPEG_TURBO_BUILD_TIMEOUT_SECONDS = 900
LIBPNG_APNG_BUILD_TIMEOUT_SECONDS = 900
LIBNSGIF_GIFLIB_BUILD_TIMEOUT_SECONDS = 900
LIBWEBP_BUILD_TIMEOUT_SECONDS = 1800
GIFLIB_SOURCES = ("dgif_lib.c", "egif_lib.c", "gifalloc.c", "gif_err.c", "gif_hash.c", "openbsd-reallocarray.c")
BUILD_ONLY_RECIPES = ("libpng-apng", "libnsgif-giflib", "libwebp", "libwebp-optroutines", "libnsbmp", "libnsbmp-libpng",
                      "stb", "netpbm", "qoi", "libtiff")
# The simple formats' recipes: the library sources each pins in source.json, by name, and the tools each builds.
SIMPLE_RECIPES = {
    "libnsbmp": (("libnsbmp",), ("bmp_reference",)),
    "libnsbmp-libpng": (("libnsbmp",), ("ico_reference",)),
    "stb": (("stb_image.h", "stb_image_write.h"), ("tga_reference",)),
    "netpbm": (("netpbm",), ("pnm_reference", "pfmtopam")),
    "qoi": (("qoi.h",), ("qoi_reference",)),
}
SIMPLE_BUILD_TIMEOUT_SECONDS = 900
# The libtiff recipe: the library pins of the TIFF corpora, zlib's sources without its gz file functions, and the
# libtiff features left out (the codecs the portable TIFF codec refuses, and the tools).
LIBTIFF_LIBRARIES = ("libtiff", "zlib", "libjpeg-turbo")
ZLIB_SOURCES = ("adler32.c", "compress.c", "crc32.c", "deflate.c", "infback.c", "inffast.c", "inflate.c", "inftrees.c",
                "trees.c", "uncompr.c", "zutil.c")
LIBTIFF_CONFIGURE = ("--disable-shared", "--disable-lzma", "--disable-zstd", "--disable-webp", "--disable-jbig",
                     "--disable-lerc", "--disable-libdeflate", "--disable-old-jpeg", "--disable-cxx", "--disable-docs",
                     "--disable-tests", "--disable-contrib", "--disable-tools")
LIBTIFF_JPEG_CMAKE = ("-DCMAKE_BUILD_TYPE=Release", "-DWITH_SIMD=0", "-DENABLE_SHARED=0", "-DWITH_TURBOJPEG=0")
LIBTIFF_CC = ("cc", "-O2")
LIBTIFF_BUILD_TIMEOUT_SECONDS = 1800
# The metadata module's references (spec section 8), pinned in metadata_tools.json; metadata_tools builds or unpacks one.
METADATA_TOOLS = os.path.join(HERE, "metadata_tools.json")
# ExifTool decodes JPEG XL brob boxes only through this Perl module; without it a reading silently lacks their tags.
EXIFTOOL_PERL_MODULE = "IO::Uncompress::Brotli"
EXIFTOOL_PERL_SPEC = f"perl:{EXIFTOOL_PERL_MODULE}=libio-compress-brotli-perl"
METADATA_RECIPES = ("exiftool", "libheif", "libavif", "libjxl")
METADATA_BUILD_TIMEOUT_SECONDS = 1800
# The decode corpora generate_simple writes, each with the register row its pending marks name.
SIMPLE_DECODE = {"bmp": 1, "ico": 2, "tga": 3, "pnm": 4, "qoi": 5}
SIMPLE_REGISTER = "docs/dforge/registers/2026-12-07-simple-formats.md"
# The public suites generate_simple_suite writes, each with the register row its pending marks name.
SIMPLE_SUITES = {"bmp-suite": 1, "qoi-suite": 5}
SIMPLE_LISTS = os.path.join(HERE, "simple_lists.json")
# The encode corpora generate_simple_encode writes, each with the register row a pending mark names (tiff-encode's in
# the TIFF corpus's register, docs/dforge/registers/2026-11-24-m5-pdf-write-tiff.md).
SIMPLE_ENCODE = {"bmp-encode": 1, "ico-encode": 2, "tga-encode": 3, "pnm-encode": 4, "qoi-encode": 5, "tiff-encode": 3}
SIMPLE_ENCODE_HOST = os.path.join(HERE, "simple-encode-host")
SIMPLE_ENCODE_PHOTO = (64, 48)
SIMPLE_ENCODE_ICC = "sources/profile.icc"
SIMPLE_ENCODE_ALPHA_FORMATS = ("Rgba8", "Bgra8", "Rgba16", "Bgra16", "GrayAlpha8", "GrayAlpha16")
# tiff-encode's frame formats, each with the source it encodes: gray formats take the red channel, and every 16-bit
# one the 16-bit source.
TIFF_ENCODE_FRAMES = (("Gray8", "gray"), ("Gray16", "wide"), ("GrayAlpha8", "gray-alpha"), ("GrayAlpha16", "wide"),
                      ("Rgb8", "photo"), ("Rgb16", "wide"), ("Rgba8", "alpha"), ("Rgba16", "wide"), ("Bgra8", "alpha"),
                      ("Bgra16", "wide"))
TIFF_ENCODE_COMPRESSIONS = ("None", "Lzw", "Zip", "PackBits")
# libnetpbm's objects as lib/Makefile lists them (LIBOBJECTS with libsystem, then LIBOBJECTS_X).
NETPBM_LIB_SOURCES = (
    "libpm.c", "pmfileio.c", "fileio.c", "colorname.c", "libpamd.c", "libpbm1.c", "libpbm2.c", "libpbm3.c",
    "libpbmfont0.c", "libpbmfont1.c", "libpbmfont2.c", "pbmfontdata0.c", "pbmfontdata1.c", "pbmfontdata2.c",
    "libpbmfontdump.c", "libpgm1.c", "libpgm2.c", "libppm1.c", "libppm2.c", "libppmcmap.c", "libppmcolor.c",
    "libppmfuzzy.c", "libppmd.c", "ppmdfont.c", "standardppmdfont.c", "path.c", "libppmfloyd.c", "libpnm1.c",
    "libpnm2.c", "libpnm3.c", "libpam.c", "libpamread.c", "libpamwrite.c", "libpamn.c", "libpammap.c",
    "libpamcolor.c", "libsystem.c", "util/bitio.c", "util/filename.c", "util/io.c", "util/mallocvar.c",
    "util/matrix.c", "util/nsleep.c", "util/nstring.c", "util/runlength.c", "util/shhopt.c", "util/token.c",
    "util/vasprintf.c",
)
# The libwebp archive's library trees, archived into one libwebp.a, and the example and imageio sources of each tool.
LIBWEBP_LIBRARY_DIRS = ("src/dec", "src/demux", "src/dsp", "src/utils", "src/enc", "src/mux", "sharpyuv")
LIBWEBP_TOOL_SOURCES = {
    "cwebp": ("examples/cwebp.c",),
    "dwebp": ("examples/dwebp.c",),
    "img2webp": ("examples/img2webp.c",),
    "gif2webp": ("examples/gif2webp.c", "examples/gifdec.c"),
}
# libwebp's trees whose maths calls webp_maths_log.h wraps, and the optimized-routines files linked ahead of libm.
LIBWEBP_LOGGED_DIRS = ("src/enc", "src/mux", "src/utils", "src/dsp")
OPTROUTINES_SOURCES = ("exp.c", "log.c", "pow.c", "exp_data.c", "log_data.c", "pow_log_data.c", "math_err.c")
LIBWEBP_EXAMPLE_SUPPORT = ("examples/example_util.c", "imageio/imageio_util.c", "imageio/image_dec.c",
                           "imageio/image_enc.c", "imageio/jpegdec.c", "imageio/metadata.c", "imageio/pngdec.c",
                           "imageio/pnmdec.c", "imageio/tiffdec.c", "imageio/webpdec.c", "imageio/wicdec.c")
GIF_DECISION7 = os.path.join(HERE, "gif_decision7.json")
GIF_PENDING = "docs/dforge/registers/2026-12-03-gif-codec.md#1"
GIF_TICKS_PER_CS = 100_000
WEBP_TICKS_PER_MS = 10_000
WEBP_PENDING = "docs/dforge/registers/2026-12-05-webp-codec.md#1"
WEBP_SUITE_PIXEL_BOUND = 16 * 1024 * 1024
WEBP_SUITE_FETCH_SECONDS = 600
ANIMATION_IGNORED = "png.animation-ignored"
BOUND_EXCEEDED_EXIT = 3
GENERATOR_TIMEOUT_SECONDS = 1800
DECODE_PAIR = {"jpeg": "jpeg-full", "jpeg-full": "jpeg"}
DECODE_CASE_CAP = 2000
COMMIT_DERIVED = {
    "huffman": ("trunc-50", "trunc-sos-header", "trunc-after-sos", "bad-restart", "garbage-before-marker", "flip-huffman"),
    "arithmetic": ("flip-arith",),
}
DERIVED_KINDS = (
    "trunc-25", "trunc-50", "trunc-75", "trunc-sos-header", "trunc-after-sos", "bad-restart", "garbage-before-marker",
    "flip-huffman", "flip-arith",
)
HUFFMAN_SEQUENTIAL, HUFFMAN_PROGRESSIVE, ARITHMETIC_SEQUENTIAL, ARITHMETIC_PROGRESSIVE = (0xC0, 0xC1), (0xC2,), (0xC9,), (0xCA,)
STRICT_CASE_FIELDS = ("id", "input", "sha256", "outcome", "reference", "referenceSha256", "decode", "frames", "loopCount",
                      "delayTicks", "warnings", "pixelFormat", "frameSizes", "groups", "oracle", "oracleCheck",
                      "exception")
REFERENCE_FIELDS = ("library", "version", "compiler", "os", "canonical", "dotnet")
ENCODE_SIZES = ((1, 1), (7, 3), (17, 9), (33, 65))
ENCODE_PHOTO_MAX = 256
ENCODE_QUALITIES = (1, 25, 50, 75, 90, 95, 100)
ENCODE_SUBSAMPLINGS = ("4:4:4", "4:2:2", "4:2:0")
ENCODE_MODES = ("baseline", "optimized", "progressive")
ENCODE_METADATA_CASE = ("17x9", 75, "4:2:0", "baseline")
ENCODE_METADATA_KINDS = ("exif", "xmp", "icc", "iptc")
ENCODE_ICC_SIZE = 70_000
ENCODE_CASE_CAPS = {"png-encode": 600, "gif-encode": 400, "webp-encode": 600, "bmp-encode": 300, "ico-encode": 300,
                    "tga-encode": 300, "pnm-encode": 300, "qoi-encode": 300, "tiff-encode": 300}
PNG_ENCODE_FORMATS = ("Gray8", "Gray16", "GrayAlpha8", "GrayAlpha16", "Rgb8", "Rgb16", "Rgba8", "Rgba16", "Bgra8", "Bgra16")
# The legal (colour type, depths) of spec section 5, in its tie order.
PNG_LEGAL = (("Gray", (1, 2, 4, 8, 16)), ("Palette", (1, 2, 4, 8)), ("Rgb", (8, 16)), ("GrayAlpha", (8, 16)),
             ("Rgba", (8, 16)))
PNG_COLOR_TYPES = {0: "Gray", 2: "Rgb", 3: "Palette", 4: "GrayAlpha", 6: "Rgba"}
PNG_ENCODE_PHOTO = (64, 48)
PNG_ENCODE_DELAYS_MS = (40, 1500, 70_000)
PNG_ENCODE_LOOP_COUNT = 3
PNG_ENCODE_ORIENTATION = 6
PNG_ENCODE_HOST = os.path.join(HERE, "png-encode-host")
# Written into the work directory at build time: the repository keeps the host's source only, adding no project file.
PNG_ENCODE_HOST_PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <AssemblyName>png-encode-host</AssemblyName>
    <RootNamespace>PngEncodeHost</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <NoWarn>$(NoWarn);DRDATA001</NoWarn>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="{source}" />
    <ProjectReference Include="{testing}" />
  </ItemGroup>
</Project>
"""
PNG_ENCODE_HOST_BUILD_TIMEOUT_SECONDS = 900
GIF_ENCODE_HOST = os.path.join(HERE, "gif-encode-host")
GIF_ENCODE_DEFAULTS = {"quantizer": "mediancut", "dither": "none", "maxColors": 256, "loopCount": 0, "palette": "local"}
GIF_ENCODE_QUANTIZERS = ("mediancut", "wu")
GIF_ENCODE_DITHERS = ("none", "floydsteinberg", "ordered")
GIF_ENCODE_MAX_COLORS = (2, 16, 256)
GIF_ENCODE_ANIMATIONS = {"anim-sprite": {}, "anim-exact-max": {"maxColors": 16}, "anim-clearing-opaque": {},
                         "anim-clearing-256": {}}
# Cases whose decode equals the thresholded source although the colour count rule below says otherwise: the changed
# region holds exactly MaxColors colours, so its unchanged pixels are drawn instead of skipped (spec section 5).
GIF_ENCODE_EXACT = ("anim-exact-max-",)
WEBP_ENCODE_HOST = os.path.join(HERE, "webp-encode-host")
WEBP_ENCODE_DEFAULTS = {"lossless": False, "quality": 75, "effort": 4, "exact": False, "loopCount": 0,
                        "maxKeyframeDistance": 0}
WEBP_ENCODE_QUALITIES = (0, 25, 50, 75, 90, 100)
WEBP_ENCODE_EFFORTS = tuple(range(7))
WEBP_ENCODE_KEYFRAMES = (0, 1, 3)
WEBP_ENCODE_ANIMATIONS = ("sprite", "pan", "clear", "identical", "allsame", "cropped-first")
WEBP_ENCODE_PENDING = "webp-codec#2: Task {}"
WEBP_ENCODE_ORIENTATION = 6
# Odd, so the ICCP chunk carries a pad byte.
WEBP_ENCODE_ICC_SIZE = 1001
# The SIMD-on build of the check of spec section 8, as CMake's WEBP_ENABLE_SIMD=ON makes it: config.h declares every
# x86 instruction set, and only the files holding its intrinsics are compiled for it; run-time dispatch stays on.
WEBP_SIMD_ON_CONFIG = "#define WEBP_HAVE_SSE2 1\n#define WEBP_HAVE_SSE41 1\n#define WEBP_HAVE_AVX2 1\n"
WEBP_SIMD_ON_FILE_FLAGS = (("_sse41.c", "-msse4.1"), ("_avx2.c", "-mavx2"))


class GenerateError(Exception):
    pass


class FetchError(GenerateError):
    pass


def main(argv):
    parser = argparse.ArgumentParser(prog="generate.py")
    parser.add_argument("format")
    parser.add_argument("out_dir", nargs="?")
    parser.add_argument("--tools", action="store_true")
    parser.add_argument("--inputs", action="store_true")
    parser.add_argument("--verify", nargs=2, metavar=("GENERATED", "COMMITTED"))
    parser.add_argument("--materialize", metavar="DIR")
    parser.add_argument("--out", dest="out_option")
    parser.add_argument("--carry-from")
    parser.add_argument("--root", default=DEFAULT_ROOT)
    parser.add_argument("--reference-tool")
    parser.add_argument("--generator-tool")
    parser.add_argument("--apngdis-tool")
    parser.add_argument("--encoder-tool")
    parser.add_argument("--check-tool")
    parser.add_argument("--build-only", action="store_true")
    try:
        args = parser.parse_args(argv)
    except SystemExit as stop:
        return stop.code if isinstance(stop.code, int) else 2

    modes = sum([args.tools, args.inputs, args.verify is not None, args.materialize is not None,
                 args.out_dir is not None, args.out_option is not None, args.build_only])
    if modes != 1 or args.format not in FORMATS:
        parser.print_usage(sys.stderr)
        print(f"generate.py: give exactly one of --tools, --inputs, --verify, --materialize, --build-only or <out-dir> for "
              f"one of {sorted(FORMATS)}", file=sys.stderr)
        return 2
    spec = FORMATS[args.format]
    out_dir = args.out_dir if args.out_dir is not None else args.out_option
    values = spec.get("kind") == "values"
    if values and args.materialize and "materialize" in spec:
        try:
            print(run([sys.executable, os.path.join(HERE, spec["generator"]), *spec["materialize"], args.materialize],
                      timeout=spec.get("materialize-timeout", VALUES_TIMEOUT_SECONDS)).stdout, end="")
        except GenerateError as error:
            print(f"::error::{error}", file=sys.stderr)
            return 1
        return 0
    if values and args.materialize:
        print(f"generate.py: --materialize copies a generated suite; {args.format} is a values corpus, committed whole",
              file=sys.stderr)
        return 2
    if args.tools:
        if values:
            # metadata's generator runs the pinned ExifTool, a Perl script.
            metadata = f" perl {EXIFTOOL_PERL_SPEC}" if args.format.startswith("metadata") else ""
            # avif_build.py builds libaom (Perl, make) and its own cmake, meson and ninja.
            avif = " perl make" if args.format in AVIF_BUILD_FORMATS else ""
            # heic_encode_build.py builds libavif with them too.
            avif = " perl" if args.format == "heic-encode" else avif
            # fonts_generate.py builds FreeType (configure, make) and woff2 (C++).
            fonts = " c++ make" if args.format == "fonts" else ""
            # hevc_build.py builds HM (make, C++, patch) and libheif, libde265 and x265 with the pinned cmake.
            hevc = " c++ make patch" if args.format in ("hevc", "hevc-jctvc", "heic", "heic-encode") else ""
            # jbig2_build.py builds jbig2dec, jbig2enc (C++) and Leptonica (the pinned cmake, make).
            jbig2 = " c++ make pdfimages=poppler-utils" if args.format.startswith("jbig2") else ""
            # raw_build.py builds LibRaw and Adobe's DNG SDK (C++, the pinned cmake and make), raw_vendor_build.py LibRaw and gpr.
            raw = " c++ make" if args.format.startswith(("raw-dng", "raw-vendor")) else ""
            # jpeg2000_build.py compiles OpenJPH, which is C++.
            jpeg2000 = " c++" if args.format == "jpeg2000-encode" else ""
            # jxl_encode_build.py builds libjxl (make, C++, patch) with the pinned cmake.
            jxl = " c++ make patch" if args.format == "jpeg-xl-encode" else ""
            print("cc=gcc python3 curl git-lfs" + metadata + avif + fonts + hevc + jbig2 + raw + jpeg2000 + jxl)
        elif spec.get("build") == "libpng-apng":
            print("cc=gcc c++ python3 curl git-lfs patch")
        elif "pkg_config" not in spec and spec.get("build") in (
                "libnsgif-giflib", "libwebp", "libwebp-optroutines", "libnsbmp", "stb", "netpbm", "qoi"):
            print("cc=gcc python3 curl git-lfs")
        elif spec.get("build") == "libjpeg-turbo":
            print("cc=gcc cmake python3 curl git-lfs")
        elif spec.get("build") == "libtiff":
            print("cc=gcc cmake make python3 curl git-lfs")
        elif spec.get("build") == "openjpeg":
            print("cc=gcc c++ python3 curl git-lfs")
        else:
            print(f"cc=gcc pkg-config=pkg-config pkg:{spec['pkg_config']}={spec['apt']} python3 curl git-lfs")
        return 0
    if args.inputs:
        paths = []
        if values:
            corpus = os.path.relpath(os.path.join(DEFAULT_ROOT, args.format), REPO_ROOT).replace(os.sep, "/")
            paths = [f"{corpus}/cases/**", f"{corpus}/references/**"]
            # The rewrite corpus edits the read corpus's files and its own derived sources.
            if args.format == "serving":
                paths = [f"{corpus}/sources/**", f"{corpus}/references/**"] + run(
                    [sys.executable, os.path.join(HERE, "serving_generate.py"), "--inputs"]).stdout.split()
            if args.format == "avif-encode":
                paths = [f"{corpus}/sources/**", f"{corpus}/references/**"] + run(
                    [sys.executable, os.path.join(HERE, "avif_generate.py"), "--inputs"]).stdout.split()
            if args.format == "hevc":
                paths = [f"{corpus}/cases/**"] + run(
                    [sys.executable, os.path.join(HERE, "hevc_generate.py"), "--inputs"]).stdout.split()
            if args.format == "heic":
                paths = [f"{corpus}/cases/**", f"{corpus}/references/**"] + run(
                    [sys.executable, os.path.join(HERE, "heic_generate.py"), "--inputs"]).stdout.split()
            if args.format == "heic-encode":
                paths = [f"{corpus}/references/**"] + run(
                    [sys.executable, os.path.join(HERE, "heic_encode_generate.py"), "--inputs"]).stdout.split()
            # Its streams come from the pinned zips: the generator reads no committed file.
            if args.format == "hevc-jctvc":
                paths = []
            # Its pages come from the pinned archives.
            if args.format == "jbig2-full":
                paths = []
            # Its sources are made from seeds.
            if args.format == "jpeg2000-encode":
                paths = []
            # The suite's files are fetched by their pins; the commit set recompresses conformance/jpeg's JPEGs.
            if args.format == "jpeg-xl-full":
                paths = []
            # Its files are fetched by their pins; the commit set takes its lossy JPEG segments from the JPEG and TIFF
            # corpora.
            if args.format == "raw-dng-full":
                paths = []
            # The cuts come from whole files, which are fetched by their pins too.
            if args.format.startswith("raw-vendor"):
                paths = []
            if args.format == "raw-dng":
                paths = [f"{corpus}/cases/**", f"{corpus}/references/**"] + run(
                    [sys.executable, os.path.join(HERE, "raw_generate.py"), "--inputs"]).stdout.split()
            # Its fonts come from the pinned HarfBuzz archive.
            if args.format == "shaping-nightly":
                paths = []
            if args.format == "jpeg-xl":
                paths = [f"{corpus}/cases/**"] + run(
                    [sys.executable, os.path.join(HERE, "jxl_generate.py"), "--inputs"]).stdout.split()
            if args.format == "jpeg-xl-encode":
                paths += run([sys.executable, os.path.join(HERE, "jxl_encode_generate.py"), "--inputs"]).stdout.split()
            if args.format in AVIF_BUILD_FORMATS[1:]:
                paths = [f"{corpus}/cases/**"] + run(
                    [sys.executable, os.path.join(HERE, "avif_decode_generate.py"), "--inputs", args.format]).stdout.split()
            if args.format == "metadata-rewrite":
                read = os.path.relpath(os.path.join(DEFAULT_ROOT, "metadata"), REPO_ROOT).replace(os.sep, "/")
                paths += [f"{corpus}/sources/**", f"{read}/cases/**"]
        # Only bmp's generator reads another corpus: its nested PNG and JPEG payloads.
        if args.format == "bmp":
            paths = run([sys.executable, os.path.join(HERE, "bmp_generate.py"), "--inputs"]).stdout.split()
        print(",".join(paths))
        return 0
    if args.build_only and spec.get("build") not in BUILD_ONLY_RECIPES:
        print(f"generate.py: --build-only builds the {', '.join(BUILD_ONLY_RECIPES[:-1])} or {BUILD_ONLY_RECIPES[-1]} "
              f"recipe; {args.format} does not use it", file=sys.stderr)
        return 2
    try:
        if args.build_only:
            with open(os.path.join(args.root, args.format, "source.json"), encoding="utf-8") as f:
                source = json.load(f)
            if spec["build"] == "libwebp":
                for name, path in build_libwebp(libwebp_pin(source, args.root)).items():
                    print(f"{name}={path}")
                return 0
            if spec["build"] == "libwebp-optroutines":
                print(f"webp_encode_reference={build_libwebp_optroutines(source)}")
                print(f"webp_encode_reference_simd={build_libwebp_optroutines(source, simd_on=True)}")
                return 0
            if spec["build"] in SIMPLE_RECIPES:
                for name, path in build_simple_reference(spec["build"], reference_pin(source, args.root)).items():
                    print(f"{name}={path}")
                return 0
            if spec["build"] == "libtiff":
                print(f"tiff_reference={build_libtiff(reference_pin(source, args.root))}")
                return 0
            if spec["build"] == "libnsgif-giflib":
                reference, check = build_libnsgif_giflib(source)
                print(f"gif_reference={reference}")
                print(f"gif_check={check}")
                return 0
            reference, apngdis = build_libpng_apng(source)
            print(f"apng_reference={reference}")
            print(f"apngdis={apngdis}")
            return 0
        if args.verify and values:
            test_written = spec.get("test_written", ())
            for prefix in test_written:
                print(f"not compared: {prefix} (written by the corpus's tests, which check it)")
            problems = verify_values(args.format, args.verify[1], args.verify[0], test_written)
            for line in problems:
                print(line)
            return 1 if problems else 0
        if args.verify:
            status = verify(*args.verify)
            if args.format == "webp-encode" and status == 0:
                status = verify_webp_encode(args.verify[1], args.root, args.reference_tool, args.encoder_tool)
            if args.format in SIMPLE_ENCODE and status == 0:
                status = verify_simple_encode(args.format, spec, args.verify[1], args.root, args.reference_tool,
                                              args.encoder_tool)
            return status
        if args.materialize:
            materialize(args.format, spec, args.materialize, args.root, args.reference_tool, args.generator_tool,
                        args.check_tool)
            return 0
        if values:
            generate_values(spec, out_dir)
            return 0
        generate(args.format, spec, out_dir, args.carry_from, args.root, args.reference_tool, args.generator_tool,
                 args.apngdis_tool, args.encoder_tool, args.check_tool)
        return 0
    except (GenerateError, OSError, ValueError, KeyError) as error:
        message = str(error)
        print(message if message.startswith("::error::") else f"::error::{message}", file=sys.stderr)
        return 1


def values_command(spec, out_dir):
    return [sys.executable, os.path.join(HERE, spec["generator"]), *spec.get("arguments", ()), "--out", out_dir]


def generate_values(spec, out_dir):
    """Runs a values corpus's own generator, which writes every file of the corpus into out_dir."""
    out_dir = os.path.abspath(out_dir)
    if os.path.lexists(out_dir):
        raise GenerateError(f"out-dir exists: {out_dir}")
    run(values_command(spec, out_dir), timeout=spec.get("timeout", VALUES_TIMEOUT_SECONDS))


def unpacked(name, data):
    """What the bytes of a corpus file say: those a .gz file packs, since zlib versions pack them differently."""
    return gzip.decompress(data) if name.endswith(".gz") else data


def same_content(name, a, b):
    try:
        return a == b or unpacked(name, a) == unpacked(name, b)
    except (OSError, EOFError, zlib.error):
        return False


def verify_values(name, committed, generated, test_written=()):
    """The problems of a values corpus's regeneration: every file of either directory that the other lacks or holds
    with other content (same_content), by its path in the corpus, except under the prefixes a test writes."""
    problems = []
    a, b = ({rel: digest for rel, digest in list_files(root, "").items() if not rel.startswith(tuple(test_written))}
            for root in (committed, generated))
    for rel in sorted(a.keys() | b.keys()):
        if rel not in b:
            problems.append(f"missing: {rel}")
        elif rel not in a:
            problems.append(f"extra: {rel}")
        elif a[rel] != b[rel]:
            path = os.path.join(committed, *rel.split("/"))
            if rel.endswith(".gz"):
                with open(path, "rb") as f, open(os.path.join(generated, *rel.split("/")), "rb") as g:
                    if same_content(rel, f.read(), g.read()):
                        continue
            with open(path, "rb") as f:
                pointer = f.read(len(LFS_POINTER_PREFIX)) == LFS_POINTER_PREFIX
            problems.append(f"differs: {rel}" + (
                f" (the committed file is a Git LFS pointer: fetch conformance/{name} first)" if pointer else ""))
    return problems


def generate(name, spec, out_dir, carry_from, root, reference_tool, generator_tool=None, apngdis_tool=None,
             encoder_tool=None, check_tool=None):
    out_dir = os.path.abspath(out_dir)
    encode = spec.get("kind") == "encode"
    # A simple-formats corpus or suite may be regenerated in its own directory, beside its source.json.
    in_place = ((name in SIMPLE_DECODE or name in SIMPLE_SUITES or name in SIMPLE_ENCODE) and os.path.isdir(out_dir)
                and os.path.samefile(out_dir, os.path.join(root, name)))
    if os.path.lexists(out_dir) and not in_place:
        raise GenerateError(f"out-dir exists: {out_dir}")
    with open(os.path.join(root, name, "source.json"), encoding="utf-8") as f:
        source = json.load(f)
    if in_place and not carry_from and os.path.isfile(os.path.join(out_dir, "encode.json" if encode else "manifest.json")):
        carry_from = out_dir
    carried = load_manifest(carry_from) if carry_from and not encode else None

    parent = os.path.dirname(out_dir)
    os.makedirs(parent, exist_ok=True)
    build = tempfile.mkdtemp(dir=parent, prefix=".generate-")
    try:
        tree = os.path.join(build, "tree")
        work = os.path.join(build, "work")
        for directory in (os.path.join(tree, "cases"), os.path.join(tree, "references"), work):
            os.makedirs(directory)
        if encode and spec.get("build") == "libnsgif-giflib":
            generate_gif_encode(name, source, tree, work, root, reference_tool, encoder_tool, check_tool,
                                generator_tool)
            os.replace(tree, out_dir)
            return
        if encode and spec.get("build") == "libwebp-optroutines":
            generate_webp_encode(name, source, tree, work, root, reference_tool, encoder_tool, check_tool, carry_from)
            os.replace(tree, out_dir)
            return
        if encode and spec.get("build") == "libpng-apng":
            generate_png_encode(name, source, tree, work, root, reference_tool, encoder_tool)
            os.replace(tree, out_dir)
            return
        if name in SIMPLE_ENCODE:
            generate_simple_encode(name, spec, source, tree, work, root, reference_tool, encoder_tool, carry_from)
            for item in ("sources", "encode.json") if in_place else ():
                target = os.path.join(out_dir, item)
                if os.path.isdir(target):
                    shutil.rmtree(target)
                os.replace(os.path.join(tree, item), target)
            if not in_place:
                os.replace(tree, out_dir)
            return
        if encode:
            generate_encode(name, spec, source, tree, work, root, reference_tool)
            os.replace(tree, out_dir)
            return
        if spec.get("build") == "libpng-apng":
            generate_apng(name, spec, source, tree, work, root, reference_tool, generator_tool, apngdis_tool)
            os.replace(tree, out_dir)
            return
        if spec.get("build") == "libnsgif-giflib":
            generate_gif(name, spec, source, tree, work, root, reference_tool, generator_tool, check_tool)
            os.replace(tree, out_dir)
            return
        if name in SIMPLE_DECODE or name in SIMPLE_SUITES:
            if name in SIMPLE_SUITES:
                generate_simple_suite(name, spec, source, tree, work, root, reference_tool, check_tool, carried)
            else:
                generate_simple(name, spec, source, tree, work, root, reference_tool, carried)
            for item in ("cases", "references", "manifest.json") if in_place else ():
                target = os.path.join(out_dir, item)
                if os.path.isdir(target):
                    shutil.rmtree(target)
                os.replace(os.path.join(tree, item), target)
            if not in_place:
                os.replace(tree, out_dir)
            return
        if spec.get("build") == "libtiff":
            generate_tiff(name, spec, source, tree, work, root, reference_tool, carried)
            os.replace(tree, out_dir)
            return
        if spec.get("build") == "openjpeg":
            generate_jpeg2000(name, spec, source, tree, work, root, carried)
            os.replace(tree, out_dir)
            return
        if spec.get("suite") == "libwebp-test-data":
            generate_webp_suite(name, spec, source, tree, work, root, reference_tool, check_tool)
            os.replace(tree, out_dir)
            return
        if spec.get("build") == "libwebp" and "suite" not in spec:
            generate_webp(name, spec, source, tree, work, root, reference_tool, generator_tool)
            os.replace(tree, out_dir)
            return

        inputs, scales = gather_inputs(source, carry_from, carried, work, generator_tool)
        tool = reference_tool or compile_tool(spec, source, work)
        version = run([tool, "--version"]).stdout.strip()
        compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
        pending = {c["id"]: c["pending"] for c in (carried or {}).get("cases", []) if c.get("pending")}
        excluded = {entry["id"] for entry in source.get("excluded", [])}
        hash_references = "sources" in source

        cases = []
        visits = None
        for case_id in sorted(inputs):
            if case_id in excluded:
                continue
            # A corrupted copy can decode to coefficients the managed IDCT is not exact for; it is left out, not fixed.
            derived = case_id.endswith(tuple(f"-{kind}" for kind in DERIVED_KINDS))
            case = reference_case(tool, case_id, inputs[case_id], tree, pending.get(case_id), hash_references,
                                  drop_over_bound=derived)
            if case is None:
                print(f"::notice::{case_id} exceeds bound B; the derived copy is not written")
                continue
            cases.append(case)
            if case["outcome"] != "decode":
                continue
            if spec.get("build") == "libjpeg-turbo":
                ratio = scan_visits(inputs[case_id])
                if ratio is not None and (visits is None or ratio > visits[0]):
                    visits = (ratio, case_id)
            cases.extend(scale_cases(tool, case_id, inputs[case_id], tree, scales.get(case_id), pending, hash_references))
        cases.sort(key=lambda c: c["id"])
        if visits is not None:
            print(f"::notice::max visits per block {visits[0]:g} ({visits[1]})")
        check_caps(name, source, tree, len(cases), root)

        manifest = {
            "schemaVersion": 1,
            "format": name,
            "toleranceId": spec.get("tolerance", f"conformance/{name}"),
            "reference": {
                "library": spec.get("pkg_config") or spec["build"],
                "version": version,
                "compiler": compiler,
                "os": os_name(),
                "canonical": "rgba16",
            },
            "cases": cases,
        }
        with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
            f.write(json.dumps(manifest, indent=2) + "\n")
        os.replace(tree, out_dir)
    finally:
        shutil.rmtree(build, ignore_errors=True)


def corpus_cache():
    return os.environ.get("DARKRAISE_CORPUS_CACHE") or os.path.join(
        os.path.expanduser("~"), ".cache", "darkraise-framework-corpus")


def materialize(name, spec, target, root, reference_tool, generator_tool=None, check_tool=None):
    """Copies a generated corpus's cases and references into target from the cache entry keyed by its committed
    manifest's sha256, generating the entry with the format's recipe first when it is absent. Every file is checked
    against the committed manifest before anything is copied."""
    manifest_path = os.path.join(root, name, "manifest.json")
    entry = os.path.join(corpus_cache(), name, file_sha256(manifest_path))
    if not os.path.isdir(entry):
        os.makedirs(os.path.dirname(entry), exist_ok=True)
        staging = tempfile.mkdtemp(dir=os.path.dirname(entry), prefix=".materialize-")
        try:
            tree = os.path.join(staging, "tree")
            generate(name, spec, tree, None, root, reference_tool, generator_tool, check_tool=check_tool)
            os.replace(tree, entry)
        finally:
            shutil.rmtree(staging, ignore_errors=True)

    with open(manifest_path, encoding="utf-8") as f:
        cases = json.load(f).get("cases", [])
    files = {}
    for case in cases:
        frames = case.get("frames") or []
        hashes = case.get("frameSha256") or []
        if frames and len(hashes) != len(frames):
            raise GenerateError(
                f"::error::case {case.get('id')} has frame references, which carry no hash to materialize them by; "
                "store a multi-frame corpus in LFS")
        for rel, digest in ((case.get("input"), case.get("sha256")), (case.get("reference"), case.get("referenceSha256")),
                            *zip(frames, hashes)):
            if rel and digest and rel not in files:
                files[rel] = digest
    for rel, digest in sorted(files.items()):
        path = os.path.join(entry, rel)
        if not os.path.isfile(path):
            raise GenerateError(f"::error::{rel} is missing from the corpus cache {entry}")
        actual = file_sha256(path)
        if actual != digest:
            raise GenerateError(f"::error::{rel} has sha256 {actual}, the manifest says {digest}")
    for rel in sorted(files):
        destination = os.path.join(target, rel)
        os.makedirs(os.path.dirname(destination), exist_ok=True)
        shutil.copyfile(os.path.join(entry, rel), destination)
    print(f"::notice::materialized {len(files)} files of {name} into {target}")


def gather_inputs(source, carry_from, carried, work, generator_tool=None):
    """Returns ({case id: path}, {case id: [scale]}) from the pinned archives and the generator, or from the committed
    cases when one cannot be fetched."""
    try:
        return archive_inputs(source, work, generator_tool)
    except FetchError as error:
        if not carried or not carried.get("cases"):
            raise
        print(f"::notice::archive unavailable ({error}); using the committed cases in {carry_from}")
        inputs, by_input, scales = {}, {}, {}
        for case in carried["cases"]:
            if "decode" in case:
                continue
            path = os.path.join(carry_from, case["input"])
            with open(path, "rb") as f:
                digest = hashlib.sha256(f.read()).hexdigest()
            if digest != case["sha256"]:
                raise GenerateError(f"committed case {case['id']} has sha256 {digest}, its manifest says {case['sha256']}")
            inputs[case["id"]] = path
            by_input[case["input"]] = case["id"]
        for case in carried["cases"]:
            if "decode" in case and case["input"] in by_input:
                scales.setdefault(by_input[case["input"]], []).append(case["decode"]["scale"])
        return inputs, scales


def archive_inputs(source, work, generator_tool=None):
    extracted = os.path.join(work, "inputs")
    os.makedirs(extracted)
    inputs, scales = {}, {}
    if "sources" not in source:
        extract_members(fetch(source), source["member"], extracted, inputs)
        return inputs, scales
    generators = []
    for entry in source["sources"]:
        if entry["kind"] in ("library", "patch"):
            continue
        if entry["kind"] == "generator":
            generators.append(entry)
            continue
        if entry["kind"] != "archive":
            raise GenerateError(f"source {entry['name']} has kind {entry['kind']}, which generate.py does not read")
        added = extract_members(fetch(entry), entry.get("member", "*"), extracted, inputs)
        add_scales(entry, added, scales)
    if generators:
        generated = generator_inputs(source, generators, work, generator_tool)
        for entry in generators:
            add_scales(entry, [case_id for case_id in generated if case_id.startswith(entry["name"] + "-")], scales)
        generated.update(derive_copies(generated, source.get("set"), work))
        for case_id, path in generated.items():
            if case_id in inputs:
                raise GenerateError(f"the generator and an archive both hold {case_id}")
            inputs[case_id] = path
    return inputs, scales


def add_scales(entry, case_ids, scales):
    """Gives each case the entry's scales, limited to its scaleIds when it lists them."""
    if not entry.get("scales"):
        return
    allowed = entry.get("scaleIds")
    for case_id in case_ids:
        if allowed is None or case_id in allowed:
            scales[case_id] = list(entry["scales"])


def generator_inputs(source, entries, work, tool):
    """Runs the matrix generator over the entries' images (one per entry, named by it); returns {case id: path}."""
    images = os.path.join(work, "generator-sources")
    os.makedirs(images)
    for entry in entries:
        generator_image(entry, work, os.path.join(images, f"{entry['name']}.pam"))
    if tool is None:
        tool = os.path.join(work, "jpeg_generate")
        include, library = build_libjpeg_turbo(source, work)
        run(["cc", "-O2", "-o", tool, os.path.join(HERE, "jpeg_generate.c"), *include, library, "-lm"])
    out = os.path.join(work, "generated")
    os.makedirs(out)
    run([tool, "--set", source.get("set", ""), images, out], timeout=GENERATOR_TIMEOUT_SECONDS)
    return {os.path.splitext(name)[0]: os.path.join(out, name) for name in sorted(os.listdir(out)) if name.endswith(".jpg")}


def generator_image(entry, work, out):
    """Fetches a generator source and writes its image (the archive member its glob names, if any) to out as PAM."""
    path = fetch(entry)
    if entry.get("member"):
        members = {}
        extracted = os.path.join(work, "generator-members", entry["name"])
        os.makedirs(extracted)
        extract_members(path, entry["member"], extracted, members)
        if len(members) != 1:
            raise GenerateError(f"generator source {entry['name']}: {entry['member']} matches {len(members)} members")
        path = next(iter(members.values()))
    write_pam(path, out)


def generate_apng(name, spec, source, tree, work, root, reference_tool, generator_tool, apngdis_tool):
    """Writes the APNG corpus into tree: the generator's files in cases/, the reference's frames in references/ and
    manifest.json. Each animated case is cross-checked against apngdis; an excluded case is not, and stays."""
    generated = os.path.join(work, "generated")
    command = [generator_tool] if generator_tool else [sys.executable, os.path.join(HERE, "apng_generate.py")]
    run(command + ["--out", generated], timeout=GENERATOR_TIMEOUT_SECONDS)
    with open(os.path.join(generated, "cases.json"), encoding="utf-8") as f:
        entries = sorted(json.load(f), key=lambda e: e["id"])
    if reference_tool and apngdis_tool:
        tool, apngdis = reference_tool, apngdis_tool
    else:
        built = build_libpng_apng(source)
        tool, apngdis = reference_tool or built[0], apngdis_tool or built[1]
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    excluded = {entry["id"]: entry.get("reason", "") for entry in source.get("excluded", [])}

    cases = []
    for entry in entries:
        case_id = entry["id"]
        if entry["expect"] == "seed":
            continue
        input_path = os.path.join(generated, f"{case_id}.png")
        case = apng_case(tool, case_id, input_path, tree)
        got = "animated" if "frames" in case else "fallback" if case.get("warnings") else case["outcome"]
        if got != entry["expect"]:
            raise GenerateError(f"::error::{case_id}: the reference gives {got}; the generator expects {entry['expect']}")
        if got == "animated" and entry.get("crossCheck", True):
            if case_id in excluded:
                print(f"::notice::{case_id} excluded: {excluded[case_id]}")
            else:
                cross_check(tool, apngdis, case, input_path, tree, work)
        cases.append(case)
    check_caps(name, source, tree, len(cases), root)
    manifest = {
        "schemaVersion": 1,
        "format": name,
        "toleranceId": spec["tolerance"],
        "reference": {"library": spec["build"], "version": version, "compiler": compiler, "os": os_name(),
                      "canonical": "rgba16"},
        "cases": cases,
    }
    with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")


def cross_check(tool, apngdis, case, input_path, tree, work):
    """Fails unless apngdis's frames, read back through the reference's still decode, equal the reference's frames in
    the high byte of every sample (apngdis keeps 8 bits per sample, by the high byte)."""
    case_id = case["id"]
    out = os.path.join(work, "apngdis", case_id)
    os.makedirs(out)
    copy = os.path.join(out, "in.png")
    shutil.copyfile(input_path, copy)
    # apngdis writes <its input's directory>/<name><n>.png and reads a name starting with / as an option.
    try:
        result = subprocess.run([apngdis, copy, "f"], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::{case_id}: apngdis timed out after {CASE_TIMEOUT_SECONDS} s")
    frames = sorted(n for n in os.listdir(out) if n.startswith("f") and n.endswith(".png"))
    # With IDAT outside the animation apngdis also writes the default image, numbered 0, first.
    if len(frames) == len(case["frames"]) + 1:
        frames = frames[1:]
    if result.returncode != 0 or len(frames) != len(case["frames"]):
        detail = (result.stderr.strip() or result.stdout.strip())[-300:]
        raise GenerateError(f"::error::{case_id}: apngdis exited {result.returncode} with {len(frames)} frames for "
                            f"{len(case['frames'])}: {detail}")
    for index, (frame, rel) in enumerate(zip(frames, case["frames"])):
        prefix = os.path.join(out, f"still-{index}")
        run([tool, "--still", os.path.join(out, frame), prefix])
        expected, actual = pam_pixels(os.path.join(tree, rel)), pam_pixels(prefix + "-0.pam")
        width = pam_size(os.path.join(tree, rel))[0]
        if len(expected) != len(actual):
            raise GenerateError(f"::error::{case_id} frame {index} has {len(actual)} sample bytes from apngdis, "
                                f"{len(expected)} from the reference")
        for at in range(0, len(expected), 2):
            if expected[at] != actual[at]:
                pixel = at // 8
                raise GenerateError(f"::error::{case_id} frame {index} differs from apngdis at "
                                    f"({pixel % width}, {pixel // width})")


def generate_gif(name, spec, source, tree, work, root, reference_tool, generator_tool, check_tool):
    """Writes the GIF corpus into tree: the generator's files in cases/, libnsgif's composited frames in references/
    and manifest.json. A case listed in excluded is left out. libnsgif must agree with the generator's truth on the
    outcome, the frame count, the loop field and the delays (read by row (k) of the Decision 7 record); each decoded
    case is cross-checked against giflib's raw indices where giflib reads it."""
    generated = os.path.join(work, "generated")
    command = [generator_tool] if generator_tool else [sys.executable, os.path.join(HERE, "gif_generate.py")]
    run(command + ["--out", generated], timeout=GENERATOR_TIMEOUT_SECONDS)
    with open(os.path.join(generated, "cases.json"), encoding="utf-8") as f:
        entries = sorted(json.load(f), key=lambda e: e["id"])
    if reference_tool and check_tool:
        tool, check = reference_tool, check_tool
    else:
        built = build_libnsgif_giflib(source)
        tool, check = reference_tool or built[0], check_tool or built[1]
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    with open(GIF_DECISION7, encoding="utf-8") as f:
        fields = json.load(f)["k"]
    excluded = {entry["id"]: entry.get("reason", "") for entry in source.get("excluded", [])}

    cases = []
    for entry in entries:
        case_id = entry["id"]
        if case_id in excluded:
            print(f"::notice::{case_id} excluded: {excluded[case_id]}")
            continue
        input_path = os.path.join(generated, f"{case_id}.gif")
        case = gif_case(tool, entry, input_path, tree, fields)
        if case["outcome"] == "decode":
            gif_cross_check(check, case, input_path, tree, work)
        cases.append(case)
    try:
        check_caps(name, source, tree, len(cases), root)
    except GenerateError as error:
        raise GenerateError(f"::error::conformance/{name}: {str(error).removeprefix('::error::')}") from error
    manifest = {
        "schemaVersion": 1,
        "format": name,
        "toleranceId": spec["tolerance"],
        "reference": {"library": spec["build"], "version": version, "compiler": compiler, "os": os_name(),
                      "canonical": "rgba16"},
        "cases": cases,
    }
    with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")


def generate_simple(name, spec, source, tree, work, root, reference_tool, carried):
    """Writes a simple-formats decode corpus into tree: <name>_generate.py's files in cases/, the pixels in
    references/ and manifest.json. The reference must decode every case to the generator's pixels (expected/) and
    refuse every case the generator expects refused; a case where it does not is listed in source.json, under
    generatorOracle when it stays in the manifest on the generator's answer (an undamaged case the reference
    refuses, or one an owner ruling decides against the reference) and under excluded when it is left out (a damaged
    case the reference decodes to other pixels than the recovery rule). A PFM case's pixels are raw float rows
    (<id>.f32), which pfmtopam, built beside pnm_reference, checks. A case carried from a committed manifest keeps
    that manifest's pending mark or lack of one; a new case is marked pending."""
    generated = os.path.join(work, "generated")
    run([sys.executable, os.path.join(HERE, f"{name}_generate.py"), "--out", generated],
        timeout=GENERATOR_TIMEOUT_SECONDS)
    with open(os.path.join(generated, "cases.json"), encoding="utf-8") as f:
        entries = sorted(json.load(f), key=lambda e: e["id"])
    tool = reference_tool or build_simple_reference(spec["build"], source)[os.path.splitext(spec["source"])[0]]
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    excluded = {entry["id"]: entry for entry in source.get("excluded", [])}
    oracle = {entry["id"]: entry for entry in source.get("generatorOracle", [])}
    carried_marks = None if carried is None else {case["id"]: case.get("pending") for case in carried["cases"]}
    mark = f"{SIMPLE_REGISTER}#{SIMPLE_DECODE[name]}"
    ids = {entry["id"] for entry in entries}
    problems = [f"source.json {key} lists {case_id}, which the generator does not write"
                for key, listed in (("excluded", excluded), ("generatorOracle", oracle)) for case_id in listed
                if case_id not in ids]
    problems += [f"{case_id} is in both excluded and generatorOracle" for case_id in sorted(excluded.keys() & oracle.keys())]

    cases = []
    for entry in entries:
        case_id = entry["id"]
        input_path = os.path.join(generated, f"{case_id}.{entry['extension']}")
        frames = simple_expected(name, entry, generated)
        state, message = simple_reference(name, tool, entry, input_path, frames, work)
        refuse = entry["outcome"] == "refuse"
        if refuse and entry.get("oracleCheck") == "pfmtopam":
            # pnm_reference refuses every PFM, so its refusal says nothing of this file: pfmtopam decides.
            result = run_pfmtopam(case_id, os.path.join(os.path.dirname(tool), "pfmtopam"), input_path)
            state, message = ("refuses", pfmtopam_message(result)) if result.returncode else (
                "differs", "pfmtopam decodes the file")
        agrees = state == ("refuses" if refuse else "agrees")
        listed = excluded.get(case_id) or oracle.get(case_id)
        if listed is not None:
            if agrees:
                problems.append(f"{case_id}: the reference agrees with the generator; remove it from source.json")
            if case_id in excluded and listed.get("groups") != entry["groups"]:
                problems.append(f"{case_id}: excluded must carry the groups {json.dumps(entry['groups'])}")
            if not isinstance(listed.get("register"), int):
                problems.append(f"{case_id}: its source.json entry needs a register row number")
        if case_id in excluded:
            print(f"::notice::{case_id} excluded: {excluded[case_id].get('reason', '')}")
            continue
        if not agrees and case_id not in oracle:
            answer = f"refuses it ({message})" if state == "refuses" else f"decodes it differently ({message})"
            where = ("excluded (a damaged case)" if entry["warnings"] else
                     "generatorOracle, or stop for the owner when it decodes an undamaged case differently")
            problems.append(f"{case_id}: the reference {answer}; list it in source.json {where}")
            continue
        case = {"id": case_id, "input": f"cases/{os.path.basename(input_path)}", "sha256": file_sha256(input_path),
                "outcome": entry["outcome"]}
        shutil.copyfile(input_path, os.path.join(tree, case["input"]))
        if not refuse:
            names = [f"references/{os.path.basename(frame)}" for frame in frames]
            for frame, reference in zip(frames, names):
                shutil.copyfile(frame, os.path.join(tree, reference))
            if "frameSizes" in entry:
                case.update(frames=names, frameSizes=entry["frameSizes"])
            else:
                case.update(reference=names[0], referenceSha256=file_sha256(frames[0]))
            if frames[0].endswith(".f32"):
                case.update(width=entry["width"], height=entry["height"], channels=entry["channels"])
            case.update(pixelFormat=entry["pixelFormat"], warnings=list(entry["warnings"]))
        elif state == "refuses":
            case["referenceMessage"] = message
        case["groups"] = entry["groups"]
        if not agrees:
            problems += simple_oracle_problems(entry, oracle[case_id], state, message, input_path, frames, root, tool)
            case["oracle"] = "generator"
            if entry.get("oracleCheck"):
                case["oracleCheck"] = entry["oracleCheck"]
        if carried_marks is None or case_id not in carried_marks:
            case["pending"] = mark
        elif carried_marks[case_id]:
            case["pending"] = carried_marks[case_id]
        cases.append(case)
    if problems:
        raise GenerateError("::error::conformance/" + name + ": " + "; ".join(problems))
    try:
        check_caps(name, source, tree, len(cases), root)
    except GenerateError as error:
        raise GenerateError(f"::error::conformance/{name}: {str(error).removeprefix('::error::')}") from error
    manifest = {
        "schemaVersion": 1,
        "format": name,
        "toleranceId": spec["tolerance"],
        "reference": {"library": spec["build"], "version": version, "compiler": compiler, "os": os_name(),
                      "canonical": "rgba16"},
        "cases": cases,
    }
    with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")


def generate_tiff(name, spec, source, tree, work, root, reference_tool, carried):
    """Writes a TIFF corpus into tree through tiff_generate.py: its set (commit or full) from source.json, the pinned
    libtiff and pictures archives, and the committed manifest's pending marks when one is carried."""
    tool = reference_tool or build_libtiff(source)
    fetched = fetch_sources({"sources": [e for e in source["sources"] if e["name"] in ("libtiff", "pics")]})
    rows_path = os.path.join(work, "rows.json")
    command = [sys.executable, os.path.join(HERE, "tiff_generate.py"), "--set", source["set"], "--tool", tool,
               "--libtiff", fetched["libtiff"], "--pics", fetched["pics"], "--out", tree, "--rows", rows_path]
    if carried is not None:
        marks_path = os.path.join(work, "marks.json")
        with open(marks_path, "w", encoding="utf-8") as f:
            json.dump({case["id"]: case.get("pending") for case in carried["cases"]}, f)
        command += ["--marks", marks_path]
    print(run(command, timeout=GENERATOR_TIMEOUT_SECONDS).stdout, end="")
    with open(rows_path, encoding="utf-8") as f:
        cases = json.load(f)
    check_caps(name, source, tree, len(cases), root)
    manifest = {
        "schemaVersion": 1,
        "format": name,
        "toleranceId": spec["tolerance"],
        "reference": {
            "library": "libtiff",
            "version": run([tool, "--version"]).stdout.strip(),
            "compiler": "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip(),
            "os": os_name(),
            "canonical": "rgba16",
        },
        "cases": cases,
    }
    with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")


def generate_jpeg2000(name, spec, source, tree, work, root, carried):
    """Writes a JPEG 2000 corpus into tree through jpeg2000_generate.py, keeping the pending marks of a carried
    manifest. The T.803 set's files are fetched one by one, each by its own pin, and OpenJPEG's decodes of them checked
    against the standard's class 1 references first."""
    rows_path, marks_path = os.path.join(work, "rows.json"), os.path.join(work, "marks.json")
    with open(marks_path, "w", encoding="utf-8") as f:
        json.dump({case["id"]: case["pending"] for case in (carried or {}).get("cases", []) if case.get("pending")}, f)
    command = [sys.executable, os.path.join(HERE, "jpeg2000_generate.py"), "--out", tree, "--rows", rows_path,
               "--marks", marks_path]
    if source["set"] == "t803":
        folders = {folder: os.path.join(work, folder) for folder in ("t803", "baseline", "htj2k")}
        for folder in folders.values():
            os.makedirs(folder)
        for entry in source["sources"]:
            if entry["kind"] == "library":
                continue
            folder = "baseline" if entry["kind"] == "baseline" else "htj2k" if "/htj2k/" in entry["path"] else "t803"
            shutil.copyfile(fetch(entry), os.path.join(folders[folder], entry["name"]))
        for option, folder in folders.items():
            command += [f"--{option}", folder]
    print(run(command, timeout=GENERATOR_TIMEOUT_SECONDS).stdout, end="")
    with open(rows_path, encoding="utf-8") as f:
        cases = json.load(f)
    if source.get("byteCap"):
        check_caps(name, source, tree, len(cases), root)
    manifest = {
        "schemaVersion": 1,
        "format": name,
        "toleranceId": spec["tolerance"],
        "reference": {
            "library": "openjpeg",
            "version": next(entry["version"] for entry in source["sources"] if entry["name"] == "openjpeg"),
            "compiler": run(["cc", "--version"]).stdout.splitlines()[0].strip(),
            "os": os_name(),
            "canonical": "rgba16",
        },
        "cases": cases,
    }
    with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")


def generate_simple_suite(name, spec, source, tree, work, root, reference_tool, check_tool, carried):
    """Writes a public suite's corpus into tree: the pinned files of the suite's archive in cases/, their pixels in
    references/ and manifest.json. bmpsuite follows the per-file record of list B (i) in simple_lists.json; a QOI
    reference image takes qoi_reference's pixels, which must be those of its PNG twin. check_tool is png_reference,
    which reads the suite's own PNG reference images. A case carried from a committed manifest keeps that manifest's
    pending mark or lack of one; a new case is marked pending."""
    suite = source["suite"]
    paths = fetch_zip_suite(suite)
    tool = reference_tool or build_simple_reference(
        spec["build"], reference_pin(source, root))[os.path.splitext(spec["source"])[0]]
    twin_tool = check_tool or compile_tool(FORMATS["png"], {}, work)
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    excluded = {entry["id"]: entry for entry in source.get("excluded", [])}
    build = bmp_suite_cases if spec["suite"] == "bmpsuite" else qoi_suite_cases
    cases, problems = build(suite, paths, excluded, tool, twin_tool, tree, work)
    if problems:
        raise GenerateError("::error::conformance/" + name + ": " + "; ".join(problems))
    carried_marks = None if carried is None else {case["id"]: case.get("pending") for case in carried["cases"]}
    for case in cases:
        if carried_marks is None or case["id"] not in carried_marks:
            case["pending"] = f"{SIMPLE_REGISTER}#{SIMPLE_SUITES[name]}"
        elif carried_marks[case["id"]]:
            case["pending"] = carried_marks[case["id"]]
    try:
        check_caps(name, source, tree, len(cases), root)
    except GenerateError as error:
        raise GenerateError(f"::error::conformance/{name}: {str(error).removeprefix('::error::')}") from error
    manifest = {
        "schemaVersion": 1,
        "format": name,
        "toleranceId": spec["tolerance"],
        "reference": {"library": spec["build"], "version": version, "compiler": compiler, "os": os_name(),
                      "canonical": "rgba16"},
        "cases": cases,
    }
    with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")


def bmp_suite_cases(suite, paths, excluded, tool, twin_tool, tree, work):
    """The manifest rows of bmpsuite and what is wrong with its record. Each .bmp file has an entry in the files
    object of list B (i): outcome decode (pixels "libnsbmp": libnsbmp's, which must equal the reference image named
    by twin, or with twinPixels "transparent" differ from it only in the colour of pixels transparent in both;
    pixels "bmpsuite": the reference image's, rounded to 8 bits, where libnsbmp refuses the file or decodes it
    differently), refuse (with the exception) or excluded (with source.json's reason and register row). The entry's
    libnsbmp field (decodes, partial or refuses) must be what bmp_reference does."""
    with open(SIMPLE_LISTS, encoding="utf-8") as f:
        record = next(row for row in json.load(f) if (row["list"], row["row"]) == ("B", "i")).get("files", {})
    inputs = sorted(name for name in suite["files"] if name.endswith(".bmp"))
    ids = {name: name.removesuffix(".bmp").replace("/", "-") for name in inputs}
    problems = [f"list B (i) names {name}, which the suite does not pin" for name in sorted(set(record) - set(inputs))]
    problems += [f"list B (i) does not name {name}" for name in inputs if name not in record]
    problems += [f"source.json excludes {case_id}, which is no file of the suite"
                 for case_id in sorted(set(excluded) - set(ids.values()))]
    out = os.path.join(work, "reference.pam")
    cases = []
    for name in inputs:
        entry, case_id = record.get(name), ids[name]
        if entry is None:
            continue
        result = run_case_tool([tool, paths[name], out], case_id, "reference tool")
        message = " | ".join(result.stderr.split("\n")).strip(" |")
        if result.returncode not in (0, 3):
            raise GenerateError(f"::error::reference tool failed on {case_id}: exit {result.returncode}: {message}")
        state = "refuses" if result.returncode == 3 else "partial" if "partial:" in message else "decodes"
        if entry.get("libnsbmp") != state:
            problems.append(f"{name}: libnsbmp {state}; list B (i) says {entry.get('libnsbmp')}")
        outcome, listed = entry.get("outcome"), excluded.get(case_id)
        if (outcome == "excluded") != (listed is not None):
            problems.append(f"{name}: list B (i) says {outcome}; source.json excluded "
                            f"{'lists' if listed else 'does not list'} {case_id}")
            continue
        if outcome == "excluded":
            if listed.get("reason") != entry.get("reason") or not isinstance(listed.get("register"), int):
                problems.append(f"{name}: its excluded entry needs list B (i)'s reason and a register row number")
            print(f"::notice::{case_id} excluded: {listed.get('reason', '')}")
            continue
        case = {"id": case_id, "input": f"cases/{case_id}.bmp", "sha256": suite["files"][name], "outcome": outcome}
        if outcome == "refuse":
            if not entry.get("exception"):
                problems.append(f"{name}: a refusal names its exception")
            case["exception"] = entry.get("exception")
        elif outcome == "decode":
            twin = None
            if entry.get("twin"):
                if entry["twin"] not in paths:
                    problems.append(f"{name}: the suite does not pin its reference image {entry['twin']}")
                    continue
                twin = png_twin(twin_tool, paths[entry["twin"]], work, to8=True)
            reference = os.path.join(tree, "references", f"{case_id}.pam")
            decoded = read_pam16(out) if state == "decodes" else None
            relation = None if decoded is None or twin is None else twin_relation(decoded, twin)
            if entry.get("pixels") == "libnsbmp":
                want = entry.get("twinPixels", "equal") if twin else None
                if decoded is None:
                    problems.append(f"{name}: libnsbmp {state}, so its pixels are no reference")
                    continue
                if relation != want:
                    problems.append(f"{name}: libnsbmp's pixels against {entry.get('twin')}: {relation}; list B (i) "
                                    f"says {want}")
                shutil.copyfile(out, reference)
            elif entry.get("pixels") == "bmpsuite":
                if twin is None:
                    problems.append(f"{name}: pixels \"bmpsuite\" needs the reference image (twin)")
                    continue
                if relation == "equal":
                    problems.append(f"{name}: libnsbmp decodes it to the reference image; its pixels are libnsbmp's")
                write_pam16(reference, *twin)
                case["oracleCheck"] = "bmpsuite"
            else:
                problems.append(f"{name}: pixels must be \"libnsbmp\" or \"bmpsuite\"")
                continue
            case.update(reference=f"references/{case_id}.pam", referenceSha256=file_sha256(reference),
                        pixelFormat="Bgra8", warnings=list(entry.get("warnings", [])))
        else:
            problems.append(f"{name}: outcome must be decode, refuse or excluded")
            continue
        if state == "refuses":
            case["referenceMessage"] = message
        shutil.copyfile(paths[name], os.path.join(tree, case["input"]))
        cases.append(case)
    return cases, problems


def qoi_suite_cases(suite, paths, excluded, tool, twin_tool, tree, work):
    """The manifest rows of the QOI reference images and what is wrong: every .qoi file decodes, to the pixels of the
    .png file of the same name."""
    cases = []
    problems = [f"source.json excludes {entry}; every QOI reference image is a case" for entry in sorted(excluded)]
    for name in sorted(name for name in suite["files"] if name.endswith(".qoi")):
        case_id = name.removesuffix(".qoi")
        twin = f"{case_id}.png"
        if twin not in paths:
            problems.append(f"{case_id}: the suite does not pin {twin}")
            continue
        reference = os.path.join(tree, "references", f"{case_id}.pam")
        result = run_case_tool([tool, paths[name], reference], case_id, "reference tool")
        if result.returncode != 0:
            problems.append(f"{case_id}: qoi_reference exits {result.returncode}: {result.stderr.strip()}")
            continue
        if read_pam16(reference) != png_twin(twin_tool, paths[twin], work):
            problems.append(f"{case_id}: qoi_reference's pixels are not those of its PNG twin")
            continue
        with open(paths[name], "rb") as f:
            channels = f.read(14)[12]
        shutil.copyfile(paths[name], os.path.join(tree, "cases", name))
        cases.append({"id": case_id, "input": f"cases/{name}", "sha256": suite["files"][name], "outcome": "decode",
                      "reference": f"references/{case_id}.pam", "referenceSha256": file_sha256(reference),
                      "pixelFormat": "Rgba8" if channels == 4 else "Rgb8", "warnings": []})
    return cases, problems


def png_twin(tool, path, work, to8=False):
    """(width, height, rgba16 samples) of a suite's PNG reference image, read by png_reference; to8 rounds each
    sample to 8 bits (v * 257 again), the depth an 8-bit decoder delivers."""
    out = os.path.join(work, "twin.pam")
    run([tool, path, out], timeout=CASE_TIMEOUT_SECONDS)
    width, height, samples = read_pam16(out)
    if to8:
        rounded = bytearray(len(samples))
        for i in range(0, len(samples), 2):
            rounded[i] = rounded[i + 1] = ((samples[i] << 8 | samples[i + 1]) * 255 + 32767) // 65535
        samples = bytes(rounded)
    return width, height, samples


def twin_relation(decoded, twin):
    """How a decode stands to a reference image: "equal", "transparent" (they differ only in the colour of pixels
    whose alpha is zero in both) or "differs"."""
    if decoded == twin:
        return "equal"
    if decoded[:2] != twin[:2]:
        return "differs"
    a, b = decoded[2], twin[2]
    visible = any(a[i:i + 8] != b[i:i + 8] and (a[i + 6:i + 8] != b"\0\0" or b[i + 6:i + 8] != b"\0\0")
                  for i in range(0, len(a), 8))
    return "differs" if visible else "transparent"


def write_pam16(path, width, height, samples):
    with open(path, "wb") as f:
        f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode("ascii"))
        f.write(samples)


def reference_pin(source, root):
    """The source.json holding a corpus's library pins: a suite naming referencePin builds from that corpus's."""
    if "referencePin" not in source:
        return source
    with open(os.path.join(root, source["referencePin"], "source.json"), encoding="utf-8") as f:
        return json.load(f)


def fetch_zip_suite(suite):
    """Returns {name: path} of a suite's pinned files from a cache directory keyed by its archive's SHA-256. The zip
    archive (url, then mirror) is pinned by its own hash and size; only the files source.json lists are read from it,
    by name under the archive's top folder, each checked against its SHA-256. Nothing else of the archive is
    extracted."""
    files = suite["files"]
    root = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    cache = os.path.join(root, f"{suite['name']}-{suite['sha256'][:16]}")
    paths = {name: os.path.join(cache, *name.split("/")) for name in files}
    if all(os.path.isfile(path) and file_sha256(path) == files[name] for name, path in paths.items()):
        return paths
    archive = fetch(suite)
    staging = tempfile.mkdtemp(dir=root, prefix=".suite-")
    try:
        found = os.path.join(staging, "files")
        try:
            with zipfile.ZipFile(archive) as bundle:
                for name in sorted(files):
                    member = f"{suite['top']}/{name}" if suite.get("top") else name
                    try:
                        content = bundle.read(member)
                    except KeyError:
                        raise GenerateError(f"{suite['url']}: the archive lacks {member}") from None
                    got = hashlib.sha256(content).hexdigest()
                    if got != files[name]:
                        raise GenerateError(f"{suite['url']}: {member} has sha256 {got}; expected {files[name]}")
                    target = os.path.join(found, *name.split("/"))
                    os.makedirs(os.path.dirname(target), exist_ok=True)
                    with open(target, "wb") as f:
                        f.write(content)
        except zipfile.BadZipFile as error:
            raise GenerateError(f"{suite['url']}: not a zip archive: {error}") from error
        if os.path.isdir(cache):
            shutil.rmtree(cache)
        os.replace(found, cache)
    finally:
        shutil.rmtree(staging, ignore_errors=True)
    return paths


def simple_expected(name, entry, generated):
    """The generator's expected PAMs of a decode case, in frame order (one for a format without frames)."""
    if entry["outcome"] == "refuse":
        return []
    if "frameSizes" in entry:
        return [os.path.join(generated, "expected", f"{entry['id']}-{k}.pam") for k in range(len(entry["frameSizes"]))]
    extension = "f32" if entry["pixelFormat"].endswith("Float32") else "pam"
    return [os.path.join(generated, "expected", f"{entry['id']}.{extension}")]


def simple_reference(name, tool, entry, input_path, frames, work):
    """Runs the reference tool on one case: ("refuses", its message), ("agrees", "") when it decodes exactly the
    generator's pixels (for an icon: the kept entries and no other, each with the generator's size, depth, kind and
    hotspot), or ("differs", what differs). A decode the tool calls partial counts by its pixels."""
    out = os.path.join(work, "reference")
    shutil.rmtree(out, ignore_errors=True)
    os.makedirs(out)
    target = os.path.join(out, "frame" if "frameSizes" in entry or name == "ico" else "frame.pam")
    try:
        result = subprocess.run([tool, input_path, target], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::reference tool failed on {entry['id']}: timed out after {CASE_TIMEOUT_SECONDS} s") from None
    message = " | ".join(result.stderr.split("\n")).strip(" |")
    if result.returncode == 3:
        return "refuses", message
    if result.returncode != 0:
        raise GenerateError(f"::error::reference tool failed on {entry['id']}: exit {result.returncode}: {message}")
    if entry["outcome"] == "refuse":
        return "differs", "it decodes the file"
    if "frameSizes" not in entry:
        equal = read_pam16(target) == read_pam16(frames[0])
        return ("agrees", "") if equal else ("differs", "other pixels" + (f": {message}" if message else ""))
    lines = [line.split() for line in result.stdout.splitlines()]
    decoded = [int(line[0]) for line in lines]
    if decoded != sorted(entry["frameEntries"]):
        return "differs", f"it decodes {len(decoded)} entries where the decoder keeps {len(frames)}"
    for line in lines:
        listed = entry["entries"][int(line[0])]
        if ([int(line[1]), int(line[2])], int(line[3]), line[4], [int(line[5]), int(line[6])]) != (
                listed["size"], listed["bits"], listed["kind"], listed["hotspot"]):
            return "differs", f"entry {line[0]} reads as {' '.join(line[1:])}"
    for frame, index in zip(frames, entry["frameEntries"]):
        if read_pam16(f"{target}-{index}.pam") != read_pam16(frame):
            return "differs", f"other pixels in entry {index}" + (f": {message}" if message else "")
    return "agrees", ""


def simple_oracle_problems(entry, listed, state, message, input_path, frames, root, tool):
    """What is wrong with the generatorOracle entry of a case the reference does not agree on. A reference refusal is
    quoted in "refusal"; a decode to another answer needs a "difference" (an owner ruling) and no damaged case;
    "crossCheck" names the second decoder: pfmtopam, run here on the case, or the library whose committed reference
    of the payload must be the case's pixels."""
    case_id = entry["id"]
    problems = []
    if state == "refuses" and listed.get("refusal") != message:
        problems.append(f"{case_id}: generatorOracle refusal must be {json.dumps(message)}")
    if state != "refuses" and (not listed.get("difference") or entry["warnings"]):
        problems.append(f"{case_id}: the reference {message}; only an undamaged case with a difference (the owner's "
                        f"ruling) stays in the manifest")
    if listed.get("crossCheck") != entry.get("oracleCheck"):
        problems.append(f"{case_id}: generatorOracle crossCheck must be {json.dumps(entry.get('oracleCheck'))}")
    if entry.get("oracleCheck") == "pfmtopam":
        problems += pfmtopam_problems(entry, os.path.join(os.path.dirname(tool), "pfmtopam"), input_path, frames[0])
    elif entry.get("oracleCheck"):
        corpus = os.path.join(root, entry["payload"]["corpus"])
        row = next((c for c in load_manifest(corpus)["cases"] if c["id"] == entry["payload"]["case"]), None)
        with open(input_path, "rb") as f:
            data = f.read()
        if row is None or row.get("outcome") != "decode" or "reference" not in row:
            problems.append(f"{case_id}: its payload names no decoded case of conformance/{entry['payload']['corpus']}")
        else:
            with open(os.path.join(corpus, row["input"]), "rb") as f:
                payload = f.read()
            if hashlib.sha256(payload).hexdigest() != row["sha256"] or not data.endswith(payload):
                problems.append(f"{case_id}: its payload is not the committed {row['input']}")
            if read_pam16(os.path.join(corpus, row["reference"])) != read_pam16(frames[0]):
                problems.append(f"{case_id}: its pixels are not the committed {row['reference']}")
    return problems


def run_pfmtopam(case_id, pfmtopam, input_path):
    """Runs pfmtopam on one PFM: exit 0 with a PAM on stdout, or exit 1 (libnetpbm's pm_error) for a file it refuses."""
    try:
        result = subprocess.run([pfmtopam, input_path], capture_output=True, timeout=CASE_TIMEOUT_SECONDS)
    except (OSError, subprocess.TimeoutExpired) as error:
        raise GenerateError(f"::error::pfmtopam failed on {case_id}: {error}") from error
    if result.returncode not in (0, 1):
        raise GenerateError(f"::error::pfmtopam failed on {case_id}: exit {result.returncode}: {pfmtopam_message(result)}")
    return result


def pfmtopam_message(result):
    return " | ".join(result.stderr.decode("utf-8", "replace").split("\n")).strip(" |")


def pfmtopam_problems(entry, pfmtopam, input_path, expected):
    """Checks a PFM case against Netpbm's pfmtopam at its default maxval of 255: its PAM must have the case's size and
    depth, and each of its samples must be the case's float times 255, which the generator keeps a whole number.
    (pfmtopam -maxval fails on a 64-bit build of Netpbm 10.86.51, so the 65,535 levels of a larger maxval are out
    of reach.)"""
    case_id = entry["id"]
    result = run_pfmtopam(case_id, pfmtopam, input_path)
    if result.returncode != 0:
        return [f"{case_id}: pfmtopam refuses it ({pfmtopam_message(result)})"]
    head, separator, body = result.stdout.partition(b"ENDHDR\n")
    fields = dict(line.split(None, 1) for line in head.decode("ascii", "replace").splitlines()[1:] if " " in line)
    size = (int(fields.get("WIDTH", 0)), int(fields.get("HEIGHT", 0)), int(fields.get("DEPTH", 0)))
    if not separator or size != (entry["width"], entry["height"], entry["channels"]) or fields.get("MAXVAL") != "255":
        return [f"{case_id}: pfmtopam reads it as {size[0]}x{size[1]} with {size[2]} planes"]
    with open(expected, "rb") as f:
        rows = f.read()
    # A float32 of k / 255 times 255 is k to within its rounding.
    if len(rows) != 4 * len(body) or any(abs(value * 255 - sample) > 1e-3
                                        for value, sample in zip(struct.unpack(f"<{len(body)}f", rows), body)):
        return [f"{case_id}: pfmtopam reads other samples than the generator wrote"]
    return []


def generate_webp(name, spec, source, tree, work, root, reference_tool, generator_tool):
    """Writes the WebP corpus into tree: webp_generate.py's files in cases/, libwebp's composited frames in
    references/ and manifest.json. A case listed in excluded is left out. libwebp must agree with the generator's
    truth (the Ruling 17 record's answers) on the outcome, the frame count, the loop count and the durations; a case
    marked incremental is decoded through WebPIDecode."""
    tool = reference_tool or build_libwebp(source)["webp_reference"]
    generated = os.path.join(work, "generated")
    command = [generator_tool] if generator_tool else [sys.executable, os.path.join(HERE, "webp_generate.py")]
    run(command + ["--out", generated, "--tools", os.path.dirname(tool)], timeout=GENERATOR_TIMEOUT_SECONDS)
    with open(os.path.join(generated, "cases.json"), encoding="utf-8") as f:
        entries = sorted(json.load(f), key=lambda e: e["id"])
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    excluded = {entry["id"]: entry.get("reason", "") for entry in source.get("excluded", [])}
    unknown = sorted(set(excluded) - {entry["id"] for entry in entries})
    if unknown:
        raise GenerateError(f"::error::source.json excludes cases the generator does not write: {', '.join(unknown)}")

    cases = []
    for entry in entries:
        if entry["id"] in excluded:
            print(f"::notice::{entry['id']} excluded: {excluded[entry['id']]}")
            continue
        cases.append(webp_case(tool, entry, os.path.join(generated, f"{entry['id']}.webp"), tree))
    try:
        check_caps(name, source, tree, len(cases), root)
    except GenerateError as error:
        raise GenerateError(f"::error::conformance/{name}: {str(error).removeprefix('::error::')}") from error
    manifest = {
        "schemaVersion": 1,
        "format": name,
        "toleranceId": spec["tolerance"],
        "reference": {"library": spec["build"], "version": version, "compiler": compiler, "os": os_name(),
                      "canonical": "rgba16"},
        "cases": cases,
    }
    with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")


def webp_case(tool, entry, input_path, tree):
    """Runs libwebp on one case, checks it against the generator's truth and returns the case's manifest row. An
    animation (its truth has a loop count) is a frames row even with one frame, so its loop count is compared."""
    case_id = entry["id"]
    case_input = f"cases/{case_id}.webp"
    prefix = os.path.join(tree, "references", case_id)
    args = [tool, input_path, prefix] + (["--incremental"] if entry["incremental"] else [])
    try:
        result = subprocess.run(args, capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::reference tool failed on {case_id}: timed out after {CASE_TIMEOUT_SECONDS} s")
    if result.returncode not in (0, 2):
        raise GenerateError(
            f"::error::reference tool failed on {case_id}: exit {result.returncode}: {result.stderr.strip()}")
    got = "refuse" if result.returncode == 2 else "decode"
    expected = {"decode": "decode", "refuse": "refuse", "unsupported": "refuse"}
    if entry["expect"] not in expected:
        raise GenerateError(f"::error::{case_id}: the generator expects {entry['expect']!r}, not decode, refuse or "
                            "unsupported")
    want = expected[entry["expect"]]
    if got != want:
        raise GenerateError(f"::error::{case_id}: libwebp gives {got} ({result.stderr.strip() or 'decoded'}); the "
                            f"generator expects {entry['expect']}")
    shutil.copyfile(input_path, os.path.join(tree, case_input))
    case = {"id": case_id, "input": case_input, "sha256": file_sha256(input_path)}
    if got == "refuse":
        # No pending mark: the runner fails a pending row that already agrees, and a registry without a WebP decoder
        # refuses every file.
        case.update(outcome="refuse", referenceMessage=result.stderr.strip())
        return case
    report = json.loads(result.stdout.strip().splitlines()[-1])
    truth = (entry["frames"], entry["loopCount"], entry["durationsMs"])
    seen = (report["frames"], report["loopCount"], report["durationsMs"])
    if seen != truth:
        raise GenerateError(f"::error::{case_id}: libwebp decodes (frames, loop count, durations) {seen}; the "
                            f"generator wrote {truth}")
    frames = [f"references/{case_id}-{k}.pam" for k in range(report["frames"])]
    for rel in frames:
        if not os.path.isfile(os.path.join(tree, rel)):
            raise GenerateError(f"::error::reference tool wrote no {rel} for {case_id}")
    case["outcome"] = "decode"
    if entry["loopCount"] is not None:
        case.update(frames=frames, loopCount=entry["loopCount"],
                    delayTicks=[ms * WEBP_TICKS_PER_MS for ms in entry["durationsMs"]])
    else:
        case.update(reference=frames[0], referenceSha256=file_sha256(os.path.join(tree, frames[0])))
    if entry["warnings"]:
        case["warnings"] = list(entry["warnings"])
    case["pending"] = WEBP_PENDING
    return case


def generate_webp_suite(name, spec, source, tree, work, root, reference_tool, check_tool):
    """Writes the libwebp-test-data corpus into tree: the pinned files of the suite's commit in cases/, libwebp's
    composited frames in references/ and manifest.json. dwebp of every file libwebp_tests.md5 lists must give that
    sum in each of suite.md5Formats first, which checks the reference build independently. A file listed in excluded
    is left out; any other whose frames hold more than 16 Mi pixels stops the generator."""
    suite = source["suite"]
    paths = fetch_suite(suite)
    tools = None if reference_tool and check_tool else build_libwebp(libwebp_pin(source, root))
    tool = reference_tool or tools["webp_reference"]
    webp_suite_cross_check(check_tool or tools["dwebp"], paths, suite["md5Formats"], work)
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    excluded = {entry["id"]: entry["reason"] for entry in source.get("excluded", [])}
    case_ids = sorted(n.removesuffix(".webp") for n in suite["files"] if n.endswith(".webp"))
    unknown = sorted(set(excluded) - set(case_ids))
    if unknown:
        raise GenerateError(f"::error::source.json excludes files the suite does not pin: {', '.join(unknown)}")

    cases = []
    for case_id in case_ids:
        if case_id in excluded:
            print(f"::notice::{case_id} excluded: {excluded[case_id]}")
            continue
        cases.append(webp_suite_case(tool, case_id, paths[f"{case_id}.webp"], tree))
    try:
        check_caps(name, source, tree, len(cases), root)
    except GenerateError as error:
        raise GenerateError(f"::error::conformance/{name}: {str(error).removeprefix('::error::')}") from error
    manifest = {
        "schemaVersion": 1,
        "format": name,
        "toleranceId": spec["tolerance"],
        "reference": {"library": spec["build"], "version": version, "compiler": compiler, "os": os_name(),
                      "canonical": "rgba16"},
        "cases": cases,
    }
    with open(os.path.join(tree, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(manifest, indent=2) + "\n")


def webp_suite_case(tool, case_id, input_path, tree):
    """Runs libwebp on one suite file and returns its manifest row: a refusal, a still's reference, or an animation's
    frames with a hash each, which materialize checks them by."""
    result = run_case_tool([tool, input_path, os.path.join(tree, "references", case_id)], case_id, "reference tool")
    if result.returncode not in (0, 2):
        raise GenerateError(
            f"::error::reference tool failed on {case_id}: exit {result.returncode}: {result.stderr.strip()}")
    case_input = f"cases/{case_id}.webp"
    shutil.copyfile(input_path, os.path.join(tree, case_input))
    case = {"id": case_id, "input": case_input, "sha256": file_sha256(input_path)}
    if result.returncode == 2:
        case.update(outcome="refuse", referenceMessage=result.stderr.strip())
        return case
    report = json.loads(result.stdout.strip().splitlines()[-1])
    pixels = report["frames"] * report["width"] * report["height"]
    if pixels > WEBP_SUITE_PIXEL_BOUND:
        raise GenerateError(f"::error::{case_id}: libwebp decodes {report['frames']} frame(s) of {report['width']}x"
                            f"{report['height']}, {pixels} pixels, over the 16 Mi pixels bound; list it in source.json "
                            "excluded with a register row")
    frames = [f"references/{case_id}-{k}.pam" for k in range(report["frames"])]
    for rel in frames:
        if not os.path.isfile(os.path.join(tree, rel)):
            raise GenerateError(f"::error::reference tool wrote no {rel} for {case_id}")
    case["outcome"] = "decode"
    if report["loopCount"] is not None:
        case.update(frames=frames, frameSha256=[file_sha256(os.path.join(tree, rel)) for rel in frames],
                    loopCount=report["loopCount"],
                    delayTicks=[ms * WEBP_TICKS_PER_MS for ms in report["durationsMs"]])
    else:
        case.update(reference=frames[0], referenceSha256=file_sha256(os.path.join(tree, frames[0])))
    return case


def webp_suite_cross_check(dwebp, paths, formats, work):
    """Fails unless dwebp of every file libwebp_tests.md5 lists gives the listed md5 in each of formats."""
    sums = {}
    with open(paths["libwebp_tests.md5"], encoding="utf-8") as f:
        for line in f:
            if line.strip():
                digest, listed = line.split()
                sums[listed] = digest
    out = os.path.join(work, "md5")
    os.makedirs(out)
    checked = 0
    for listed in sorted(sums):
        base, fmt = listed.rsplit(".", 1)
        if fmt not in formats:
            continue
        if base not in paths:
            raise GenerateError(f"::error::libwebp_tests.md5 lists {listed}, whose input {base} the suite does not pin")
        target = os.path.join(out, listed)
        run([dwebp, f"-{fmt}", "-o", target, paths[base]], timeout=CASE_TIMEOUT_SECONDS)
        with open(target, "rb") as f:
            got = hashlib.md5(f.read()).hexdigest()
        os.remove(target)
        if got != sums[listed]:
            raise GenerateError(f"::error::libwebp_tests.md5: dwebp -{fmt} of {base} gives md5 {got}; the list says "
                                f"{sums[listed]}")
        checked += 1
    if not checked:
        raise GenerateError(f"::error::libwebp_tests.md5 lists no output in {', '.join(formats)}")
    print(f"::notice::dwebp matches libwebp_tests.md5 for {checked} outputs ({', '.join(formats)})")


def suite_content_sha256(files):
    """The SHA-256 of a suite's pinned file list in sha256sum form ("<sha256>  <name>\\n", sorted by name): one digest
    naming the whole of its content."""
    return hashlib.sha256("".join(f"{files[name]}  {name}\n" for name in sorted(files)).encode()).hexdigest()


def fetch_suite(suite):
    """Returns {name: path} of a suite's pinned files from a cache directory keyed by its commit, fetching the commit's
    archive (url, then mirror) when the cache lacks one. The archive's own bytes are not stable (gitiles compresses it
    anew on each request), so each file is pinned by its SHA-256 instead of the archive. A fetch or hash failure is a
    FetchError naming each URL and the expected content SHA-256."""
    files = suite["files"]
    expected = suite["contentSha256"]
    if suite_content_sha256(files) != expected:
        raise GenerateError(f"source.json suite.contentSha256 is {expected}; its files list hashes to "
                            f"{suite_content_sha256(files)}")
    root = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    cache = os.path.join(root, f"{suite['name']}-{suite['commit']}")
    paths = {name: os.path.join(cache, name) for name in files}
    if all(os.path.isfile(path) and file_sha256(path) == files[name] for name, path in paths.items()):
        return paths
    failures = []
    for url in [suite["url"], *([suite["mirror"]] if suite.get("mirror") else [])]:
        try:
            extract_suite(url, files, cache)
            return paths
        except FetchError as error:
            failures.append(str(error))
    raise FetchError(f"fetch of {suite['name']} at commit {suite['commit']} failed (expected content sha256 "
                     f"{expected}): {'; '.join(failures)}")


def extract_suite(url, files, cache):
    """Downloads url, a tar archive holding the files at its root or under one top folder, and replaces cache with
    exactly the pinned files, each checked against its SHA-256."""
    os.makedirs(os.path.dirname(cache), exist_ok=True)
    staging = tempfile.mkdtemp(dir=os.path.dirname(cache), prefix=".suite-")
    try:
        archive = os.path.join(staging, "suite.tar")
        download(url, archive, max_time=WEBP_SUITE_FETCH_SECONDS)
        found = os.path.join(staging, "files")
        os.makedirs(found)
        try:
            with tarfile.open(archive) as tar:
                for member in tar.getmembers():
                    parts = [p for p in member.name.split("/") if p not in ("", ".")]
                    if not member.isfile() or len(parts) > 2 or parts[-1] not in files:
                        continue
                    name = parts[-1]
                    if os.path.exists(os.path.join(found, name)):
                        raise FetchError(f"{url}: the archive holds {name} twice")
                    with tar.extractfile(member) as data:
                        content = data.read()
                    got = hashlib.sha256(content).hexdigest()
                    if got != files[name]:
                        raise FetchError(f"{url}: {name} has sha256 {got}; expected {files[name]}")
                    with open(os.path.join(found, name), "wb") as f:
                        f.write(content)
        except tarfile.TarError as error:
            raise FetchError(f"{url}: not a tar archive: {error}") from error
        missing = sorted(set(files) - set(os.listdir(found)))
        if missing:
            raise FetchError(f"{url}: the archive lacks {', '.join(missing)}")
        if os.path.isdir(cache):
            shutil.rmtree(cache)
        os.replace(found, cache)
    finally:
        shutil.rmtree(staging, ignore_errors=True)


def libwebp_pin(source, root):
    """The source.json holding the libwebp and giflib pins: a corpus naming libwebpPin builds from that corpus's."""
    if "libwebpPin" not in source:
        return source
    with open(os.path.join(root, source["libwebpPin"], "source.json"), encoding="utf-8") as f:
        return json.load(f)


def gif_loop_count(field):
    """Decision 8: the plays a stored loop field means; no field plays once, 0 forever."""
    return 1 if field is None else 0 if field == 0 else field + 1


def gif_expected_loop_max(fields, field):
    """libnsgif's loop_max for a stored loop field, by row (k) of the Decision 7 record."""
    listed = fields["loopMax"]
    key = "none" if field is None else str(field)
    return listed[key] if key in listed else field + listed["3"] - 3


def gif_case(tool, entry, input_path, tree, fields):
    """Runs libnsgif on one case, checks it against the generator's truth and returns the case's manifest row."""
    case_id = entry["id"]
    case_input = f"cases/{case_id}.gif"
    prefix = os.path.join(tree, "references", case_id)
    try:
        result = subprocess.run([tool, input_path, prefix], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::reference tool failed on {case_id}: timed out after {CASE_TIMEOUT_SECONDS} s")
    if result.returncode not in (0, 2):
        raise GenerateError(
            f"::error::reference tool failed on {case_id}: exit {result.returncode}: {result.stderr.strip()}")
    got = "refuse" if result.returncode == 2 else "decode"
    if got != entry["expect"]:
        raise GenerateError(f"::error::{case_id}: libnsgif gives {got}; the generator expects {entry['expect']}: "
                            f"{result.stderr.strip()}")
    shutil.copyfile(input_path, os.path.join(tree, case_input))
    case = {"id": case_id, "input": case_input, "sha256": file_sha256(input_path)}
    if got == "refuse":
        case.update(outcome="refuse", referenceMessage=result.stderr.strip())
        return case
    if not result.stdout.strip():
        raise GenerateError(f"::error::reference tool printed no report for {case_id}")
    report = json.loads(result.stdout.strip().splitlines()[-1])
    if report["frames"] != entry["frames"]:
        raise GenerateError(f"::error::{case_id} frames: libnsgif decodes {report['frames']}; the generator wrote "
                            f"{entry['frames']}")
    loop_max = gif_expected_loop_max(fields, entry["loopField"])
    if report["loopMax"] != loop_max:
        raise GenerateError(f"::error::{case_id} loop field {entry['loopField']}: libnsgif loop_max "
                            f"{report['loopMax']}, row (k) expects {loop_max}")
    if fields.get("delayIsStored"):
        # libnsgif reports its own default for a frame with no graphic control extension, where the truth holds 0.
        without = fields.get("delayWithoutGce", 0)
        delays = report["delaysCs"]
        if len(delays) != len(entry["delaysCs"]) or any(
                got_cs != want and not (want == 0 and got_cs == without)
                for got_cs, want in zip(delays, entry["delaysCs"])):
            raise GenerateError(f"::error::{case_id} delays: libnsgif {delays}; the generator wrote {entry['delaysCs']}")
    # A frame libnsgif fails to decode is kept as its partial canvas only where the truth names frame damage.
    if report["frameErrors"] and not {"gif.corrupt-frame-data", "gif.truncated"} & set(entry.get("warnings", [])):
        raise GenerateError(f"::error::{case_id}: libnsgif fails frames {report['frameErrors']} where the generator "
                            f"expects no damage: {result.stderr.strip()}")
    frames = [f"references/{case_id}-{k}.pam" for k in range(report["frames"])]
    for rel in frames:
        if not os.path.isfile(os.path.join(tree, rel)):
            raise GenerateError(f"::error::reference tool wrote no {rel} for {case_id}")
    case["outcome"] = "decode"
    if len(frames) > 1:
        case.update(frames=frames, loopCount=gif_loop_count(entry["loopField"]),
                    delayTicks=[cs * GIF_TICKS_PER_CS for cs in entry["delaysCs"]])
    else:
        case.update(reference=frames[0], referenceSha256=file_sha256(os.path.join(tree, frames[0])))
    if entry.get("warnings"):
        case["warnings"] = list(entry["warnings"])
    case["pending"] = GIF_PENDING
    return case


def gif_cross_check(check, case, input_path, tree, work):
    """Fails unless, on a file giflib reads, libnsgif's frame k equals giflib's colour at every pixel of frame k's
    region inside the canvas that giflib marks opaque (an index that is not transparent and names an entry of the
    frame's table, spec section 6)."""
    case_id = case["id"]
    out = os.path.join(work, "giflib", case_id)
    os.makedirs(out)
    try:
        result = subprocess.run([check, input_path, os.path.join(out, "f")], capture_output=True, text=True,
                                timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::{case_id}: gif_check timed out after {CASE_TIMEOUT_SECONDS} s")
    if result.returncode == 2:
        print(f"::notice::{case_id} giflib refused: {result.stderr.strip().removeprefix('giflib: ')}")
        return
    if result.returncode != 0:
        raise GenerateError(f"::error::{case_id}: gif_check exited {result.returncode}: {result.stderr.strip()}")
    report = json.loads(result.stdout.strip().splitlines()[-1])
    frames = case.get("frames") or [case["reference"]]
    if report["frames"] != len(frames):
        raise GenerateError(f"::error::{case_id}: giflib reads {report['frames']} frames, libnsgif {len(frames)}")
    for index, (rel, (x, y, width, height)) in enumerate(zip(frames, report["regions"])):
        canvas_width, canvas_height = pam_size(os.path.join(tree, rel))
        reference, raw = pam_pixels(os.path.join(tree, rel)), pam_pixels(os.path.join(out, f"f-{index}.pam"))
        for row in range(height):
            for column in range(width):
                at = (row * width + column) * 8
                if raw[at + 6 : at + 8] != b"\xff\xff":
                    continue
                cx, cy = x + column, y + row
                if cx >= canvas_width or cy >= canvas_height:
                    continue
                there = (cy * canvas_width + cx) * 8
                if reference[there : there + 8] != raw[at : at + 8]:
                    raise GenerateError(f"::error::{case_id} frame {index} differs from giflib at ({cx}, {cy})")


def pam_pixels(path):
    with open(path, "rb") as f:
        data = f.read()
    return data[data.index(b"ENDHDR\n") + len(b"ENDHDR\n"):]


def generate_encode(name, spec, source, tree, work, root, reference_tool):
    """Writes the encode corpus into tree: cropped source images and metadata blocks in cases/, the reference encoder's
    output for every case of the matrix in references/, and encode.json."""
    images = []
    for entry in source.get("sources", []):
        if entry["kind"] == "library":
            continue
        if entry["kind"] != "generator":
            raise GenerateError(f"source {entry['name']} has kind {entry['kind']}; an encode corpus reads generators")
        path = os.path.join(work, f"{entry['name']}.pam")
        generator_image(entry, work, path)
        images.append((entry["name"], *read_pnm(path)))
    colour = [image for image in images if image[3] == 3]
    if not colour or not any(image[3] == 1 for image in images):
        raise GenerateError("an encode corpus needs a colour and a grayscale generator source")
    tool = reference_tool or compile_tool(spec, source, work)
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()

    cases = []
    for image_name, width, height, depth, pixels in images:
        if width < max(w for w, _ in ENCODE_SIZES) or height < max(h for _, h in ENCODE_SIZES):
            raise GenerateError(f"generator source {image_name} is {width}x{height}, smaller than the encode crops")
        crops = [(f"{w}x{h}", w, h) for w, h in ENCODE_SIZES]
        crops.append(("full", min(width, ENCODE_PHOTO_MAX), min(height, ENCODE_PHOTO_MAX)))
        for label, w, h in crops:
            rel = f"cases/{image_name}-{label}.pam"
            write_crop(os.path.join(tree, rel), width, depth, pixels, w, h)
            for quality in ENCODE_QUALITIES:
                for subsampling in ENCODE_SUBSAMPLINGS if depth == 3 else (None,):
                    for mode in ENCODE_MODES:
                        cases.append(encode_case(image_name, label, rel, quality, subsampling, mode))

    # Every block carrying EXIF states the case's orientation in tag 0x0112, so the managed encoder's orientation stamp
    # is the identity there and the reference, which writes only the blocks it is handed, stays comparable.
    blocks = {"exif-6": exif_block(6), "exif-8": exif_block(8), "xmp": XMP_BLOCK, "icc": icc_block(ENCODE_ICC_SIZE),
              "iptc": IPTC_BLOCK}
    files = {"exif-6": "cases/exif-6.bin", "exif-8": "cases/exif-8.bin", "xmp": "cases/xmp.xml", "icc": "cases/icc.icc",
             "iptc": "cases/iptc.bin"}
    for key, data in blocks.items():
        with open(os.path.join(tree, files[key]), "wb") as f:
            f.write(data)
    label, quality, subsampling, mode = ENCODE_METADATA_CASE
    rel = f"cases/{colour[0][0]}-{label}.pam"
    for suffix, metadata, orientation in (
        ("exif", {"exif": files["exif-6"]}, 6),
        ("xmp", {"xmp": files["xmp"]}, 1),
        ("icc", {"icc": files["icc"]}, 1),
        ("iptc", {"iptc": files["iptc"]}, 1),
        ("all", {"exif": files["exif-8"], "xmp": files["xmp"], "icc": files["icc"], "iptc": files["iptc"]}, 8),
    ):
        cases.append(encode_case(colour[0][0], label, rel, quality, subsampling, mode, suffix, metadata, orientation))

    cases.sort(key=lambda c: c["id"])
    for case in cases:
        expected = os.path.join(tree, case["expected"])
        command = [tool, "--quality", str(case["quality"]), "--mode", case["mode"]]
        if "subsampling" in case:
            command += ["--subsampling", case["subsampling"]]
        for kind in ENCODE_METADATA_KINDS:
            if kind in case.get("metadata", {}):
                command += [f"--{kind}", os.path.join(tree, case["metadata"][kind])]
        command += [os.path.join(tree, case["source"]), expected]
        try:
            result = subprocess.run(command, capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
        except subprocess.TimeoutExpired:
            raise GenerateError(f"::error::reference encoder timed out on {case['id']} after {CASE_TIMEOUT_SECONDS} s")
        if result.returncode != 0:
            raise GenerateError(f"::error::reference encoder exited {result.returncode} on {case['id']}: "
                                f"{result.stderr.strip()}")
        case["sha256"] = file_sha256(expected)
    check_caps(name, source, tree, len(cases), root)

    corpus = {
        "schemaVersion": 1,
        "reference": {"library": spec["build"], "version": version, "compiler": compiler, "os": os_name()},
        "sources": [{"file": f"cases/{n}", "sha256": file_sha256(os.path.join(tree, "cases", n))}
                    for n in sorted(os.listdir(os.path.join(tree, "cases")))],
        "cases": cases,
    }
    with open(os.path.join(tree, "encode.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(corpus, indent=2) + "\n")


def encode_case(image, label, source, quality, subsampling, mode, suffix=None, metadata=None, orientation=1):
    parts = [image, label, f"q{quality}", *([subsampling.replace(":", "")] if subsampling else []), mode,
             *([suffix] if suffix else [])]
    case_id = "-".join(parts)
    case = {"id": case_id, "source": source, "quality": quality}
    if subsampling:
        case["subsampling"] = subsampling
    case["mode"] = mode
    if metadata:
        case["metadata"] = metadata
    case["orientation"] = orientation
    case["expected"] = f"references/{case_id}.jpg"
    return case


def generate_png_encode(name, source, tree, work, root, reference_tool, encoder_tool):
    """Writes the PNG encode corpus into tree: generated sources and metadata blocks in cases/, the managed encoder's
    output for every case in references/, and encode.json. Every output must decode through libpng-apng to its source's
    pixels with no libpng warning, and the metadata cases' ICC, EXIF and XMP must come back."""
    photos = [entry for entry in source.get("sources", []) if entry["kind"] == "generator"]
    if len(photos) != 1:
        raise GenerateError("png-encode needs exactly one generator source, the photograph")
    photo = os.path.join(work, "photo.pam")
    generator_image(photos[0], work, photo)
    sources = png_encode_sources(read_pnm(photo))
    for source_name, width, height, depth, frames, _ in sources:
        for index, frame in enumerate(frames):
            write_rgba_pam(os.path.join(tree, "cases", f"{source_name}-{index}.pam"), width, height, depth, frame)
    exif = exif_block(PNG_ENCODE_ORIENTATION)
    blocks = {"icc": ("cases/icc.icc", png_icc_block()), "exif": ("cases/exif.bin", exif),
              "xmp": ("cases/xmp.xml", XMP_BLOCK.replace(b"image/jpeg", b"image/png"))}
    for rel, data in blocks.values():
        with open(os.path.join(tree, rel), "wb") as f:
            f.write(data)
    cases = sorted(png_encode_cases(sources, {kind: rel for kind, (rel, _) in blocks.items()}), key=lambda c: c["id"])
    check_caps(name, {}, tree, len(cases), root)
    corpus = {
        "schemaVersion": 1,
        "sources": [{"file": f"cases/{n}", "sha256": file_sha256(os.path.join(tree, "cases", n))}
                    for n in sorted(os.listdir(os.path.join(tree, "cases")))],
        "cases": cases,
    }
    write_json(os.path.join(tree, "encode.json"), corpus)

    host = [encoder_tool] if encoder_tool else png_encode_host(work)
    dotnet = run(host + ["--version"]).stdout.strip()
    run(host + [tree], timeout=GENERATOR_TIMEOUT_SECONDS)
    os.remove(os.path.join(tree, "encode.json"))
    tool = reference_tool or build_libpng_apng(source)[0]
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    for case in cases:
        output = os.path.join(tree, case["expected"])
        if not os.path.isfile(output):
            raise GenerateError(f"::error::{case['id']}: the encoder host wrote no output")
        case["sha256"] = hash_case(output, "file")
        case["hashMode"] = "file"
        case["written"] = written_form(output)
        check_encode(tool, case, tree, {kind: data for kind, (_, data) in blocks.items()})
    check_caps(name, source, tree, len(cases), root)
    corpus = {"schemaVersion": 1,
              "reference": {"library": "libpng-apng", "version": version, "compiler": compiler, "os": os_name(),
                            "dotnet": dotnet},
              "sources": corpus["sources"], "cases": cases}
    write_json(os.path.join(tree, "encode.json"), corpus)


def write_json(path, document):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(document, indent=2) + "\n")


def png_encode_host(work):
    """Builds tools/conformance/png-encode-host and returns the command that runs it."""
    return encode_host(work, "png-encode-host", PNG_ENCODE_HOST)


def encode_host(work, host_name, source_dir):
    """Builds the .NET host in source_dir from a project file written into the work directory and returns the command
    that runs it."""
    out = os.path.join(work, host_name)
    project_dir = os.path.join(work, f"{host_name}-project")
    os.makedirs(project_dir, exist_ok=True)
    project = os.path.join(project_dir, f"{host_name}.csproj")
    testing = os.path.join(REPO_ROOT, "tests", "Darkraise.Imaging.Testing", "Darkraise.Imaging.Testing.csproj")
    text = PNG_ENCODE_HOST_PROJECT.replace("png-encode-host", host_name).replace(
        "PngEncodeHost", "".join(part.title() for part in host_name.split("-")))
    with open(project, "w", encoding="utf-8", newline="\n") as f:
        f.write(text.format(source=os.path.join(source_dir, "Program.cs"), testing=testing))
    try:
        # From the repository root, so its global.json selects the SDK.
        run(["dotnet", "build", project, "-c", "Release", "-o", out, "-m:2", "-nodeReuse:false", "-nologo", "-v:q"],
            timeout=PNG_ENCODE_HOST_BUILD_TIMEOUT_SECONDS, cwd=REPO_ROOT)
    finally:
        subprocess.run(["dotnet", "build-server", "shutdown"], capture_output=True, timeout=120)
    return ["dotnet", os.path.join(out, f"{host_name}.dll")]


def gif_encode_cases(sources):
    """The gif-encode cases of spec section 6 for the sources present: [{"id", "source", "options", "exact"}] sorted
    by id. sources are encode_sources() entries of gif_generate.py (name, frames of (r, g, b, a) pixels). A case is
    exact when its sources' opaque colours, plus one transparent entry when a frame has a transparent pixel or the
    source is an animation, fit MaxColors, or when GIF_ENCODE_EXACT names it."""
    by_name = {source["name"]: source for source in sources}
    cases = []

    def add(case_id, name, **options):
        if name not in by_name:
            return
        merged = dict(GIF_ENCODE_DEFAULTS, **options)
        frames = by_name[name]["frames"]
        colours = {p[:3] for frame in frames for p in frame if p[3] >= 128}
        transparent = len(frames) > 1 or any(p[3] < 128 for frame in frames for p in frame)
        exact = len(colours) + (1 if transparent else 0) <= merged["maxColors"] or case_id.startswith(GIF_ENCODE_EXACT)
        cases.append({"id": case_id, "source": name, "options": merged, "exact": exact})

    for name in ("size-1x1", "size-7x3", "size-33x65", "colours-255", "colours-256", "colours-257", "two-colour",
                 "transparent", "metadata"):
        add(name, name)
    for prefix, name in (("photo", "photo"), ("colours257", "colours-257")):
        for quantizer in GIF_ENCODE_QUANTIZERS:
            for dither in GIF_ENCODE_DITHERS:
                for count in GIF_ENCODE_MAX_COLORS:
                    add(f"{prefix}-{quantizer}-{dither}-{count}", name, quantizer=quantizer, dither=dither,
                        maxColors=count)
    for name, options in GIF_ENCODE_ANIMATIONS.items():
        for palette in ("local", "global"):
            add(f"{name}-{palette}", name, palette=palette, **options)
    return sorted(cases, key=lambda c: c["id"])


def read_pam16(path):
    """(width, height, samples) of an RGB_ALPHA PAM; 8-bit samples widen to 16 bits (v * 257), as the references
    write them."""
    with open(path, "rb") as f:
        data = f.read()
    end = data.index(b"ENDHDR\n")
    fields = dict(line.split(" ", 1) for line in data[3:end].decode("ascii").splitlines() if " " in line)
    width, height = int(fields["WIDTH"]), int(fields["HEIGHT"])
    samples = data[end + len(b"ENDHDR\n") :]
    if int(fields["MAXVAL"]) == 255:
        samples = b"".join(bytes((v, v)) for v in samples)
    return width, height, samples


def thresholded16(width, height, samples):
    """An RGBA PAM's samples as GIF reads them back: alpha below 128 (of 65535: 32896) transparent (all zero),
    anything else opaque."""
    out = bytearray(len(samples))
    for at in range(0, len(samples), 8):
        if int.from_bytes(samples[at + 6 : at + 8], "big") >= 128 * 257:
            out[at : at + 6] = samples[at : at + 6]
            out[at + 6 : at + 8] = b"\xff\xff"
    return width, height, bytes(out)


def gif_encode_run(command, case_id, label):
    """Runs one tool on a case's output; a failure is that case's error, printed as the tool printed it."""
    try:
        result = subprocess.run(command, capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::{case_id} {label}: timed out after {CASE_TIMEOUT_SECONDS} s")
    if result.returncode != 0:
        message = result.stderr.strip()
        raise GenerateError(f"::error::{case_id} {message if message.startswith(label) else f'{label}: {message}'}")
    return json.loads(result.stdout.strip().splitlines()[-1])


def generate_gif_encode(name, source, tree, work, root, reference_tool, encoder_tool, check_tool, generator_tool):
    """Writes the GIF encode corpus into tree: the sources in cases/, the managed encoder's output for every case in
    references/<id>.gif and encode.json with each output's SHA-256. Every output must be read by libnsgif and giflib
    without error, libnsgif's composited frames must equal the managed decoder's, an exact case must decode to its
    source's thresholded frames, and the metadata case's XMP and ICC must come back as written."""
    cases_dir = os.path.join(tree, "cases")
    command = [generator_tool] if generator_tool else [sys.executable, os.path.join(HERE, "gif_generate.py")]
    run(command + ["--out", cases_dir, "--encode-sources"], timeout=GENERATOR_TIMEOUT_SECONDS)
    listed_path = os.path.join(cases_dir, "sources.json")
    with open(listed_path, encoding="utf-8") as f:
        listed = json.load(f)
    os.remove(listed_path)
    sources = []
    for entry in listed:
        frames = []
        for frame in entry["frames"]:
            width, height, samples = read_pam16(os.path.join(cases_dir, frame))
            frames.append([tuple(samples[at + 2 * c] for c in range(4)) for at in range(0, len(samples), 8)])
        sources.append({"name": entry["name"], "frames": frames})
    cases = gif_encode_cases(sources)
    try:
        check_caps(name, {}, tree, len(cases), root)
    except GenerateError as error:
        raise GenerateError(f"::error::conformance/{name}: {str(error).removeprefix('::error::')}") from error

    if reference_tool and check_tool:
        tool, check = reference_tool, check_tool
    else:
        built = build_libnsgif_giflib(source)
        tool, check = reference_tool or built[0], check_tool or built[1]
    host = [encoder_tool] if encoder_tool else encode_host(work, "gif-encode-host", GIF_ENCODE_HOST)
    dotnet = run(host + ["--version"]).stdout.strip()
    version = f"{run([tool, '--version']).stdout.strip()}; {run([check, '--version']).stdout.strip()}"
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    entries = {entry["name"]: entry for entry in listed}
    for case in cases:
        entry = entries[case["source"]]
        case_file = os.path.join(work, f"{case['id']}.json")
        blocks = {kind: os.path.join(cases_dir, entry[kind]) if entry.get(kind) else None for kind in ("icc", "xmp")}
        with open(case_file, "w", encoding="utf-8") as f:
            json.dump({"id": case["id"], "frames": [os.path.join(cases_dir, frame) for frame in entry["frames"]],
                       "delaysMs": entry["delaysMs"], "options": case["options"], **blocks}, f)
        output = os.path.join(tree, "references", f"{case['id']}.gif")
        run(host + ["encode", case_file, output], timeout=CASE_TIMEOUT_SECONDS)
        case["sha256"] = file_sha256(output)
        gif_encode_check(tool, check, host, case, entry, cases_dir, output, work, blocks)
    try:
        check_caps(name, source, tree, len(cases), root)
    except GenerateError as error:
        raise GenerateError(f"::error::conformance/{name}: {str(error).removeprefix('::error::')}") from error
    files = sorted(os.listdir(cases_dir))
    corpus = {"schemaVersion": 1,
              "reference": {"library": "libnsgif-giflib", "version": version, "compiler": compiler, "os": os_name(),
                            "dotnet": dotnet},
              "sources": [{"name": e["name"], "frames": [f"cases/{f}" for f in e["frames"]], "delaysMs": e["delaysMs"],
                           "icc": f"cases/{e['icc']}" if e.get("icc") else None,
                           "xmp": f"cases/{e['xmp']}" if e.get("xmp") else None} for e in listed],
              "files": [{"file": f"cases/{f}", "sha256": file_sha256(os.path.join(cases_dir, f))} for f in files],
              "cases": [{key: case[key] for key in ("id", "source", "options", "sha256", "exact")} for case in cases]}
    write_json(os.path.join(tree, "encode.json"), corpus)


def gif_encode_check(tool, check, host, case, entry, cases_dir, output, work, blocks):
    """The checks of spec section 6 on one encoded case."""
    case_id = case["id"]
    checked = gif_encode_run([check, output, os.path.join(work, f"{case_id}-giflib")], case_id, "giflib")
    reference = gif_encode_run([tool, output, os.path.join(work, f"{case_id}-nsgif")], case_id, "libnsgif")
    if reference["frameErrors"]:
        raise GenerateError(f"::error::{case_id} libnsgif fails frames {reference['frameErrors']}")
    managed = gif_encode_run(host + ["decode", output, os.path.join(work, f"{case_id}-managed")], case_id, "managed")
    if reference["frames"] != managed["frames"]:
        raise GenerateError(f"::error::{case_id} libnsgif decodes {reference['frames']} frames; the managed decoder "
                            f"{managed['frames']}")
    for k in range(managed["frames"]):
        ours = read_pam16(os.path.join(work, f"{case_id}-managed-{k}.pam"))
        if read_pam16(os.path.join(work, f"{case_id}-nsgif-{k}.pam")) != ours:
            raise GenerateError(f"::error::{case_id} libnsgif frame {k} differs from the managed decoder")
        if case["exact"] and (k >= len(entry["frames"]) or
                              thresholded16(*read_pam16(os.path.join(cases_dir, entry["frames"][k]))) != ours):
            raise GenerateError(f"::error::{case_id} frame {k} differs from the thresholded source")
    if case["exact"] and managed["frames"] != len(entry["frames"]):
        raise GenerateError(f"::error::{case_id} decodes {managed['frames']} frames; the source has "
                            f"{len(entry['frames'])}")
    for kind, path in blocks.items():
        if path is None:
            continue
        expected = file_sha256(path)
        if managed[f"{kind}Sha256"] != expected or checked[f"{kind}Sha256"] != expected:
            raise GenerateError(f"::error::{case_id} {kind} differs")


def simple_encode_sources(photo):
    """The sources of spec section 6 by name: {"width", "height", "file" (its name under sources/), "data" (the file's
    bytes)}, with "pixels" ((r, g, b, a) in raster order) for an 8-bit image and "channels" for a float one. An image
    is an RGB_ALPHA PAM (MAXVAL 255, or 65535 for wide); float-gray and float-rgb are raw little-endian float rows,
    top-down, every value a whole 255th so that pfmtopam can check it. photo is read_pnm's tuple of the png-encode
    photograph, cropped at its top-left corner."""
    def grid(w, h, pixel):
        return w, h, [pixel(x, y) for y in range(h) for x in range(w)]

    def five(v):
        return (v << 3) | (v >> 2)

    def six(v):
        return (v << 2) | (v >> 4)

    def icon(n):
        def pixel(x, y):
            distance = (2 * x + 1 - n) ** 2 + (2 * y + 1 - n) ** 2
            alpha = 255 if distance <= (n - 2) ** 2 else 128 if distance <= n * n else 0
            return x * 255 // (n - 1), y * 255 // (n - 1), (x ^ y) & 255, alpha
        return grid(n, n, pixel)

    def indexed(colour, index):
        return lambda x, y: (*colour(index(x, y)), 255)

    width, height, depth, pixels = photo
    pw, ph = SIMPLE_ENCODE_PHOTO
    if depth != 3 or width < pw or height < ph:
        raise GenerateError(f"the photograph is {width}x{height} of depth {depth}; the encode corpora crop {pw}x{ph} RGB")
    eight = {
        "size-1x1": grid(1, 1, lambda x, y: (200, 100, 50, 255)),
        "size-7x3": grid(7, 3, lambda x, y: ((x * 36 + y * 10) & 255, (y * 120 + x * 7) & 255, (x * y * 17 + 30) & 255, 255)),
        "size-33x65": grid(33, 65, lambda x, y: ((x * 7 + y * 3) & 255, (x * 5 ^ y * 11) & 255, (x + y * 2) & 255, 255)),
        "photo": (pw, ph, [(*pixels[(y * width + x) * 3 : (y * width + x) * 3 + 3], 255)
                           for y in range(ph) for x in range(pw)]),
        "colours-2": grid(16, 16, lambda x, y: (20, 40, 200, 255) if (x // 4 + y // 4) % 2 else (250, 220, 30, 255)),
        "colours-16": grid(16, 16, indexed(lambda i: (i * 17, 255 - i * 17, (i * 53) & 255),
                                           lambda x, y: x // 4 + 4 * (y // 4))),
        "colours-256": grid(16, 16, indexed(lambda i: (i, 255 - i, (i * 7) & 255), lambda x, y: y * 16 + x)),
        "colours-257": grid(17, 16, indexed(lambda i: (i & 255, (i * 3) & 255, 80 + (i >> 8)),
                                            lambda x, y: min(y * 17 + x, 256))),
        "alpha": grid(16, 16, lambda x, y: (y * 16 + x, 255 - (y * 16 + x), ((y * 16 + x) * 5) & 255,
                                            (0, 64, 128, 255)[(x // 4 + y // 8) % 4])),
        "gray": grid(16, 16, lambda x, y: ((x * 16 + y) & 255,) * 3 + (255,)),
        "gray-alpha": grid(16, 16, lambda x, y: ((x * 16 + y) & 255,) * 3 + ((y * 16 + x * 3) & 255,)),
        # 257 rows of 1,024 bytes as Rgba8: TiffEncoder's 256 KiB strips hold 256 of them.
        "strips": grid(256, 257, lambda x, y: (x, y & 255, (x * 3 + y * 5) & 255, (x ^ y) & 255)),
        "bits": grid(13, 9, lambda x, y: (255, 255, 255, 255) if (x * y + x) % 3 == 0 else (0, 0, 0, 255)),
        "bits-555": grid(16, 16, lambda x, y: (five((x * 2 + (y & 1)) & 31), five((y * 2) & 31), five((x + y) & 31), 255)),
        "bits-565": grid(16, 16, lambda x, y: (five((x * 2 + (y & 1)) & 31), six((x * 4 + y) & 63), five((x + y) & 31),
                                               255)),
        **{f"icon-{n}": icon(n) for n in (16, 32, 48, 256)},
    }
    sources = {}
    for name, (w, h, image) in eight.items():
        head = f"P7\nWIDTH {w}\nHEIGHT {h}\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode("ascii")
        sources[name] = {"width": w, "height": h, "file": f"{name}.pam", "pixels": image,
                         "data": head + b"".join(bytes(pixel) for pixel in image)}
    w, h = 9, 5
    wide = [((x * 4369 + y * 257) & 0xFFFF, (y * 4099 + x) & 0xFFFF, (x * y * 251 + 1000) & 0xFFFF,
             65535 - (x + y) * 1000) for y in range(h) for x in range(w)]
    head = f"P7\nWIDTH {w}\nHEIGHT {h}\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode("ascii")
    sources["wide"] = {"width": w, "height": h, "file": "wide.pam",
                       "data": head + b"".join(v.to_bytes(2, "big") for pixel in wide for v in pixel)}
    w, h = 6, 4
    for name, channels in (("float-gray", 1), ("float-rgb", 3)):
        values = [((x * 37 + y * 11 + c * 83) % 256) / 255 for y in range(h) for x in range(w) for c in range(channels)]
        sources[name] = {"width": w, "height": h, "file": f"{name}.f32", "channels": channels,
                         "data": struct.pack(f"<{len(values)}f", *values)}
    return sources


def simple_encode_cases(fmt, sources):
    """One format's cases of spec section 6 over simple_encode_sources' images: [{"id", "sources", "frameFormat",
    "options", "exact"}] sorted by id, with "icc" for bmp and "codec" for ico. Option values are the C# member names.
    A case is exact when its output must decode back to its frames: always for PNM and QOI; for the others when the
    depth or kind stores the frame's alpha and colours unchanged."""
    def traits(name):
        image = sources[name]["pixels"]
        return {"opaque": all(p[3] == 255 for p in image), "rgb": len({p[:3] for p in image}), "rgba": len(set(image)),
                "Rgb555": all(((c >> 3) << 3) | (c >> 5) == c for p in image for c in p[:3]),
                "Rgb565": all(((c >> 3) << 3) | (c >> 5) == c for p in image for c in (p[0], p[2]))
                          and all(((p[1] >> 2) << 2) | (p[1] >> 6) == p[1] for p in image)}

    sizes = ("size-1x1", "size-7x3", "size-33x65")
    colours = ("photo", "colours-2", "colours-16", "colours-256", "colours-257", "alpha")
    reductions = [(quantizer, dither) for quantizer in ("MedianCut", "Wu") for dither in ("None", "FloydSteinberg", "Ordered")]
    reduction = {"quantizer": "MedianCut", "dither": "None"}
    cases = []

    def bmp(case_id, name, frame="Bgra8", icc=False, **options):
        merged = {"depth": "Auto", "rle": False, **reduction, **options}
        depth, held = merged["depth"], traits(name)
        exact = (depth in ("Auto", "Argb32") or (depth == "Rgb24" and held["opaque"])
                 or (depth.startswith("Indexed") and held["opaque"] and held["rgb"] <= 1 << int(depth[7:]))
                 or (depth in ("Rgb555", "Rgb565") and held["opaque"] and held[depth]))
        cases.append({"id": case_id, "sources": [name], "frameFormat": frame, "options": merged,
                      "icc": SIMPLE_ENCODE_ICC if icc else None, "exact": exact})

    def ico(case_id, names, codec="ico", frame="Bgra8", **options):
        merged = {"depth": "Argb32", "pngThreshold": 256, **reduction, "hotspots": [], **options}
        depth, threshold = merged["depth"], merged["pngThreshold"]

        def kept(name):
            if threshold is not None and max(sources[name]["width"], sources[name]["height"]) >= threshold:
                return True
            held = traits(name)
            return depth == "Argb32" or (held["opaque"] and (depth == "Rgb24" or held["rgb"] <= 1 << int(depth[7:])))

        cases.append({"id": case_id, "codec": codec, "sources": list(names), "frameFormat": frame, "options": merged,
                      "exact": all(kept(name) for name in names)})

    def tga(case_id, name, frame="Bgra8", **options):
        merged = {"kind": "Auto", "rle": False, "bottomUp": False, **reduction, **options}
        kind, held = merged["kind"], traits(name)
        exact = (kind in ("Auto", "TrueColor32", "Gray8", "GrayAlpha16") or (kind == "TrueColor24" and held["opaque"])
                 or (kind == "ColorMapped8" and held["rgba"] <= 256))
        cases.append({"id": case_id, "sources": [name], "frameFormat": frame, "options": merged, "exact": exact})

    def pnm(name, frame, named="Auto", plain=False):
        cases.append({"id": f"{name}-{frame.lower()}-{named.lower()}{'-plain' if plain else ''}", "sources": [name],
                      "frameFormat": frame, "options": {"format": named, "plain": plain}, "exact": True})

    def qoi(name, frame, linear=False):
        cases.append({"id": f"{name}-{frame.lower()}{'-linear' if linear else ''}", "sources": [name],
                      "frameFormat": frame, "options": {"linearColorspace": linear}, "exact": True})

    if fmt == "bmp":
        depths = ("Auto", "Indexed1", "Indexed4", "Indexed8", "Rgb555", "Rgb565", "Rgb24", "Argb32")
        for name in sizes + colours:
            for depth in depths:
                bmp(f"{name}-{depth.lower()}", name, depth=depth)
            for depth in ("Indexed4", "Indexed8"):
                bmp(f"{name}-{depth.lower()}-rle", name, depth=depth, rle=True)
        bmp("bits-555-rgb555", "bits-555", depth="Rgb555")
        bmp("bits-565-rgb565", "bits-565", depth="Rgb565")
        for name in ("photo", "alpha"):
            for depth in ("Auto", "Indexed4", "Indexed8", "Rgb24", "Argb32"):
                bmp(f"{name}-{depth.lower()}-icc", name, icc=True, depth=depth)
        bmp("photo-indexed8-rle-icc", "photo", icc=True, depth="Indexed8", rle=True)
        for name in ("colours-257", "photo"):
            for quantizer, dither in reductions[1:]:
                bmp(f"{name}-indexed8-{quantizer.lower()}-{dither.lower()}", name, depth="Indexed8", quantizer=quantizer,
                    dither=dither)
        for name, depth in (("photo", "Rgb24"), ("alpha", "Argb32"), ("colours-16", "Indexed4")):
            bmp(f"{name}-{depth.lower()}-rgba8", name, frame="Rgba8", depth=depth)
    elif fmt == "ico":
        icons = ("icon-16", "icon-32", "icon-48", "icon-256")
        for depth in ("Argb32", "Rgb24", "Indexed8", "Indexed4", "Indexed1"):
            ico(f"icons-{depth.lower()}", icons, depth=depth)
        for threshold, label in ((None, "bitmaps"), (48, "png-from-48")):
            for depth in ("Argb32", "Indexed8"):
                ico(f"icons-{depth.lower()}-{label}", icons, depth=depth, pngThreshold=threshold)
        ico("icons-argb32-rgba8", icons, frame="Rgba8")
        for quantizer, dither in reductions:
            ico(f"colours-257-indexed8-{quantizer.lower()}-{dither.lower()}", ["colours-257"], depth="Indexed8",
                quantizer=quantizer, dither=dither)
        # No image under 16 pixels: libnsbmp 0.1.7 takes an entry's size for a file's and refuses one shorter than a
        # 14-byte file header, the bitmap header and the palette, which a 1x1 entry is.
        for name, depths in (("colours-2", ("Indexed1", "Indexed4")),
                             ("colours-16", ("Indexed4", "Indexed8", "Indexed1", "Rgb24")), ("colours-256", ("Indexed8",)),
                             ("alpha", ("Argb32", "Rgb24", "Indexed8")), ("photo", ("Rgb24", "Indexed8"))):
            for depth in depths:
                ico(f"{name}-{depth.lower()}", [name], depth=depth)
        ico("cursors-argb32", icons, codec="cur", hotspots=[[0, 0], [5, 7], [47, 47], [128, 200]])
        ico("cursors-indexed8-bitmaps", icons, codec="cur", depth="Indexed8", pngThreshold=None,
            hotspots=[[15, 15], [0, 31], [24, 24], [255, 0]])
        ico("cursor-icon-32", ["icon-32"], codec="cur")
        ico("cursor-alpha-rgb24", ["alpha"], codec="cur", depth="Rgb24", hotspots=[[3, 4]])
    elif fmt == "tga":
        variants = [(rle, bottom_up) for rle in (False, True) for bottom_up in (False, True)]

        def label(name, kind, rle, bottom_up):
            return f"{name}-{kind.lower()}{'-rle' if rle else ''}{'-bottomup' if bottom_up else ''}"

        for rle, bottom_up in variants:
            for name in ("photo", "alpha"):
                for kind in ("Auto", "TrueColor16", "TrueColor24", "TrueColor32", "ColorMapped8"):
                    tga(label(name, kind, rle, bottom_up), name, kind=kind, rle=rle, bottomUp=bottom_up)
            for name, kind, frame in (("gray", "Gray8", "Gray8"), ("gray-alpha", "GrayAlpha16", "GrayAlpha8")):
                tga(label(name, kind, rle, bottom_up), name, frame=frame, kind=kind, rle=rle, bottomUp=bottom_up)
                tga(label(name, "Auto", rle, bottom_up), name, frame=frame, rle=rle, bottomUp=bottom_up)
        for name in sizes + ("colours-2", "colours-16", "colours-256", "colours-257"):
            for kind, rle, bottom_up in (("Auto", False, False), ("TrueColor24", True, False), ("ColorMapped8", True, False),
                                         ("TrueColor16", False, True), ("TrueColor32", True, True)):
                tga(label(name, kind, rle, bottom_up), name, kind=kind, rle=rle, bottomUp=bottom_up)
        for name in ("colours-257", "photo"):
            for quantizer, dither in reductions[1:]:
                tga(f"{name}-colormapped8-{quantizer.lower()}-{dither.lower()}", name, kind="ColorMapped8",
                    quantizer=quantizer, dither=dither)
        tga("photo-truecolor24-rgba8", "photo", frame="Rgba8", kind="TrueColor24")
        tga("alpha-truecolor32-rle-rgba8", "alpha", frame="Rgba8", kind="TrueColor32", rle=True)
    elif fmt == "pnm":
        for name in sizes + ("photo",):
            for frame, named in (("Rgb8", "Ppm"), ("Gray8", "Pgm")):
                for plain in (False, True):
                    pnm(name, frame, named, plain)
            for frame in ("Rgb8", "Rgba8"):
                pnm(name, frame)
                pnm(name, frame, "Pam")
        pnm("photo", "Bgra8", "Pam")
        for frame in ("Gray8", "Rgb8"):
            pnm("photo", frame, plain=True)
        for name, frame in (("gray", "Gray8"), ("gray-alpha", "GrayAlpha8"), ("alpha", "Rgba8"), ("alpha", "Bgra8"),
                            ("bits", "Gray8")):
            pnm(name, frame)
            pnm(name, frame, "Pam")
        pnm("gray", "Gray8", "Pgm")
        for plain in (False, True):
            pnm("bits", "Gray8", "Pbm", plain)
        for frame, named in (("Gray16", "Pgm"), ("Rgb16", "Ppm")):
            for plain in (False, True):
                pnm("wide", frame, named, plain)
                pnm("wide", frame, plain=plain)
        for frame in ("Gray16", "GrayAlpha16", "Rgb16", "Rgba16"):
            pnm("wide", frame, "Pam")
        for frame in ("GrayAlpha16", "Rgba16"):
            pnm("wide", frame)
        for name, frame in (("float-gray", "GrayFloat32"), ("float-rgb", "RgbFloat32")):
            pnm(name, frame)
            pnm(name, frame, "Pfm")
    elif fmt == "qoi":
        for name in sizes + colours:
            for frame in ("Rgb8", "Rgba8"):
                qoi(name, frame)
        for name in ("photo", "alpha"):
            qoi(name, "Bgra8")
            for frame in ("Rgb8", "Rgba8", "Bgra8"):
                qoi(name, frame, linear=True)
    elif fmt == "tiff":
        # Deflate's bytes depend on the runtime's zlib, so its cases hash the strips inflated.
        def tiff(name, frame, compression, icc=False):
            cases.append({"id": f"{name}-{frame.lower()}-{compression.lower()}{'-icc' if icc else ''}", "sources": [name],
                          "frameFormat": frame, "options": {"compression": compression},
                          "icc": SIMPLE_ENCODE_ICC if icc else None, "exact": True,
                          "hashMode": "inflated" if compression == "Zip" else "file"})

        for compression in TIFF_ENCODE_COMPRESSIONS:
            for frame, name in TIFF_ENCODE_FRAMES:
                tiff(name, frame, compression)
            for name in sizes:
                tiff(name, "Rgb8", compression)
            for frame in ("Rgba8", "Rgba16"):
                tiff("strips", frame, compression)
        for compression in ("Lzw", "Zip"):
            tiff("photo", "Rgb8", compression, icc=True)
    else:
        raise GenerateError(f"no encode cases for {fmt}")
    return sorted(cases, key=lambda case: case["id"])


def simple_encode_frame(directory, entry, frame_format):
    """(width, height, samples) of a source as a frame of the named format, in the canonical rgba16 form the managed
    decode is written in: an 8-bit format keeps each sample's high byte (v * 257), a gray format takes the red
    channel, and a format without alpha is opaque."""
    width, height, samples = read_pam16(os.path.join(directory, entry["file"]))
    out = bytearray(samples)
    if frame_format.endswith("8"):
        out[1::2] = out[0::2]
    if frame_format.startswith("Gray"):
        for channel in (2, 4):
            out[channel::8] = out[0::8]
            out[channel + 1 :: 8] = out[1::8]
    if frame_format not in SIMPLE_ENCODE_ALPHA_FORMATS:
        opaque = b"\xff" * (width * height)
        out[6::8] = opaque
        out[7::8] = opaque
    return width, height, bytes(out)


def simple_encode_reference(fmt, case, tool, output, scratch):
    """Decodes one output with its format's reference tool: ("refuses", its message, []) or ("decodes", "", the
    frames as read_pam16 tuples, an icon's in directory order). ico_reference reads a cursor's entries itself, each
    handed to libnsbmp as a one-entry icon, and a PNG entry with libpng."""
    case_id = case["id"]
    if fmt == "tiff":
        return tiff_encode_reference(case_id, tool, output, scratch)
    target = os.path.join(scratch, f"{case_id}-reference" + ("" if fmt == "ico" else ".pam"))
    try:
        result = subprocess.run([tool, output, target], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::{case_id}: the reference tool timed out after {CASE_TIMEOUT_SECONDS} s") from None
    message = " | ".join(result.stderr.split("\n")).strip(" |")
    if result.returncode == 3:
        return "refuses", message, []
    if result.returncode != 0:
        raise GenerateError(f"::error::{case_id}: the reference tool failed: exit {result.returncode}: {message}")
    if fmt != "ico":
        return "decodes", "", [read_pam16(target)]
    return "decodes", "", [read_pam16(f"{target}-{line.split()[0]}.pam") for line in result.stdout.splitlines()]


def tiff_encode_reference(case_id, tool, output, scratch):
    """simple_encode_reference for TIFF: tiff_reference's decode of page 0, which must be the file's only page, read
    with no libtiff message ("warns" with them otherwise); exit 2 is a refusal."""
    prefix = os.path.join(scratch, f"{case_id}-reference")
    try:
        result = subprocess.run([tool, output, prefix], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::{case_id}: the reference tool timed out after {CASE_TIMEOUT_SECONDS} s") from None
    message = " | ".join(result.stderr.split("\n")).strip(" |")
    if result.returncode == 2:
        return "refuses", message, []
    if result.returncode != 0:
        raise GenerateError(f"::error::{case_id}: the reference tool failed: exit {result.returncode}: {message}")
    lines = result.stdout.splitlines()
    notes = [line.split("\t", 3)[-1] for line in lines if line.startswith("diag\t")]
    pages = [line for line in lines if line.startswith("page\t")]
    ends = [line for line in lines if line.startswith("end\t")]
    if notes or len(pages) != 1 or ends != ["end\tchain\t"]:
        return "warns", " | ".join(notes or pages + ends), []
    return "decodes", "", [read_pam16(f"{prefix}-0.pam")]


def tiff_inflated_sha256(path):
    """The SHA-256 of a TIFF's strips inflated, in order: page 0's StripOffsets and StripByteCounts read from the
    classic little-endian file TiffEncoder writes, each strip a zlib stream (SimpleEncodeCorpus.Hash's "inflated")."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:4] != b"II*\0":
        raise GenerateError(f"::error::{path}: not a classic little-endian TIFF")
    ifd = int.from_bytes(data[4:8], "little")
    arrays = {}
    for i in range(int.from_bytes(data[ifd : ifd + 2], "little")):
        tag, kind, count, field = struct.unpack_from("<HHII", data, ifd + 2 + 12 * i)
        if tag in (273, 279):
            if kind != 4:
                raise GenerateError(f"::error::{path}: tag {tag} has type {kind}, not LONG")
            at = ifd + 2 + 12 * i + 8 if count == 1 else field
            arrays[tag] = struct.unpack_from(f"<{count}I", data, at)
    digest = hashlib.sha256()
    for offset, count in zip(arrays[273], arrays[279], strict=True):
        digest.update(zlib.decompress(data[offset : offset + count]))
    return digest.hexdigest()


def simple_encode_same(case, decoded, managed):
    """Whether the reference's frames are the managed decoder's. A 16-bit BMP is compared on the bits it stores:
    libnsbmp widens a 5 or 6-bit channel with zero low bits where the decoder replicates the top ones (list B (h))."""
    depth = case["options"].get("depth")
    if depth not in ("Rgb555", "Rgb565") or "codec" in case:
        return decoded == managed
    if [frame[:2] for frame in decoded] != [frame[:2] for frame in managed]:
        return False
    shifts = (3, 2 if depth == "Rgb565" else 3, 3)
    for (_, _, ours), (_, _, theirs) in zip(managed, decoded):
        for channel, shift in enumerate(shifts):
            if any(a >> shift != b >> shift for a, b in zip(ours[2 * channel :: 8], theirs[2 * channel :: 8])):
                return False
        if ours[6::8] != theirs[6::8] or ours[7::8] != theirs[7::8]:
            return False
    return len(decoded) == len(managed)


def simple_encode_check(name, document, case, directory, output, managed_prefix, tools, scratch, oracle_ids):
    """The reference checks of spec section 6 on one encoded case; returns what fails. document is the encode.json
    holding the case and directory its corpus; output is the managed encoder's file and managed_prefix that file as
    the managed decoder read it back (<prefix>-<k>.pam, or <prefix>.f32); tools maps a reference tool's name to its
    path. The format's reference tool must read the output to the managed decoder's pixels, a PFM being checked by
    pfmtopam instead; an exact case's managed decode must be its frames; a QOI must be qoi_encode's bytes. A case
    of oracle_ids (source.json's generatorOracle) is one the reference does not read, so it must be exact."""
    fmt = name.removesuffix("-encode")
    case_id = case["id"]
    os.makedirs(scratch, exist_ok=True)
    by_name = {source["name"]: source for source in document["sources"]}
    entries = [by_name[source] for source in case["sources"]]
    tool_name = simple_encode_tool_names(FORMATS[name]["build"])[0]
    failures = []
    if case["frameFormat"].endswith("Float32"):
        entry, managed = entries[0], f"{managed_prefix}.f32"
        failures += pfmtopam_problems({"id": case_id, "width": entry["width"], "height": entry["height"],
                                       "channels": entry["channels"]}, tools["pfmtopam"], output, managed)
        with open(managed, "rb") as a, open(os.path.join(directory, entry["file"]), "rb") as b:
            if case["exact"] and a.read() != b.read():
                failures.append(f"{case_id}: the managed decode differs from its source {entry['name']}")
        return failures

    frames = [simple_encode_frame(directory, entry, case["frameFormat"]) for entry in entries]
    paths = [f"{managed_prefix}-{k}.pam" for k in range(len(frames) + 1)]
    if not all(os.path.isfile(path) for path in paths[:-1]) or os.path.isfile(paths[-1]):
        return [f"{case_id}: the managed decoder does not keep one frame for each of its {len(frames)} sources"]
    managed = [read_pam16(path) for path in paths[:-1]]
    state, message, decoded = simple_encode_reference(fmt, case, tools[tool_name], output, scratch)
    reads = state == "decodes" and simple_encode_same(case, decoded, managed)
    if case_id in oracle_ids:
        if reads:
            failures.append(f"{case_id}: source.json lists it under generatorOracle, but {tool_name} reads it")
        if not case["exact"]:
            failures.append(f"{case_id}: source.json lists it under generatorOracle, where only its source vouches for "
                            f"it, and it is not exact")
    elif state == "refuses":
        failures.append(f"{case_id}: {tool_name} refuses it ({message})")
    elif state == "warns":
        failures.append(f"{case_id}: {tool_name} reads it with libtiff's messages, or as other than one page ({message})")
    elif not reads:
        failures.append(f"{case_id}: {tool_name} decodes other pixels than the managed decoder")
    if case["exact"] and managed != frames:
        failures.append(f"{case_id}: the managed decode differs from its source {', '.join(case['sources'])}")
    if fmt == "qoi":
        canonical = os.path.join(scratch, f"{case_id}-frame.pam")
        expected = os.path.join(scratch, f"{case_id}-qoi_encode.qoi")
        write_pam16(canonical, *frames[0])
        result = subprocess.run([tools[tool_name], "--encode", canonical, "3" if case["frameFormat"] == "Rgb8" else "4",
                                 expected], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
        if result.returncode != 0:
            failures.append(f"{case_id}: qoi_encode refuses its frame ({result.stderr.strip()})")
        else:
            with open(expected, "rb") as a, open(output, "rb") as b:
                reference = bytearray(a.read())
                # qoi_reference --encode writes the sRGB colourspace byte; the header's byte 13 is the only difference.
                reference[13] = 1 if case["options"]["linearColorspace"] else 0
                if bytes(reference) != b.read():
                    failures.append(f"{case_id}: its bytes are not qoi_encode's (qoi_reference --encode)")
    return failures


def simple_encode_tool_names(build):
    """The reference tools of an encode corpus's recipe, the reader first."""
    return ("tiff_reference",) if build == "libtiff" else SIMPLE_RECIPES[build][1]


def simple_encode_tools(spec, source, root, reference_tool):
    """{tool: path} of an encode corpus's reference tools: beside reference_tool when one is given, else built from
    the decode corpus's pins."""
    if reference_tool:
        return {tool: os.path.join(os.path.dirname(os.path.abspath(reference_tool)), tool)
                for tool in simple_encode_tool_names(spec["build"])}
    if spec["build"] == "libtiff":
        return {"tiff_reference": build_libtiff(reference_pin(source, root))}
    return build_simple_reference(spec["build"], reference_pin(source, root))


def simple_encode_run(name, document, directory, cases_file, host, tools, work, oracle, recorded):
    """Runs the host over cases_file and checks every case without a pending mark; returns what fails. With recorded,
    each output's SHA-256 must be the one its case records; without, it is written into the case."""
    fmt = name.removesuffix("-encode")
    out = os.path.join(work, "outputs")
    run(host + [fmt, cases_file, out], timeout=GENERATOR_TIMEOUT_SECONDS)
    failures = [f"{case_id}: source.json lists it under generatorOracle and the corpus has no such case"
                for case_id in sorted(oracle - {case["id"] for case in document["cases"]})]
    for case in document["cases"]:
        case_id = case["id"]
        output = os.path.join(out, f"{case_id}.{case.get('codec', fmt)}")
        digest = tiff_inflated_sha256(output) if case.get("hashMode") == "inflated" else file_sha256(output)
        if not recorded:
            case["sha256"] = digest
        elif digest != case["sha256"]:
            failures.append(f"{case_id}: the managed encoder writes {digest}; the corpus records {case['sha256']}")
        if case.get("pending"):
            continue
        failures += simple_encode_check(name, document, case, directory, output, os.path.join(out, f"{case_id}-managed"),
                                        tools, os.path.join(work, "scratch"), oracle)
    return failures


def generate_simple_encode(name, spec, source, tree, work, root, reference_tool, encoder_tool, carry_from):
    """Writes a simple format's encode corpus into tree: the sources in sources/ and encode.json with the SHA-256 of
    the managed encoder's output for every case; the outputs themselves are not kept. Every output passes
    simple_encode_check. A case the committed corpus marks pending keeps its mark and is not checked."""
    fmt = name.removesuffix("-encode")
    for sub in ("cases", "references"):
        os.rmdir(os.path.join(tree, sub))
    sources_dir = os.path.join(tree, "sources")
    os.makedirs(sources_dir)
    photos = [entry for entry in source.get("sources", []) if entry["kind"] == "generator"]
    if len(photos) != 1:
        raise GenerateError(f"{name} needs exactly one generator source, the photograph")
    photo = os.path.join(work, "photo.pam")
    generator_image(photos[0], work, photo)
    images = simple_encode_sources(read_pnm(photo))
    cases = simple_encode_cases(fmt, images)
    if carry_from and os.path.isfile(os.path.join(carry_from, "encode.json")):
        marks = {case["id"]: case["pending"] for case in load_encode(carry_from)["cases"] if case.get("pending")}
        for case in cases:
            if case["id"] in marks:
                case["pending"] = marks[case["id"]]
    used = sorted({source_name for case in cases for source_name in case["sources"]})
    for source_name in used:
        with open(os.path.join(sources_dir, images[source_name]["file"]), "wb") as f:
            f.write(images[source_name]["data"])
    if any(case.get("icc") for case in cases):
        with open(os.path.join(tree, SIMPLE_ENCODE_ICC), "wb") as f:
            f.write(png_icc_block())
    check_caps(name, source, tree, len(cases), root)

    tools = simple_encode_tools(spec, source, root, reference_tool)
    host = [encoder_tool] if encoder_tool else encode_host(work, "simple-encode-host", SIMPLE_ENCODE_HOST)
    reference = tools[simple_encode_tool_names(spec["build"])[0]]
    document = {"schemaVersion": 1,
                "format": name,
                "reference": {"library": spec["build"], "version": run([reference, "--version"]).stdout.strip(),
                              "compiler": "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip(),
                              "os": os_name(), "dotnet": run(host + ["--version"]).stdout.strip()},
                "sources": [{"name": source_name, "file": f"sources/{images[source_name]['file']}",
                             **{key: images[source_name][key] for key in ("width", "height", "channels")
                                if key in images[source_name]}} for source_name in used],
                "cases": cases}
    cases_file = os.path.join(tree, "encode.json")
    write_json(cases_file, document)
    oracle = {entry["id"] for entry in source.get("generatorOracle", [])}
    failures = simple_encode_run(name, document, tree, cases_file, host, tools, work, oracle, recorded=False)
    if failures:
        raise GenerateError("::error::" + "\n::error::".join(f"conformance/{name}: {line}" for line in failures))
    order = ("id", "codec", "sources", "frameFormat", "options", "icc", "sha256", "hashMode", "exact", "pending")
    document["cases"] = [{key: case[key] for key in order if key in case} for case in cases]
    write_json(cases_file, document)


def verify_simple_encode(name, spec, committed, root, reference_tool=None, encoder_tool=None):
    """The reference half of references=<fmt>-encode:verify: every case of the committed corpus is encoded again by
    simple-encode-host, must give its recorded SHA-256 and must pass simple_encode_check. Returns the exit status."""
    document = load_encode(committed)
    with open(os.path.join(root, name, "source.json"), encoding="utf-8") as f:
        source = json.load(f)
    work = tempfile.mkdtemp(prefix=f".verify-{name}-", dir=os.environ.get("TMPDIR"))
    try:
        tools = simple_encode_tools(spec, source, root, reference_tool)
        host = [encoder_tool] if encoder_tool else encode_host(work, "simple-encode-host", SIMPLE_ENCODE_HOST)
        oracle = {entry["id"] for entry in source.get("generatorOracle", [])}
        failures = simple_encode_run(name, document, committed, os.path.join(os.path.abspath(committed), "encode.json"),
                                     host, tools, work, oracle, recorded=True)
        for line in failures:
            print(f"::error::{line}")
        return 1 if failures else 0
    finally:
        shutil.rmtree(work, ignore_errors=True)


def webp_encode_sources(photo):
    """The sources of spec section 6: {name: (width, height, frames, durationsMs or None)}, each frame the bytes of
    8-bit RGBA in raster order. photo is read_pnm's tuple of the png-encode photograph, used whole as its crop
    (227x149, under 256 in both directions), under an alpha mask and as the pan's backdrop."""
    pw, ph, depth, pixels = photo
    if depth != 3:
        raise GenerateError("the webp-encode photograph must be RGB")
    state = [0x2545F491]

    def random():
        state[0] = (state[0] * 1_664_525 + 1_013_904_223) & 0xFFFFFFFF
        return state[0] >> 8

    def image(w, h, pixel):
        return bytes(v for y in range(h) for x in range(w) for v in pixel(x, y))

    def at(x, y):
        i = (y * pw + x) * 3
        return pixels[i], pixels[i + 1], pixels[i + 2]

    def gradient(w, h, noise=0):
        def pixel(x, y):
            base = (x * 255 // max(w - 1, 1), y * 255 // max(h - 1, 1), (x + y) * 255 // max(w + h - 2, 1))
            return (*(min(255, max(0, v + (random() % (2 * noise + 1)) - noise)) if noise else v for v in base), 255)
        return image(w, h, pixel)

    sources = {}
    for w, h in ((1, 1), (7, 3), (33, 65)):
        sources[f"size-{w}x{h}"] = (w, h, [gradient(w, h)], None)
    # 65,536 noisy pixels: the lossless entropy estimates reach the log calls of lossless_enc.c, which need a
    # histogram total of at least 65,536.
    sources["size-256x256"] = (256, 256, [gradient(256, 256, noise=24)], None)
    sources["photo"] = (pw, ph, [image(pw, ph, lambda x, y: (*at(x, y), 255))], None)
    sources["pal2"] = (48, 32, [image(48, 32, lambda x, y: (200, 40, 40, 255) if (x // 4 + y // 3 + x * y // 64) % 2
                                      else (20, 90, 220, 255))], None)
    # 256 colours, one per 4x4 block: i -> i * 37 mod 256 (and 91, 173) is a bijection, so all differ.
    sources["pal256"] = (64, 64, [image(64, 64, lambda x, y: ((y // 4 * 16 + x // 4) * 37 % 256,
                                                              (y // 4 * 16 + x // 4) * 91 % 256,
                                                              (y // 4 * 16 + x // 4) * 173 % 256, 255))], None)

    def mask(x, y):
        if x < pw // 4 or (x - 3 * pw // 4) ** 2 + (y - ph // 2) ** 2 < (ph // 5) ** 2:
            return 0
        if y < ph // 3:
            return x * 255 // (pw - 1)
        return 255

    # Fully transparent regions keep the photograph's colours, so they vary under alpha 0 (Exact).
    sources["alpha"] = (pw, ph, [image(pw, ph, lambda x, y: (*at(x, y), mask(x, y)))], None)

    tiles = [(random() & 0xFF, random() & 0xFF, random() & 0xFF, 255) for _ in range(64)]
    sprite = [(random() % 8 * 0x1F, random() % 8 * 0x1F, random() % 8 * 0x1F, 255) for _ in range(100)]

    def sprite_frame(k):
        sx, sy = 4 + k * 6, 20 + k * 3
        return image(64, 64, lambda x, y: sprite[(y - sy) * 10 + x - sx] if sx <= x < sx + 10 and sy <= y < sy + 10
                     else tiles[(y // 8) * 8 + x // 8])

    sources["anim-sprite"] = (64, 64, [sprite_frame(k) for k in range(8)], [40, 40, 80, 40, 40, 120, 40, 40])
    sources["anim-pan"] = (64, 48, [image(64, 48, lambda x, y, k=k: (*at(x + k * (pw - 64) // 7, y + k * (ph - 48) // 7),
                                                                       255)) for k in range(8)], [100] * 8)

    def disc(x, y):
        return (x - 24) ** 2 + (y - 24) ** 2 < 16 ** 2

    clear = [
        image(48, 48, lambda x, y: (x * 5, y * 5, 128, 255)),
        image(48, 48, lambda x, y: (x * 5, y * 5, 128, 255) if x >= 24 else (0, 0, 0, 0)),
        image(48, 48, lambda x, y: (0, 0, 0, 0)),
        image(48, 48, lambda x, y: (250, 200, 30, 255) if disc(x, y) else (0, 0, 0, 0)),
    ]
    sources["anim-clear"] = (48, 48, clear, [100, 0, 100, 50])
    still = [image(32, 32, lambda x, y, k=k: ((x * 8 + k * 50) % 256, (y * 8 + k * 30) % 256, k * 60, 255))
             for k in range(4)]
    sources["anim-identical"] = (32, 32, [still[0], still[1], still[1], still[2], still[3]], [70] * 5)
    sources["anim-allsame"] = (24, 24, [still[2][: 24 * 24 * 4]] * 4, [100, 200, 300, 400])

    def bordered(x, y):
        return (0, 0, 0, 0) if x < 4 or y < 4 or x >= 36 or y >= 36 else (x * 6, y * 6, 90, 255)

    sources["anim-cropped-first"] = (40, 40, [image(40, 40, bordered)] + [
        image(40, 40, lambda x, y, k=k: ((x * 6 + k * 40) % 256, y * 6, 90 + k * 20, 255)) for k in range(1, 4)],
        [80] * 4)
    return sources


def webp_encode_case(case_id, source, files, durations, metadata=None, orientation=1, image_format="Rgba8", **options):
    """One webp-encode case: the source's files (a list for an animation), Contracts' options over the defaults."""
    unknown = set(options) - set(WEBP_ENCODE_DEFAULTS)
    if unknown:
        raise GenerateError(f"{case_id}: unknown options {sorted(unknown)}")
    rels = files[source]
    return {"id": case_id, "source": rels if len(rels) > 1 else rels[0], "durationsMs": durations,
            "options": dict(WEBP_ENCODE_DEFAULTS, **options), "metadata": metadata, "orientation": orientation,
            "format": image_format}


def webp_encode_cases(sources, files, blocks):
    """The webp-encode cases of spec section 6, sorted by id, each with its pending mark (webp_encode_pending).
    sources are webp_encode_sources(); files maps a source to its PAM paths and blocks the metadata kinds to theirs."""
    cases = []

    def add(case_id, source, **fields):
        case = webp_encode_case(case_id, source, files, sources[source][3], **fields)
        transparent = any(frame[i] < 255 for frame in sources[source][2] for i in range(3, len(frame), 4))
        case["pending"] = webp_encode_pending(case, transparent)
        cases.append(case)

    def mode(lossless):
        return "lossless" if lossless else "lossy"

    corners = ((False, 75, 4), (False, 0, 0), (False, 100, 6), (True, 75, 4), (True, 0, 0), (True, 100, 6))
    for size in ("1x1", "7x3", "33x65"):
        for lossless, quality, effort in corners:
            add(f"size-{size}-{mode(lossless)}-q{quality}-m{effort}", f"size-{size}", lossless=lossless,
                quality=quality, effort=effort)
    for lossless in (False, True):
        add(f"size-256x256-{mode(lossless)}-q75-m4", "size-256x256", lossless=lossless)
        for quality in WEBP_ENCODE_QUALITIES:
            for effort in WEBP_ENCODE_EFFORTS:
                add(f"photo-{mode(lossless)}-q{quality}-m{effort}", "photo", lossless=lossless, quality=quality,
                    effort=effort)
    for colours in (2, 256):
        for lossless, quality, effort in ((True, 75, 4), (True, 0, 0), (True, 100, 6), (False, 75, 4)):
            add(f"pal{colours}-{mode(lossless)}-q{quality}-m{effort}", f"pal{colours}", lossless=lossless,
                quality=quality, effort=effort)
    alpha = [(False, quality, 4) for quality in WEBP_ENCODE_QUALITIES]
    alpha += [(False, 75, 0), (False, 75, 6), (True, 75, 0), (True, 75, 4), (True, 75, 6), (True, 100, 6)]
    for lossless, quality, effort in alpha:
        add(f"alpha-{mode(lossless)}-q{quality}-m{effort}", "alpha", lossless=lossless, quality=quality,
            effort=effort)
    for exact in (False, True):
        for lossless, quality, effort in ((True, 75, 4), (True, 100, 6), (False, 75, 4)):
            add(f"exact-{int(exact)}-{mode(lossless)}-q{quality}-m{effort}", "alpha", lossless=lossless,
                quality=quality, effort=effort, exact=exact)
    for name in WEBP_ENCODE_ANIMATIONS:
        for distance in WEBP_ENCODE_KEYFRAMES:
            add(f"anim-{name}-k{distance}", f"anim-{name}", lossless=True, maxKeyframeDistance=distance)
            add(f"anim-{name}-k{distance}-lossy", f"anim-{name}", maxKeyframeDistance=distance)
    add("anim-sprite-k0-loop3", "anim-sprite", lossless=True, loopCount=3)
    add("anim-pan-k0-lossy-q90-m6", "anim-pan", quality=90, effort=6)
    add("anim-clear-k0-lossy-q25-m0", "anim-clear", quality=25, effort=0)
    add("anim-sprite-k0-meta", "anim-sprite", lossless=True, orientation=WEBP_ENCODE_ORIENTATION,
        metadata={"icc": blocks["icc"], "exif": blocks["exif"], "xmp": blocks["xmp"]})
    every = {"icc": blocks["icc"], "exif": blocks["exif"], "xmp": blocks["xmp"]}
    for suffix, metadata, orientation, lossless, source in (
        ("icc", {"icc": blocks["icc"], "exif": None, "xmp": None}, 1, False, "size-33x65"),
        ("xmp", {"icc": None, "exif": None, "xmp": blocks["xmp"]}, 1, False, "size-33x65"),
        ("exif", {"icc": None, "exif": blocks["exif"], "xmp": None}, WEBP_ENCODE_ORIENTATION, False, "size-33x65"),
        ("exif-orient1", {"icc": None, "exif": blocks["exif"], "xmp": None}, 1, False, "size-33x65"),
        ("orient8-noexif", None, 8, False, "size-33x65"),
        ("all", every, 8, False, "size-33x65"),
        ("all-lossless", every, 8, True, "size-33x65"),
        ("all-alpha", every, WEBP_ENCODE_ORIENTATION, False, "alpha"),
    ):
        add(f"meta-{suffix}", source, metadata=metadata, orientation=orientation, lossless=lossless)
    for source in ("photo", "alpha"):
        for lossless in (False, True):
            for image_format in ("Rgba8", "Bgra8"):
                add(f"rgba-bgra-{source}-{mode(lossless)}-{image_format.lower()}", source, lossless=lossless,
                    image_format=image_format)
    return sorted(cases, key=lambda c: c["id"])


def webp_encode_pending(case, transparent):
    """The pending mark of a case: the task of the plan that turns it green (Task 18, step 3)."""
    if isinstance(case["source"], list):
        task = 28
    elif case["metadata"] or case["orientation"] != 1 or case["format"] != "Rgba8" or case["id"].startswith("rgba-bgra-"):
        task = 27
    elif case["options"]["lossless"]:
        task = 23
    else:
        task = 26 if transparent else 25
    return WEBP_ENCODE_PENDING.format(task)


def webp_encode_case_file(path, case, directory, metadata=None):
    """Writes the case file webp_encode_reference and webp-encode-host read: case's fields with every path relative to
    the case file. directory holds the corpus paths; metadata, when given, replaces the case's metadata block (paths
    already relative to the case file, or None)."""
    base = os.path.dirname(path)

    def rel(file):
        return None if file is None else os.path.relpath(os.path.join(directory, file), base).replace(os.sep, "/")

    source = case["source"]
    document = {
        "id": case["id"],
        "source": [rel(f) for f in source] if isinstance(source, list) else rel(source),
        "durationsMs": case["durationsMs"],
        "options": case["options"],
        "metadata": {kind: rel(file) for kind, file in case["metadata"].items()} if case["metadata"] else None,
        "orientation": case["orientation"],
        "format": case["format"],
    }
    if metadata is not None:
        document["metadata"] = metadata or None
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(document, indent=2) + "\n")
    return path


def collect_maths_log(texts):
    """The maths.log of the corpus: every line of the --log-maths outputs, sorted and unique."""
    lines = sorted({line for text in texts for line in text.splitlines() if line.strip()})
    return "".join(f"{line}\n" for line in lines)


def run_case_tool(command, case_id, label):
    """Runs a reference tool on one case; a run past CASE_TIMEOUT_SECONDS is a GenerateError, not a traceback."""
    try:
        return subprocess.run(command, capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::{case_id} {label}: timed out after {CASE_TIMEOUT_SECONDS} s")


def webp_encode_run(command, case_id, label):
    result = run_case_tool(command, case_id, label)
    if result.returncode != 0:
        raise GenerateError(f"::error::{case_id} {label} exited {result.returncode}: {result.stderr.strip()}")
    return result


def generate_webp_encode(name, source, tree, work, root, reference_tool, encoder_tool, simd_tool, carry_from=None):
    """Writes the WebP encode corpus into tree: the sources and metadata blocks in sources/, libwebp's encode of every
    case in references/<id>.webp (spec Ruling 12, EXIF stamped by webp-encode-host), encode.json with each case's
    SHA-256 and pending mark, maths.log (every maths call the reference made) and source.json with the SIMD-on
    check: the same reference built with libwebp's SIMD and dispatch on must give every case the same bytes."""
    os.rmdir(os.path.join(tree, "cases"))
    sources_dir = os.path.join(tree, "sources")
    os.makedirs(sources_dir)
    photos = [entry for entry in source.get("sources", []) if entry["kind"] == "generator"]
    if len(photos) != 1:
        raise GenerateError("webp-encode needs exactly one generator source, the photograph")
    photo = os.path.join(work, "photo.pam")
    generator_image(photos[0], work, photo)
    images = webp_encode_sources(read_pnm(photo))
    files = {}
    for image_name, (width, height, frames, _) in sorted(images.items()):
        files[image_name] = []
        for k, frame in enumerate(frames):
            rel = f"sources/{image_name}.pam" if len(frames) == 1 else f"sources/{image_name}-{k}.pam"
            with open(os.path.join(tree, rel), "wb") as f:
                f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n".encode()
                        + frame)
            files[image_name].append(rel)
    blocks = {"icc": ("sources/icc.icc", icc_block(WEBP_ENCODE_ICC_SIZE)),
              "exif": ("sources/exif.bin", exif_block(WEBP_ENCODE_ORIENTATION)),
              "xmp": ("sources/xmp.xml", XMP_BLOCK.replace(b"image/jpeg", b"image/webp"))}
    for rel, data in blocks.values():
        with open(os.path.join(tree, rel), "wb") as f:
            f.write(data)
    cases = webp_encode_cases(images, files, {kind: rel for kind, (rel, _) in blocks.items()})
    carry_webp_encode_pending(cases, carry_from)
    check_caps(name, {}, tree, len(cases), root)

    tool = reference_tool or build_libwebp_optroutines(source)
    simd = simd_tool or build_libwebp_optroutines(source, simd_on=True)
    host = [encoder_tool] if encoder_tool else encode_host(work, "webp-encode-host", WEBP_ENCODE_HOST)
    dotnet = run(host + ["--version"]).stdout.strip()
    version = run([tool, "--version"]).stdout.strip()
    compiler = "n/a" if reference_tool else run(["cc", "--version"]).stdout.splitlines()[0].strip()
    case_dir, logs, simd_dir = (os.path.join(work, sub) for sub in ("cases", "maths", "simd"))
    for directory in (case_dir, logs, simd_dir):
        os.makedirs(directory)
    simd_differs = []
    for case in cases:
        case_id = case["id"]
        case_file = webp_encode_case_file(os.path.join(case_dir, f"{case_id}.json"), case, tree)
        metadata = dict(case["metadata"] or {"icc": None, "exif": None, "xmp": None})
        if metadata["exif"] or case["orientation"] != 1:
            stamped = os.path.join(case_dir, f"{case_id}.exif")
            webp_encode_run(host + ["stamp", case_file, stamped], case_id, "webp-encode-host stamp")
            metadata["exif"] = stamped if os.path.isfile(stamped) else None
        relative = {kind: None if file is None else
                    os.path.relpath(file if os.path.isabs(file) else os.path.join(tree, file), case_dir)
                    for kind, file in metadata.items()}
        reference_file = webp_encode_case_file(os.path.join(case_dir, f"{case_id}.reference.json"), case, tree,
                                               relative if any(relative.values()) else {})
        output = os.path.join(tree, "references", f"{case_id}.webp")
        webp_encode_run([tool, "--log-maths", os.path.join(logs, f"{case_id}.log"), reference_file, output], case_id,
                        "webp_encode_reference")
        case["sha256"] = file_sha256(output)
        simd_output = os.path.join(simd_dir, f"{case_id}.webp")
        webp_encode_run([simd, reference_file, simd_output], case_id, "webp_encode_reference (SIMD on)")
        if file_sha256(simd_output) != case["sha256"]:
            simd_differs.append(case_id)
    texts = []
    for log in sorted(os.listdir(logs)):
        with open(os.path.join(logs, log), encoding="utf-8") as f:
            texts.append(f.read())
    with open(os.path.join(tree, "maths.log"), "w", encoding="utf-8", newline="\n") as f:
        f.write(collect_maths_log(texts))
    if simd_differs:
        print(f"::notice::the SIMD-on build differs on {len(simd_differs)} cases: {', '.join(simd_differs[:10])}")
    check_caps(name, source, tree, len(cases), root)
    corpus = {"schemaVersion": 1,
              "reference": {"library": "libwebp-optroutines", "version": version, "compiler": compiler,
                            "os": os_name(), "dotnet": dotnet},
              "files": [{"file": f"sources/{n}", "sha256": file_sha256(os.path.join(sources_dir, n))}
                        for n in sorted(os.listdir(sources_dir))],
              "cases": [webp_encode_record(case) for case in cases]}
    write_json(os.path.join(tree, "encode.json"), corpus)
    recorded = dict(source, simdOnMatches=not simd_differs, simdOnChecked=datetime.date.today().isoformat())
    write_json(os.path.join(tree, "source.json"), recorded)


def carry_webp_encode_pending(cases, carry_from):
    """Gives each case the committed corpus's pending mark, so a mark removed when its task landed stays removed on a
    regeneration (references=webp-encode:verify passes --carry-from); a case the committed corpus lacks keeps its own
    mark. Without a committed encode.json the marks are unchanged."""
    if not carry_from or not os.path.isfile(os.path.join(carry_from, "encode.json")):
        return
    committed = {case["id"]: case.get("pending") for case in load_encode(carry_from)["cases"]}
    for case in cases:
        if case["id"] in committed:
            case["pending"] = committed[case["id"]]


def webp_encode_record(case):
    """A case's encode.json entry; a case with no pending mark has no pending field."""
    return {key: case[key] for key in ("id", "source", "durationsMs", "options", "metadata", "orientation", "format",
                                       "sha256", "pending") if key != "pending" or case.get("pending")}


def verify_webp_encode(committed, root, reference_tool=None, encoder_tool=None):
    """The managed half of references=webp-encode:verify: every case without a pending mark is encoded by
    webp-encode-host, decoded by webp_reference (libwebp) and by the managed decoder, and the two must give the same
    frames. Returns the exit status."""
    corpus = load_encode(committed)
    ready = [case for case in corpus["cases"] if not case.get("pending")]
    if not ready:
        print("::notice::every webp-encode case is pending: no managed encode to check")
        return 0
    with open(os.path.join(root, "webp", "source.json"), encoding="utf-8") as f:
        decode_source = json.load(f)
    work = tempfile.mkdtemp(prefix=".verify-webp-encode-", dir=os.environ.get("TMPDIR"))
    try:
        tool = reference_tool or build_libwebp(libwebp_pin(decode_source, root))["webp_reference"]
        host = [encoder_tool] if encoder_tool else encode_host(work, "webp-encode-host", WEBP_ENCODE_HOST)
        failures = []
        for case in ready:
            case_id = case["id"]
            case_file = webp_encode_case_file(os.path.join(work, f"{case_id}.json"), case, committed)
            output = os.path.join(work, f"{case_id}.webp")
            webp_encode_run(host + ["encode", case_file, output], case_id, "webp-encode-host encode")
            libwebp = run_case_tool([tool, output, os.path.join(work, f"{case_id}-libwebp")], case_id, "libwebp decode")
            if libwebp.returncode != 0:
                failures.append(f"{case_id}: libwebp refuses the managed encode: {libwebp.stderr.strip()}")
                continue
            managed = json.loads(webp_encode_run(host + ["decode", output, os.path.join(work, f"{case_id}-managed")],
                                                 case_id, "webp-encode-host decode").stdout.strip().splitlines()[-1])
            frames = json.loads(libwebp.stdout.strip().splitlines()[-1])["frames"]
            if frames != managed["frames"]:
                failures.append(f"{case_id}: libwebp decodes {frames} frames, the managed decoder {managed['frames']}")
                continue
            for k in range(frames):
                if (read_pam16(os.path.join(work, f"{case_id}-libwebp-{k}.pam")) !=
                        read_pam16(os.path.join(work, f"{case_id}-managed-{k}.pam"))):
                    failures.append(f"{case_id}: frame {k} differs between libwebp and the managed decoder")
        for line in failures:
            print(f"::error::{line}")
        return 1 if failures else 0
    finally:
        shutil.rmtree(work, ignore_errors=True)


def png_encode_sources(photo):
    """The generated sources of spec section 6: (name, width, height, sample depth, frames, natural format), each frame
    a list of (r, g, b, a) tuples in raster order."""
    def grid(w, h, pixel):
        return [pixel(x, y) for y in range(h) for x in range(w)]

    def opaque(m, colour):
        return lambda x, y: (*colour(x, y), m)

    width, height, depth, pixels = photo
    pw, ph = PNG_ENCODE_PHOTO
    if depth != 3 or width < pw or height < ph:
        raise GenerateError(f"the photograph is {width}x{height} of depth {depth}; png-encode crops {pw}x{ph} RGB")
    photo_crop = [(*pixels[(y * width + x) * 3 : (y * width + x) * 3 + 3], 255) for y in range(ph) for x in range(pw)]
    three = ((255, 0, 0), (0, 128, 255), (20, 200, 60))
    gray = lambda v: (v, v, v)  # noqa: E731

    def key8(x, y):
        return (1, 2, 3, 0) if (x + y) % 9 == 0 else (x * 7, y * 13, (x * y * 3) % 256, 255)

    def key16(x, y):
        return (11, 22, 33, 0) if (x + y) % 9 == 0 else (x * 2053 + 1, y * 4099 + 7, (x * y * 31 + 5) % 65536, 65535)

    anim0 = grid(16, 12, lambda x, y: (x * 16, y * 20, 100, 255))
    anim1 = [(250, 10, 10, 128) if 4 <= i % 16 < 10 and 3 <= i // 16 < 8 else p for i, p in enumerate(anim0)]
    anim2 = [(0, 0, 0, 0) if 10 <= i % 16 and 8 <= i // 16 else p for i, p in enumerate(anim1)]
    return [
        ("pixel", 1, 1, 8, [[(200, 40, 90, 255)]], "Rgba8"),
        ("small", 7, 3, 8, [grid(7, 3, opaque(255, lambda x, y: ((x + 7 * y) * 37 % 256, ((x + 7 * y) * 91 + 13) % 256,
                                                                      ((x + 7 * y) * 53 + 7) % 256)))], "Rgb8"),
        ("large", 33, 65, 8, [grid(33, 65, lambda x, y: (x * 7 % 256, y * 3 % 256, x * y % 256, (x * 5 + y * 11) % 256))],
         "Rgba8"),
        ("photo", pw, ph, 8, [photo_crop], "Rgb8"),
        ("gray2", 16, 8, 8, [grid(16, 8, opaque(255, lambda x, y: gray(255 if (x + y) % 3 == 0 else 0)))], "Gray8"),
        ("gray4", 16, 8, 8, [grid(16, 8, opaque(255, lambda x, y: gray((x + 2 * y) % 4 * 85)))], "Gray8"),
        ("gray16", 16, 8, 8, [grid(16, 8, opaque(255, lambda x, y: gray((x + 3 * y) % 16 * 17)))], "Gray8"),
        ("grayramp", 16, 16, 8, [grid(16, 16, opaque(255, lambda x, y: gray(x * 16 + y)))], "Gray8"),
        ("graywide", 16, 16, 16, [grid(16, 16, opaque(65535, lambda x, y: gray((x * 16 + y) * 251 + 3)))], "Gray16"),
        ("three", 9, 5, 8, [grid(9, 5, opaque(255, lambda x, y: three[(x + y) % 3]))], "Rgb8"),
        ("fewalpha", 8, 8, 8, [grid(8, 8, lambda x, y: (((x + 3 * y) % 12) * 20, 255 - ((x + 3 * y) % 12) * 20,
                                                         ((x + 3 * y) % 12) * 50 % 256, (255, 128, 0, 64)[(x + 3 * y) % 4]))],
         "Rgba8"),
        ("key8", 32, 16, 8, [grid(32, 16, key8)], "Rgba8"),
        ("key16", 32, 16, 16, [grid(32, 16, key16)], "Rgba16"),
        ("graya8", 32, 16, 8, [grid(32, 16, lambda x, y: (*gray((x * 8 + y) % 256), (x * 5 + y * 17) % 256))], "GrayAlpha8"),
        ("graya16", 32, 16, 16, [grid(32, 16, lambda x, y: (*gray((x * 8 + y) * 241 + 5), (x * 5 + y * 17) * 157 + 3))],
         "GrayAlpha16"),
        ("rgb16", 32, 16, 16, [grid(32, 16, opaque(65535, lambda x, y: (x * 2053 + 1, y * 4099 + 7,
                                                                        (x * y * 31 + 5) % 65536)))], "Rgb16"),
        ("rgba16", 32, 16, 16, [grid(32, 16, lambda x, y: (x * 2053 + 1, y * 4099 + 7, (x * y * 31 + 5) % 65536,
                                                           (x * 1999 + y * 37) % 65536))], "Rgba16"),
        ("anim", 16, 12, 8, [anim0, anim1, anim2], "Rgba8"),
        ("meta", 7, 3, 8, [grid(7, 3, opaque(255, lambda x, y: (((x + 7 * y) * 61 + 20) % 256, ((x + 7 * y) * 23 + 90) % 256,
                                                                    ((x + 7 * y) * 41 + 150) % 256)))], "Rgb8"),
    ]


def png_encode_cases(sources, blocks):
    """Each source automatically in every format that holds it, then automatically with Adam7 and in every legal forced
    form, with and without Adam7, in its own format."""
    cases = []
    for name, _, _, depth, frames, natural in sources:
        def case(fmt, form, interlace):
            options = {}
            if form is not None:
                options["colorType"], options["bitDepth"] = form
            options["interlace"] = interlace
            if len(frames) > 1:
                options["loopCount"] = PNG_ENCODE_LOOP_COUNT
            label = "auto" if form is None else f"{form[0].lower()}{form[1]}"
            case_id = f"{name}-{fmt.lower()}-{label}{'-i' if interlace else ''}"
            entry = {"id": case_id, "source": f"cases/{name}", "format": fmt, "options": options}
            if len(frames) > 1:
                entry["delaysMs"] = list(PNG_ENCODE_DELAYS_MS)
            if name == "meta":
                entry["metadata"] = dict(blocks)
                entry["orientation"] = PNG_ENCODE_ORIENTATION
            entry["expected"] = f"references/{case_id}.png"
            return entry

        for fmt in PNG_ENCODE_FORMATS:
            if png_holds(frames, depth, fmt):
                cases.append(case(fmt, None, False))
        cases.append(case(natural, None, True))
        for form in png_forms(png_at_depth(frames, depth, 16 if natural.endswith("16") else 8), 16 if natural.endswith("16") else 8):
            for interlace in (False, True):
                cases.append(case(natural, form, interlace))
    return cases


def png_replicates(sample, depth, sample_depth):
    """Whether the sample equals the bit replication of its own top depth bits, which is what a decoder widens to."""
    if depth >= sample_depth:
        return True
    top, widened = sample >> (sample_depth - depth), 0
    for _ in range(sample_depth // depth):
        widened = widened << depth | top
    return widened == sample


def png_forms(frames, depth):
    """The legal (colour type, depth) forms at or below the sample depth that hold every pixel of every frame exactly,
    in spec section 5's tie order (an independent statement of the encoder's rule)."""
    pixels = [p for frame in frames for p in frame]
    full = (1 << depth) - 1
    gray = all(r == g == b for r, g, b, _ in pixels)
    opaque = all(a == full for *_, a in pixels)
    transparent = {(r, g, b) for r, g, b, a in pixels if a == 0}
    key = (all(a in (0, full) for *_, a in pixels) and len(transparent) == 1
           and not any(a != 0 and (r, g, b) in transparent for r, g, b, a in pixels))
    colour = [s for p in pixels for s in p[:3]]
    alpha = [p[3] for p in pixels]
    colours = len(set(pixels))

    def exact(d, samples):
        return all(png_replicates(v, d, depth) for v in samples)

    forms = []
    for kind, depths in PNG_LEGAL:
        for d in depths:
            if d > depth:
                continue
            if kind in ("Gray", "Rgb"):
                holds = (kind == "Rgb" or gray) and exact(d, colour) and (opaque or key)
            elif kind == "Palette":
                holds = exact(8, colour) and exact(8, alpha) and colours <= 1 << d
            elif kind == "GrayAlpha":
                holds = gray and exact(d, colour) and exact(d, alpha)
            else:
                holds = exact(d, colour) and exact(d, alpha)
            if holds:
                forms.append((kind, d))
    return forms


def png_holds(frames, depth, fmt):
    """Whether the encode format holds the source's pixels exactly: gray needs R = G = B, no alpha needs opaque pixels,
    an 8-bit format from 16-bit samples needs multiples of 257."""
    pixels = [p for frame in frames for p in frame]
    full = (1 << depth) - 1
    if not fmt.endswith("16") and depth == 16 and any(v % 257 for p in pixels for v in p):
        return False
    gray = all(r == g == b for r, g, b, _ in pixels)
    opaque = all(a == full for *_, a in pixels)
    return {"Gray": gray and opaque, "GrayAlpha": gray, "Rgb": opaque}.get(fmt.rstrip("0123456789"), True)


def png_at_depth(frames, depth, target):
    if depth == target:
        return frames
    if target == 16:
        return [[tuple(v * 257 for v in p) for p in frame] for frame in frames]
    return [[tuple(v // 257 for v in p) for p in frame] for frame in frames]


def write_rgba_pam(path, width, height, depth, pixels):
    wide = depth == 16
    data = b"".join(v.to_bytes(2, "big") if wide else bytes([v]) for p in pixels for v in p)
    with open(path, "wb") as f:
        f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL {65535 if wide else 255}\nTUPLTYPE RGB_ALPHA\nENDHDR\n"
                .encode() + data)


def png_icc_block():
    """A 1,024-byte RGB display profile (version 4.3, PCS XYZ, D50 illuminant, an empty tag table) padded with a fixed
    pattern, which libpng accepts on a colour image without a warning. The padding keeps the deflated profile longer
    than the 81 bytes libpng 1.6.48 reads of an iCCP chunk before inflating it, below which it refuses the chunk."""
    header = bytearray(136)
    header[0:4] = (1024).to_bytes(4, "big")
    header[8:12] = bytes([4, 0x30, 0, 0])
    header[12:24] = b"mntrRGB XYZ "
    header[36:40] = b"acsp"
    header[68:80] = (0xF6D6).to_bytes(4, "big") + (0x10000).to_bytes(4, "big") + (0xD32D).to_bytes(4, "big")
    return bytes(header) + bytes((i * 31 + 7) % 251 for i in range(1024 - len(header)))


def png_chunks(data):
    """(type, body, whole chunk) for each chunk of a PNG file, in order."""
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise GenerateError("not a PNG file")
    at, chunks = 8, []
    while at + 12 <= len(data):
        length = int.from_bytes(data[at : at + 4], "big")
        chunks.append((data[at + 4 : at + 8], data[at + 8 : at + 8 + length], data[at : at + 12 + length]))
        at += 12 + length
    return chunks


def hash_case(path, mode):
    """A case hash: "file" is the file's SHA-256; "inflated" hashes the signature, every chunk but IDAT and fdAT whole,
    and each run of consecutive IDAT (or fdAT) chunks as its type and its inflated data, sequence numbers dropped, so a
    different deflate output of the same rows hashes the same (PngEncodeCorpus.Hash)."""
    if mode == "file":
        return file_sha256(path)
    if mode != "inflated":
        raise GenerateError(f"unknown hash mode {mode}")
    with open(path, "rb") as f:
        data = f.read()
    canonical, run_type, run_data = bytearray(data[:8]), None, bytearray()
    for kind, body, raw in png_chunks(data) + [(None, b"", b"")]:
        if kind != run_type and run_type is not None:
            canonical += run_type + zlib.decompress(bytes(run_data))
            run_type, run_data = None, bytearray()
        if kind in (b"IDAT", b"fdAT"):
            run_type = kind
            run_data += body[4:] if kind == b"fdAT" else body
        else:
            canonical += raw
    return hashlib.sha256(bytes(canonical)).hexdigest()


def written_form(path):
    with open(path, "rb") as f:
        chunks = png_chunks(f.read())
    ihdr = chunks[0][1]
    return {"colorType": PNG_COLOR_TYPES[ihdr[9]], "bitDepth": ihdr[8], "trns": any(k == b"tRNS" for k, _, _ in chunks)}


def exif_with_orientation(block, orientation):
    """The EXIF block with IFD0's orientation entry set, as the encoder stamps it; unchanged without the entry."""
    order = "little" if block[:2] == b"II" else "big"
    ifd = int.from_bytes(block[4:8], order)
    out = bytearray(block)
    for i in range(int.from_bytes(block[ifd : ifd + 2], order)):
        entry = ifd + 2 + 12 * i
        if int.from_bytes(block[entry : entry + 2], order) == 0x0112:
            out[entry + 8 : entry + 10] = orientation.to_bytes(2, order)
    return bytes(out)


def png_delay_ticks(ms):
    return delay_ticks(ms, 1000) if ms <= 65535 else delay_ticks(ms // 1000, 1)


def check_encode(tool, case, tree, blocks):
    """Runs apng_reference --check-encode on the case's output: every frame must equal the source's after canonical
    widening, with no libpng warning, and the frame count, loop count, delays and metadata must be the case's."""
    output = os.path.join(tree, case["expected"])
    try:
        result = subprocess.run([tool, "--check-encode", output, os.path.join(tree, case["source"])], capture_output=True,
                                text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::the libpng check timed out on {case['id']} after {CASE_TIMEOUT_SECONDS} s")
    if result.returncode != 0:
        raise GenerateError(f"::error::{case['id']}: the libpng check exited {result.returncode}: {result.stderr.strip()}")
    if not result.stdout.strip():
        raise GenerateError(f"::error::{case['id']}: the libpng check printed no report")
    report = json.loads(result.stdout.strip().splitlines()[-1])
    delays = case.get("delaysMs")
    want = {"frames": len(delays) if delays else 1}
    if delays:
        want["loopCount"] = case["options"]["loopCount"]
        want["delayTicks"] = [png_delay_ticks(ms) for ms in delays]
    metadata = case.get("metadata", {})
    expected = {"icc": blocks["icc"], "exif": exif_with_orientation(blocks["exif"], case.get("orientation", 1)),
                "xmp": blocks["xmp"]}
    for kind in ("icc", "exif", "xmp"):
        want[f"{kind}Sha256"] = hashlib.sha256(expected[kind]).hexdigest() if kind in metadata else None
    got = {field: report.get(field) for field in want}
    if got != want:
        raise GenerateError(f"::error::{case['id']}: the libpng check read {got}; the case expects {want}")


def exif_block(orientation):
    """A little-endian TIFF header and an IFD0 holding ImageDescription "enc" and Orientation, with no next IFD."""
    entries = [(0x010E, 2, 4, b"enc\0"), (0x0112, 3, 1, orientation.to_bytes(2, "little") + bytes(2))]
    data = b"II*\0" + (8).to_bytes(4, "little") + len(entries).to_bytes(2, "little")
    for tag, kind, count, value in entries:
        data += tag.to_bytes(2, "little") + kind.to_bytes(2, "little") + count.to_bytes(4, "little") + value
    return data + bytes(4)


def icc_block(size):
    """A profile header (display class, RGB, PCS XYZ, version 4.3, no tags) padded to size with a fixed pattern, so
    it spans more than one APP2 chunk."""
    header = bytearray(132)
    header[0:4] = size.to_bytes(4, "big")
    header[8:12] = bytes([4, 0x30, 0, 0])
    header[12:24] = b"mntrRGB XYZ "
    header[36:40] = b"acsp"
    return bytes(header) + bytes((i * 31 + 7) % 251 for i in range(size - len(header)))


XMP_BLOCK = (
    b'<?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?><x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF '
    b'xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" '
    b'xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:format>image/jpeg</dc:format></rdf:Description></rdf:RDF>'
    b'</x:xmpmeta><?xpacket end="w"?>'
)
# IPTC-IIM datasets 2:00 (record version 4) and 2:05 (object name); 17 bytes, so the APP13 resource needs its pad byte.
IPTC_BLOCK = b"\x1c\x02\x00\x00\x02\x00\x04" + b"\x1c\x02\x05\x00\x05Title"


def read_pnm(path):
    """Returns (width, height, depth, pixels) of an 8-bit binary PGM, PPM or PAM of depth 1 or 3."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:3] == b"P7\n":
        end = data.index(b"ENDHDR\n")
        fields = {}
        for line in data[3:end].decode("ascii").splitlines():
            if line and not line.startswith("#"):
                key, _, value = line.partition(" ")
                fields[key] = value.strip()
        width, height, depth, maxval = (int(fields[k]) for k in ("WIDTH", "HEIGHT", "DEPTH", "MAXVAL"))
        at = end + len(b"ENDHDR\n")
    elif data[:2] in (b"P5", b"P6"):
        tokens, at = [], 2
        while len(tokens) < 3:
            while data[at : at + 1].isspace():
                at += 1
            if data[at : at + 1] == b"#":
                at = data.index(b"\n", at)
                continue
            start = at
            while at < len(data) and not data[at : at + 1].isspace():
                at += 1
            if at >= len(data):
                raise GenerateError(f"{path}: the PNM header ends early")
            tokens.append(int(data[start:at]))
        at += 1
        (width, height, maxval), depth = tokens, 1 if data[:2] == b"P5" else 3
    else:
        raise GenerateError(f"{path} is neither a binary PNM nor a PAM")
    pixels = data[at : at + width * height * depth]
    if maxval != 255 or depth not in (1, 3) or len(pixels) != width * height * depth:
        raise GenerateError(f"{path}: an encode source must be 8-bit grayscale or RGB")
    return width, height, depth, pixels


def write_crop(path, width, depth, pixels, w, h):
    """Writes the top-left w x h of the image as an 8-bit PAM."""
    tuple_type = "RGB" if depth == 3 else "GRAYSCALE"
    rows = b"".join(pixels[y * width * depth : (y * width + w) * depth] for y in range(h))
    with open(path, "wb") as f:
        f.write(f"P7\nWIDTH {w}\nHEIGHT {h}\nDEPTH {depth}\nMAXVAL 255\nTUPLTYPE {tuple_type}\nENDHDR\n".encode() + rows)


def write_pam(path, out):
    """Copies a binary PNM or PAM file, or converts an 8- or 16-bit non-interlaced PNG to an 8-bit PAM."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:2] in (b"P5", b"P6", b"P7"):
        with open(out, "wb") as f:
            f.write(data)
        return
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise GenerateError(f"{path} is neither PNM, PAM nor PNG")
    at, idat, palette = 8, [], None
    while at + 8 <= len(data):
        length, kind = int.from_bytes(data[at : at + 4], "big"), data[at + 4 : at + 8]
        body = data[at + 8 : at + 8 + length]
        at += 12 + length
        if kind == b"IHDR":
            width, height = int.from_bytes(body[0:4], "big"), int.from_bytes(body[4:8], "big")
            depth, color, interlace = body[8], body[9], body[12]
        elif kind == b"PLTE":
            palette = body
        elif kind == b"IDAT":
            idat.append(body)
        elif kind == b"IEND":
            break
    channels = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}.get(color)
    if channels is None or interlace != 0 or depth not in (8, 16) or (color == 3 and (depth != 8 or palette is None)):
        raise GenerateError(f"{path}: PNG colour type {color} at depth {depth}, interlace {interlace} is not read")
    step = channels * depth // 8
    stride = width * step
    raw = zlib.decompress(b"".join(idat))
    rows, previous, at = [], bytearray(stride), 0
    for _ in range(height):
        kind, line = raw[at], bytearray(raw[at + 1 : at + 1 + stride])
        at += 1 + stride
        for i in range(stride):
            left = line[i - step] if i >= step else 0
            up, corner = previous[i], previous[i - step] if i >= step else 0
            if kind == 1:
                line[i] = (line[i] + left) & 255
            elif kind == 2:
                line[i] = (line[i] + up) & 255
            elif kind == 3:
                line[i] = (line[i] + (left + up) // 2) & 255
            elif kind == 4:
                p = left + up - corner
                pa, pb, pc = abs(p - left), abs(p - up), abs(p - corner)
                line[i] = (line[i] + (left if pa <= pb and pa <= pc else up if pb <= pc else corner)) & 255
            elif kind != 0:
                raise GenerateError(f"{path}: PNG filter {kind}")
        rows.append(bytes(line))
        previous = line
    out_channels = 3 if color in (2, 3, 6) else 1
    pixels = bytearray()
    for line in rows:
        samples = line[:: depth // 8]
        for x in range(width):
            if color == 3:
                pixels += palette[3 * samples[x] : 3 * samples[x] + 3]
            else:
                pixels += samples[x * channels : x * channels + out_channels]
    with open(out, "wb") as f:
        f.write(f"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH {out_channels}\nMAXVAL 255\nENDHDR\n".encode() + pixels)


def jpeg_layout(data):
    """The first SOF marker, the first SOS segment's offset and end, the entropy-coded byte offsets (restart markers
    and stuffed zeros left out), the restart markers' offsets and the EOI's offset (None when absent)."""
    layout = {"sof": None, "sos": None, "sos_end": None, "entropy": [], "restarts": [], "eoi": None}
    at = 2
    while at + 1 < len(data):
        if data[at] != 0xFF or data[at + 1] == 0xFF:
            at += 1
            continue
        marker = data[at + 1]
        if marker == 0xD9:
            layout["eoi"] = at
            break
        if at + 4 > len(data):
            break
        end = at + 2 + int.from_bytes(data[at + 2 : at + 4], "big")
        if 0xC0 <= marker <= 0xCF and marker not in (0xC4, 0xC8, 0xCC) and layout["sof"] is None:
            layout["sof"] = marker
        if marker != 0xDA:
            at = end
            continue
        if layout["sos"] is None:
            layout["sos"], layout["sos_end"] = at, end
        at = end
        while at < len(data):
            if data[at] == 0xFF and at + 1 < len(data):
                follower = data[at + 1]
                if 0xD0 <= follower <= 0xD7:
                    layout["restarts"].append(at)
                    at += 2
                    continue
                if follower != 0:
                    break
                layout["entropy"].append(at)
                at += 2
                continue
            layout["entropy"].append(at)
            at += 1
    return layout


def derive_copies(generated, set_name, work):
    """The truncated and corrupted copies spec §6 asks for: {case id: path}."""
    layouts = {}
    for case_id, path in generated.items():
        with open(path, "rb") as f:
            layouts[case_id] = jpeg_layout(f.read())
    plan = []
    if set_name == "commit":
        base = pick_file(layouts, layouts, HUFFMAN_SEQUENTIAL, need_restart=True)
        arith = pick_file(layouts, layouts, ARITHMETIC_SEQUENTIAL + ARITHMETIC_PROGRESSIVE)
        for chosen, kinds, label in ((base, COMMIT_DERIVED["huffman"], "baseline Huffman file with restart markers"),
                                     (arith, COMMIT_DERIVED["arithmetic"], "arithmetic file")):
            if chosen is None:
                print(f"::notice::no {label} to derive copies from")
            else:
                plan.append((chosen, kinds))
    elif set_name == "full":
        for prefix in sorted({case_id.split("-")[0] for case_id in generated}):
            own = {c: l for c, l in layouts.items() if c.split("-")[0] == prefix and not c.endswith("-large")}
            for sofs in (HUFFMAN_SEQUENTIAL, HUFFMAN_PROGRESSIVE, ARITHMETIC_SEQUENTIAL, ARITHMETIC_PROGRESSIVE):
                chosen = pick_file(own, layouts, sofs)
                if chosen is None:
                    continue
                kinds = ["trunc-25", "trunc-50", "trunc-75", "trunc-sos-header", "trunc-after-sos"]
                if layouts[chosen]["restarts"]:
                    kinds.append("bad-restart")
                kinds += ["garbage-before-marker", "flip-arith" if sofs[0] >= 0xC9 else "flip-huffman"]
                plan.append((chosen, kinds))
    out = os.path.join(work, "derived")
    os.makedirs(out, exist_ok=True)
    derived = {}
    for case_id, kinds in plan:
        with open(generated[case_id], "rb") as f:
            data = f.read()
        for kind in kinds:
            copy = derive(data, layouts[case_id], kind)
            if copy is None:
                continue
            path = os.path.join(out, f"{case_id}-{kind}.jpg")
            with open(path, "wb") as f:
                f.write(copy)
            derived[f"{case_id}-{kind}"] = path
    return derived


def pick_file(candidates, layouts, sofs, need_restart=False):
    """The first case id, by name, whose frame is one of sofs, preferring one with restart markers."""
    matching = sorted(c for c in candidates if layouts[c]["sof"] in sofs and layouts[c]["sos"] is not None)
    with_restarts = [c for c in matching if layouts[c]["restarts"]]
    if with_restarts:
        return with_restarts[0]
    return None if need_restart or not matching else matching[0]


def derive(data, layout, kind):
    """One derived copy of a JPEG stream, or None when the kind does not apply to it."""
    if kind.startswith("trunc-") and kind[6:].isdigit():
        return data[: len(data) * int(kind[6:]) // 100]
    if kind == "trunc-sos-header":
        return data[: layout["sos"] + 3]
    if kind == "trunc-after-sos":
        return data[: layout["sos_end"]]
    if kind == "bad-restart":
        if not layout["restarts"]:
            return None
        at = layout["restarts"][0] + 1
        return data[:at] + bytes([0xD0 + (data[at] - 0xD0 + 3) % 8]) + data[at + 1 :]
    if kind == "garbage-before-marker":
        if layout["eoi"] is None:
            return None
        return data[: layout["eoi"]] + b"\x00\x11\x22" + data[layout["eoi"] :]
    if kind in ("flip-huffman", "flip-arith"):
        entropy = layout["entropy"]
        for at in entropy[len(entropy) // 2 :]:
            if data[at] != 0xFF and data[at - 1] != 0xFF and data[at] ^ 1 != 0xFF:
                return data[:at] + bytes([data[at] ^ 1]) + data[at + 1 :]
        return None
    raise GenerateError(f"unknown derived kind {kind}")


def check_caps(name, source, tree, case_count, root):
    """Fails over source.json's byteCap, over an encode corpus's case cap, and over the case cap the two JPEG decode
    directories share."""
    cap = source.get("byteCap")
    if cap is not None:
        size = sum(os.path.getsize(os.path.join(directory, entry))
                   for directory in (os.path.join(tree, sub) for sub in ("cases", "sources", "references"))
                   if os.path.isdir(directory) for entry in os.listdir(directory))
        if size > cap:
            raise GenerateError(f"::error::generated directory is {size} bytes; byteCap is {cap}")
    if case_count > ENCODE_CASE_CAPS.get(name, case_count):
        raise GenerateError(f"::error::{name} holds {case_count} cases (cap {ENCODE_CASE_CAPS[name]})")
    other = DECODE_PAIR.get(name)
    if other is not None:
        manifest = os.path.join(root, other, "manifest.json")
        total = case_count + (len(load_manifest(os.path.dirname(manifest))["cases"]) if os.path.isfile(manifest) else 0)
        if total > DECODE_CASE_CAP:
            raise GenerateError(f"::error::the decode directories would hold {total} cases; the cap is {DECODE_CASE_CAP}")


def extract_members(archive, pattern, extracted, inputs):
    """Adds the archive's files matching pattern to inputs and returns their case ids. A pattern holding a / matches
    the member's path, any other its file name."""
    added = []
    with tarfile.open(archive) as tar:
        for member in tar.getmembers():
            base = os.path.basename(member.name)
            if not member.isfile() or not fnmatch.fnmatchcase(member.name if "/" in pattern else base, pattern):
                continue
            case_id = os.path.splitext(base)[0]
            if case_id in inputs:
                raise GenerateError(f"archive holds two members named {base}")
            path = os.path.join(extracted, base)
            with tar.extractfile(member) as data, open(path, "wb") as f:
                shutil.copyfileobj(data, f)
            inputs[case_id] = path
            added.append(case_id)
    if not added:
        raise GenerateError(f"no archive member matches {pattern}")
    return added


def fetch(source):
    try:
        return fetch_url(source, source["url"])
    except FetchError:
        if not source.get("mirror"):
            raise
        print(f"::notice::{source['url']} unavailable; fetching the mirror {source['mirror']}")
        return fetch_url(source, source["mirror"])


def fetch_sources(source):
    """Fetches and hash-checks every library, patch and archive entry of source.json's sources: {name: local path}."""
    paths = {}
    for entry in source.get("sources", []):
        if entry["kind"] not in ("library", "patch", "archive"):
            continue
        try:
            paths[entry["name"]] = fetch(entry)
        except GenerateError as error:
            raise GenerateError(f"source {entry['name']}: {error}") from error
    return paths


def fetch_url(source, url):
    want = source["sha256"]
    path = urllib.parse.urlparse(url).path
    extension = "tar.gz" if path.endswith(".tar.gz") else os.path.splitext(path)[1].lstrip(".") or "archive"
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    os.makedirs(cache, exist_ok=True)
    cached = os.path.join(cache, f"{want}.{extension}")
    if os.path.isfile(cached):
        if file_sha256(cached) == want:
            return cached
        os.remove(cached)

    partial = cached + ".partial"
    download(url, partial)

    got = file_sha256(partial)
    if got != want:
        os.remove(partial)
        raise GenerateError(f"archive sha256 {got} does not match the pin {want}")
    size = os.path.getsize(partial)
    if "size" in source and size != source["size"]:
        os.remove(partial)
        raise GenerateError(f"archive size {size} does not match the pin {source['size']}")
    os.replace(partial, cached)
    return cached


def download(url, partial, max_time=120):
    """Writes url to partial (a file:// URL is copied); raises FetchError, leaving no partial file, when it fails."""
    try:
        if url.startswith("file://"):
            with urllib.request.urlopen(url) as response, open(partial, "wb") as f:
                shutil.copyfileobj(response, f)
        else:
            result = subprocess.run(
                ["curl", "--fail", "--silent", "--show-error", "--location", "--connect-timeout", "20",
                 "--retry", "4", "--retry-delay", "30", "--max-time", str(max_time), "-o", partial, url],
                capture_output=True,
                text=True,
            )
            if result.returncode != 0:
                raise FetchError(f"curl exit {result.returncode}: {result.stderr.strip()}")
    except (OSError, FetchError) as error:
        if os.path.exists(partial):
            os.remove(partial)
        if isinstance(error, FetchError):
            raise
        raise FetchError(f"{url}: {error}") from error


def compile_tool(spec, source, work):
    tool = os.path.join(work, os.path.splitext(spec["source"])[0])
    if spec.get("build") == "libpng-apng":
        return build_libpng_apng(source)[0]
    if spec.get("build") == "libnsgif-giflib":
        return build_libnsgif_giflib(source)[0]
    if spec.get("build") in SIMPLE_RECIPES:
        return build_simple_reference(spec["build"], source)[os.path.splitext(spec["source"])[0]]
    if spec.get("build") == "libwebp":
        return build_libwebp(source)["webp_reference"]
    if spec.get("build") == "libjpeg-turbo":
        include, library = build_libjpeg_turbo(source, work)
        run(["cc", "-O2", "-o", tool, os.path.join(HERE, spec["source"]), *include, library, "-lm"])
        return tool
    flags = run(["pkg-config", "--cflags", "--libs", spec["pkg_config"]]).stdout
    run(["cc", "-O2", "-o", tool, os.path.join(HERE, spec["source"]), *shlex.split(flags)])
    return tool


def build_libjpeg_turbo(source, work):
    """Builds the pinned library archive static, without SIMD; returns the include flags and libjpeg.a."""
    library = [entry for entry in source.get("sources", []) if entry["kind"] == "library"]
    if len(library) != 1:
        raise GenerateError("source.json must list exactly one library source")
    unpacked = os.path.join(work, "libjpeg-turbo")
    build = os.path.join(work, "libjpeg-turbo-build")

    def built(tree):
        headers = os.path.join(tree, "src") if os.path.isfile(os.path.join(tree, "src", "jpeglib.h")) else tree
        return [f"-I{headers}", f"-I{build}"], os.path.join(build, "libjpeg.a")

    if os.path.isdir(unpacked):
        return built(os.path.join(unpacked, os.listdir(unpacked)[0]))
    tree = unpack_library(fetch(library[0]), unpacked)
    timeout = LIBJPEG_TURBO_BUILD_TIMEOUT_SECONDS
    run(
        [
            "cmake",
            "-S",
            tree,
            "-B",
            build,
            "-G",
            "Unix Makefiles",
            "-DCMAKE_BUILD_TYPE=Release",
            "-DWITH_SIMD=0",
            "-DENABLE_SHARED=0",
            "-DWITH_TURBOJPEG=0",
        ],
        timeout=timeout,
    )
    run(["cmake", "--build", build, "-j", "2"], timeout=timeout)
    return built(tree)


def unpack_library(archive, unpacked):
    """Extracts a library source archive into unpacked and returns its one top-level directory."""
    with tarfile.open(archive) as tar:
        if hasattr(tarfile, "data_filter"):
            tar.extractall(unpacked, filter="data")
        else:
            for member in tar.getmembers():
                parts = member.name.replace("\\", "/").split("/")
                if os.path.isabs(member.name) or ".." in parts or not (member.isfile() or member.isdir()):
                    raise GenerateError(f"the library archive holds an unsafe member: {member.name}")
            tar.extractall(unpacked)
    tops = os.listdir(unpacked)
    if len(tops) != 1:
        raise GenerateError(f"the library archive holds {len(tops)} top-level entries, not one")
    return os.path.join(unpacked, tops[0])


def build_libpng_apng(source):
    """Builds the pinned libpng with the APNG patch static, then apng_reference and apngdis against it, into a cache
    directory keyed by the pins and the reference's source; returns the two executables' paths."""
    by_kind = {}
    for entry in source.get("sources", []):
        by_kind.setdefault(entry["kind"], []).append(entry)
    if [len(by_kind.get(kind, [])) for kind in ("library", "patch", "archive")] != [1, 1, 1]:
        raise GenerateError("source.json must list exactly one library, one patch and one archive (apngdis) source")
    reference_source = os.path.join(HERE, "apng_reference.c")
    key = hashlib.sha256()
    for kind in ("library", "patch", "archive"):
        key.update(by_kind[kind][0]["sha256"].encode() + b"\n")
    key.update(by_kind["archive"][0].get("member", "").encode() + b"\n")
    key.update(file_sha256(reference_source).encode())
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    target = os.path.join(cache, "build", f"libpng-apng-{key.hexdigest()[:16]}")
    tools = os.path.join(target, "apng_reference"), os.path.join(target, "apngdis")
    if all(os.path.isfile(tool) for tool in tools):
        return tools

    paths = fetch_sources(source)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        timeout = LIBPNG_APNG_BUILD_TIMEOUT_SECONDS
        tree = unpack_library(paths[by_kind["library"][0]["name"]], os.path.join(work, "libpng"))
        with open(paths[by_kind["patch"][0]["name"]], "rb") as f:
            patch = f.read()
        patch_file = os.path.join(work, "apng.patch")
        with open(patch_file, "wb") as f:
            f.write(gzip.decompress(patch) if patch[:2] == b"\x1f\x8b" else patch)
        # The SourceForge APNG patch names files relative to the libpng tree, without a leading directory.
        run(["patch", "-p0", "--batch", "--forward", "-i", patch_file], timeout=timeout, cwd=tree)
        run(["./configure", "--disable-shared", "--enable-static"], timeout=timeout, cwd=tree)
        run(["make", "-j2"], timeout=timeout, cwd=tree)
        library = os.path.join(tree, ".libs", "libpng16.a")

        apngdis = by_kind["archive"][0]
        members = os.path.join(work, "apngdis")
        os.makedirs(members)
        with zipfile.ZipFile(paths[apngdis["name"]]) as archive:
            names = [n for n in archive.namelist() if fnmatch.fnmatchcase(n, apngdis.get("member", "*.cpp"))]
            if len(names) != 1:
                raise GenerateError(f"apngdis archive: {apngdis.get('member')} matches {len(names)} members")
            cpp = os.path.join(members, os.path.basename(names[0]))
            with archive.open(names[0]) as data, open(cpp, "wb") as f:
                shutil.copyfileobj(data, f)

        staged = os.path.join(work, "tools")
        os.makedirs(staged)
        run(["cc", "-O2", "-o", os.path.join(staged, "apng_reference"), reference_source, f"-I{tree}", library, "-lz",
             "-lm"], timeout=timeout)
        run(["c++", "-O2", "-o", os.path.join(staged, "apngdis"), cpp, f"-I{tree}", library, "-lz"], timeout=timeout)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tools


def libnsgif_giflib_sources(source):
    """Fetches and hash-checks the two pinned library archives of the libnsgif-giflib recipe: {name: local path}."""
    libraries = {entry["name"]: entry for entry in source.get("sources", []) if entry["kind"] == "library"}
    if sorted(libraries) != ["giflib", "libnsgif"]:
        raise GenerateError("source.json must list exactly two library sources, libnsgif and giflib")
    paths = fetch_sources({"sources": [libraries["libnsgif"], libraries["giflib"]]})
    return {name: paths[name] for name in ("libnsgif", "giflib")}


def build_libnsgif_giflib(source):
    """Builds gif_reference against the pinned libnsgif and gif_check against the pinned giflib with a direct cc of
    their sources, into a cache directory keyed by the pins and the tools' sources; returns the two executables."""
    reference_source = os.path.join(HERE, "gif_reference.c")
    check_source = os.path.join(HERE, "gif_check.c")
    libraries = {entry["name"]: entry for entry in source.get("sources", []) if entry["kind"] == "library"}
    key = hashlib.sha256()
    for name in ("libnsgif", "giflib"):
        if name not in libraries:
            raise GenerateError("source.json must list exactly two library sources, libnsgif and giflib")
        key.update(libraries[name]["sha256"].encode() + b"\n")
    for path in (reference_source, check_source):
        key.update(file_sha256(path).encode() + b"\n")
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    target = os.path.join(cache, "build", f"libnsgif-giflib-{key.hexdigest()[:16]}")
    tools = os.path.join(target, "gif_reference"), os.path.join(target, "gif_check")
    if all(os.path.isfile(tool) for tool in tools):
        return tools

    paths = libnsgif_giflib_sources(source)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        timeout = LIBNSGIF_GIFLIB_BUILD_TIMEOUT_SECONDS
        nsgif = unpack_library(paths["libnsgif"], os.path.join(work, "libnsgif"))
        giflib = unpack_library(paths["giflib"], os.path.join(work, "giflib"))
        nsgif_sources = sorted(os.path.join(nsgif, "src", name) for name in os.listdir(os.path.join(nsgif, "src"))
                               if name.endswith(".c"))
        staged = os.path.join(work, "tools")
        os.makedirs(staged)
        run(["cc", "-O2", "-std=c99", f"-I{os.path.join(nsgif, 'include')}", f"-I{os.path.join(nsgif, 'src')}", "-o",
             os.path.join(staged, "gif_reference"), reference_source, *nsgif_sources], timeout=timeout)
        # giflib needs POSIX fdopen, which a strict -std=c99 hides.
        run(["cc", "-O2", f"-I{giflib}", "-o", os.path.join(staged, "gif_check"), check_source,
             *(os.path.join(giflib, name) for name in GIFLIB_SOURCES)], timeout=timeout)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tools


def build_simple_reference(recipe, source):
    """Builds the tools of one simple-formats recipe from its pinned sources with a direct cc, into a cache directory
    keyed by the recipe, the pins and the tools' sources (and the system libpng's version for libnsbmp-libpng);
    returns {tool: path}."""
    names, tools = SIMPLE_RECIPES[recipe]
    libraries = {entry["name"]: entry for entry in source.get("sources", []) if entry["kind"] == "library"}
    if sorted(libraries) != sorted(names):
        raise GenerateError(f"source.json must list exactly the library sources {', '.join(names)}")
    entries = [libraries[name] for name in names]
    tool_sources = [os.path.join(HERE, f"{tool}.c") for tool in tools if os.path.isfile(os.path.join(HERE, f"{tool}.c"))]
    key = hashlib.sha256(recipe.encode() + b"\n")
    for entry in entries:
        key.update(entry["sha256"].encode() + b"\n")
    for path in tool_sources:
        key.update(file_sha256(path).encode() + b"\n")
    png_flags = []
    if recipe == "libnsbmp-libpng":
        key.update(run(["pkg-config", "--modversion", "libpng"]).stdout.strip().encode())
        png_flags = shlex.split(run(["pkg-config", "--cflags", "--libs", "libpng"]).stdout)
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    target = os.path.join(cache, "build", f"{recipe}-{key.hexdigest()[:16]}")
    paths = {tool: os.path.join(target, tool) for tool in tools}
    if all(os.path.isfile(path) for path in paths.values()):
        return paths

    fetched = fetch_sources({"sources": entries})
    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        timeout = SIMPLE_BUILD_TIMEOUT_SECONDS
        staged = os.path.join(work, "tools")
        os.makedirs(staged)
        first = entries[0]
        label = "Netpbm" if recipe == "netpbm" else first["name"]
        version = f'-DREFERENCE_VERSION="{label} {first["version"]}"'
        if recipe in ("libnsbmp", "libnsbmp-libpng"):
            tree = unpack_library(fetched["libnsbmp"], os.path.join(work, "libnsbmp"))
            tool = tools[0]
            run(["cc", "-O2", "-std=c99", f"-I{os.path.join(tree, 'include')}", f"-I{os.path.join(tree, 'src')}",
                 version, "-o", os.path.join(staged, tool), os.path.join(HERE, f"{tool}.c"),
                 os.path.join(tree, "src", "libnsbmp.c"), *png_flags], timeout=timeout)
        elif recipe in ("stb", "qoi"):
            headers = os.path.join(work, "include")
            os.makedirs(headers)
            for name in names:
                shutil.copyfile(fetched[name], os.path.join(headers, name))
            tool = tools[0]
            run(["cc", "-O2", f"-I{headers}", version, "-o", os.path.join(staged, tool),
                 os.path.join(HERE, f"{tool}.c"), "-lm"], timeout=timeout)
        else:
            tree = unpack_library(fetched["netpbm"], os.path.join(work, "netpbm"))
            build_netpbm_tools(tree, work, staged, first["version"], version, timeout)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return paths


def build_libtiff(source):
    """Builds tiff_reference against libtiff, zlib and libjpeg-turbo from their pins, all static (libjpeg-turbo with
    its cmake and without SIMD, libtiff with its configure), into a cache directory keyed by the pins, the build
    flags and the tool's source; returns the tool's path."""
    libraries = {entry["name"]: entry for entry in source.get("sources", []) if entry["kind"] == "library"}
    if sorted(libraries) != sorted(LIBTIFF_LIBRARIES):
        raise GenerateError(f"source.json must list exactly the library sources {', '.join(LIBTIFF_LIBRARIES)}")
    tool_source = os.path.join(HERE, "tiff_reference.c")
    version = f'-DREFERENCE_JPEG_VERSION="{libraries["libjpeg-turbo"]["version"]}"'
    flags = LIBTIFF_CONFIGURE + ZLIB_SOURCES + LIBTIFF_JPEG_CMAKE + LIBTIFF_CC + (version,)
    key = hashlib.sha256(b"libtiff\n" + " ".join(flags).encode() + b"\n")
    for name in LIBTIFF_LIBRARIES:
        key.update(libraries[name]["sha256"].encode() + b"\n")
    key.update(file_sha256(tool_source).encode())
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    target = os.path.join(cache, "build", f"libtiff-{key.hexdigest()[:16]}")
    tool = os.path.join(target, "tiff_reference")
    if os.path.isfile(tool):
        return tool

    fetched = fetch_sources({"sources": [libraries[name] for name in LIBTIFF_LIBRARIES]})
    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        timeout = LIBTIFF_BUILD_TIMEOUT_SECONDS
        zlib_tree = unpack_library(fetched["zlib"], os.path.join(work, "zlib"))
        zlib_out = os.path.join(work, "zlib-out")
        os.makedirs(zlib_out)
        objects = []
        for name in ZLIB_SOURCES:
            obj = os.path.join(zlib_out, name[:-2] + ".o")
            run([*LIBTIFF_CC, "-c", os.path.join(zlib_tree, name), "-o", obj], timeout=timeout)
            objects.append(obj)
        run(["ar", "rcs", os.path.join(zlib_out, "libz.a"), *objects], timeout=timeout)
        for header in ("zlib.h", "zconf.h"):
            shutil.copyfile(os.path.join(zlib_tree, header), os.path.join(zlib_out, header))

        jpeg_tree = unpack_library(fetched["libjpeg-turbo"], os.path.join(work, "libjpeg-turbo"))
        jpeg_build = os.path.join(work, "libjpeg-turbo-build")
        run(["cmake", "-S", jpeg_tree, "-B", jpeg_build, "-G", "Unix Makefiles", *LIBTIFF_JPEG_CMAKE], timeout=timeout)
        run(["cmake", "--build", jpeg_build, "--target", "jpeg-static", "-j", "4"], timeout=timeout)
        jpeg_headers = os.path.join(jpeg_tree, "src") if os.path.isfile(
            os.path.join(jpeg_tree, "src", "jpeglib.h")) else jpeg_tree
        includes = [f"-I{jpeg_headers}", f"-I{jpeg_build}", f"-I{zlib_out}"]

        tiff_tree = unpack_library(fetched["libtiff"], os.path.join(work, "libtiff"))
        tiff_build = os.path.join(work, "libtiff-build")
        os.makedirs(tiff_build)
        environment = dict(os.environ, CC="cc", CPPFLAGS=" ".join(includes),
                           LDFLAGS=f"-L{jpeg_build} -L{zlib_out}")
        configure = subprocess.run([os.path.join(tiff_tree, "configure"), *LIBTIFF_CONFIGURE, "-q"], cwd=tiff_build,
                                   env=environment, capture_output=True, text=True, timeout=timeout)
        if configure.returncode != 0:
            raise GenerateError(f"libtiff configure failed: {configure.stderr.strip()[-2000:]}")
        config = ""
        for header in ("tif_config.h", "tiffconf.h"):
            with open(os.path.join(tiff_build, "libtiff", header), encoding="utf-8") as f:
                config += f.read()
        for feature in ("JPEG_SUPPORT", "ZIP_SUPPORT", "HAVE_JPEGTURBO_DUAL_MODE_8_12"):
            if f"#define {feature} 1" not in config:
                raise GenerateError(f"libtiff configure did not define {feature}")
        run(["make", "-s", "-j", "4", "-C", os.path.join(tiff_build, "libtiff")], timeout=timeout)

        staged = os.path.join(work, "tools")
        os.makedirs(staged)
        run([*LIBTIFF_CC, version, f"-I{os.path.join(tiff_tree, 'libtiff')}", f"-I{os.path.join(tiff_build, 'libtiff')}",
             *includes, "-o", os.path.join(staged, "tiff_reference"), tool_source,
             os.path.join(tiff_build, "libtiff", ".libs", "libtiff.a"), os.path.join(jpeg_build, "libjpeg.a"),
             os.path.join(zlib_out, "libz.a"), "-lm"], timeout=timeout)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tool


def build_netpbm_tools(tree, work, staged, release, version, timeout):
    """Compiles libnetpbm's objects with the headers its make rules generate (pm_config.h from pm_config.in.h and
    endiangen, version.h, an empty compile.h), then links pnm_reference and converter/other/pfmtopam.c with them."""
    lib = os.path.join(tree, "lib")
    util = os.path.join(lib, "util")
    generated = os.path.join(work, "netpbm-include")
    imported = os.path.join(generated, "netpbm")
    objects_dir = os.path.join(work, "netpbm-objects")
    for directory in (imported, objects_dir):
        os.makedirs(directory)
    endiangen = os.path.join(work, "endiangen")
    run(["cc", "-O2", "-o", endiangen, os.path.join(tree, "buildtools", "endiangen.c")], timeout=timeout)
    with open(os.path.join(tree, "pm_config.in.h"), encoding="utf-8", errors="surrogateescape") as f:
        template = f.read()
    # The values config.mk gives on a POSIX host.
    config = ("/* pm_config.h generated by generate.py */\n#ifndef PM_CONFIG_H\n#define PM_CONFIG_H\n"
              "#include <inttypes.h>\n#define HAVE_INT64 1\n#define WANT_SSE 0\n#define HAVE_FORK 1\n"
              '#define RGB_DB_PATH ""\n' + template + run([endiangen]).stdout + "#endif\n")
    headers = {
        "pm_config.h": config,
        "version.h": f'#define NETPBM_VERSION "Netpbm {release}"\n',
        "compile.h": "/* compile.h: no build stamp */\n",
    }
    for name, text in headers.items():
        for directory in (generated, imported):
            with open(os.path.join(directory, name), "w", encoding="utf-8", errors="surrogateescape") as f:
                f.write(text)
    for directory in (lib, util):
        for name in os.listdir(directory):
            if name.endswith(".h"):
                shutil.copyfile(os.path.join(directory, name), os.path.join(imported, name))
    includes = [f"-I{generated}", f"-I{imported}", f"-I{lib}", f"-I{util}"]
    objects = []
    for name in NETPBM_LIB_SOURCES:
        obj = os.path.join(objects_dir, name.replace("/", "-")[:-2] + ".o")
        run(["cc", "-O2", *includes, "-c", os.path.join(lib, name), "-o", obj], timeout=timeout)
        objects.append(obj)
    run(["cc", "-O2", *includes, version, "-o", os.path.join(staged, "pnm_reference"),
         os.path.join(HERE, "pnm_reference.c"), *objects, "-lm"], timeout=timeout)
    run(["cc", "-O2", *includes, "-o", os.path.join(staged, "pfmtopam"),
         os.path.join(tree, "converter", "other", "pfmtopam.c"), *objects, "-lm"], timeout=timeout)


def libwebp_compile_command(source, tree, out, simd_off_flags, extra=()):
    """The one compile command of every libwebp recipe object: a direct cc for baseline x86-64 (no -march), with no
    fused contraction and source.json's notes.simdOffFlags, which keep every SIMD path of src/dsp/cpu.h out."""
    return ["cc", "-O2", "-ffp-contract=off", *simd_off_flags, *extra, f"-I{tree}", f"-I{os.path.join(tree, 'src')}",
            "-c", source, "-o", out]


def libwebp_sources(source):
    """Fetches and hash-checks the libwebp archive and the giflib archive gif2webp links: {name: local path}."""
    libraries = {entry["name"]: entry for entry in source.get("sources", []) if entry["kind"] == "library"}
    if sorted(libraries) != ["giflib", "libwebp"]:
        raise GenerateError("source.json must list exactly two library sources, libwebp and giflib")
    paths = fetch_sources({"sources": [libraries["libwebp"], libraries["giflib"]]})
    return {name: paths[name] for name in ("libwebp", "giflib")}


def build_libwebp(source):
    """Builds the pinned libwebp from its sources with no SIMD path into libwebp.a, then webp_reference,
    webp_partitions, cwebp, dwebp, img2webp and gif2webp (against the pinned giflib) linked with it, into a cache
    directory keyed by the pins, the flags and the sources of the two repository tools; returns {tool: path}."""
    simd_off = source.get("notes", {}).get("simdOffFlags")
    if not simd_off:
        raise GenerateError("source.json notes.simdOffFlags must list the flags that keep libwebp's SIMD paths out")
    reference_source = os.path.join(HERE, "webp_reference.c")
    partitions_source = os.path.join(HERE, "webp_partitions.c")
    libraries = {entry["name"]: entry for entry in source.get("sources", []) if entry["kind"] == "library"}
    key = hashlib.sha256()
    for name in ("libwebp", "giflib"):
        if name not in libraries:
            raise GenerateError("source.json must list exactly two library sources, libwebp and giflib")
        key.update(libraries[name]["sha256"].encode() + b"\n")
    key.update(json.dumps(simd_off).encode() + b"\n")
    key.update(file_sha256(reference_source).encode())
    key.update(file_sha256(partitions_source).encode())
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    target = os.path.join(cache, "build", f"libwebp-{key.hexdigest()[:16]}")
    names = ("webp_reference", "webp_partitions", *LIBWEBP_TOOL_SOURCES)
    tools = {name: os.path.join(target, name) for name in names}
    if all(os.path.isfile(tool) for tool in tools.values()):
        return tools

    paths = libwebp_sources(source)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        timeout = LIBWEBP_BUILD_TIMEOUT_SECONDS
        tree = unpack_library(paths["libwebp"], os.path.join(work, "libwebp"))
        giflib = unpack_library(paths["giflib"], os.path.join(work, "giflib"))
        # HAVE_CONFIG_H (a simdOffFlags entry) makes src/dsp/cpu.h define WEBP_USE_<simd> only where config.h defines
        # WEBP_HAVE_<simd>; this config.h defines none, as CMake's WEBP_ENABLE_SIMD=OFF writes it.
        with open(os.path.join(tree, "src", "webp", "config.h"), "w", encoding="utf-8") as f:
            f.write("/* libwebp recipe of tools/conformance/generate.py: no SIMD, no threads, no image libraries. */\n")
        objects = os.path.join(work, "obj")
        os.makedirs(objects)

        def compile_object(path, extra=()):
            out = os.path.join(objects, f"{len(os.listdir(objects))}-{os.path.basename(path)}.o")
            run(libwebp_compile_command(path, tree, out, simd_off, extra), timeout=timeout)
            return out

        library_objects = [compile_object(os.path.join(tree, directory, name))
                           for directory in LIBWEBP_LIBRARY_DIRS
                           for name in sorted(os.listdir(os.path.join(tree, directory))) if name.endswith(".c")]
        library = os.path.join(work, "libwebp.a")
        run(["ar", "rcs", library, *library_objects], timeout=timeout)
        support = [compile_object(os.path.join(tree, path)) for path in LIBWEBP_EXAMPLE_SUPPORT]
        gif = ("-DWEBP_HAVE_GIF", f"-I{giflib}")
        giflib_objects = [compile_object(os.path.join(giflib, name)) for name in GIFLIB_SOURCES]

        staged = os.path.join(work, "tools")
        os.makedirs(staged)
        reference_object = compile_object(reference_source)
        run(["cc", "-o", os.path.join(staged, "webp_reference"), reference_object, library, "-lm"], timeout=timeout)
        partitions_object = compile_object(partitions_source)
        run(["cc", "-o", os.path.join(staged, "webp_partitions"), partitions_object, library, "-lm"], timeout=timeout)
        for name, sources in LIBWEBP_TOOL_SOURCES.items():
            extra = gif if name == "gif2webp" else ()
            tool_objects = [compile_object(os.path.join(tree, path), extra) for path in sources]
            run(["cc", "-o", os.path.join(staged, name), *tool_objects, *support,
                 *(giflib_objects if name == "gif2webp" else ()), library, "-lm"], timeout=timeout)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tools


def libwebp_optroutines_sources(source):
    """Fetches and hash-checks the libwebp and optimized-routines archives of webp-encode: {name: local path}."""
    libraries = {entry["name"]: entry for entry in source.get("sources", []) if entry["kind"] == "library"}
    if sorted(libraries) != ["libwebp", "optimized-routines"]:
        raise GenerateError("source.json must list exactly two library sources, libwebp and optimized-routines")
    paths = fetch_sources({"sources": [libraries["libwebp"], libraries["optimized-routines"]]})
    return {name: paths[name] for name in ("libwebp", "optimized-routines")}


def libwebp_optroutines_commands(tree, routines, work, simd_off, tool, tag, simd_on=False):
    """The commands of the libwebp-optroutines recipe, in order: every libwebp library object (the libwebp recipe's
    flags, plus webp_maths_log.h forced into src/enc, src/mux, src/utils and src/dsp, with __FILE__ made relative to
    the libwebp tree), their ar archive, the optimized-routines maths objects (no fused contraction, no
    __FP_FAST_FMA), the tool's object and the link, which puts the maths objects ahead of libm and writes
    <tool>.map. tree and routines are the unpacked archives; work holds the objects and libwebp.a; tag is the
    optimized-routines tag the tool's --version prints. simd_on compiles each intrinsics file for its instruction set
    (WEBP_SIMD_ON_FILE_FLAGS) and keeps the tool's run-time dispatch (WEBP_DISPATCH_ON); the caller's config.h then
    declares them (WEBP_SIMD_ON_CONFIG)."""
    header = os.path.join(HERE, "webp_maths_log.h")
    objects = os.path.join(work, "obj")
    commands, library_objects = [], []
    for directory in LIBWEBP_LIBRARY_DIRS:
        logged = directory in LIBWEBP_LOGGED_DIRS
        for name in sorted(os.listdir(os.path.join(tree, directory))):
            if not name.endswith(".c"):
                continue
            # The member name is the source path with '-' for '/', which no libwebp path holds: the link map's
            # members map back to their sources.
            out = os.path.join(objects, f"{directory.replace('/', '-')}-{name}.o")
            extra = ("-include", header, f"-ffile-prefix-map={tree}/=") if logged else ()
            if simd_on:
                extra += tuple(flag for suffix, flag in WEBP_SIMD_ON_FILE_FLAGS if name.endswith(suffix))
            commands.append(libwebp_compile_command(os.path.join(tree, directory, name), tree, out, simd_off, extra))
            library_objects.append(out)
    library = os.path.join(work, "libwebp.a")
    commands.append(["ar", "rcs", library, *library_objects])
    maths = os.path.join(routines, "math")
    maths_objects = []
    for name in OPTROUTINES_SOURCES:
        out = os.path.join(objects, f"optroutines_{name}.o")
        commands.append(["cc", "-O2", "-ffp-contract=off", "-U__FP_FAST_FMA", f"-I{maths}",
                         f"-I{os.path.join(maths, 'include')}", "-c", os.path.join(maths, name), "-o", out])
        maths_objects.append(out)
    tool_object = os.path.join(objects, "webp_encode_reference.o")
    commands.append(libwebp_compile_command(os.path.join(HERE, "webp_encode_reference.c"), tree, tool_object, simd_off,
                                            ("-include", header, f'-DWEBP_OPTROUTINES_TAG="{tag}"',
                                             *(("-DWEBP_DISPATCH_ON",) if simd_on else ()))))
    commands.append(["cc", "-o", tool, tool_object, library, *maths_objects, f"-Wl,-Map,{tool}.map", "-lm"])
    return commands


def build_libwebp_optroutines(source, simd_on=False):
    """Builds webp_encode_reference against its own libwebp.a (the libwebp recipe's flags plus the maths log) and the
    pinned optimized-routines maths, into a cache directory keyed by the pins, the flags and the sources of the tool
    and webp_maths_log.h; returns the executable, whose link map is <executable>.map. simd_on builds the SIMD-on
    variant of spec section 8's check instead."""
    simd_off = source.get("notes", {}).get("simdOffFlags")
    if not simd_off:
        raise GenerateError("source.json notes.simdOffFlags must list the flags that keep libwebp's SIMD paths out")
    libraries = {entry["name"]: entry for entry in source.get("sources", []) if entry["kind"] == "library"}
    key = hashlib.sha256()
    for name in ("libwebp", "optimized-routines"):
        if name not in libraries:
            raise GenerateError("source.json must list exactly two library sources, libwebp and optimized-routines")
        key.update(libraries[name]["sha256"].encode() + b"\n")
    key.update(json.dumps(simd_off).encode() + b"\n")
    for name in ("webp_encode_reference.c", "webp_maths_log.h"):
        key.update(file_sha256(os.path.join(HERE, name)).encode())
    if simd_on:
        key.update(json.dumps([WEBP_SIMD_ON_CONFIG, WEBP_SIMD_ON_FILE_FLAGS]).encode())
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    variant = "libwebp-optroutines-simd" if simd_on else "libwebp-optroutines"
    target = os.path.join(cache, "build", f"{variant}-{key.hexdigest()[:16]}")
    tool = os.path.join(target, "webp_encode_reference")
    if os.path.isfile(tool) and os.path.isfile(f"{tool}.map"):
        return tool

    paths = libwebp_optroutines_sources(source)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        tree = unpack_library(paths["libwebp"], os.path.join(work, "libwebp"))
        routines = unpack_library(paths["optimized-routines"], os.path.join(work, "optimized-routines"))
        with open(os.path.join(tree, "src", "webp", "config.h"), "w", encoding="utf-8") as f:
            if simd_on:
                f.write("/* libwebp-optroutines recipe of tools/conformance/generate.py: SIMD on, no threads. */\n"
                        + WEBP_SIMD_ON_CONFIG)
            else:
                f.write("/* libwebp-optroutines recipe of tools/conformance/generate.py: no SIMD, no threads. */\n")
        os.makedirs(os.path.join(work, "obj"))
        staged = os.path.join(work, "tools")
        os.makedirs(staged)
        staged_tool = os.path.join(staged, "webp_encode_reference")
        tag = libraries["optimized-routines"]["tag"]
        for command in libwebp_optroutines_commands(tree, routines, work, simd_off, staged_tool, tag, simd_on):
            run(command, timeout=LIBWEBP_BUILD_TIMEOUT_SECONDS)
        # The map names the staged path; the cached tool keeps it, since only object names are read from it.
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tool


def delay_ticks(num, den):
    """An APNG frame delay in 100 ns ticks: delay_den 0 means 100; rounded half up (Contracts, the delay rule)."""
    den = den or 100
    return (num * 10_000_000 + den // 2) // den


def apng_case(tool, case_id, input_path, tree):
    """Runs the APNG reference on one case and returns its manifest row: an animation's composited frames, loop count
    and delays, or the default image of a file whose animation is broken, with its warning."""
    case_input = f"cases/{os.path.basename(input_path)}"
    prefix = os.path.join(tree, "references", case_id)
    try:
        result = subprocess.run([tool, input_path, prefix], capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::reference tool failed on {case_id}: timed out after {CASE_TIMEOUT_SECONDS} s")
    shutil.copyfile(input_path, os.path.join(tree, case_input))
    case = {"id": case_id, "input": case_input, "sha256": file_sha256(input_path)}
    if result.returncode == 2:
        case.update(outcome="refuse", referenceMessage=result.stderr.strip())
        return case
    if result.returncode != 0:
        raise GenerateError(
            f"::error::reference tool failed on {case_id}: exit {result.returncode}: {result.stderr.strip()}")
    if not result.stdout.strip():
        raise GenerateError(f"::error::reference tool printed no report for {case_id}")
    report = json.loads(result.stdout.strip().splitlines()[-1])
    frames = [f"references/{case_id}-{i}.pam" for i in range(report["frames"])]
    for rel in frames:
        if not os.path.isfile(os.path.join(tree, rel)):
            raise GenerateError(f"::error::reference tool wrote no {rel} for {case_id}")
    case["outcome"] = "decode"
    if "delayTicks" in report:
        case.update(frames=frames, loopCount=report["loopCount"], delayTicks=report["delayTicks"])
    else:
        case.update(reference=frames[0], referenceSha256=file_sha256(os.path.join(tree, frames[0])))
        if report.get("fallback"):
            case["warnings"] = [ANIMATION_IGNORED]
    return case


def reference_case(tool, case_id, input_path, tree, pending, hash_reference=False, scale=None, drop_over_bound=False):
    """Runs the reference tool on one case and returns its manifest row, or None for a case over bound B when
    drop_over_bound is set."""
    base = os.path.basename(input_path)
    case_input = f"cases/{base}"
    reference = f"references/{case_id}.pam"
    reference_path = os.path.join(tree, reference)
    command = [tool, *(["--scale", scale] if scale else []), input_path, reference_path]
    try:
        result = subprocess.run(command, capture_output=True, text=True, timeout=CASE_TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        raise GenerateError(f"::error::reference tool failed on {case_id}: timed out after {CASE_TIMEOUT_SECONDS} s")
    if result.returncode == BOUND_EXCEEDED_EXIT:
        if os.path.exists(reference_path):
            os.remove(reference_path)
        if drop_over_bound:
            return None
        raise GenerateError(f"::error::{case_id} exceeds bound B: {result.stderr.strip()}")
    shutil.copyfile(input_path, os.path.join(tree, case_input))
    case = {"id": case_id, "input": case_input, "sha256": file_sha256(input_path)}
    if result.returncode == 0 and os.path.isfile(reference_path):
        case.update(outcome="decode", reference=reference)
        if hash_reference:
            case["referenceSha256"] = file_sha256(reference_path)
        if scale:
            case["decode"] = {"scale": scale}
    elif result.returncode == 2:
        if os.path.exists(reference_path):
            os.remove(reference_path)
        case.update(outcome="refuse", referenceMessage=result.stderr.strip())
    else:
        raise GenerateError(
            f"::error::reference tool failed on {case_id}: exit {result.returncode}: {result.stderr.strip()}"
        )
    if pending:
        case["pending"] = pending
    return case


def scale_cases(tool, case_id, input_path, tree, scales, pending, hash_reference):
    """The scaled rows of a decoded case, kept only when every scale gives a different size: libjpeg returns a
    lossless file, and a file too small to shrink, at one size whatever the scale asks."""
    if not scales:
        return []
    rows = []
    for scale in scales:
        scale_id = f"{case_id}-scale{scale.split('/')[1]}"
        row = reference_case(tool, scale_id, input_path, tree, pending.get(scale_id), hash_reference, scale)
        if row["outcome"] != "decode":
            raise GenerateError(f"::error::{scale_id}: the reference refused a scale of a file it decodes")
        rows.append(row)
    sizes = {pam_size(os.path.join(tree, row["reference"])) for row in rows}
    sizes.add(pam_size(os.path.join(tree, f"references/{case_id}.pam")))
    if len(sizes) == len(rows) + 1:
        return rows
    for row in rows:
        os.remove(os.path.join(tree, row["reference"]))
    return []


def pam_size(path):
    with open(path, "rb") as f:
        header = f.read(256).split(b"ENDHDR", 1)[0].decode("ascii")
    fields = dict(line.split(" ", 1) for line in header.splitlines()[1:] if " " in line)
    return int(fields["WIDTH"]), int(fields["HEIGHT"])


def scan_visits(path):
    """Coefficient-block visits per block: the blocks of every scan's components over the frame's blocks.
    None when the file has no frame or ends before one."""
    with open(path, "rb") as f:
        data = f.read()
    if data[:2] != b"\xff\xd8":
        return None
    blocks, total, visits, at = {}, 0, 0, 2
    while at + 4 <= len(data):
        if data[at] != 0xFF:
            at += 1
            continue
        marker = data[at + 1]
        if marker == 0xFF:
            at += 1
            continue
        if marker == 0xD9:
            break
        if 0xD0 <= marker <= 0xD7 or marker == 0x01:
            at += 2
            continue
        length = int.from_bytes(data[at + 2 : at + 4], "big")
        payload = data[at + 4 : at + 2 + length]
        at += 2 + length
        if 0xC0 <= marker <= 0xCF and marker not in (0xC4, 0xC8, 0xCC):
            if len(payload) < 6:
                return None
            height, width, count = int.from_bytes(payload[1:3], "big"), int.from_bytes(payload[3:5], "big"), payload[5]
            if count == 0 or len(payload) < 6 + 3 * count:
                return None
            sampling = [(payload[6 + 3 * k], payload[7 + 3 * k] >> 4, payload[7 + 3 * k] & 15) for k in range(count)]
            h_max, v_max = max(h for _, h, _ in sampling), max(v for _, _, v in sampling)
            if h_max == 0 or v_max == 0:
                return None
            for component, h, v in sampling:
                columns = ceil_div(ceil_div(width * h, h_max), 8)
                rows = ceil_div(ceil_div(height * v, v_max), 8)
                blocks[component] = columns * rows
            total = sum(blocks.values())
        elif marker == 0xDA:
            count = min(payload[0], (len(payload) - 1) // 2) if payload else 0
            visits += sum(blocks.get(payload[1 + 2 * k], 0) for k in range(count))
            while at + 1 < len(data) and not is_marker_after_scan(data[at], data[at + 1]):
                at += 1
    return visits / total if total else None


def is_marker_after_scan(first, second):
    """True for a marker that ends entropy-coded data: not a stuffed zero and not a restart marker."""
    return first == 0xFF and second != 0 and not 0xD0 <= second <= 0xD7


def ceil_div(a, b):
    return -(-a // b)


def verify(generated, committed):
    strict = []
    for sub in ("cases", "sources", "references"):
        a, b = list_files(generated, sub), list_files(committed, sub)
        for rel in sorted(a.keys() | b.keys()):
            if rel not in a or rel not in b or a[rel] != b[rel]:
                strict.append(f"differs: {rel}")

    # An encode corpus's maths.log (every maths call the reference made) and its SIMD-on record are part of what it
    # proves: the benchmark labels its rows exact from the committed simdOnMatches. The JPEG 2000 corpora hold the
    # reference's samples and single steps beside the manifest.
    for name in ("maths.log", "components.json", "vectors.json"):
        a, b = (os.path.join(root, name) for root in (generated, committed))
        if (os.path.isfile(a) or os.path.isfile(b)) and (
                not os.path.isfile(a) or not os.path.isfile(b) or file_sha256(a) != file_sha256(b)):
            strict.append(f"differs: {name}")
    if read_source_field(generated, "simdOnMatches") != read_source_field(committed, "simdOnMatches"):
        strict.append("differs: source.json/simdOnMatches")

    notices = []
    (first, encode), (second, committed_encode) = load_corpus(generated), load_corpus(committed)
    if encode != committed_encode:
        strict.append("differs: encode.json")
    for field in ("schemaVersion", "sources") if encode else ("schemaVersion", "format", "toleranceId"):
        if first.get(field) != second.get(field):
            strict.append(f"differs: manifest/{field}")
    for field in REFERENCE_FIELDS:
        if first.get("reference", {}).get(field) != second.get("reference", {}).get(field):
            notices.append(f"::notice::reference block differs: {field}")
    cases_a = {c["id"]: c for c in first.get("cases", [])}
    cases_b = {c["id"]: c for c in second.get("cases", [])}
    for case_id in sorted(cases_a.keys() | cases_b.keys()):
        if case_id not in cases_a or case_id not in cases_b:
            strict.append(f"differs: {case_id}")
            continue
        # Every field of an encode case is strict: each one changes the bytes the reference writes.
        fields = sorted(cases_a[case_id].keys() | cases_b[case_id].keys()) if encode else STRICT_CASE_FIELDS
        for field in fields:
            if cases_a[case_id].get(field) != cases_b[case_id].get(field):
                strict.append(f"differs: {case_id}/{field}")
        if cases_a[case_id].get("referenceMessage") != cases_b[case_id].get("referenceMessage"):
            notices.append(f"::notice::{case_id} referenceMessage differs")

    for line in notices + strict:
        print(line)
    return 1 if strict else 0


def read_source_field(root, field):
    path = os.path.join(root, "source.json")
    if not os.path.isfile(path):
        return None
    with open(path, encoding="utf-8") as f:
        return json.load(f).get(field)


def list_files(root, sub):
    base = os.path.join(root, sub)
    files = {}
    for directory, _, names in os.walk(base):
        for file_name in names:
            path = os.path.join(directory, file_name)
            files[os.path.relpath(path, root).replace(os.sep, "/")] = file_sha256(path)
    return files


def load_manifest(directory):
    with open(os.path.join(directory, "manifest.json"), encoding="utf-8") as f:
        return json.load(f)


def load_encode(directory):
    with open(os.path.join(directory, "encode.json"), encoding="utf-8") as f:
        return json.load(f)


def load_corpus(directory):
    """Returns (document, is_encode): the directory's encode.json when it has one, else its manifest.json."""
    if os.path.isfile(os.path.join(directory, "encode.json")):
        return load_encode(directory), True
    return load_manifest(directory), False


def file_sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def os_name():
    try:
        with open("/etc/os-release", encoding="utf-8") as f:
            for line in f:
                if line.startswith("PRETTY_NAME="):
                    return line.split("=", 1)[1].strip().strip('"')
    except OSError:
        pass
    return platform.platform()


def metadata_pins():
    with open(METADATA_TOOLS, encoding="utf-8") as f:
        return json.load(f)


def metadata_tools(name, pins=None):
    """Prepares one metadata reference recipe of metadata_tools.json in the tool cache and returns {tool: command},
    each command a list ready for subprocess. ExifTool runs with the host's Perl; libavif and libjxl are their
    releases' static Linux tools; libheif is built static with libde265, x265 and the jpeg corpus's libjpeg-turbo."""
    if name not in METADATA_RECIPES:
        raise GenerateError(f"no metadata recipe {name}; the recipes are {', '.join(METADATA_RECIPES)}")
    pins = pins or metadata_pins()
    pin = pins[name]
    keyed = [pin]
    if name == "libheif":
        keyed += [pins["cmake"], file_sha256(os.path.join(DEFAULT_ROOT, "jpeg", "source.json"))]
    key = hashlib.sha256(json.dumps(keyed, sort_keys=True).encode()).hexdigest()[:16]
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    target = os.path.join(cache, f"metadata-{name}-{key}")
    tools = {tool: os.path.join(target, "bin", tool) for tool in pin.get("tools", ("exiftool",))}
    commands = {tool: (["perl", path] if tool == "exiftool" else [path]) for tool, path in tools.items()}
    if name == "exiftool":
        check_exiftool_perl()
    if all(os.path.isfile(path) for path in tools.values()):
        return commands
    os.makedirs(cache, exist_ok=True)
    work = tempfile.mkdtemp(prefix=f"metadata-{name}-", dir=cache)
    try:
        staged = os.path.join(work, "out")
        os.makedirs(os.path.join(staged, "bin"))
        if name == "exiftool":
            # The script finds its lib directory beside itself, so the whole release tree becomes bin.
            os.rmdir(os.path.join(staged, "bin"))
            shutil.move(unpack_library(fetch(pin), os.path.join(work, "src")), os.path.join(staged, "bin"))
        elif name == "libavif":
            with zipfile.ZipFile(fetch(pin)) as archive:
                for tool in pin["tools"]:
                    with archive.open(tool) as src, open(os.path.join(staged, "bin", tool), "wb") as dst:
                        shutil.copyfileobj(src, dst)
        elif name == "libjxl":
            with zipfile.ZipFile(fetch(pin)) as archive, archive.open("release_file.tar.gz") as inner:
                with tarfile.open(fileobj=inner, mode="r:gz") as tar:
                    for tool in pin["tools"]:
                        try:
                            member = tar.extractfile(f"tools/{tool}")
                        except KeyError:
                            member = None
                        if member is None:
                            raise GenerateError(f"the libjxl archive holds no tools/{tool}")
                        with open(os.path.join(staged, "bin", tool), "wb") as dst:
                            shutil.copyfileobj(member, dst)
        else:
            build_libheif(pins, work, os.path.join(staged, "bin"))
        for tool in tools:
            os.chmod(os.path.join(staged, "bin", tool), 0o755)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return commands


def check_exiftool_perl():
    result = subprocess.run(["perl", f"-M{EXIFTOOL_PERL_MODULE}", "-e", "1"], capture_output=True, timeout=60)
    if result.returncode != 0:
        raise GenerateError(f"ExifTool reads JPEG XL brob boxes only with the Perl module {EXIFTOOL_PERL_MODULE} "
                            f"(apt package libio-compress-brotli-perl), which this host lacks")


def metadata_source(name, pins=None):
    """Unpacks a recipe's pinned source tree for reading (libjxl's decoder) and returns its top directory."""
    pin = (pins or metadata_pins())[name]["source"]
    cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
    target = os.path.join(cache, f"metadata-{name}-source-{pin['sha256'][:16]}")
    if not os.path.isdir(target):
        unpack_library(fetch(pin), target)
    entries = os.listdir(target)
    if len(entries) != 1:
        raise GenerateError(f"the {name} source at {target} holds {len(entries)} top entries, not one directory")
    return os.path.join(target, entries[0])


def cmake_command(pins, work):
    """The pinned Kitware cmake, unpacked into work."""
    tree = unpack_library(fetch(pins["cmake"]), os.path.join(work, "cmake"))
    return os.path.join(tree, "bin", "cmake")


def build_libheif(pins, work, bin_dir):
    """Builds libde265, x265, libjpeg-turbo and libheif static into one prefix and copies the examples into bin_dir."""
    cmake = cmake_command(pins, work)
    prefix = os.path.join(work, "prefix")
    sources = {entry["name"]: entry for entry in pins["libheif"]["sources"]}
    with open(os.path.join(DEFAULT_ROOT, "jpeg", "source.json"), encoding="utf-8") as f:
        jpeg = [entry for entry in json.load(f)["sources"] if entry["kind"] == "library"]
    if len(jpeg) != 1:
        raise GenerateError("conformance/jpeg/source.json must list exactly one library source")
    common = ["-G", "Unix Makefiles", "-DCMAKE_BUILD_TYPE=Release", f"-DCMAKE_INSTALL_PREFIX={prefix}",
              f"-DCMAKE_PREFIX_PATH={prefix}", "-DCMAKE_INSTALL_LIBDIR=lib", "-DBUILD_SHARED_LIBS=OFF",
              "-DCMAKE_POSITION_INDEPENDENT_CODE=ON"]
    steps = (
        ("libde265", sources["libde265"], "", ["-DENABLE_SDL=OFF", "-DENABLE_DECODER=OFF", "-DENABLE_ENCODER=OFF"]),
        ("x265", sources["x265"], "source", ["-DENABLE_SHARED=OFF", "-DENABLE_CLI=OFF", "-DENABLE_ASSEMBLY=OFF",
                                             "-DENABLE_LIBNUMA=OFF"]),
        ("libjpeg-turbo", jpeg[0], "", ["-DWITH_SIMD=0", "-DENABLE_SHARED=0", "-DWITH_TURBOJPEG=0"]),
        ("libheif", sources["libheif"], "", [
            "-DWITH_EXAMPLES=ON", "-DBUILD_TESTING=OFF", "-DWITH_LIBDE265=ON", "-DWITH_X265=ON",
            "-DWITH_AOM_DECODER=OFF", "-DWITH_AOM_ENCODER=OFF", "-DWITH_DAV1D=OFF", "-DWITH_RAV1E=OFF",
            "-DWITH_SvtEnc=OFF", "-DWITH_KVAZAAR=OFF", "-DWITH_OpenJPEG_DECODER=OFF", "-DWITH_OpenJPEG_ENCODER=OFF",
            "-DWITH_FFMPEG_DECODER=OFF", "-DWITH_JPEG_DECODER=OFF", "-DWITH_JPEG_ENCODER=OFF",
            "-DWITH_OPENJPH_ENCODER=OFF", "-DWITH_GDK_PIXBUF=OFF", "-DWITH_LIBSHARPYUV=OFF",
            "-DENABLE_PLUGIN_LOADING=OFF", "-DWITH_HEADER_COMPRESSION=OFF", "-DCMAKE_DISABLE_FIND_PACKAGE_PNG=ON",
            "-DCMAKE_DISABLE_FIND_PACKAGE_TIFF=ON", "-DCMAKE_DISABLE_FIND_PACKAGE_Doxygen=ON",
            "-DCMAKE_EXE_LINKER_FLAGS=-static-libstdc++ -static-libgcc"]),
    )
    timeout = METADATA_BUILD_TIMEOUT_SECONDS
    for name, pin, subdir, options in steps:
        tree = unpack_library(fetch(pin), os.path.join(work, f"{name}-src"))
        build = os.path.join(work, f"{name}-build")
        run([cmake, "-S", os.path.join(tree, subdir) if subdir else tree, "-B", build, *common, *options],
            timeout=timeout)
        run([cmake, "--build", build, "-j", str(min(os.cpu_count() or 2, 8))], timeout=timeout)
        run([cmake, "--install", build], timeout=timeout)
    for tool in pins["libheif"]["tools"]:
        shutil.copy2(os.path.join(prefix, "bin", tool), os.path.join(bin_dir, tool))


def run(command, timeout=300, cwd=None):
    result = subprocess.run(command, capture_output=True, text=True, timeout=timeout, cwd=cwd)
    if result.returncode != 0:
        raise GenerateError(f"{' '.join(command)} exited {result.returncode}: {result.stderr.strip()}")
    return result


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
