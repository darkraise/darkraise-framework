#!/usr/bin/env python3
"""Writes the png-apng conformance inputs: deterministic APNG chunk streams, independent of the C# encoder.

apng_generate.py --out <dir>

Writes <dir>/<id>.png per case and <dir>/cases.json, [{"id", "expect": "animated" | "fallback" | "seed",
"defect"?, "crossCheck"?}], sorted by id. "crossCheck": false marks a 16-bit case with partial alpha under OVER, which
apngdis (8 bits per sample) cannot be compared on.
"""

import argparse
import json
import os
import random
import struct
import sys
import zlib

COLOURS = (("gray", 0, (1, 2, 4, 8, 16)), ("rgb", 2, (8, 16)), ("pal", 3, (1, 2, 4, 8)), ("graya", 4, (8, 16)),
           ("rgba", 6, (8, 16)))
CHANNELS = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}
DISPOSE = {"none": 0, "background": 1, "previous": 2}
BLEND = {"source": 0, "over": 1}
PAIRS = tuple((d, b) for d in DISPOSE for b in BLEND)
DEFECTS = ("position", "length-fctl", "length-fdat", "crc-actl", "crc-fctl", "range-field", "range-region",
           "range-frame0", "range-op", "sequence", "count-over", "count-under", "data-missing")
WIDTH, HEIGHT = 9, 9
ADAM7 = ((0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2))
SIGNATURE = b"\x89PNG\r\n\x1a\n"


class Frame:
    def __init__(self, w, h, x, y, dispose, blend, num=1, den=10):
        self.w, self.h, self.x, self.y = w, h, x, y
        self.dispose, self.blend, self.num, self.den = dispose, blend, num, den
        self.samples = None


class Image:
    """One APNG: IHDR fields, an optional palette and tRNS, the default image when it is not frame 0, and frames."""

    def __init__(self, colour, depth, interlace=False, width=WIDTH, height=HEIGHT):
        self.colour, self.depth, self.interlace = colour, depth, interlace
        self.width, self.height = width, height
        self.palette = self.trns = None
        self.default = None
        self.frames = []
        self.plays = 0


