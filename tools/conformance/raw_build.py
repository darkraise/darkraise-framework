"""Builds the camera raw references: raw_reference (raw_reference.cpp over LibRaw, zlib and libjpeg-turbo) with LibRaw's
own dcraw_emu, and Adobe's dng_validate (its SDK with the libjpeg and libjxl it carries, without XMP), at the pins of
conformance/raw-dng/source.json, all static, into ${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/raw/<key>. A second call
with the same pins and program does nothing.

    python3 tools/conformance/raw_build.py            build what is missing, print the bin directory
    python3 tools/conformance/raw_build.py --check    exit 0 when everything is built and current, 1 otherwise

Linux x86-64 with gcc, g++, make and Python 3; cmake is metadata_tools.json's pin. The DNG SDK is only run as a test
tool: no code of it is ported or shipped."""

import argparse
import concurrent.futures
import glob
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import generate  # noqa: E402

SOURCE = os.path.join(REPO, "tests", "assets", "verification", "conformance", "raw-dng", "source.json")
TOOLS = ("raw_reference", "dcraw_emu", "dng_validate")
JOBS = 4
TIMEOUT = 1500
# No OpenMP, so that a run is deterministic and a timing is one thread's; no -march, so that the compiler contracts no
# multiply and add into one rounding.
LIBRAW_FLAGS = ("-O3", "-w", "-ffp-contract=off", "-DLIBRAW_NOTHREADS", "-DUSE_ZLIB", "-DUSE_JPEG", "-DUSE_JPEG8")
SDK_FLAGS = ("-O2", "-w", "-std=c++17", "-ffp-contract=off", "-DqLinux=1", "-DqMacOS=0", "-DqWinOS=0", "-DqDNGUseStdInt=1",
             "-DqDNGUseXMP=0", "-DqDNGThreadSafe=0", "-DqDNGValidate=1", "-DqDNGValidateTarget=1", "-DqDNGUseLibJPEG=1",
             "-DUNIX_ENV=1")
# libjxl's Highway and skcms pick their vector code by the CPU, and a lossy picture then differs by one between machines.
# The portable target runs the same everywhere; a static SSE4 one would not, its approximate reciprocals are the maker's.
JXL_FLAGS = ("-O2", "-w", "-std=c++17", "-ffp-contract=off", "-DJXL_INTERNAL_LIBRARY_BUILD", "-DJPEGXL_ENABLE_SKCMS=1",
             "-DJPEGXL_BUNDLE_SKCMS=0", "-DJXL_STATIC_DEFINE", "-DJXL_THREADS_STATIC_DEFINE", "-DHWY_STATIC_DEFINE",
             "-DHWY_COMPILE_ONLY_EMU128", "-DSKCMS_PORTABLE")
# dng_jxl.cpp names the XMP classes whatever qDNGUseXMP says; a DNG's own XMP plays no part in the stages compared.
JXL_WITHOUT_XMP = (
    ("if (includeXMP && metadata->GetXMP ())", "if (false && includeXMP)"),
    ("(metadata->GetXMP ()->Serialize (true));", "((dng_memory_block *) nullptr);"),
    ("dng_xmp xmp (host.Allocator ());", ""),
    ("xmp.Parse (host, data.data (), count);", ""),
)
ZLIB = generate.ZLIB_SOURCES


def load_pins():
    with open(SOURCE, encoding="utf-8") as f:
        source = json.load(f)
    pins = {entry["name"]: entry for entry in source["sources"] if entry["kind"] in ("library", "archive")}
    return {**{name: pins[name] for name in ("LibRaw", "dng-sdk", "zlib", "libjpeg-turbo")},
            "cmake": generate.metadata_pins()["cmake"]}


def tool_dir(pins=None):
    pins = pins or load_pins()
    key = hashlib.sha256(json.dumps({name: pin["sha256"] for name, pin in pins.items()}, sort_keys=True).encode())
    key.update(" ".join(LIBRAW_FLAGS + SDK_FLAGS + JXL_FLAGS).encode())
    with open(os.path.join(HERE, "raw_reference.cpp"), "rb") as f:
        key.update(f.read())
    cache = os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache")
    name = f"LibRaw-{pins['LibRaw']['version']}-dngsdk-{pins['dng-sdk']['version']}-{key.hexdigest()[:12]}"
    return os.path.join(cache, "darkraise-tools", "raw", name)


