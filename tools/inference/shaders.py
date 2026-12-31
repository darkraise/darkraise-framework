#!/usr/bin/env python3
"""Compiles the shaders of src/Darkraise/Inference/Vulkan/Shaders into one file, shaders.bin, which is committed.

shaders.py build   needs glslangValidator and spirv-tools of the pinned versions
shaders.py check   needs nothing: it compares the sources with the hashes in shaders.bin

Each *.comp becomes one module of its name, or one for each line of the form

    // module product_row_i8: WEIGHT_I8 FLOAT16=1

which names a module and the macros it is compiled with. A *.glsl is only included by others.

shaders.bin is a gzip stream with, in little-endian order: "DRSH"; the number of sources; for each its name and the SHA-256
of its text with \\n as line end; the number of modules; for each its name, the number of its 32-bit words, and the words. A
name is one byte for its length, at most 127, and ASCII. The other numbers have 32 bits.
"""

import argparse
import gzip
import hashlib
import io
import os
import re
import struct
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FOLDER = os.path.join(ROOT, "src", "Darkraise", "Inference", "Vulkan", "Shaders")
OUTPUT = "shaders.bin"
MAGIC = b"DRSH"
TARGET = "vulkan1.3"

# Other versions may write other bytes.
TOOLS = {
    "glslangValidator": r"Glslang Version: \d+:15\.2\.0\b",
    "spirv-val": r"SPIRV-Tools v2025\.1\b",
    "spirv-opt": r"SPIRV-Tools v2025\.1\b",
}

MODULE = re.compile(r"^// module (\w+):(.*)$", re.MULTILINE)
MACRO = re.compile(r"[A-Za-z_]\w*(=\w+)?")


class ShaderError(Exception):
    pass


def read_sources(folder):
    """The text of every shader source by its name."""
    sources = {}
    for name in sorted(os.listdir(folder)):
        if name.endswith((".comp", ".glsl")):
            with open(os.path.join(folder, name), "rb") as file:
                sources[name] = file.read().replace(b"\r\n", b"\n")
    return sources


def hashes_of(sources):
    return {name: hashlib.sha256(text).digest() for name, text in sources.items()}


def modules_of(sources):
    """(module, source, macros) for everything to compile."""
    modules = []
    for name, text in sources.items():
        if not name.endswith(".comp"):
            continue
        lines = MODULE.findall(text.decode("utf-8"))
        for module, macros in lines or [(name.removesuffix(".comp"), "")]:
            for macro in macros.split():
                if not MACRO.fullmatch(macro):
                    raise ShaderError(f"{name}: '{macro}' is no macro")
            modules.append((module, name, macros.split()))
    names = [module for module, _, _ in modules]
    for name in names:
        if names.count(name) > 1:
            raise ShaderError(f"two modules are called {name}")
    return sorted(modules)


def run(command):
    try:
        result = subprocess.run(command, capture_output=True, text=True, timeout=120, check=False)
    except FileNotFoundError as error:
        raise ShaderError(f"{command[0]} is not installed") from error
    except subprocess.TimeoutExpired as error:
        raise ShaderError(f"{command[0]} did not end") from error
    if result.returncode != 0:
        raise ShaderError(f"{' '.join(command)}\n{result.stdout}{result.stderr}".rstrip())
    return result.stdout + result.stderr


def require_tools():
    for tool, version in TOOLS.items():
        found = run([tool, "--version"])
        if not re.search(version, found):
            raise ShaderError(f"{tool} has another version than the pinned one: {' '.join(found.split()[:4])}")


def compile_module(folder, source, macros):
    with tempfile.TemporaryDirectory() as temporary:
        compiled = os.path.join(temporary, "compiled.spv")
        optimized = os.path.join(temporary, "optimized.spv")
        validate = ["spirv-val", "--target-env", TARGET, "--scalar-block-layout"]
        run(
            ["glslangValidator", "-V", "--target-env", TARGET, "-g0", f"-I{folder}"]
            + [f"-D{macro}" for macro in macros]
            + ["-o", compiled, os.path.join(folder, source)]
        )
        run([*validate, compiled])
        run(["spirv-opt", f"--target-env={TARGET}", "-O", "--strip-debug", compiled, "-o", optimized])
        run([*validate, optimized])
        with open(optimized, "rb") as file:
            return file.read()


def name_bytes(name):
    data = name.encode("ascii")
    if len(data) > 127:
        raise ShaderError(f"the name {name} is too long")
    return bytes([len(data)]) + data


def write(hashes, modules):
    out = bytearray(MAGIC)
    out += struct.pack("<I", len(hashes))
    for name, digest in hashes.items():
        out += name_bytes(name) + digest
    out += struct.pack("<I", len(modules))
    for name, words in modules.items():
        out += name_bytes(name) + struct.pack("<I", len(words) // 4) + words
    return gzip.compress(bytes(out), 9, mtime=0)


def read_hashes(data):
    try:
        stream = io.BytesIO(gzip.decompress(data))
        if stream.read(4) != MAGIC:
            raise ShaderError(f"{OUTPUT} is no file of this script")
        (count,) = struct.unpack("<I", stream.read(4))
        hashes = {}
        for _ in range(count):
            name = stream.read(stream.read(1)[0]).decode("ascii")
            hashes[name] = stream.read(32)
        return hashes
    except (OSError, EOFError, struct.error, IndexError, UnicodeDecodeError) as error:
        raise ShaderError(f"{OUTPUT} is damaged: {error}") from error


def build(folder):
    require_tools()
    sources = read_sources(folder)
    modules = {module: compile_module(folder, source, macros) for module, source, macros in modules_of(sources)}
    data = write(hashes_of(sources), modules)
    with open(os.path.join(folder, OUTPUT), "wb") as file:
        file.write(data)
    print(f"{OUTPUT}: {len(modules)} modules, {sum(map(len, modules.values()))} bytes, compressed {len(data)}")


def check(folder):
    path = os.path.join(folder, OUTPUT)
    if not os.path.exists(path):
        raise ShaderError(f"{OUTPUT} is missing; run shaders.py build")
    with open(path, "rb") as file:
        built = read_hashes(file.read())
    now = hashes_of(read_sources(folder))
    different = sorted(name for name in built.keys() | now.keys() if built.get(name) != now.get(name))
    if different:
        raise ShaderError(f"{OUTPUT} was built from other sources, run shaders.py build: {', '.join(different)}")


def main(argv):
    parser = argparse.ArgumentParser(prog="shaders.py")
    parser.add_argument("command", choices=["build", "check"])
    parser.add_argument("--folder", default=FOLDER, help="another folder with sources")
    args = parser.parse_args(argv)
    try:
        {"build": build, "check": check}[args.command](args.folder)
    except ShaderError as error:
        print(f"shaders.py: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
