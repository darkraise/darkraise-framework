#!/usr/bin/env python3
"""Generates the colour corpus conformance/icc from its reference, Little CMS built from the pinned release archive.

    icc_generate.py --out <dir>
    icc_generate.py --slice --out <dir>

writes the corpus into <dir>, which must not exist: the profiles Little CMS generates, the public profiles of PUBLIC,
the engine's four built-in profiles (copied from the committed corpus, where a test holds them to ToIcc()), the
sample files, the expected samples of every case, the malformed profiles, cases.json and source.json. --slice writes
only the riskiest-assumption slice: one generated CMYK table profile, Little CMS's sRGB profile, one sample file and
the expected samples of the four intents with and without black point compensation.

The archive and the public profiles are fetched into the conformance cache. The archive's SHA-256 is recorded in
source.json on the first fetch and checked on every later one; a digest that differs stops the run.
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
# A fast8 case of a named class of pair is held to its class's bound (spec §6), each the engine's measured worst case
# over the class; fast8_class assigns the class.
FAST8_CLASSES = {"tableTarget": 14, "labSource": 4, "tableSource": 7, "absoluteWhitePoint": 4}
TOLERANCES = {
    "precise": {"u16": 32, "f32": 0.0005}, "matrix": {"u8": 1, "u16": 257}, "fast8": {"u8": 2},
    **{f"fast8:{name}": {"u8": bound} for name, bound in FAST8_CLASSES.items()},
}
# Cases the theory does not compare, each with its reason and a test of its own (IccExcludedCaseTests).
EXCLUDED_REASON = (
    "The matrix path multiplies by the built-in's own matrix while LittleCMS read the written file, whose colourants "
    "are rounded to s15Fixed16, and Adobe RGB's power curve turns the 1e-5 difference in linear light into more than "
    "257 at the two darkest samples."
)
EXCLUDED = tuple(
    f"compact-srgb-v4-to-builtin-adobe-rgb-{token}-bpc{bpc}" for token, _ in (
        ("perceptual", 0), ("relative", 1), ("saturation", 2), ("absolute", 3)) for bpc in (0, 1)
)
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

# Profile file stem -> the kind icc_reference make writes it from.
GENERATED = {
    "cmyk-lut16": "cmyk-lut16", "cmyk-lut8": "cmyk-lut8", "cmyk-lutab": "cmyk-lutab",
    "rgb-lut8": "rgb-lut8", "rgb-lut16": "rgb-lut16", "rgb-lutab": "rgb-lutab",
    "rgb-v2-gamma": "rgb-v2-gamma", "rgb-v2-sampled": "rgb-v2-sampled", "rgb-v2-white": "rgb-v2-white",
    "rgb-v4-para0": "rgb-v4-para0", "rgb-v4-para1": "rgb-v4-para1", "rgb-v4-para2": "rgb-v4-para2",
    "rgb-v4-para3": "rgb-v4-para3", "rgb-v4-para4": "rgb-v4-para4",
    "gray-v2": "gray-v2", "gray-v4": "gray-v4",
    # Little CMS creates these three with the abstract class; the tool saves them as colour-space profiles.
    "lab-v2": "lab-v2", "lab-v4": "lab-v4", "xyz": "xyz-space",
    "srgb-lcms": "srgb",
}
BUILT_INS = ("builtin-srgb", "builtin-adobe-rgb", "builtin-display-p3", "builtin-lab-d50")
ICC_REGISTRY = "https://registry.color.org/rgb-registry/profiles/"
ICC_TERMS = ("ICC profile terms (https://registry.color.org/profile-library/#license): may be copied, distributed, "
             "embedded, made, used, and sold without restriction")
COMPACT = "https://raw.githubusercontent.com/saucecontrol/Compact-ICC-Profiles/bdd84663061bc4ae95ca70decff54f581e27f702/profiles/"
# The public profiles, each unchanged and with a licence that allows redistribution: (stem, set, url, sha256, licence).
PUBLIC = (
    ("icc-srgb2014", "icc", ICC_REGISTRY + "sRGB2014.icc",
     "384b832de3412066743b52a75ee906b6fb9fb8d9e09e936fc2c43223815c6e0a", ICC_TERMS),
    ("icc-srgb-v4-preference", "icc", ICC_REGISTRY + "sRGB_v4_ICC_preference.icc",
     "83174717332326ddc198d9df188a4daec27b8979ba152cebbfc470c793d0bb11",
     "ICC (https://registry.color.org/rgb-registry/srgbprofiles): permission to use, copy and distribute this file for "
     "any purpose is granted without fee, provided that the file is not changed"),
    ("compact-srgb-v2-nano", "compact-icc-profiles", COMPACT + "sRGB-v2-nano.icc",
     "72c1355ac9fa7c7e626e1faa30bd4ef89e57a3d039df249f9ca3f0aed98b3c58", "CC0-1.0"),
    ("compact-srgb-v2-magic", "compact-icc-profiles", COMPACT + "sRGB-v2-magic.icc",
     "af4efe28f6d311799865f325ba39184a2e978b113ca74124d60af7de22b105f4", "CC0-1.0"),
    ("compact-srgb-v4", "compact-icc-profiles", COMPACT + "sRGB-v4.icc",
     "c56e1685d888f5edb92fe07f2750f387f8fe8e91b32ff8fb0b56bfbbb9458353", "CC0-1.0"),
    ("compact-display-p3-v4", "compact-icc-profiles", COMPACT + "DisplayP3-v4.icc",
     "cb51de38e482ee974c0c76b9689e16aad04bad16e226fed2f30c842d15ff3a3d", "CC0-1.0"),
    ("compact-rec2020-v2-micro", "compact-icc-profiles", COMPACT + "Rec2020-v2-micro.icc",
     "5fa064e6456b9b719e445f07038442fac6e9c5153e187f36e1ba4bcf23fb975b", "CC0-1.0"),
    ("compact-adobe-compat-v2", "compact-icc-profiles", COMPACT + "AdobeCompat-v2.icc",
     "60fb2adecacf82132db0b1c09b303316f3bbd9e2823e7ba096d01627d12d57c9", "CC0-1.0"),
    ("compact-sgrey-v4", "compact-icc-profiles", COMPACT + "sGrey-v4.icc",
     "00c0f94e09127520a17dc0e1d9264b5702081d96dbdb1549ee88e3631ce42a9d", "CC0-1.0"),
    ("compact-sgrey-v2-nano", "compact-icc-profiles", COMPACT + "sGrey-v2-nano.icc",
     "ac2805b9e07b6fa3ba7406aa48e84d87041097da66220cc2a385e17bb2893cc1", "CC0-1.0"),
    ("compact-cgats001-v2-micro", "compact-icc-profiles", COMPACT + "CGATS001Compat-v2-micro.icc",
     "73e1ba37d2bad5bab2a964f40a9eed96209666efc067c3322626214bbef234a0", "CC0-1.0"),
)
# Source -> target, each at the four intents with and without compensation, at 16 bits and, where both sides have an
# 8-bit form, at 8 bits against the same expected file. The slice is the pair cmyk-lut16 -> srgb-lcms.
PAIRS = (
    ("rgb-v2-gamma", "srgb-lcms"), ("rgb-v2-sampled", "builtin-srgb"), ("rgb-v2-white", "builtin-srgb"),
    ("rgb-v4-para0", "builtin-srgb"), ("rgb-v4-para1", "builtin-srgb"), ("rgb-v4-para2", "builtin-adobe-rgb"),
    ("rgb-v4-para3", "builtin-display-p3"), ("rgb-v4-para4", "builtin-srgb"),
    ("builtin-adobe-rgb", "builtin-srgb"), ("builtin-display-p3", "rgb-v2-gamma"), ("builtin-srgb", "rgb-v4-para3"),
    ("srgb-lcms", "builtin-adobe-rgb"), ("icc-srgb2014", "builtin-adobe-rgb"),
    ("compact-srgb-v2-nano", "builtin-display-p3"), ("compact-srgb-v2-magic", "builtin-srgb"),
    ("compact-srgb-v4", "builtin-adobe-rgb"), ("compact-display-p3-v4", "builtin-srgb"),
    ("compact-rec2020-v2-micro", "builtin-srgb"), ("compact-adobe-compat-v2", "srgb-lcms"),
    ("rgb-lut8", "builtin-srgb"), ("rgb-lut16", "builtin-srgb"), ("rgb-lutab", "builtin-adobe-rgb"),
    ("icc-srgb-v4-preference", "builtin-srgb"),
    ("cmyk-lut8", "srgb-lcms"), ("cmyk-lutab", "builtin-srgb"), ("compact-cgats001-v2-micro", "builtin-srgb"),
    ("gray-v2", "builtin-srgb"), ("gray-v4", "srgb-lcms"), ("compact-sgrey-v4", "builtin-srgb"),
    ("compact-sgrey-v2-nano", "builtin-adobe-rgb"),
    ("lab-v2", "builtin-srgb"), ("lab-v4", "srgb-lcms"), ("builtin-lab-d50", "builtin-srgb"), ("xyz", "builtin-srgb"),
    ("builtin-srgb", "cmyk-lut16"), ("builtin-adobe-rgb", "cmyk-lutab"), ("rgb-lut16", "cmyk-lut8"),
    ("builtin-srgb", "gray-v2"), ("rgb-lutab", "gray-v4"),
    ("builtin-srgb", "builtin-lab-d50"), ("cmyk-lut16", "builtin-lab-d50"),
    ("builtin-srgb", "rgb-lutab"), ("builtin-srgb", "icc-srgb-v4-preference"),
)
# Pairs that also run in 32-bit float with compensation: at every intent, or at the relative colorimetric one.
FLOAT_PAIRS = {
    ("cmyk-lut16", "srgb-lcms"): "all", ("builtin-adobe-rgb", "builtin-srgb"): "all",
    ("rgb-lut16", "builtin-srgb"): "relative", ("gray-v2", "builtin-srgb"): "relative",
    ("lab-v4", "srgb-lcms"): "relative", ("xyz", "builtin-srgb"): "relative",
    ("builtin-adobe-rgb", "cmyk-lutab"): "relative", ("builtin-srgb", "builtin-lab-d50"): "relative",
}
# A profile's colour space as icc_reference prints it -> (format token, channels, the 16-bit sample file's name).
SPACES = {"GRAY": ("gray", 1, "gray"), "RGB ": ("rgb", 3, "rgb"), "CMYK": ("cmyk", 4, "cmyk-slice"),
          "Lab ": ("lab", 3, "lab"), "XYZ ": ("rgb", 3, "xyz")}
XYZ_LEVELS = (0, 16, 32, 48, 64, 80, 96, 112, 128)
RANDOM_SAMPLES = 4096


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


def fetch_public(url, digest):
    """Returns the cached public profile of the pin, fetching it when needed."""
    cache = cache_root()
    os.makedirs(cache, exist_ok=True)
    cached = os.path.join(cache, f"{digest}.icc")
    if os.path.isfile(cached) and file_sha256(cached) == digest:
        return cached
    partial = os.path.join(cache, f"icc-{os.getpid()}.icc.partial")
    download(url, partial)
    try:
        check_pin(partial, digest)
    except GenerateError:
        os.remove(partial)
        raise
    os.replace(partial, cached)
    return cached


def sample_levels(space):
    """A sample set as 8-bit levels: the grid over the device cube with its corners, then seeded random values. A
    16-bit sample is its level times 257, so one set serves the 16-bit, the 8-bit and the float cases."""
    token, channels, name = SPACES[space]
    if name == "cmyk-slice":
        rng, grid, top = random.Random(SLICE_SEED), SLICE_LEVELS, 256
    elif name == "xyz":
        # X, Y and Z up to 1: a level is a 16-bit sample of 257 times it, which is that over 32768.
        rng, grid, top = random.Random(SLICE_SEED + 5), XYZ_LEVELS, 129
    else:
        rng, grid, top = random.Random(SLICE_SEED + channels + (name == "lab")), SLICE_LEVELS, 256
    tuples = list(itertools.product(range(256) if channels == 1 else grid, repeat=channels))
    tuples += [tuple(rng.randrange(top) for _ in range(channels)) for _ in range(RANDOM_SAMPLES)]
    return [level for sample in tuples for level in sample]


def float_samples(space, levels):
    """The levels as the floats a 32-bit float format holds: 0 to 1, Lab in its own units, XYZ as the 16-bit value."""
    if space == "Lab ":
        values = [level * 100 / 255 if index % 3 == 0 else level - 128 for index, level in enumerate(levels)]
    elif space == "XYZ ":
        values = [level * 257 / 32768 for level in levels]
    else:
        values = [level / 255 for level in levels]
    return struct.pack(f"<{len(values)}f", *values)


def takes_matrix(source, target, number, bpc):
    """The design's rule for the matrix path, from what Little CMS reports of the two profiles."""
    if not all(facts["colorSpace"] == "RGB " and facts["matrixShaper"] == "1" for facts in (source, target)):
        return False
    if number == 3:
        return source["whitePoint"] == target["whitePoint"]
    if not (bpc or (number in (0, 2) and float(target["version"]) >= 4)):
        return True
    black_in = [float(value) for value in source[f"blackPoint.{number}"].split()]
    black_out = [float(value) for value in target[f"destinationBlackPoint.{number}"].split()]
    return black_in == black_out or max(map(abs, black_in + black_out)) < 1e-6


