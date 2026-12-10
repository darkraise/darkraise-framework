#!/usr/bin/env python3
"""Generates the resampling corpus conformance/resample from its reference, stb_image_resize2.h at a pinned commit.

    resample_generate.py --out <dir>

writes the corpus into <dir>, which must not exist: the generated sources as raw rows (cases/), the reference's result
for every case (references/), cases.json and source.json.

The header is fetched into the conformance cache and its SHA-256 is checked against the pin on every run; a digest
that differs stops the run.

The convention record. kernel and weights are the resampling formulas of the design (pixel centres aligned, edges
clamped, the kernel stretched on minification, weights normalised) in double precision, and resize is the pixel
pipeline built on them. Every case's reference is compared with that model under the corpus tolerance, a straight-alpha
format after premultiplying both sides, and a case over it goes to cases.json's "excluded" list with the measured
error: the reference follows another convention there, and the corpus does not judge the resampler on it.

What the record found at this pin: the reference's box filter is a trapezoid, the design's box only at integer ratios;
and for a straight-alpha float format, where the filtered alpha is not positive (the negative lobes of a cubic or
Lanczos filter beside an alpha step), the reference returns the filtered unweighted colour where the design divides by
alpha. Point sampling agrees with the design's Nearest at every scale.
"""
import argparse
import hashlib
import json
import math
import os
import random
import shutil
import struct
import sys
import tempfile
from operator import mul

from generate import DEFAULT_ROOT, GenerateError, download, file_sha256, run, write_json

HERE = os.path.dirname(os.path.abspath(__file__))
CORPUS = os.path.join(DEFAULT_ROOT, "resample")
STB = {
    "name": "stb_image_resize2.h",
    "version": "2.51",
    "commit": "a4f303e34a92d1410d510cbe85a1781ce4b8c9fd",
    "url": "https://raw.githubusercontent.com/nothings/stb_image_resize/"
    "a4f303e34a92d1410d510cbe85a1781ce4b8c9fd/stb_image_resize2.h",
    "sha256": "9a653683b5fafba0f5c7911d163ede7d92c64dcd1e482407bd8b44aa155925ce",
    "licence": "MIT or public domain (Unlicense), the header's own licence block",
}
BUILD_TIMEOUT_SECONDS = 300
TOLERANCES = {"u8": 1, "u16": 257, "f32": 0.004}
FILTERS = (
    ("nearest", "Nearest"),
    ("box", "Box"),
    ("bilinear", "Bilinear"),
    ("bicubic", "Bicubic"),
    ("mitchell", "Mitchell"),
    ("lanczos3", "Lanczos3"),
)
RADIUS = {"box": 0.5, "bilinear": 1.0, "bicubic": 2.0, "mitchell": 2.0, "lanczos3": 3.0}
# format token: (channels, depth, alpha mode)
FORMATS = {
    "gray8": (1, "u8", "none"),
    "rgb8": (3, "u8", "none"),
    "rgba8": (4, "u8", "straight"),
    "rgba8p": (4, "u8", "premultiplied"),
    "rgb16": (3, "u16", "none"),
    "rgbaf32": (4, "f32", "straight"),
}
# depth: (struct code, bytes, maximum)
DEPTHS = {"u8": ("B", 1, 255), "u16": ("H", 2, 65535), "f32": ("f", 4, None)}
FLOAT_MAX = 3.4028234663852886e38
SEED = 20261208
# scale token: (source image, source size, target size, the floor's scale class). The 2:1 source has even sides, as an
# exact 2:1 needs; every other generated source has odd ones.
SCALES = (
    ("down-2x", "zone-plate", (62, 46), (31, 23), "down"),
    ("down-3p7x", "noise", (97, 61), (26, 16), "down"),
    ("up-2p5x", "gradient-a", (31, 23), (78, 58), "up"),
    ("aniso-2x-1p5x", "checkerboard", (61, 37), (31, 56), "anisotropic"),
    ("aniso-3x-3x", "gradient-b", (93, 31), (31, 93), "anisotropic"),
    ("to-one", "alpha-edge", (45, 33), (1, 1), "down"),
    ("from-one", "pixel", (1, 1), (7, 5), "up"),
)


