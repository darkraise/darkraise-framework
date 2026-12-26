"""Builds the HEVC and HEIC references: HM at the tag conformance/hevc/source.json pins, with its pinned patches
(tools/conformance/hevc_hm_patches), libde265 with its dec265 sample program, and x265 and libheif with heif-enc,
heif-dec and heif-info, at metadata_tools.json's pins, all static, then the programs that link them (hevc_vectors
against HM's libraries), into ${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/hevc/<versions>. The source and build trees
stay there. A second call with the same pins, patches and programs does nothing.

    python3 tools/conformance/hevc_build.py            build what is missing, print the bin directory
    python3 tools/conformance/hevc_build.py --check    exit 0 when everything is built and current, 1 otherwise

Linux with a C and C++ compiler, make, patch and Python 3; the cmake the build uses is metadata_tools.json's."""

import argparse
import glob
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, HERE)

import generate  # noqa: E402

SOURCE = os.path.join(REPO, "tests", "assets", "verification", "conformance", "hevc", "source.json")
BUILD_TIMEOUT_SECONDS = 3600
STAMP = "libraries.json"
HM_TOOLS = ("TAppEncoder", "TAppDecoder")
HM_LIBRARIES = ("libTLibDecoder.a", "libTLibEncoder.a", "libTLibCommon.a", "libUtilities.a")
HEIF_TOOLS = ("heif-enc", "heif-dec", "heif-info")
# Each program: its source, its language, and the libraries it links (HM's static libraries, or libheif's).
TOOLS = {
    "hevc_vectors": {"source": "hevc_vectors.cpp", "links": "hm"},
    "heic_reference": {"source": "heic_reference.c", "links": "heif"},
}


class BuildError(Exception):
    pass


def load_pins():
    with open(SOURCE, encoding="utf-8") as f:
        source = json.load(f)
    metadata = generate.metadata_pins()
    return {"hm": source["hm"], "patches": source["patches"], "libheif": metadata["libheif"],
            "cmake": metadata["cmake"]}


def library_key(pins):
    return hashlib.sha256(json.dumps(pins, sort_keys=True).encode()).hexdigest()[:12]


def tool_dir(pins=None):
    pins = pins or load_pins()
    cache = os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache")
    de265 = next(entry for entry in pins["libheif"]["sources"] if entry["name"] == "libde265")
    version = re.search(r"/v(\d+(?:\.\d+)*)/", de265["url"]).group(1)
    versions = f"{pins['hm']['version']}-libheif-{pins['libheif']['version']}-de265-{version}-{library_key(pins)}"
    return os.path.join(cache, "darkraise-tools", "hevc", versions)


def prefix_dir(pins=None):
    return os.path.join(tool_dir(pins), "prefix")


def source_dir(name, pins=None):
    return os.path.join(tool_dir(pins), "src", name)


def build_dir(name, pins=None):
    return os.path.join(tool_dir(pins), "build", name)


def bin_dir(pins=None):
    return os.path.join(tool_dir(pins), "bin")


def tool_path(name, pins=None):
    return os.path.join(bin_dir(pins), name)


def hm_output_dir(kind, pins=None):
    """HM writes its static libraries (kind "lib") and programs ("bin") under its source tree,
    <kind>/umake/<compiler>/<arch>/release."""
    found = glob.glob(os.path.join(source_dir("HM", pins), kind, "umake", "*", "*", "release"))
    if len(found) != 1:
        raise BuildError(f"HM's {kind} directory: {len(found)} candidates under {source_dir('HM', pins)}/{kind}/umake")
    return found[0]


def run(command, cwd=None, env=None, stdin=None):
    with open(stdin, "rb") if stdin else open(os.devnull, "rb") as feed:
        result = subprocess.run(command, cwd=cwd, env=env, stdin=feed, capture_output=True, text=True,
                                timeout=BUILD_TIMEOUT_SECONDS)
    if result.returncode != 0:
        tail = "\n".join((result.stdout + result.stderr).strip().splitlines()[-40:])
        raise BuildError(f"{' '.join(command)} exited {result.returncode}:\n{tail}")
    return result


def unpack(pin, target):
    """Unpacks a pinned archive into target (replacing it) and returns target."""
    if os.path.isdir(target):
        shutil.rmtree(target)
    staging = target + ".unpack"
    if os.path.isdir(staging):
        shutil.rmtree(staging)
    top = generate.unpack_library(generate.fetch(pin), staging)
    os.replace(top, target)
    shutil.rmtree(staging)
    return target