def table_profile(facts):
    """Whether a profile converts through its tables: Little CMS finds no matrix and curves (a gray curve counts)."""
    return facts["colorSpace"] != "GRAY" and facts["matrixShaper"] == "0"


def fast8_class(source, target, number):
    """The named class of a fast8 case's pair, or None for the two-level bound; the first rule that holds names it."""
    if table_profile(target):
        return "tableTarget"
    if source["colorSpace"] == "Lab ":
        return "labSource"
    if table_profile(source):
        return "tableSource"
    if number == 3 and source["whitePoint"] != target["whitePoint"]:
        return "absoluteWhitePoint"
    return None


def pair_cases(facts):
    """The cases of PAIRS and FLOAT_PAIRS as (intent number, case), after the slice's."""
    cases = []

    def profile(stem):
        return f"cases/profiles/{stem}.icc"

    for source, target in (*PAIRS, *(pair for pair in FLOAT_PAIRS if pair not in PAIRS)):
        source_token, _, samples = SPACES[facts[source]["colorSpace"]]
        target_token = SPACES[facts[target]["colorSpace"]][0]
        narrow = "XYZ " not in (facts[source]["colorSpace"], facts[target]["colorSpace"])
        for number, (token, intent) in enumerate(INTENTS):
            for bpc in (False, True):
                stem = f"{source}-to-{target}-{token}-bpc{int(bpc)}"
                matrix = takes_matrix(facts[source], facts[target], number, bpc)
                wide = {
                    "id": stem,
                    "source": profile(source),
                    "target": profile(target),
                    "intent": intent,
                    "bpc": bpc,
                    "sourceFormat": f"{source_token}16",
                    "targetFormat": f"{target_token}16",
                    "path": "matrix" if matrix else "precise",
                    "samples": f"cases/samples/{samples}.u16",
                    "expected": f"references/{stem}.u16",
                }
                if (source, target) in PAIRS:
                    cases.append((number, wide))
                    if narrow:
                        cases.append((number, dict(wide, id=f"{stem}-u8", sourceFormat=f"{source_token}8",
                                                   targetFormat=f"{target_token}8",
                                                   path="matrix" if matrix else "fast8")))
                floats = FLOAT_PAIRS.get((source, target))
                if bpc and (floats == "all" or (floats == "relative" and token == "relative")):
                    cases.append((number, dict(wide, id=f"{stem}-f32", sourceFormat=f"{source_token}f32",
                                               targetFormat=f"{target_token}f32", path="precise",
                                               samples=f"cases/samples/{samples.removesuffix('-slice')}.f32",
                                               expected=f"references/{stem}-f32.f32")))
    return cases