def run(command, cwd=None):
    result = subprocess.run(command, cwd=cwd, capture_output=True, text=True, timeout=TIMEOUT)
    if result.returncode != 0:
        raise generate.GenerateError(f"{' '.join(command[:4])} ... exit {result.returncode}: {result.stderr[-3000:]}")


def compile_all(sources, out, compiler, flags):
    """Compiles each source to an object in out, JOBS at a time, and returns the objects."""
    os.makedirs(out, exist_ok=True)
    objects = {source: os.path.join(out, os.path.basename(source) + ".o") for source in sources}
    with concurrent.futures.ThreadPoolExecutor(JOBS) as pool:
        list(pool.map(lambda pair: run([*compiler, *flags, "-c", pair[0], "-o", pair[1]]), objects.items()))
    return list(objects.values())


def build_common(paths, work):
    """zlib and libjpeg-turbo for LibRaw: the include flags and the archives."""
    zlib = generate.unpack_library(paths["zlib"], os.path.join(work, "zlib"))
    objects = compile_all([os.path.join(zlib, name) for name in ZLIB], os.path.join(work, "zlib-o"), ["cc"], ["-O2"])
    libz = os.path.join(work, "libz.a")
    run(["ar", "rcs", libz, *objects])
    cmake = os.path.join(generate.unpack_library(paths["cmake"], os.path.join(work, "cmake")), "bin", "cmake")
    jpeg = generate.unpack_library(paths["libjpeg-turbo"], os.path.join(work, "jpeg"))
    build = os.path.join(work, "jpeg-o")
    run([cmake, "-S", jpeg, "-B", build, "-G", "Unix Makefiles", "-DCMAKE_BUILD_TYPE=Release", "-DWITH_SIMD=0",
         "-DENABLE_SHARED=0", "-DWITH_TURBOJPEG=0", "-DWITH_JPEG8=1"])
    run([cmake, "--build", build, "--target", "jpeg-static", "-j", str(JOBS)])
    return cmake, zlib, libz, [f"-I{os.path.join(jpeg, 'src')}", f"-I{build}"], os.path.join(build, "libjpeg.a")


def build_libraw(paths, work, bin_dir, zlib, libz, jpeg_flags, libjpeg):
    tree = generate.unpack_library(paths["LibRaw"], os.path.join(work, "libraw"))
    sources = [path for path in sorted(glob.glob(os.path.join(tree, "src", "**", "*.cpp"), recursive=True))
               if not path.endswith("_ph.cpp")]
    flags = [*LIBRAW_FLAGS, f"-I{tree}", f"-I{zlib}", *jpeg_flags]
    library = os.path.join(work, "libraw.a")
    run(["ar", "rcs", library, *compile_all(sources, os.path.join(work, "libraw-o"), ["g++"], flags)])
    for name, source in (("raw_reference", os.path.join(HERE, "raw_reference.cpp")),
                         ("dcraw_emu", os.path.join(tree, "samples", "dcraw_emu.cpp"))):
        run(["g++", *flags, "-static", "-o", os.path.join(bin_dir, name), source, library, libjpeg, libz, "-lm"])


