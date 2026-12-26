"""Builds the AVIF references from the pins of avif_tools.json: libaom and dav1d (their C paths, static), libavif
against both, two more builds of the same libaom (libaom-screen without the screen-content edit, libaom-inspect with
CONFIG_INSPECTION and its inspect example), and the C programs that link them (avif_reference, av1_vectors,
avif_decode_encode), into
${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/avif/<versions>. The source and build trees stay there, so a later harness
can compile against libaom's own sources. A second call with the same pins and programs does nothing.

    python3 tools/conformance/avif_build.py            build what is missing, print avif_reference's path
    python3 tools/conformance/avif_build.py --check    exit 0 when everything is built and current, 1 otherwise

Linux and macOS with a C compiler, make, Perl (libaom's build) and Python 3; the cmake, meson and ninja the build
uses are pinned too."""

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import generate  # noqa: E402

PINS = os.path.join(HERE, "avif_tools.json")
BUILD_TIMEOUT_SECONDS = 3600
STAMP = "libraries.json"
LIBRARIES = ("libavif.a", "libaom.a", "libdav1d.a")
# The other libaom builds: each a fresh tree of the pinned archive with its own build key and edits, built and not
# installed.
VARIANTS = ("libaom-screen", "libaom-inspect")
# Each program: its source, the libraries it links (installed names, or a variant's name for its libaom.a), and whether
# it compiles against libaom's own source and build trees (internal headers, config/aom_config.h, the RTCD headers).
TOOLS = {
    "avif_reference": {"source": "avif_reference.c", "libraries": LIBRARIES, "internals": False,
                       "libaom_sources": ("common/md5_utils.c",)},
    "av1_vectors": {"source": "av1_vectors.c", "libraries": LIBRARIES, "internals": True},
    "avif_decode_encode": {"source": "avif_decode_encode.c",
                           "libraries": ("libavif.a", "libaom-screen", "libdav1d.a"), "internals": False},
}


class BuildError(Exception):
    pass


def load_pins():
    with open(PINS, encoding="utf-8") as f:
        return json.load(f)


def library_key(pins):
    keyed = {name: pins[name] for name in ("libavif", "libaom", "dav1d", "cmake", "meson", "ninja", "build", "edits")}
    return hashlib.sha256(json.dumps(keyed, sort_keys=True).encode()).hexdigest()[:12]


def tool_dir(pins=None):
    pins = pins or load_pins()
    cache = os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache")
    versions = (f"libavif-{pins['libavif']['version']}-aom-{pins['libaom']['version']}"
                f"-dav1d-{pins['dav1d']['version']}-{library_key(pins)}")
    return os.path.join(cache, "darkraise-tools", "avif", versions)


def prefix_dir(pins=None):
    return os.path.join(tool_dir(pins), "prefix")


def source_dir(name, pins=None):
    """The unpacked source tree of libavif, libaom or dav1d."""
    return os.path.join(tool_dir(pins), "src", name)


def build_dir(name, pins=None):
    return os.path.join(tool_dir(pins), "build", name)


def tool_path(name, pins=None):
    return os.path.join(tool_dir(pins), "bin", name)


def reference_path(pins=None):
    return tool_path("avif_reference", pins)


def inspect_path(pins=None):
    """libaom-inspect's examples/inspect, which prints each decoded frame's mode info and tool counts as JSON."""
    return os.path.join(build_dir("libaom-inspect", pins), "examples", "inspect")


def library_path(name, pins=None):
    if name in VARIANTS:
        return os.path.join(build_dir(name, pins), "libaom.a")
    return os.path.join(prefix_dir(pins), "lib", name)


def libavif_ext_tags(pins=None):
    """{"libaom": version, "dav1d": version} as libavif's ext/aom.cmd and ext/dav1d.cmd clone them, read from the
    pinned libavif archive in the download cache or from its unpacked tree; None when neither is present."""
    pins = pins or load_pins()
    scripts = {}
    tree = source_dir("libavif", pins)
    if os.path.isdir(tree):
        for name in ("aom", "dav1d"):
            with open(os.path.join(tree, "ext", f"{name}.cmd"), encoding="utf-8") as f:
                scripts[name] = f.read()
    else:
        cache = os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")
        archive = os.path.join(cache, f"{pins['libavif']['sha256']}.tar.gz")
        if not os.path.isfile(archive) or generate.file_sha256(archive) != pins["libavif"]["sha256"]:
            return None
        with tarfile.open(archive) as tar:
            for member in tar.getmembers():
                parts = member.name.split("/")
                if len(parts) == 3 and parts[1] == "ext" and parts[2] in ("aom.cmd", "dav1d.cmd"):
                    scripts[parts[2][:-4]] = tar.extractfile(member).read().decode("utf-8")
    tags = {}
    for name, key in (("aom", "libaom"), ("dav1d", "dav1d")):
        match = re.search(r"^git clone -b (\S+) ", scripts.get(name, ""), re.MULTILINE)
        if match is None:
            raise BuildError(f"libavif's ext/{name}.cmd clones no tagged release")
        tags[key] = match.group(1).removeprefix("v")
    return tags


