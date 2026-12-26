"""Builds the JPEG XL encoder's reference: libjxl 0.11.2 from source with the stage dumps of jxl_encode_patches, static,
for a fixed AVX2 target without fused multiply-add, and jxl_trace, the program that drives it, at the pins of
jxl_encode_tools.json. Its results are the same on every machine: 0002-exact-reciprocal.patch divides where Highway takes
the processor's approximation, jxl_trace.cc brings the single precision functions in which versions of the C library
differ, and the build fails when the program still holds either. The released cjxl, djxl, cjpegli, jxlinfo and
ssimulacra2 of the same version go beside it. All into
${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/jxl-encode/0.11.2-<key>/bin; a second call with the same pins, patches and
program does nothing.

    python3 tools/conformance/jxl_encode_build.py            build what is missing, print the bin directory
    python3 tools/conformance/jxl_encode_build.py --check    exit 0 when everything is built and current, 1 otherwise

Linux x86-64 with AVX2, a C++ compiler with binutils, make, patch and Python 3. DARKRAISE_BUILD_JOBS sets the
compile jobs (4)."""

import argparse
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import generate  # noqa: E402

PINS = os.path.join(HERE, "jxl_encode_tools.json")
DRIVER = os.path.join(HERE, "jxl_trace.cc")
RELEASED = ("cjxl", "djxl", "cjpegli", "jxlinfo", "ssimulacra2")
LIBRARIES = ("lib/libjxl.a", "lib/libjxl_cms.a", "third_party/highway/libhwy.a", "third_party/brotli/libbrotlienc.a",
             "third_party/brotli/libbrotlidec.a", "third_party/brotli/libbrotlicommon.a")
BUILD_TIMEOUT_SECONDS = 3600
# Results that the processor's maker or the C library's version chooses.
APPROXIMATE = re.compile(r"\tv?(?:rcp|rsqrt)[ps]s\b")
SINGLE_PRECISION = re.compile(r"\b(?:a?(?:cos|sin|tan)h?|atan2|sincos|exp(?:2|10|m1)?|log(?:2|10|1p)?|pow|cbrt|hypot|erfc?|"
                              r"[lt]gamma)f(?:@|$)", re.MULTILINE)


class BuildError(Exception):
    pass


def load_pins():
    with open(PINS, encoding="utf-8") as f:
        return json.load(f)


def key(pins):
    digest = hashlib.sha256(json.dumps(pins, sort_keys=True).encode())
    digest.update(generate.file_sha256(DRIVER).encode())
    return digest.hexdigest()[:12]


def tool_dir(pins):
    cache = os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache")
    return os.path.join(cache, "darkraise-tools", "jxl-encode", f"{pins['libjxl']['version']}-{key(pins)}")


def bin_dir(pins):
    return os.path.join(tool_dir(pins), "bin")


def run(command, cwd=None, stdin=None):
    """The output of a command that must succeed."""
    with open(stdin or os.devnull, "rb") as feed:
        result = subprocess.run(command, cwd=cwd, stdin=feed, capture_output=True, text=True,
                                timeout=BUILD_TIMEOUT_SECONDS)
    if result.returncode != 0:
        tail = "\n".join((result.stdout + result.stderr).strip().splitlines()[-40:])
        raise BuildError(f"{' '.join(command)} exited {result.returncode}:\n{tail}")
    return result.stdout


def unpack(pin, target):
    staging = target + ".unpack"
    os.makedirs(os.path.dirname(target), exist_ok=True)
    top = generate.unpack_library(generate.fetch(pin), staging)
    if os.path.isdir(target):
        shutil.rmtree(target)
    os.replace(top, target)
    shutil.rmtree(staging, ignore_errors=True)
    return target


def unpack_source(pins, target):
    """libjxl's source as released, with the libraries it is built with, in the folder target."""
    unpack(pins["libjxl"]["source"], target)
    for pin in pins["thirdParty"]:
        unpack(pin, os.path.join(target, "third_party", pin["name"]))
    return target


