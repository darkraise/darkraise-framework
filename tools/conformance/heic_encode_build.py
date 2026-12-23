"""Builds the references of the HEIC encoder: Kvazaar at the pin of heic_encode_tools.json, once per bit depth, each as
shipped but for patches 0002 and 0003 (kvazaar8, kvazaar10) and again with the tracing patch (kvazaar8-trace,
kvazaar10-trace), and heic_encode_planes against avif_build.py's libavif, into
${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/heic-encode/<version>-<key>. A second call with the same pins, patches and
programs does nothing. HM, dec265 and the libheif tools come from hevc_build.py.

    python3 tools/conformance/heic_encode_build.py            build what is missing, print the bin directory
    python3 tools/conformance/heic_encode_build.py --check    exit 0 when everything is built and current, 1 otherwise

Linux with a C compiler, make, patch and Python 3. The patches (heic_kvazaar_patches):
  0001-darkraise-trace            calls darkraise_trace.c, which writes the records heic_encode_generate.py describes
  0002-monochrome-conformance-window  Kvazaar writes the window of a 4:0:0 picture in units of two samples, where 7.4.3.2.1
                                  has units of one, so a size that is not a multiple of eight decodes too large
  0003-padding-of-deep-samples    Kvazaar's file reader repeats the last row by a count of bytes, so of rows that pad a 10-bit
                                  picture to a multiple of eight it fills the left half and leaves the right one unwritten"""

import argparse
import hashlib
import json
import os
import shutil
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import avif_build  # noqa: E402
import generate  # noqa: E402
import hevc_build  # noqa: E402

PINS = os.path.join(HERE, "heic_encode_tools.json")
PATCHES = os.path.join(HERE, "heic_kvazaar_patches")
TRACE_SOURCES = ("darkraise_trace.c", "darkraise_trace.h")
PLANES = "heic_encode_planes"
STAMP = "tools.json"
PROGRAMS = {f"kvazaar{depth}{suffix}": (depth, bool(suffix)) for depth in (8, 10) for suffix in ("", "-trace")}


def load_pins():
    with open(PINS, encoding="utf-8") as f:
        return json.load(f)


def key(pins):
    digest = hashlib.sha256(json.dumps(pins, sort_keys=True).encode())
    for path in (__file__, os.path.join(HERE, PLANES + ".c"), *(os.path.join(PATCHES, name) for name in TRACE_SOURCES)):
        digest.update(generate.file_sha256(path).encode())
    digest.update(avif_build.library_key(avif_build.load_pins()).encode())
    return digest.hexdigest()


def tool_dir(pins=None):
    pins = pins or load_pins()
    cache = os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache")
    return os.path.join(cache, "darkraise-tools", "heic-encode", f"kvazaar-{pins['kvazaar']['version']}-{key(pins)[:12]}")


def bin_dir(pins=None):
    return os.path.join(tool_dir(pins), "bin")


def tool_path(name, pins=None):
    return os.path.join(bin_dir(pins), name)


def check(pins):
    stamp = os.path.join(tool_dir(pins), STAMP)
    if not os.path.isfile(stamp):
        return [f"nothing is built in {tool_dir(pins)}"]
    return [f"{name} is missing" for name in (*PROGRAMS, PLANES) if not os.path.isfile(tool_path(name, pins))]


def apply_patch(tree, name, pins):
    path = os.path.join(PATCHES, name)
    if generate.file_sha256(path) != pins["patches"][name]:
        raise hevc_build.BuildError(f"{name} has SHA-256 {generate.file_sha256(path)}; {PINS} pins {pins['patches'][name]}")
    hevc_build.run(["patch", "-p1", "--batch", "--forward", "--quiet"], cwd=tree, stdin=path)


def build_kvazaar(name, pins, cmake):
    """The build writes its program into the source tree, so each program has a tree of its own."""
    depth, traced = PROGRAMS[name]
    pin = pins["kvazaar"]
    tree = hevc_build.unpack(pin, os.path.join(tool_dir(pins), "src", name))
    apply_patch(tree, "0002-monochrome-conformance-window.patch", pins)
    apply_patch(tree, "0003-padding-of-deep-samples.patch", pins)
    if traced:
        apply_patch(tree, "0001-darkraise-trace.patch", pins)
        for source in TRACE_SOURCES:
            shutil.copy2(os.path.join(PATCHES, source), os.path.join(tree, "src", source))
    build = os.path.join(tool_dir(pins), "build", name)
    flags = " ".join(pin["cflags"]).replace("{depth}", str(depth))
    hevc_build.run([cmake, "-S", tree, "-B", build, *pin["options"], f"-DCMAKE_C_FLAGS={flags}"])
    hevc_build.run([cmake, "--build", build, "-j", "4"])
    shutil.copy2(os.path.join(tree, "src", "kvazaar"), tool_path(name, pins))


def build_planes(pins):
    avif = avif_build.load_pins()
    avif_build.build(avif)
    prefix = avif_build.prefix_dir(avif)
    # stb_image.h is the copy libavif keeps beside its own tools.
    include = [f"-I{os.path.join(prefix, 'include')}", f"-I{os.path.join(avif_build.tool_dir(avif), 'include')}"]
    libraries = [avif_build.library_path(name, avif) for name in avif_build.LIBRARIES]
    hevc_build.run(["cc", "-O2", "-Wall", "-o", tool_path(PLANES, pins), os.path.join(HERE, PLANES + ".c"), *include,
                    *libraries, "-lm", "-lpthread", "-ldl"])


def build(pins):
    root = tool_dir(pins)
    os.makedirs(bin_dir(pins), exist_ok=True)
    with open(os.path.join(root, ".lock"), "w") as lock:
        import fcntl  # POSIX only: imported where the build runs so the module loads on Windows

        fcntl.flock(lock, fcntl.LOCK_EX)
        if not check(pins):
            return
        cmake = os.path.join(hevc_build.unpack(hevc_build.load_pins()["cmake"], os.path.join(root, "toolchain", "cmake")),
                             "bin", "cmake")
        for name in PROGRAMS:
            build_kvazaar(name, pins, cmake)
        build_planes(pins)
        with open(os.path.join(root, STAMP), "w", encoding="utf-8") as f:
            json.dump({"key": key(pins)}, f)


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="exit 0 when built and current, 1 otherwise")
    args = parser.parse_args(argv)
    pins = load_pins()
    if args.check:
        problems = check(pins)
        for problem in problems:
            print(problem, file=sys.stderr)
        return 1 if problems else 0
    try:
        build(pins)
    except (hevc_build.BuildError, avif_build.BuildError, generate.GenerateError) as error:
        print(error, file=sys.stderr)
        return 1
    print(bin_dir(pins))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