def run(command, cwd=None, env=None):
    result = subprocess.run(command, cwd=cwd, env=env, capture_output=True, text=True, timeout=BUILD_TIMEOUT_SECONDS)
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


def apply_edits(tree, edits):
    """Applies each edit (insert after the text it finds, or before it when "place" is "before") and refuses a find text
    that does not occur exactly once."""
    for edit in edits:
        path = os.path.join(tree, edit["file"])
        with open(path, encoding="utf-8") as f:
            text = f.read()
        if text.count(edit["find"]) != 1:
            raise BuildError(f"{edit['file']}: the edit's find text occurs {text.count(edit['find'])} times, not once")
        with open(path, "w", encoding="utf-8") as f:
            before = edit.get("place") == "before"
            f.write(text.replace(edit["find"], edit["insert"] + edit["find"] if before else edit["find"] + edit["insert"]))


def libraries_built(pins):
    stamp = os.path.join(tool_dir(pins), STAMP)
    if not os.path.isfile(stamp):
        return False
    with open(stamp, encoding="utf-8") as f:
        if json.load(f).get("key") != library_key(pins):
            return False
    built = [library_path(name, pins) for name in (*LIBRARIES, *VARIANTS)] + [inspect_path(pins)]
    return all(os.path.isfile(path) for path in built)


def build_libraries(pins):
    root = tool_dir(pins)
    for name in ("src", "build", "prefix", "toolchain", STAMP):
        path = os.path.join(root, name)
        if os.path.isdir(path):
            shutil.rmtree(path)
        elif os.path.exists(path):
            os.remove(path)
    toolchain = os.path.join(root, "toolchain")
    prefix = prefix_dir(pins)
    os.makedirs(os.path.join(toolchain, "bin"))

    cmake = os.path.join(unpack(pins["cmake"], os.path.join(toolchain, "cmake")), "bin", "cmake")
    meson = [sys.executable, os.path.join(unpack(pins["meson"], os.path.join(toolchain, "meson")), "meson.py")]
    with zipfile.ZipFile(generate.fetch(pins["ninja"])) as archive, archive.open("ninja") as src:
        ninja = os.path.join(toolchain, "bin", "ninja")
        with open(ninja, "wb") as dst:
            shutil.copyfileobj(src, dst)
    os.chmod(ninja, 0o755)
    env = dict(os.environ, PATH=os.path.join(toolchain, "bin") + os.pathsep + os.environ.get("PATH", ""))
    jobs = str(min(os.cpu_count() or 2, 8))
    common = ["-G", "Unix Makefiles", "-DCMAKE_BUILD_TYPE=Release", f"-DCMAKE_INSTALL_PREFIX={prefix}",
              f"-DCMAKE_PREFIX_PATH={prefix}", "-DCMAKE_INSTALL_LIBDIR=lib", "-DBUILD_SHARED_LIBS=OFF",
              "-DCMAKE_POSITION_INDEPENDENT_CODE=ON"]

    aom = unpack(pins["libaom"], source_dir("libaom", pins))
    apply_edits(aom, pins["edits"].get("libaom", []))
    run([cmake, "-S", aom, "-B", build_dir("libaom", pins), *common, *pins["build"]["libaom"]], env=env)
    run([cmake, "--build", build_dir("libaom", pins), "-j", jobs], env=env)
    run([cmake, "--install", build_dir("libaom", pins)], env=env)
    for variant in VARIANTS:
        tree = unpack(pins["libaom"], source_dir(variant, pins))
        apply_edits(tree, pins["edits"].get(variant, []))
        run([cmake, "-S", tree, "-B", build_dir(variant, pins), *common, *pins["build"][variant]], env=env)
        run([cmake, "--build", build_dir(variant, pins), "-j", jobs], env=env)

    dav1d = unpack(pins["dav1d"], source_dir("dav1d", pins))
    run([*meson, "setup", build_dir("dav1d", pins), dav1d, f"--prefix={prefix}", "--libdir=lib",
         "--default-library=static", "--buildtype=release", *pins["build"]["dav1d"]], env=env)
    run([*meson, "compile", "-C", build_dir("dav1d", pins)], env=env)
    run([*meson, "install", "-C", build_dir("dav1d", pins)], env=env)

    avif = unpack(pins["libavif"], source_dir("libavif", pins))
    apply_edits(avif, pins["edits"].get("libavif", []))
    run([cmake, "-S", avif, "-B", build_dir("libavif", pins), *common, "-DAVIF_CODEC_AOM=SYSTEM",
         "-DAVIF_CODEC_DAV1D=SYSTEM", "-DAVIF_LIBYUV=OFF", "-DAVIF_LIBSHARPYUV=OFF", "-DAVIF_ZLIBPNG=OFF",
         "-DAVIF_JPEG=OFF", "-DAVIF_LIBXML2=OFF", "-DAVIF_BUILD_APPS=OFF", "-DAVIF_BUILD_TESTS=OFF"], env=env)
    run([cmake, "--build", build_dir("libavif", pins), "-j", jobs], env=env)
    run([cmake, "--install", build_dir("libavif", pins)], env=env)

    missing = [path for path in [library_path(name, pins) for name in (*LIBRARIES, *VARIANTS)] + [inspect_path(pins)]
               if not os.path.isfile(path)]
    if missing:
        raise BuildError(f"the build made no {', '.join(missing)}")
    with open(os.path.join(root, STAMP), "w", encoding="utf-8") as f:
        json.dump({"key": library_key(pins)}, f)


