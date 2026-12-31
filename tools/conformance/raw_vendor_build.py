"""Builds the vendor raw reference: raw_vendor_reference (raw_vendor_reference.cpp over LibRaw with its X3F reader, and
the VC-5 decoder of GoPro's gpr, since LibRaw reads no GPR), at the pins of conformance/raw-vendor/source.json, static,
into ${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/raw-vendor/<key>. A second call with the same pins and programs does
nothing.

    python3 tools/conformance/raw_vendor_build.py            build what is missing, print the program's path
    python3 tools/conformance/raw_vendor_build.py --check    exit 0 when it is built and current, 1 otherwise

Linux x86-64 with gcc, g++ and Python 3. Without zlib and libjpeg, which no vendor format of the corpora needs."""

import argparse
import glob
import hashlib
import json
import os
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import generate  # noqa: E402
import raw_build  # noqa: E402

SOURCE = os.path.join(REPO, "tests", "assets", "verification", "conformance", "raw-vendor", "source.json")
TOOL = "raw_vendor_reference"
LIBRARIES = ("LibRaw", "gpr")
# As raw_build.py: one thread, and no multiply and add contracted into one rounding.
FLAGS = ("-O3", "-w", "-ffp-contract=off", "-DLIBRAW_NOTHREADS", "-DUSE_X3FTOOLS")
PROGRAMS = ("raw_vendor_reference.cpp", "raw_reference.cpp")


def load_pins():
    with open(SOURCE, encoding="utf-8") as f:
        return {entry["name"]: entry for entry in json.load(f)["sources"]}


def tool_dir(pins):
    key = hashlib.sha256(json.dumps([pins[name]["sha256"] for name in LIBRARIES]).encode())
    key.update(" ".join(FLAGS).encode())
    for name in PROGRAMS:
        with open(os.path.join(HERE, name), "rb") as f:
            key.update(f.read())
    cache = os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache")
    return os.path.join(cache, "darkraise-tools", "raw-vendor", f"LibRaw-{pins['LibRaw']['version']}-{key.hexdigest()[:12]}")


def tool(pins=None):
    return os.path.join(tool_dir(pins or load_pins()), TOOL)


def compile_tool(pins, target, work):
    tree = generate.unpack_library(generate.fetch(pins["LibRaw"]), os.path.join(work, "libraw"))
    sources = [path for path in sorted(glob.glob(os.path.join(tree, "src", "**", "*.cpp"), recursive=True))
               if not path.endswith("_ph.cpp")]
    objects = raw_build.compile_all(sources, os.path.join(work, "libraw-o"), ["g++"], [*FLAGS, f"-I{tree}"])
    lib = os.path.join(generate.unpack_library(generate.fetch(pins["gpr"]), os.path.join(work, "gpr")), "source", "lib")
    include = [f"-I{os.path.join(lib, *path)}" for path in (("common", "public"), ("common", "private"), ("vc5_common",),
                                                            ("vc5_decoder",))]
    vc5 = [path for folder in (("common", "private"), ("vc5_common",), ("vc5_decoder",))
           for path in sorted(glob.glob(os.path.join(lib, *folder, "*.c")))]
    # Folders of gpr hold files of the same name, as wavelet.c.
    for index, path in enumerate(vc5):
        objects += raw_build.compile_all([path], os.path.join(work, f"gpr-o{index}"), ["cc"],
                                         ["-O2", "-w", "-ffp-contract=off", "-DGPR_READING=1", *include])
    os.makedirs(os.path.dirname(target), exist_ok=True)
    built = os.path.join(work, TOOL)
    raw_build.run(["g++", *FLAGS, "-DGPR_READING=1", f"-I{tree}", *include, "-static", "-o", built,
                   os.path.join(HERE, "raw_vendor_reference.cpp"), *objects, "-lm"])
    os.replace(built, target)


def build(pins):
    target = tool(pins)
    if os.path.isfile(target):
        return target
    os.makedirs(os.path.dirname(os.path.dirname(target)), exist_ok=True)
    # A folder of this process alone: two may build at once.
    with tempfile.TemporaryDirectory(prefix="build-", dir=os.path.dirname(os.path.dirname(target))) as work:
        compile_tool(pins, target, work)
    return target


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    pins = load_pins()
    if args.check:
        return 0 if os.path.isfile(tool(pins)) else 1
    print(build(pins))
    return 0


if __name__ == "__main__":
    sys.exit(main())