def samples(rnd, image, w, h):
    """Rows of sample tuples for a w x h region: random values, alpha from a fixed set so OVER meets every case."""
    top = (1 << image.depth) - 1
    alphas = (0, top // 4, top // 2, top - top // 5, top)
    rows = []
    for _ in range(h):
        row = []
        for _ in range(w):
            if image.colour == 3:
                row.append((rnd.randrange(len(image.palette)),))
                continue
            colour = tuple(rnd.randrange(top + 1) for _ in range(CHANNELS[image.colour] - (image.colour in (4, 6))))
            row.append(colour + ((rnd.choice(alphas),) if image.colour in (4, 6) else ()))
        rows.append(row)
    return rows


def pack(rows, image):
    """Filter-0 scanlines of the rows at the image's depth, sequential or in Adam7 passes; bytes pass through as an
    already compressed stream."""
    if isinstance(rows, bytes):
        return rows
    w = len(rows[0])
    passes = ADAM7 if image.interlace else ((0, 0, 1, 1),)
    out = bytearray()
    for x0, y0, dx, dy in passes:
        columns = range(x0, w, dx)
        if not columns:
            continue
        for y in range(y0, len(rows), dy):
            out.append(0)
            bits = []
            for x in columns:
                for value in rows[y][x]:
                    if image.depth == 16:
                        out += value.to_bytes(2, "big")
                    elif image.depth == 8:
                        out.append(value)
                    else:
                        bits.append(value)
            if bits:
                per = 8 // image.depth
                for at in range(0, len(bits), per):
                    group = bits[at : at + per] + [0] * (per - len(bits[at : at + per]))
                    byte = 0
                    for value in group:
                        byte = byte << image.depth | value
                    out.append(byte)
    return zlib.compress(bytes(out), 9)


def chunk(kind, body, bad_crc=False):
    crc = zlib.crc32(kind + body) ^ (1 if bad_crc else 0)
    return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", crc)


def fctl(frame, seq):
    return struct.pack(">IIIIIHHBB", seq, frame.w, frame.h, frame.x, frame.y, frame.num, frame.den, frame.dispose,
                       frame.blend)


def serialize(image, defect=None):
    """The file's bytes. Sequence numbers follow file order, so a defect other than 'sequence' changes nothing else."""
    parts = [(b"IHDR", struct.pack(">IIBBBBB", image.width, image.height, image.depth, image.colour, 0, 0,
                                   1 if image.interlace else 0))]
    # count-over: more fcTL chunks than acTL declares; count-under: fewer.
    frames = len(image.frames) + {"count-over": -1, "count-under": 1}.get(defect, 0)
    plays = 0x80000000 if defect == "range-field" else image.plays
    parts.append((b"acTL", struct.pack(">II", frames, plays)))
    if image.palette is not None:
        parts.append((b"PLTE", b"".join(bytes(c) for c in image.palette)))
    if image.trns is not None:
        parts.append((b"tRNS", bytes(image.trns)))
    stream = []
    for index, frame in enumerate(image.frames):
        data = pack(frame.samples, image)
        stream.append(("fcTL", frame))
        if index == 0 and image.default is None:
            if defect == "position":
                stream.append(("fdAT", data[:1]))
            stream.append(("IDAT", data))
            continue
        if index == 0:
            stream.append(("IDAT", pack(image.default, image)))
        if defect == "data-missing" and index == 1:
            continue
        if defect == "length-fdat" and index == 2:
            stream.append(("fdAT-short", b""))
            continue
        stream.append(("fdAT", data))
    if image.default is not None:
        first = stream.index(("fcTL", image.frames[0]))
        idat = next(i for i, part in enumerate(stream) if part[0] == "IDAT")
        stream.insert(0, stream.pop(idat))
        if first + 1 != idat:
            raise ValueError(f"the default image's IDAT must follow frame 0's fcTL (fcTL at {first}, IDAT at {idat})")
    seq = 0
    for kind, value in stream:
        if kind == "IDAT":
            parts.append((b"IDAT", value))
            continue
        if kind == "fdAT-short":
            parts.append((b"fdAT", struct.pack(">I", seq)[1:]))
            seq += 1
            continue
        number = seq + (1 if defect == "sequence" and kind == "fdAT" and seq >= 4 else 0)
        if kind == "fcTL":
            body = fctl(value, number)
            if defect == "length-fctl" and value is image.frames[1]:
                body += b"\0"
            parts.append((b"fcTL", body, defect == "crc-fctl" and value is image.frames[1]))
        else:
            parts.append((b"fdAT", struct.pack(">I", number) + value))
        seq += 1
    parts.append((b"IEND", b""))
    out = SIGNATURE
    for part in parts:
        out += chunk(part[0], part[1], len(part) > 2 and part[2] or (defect == "crc-actl" and part[0] == b"acTL"))
    return out


def animation(case_id, colour, depth, interlace, dispose, blend, idat_out=False, one=False):
    """A three-frame animation (one with 'one'): the whole canvas, an inner region, a region on the far edges."""
    rnd = random.Random(case_id)
    image = Image(colour, depth, interlace)
    if colour == 3:
        image.palette = [tuple(rnd.randrange(256) for _ in range(3)) for _ in range(1 << depth)]
        image.trns = [rnd.choice((0, 90, 180, 255)) for _ in range(len(image.palette))]
    regions = ((WIDTH, HEIGHT, 0, 0), (5, 4, 2, 1), (4, 3, WIDTH - 4, HEIGHT - 3))
    for w, h, x, y in regions[: 1 if one else 3]:
        frame = Frame(w, h, x, y, DISPOSE[dispose], BLEND[blend])
        frame.samples = samples(rnd, image, w, h)
        image.frames.append(frame)
    if idat_out:
        image.default = samples(rnd, image, WIDTH, HEIGHT)
    return image


def build_cases():
    """{id: (image, entry)} for every case of the matrix."""
    cases = {}

    def add(case_id, image, expect="animated", **extra):
        if case_id not in cases:
            cases[case_id] = (image, {"id": case_id, "expect": expect, **extra})

    for k, (name, colour, depths) in enumerate(COLOURS):
        for depth in depths:
            for interlace in (False, True):
                dispose, blend = PAIRS[(k + depth + interlace) % len(PAIRS)]
                case_id = f"{name}-{depth}{'-i' if interlace else ''}-{dispose}-{blend}"
                add(case_id, animation(case_id, colour, depth, interlace, dispose, blend),
                    **partial_alpha_16(colour, depth, blend))
    for depth in (8, 16):
        for dispose, blend in PAIRS:
            case_id = f"rgba-{depth}-{dispose}-{blend}"
            add(case_id, animation(case_id, 6, depth, False, dispose, blend), **partial_alpha_16(6, depth, blend))
    add("rgba-8-previous-over-idat-out", animation("rgba-8-previous-over-idat-out", 6, 8, False, "previous", "over",
                                                   idat_out=True))
    add("rgba-8-none-source-one", animation("rgba-8-none-source-one", 6, 8, False, "none", "source", one=True))

    edge = animation("edge-1x1", 6, 8, False, "none", "over")
    for frame, (x, y) in zip(edge.frames[1:], ((0, 0), (WIDTH - 1, HEIGHT - 1))):
        frame.w, frame.h, frame.x, frame.y = 1, 1, x, y
        frame.samples = samples(random.Random(f"edge-1x1-{x}"), edge, 1, 1)
    add("edge-1x1", edge)
    plays = animation("plays-3", 6, 8, False, "none", "source")
    plays.plays = 3
    add("plays-3", plays)
    for case_id, den in (("den-0", 0), ("den-256", 256)):
        image = animation(case_id, 6, 8, False, "none", "source")
        for k, frame in enumerate(image.frames):
            frame.num, frame.den = 7 + k, den
        add(case_id, image)
    for defect in DEFECTS:
        case_id = f"fallback-{defect}"
        image = animation(case_id, 6, 8, False, "none", "over")
        if defect == "range-region":
            image.frames[2].x = WIDTH - 3
        elif defect == "range-frame0":
            image.frames[0].w = WIDTH - 1
        elif defect == "range-op":
            image.frames[1].dispose = 3
        add(case_id, (image, defect), expect="fallback", defect=defect)
    return cases


def partial_alpha_16(colour, depth, blend):
    return {"crossCheck": False} if depth == 16 and colour in (4, 6) and blend == "over" else {}


def fuzz_worst():
    """2048x2048 RGBA16, a zero default image outside the animation and 16 one-pixel OVER frames."""
    image = Image(6, 16, width=2048, height=2048)
    image.default = zlib.compress(bytes(2048 * (1 + 2048 * 8)), 9)
    rnd = random.Random("fuzz-worst")
    for k in range(16):
        frame = Frame(1, 1, (k * 97) % 2048, (k * 389) % 2048, 0, 1)
        frame.samples = [[tuple(rnd.randrange(65536) for _ in range(4))]]
        image.frames.append(frame)
    return image


def main(argv):
    parser = argparse.ArgumentParser(prog="apng_generate.py")
    parser.add_argument("--out", required=True)
    args = parser.parse_args(argv)
    os.makedirs(args.out, exist_ok=True)
    entries = []
    for case_id, (image, entry) in sorted(build_cases().items()):
        defect = None
        if isinstance(image, tuple):
            image, defect = image
        with open(os.path.join(args.out, f"{case_id}.png"), "wb") as f:
            f.write(serialize(image, defect))
        entries.append(entry)
    with open(os.path.join(args.out, "fuzz-worst.png"), "wb") as f:
        f.write(serialize(fuzz_worst()))
    entries.append({"id": "fuzz-worst", "expect": "seed"})
    entries.sort(key=lambda e: e["id"])
    with open(os.path.join(args.out, "cases.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(entries, indent=2) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