def tool_key(name, pins):
    digest = hashlib.sha256(generate.file_sha256(os.path.join(HERE, TOOLS[name]["source"])).encode())
    digest.update(pins["stb_image"]["sha256"].encode())
    digest.update(generate.file_sha256(__file__).encode())
    return digest.hexdigest()


def tool_current(name, pins):
    path = tool_path(name, pins)
    stamp = path + ".key"
    if not os.path.isfile(path) or not os.path.isfile(stamp):
        return False
    with open(stamp, encoding="utf-8") as f:
        return f.read().strip() == tool_key(name, pins)


def build_tool(name, pins):
    root = tool_dir(pins)
    include = os.path.join(root, "include")
    os.makedirs(include, exist_ok=True)
    shutil.copyfile(generate.fetch(pins["stb_image"]), os.path.join(include, "stb_image.h"))
    os.makedirs(os.path.join(root, "bin"), exist_ok=True)
    path = tool_path(name, pins)
    spec = TOOLS[name]
    compile_program(os.path.join(HERE, spec["source"]), path + ".partial", spec["libraries"], spec["internals"], pins,
                    spec.get("libaom_sources", ()))
    os.replace(path + ".partial", path)
    with open(path + ".key", "w", encoding="utf-8") as f:
        f.write(tool_key(name, pins) + "\n")


def compile_program(source, output, libraries, internals, pins, libaom_sources=()):
    """Compiles one C program against the built references (and libaom's own trees when internals is true), with any
    of libaom's own source files it names (its public-domain MD5, for one) compiled in."""
    include = os.path.join(tool_dir(pins), "include")
    # libaom's Release flags: its structs hold fields under #ifndef NDEBUG, so a program reading them compiles alike.
    flags = [f"-I{source_dir('libaom', pins)}", f"-I{build_dir('libaom', pins)}", "-DNDEBUG",
             "-D_LARGEFILE_SOURCE", "-D_FILE_OFFSET_BITS=64"] if internals else []
    if libaom_sources and not internals:
        flags = [f"-I{source_dir('libaom', pins)}"]
    extra = [os.path.join(source_dir("libaom", pins), name) for name in libaom_sources]
    run(["cc", "-O2", "-std=gnu11", "-Wall", "-o", output, source, *extra,
         f"-I{os.path.join(prefix_dir(pins), 'include')}", f"-I{include}", *flags,
         *(library_path(library, pins) for library in libraries), "-lm", "-lpthread", "-ldl"])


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
            print(reference_path(pins))
        return 1 if problems else 0
    try:
        build(pins)
    except (BuildError, generate.GenerateError, subprocess.TimeoutExpired) as error:
        print(f"avif_build: {error}", file=sys.stderr)
        return 1
    print(reference_path(pins))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
