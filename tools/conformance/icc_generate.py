#!/usr/bin/env python3
"""Generates the colour corpus conformance/icc from its reference, Little CMS built from the pinned release archive.

    icc_generate.py --slice --out <dir>

writes the riskiest-assumption slice into <dir>, which must not exist: one generated CMYK table profile, Little CMS's
sRGB profile, one sample file, the expected samples of the four intents with and without black point compensation,
cases.json and source.json.

The archive is fetched into the conformance cache. Its SHA-256 is recorded in source.json on the first fetch and
checked on every later one; a digest that differs stops the run.
"""
import argparse
import hashlib
import itertools
import json
import os
import random
import shutil
import struct
import sys
import tempfile

from generate import DEFAULT_ROOT, GenerateError, download, file_sha256, run, unpack_library, write_json

HERE = os.path.dirname(os.path.abspath(__file__))
CORPUS = os.path.join(DEFAULT_ROOT, "icc")
LCMS2 = {
    "name": "Little CMS",
    "version": "2.19.1",
    "url": "https://github.com/mm2/Little-CMS/releases/download/lcms2.19.1/lcms2-2.19.1.tar.gz",
    "licence": "MIT",
}
BUILD_TIMEOUT_SECONDS = 900
TOLERANCES = {"precise": {"u16": 32, "f32": 0.0005}, "matrix": {"u8": 1, "u16": 257}, "fast8": {"u8": 2}}
INTENTS = (
    ("perceptual", "Perceptual"),
    ("relative", "RelativeColorimetric"),
    ("saturation", "Saturation"),
    ("absolute", "AbsoluteColorimetric"),
)
SLICE_SOURCE = "cases/profiles/cmyk-lut16.icc"
SLICE_TARGET = "cases/profiles/srgb-lcms.icc"
SLICE_SAMPLES = "cases/samples/cmyk-slice.u16"
SLICE_LEVELS = (0, 32, 64, 96, 128, 160, 192, 224, 255)
SLICE_RANDOM = 4096
SLICE_SEED = 20261208
CREATED_KINDS = ("lab2", "lab4", "xyz")


def check_pin(path, digest):
    """Raises GenerateError naming both digests when the file's SHA-256 is not the pinned one."""
    got = file_sha256(path)
    if got != digest:
        raise GenerateError(f"archive sha256 {got} does not match the pin {digest}")


def load_source():
    """The committed source.json, or a document holding the unpinned archive when the corpus does not exist yet."""
    path = os.path.join(CORPUS, "source.json")
    if os.path.isfile(path):
        with open(path, encoding="utf-8") as f:
            return json.load(f)
    return {"lcms2": dict(LCMS2)}


def cache_root():
    return os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")


def fetch_archive(pin):
    """Returns the cached archive of the pin, fetching it when needed. A pin without a digest gets the fetched
    archive's (the first fetch); a pin with one is checked against it."""
    cache = cache_root()
    os.makedirs(cache, exist_ok=True)
    want = pin.get("sha256")
    if want:
        cached = os.path.join(cache, f"{want}.tar.gz")
        if os.path.isfile(cached) and file_sha256(cached) == want:
            return cached

    partial = os.path.join(cache, f"lcms2-{os.getpid()}.tar.gz.partial")
    download(pin["url"], partial, max_time=600)
    try:
        if want:
            check_pin(partial, want)
        else:
            pin["sha256"] = file_sha256(partial)
    except GenerateError:
        os.remove(partial)
        raise
    cached = os.path.join(cache, f"{pin['sha256']}.tar.gz")
    os.replace(partial, cached)
    return cached


def reference_tool(source):
    """Builds icc_reference against the pinned Little CMS with one direct cc call, into a cache directory keyed by
    the pin and the tool's source; returns the executable's path. Sets the pin's digest on the first fetch."""
    pin = source["lcms2"]
    archive = fetch_archive(pin)
    tool_source = os.path.join(HERE, "icc_reference.c")
    key = hashlib.sha256(f"lcms2\n{pin['sha256']}\n{file_sha256(tool_source)}\n".encode()).hexdigest()[:16]
    target = os.path.join(cache_root(), "build", f"lcms2-{key}")
    tool = os.path.join(target, "icc_reference")
    if os.path.isfile(tool):
        return tool

    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        tree = unpack_library(archive, os.path.join(work, "lcms2"))
        sources = sorted(
            os.path.join(tree, "src", name) for name in os.listdir(os.path.join(tree, "src")) if name.endswith(".c")
        )
        staged = os.path.join(work, "tool")
        os.makedirs(staged)
        # No contraction: a fused multiply-add would make the expected samples depend on the build host.
        run(["cc", "-O2", "-ffp-contract=off", f"-I{os.path.join(tree, 'include')}", "-o",
             os.path.join(staged, "icc_reference"), tool_source, *sources, "-lm"], timeout=BUILD_TIMEOUT_SECONDS)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tool