def check_pin(path, digest):
    """Raises GenerateError naming both digests when the file's SHA-256 is not the pinned one."""
    got = file_sha256(path)
    if got != digest:
        raise GenerateError(f"header sha256 {got} does not match the pin {digest}")


def cache_root():
    return os.environ.get("DARKRAISE_CONFORMANCE_CACHE") or os.path.expanduser("~/.cache/darkraise-conformance")


def fetch_header():
    """Returns the cached header of the pin, fetching it when needed; the digest is checked either way."""
    cache = cache_root()
    os.makedirs(cache, exist_ok=True)
    cached = os.path.join(cache, f"{STB['sha256']}.h")
    if os.path.isfile(cached):
        check_pin(cached, STB["sha256"])
        return cached

    partial = os.path.join(cache, f"stb-{os.getpid()}.h.partial")
    download(STB["url"], partial, max_time=300)
    try:
        check_pin(partial, STB["sha256"])
    except GenerateError:
        os.remove(partial)
        raise
    os.replace(partial, cached)
    return cached


def reference_tool():
    """Builds resample_reference against the pinned header with one direct cc call, into a cache directory keyed by
    the pin and the tool's source; returns the executable's path."""
    header = fetch_header()
    tool_source = os.path.join(HERE, "resample_reference.c")
    key = hashlib.sha256(f"stb\n{STB['sha256']}\n{file_sha256(tool_source)}\n".encode()).hexdigest()[:16]
    target = os.path.join(cache_root(), "build", f"stb-{key}")
    tool = os.path.join(target, "resample_reference")
    if os.path.isfile(tool):
        return tool

    os.makedirs(os.path.dirname(target), exist_ok=True)
    work = tempfile.mkdtemp(dir=os.path.dirname(target), prefix=".build-")
    try:
        include = os.path.join(work, "include")
        os.makedirs(include)
        shutil.copyfile(header, os.path.join(include, "stb_image_resize2.h"))
        staged = os.path.join(work, "tool")
        os.makedirs(staged)
        # No contraction: a fused multiply-add would make the references depend on the build host.
        run(["cc", "-O2", "-ffp-contract=off", f"-I{include}", "-o", os.path.join(staged, "resample_reference"),
             tool_source, "-lm"], timeout=BUILD_TIMEOUT_SECONDS)
        if os.path.isdir(target):
            shutil.rmtree(target)
        os.replace(staged, target)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return tool


def sinc(x):
    return 1.0 if x == 0.0 else math.sin(math.pi * x) / (math.pi * x)


def cubic(t, b, c):
    """The Mitchell-Netravali family at distance t >= 0."""
    if t < 1.0:
        return ((12 - 9 * b - 6 * c) * t**3 + (-18 + 12 * b + 6 * c) * t**2 + (6 - 2 * b)) / 6
    if t < 2.0:
        return ((-b - 6 * c) * t**3 + (6 * b + 30 * c) * t**2 + (-12 * b - 48 * c) * t + (8 * b + 24 * c)) / 6
    return 0.0


def kernel(name, t):
    """The filter's weight at the distance t, in kernel units."""
    t = abs(t)
    if name == "box":
        return 1.0 if t < 0.5 else 0.5 if t == 0.5 else 0.0
    if name == "bilinear":
        return max(0.0, 1.0 - t)
    if name == "bicubic":
        return cubic(t, 0.0, 0.5)
    if name == "mitchell":
        return cubic(t, 1 / 3, 1 / 3)
    if name == "lanczos3":
        return sinc(t) * sinc(t / 3) if t < 3.0 else 0.0
    raise ValueError(f"{name} has no kernel")


