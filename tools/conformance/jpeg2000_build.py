#!/usr/bin/env python3
"""Builds the JPEG 2000 references at the pins of conformance/jpeg2000/source.json: OpenJPEG as opj_compress,
opj_decompress and jpeg2000_reference, the first and the last also as vectors_compress and vectors_reference, which record
what their code-block coder and wavelets do (jpeg2000_vectors.h), and OpenJPH as ojph_compress (the HTJ2K cases' encoder), into
${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/jpeg2000/<key>/bin. A second call with the same pins does nothing.

    python3 tools/conformance/jpeg2000_build.py            build what is missing, print the bin directory
    python3 tools/conformance/jpeg2000_build.py --check    exit 0 when everything is built and current, 1 otherwise

OpenJPEG's own CMake adds -ffast-math to a Release build, which lets the compiler reorder the 9/7 and colour
arithmetic: its lossy codestreams then change with the compiler and the instruction set, and so does a decode of
zoo2.jp2. This recipe compiles the sources directly with -O3 -ffp-contract=off and no -ffast-math, where the SSE and
the scalar paths give the same bytes, which is what the managed codec is held to.

Linux or macOS with a C and C++ compiler and Python 3."""

import argparse
import glob
import hashlib
import json
import os
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import generate  # noqa: E402

SOURCE = os.path.join(REPO, "tests", "assets", "verification", "conformance", "jpeg2000", "source.json")
BUILD_TIMEOUT_SECONDS = 900
TOOLS = ("opj_compress", "opj_decompress", "jpeg2000_reference", "ojph_compress", "vectors_compress",
         "vectors_reference")
C_FLAGS = ["-std=gnu99", "-O3", "-DNDEBUG", "-ffp-contract=off", "-w"]
CXX_FLAGS = ["-std=c++14", "-O2", "-DNDEBUG", "-ffp-contract=off", "-w", "-DOJPH_DISABLE_SIMD"]
OPENJP2_LEFT_OUT = {"bench_dwt.c", "test_sparse_array.c", "t1_generate_luts.c", "t1_ht_generate_luts.c",
                    "cidx_manager.c", "phix_manager.c", "ppix_manager.c", "thix_manager.c", "tpix_manager.c"}
OPJ_CONFIG = """#ifndef OPJ_CONFIG_H_INCLUDED
#define OPJ_CONFIG_H_INCLUDED
#define OPJ_VERSION_MAJOR {0}
#define OPJ_VERSION_MINOR {1}
#define OPJ_VERSION_BUILD {2}
#endif
"""
OPJ_CONFIG_PRIVATE = """#define OPJ_PACKAGE_VERSION "{0}"
#define OPJ_HAVE_FSEEKO ON
#define OPJ_HAVE_POSIX_MEMALIGN
#ifndef _POSIX_C_SOURCE
#define _POSIX_C_SOURCE 200112L
#endif
"""


def load_pins():
    with open(SOURCE, encoding="utf-8") as f:
        sources = {entry["name"]: entry for entry in json.load(f)["sources"]}
    return {name: sources[name] for name in ("openjpeg", "openjph")}


def tool_dir(pins):
    key = hashlib.sha256(json.dumps([pins, C_FLAGS, CXX_FLAGS], sort_keys=True).encode())
    for name in ("jpeg2000_reference.c", "jpeg2000_vectors.h", "jpeg2000_build.py"):
        with open(os.path.join(HERE, name), "rb") as f:
            key.update(f.read())
    cache = os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache")
    versions = f"openjpeg-{pins['openjpeg']['version']}-openjph-{pins['openjph']['version']}"
    return os.path.join(cache, "darkraise-tools", "jpeg2000", f"{versions}-{key.hexdigest()[:12]}")


def built(target):
    return all(os.path.isfile(os.path.join(target, "bin", tool)) for tool in TOOLS)


def write(path, text):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def recorded(library, name, define, replacements, work):
    """A copy of one library source whose calls go through jpeg2000_vectors.h."""
    with open(os.path.join(library, name), encoding="utf-8") as f:
        text = f.read()
    for old, new in replacements:
        if text.count(old) != 1:
            raise generate.GenerateError(f"{name} holds {old!r} {text.count(old)} times, not once")
        text = text.replace(old, new)
    path = os.path.join(work, f"vectors_{name}")
    write(path, define + text)
    return path