def apply_patches(tree, patches):
    """Applies each pinned patch in order after checking its SHA-256; a patch that does not apply cleanly fails."""
    for patch in patches:
        path = os.path.join(REPO, patch["file"])
        if generate.file_sha256(path) != patch["sha256"]:
            raise BuildError(f"{patch['file']} has SHA-256 {generate.file_sha256(path)}; source.json pins "
                             f"{patch['sha256']}")
        run(["patch", "-p1", "--batch", "--forward", "--quiet"], cwd=tree, stdin=path)


def libraries_built(pins):
    stamp = os.path.join(tool_dir(pins), STAMP)
    if not os.path.isfile(stamp):
        return False
    with open(stamp, encoding="utf-8") as f:
        if json.load(f).get("key") != library_key(pins):
            return False
    built = [tool_path(name, pins) for name in (*HM_TOOLS, "dec265", *HEIF_TOOLS)]
    return all(os.path.isfile(path) for path in built)


def build_libraries(pins):
    root = tool_dir(pins)
    for name in ("src", "build", "prefix", "toolchain", "bin", STAMP):
        path = os.path.join(root, name)
        if os.path.isdir(path):
            shutil.rmtree(path)
        elif os.path.exists(path):
            os.remove(path)
    os.makedirs(bin_dir(pins))
    cmake = os.path.join(unpack(pins["cmake"], os.path.join(root, "toolchain", "cmake")), "bin", "cmake")
    jobs = str(min(os.cpu_count() or 2, 8))
    prefix = prefix_dir(pins)

    hm = unpack(pins["hm"], source_dir("HM", pins))
    apply_patches(hm, pins["patches"])
    run([cmake, "-S", hm, "-B", build_dir("HM", pins), "-G", "Unix Makefiles", "-DCMAKE_BUILD_TYPE=Release",
         f"-DCMAKE_CXX_FLAGS={' '.join(pins['hm']['cxxflags'])}"])
    run([cmake, "--build", build_dir("HM", pins), "-j", jobs, "--target", *HM_TOOLS])
    for tool in HM_TOOLS:
        shutil.copy2(os.path.join(hm_output_dir("bin", pins), tool), tool_path(tool, pins))
    missing = [name for name in HM_LIBRARIES if not os.path.isfile(os.path.join(hm_output_dir("lib", pins), name))]
    if missing:
        raise BuildError(f"the HM build made no {', '.join(missing)}")

    common = ["-G", "Unix Makefiles", "-DCMAKE_BUILD_TYPE=Release", f"-DCMAKE_INSTALL_PREFIX={prefix}",
              f"-DCMAKE_PREFIX_PATH={prefix}", "-DCMAKE_INSTALL_LIBDIR=lib", "-DBUILD_SHARED_LIBS=OFF",
              "-DCMAKE_POSITION_INDEPENDENT_CODE=ON"]
    sources = {entry["name"]: entry for entry in pins["libheif"]["sources"]}
    steps = (
        ("libde265", "", ["-DENABLE_SDL=OFF", "-DENABLE_SIMD=OFF", "-DENABLE_DECODER=ON", "-DENABLE_ENCODER=OFF",
                          "-DCMAKE_EXE_LINKER_FLAGS=-static-libstdc++ -static-libgcc"]),
        ("x265", "source", ["-DENABLE_SHARED=OFF", "-DENABLE_CLI=OFF", "-DENABLE_ASSEMBLY=OFF",
                            "-DENABLE_LIBNUMA=OFF"]),
        ("libheif", "", [
            "-DWITH_EXAMPLES=ON", "-DBUILD_TESTING=OFF", "-DWITH_LIBDE265=ON", "-DWITH_X265=ON",
            "-DWITH_AOM_DECODER=OFF", "-DWITH_AOM_ENCODER=OFF", "-DWITH_DAV1D=OFF", "-DWITH_RAV1E=OFF",
            "-DWITH_SvtEnc=OFF", "-DWITH_KVAZAAR=OFF", "-DWITH_OpenJPEG_DECODER=OFF", "-DWITH_OpenJPEG_ENCODER=OFF",
            "-DWITH_FFMPEG_DECODER=OFF", "-DWITH_JPEG_DECODER=OFF", "-DWITH_JPEG_ENCODER=OFF",
            "-DWITH_OPENJPH_ENCODER=OFF", "-DWITH_GDK_PIXBUF=OFF", "-DWITH_LIBSHARPYUV=OFF",
            "-DENABLE_PLUGIN_LOADING=OFF", "-DWITH_HEADER_COMPRESSION=OFF", "-DCMAKE_DISABLE_FIND_PACKAGE_JPEG=ON",
            "-DCMAKE_DISABLE_FIND_PACKAGE_PNG=ON", "-DCMAKE_DISABLE_FIND_PACKAGE_TIFF=ON", "-DCMAKE_DISABLE_FIND_PACKAGE_Doxygen=ON",
            "-DCMAKE_EXE_LINKER_FLAGS=-static-libstdc++ -static-libgcc"]),
    )
    for name, subdir, options in steps:
        tree = unpack(sources[name], source_dir(name, pins))
        run([cmake, "-S", os.path.join(tree, subdir) if subdir else tree, "-B", build_dir(name, pins), *common,
             *options])
        run([cmake, "--build", build_dir(name, pins), "-j", jobs])
        run([cmake, "--install", build_dir(name, pins)])
    for tool in ("dec265", *HEIF_TOOLS):
        shutil.copy2(os.path.join(prefix, "bin", tool), tool_path(tool, pins))

    with open(os.path.join(root, STAMP), "w", encoding="utf-8") as f:
        json.dump({"key": library_key(pins)}, f)