def weights(name, source, target):
    """One axis's table: for every output index its first tap and its normalised weights, after edge clamping."""
    s = source / target
    if name == "nearest":
        return [(min(source - 1, math.floor((i + 0.5) * s)), [1.0]) for i in range(target)]

    stretch = max(s, 1.0)
    reach = RADIUS[name] * stretch
    rows = []
    for i in range(target):
        centre = (i + 0.5) * s - 0.5
        taps = {}
        for p in range(math.ceil(centre - reach), math.floor(centre + reach) + 1):
            clamped = min(max(p, 0), source - 1)
            taps[clamped] = taps.get(clamped, 0.0) + kernel(name, (p - centre) / stretch)
        first, last = min(taps), max(taps)
        while first < last and taps[first] == 0.0:
            first += 1
        while last > first and taps[last] == 0.0:
            last -= 1
        total = sum(taps[p] for p in range(first, last + 1))
        rows.append((first, [taps[p] / total for p in range(first, last + 1)]))
    return rows


def srgb_decode(e):
    return e / 12.92 if e <= 0.04045 else ((e + 0.055) / 1.055) ** 2.4


def srgb_encode(l):
    return l * 12.92 if l <= 0.0031308 else 1.055 * l ** (1 / 2.4) - 0.055


def colour_channels(channels):
    return 3 if channels == 4 else channels


def unpack(data, token):
    """The file's samples as one flat tuple."""
    code, size, _ = DEPTHS[FORMATS[token][1]]
    return struct.unpack(f"<{len(data) // size}{code}", data)


def decode(data, token, linear):
    """The pipeline's input: one flat list of floats per channel, decoded, linearised when asked, and premultiplied
    when the format's alpha is straight."""
    channels, depth, alpha = FORMATS[token]
    maximum = DEPTHS[depth][2]
    values = unpack(data, token)
    planes = []
    for channel in range(channels):
        to_linear = linear and channel < colour_channels(channels)
        plane = values[channel::channels]
        if maximum:
            table = [level / maximum for level in range(maximum + 1)]
            if to_linear:
                table = [srgb_decode(value) for value in table]
            planes.append([table[level] for level in plane])
        else:
            planes.append([srgb_decode(value) for value in plane] if to_linear else list(plane))
    if alpha == "straight":
        for channel in range(3):
            planes[channel] = [value * a for value, a in zip(planes[channel], planes[3])]
    return planes


def encode(planes, token, linear):
    """The pipeline's output as the format's bytes: unpremultiplied when the alpha is straight (alpha 0 gives colour
    0), re-encoded from linear light, and for integers clamped and rounded half to even."""
    channels, depth, alpha = FORMATS[token]
    code, _, maximum = DEPTHS[depth]
    planes = list(planes)
    colours = colour_channels(channels)
    if alpha == "straight":
        for channel in range(3):
            planes[channel] = [value / a if a != 0.0 else 0.0 for value, a in zip(planes[channel], planes[3])]
    if linear:
        for channel in range(colours):
            planes[channel] = [srgb_encode(value) for value in planes[channel]]
    values = [0] * (len(planes[0]) * channels)
    for channel, plane in enumerate(planes):
        if maximum:
            values[channel::channels] = [round(min(max(value, 0.0), 1.0) * maximum) for value in plane]
        else:
            values[channel::channels] = [min(max(value, -FLOAT_MAX), FLOAT_MAX) for value in plane]
    return struct.pack(f"<{len(values)}{code}", *values)


def convolve(plane, size, target, horizontal, vertical):
    """One channel through the horizontal pass, then the vertical pass."""
    width, height = size
    rows = [plane[y * width : (y + 1) * width] for y in range(height)]
    rows = [[sum(map(mul, taps, row[first : first + len(taps)])) for first, taps in horizontal] for row in rows]
    out = []
    for first, taps in vertical:
        out.extend(sum(map(mul, taps, column)) for column in zip(*rows[first : first + len(taps)]))
    if len(out) != target[0] * target[1]:
        raise GenerateError(f"the model gave {len(out)} values for a {target[0]}x{target[1]} target")
    return out