def describe(tool, profile):
    """The fields icc_reference describe prints for a profile: {key: value}."""
    fields = {}
    for line in run([tool, "describe", profile]).stdout.splitlines():
        key, _, value = line.partition("=")
        fields[key] = value
    return fields


def slice_samples():
    """The slice's CMYK samples: the grid over SLICE_LEVELS, then seeded random quadruples, as 16-bit values that
    are each an 8-bit level times 257, so the same file serves the 8-bit cases."""
    rng = random.Random(SLICE_SEED)
    quadruples = list(itertools.product(SLICE_LEVELS, repeat=4))
    quadruples += [tuple(rng.randrange(256) for _ in range(4)) for _ in range(SLICE_RANDOM)]
    return struct.pack(f"<{len(quadruples) * 4}H", *(level * 257 for quadruple in quadruples for level in quadruple))


def slice_cases():
    cases = []
    for number, (token, intent) in enumerate(INTENTS):
        for bpc in (False, True):
            precise = f"slice-cmyk-lut16-{token}-bpc{int(bpc)}"
            case = {
                "id": precise,
                "source": SLICE_SOURCE,
                "target": SLICE_TARGET,
                "intent": intent,
                "bpc": bpc,
                "sourceFormat": "cmyk16",
                "targetFormat": "rgb16",
                "path": "precise",
                "samples": SLICE_SAMPLES,
                "expected": f"references/{precise}.u16",
            }
            cases.append((number, case))
        fast = dict(cases[-1][1], id=f"{precise}-fast8", sourceFormat="cmyk8", targetFormat="rgb8", path="fast8")
        cases.append((number, fast))
    return cases


def write_slice(out, tool, source):
    """Writes the slice into out, which must not exist."""
    if os.path.lexists(out):
        raise GenerateError(f"{out} exists")
    for sub in ("cases/profiles", "cases/samples", "references"):
        os.makedirs(os.path.join(out, sub))

    def at(relative):
        return os.path.join(out, *relative.split("/"))

    run([tool, "make", "cmyk-lut16", at(SLICE_SOURCE)])
    run([tool, "make", "srgb", at(SLICE_TARGET)])
    with open(at(SLICE_SAMPLES), "wb") as f:
        f.write(slice_samples())

    cases = slice_cases()
    for number, case in cases:
        if case["path"] != "precise":
            continue
        run([tool, "transform", at(case["source"]), at(case["target"]), str(number), str(int(case["bpc"])),
             case["sourceFormat"], case["targetFormat"], at(case["samples"]), at(case["expected"])])

    with tempfile.TemporaryDirectory() as work:
        created = {}
        for kind in CREATED_KINDS:
            profile = os.path.join(work, f"{kind}.icc")
            run([tool, "make", kind, profile])
            created[kind] = describe(tool, profile)["class"]
    described = describe(tool, at(SLICE_SOURCE))
    black = {
        intent: [float(value) for value in described[f"blackPoint.{number}"].split()]
        for number, (_, intent) in enumerate(INTENTS)
    }

    pin = source["lcms2"]
    write_json(at("source.json"), {
        "lcms2": {**LCMS2, "sha256": pin["sha256"], "createdClasses": created},
        "slice": {"profile": SLICE_SOURCE, "blackPoints": black},
    })
    write_json(at("cases.json"), {
        "schemaVersion": 1,
        "tolerances": TOLERANCES,
        "cases": [case for _, case in cases],
        "excluded": [],
    })


def main(argv):
    parser = argparse.ArgumentParser(prog="icc_generate.py")
    parser.add_argument("--slice", action="store_true", required=True)
    parser.add_argument("--out", required=True)
    args = parser.parse_args(argv)
    source = load_source()
    write_slice(args.out, reference_tool(source), source)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except GenerateError as error:
        print(f"icc_generate.py: {error}", file=sys.stderr)
        sys.exit(1)