def tag_entries(profile):
    """A profile's tag table: {signature: (index, offset, size)}."""
    count = struct.unpack_from(">I", profile, 128)[0]
    entries = {}
    for index in range(count):
        signature, offset, size = struct.unpack_from(">4sII", profile, 132 + index * 12)
        entries.setdefault(signature.decode("ascii"), (index, offset, size))
    return entries


def malformed_profiles(profiles):
    """The hand-written list: (name, bytes, the exception ColorProfile.Parse raises), each one named edit of a
    generated profile (profiles maps a stem to its bytes)."""
    srgb = profiles["srgb-lcms"]
    table = profiles["rgb-lut8"]

    def patched(profile, offset, replacement):
        return profile[:offset] + replacement + profile[offset + len(replacement):]

    red_index = tag_entries(srgb)["rXYZ"][0]
    grid_offset = tag_entries(table)["A2B0"][1]
    return [
        ("truncated-header", srgb[:100], "MalformedFileException"),
        ("truncated-tag-table", srgb[:128 + 4 + 12 * 3 + 5], "MalformedFileException"),
        ("missing-signature", patched(srgb, 36, b"\0\0\0\0"), "MalformedFileException"),
        # The red colourant's offset is past the end: the entry is skipped and the colourant is missing.
        ("offset-past-end", patched(srgb, 132 + red_index * 12 + 4, struct.pack(">I", len(srgb) + 16)),
         "UnsupportedFormatException"),
        # lut8Type: the input channel count is at byte 8 of the tag and the grid points at byte 10.
        ("oversized-grid", patched(table, grid_offset + 10, b"\xff"), "MalformedFileException"),
        ("wrong-channel-count", patched(table, grid_offset + 8, b"\x04"), "MalformedFileException"),
        ("too-many-tags", patched(srgb, 128, struct.pack(">I", 101)), "ImageLimitExceededException"),
        ("version-5", patched(srgb, 8, b"\x05"), "UnsupportedFormatException"),
        ("device-link-class", patched(srgb, 12, b"link"), "UnsupportedFormatException"),
        ("unknown-colour-space", patched(srgb, 16, b"HSV "), "UnsupportedFormatException"),
        ("abstract-lab", profiles["lab4"], "UnsupportedFormatException"),
    ]