def machine_dependent(assembly, imports):
    """What of a program's disassembly and imported symbols gives other bits on another machine, each once."""
    return sorted({found.strip().rstrip("@") for found in APPROXIMATE.findall(assembly) + SINGLE_PRECISION.findall(imports)})


def build(pins):
    root = tool_dir(pins)
    work = os.path.join(root, "work")
    shutil.rmtree(work, ignore_errors=True)
    staged = os.path.join(root, "bin.partial")
    shutil.rmtree(staged, ignore_errors=True)
    os.makedirs(staged)
    with zipfile.ZipFile(generate.fetch(pins["libjxl"]["release"])) as archive:
        inner = io.BytesIO(archive.read("release_file.tar.gz"))
    with tarfile.open(fileobj=inner) as tar:
        for member in tar.getmembers():
            name = os.path.basename(member.name)
            if member.isfile() and name in RELEASED:
                path = os.path.join(staged, name)
                with open(path, "wb") as f:
                    shutil.copyfileobj(tar.extractfile(member), f)
                os.chmod(path, 0o755)

    source = unpack_source(pins, os.path.join(work, "libjxl"))
    for patch in pins["patches"]:
        path = os.path.join(REPO, patch["file"])
        if generate.file_sha256(path) != patch["sha256"]:
            raise BuildError(f"{patch['file']} has SHA-256 {generate.file_sha256(path)}, not the pinned one")
        run(["patch", "-p1", "--batch", "--forward", "--quiet"], cwd=source, stdin=path)
    cmake = os.path.join(unpack(pins["cmake"], os.path.join(work, "cmake")), "bin", "cmake")
    tree = os.path.join(work, "build")
    c_flags = " ".join(flag for flag in pins["flags"].split() if not flag.startswith("-DHWY"))
    run([cmake, "-S", source, "-B", tree, "-G", "Unix Makefiles", "-DCMAKE_BUILD_TYPE=Release",
         f"-DCMAKE_CXX_FLAGS={pins['flags']}", f"-DCMAKE_C_FLAGS={c_flags}", *pins["options"]])
    jobs = os.environ.get("DARKRAISE_BUILD_JOBS", "4")
    run([cmake, "--build", tree, "--target", "jxl", "-j", jobs])
    program = os.path.join(staged, "jxl_trace")
    run(["c++", "-O2", "-std=c++17", "-Wall", "-DJXL_STATIC_DEFINE", "-o", program, DRIVER,
         f"-I{source}/lib/include", f"-I{tree}/lib/include", *(os.path.join(tree, name) for name in LIBRARIES),
         "-static-libstdc++", "-static-libgcc", "-lpthread"])
    dependent = machine_dependent(run(["objdump", "-d", "--no-show-raw-insn", program]),
                                  run(["nm", "-D", "--undefined-only", program]))
    if dependent:
        raise BuildError(f"jxl_trace holds {', '.join(dependent)}, whose results depend on the machine")
    shutil.rmtree(bin_dir(pins), ignore_errors=True)
    os.replace(staged, bin_dir(pins))
    shutil.rmtree(work)


def missing(pins):
    return [name for name in (*RELEASED, "jxl_trace") if not os.path.isfile(os.path.join(bin_dir(pins), name))]


def ensure(pins=None):
    """Builds what is missing and returns the bin directory."""
    import fcntl  # POSIX only: imported where the build runs so the module loads on Windows

    pins = pins or load_pins()
    os.makedirs(tool_dir(pins), exist_ok=True)
    with open(os.path.join(tool_dir(pins), ".lock"), "w") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if missing(pins):
            build(pins)
    return bin_dir(pins)


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="exit 0 when built and current, 1 otherwise")
    args = parser.parse_args(argv)
    pins = load_pins()
    if args.check:
        for name in missing(pins):
            print(f"{name} is not built in {bin_dir(pins)}", file=sys.stderr)
        return 1 if missing(pins) else 0
    try:
        print(ensure(pins))
    except (BuildError, generate.GenerateError, subprocess.TimeoutExpired) as error:
        print(f"jxl_encode_build: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