def build_dng_validate(paths, work, bin_dir, cmake, zlib, libz):
    with zipfile.ZipFile(paths["dng-sdk"]) as archive:
        archive.extractall(os.path.join(work, "sdk"))
    top = os.path.join(work, "sdk", "dng_sdk_1_7_1")
    jxl = os.path.join(top, "libjxl", "libjxl")
    include = [f"-I{os.path.join(top, 'libjxl', 'client_projects', 'include')}", f"-I{os.path.join(jxl, 'lib', 'include')}"]
    third = os.path.join(jxl, "third_party")
    # The project file's own list: the SDK's copy of the tree also holds files of another Brotli version.
    with open(os.path.join(top, "libjxl", "client_projects", "mac", "jxl.xcodeproj", "project.pbxproj"),
              encoding="utf-8") as f:
        listed = set(re.findall(r"([A-Za-z0-9_]+\.cc?) in Sources", f.read()))
    tree = [path for path in glob.glob(os.path.join(jxl, "**", "*.c*"), recursive=True)
            if os.path.basename(path) in listed and not re.search("/(jpegli|extras|contrib)/", path)]
    brotli = [path for path in tree if path.endswith(".c")]
    objects = compile_all(sorted(brotli), os.path.join(work, "brotli-o"), ["cc"],
                          ["-O2", "-w", f"-I{os.path.join(third, 'brotli', 'c', 'include')}"])
    jxl_flags = [*JXL_FLAGS, *include, f"-I{jxl}", f"-I{os.path.join(third, 'brotli', 'c', 'include')}",
                 f"-I{os.path.join(third, 'highway')}", f"-I{os.path.join(third, 'skcms')}"]
    objects += compile_all(sorted(path for path in tree if path.endswith(".cc")), os.path.join(work, "jxl-o"), ["g++"],
                           jxl_flags)
    jpeg = os.path.join(top, "libjpeg")
    unused = {"jmemansi.c", "jmemdos.c", "jmemmac.c", "jmemname.c", "ansi2knr.c", "cjpeg.c", "djpeg.c", "jpegtran.c",
              "rdjpgcom.c", "wrjpgcom.c", "example.c", "ckconfig.c", "cdjpeg.c", "rdbmp.c", "rdcolmap.c", "rdgif.c",
              "rdppm.c", "rdrle.c", "rdswitch.c", "rdtarga.c", "transupp.c", "wrbmp.c", "wrgif.c", "wrppm.c", "wrrle.c",
              "wrtarga.c"}
    objects += compile_all([path for path in sorted(glob.glob(os.path.join(jpeg, "*.c")))
                            if os.path.basename(path) not in unused], os.path.join(work, "sdkjpeg-o"), ["cc"], ["-O2", "-w"])
    jxl_source = os.path.join(top, "dng_sdk", "source", "dng_jxl.cpp")
    with open(jxl_source, encoding="utf-8", newline="") as f:
        text = f.read()
    for old, new in JXL_WITHOUT_XMP:
        if text.count(old) != 1:
            raise generate.GenerateError(f"dng_jxl.cpp holds {text.count(old)} of {old!r}, not one")
        text = text.replace(old, new)
    with open(jxl_source, "w", encoding="utf-8", newline="") as f:
        f.write(text)
    # dng_validate without XMP calls neither the metadata rewriter nor the XMP toolkit's glue.
    sdk = [path for path in sorted(glob.glob(os.path.join(top, "dng_sdk", "source", "*.cpp")))
           if os.path.basename(path) not in ("dng_update_meta.cpp", "dng_xmp_sdk.cpp")]
    objects += compile_all(sdk, os.path.join(work, "sdk-o"), ["g++"], [*SDK_FLAGS, f"-I{jpeg}", f"-I{zlib}", *include])
    run(["g++", "-static", "-o", os.path.join(bin_dir, "dng_validate"), *objects, libz, "-lm", "-lpthread"])


def build(pins):
    target = tool_dir(pins)
    if all(os.path.isfile(os.path.join(target, "bin", name)) for name in TOOLS):
        return target
    paths = {name: generate.fetch(pin) for name, pin in pins.items()}
    work = target + ".work"
    shutil.rmtree(work, ignore_errors=True)
    bin_dir = os.path.join(work, "bin")
    os.makedirs(bin_dir)
    cmake, zlib, libz, jpeg_flags, libjpeg = build_common(paths, work)
    build_libraw(paths, work, bin_dir, zlib, libz, jpeg_flags, libjpeg)
    build_dng_validate(paths, work, bin_dir, cmake, zlib, libz)
    os.makedirs(target, exist_ok=True)
    shutil.rmtree(os.path.join(target, "bin"), ignore_errors=True)
    os.replace(bin_dir, os.path.join(target, "bin"))
    shutil.rmtree(work)
    return target


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    pins = load_pins()
    if args.check:
        return 0 if all(os.path.isfile(os.path.join(tool_dir(pins), "bin", name)) for name in TOOLS) else 1
    print(os.path.join(build(pins), "bin"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