def write_slice(out, tool, source, whole=False):
    """Writes the slice into out, which must not exist; with whole, the rest of the corpus too."""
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
    document = {}
    if whole:
        cases += write_rest(at, tool, document)
        for number, case in cases:
            stems = [os.path.basename(case[side]).removesuffix(".icc") for side in ("source", "target")]
            name = fast8_class(*(document["facts"][stem] for stem in stems), number) if case["path"] == "fast8" else None
            if name is not None:
                case["fast8Class"] = name
    # An 8-bit case follows the 16-bit case whose expected file it shares.
    written = set()
    for number, case in cases:
        if case["expected"] in written:
            continue
        written.add(case["expected"])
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
        **({"public": document["public"]} if whole else {}),
    })
    write_json(at("cases.json"), {
        "schemaVersion": 1,
        "tolerances": TOLERANCES,
        "cases": [case for _, case in cases],
        "excluded": [{"id": id, "reason": EXCLUDED_REASON} for id in EXCLUDED] if whole else [],
        **({"malformed": document["malformed"]} if whole else {}),
    })


def write_rest(at, tool, document):
    """Writes every profile and sample file beside the slice's and returns the cases they serve; document receives
    the public and malformed lists."""
    os.makedirs(at("cases/malformed"))
    for stem, kind in GENERATED.items():
        if not os.path.isfile(at(f"cases/profiles/{stem}.icc")):
            run([tool, "make", kind, at(f"cases/profiles/{stem}.icc")])
    for stem in BUILT_INS:
        committed = os.path.join(CORPUS, "cases", "profiles", f"{stem}.icc")
        if not os.path.isfile(committed):
            raise GenerateError(f"{committed} is missing: it is ColorProfile's ToIcc() bytes, written once by a test run")
        shutil.copyfile(committed, at(f"cases/profiles/{stem}.icc"))
    document["public"] = []
    for stem, group, url, digest, licence in PUBLIC:
        shutil.copyfile(fetch_public(url, digest), at(f"cases/profiles/{stem}.icc"))
        document["public"].append({"file": f"cases/profiles/{stem}.icc", "set": group, "url": url, "sha256": digest,
                                   "licence": licence})

    facts = {stem: describe(tool, at(f"cases/profiles/{stem}.icc"))
             for stem in (*GENERATED, *BUILT_INS, *(entry[0] for entry in PUBLIC))}
    document["facts"] = facts
    for space, (_, _, name) in SPACES.items():
        levels = sample_levels(space)
        if name != "cmyk-slice":
            with open(at(f"cases/samples/{name}.u16"), "wb") as f:
                f.write(struct.pack(f"<{len(levels)}H", *(level * 257 for level in levels)))
        with open(at(f"cases/samples/{name.removesuffix('-slice')}.f32"), "wb") as f:
            f.write(float_samples(space, levels))

    def read(path):
        with open(path, "rb") as f:
            return f.read()

    with tempfile.TemporaryDirectory() as work:
        run([tool, "make", "lab4", os.path.join(work, "lab4.icc")])
        profiles = {stem: read(at(f"cases/profiles/{stem}.icc")) for stem in ("srgb-lcms", "rgb-lut8")}
        profiles["lab4"] = read(os.path.join(work, "lab4.icc"))
    document["malformed"] = []
    for name, content, exception in malformed_profiles(profiles):
        with open(at(f"cases/malformed/{name}.icc"), "wb") as f:
            f.write(content)
        document["malformed"].append({"file": f"cases/malformed/{name}.icc", "exception": exception})
    return pair_cases(facts)


def main(argv):
    parser = argparse.ArgumentParser(prog="icc_generate.py")
    parser.add_argument("--slice", action="store_true")
    parser.add_argument("--out", required=True)
    args = parser.parse_args(argv)
    source = load_source()
    write_slice(args.out, reference_tool(source), source, whole=not args.slice)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except GenerateError as error:
        print(f"icc_generate.py: {error}", file=sys.stderr)
        sys.exit(1)
