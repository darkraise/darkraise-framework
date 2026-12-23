#!/usr/bin/env python3
"""Builds the JBIG2 references at jbig2_tools.json's pins into ${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/jbig2/<key>:
jbig2dec (a decoder; AGPL, run as a program only), jbig2enc with a static leptonica (an encoder), and PDFium from the
pinned pypdfium2 wheel, unpacked and never installed. A second call with the same pins does nothing.

    python3 tools/conformance/jbig2_build.py            build what is missing, print the directory
    python3 tools/conformance/jbig2_build.py --check    exit 0 when everything is there, 1 otherwise

Linux x64 with a C and C++ compiler, make and Python 3; the cmake the build uses is metadata_tools.json's."""

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import generate  # noqa: E402

PINS = os.path.join(HERE, "jbig2_tools.json")
BUILD_TIMEOUT_SECONDS = 1500
JOBS = "4"
JBIG2DEC_SOURCES = ("jbig2", "jbig2_arith", "jbig2_arith_iaid", "jbig2_arith_int", "jbig2_generic", "jbig2_halftone",
                    "jbig2_huffman", "jbig2_hufftab", "jbig2_image", "jbig2_image_pbm", "jbig2_mmr", "jbig2_page",
                    "jbig2_refinement", "jbig2_segment", "jbig2_symbol_dict", "jbig2_text", "jbig2dec", "sha1",
                    "getopt", "getopt1")
JBIG2ENC_SOURCES = ("jbig2", "jbig2arith", "jbig2comparator", "jbig2enc", "jbig2sym")
LEPTONICA_OFF = ("ZLIB", "PNG", "GIF", "JPEG", "TIFF", "WEBP", "OPENJPEG")
BUILT = ("bin/jbig2dec", "bin/jbig2enc", "pdfium/pypdfium2_raw/libpdfium.so")


class BuildError(Exception):
    pass


def load_pins():
    with open(PINS, encoding="utf-8") as f:
        return json.load(f)


def tool_dir(pins=None):
    pins = pins or load_pins()
    keyed = {name: pins[name]["sha256"] for name in ("pdfium", "jbig2dec", "leptonica", "jbig2enc")}
    key = hashlib.sha256(json.dumps(keyed, sort_keys=True).encode()).hexdigest()[:12]
    cache = os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache")
    return os.path.join(cache, "darkraise-tools", "jbig2", key)


def is_built(root):
    return all(os.path.isfile(os.path.join(root, *name.split("/"))) for name in BUILT)


def run(command, cwd=None):
    result = subprocess.run(command, cwd=cwd, capture_output=True, text=True, timeout=BUILD_TIMEOUT_SECONDS)
    if result.returncode != 0:
        tail = "\n".join((result.stdout + result.stderr).strip().splitlines()[-30:])
        raise BuildError(f"{' '.join(command)} exited {result.returncode}:\n{tail}")


def build(pins):
    root = tool_dir(pins)
    if is_built(root):
        return root
    os.makedirs(os.path.dirname(root), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(root), prefix=".build-")
    try:
        stage = os.path.join(work, "stage")
        os.makedirs(os.path.join(stage, "bin"))
        tree = generate.unpack_library(generate.fetch(pins["jbig2dec"]), os.path.join(work, "jbig2dec"))
        run(["cc", "-O2", "-DHAVE_STDINT_H", "-DHAVE_STRING_H", "-DHAVE_GETOPT_H", "-I.",
             *(f"{name}.c" for name in JBIG2DEC_SOURCES), "-o", os.path.join(stage, "bin", "jbig2dec")], cwd=tree)

        cmake = generate.cmake_command(generate.metadata_pins(), work)
        tree = generate.unpack_library(generate.fetch(pins["leptonica"]), os.path.join(work, "leptonica"))
        prefix = os.path.join(work, "prefix")
        trees = os.path.join(work, "leptonica-build")
        run([cmake, "-S", tree, "-B", trees, "-G", "Unix Makefiles", "-DCMAKE_BUILD_TYPE=Release",
             f"-DCMAKE_INSTALL_PREFIX={prefix}", "-DCMAKE_INSTALL_LIBDIR=lib", "-DBUILD_SHARED_LIBS=OFF",
             "-DBUILD_PROG=OFF", "-DSW_BUILD=OFF", *(f"-DENABLE_{name}=OFF" for name in LEPTONICA_OFF)])
        run([cmake, "--build", trees, "-j", JOBS])
        run([cmake, "--install", trees])

        tree = generate.unpack_library(generate.fetch(pins["jbig2enc"]), os.path.join(work, "jbig2enc"))
        run(["g++", "-std=c++17", "-O2", "-DNDEBUG", f"-DVERSION=\"{pins['jbig2enc']['version']}\"",
             f"-I{prefix}/include", f"-I{prefix}/include/leptonica", *(f"{name}.cc" for name in JBIG2ENC_SOURCES),
             os.path.join(prefix, "lib", "libleptonica.a"), "-lm", "-o", os.path.join(stage, "bin", "jbig2enc")],
            cwd=os.path.join(tree, "src"))

        with zipfile.ZipFile(generate.fetch(pins["pdfium"])) as wheel:
            wheel.extractall(os.path.join(stage, "pdfium"))
        if os.path.isdir(root):
            shutil.rmtree(root)
        os.replace(stage, root)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    if not is_built(root):
        raise BuildError(f"the build left no {', '.join(BUILT)} under {root}")
    return root


def main(argv):
    parser = argparse.ArgumentParser(prog="jbig2_build.py", description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args(argv)
    pins = load_pins()
    if args.check:
        return 0 if is_built(tool_dir(pins)) else 1
    print(build(pins))
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except (BuildError, generate.GenerateError, OSError) as error:
        print(f"::error::{error}", file=sys.stderr)
        sys.exit(1)