def build_openjpeg(pin, work, bin_dir):
    tree = generate.unpack_library(generate.fetch(pin), os.path.join(work, "openjpeg"))
    config = os.path.join(work, "config")
    os.makedirs(config)
    write(os.path.join(config, "opj_config.h"), OPJ_CONFIG.format(*pin["version"].split(".")))
    write(os.path.join(config, "opj_config_private.h"), OPJ_CONFIG_PRIVATE.format(pin["version"]))
    # No PNG, TIFF or Little CMS: the corpus feeds PNM, PAM and raw files.
    write(os.path.join(config, "opj_apps_config.h"), '#include "opj_config_private.h"\n')
    library = os.path.join(tree, "src", "lib", "openjp2")
    common = os.path.join(tree, "src", "bin", "common")
    apps = os.path.join(tree, "src", "bin", "jp2")
    sources = [path for path in sorted(glob.glob(os.path.join(library, "*.c")))
               if os.path.basename(path) not in OPENJP2_LEFT_OUT]
    include = ["-DOPJ_STATIC", f"-I{config}", f"-I{library}", f"-I{common}", f"-I{apps}"]
    shared = [os.path.join(common, name) for name in ("color.c", "opj_getopt.c")]
    shared += [os.path.join(apps, name) for name in ("convert.c", "convertbmp.c")]
    header = f'#include "{os.path.join(HERE, "jpeg2000_vectors.h")}"\n'
    t1 = recorded(library, "t1.c", "", [
        ("static void opj_t1_clbl_decode_processor(", f"#define VECTORS_T1\n{header}static void opj_t1_clbl_decode_processor("),
        ("OPJ_FALSE == opj_t1_decode_cblk(", "OPJ_FALSE == vector_decode_cblk("),
        ("OPJ_FALSE == opj_t1_ht_decode_cblk(", "OPJ_FALSE == vector_ht_decode_cblk("),
        ("            opj_t1_encode_cblk(\n", "            vector_encode_cblk(\n"),
        ("    if (tccp->qmfbid == 1) {\n        /* Do multiplication",
         "    vector_plane = tiledp;\n    vector_stride = tile_w;\n    if (tccp->qmfbid == 1) {\n        /* Do multiplication"),
    ], work)
    tcd = recorded(library, "tcd.c", '#include "opj_includes.h"\n' + header, [
        (f"! {call}(p_tcd, l_tile_comp", f"! vector_{call[4:]}(p_tcd, l_tile_comp")
        for call in ("opj_dwt_decode", "opj_dwt_decode_real", "opj_dwt_encode", "opj_dwt_encode_real")
    ], work)
    hooked = [path for path in sources if os.path.basename(path) not in ("t1.c", "tcd.c")] + [t1, tcd]
    compress = [os.path.join(apps, "opj_compress.c"), os.path.join(apps, "index.c"), *shared]
    decompress = [os.path.join(apps, "opj_decompress.c"), os.path.join(apps, "index.c"), *shared]
    reference = [os.path.join(HERE, "jpeg2000_reference.c")]
    for tool, own, parts in (("opj_compress", compress, sources), ("opj_decompress", decompress, sources),
                             ("jpeg2000_reference", reference, sources), ("vectors_compress", compress, hooked),
                             ("vectors_reference", reference, hooked)):
        generate.run(["cc", *C_FLAGS, *include, "-o", os.path.join(bin_dir, tool), *own, *parts, "-lm"],
                     timeout=BUILD_TIMEOUT_SECONDS)


def build_openjph(pin, work, bin_dir):
    tree = generate.unpack_library(generate.fetch(pin), os.path.join(work, "openjph"))
    core = os.path.join(tree, "src", "core")
    simd = ("_sse", "_ssse", "_avx", "_wasm", "_vsx", "_neon")
    sources = [path for path in sorted(glob.glob(os.path.join(core, "**", "*.cpp"), recursive=True))
               if not any(mark in os.path.basename(path) for mark in simd)]
    apps = os.path.join(tree, "src", "apps")
    sources += [os.path.join(apps, "ojph_compress", "ojph_compress.cpp"), os.path.join(apps, "others", "ojph_img_io.cpp")]
    allocator = os.path.join(work, "ojph_mem_c.o")
    generate.run(["cc", "-O2", "-w", f"-I{os.path.join(core, 'openjph')}", "-c", "-o", allocator,
                  os.path.join(core, "others", "ojph_mem_c.c")], timeout=BUILD_TIMEOUT_SECONDS)
    generate.run(["c++", *CXX_FLAGS, f"-I{os.path.join(core, 'openjph')}", f"-I{core}", f"-I{os.path.join(apps, 'common')}",
                  "-o", os.path.join(bin_dir, "ojph_compress"), *sources, allocator],
                 timeout=BUILD_TIMEOUT_SECONDS)


def build(pins):
    target = tool_dir(pins)
    if built(target):
        return target
    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        staged = os.path.join(work, "staged")
        bin_dir = os.path.join(staged, "bin")
        os.makedirs(bin_dir)
        build_openjpeg(pins["openjpeg"], work, bin_dir)
        build_openjph(pins["openjph"], work, bin_dir)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return target


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args(argv)
    pins = load_pins()
    if args.check:
        return 0 if built(tool_dir(pins)) else 1
    try:
        print(os.path.join(build(pins), "bin"))
    except generate.GenerateError as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