def tool_key(name):
    digest = hashlib.sha256(generate.file_sha256(os.path.join(HERE, TOOLS[name]["source"])).encode())
    digest.update(generate.file_sha256(__file__).encode())
    return digest.hexdigest()


def tool_current(name, pins):
    path = tool_path(name, pins)
    stamp = path + ".key"
    if not os.path.isfile(path) or not os.path.isfile(stamp):
        return False
    with open(stamp, encoding="utf-8") as f:
        return f.read().strip() == tool_key(name)


def build_tool(name, pins):
    spec = TOOLS[name]
    path = tool_path(name, pins)
    source = os.path.join(HERE, spec["source"])
    if spec["links"] == "hm":
        hm = os.path.join(source_dir("HM", pins), "source", "Lib")
        libraries = [os.path.join(hm_output_dir("lib", pins), library) for library in HM_LIBRARIES]
        # HM's build defines nothing its headers need beyond the compiler's defaults; -msse4.1 matches its flags.
        command = ["c++", "-O2", "-std=c++11", "-msse4.1", "-Wall", "-Wno-sign-compare", "-Wno-class-memaccess", "-o", path + ".partial", source, f"-I{hm}",
                   f"-I{os.path.join(hm, 'TLibCommon')}", *libraries, "-lpthread"]
    else:
        command = ["cc", "-O2", "-std=gnu11", "-Wall", "-o", path + ".partial", source,
                   f"-I{os.path.join(prefix_dir(pins), 'include')}",
                   os.path.join(prefix_dir(pins), "lib", "libheif.a"),
                   os.path.join(prefix_dir(pins), "lib", "libde265.a"),
                   os.path.join(prefix_dir(pins), "lib", "libx265.a"), "-lstdc++", "-lm", "-lpthread", "-ldl"]
    run(command)
    os.replace(path + ".partial", path)
    with open(path + ".key", "w", encoding="utf-8") as f:
        f.write(tool_key(name) + "\n")


def check(pins):
    """The reasons the references are not ready; empty when they are."""
    if not libraries_built(pins):
        return [f"the libraries are not built in {tool_dir(pins)}"]
    return [f"{name} is missing or older than its source" for name in TOOLS if not tool_current(name, pins)]


def build(pins):
    os.makedirs(tool_dir(pins), exist_ok=True)
    with open(os.path.join(tool_dir(pins), ".lock"), "w") as lock:
        import fcntl  # POSIX only: imported where the build runs so the module loads on Windows

        fcntl.flock(lock, fcntl.LOCK_EX)
        if not libraries_built(pins):
            build_libraries(pins)
        for name in TOOLS:
            if not tool_current(name, pins):
                build_tool(name, pins)


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="exit 0 when built and current, 1 otherwise")
    args = parser.parse_args(argv)
    pins = load_pins()
    if args.check:
        problems = check(pins)
        for problem in problems:
            print(problem, file=sys.stderr)
        if not problems:
            print(bin_dir(pins))
        return 1 if problems else 0
    try:
        build(pins)
    except (BuildError, generate.GenerateError, subprocess.TimeoutExpired) as error:
        print(f"hevc_build: {error}", file=sys.stderr)
        return 1
    print(bin_dir(pins))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