def resize(planes, size, target, name):
    """The model's resize of decoded planes."""
    horizontal = weights(name, size[0], target[0])
    vertical = weights(name, size[1], target[1])
    return [convolve(plane, size, target, horizontal, vertical) for plane in planes]


def max_error(got, want, token):
    """The largest difference between two results of a format, in the units of its tolerance (levels for integers);
    a straight-alpha format is compared after premultiplying both sides."""
    channels, depth, alpha = FORMATS[token]
    maximum = DEPTHS[depth][2] or 1.0
    a, b = unpack(got, token), unpack(want, token)
    if alpha != "straight":
        return max(abs(x - y) for x, y in zip(a, b))
    worst = 0.0
    for pixel in range(0, len(a), 4):
        worst = max(worst, abs(a[pixel + 3] - b[pixel + 3]))
        for channel in range(3):
            x = a[pixel + channel] * a[pixel + 3] / maximum
            y = b[pixel + channel] * b[pixel + 3] / maximum
            worst = max(worst, abs(x - y))
    return worst


def image(name, size):
    """A generated source: its pixels as (r, g, b, a) floats in 0..1, row by row."""
    width, height = size
    rng = random.Random(SEED)
    pixels = []
    for y in range(height):
        for x in range(width):
            u = x / max(width - 1, 1)
            v = y / max(height - 1, 1)
            if name == "gradient-a":
                pixel = (u, v, (u + v) / 2, 0.25 + 0.75 * v)
            elif name == "gradient-b":
                pixel = (u * u, 1 - v, abs(u - v), 1 - u)
            elif name == "zone-plate":
                squared = (x - width / 2) ** 2 + (y - height / 2) ** 2
                pixel = tuple(0.5 + 0.5 * math.cos(math.pi * squared / period) for period in (62, 80, 110))
                pixel += (0.2 + 0.8 * (0.5 + 0.5 * math.cos(math.pi * squared / 400)),)
            elif name == "checkerboard":
                check = (x // 4 + y // 4) % 2
                alpha = (0.0, 0.5, 1.0)[(x // 8 + y // 8) % 3]
                pixel = (float(check), float((x // 3 + y // 5) % 2), float(1 - check), alpha)
            elif name == "noise":
                pixel = tuple(rng.random() for _ in range(4))
            elif name == "alpha-edge":
                inside = u + v < 1
                pixel = (1.0, 0.5, 0.0, 1.0) if inside else (0.0, 0.25, 1.0, 0.0)
            elif name == "pixel":
                pixel = (0.25, 0.5, 0.75, 0.5)
            else:
                raise ValueError(name)
            pixels.append(pixel)
    return pixels


def source_bytes(pixels, token):
    """A generated source in a format: gray takes the red channel, and a premultiplied format stores colour times
    alpha."""
    channels, depth, alpha = FORMATS[token]
    code, _, maximum = DEPTHS[depth]
    values = []
    for r, g, b, a in pixels:
        if alpha == "premultiplied":
            r, g, b = r * a, g * a, b * a
        values.extend((r, g, b, a)[:channels])
    if maximum:
        values = [round(value * maximum) for value in values]
    return struct.pack(f"<{len(values)}{code}", *values)


def corpus_cases():
    """Every case with its filter token and its scale class: (filter token, scale class, case)."""
    cases = []
    for token, name in FILTERS:
        for scale, source, size, target, scale_class in SCALES:
            for format_token, (_, depth, _) in FORMATS.items():
                for linear in (False, True):
                    case_id = f"{token}-{scale}-{format_token}" + ("-linear" if linear else "")
                    cases.append((token, scale_class, {
                        "id": case_id,
                        "source": f"cases/{source}-{format_token}.{depth}",
                        "filter": name,
                        "linearLight": linear,
                        "format": format_token,
                        "sourceSize": {"width": size[0], "height": size[1]},
                        "targetSize": {"width": target[0], "height": target[1]},
                        "expected": f"references/{case_id}.{depth}",
                    }))
    return cases


def floor_gaps(cases, excluded):
    """The classes the floor requires and no compared case fills: (filter, class) pairs."""
    filled = set()
    for token, scale_class, case in cases:
        if case["id"] not in excluded:
            filled.add((token, scale_class))
            filled.add((token, FORMATS[case["format"]][2]))
    required = [(token, wanted) for token, _ in FILTERS
                for wanted in ("down", "up", "anisotropic", "none", "straight", "premultiplied")]
    return [pair for pair in required if pair not in filled]


def write_corpus(out, tool):
    """Writes the corpus into out, which must not exist."""
    if os.path.lexists(out):
        raise GenerateError(f"{out} exists")
    for sub in ("cases", "references"):
        os.makedirs(os.path.join(out, sub))

    def at(relative):
        return os.path.join(out, *relative.split("/"))

    sources = {}
    for _, name, size, _, _ in SCALES:
        pixels = image(name, size)
        for token, (_, depth, _) in FORMATS.items():
            relative = f"cases/{name}-{token}.{depth}"
            sources[relative] = source_bytes(pixels, token)
            with open(at(relative), "wb") as f:
                f.write(sources[relative])

    cases = corpus_cases()
    decoded = {}
    excluded = []
    worst = {depth: 0.0 for depth in DEPTHS}
    for token, _, case in cases:
        size = (case["sourceSize"]["width"], case["sourceSize"]["height"])
        target = (case["targetSize"]["width"], case["targetSize"]["height"])
        channels, depth, _ = FORMATS[case["format"]]
        linear = case["linearLight"]
        run([tool, "resize", at(case["source"]), str(size[0]), str(size[1]), str(channels), case["format"],
             str(target[0]), str(target[1]), token, str(int(linear)), at(case["expected"])])
        with open(at(case["expected"]), "rb") as f:
            reference = f.read()

        key = (case["source"], linear)
        if key not in decoded:
            decoded[key] = decode(sources[case["source"]], case["format"], linear)
        model = encode(resize(decoded[key], size, target, token), case["format"], linear)
        error = max_error(model, reference, case["format"])
        if error > TOLERANCES[depth]:
            excluded.append({"id": case["id"], "reason": f"reference convention differs: max error {error:.3g}"})
        else:
            worst[depth] = max(worst[depth], error)

    gaps = floor_gaps(cases, {entry["id"] for entry in excluded})
    if gaps:
        raise GenerateError("no compared case is left for " + ", ".join(f"{token} {wanted}" for token, wanted in gaps))

    write_json(at("source.json"), {
        "stb": dict(STB),
        "record": {
            "compared": len(cases) - len(excluded),
            "excluded": len(excluded),
            "excludedByFilter": {
                name: sum(1 for entry in excluded if entry["id"].startswith(token + "-")) for token, name in FILTERS
            },
            "modelMaxError": {depth: float(f"{value:.3g}") for depth, value in worst.items()},
        },
    })
    write_json(at("cases.json"), {
        "schemaVersion": 1,
        "tolerances": TOLERANCES,
        "cases": [case for _, _, case in cases],
        "excluded": excluded,
    })


def main(argv):
    parser = argparse.ArgumentParser(prog="resample_generate.py")
    parser.add_argument("--out", required=True)
    args = parser.parse_args(argv)
    write_corpus(args.out, reference_tool())
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv[1:]))
    except GenerateError as error:
        print(f"resample_generate.py: {error}", file=sys.stderr)
        sys.exit(1)
