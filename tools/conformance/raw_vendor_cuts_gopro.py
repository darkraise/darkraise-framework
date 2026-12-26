"""The recipes of conformance/raw-vendor-gopro: GoPro's VC-5 (raw_vendor_cut.py).

A wavelet stream has no rows to leave out. A cut here is the camera's own coefficients of a small part of the picture: the
same part of each of the forty subbands is decoded to its quantized numbers, coded again with the same codebook, and put
where the camera's stream was, between the camera's own tags. At its borders the picture differs from that part of the
camera's, since the inverse wavelet has other neighbours there; the reference judges the cut, not the camera's picture."""

import functools
import os
import re
import struct
import tempfile

import generate
import raw_vendor_build
import raw_vendor_tiff

COMPONENTS, LEVELS, SUBBANDS = 4, 3, 10
WIDTH, HEIGHT, PRECISION, SUBBAND, COMPONENT = 20, 21, 35, 48, 62
CODEBLOCK, SECTION, CHUNK = 0x6000, 0x2000, 0x6000
END = (0, 1)
ACTIVE_AREA, CROP_ORIGIN, CROP_SIZE = 50829, 50719, 50720


@functools.cache
def codebook():
    """{(length, code): (count, value)}, from the source of the reference."""
    with tempfile.TemporaryDirectory(prefix="gpr-") as work:
        tree = generate.unpack_library(generate.fetch(raw_vendor_build.load_pins()["gpr"]), work)
        with open(os.path.join(tree, "source", "lib", "vc5_common", "table17.inc"), encoding="utf-8") as f:
            entries = re.findall(r"\{\s*(\d+), 0x([0-9A-F]+),\s*(\d+),\s*(\d+)\}", f.read())
    return {(int(size), int(code, 16)): (int(count), int(value)) for size, code, count, value in entries}


class BitReader:
    def __init__(self, data):
        self.data, self.at, self.held, self.count = data, 0, 0, 0

    def take(self, count):
        while self.count < count:
            self.held = (self.held << 32 | int.from_bytes(self.data[self.at:self.at + 4], "big")) & (1 << 96) - 1
            self.at, self.count = self.at + 4, self.count + 32
        self.count -= count
        return self.held >> self.count & (1 << count) - 1


class BitWriter:
    def __init__(self):
        self.words, self.held, self.count = bytearray(), 0, 0

    def put(self, value, count):
        self.held, self.count = self.held << count | value, self.count + count
        while self.count >= 32:
            self.count -= 32
            self.words += (self.held >> self.count).to_bytes(4, "big")
            self.held &= (1 << self.count) - 1

    def finish(self):
        self.put(0, -self.count % 32)
        return bytes(self.words)


def cut_lowpass(data, precision, size, part):
    bits, out = BitReader(data), BitWriter()
    left, top, width, height = part
    for y in range(top + height):
        row = [bits.take(precision) for _ in range(size[0])]
        if y >= top:
            for value in row[left:left + width]:
                out.put(value, precision)
    return out.finish()


def cut_highpass(data, size, part):
    codes, bits = codebook(), BitReader(data)
    left, top, width, height = part
    kept, at, stop = [], 0, (top + height) * size[0]
    while at < stop:
        code, length = 0, 0
        while (length, code) not in codes:
            code, length = code << 1 | bits.take(1), length + 1
        count, value = codes[length, code]
        if value and bits.take(1):
            value = -value
        for place in range(at, min(at + count, stop)):
            y, x = divmod(place, size[0])
            if y >= top and left <= x < left + width:
                kept.append(value)
        at += count
    return code_highpass(kept)


def code_highpass(values):
    by_symbol = {symbol: code for code, symbol in codebook().items()}
    runs = sorted((count for count, value in by_symbol if value == 0), reverse=True)
    out, zeros = BitWriter(), 0

    def put(symbol):
        size, code = by_symbol[symbol]
        out.put(code, size)

    for value in [*values, None]:
        if value == 0:
            zeros += 1
            continue
        for run in runs:
            while zeros >= run:
                put((run, 0))
                zeros -= run
        if value is not None:
            put((1, abs(value)))
            out.put(int(value < 0), 1)
    put(END)
    return out.finish()


def band_size(width, height, level):
    """The bands of wavelet `level` of a component; level 0 is the largest."""
    for _ in range(level + 1):
        width, height = (width + 1) // 2, (height + 1) // 2
    return width, height


def cut_stream(stream, source, left, top, width, height):
    """The stream of a picture of `width` x `height` at `left`, `top`, all in samples; the corner is on a coefficient of every
    subband."""
    pieces, sections, state, at, places = [stream[:4]], [], {SUBBAND: 0, COMPONENT: 0, PRECISION: 16}, 4, {4: 4}
    size, found = 4, 0
    while found < COMPONENTS * SUBBANDS:
        tag, value = struct.unpack_from(">hH", stream, at)
        kind, piece = abs(tag), None
        after = at + 4
        if kind & CHUNK:
            length = 4 * ((kind & 0xFF) << 16 | value if kind & SECTION else value)
            if kind & 0xFF00 == CODEBLOCK:
                subband = state[SUBBAND]
                level = LEVELS - 1 if subband == 0 else LEVELS - 1 - (subband - 1) // 3
                step = 2 << level + 1
                part = (left // step, top // step, *band_size(width // 2, height // 2, level))
                whole = band_size(source[0] // 2, source[1] // 2, level)
                data = stream[after:after + length]
                data = cut_highpass(data, whole, part) if subband else cut_lowpass(data, state[PRECISION], whole, part)
                piece = struct.pack(">hH", -(CODEBLOCK | len(data) // 4 >> 16), len(data) // 4 & 0xFFFF) + data
                after += length
                found += 1
            elif kind & SECTION:
                sections.append((len(pieces), after, after + length, kind & 0xFF00))
            else:
                after += length
        else:
            state[kind] = value
            if kind in (WIDTH, HEIGHT):
                piece = struct.pack(">hH", tag, width if kind == WIDTH else height)
        pieces.append(piece or stream[at:after])
        size += len(pieces[-1])
        at = after
        places[at] = size
    for index, start, end, kind in sections:
        words = (places[end] - places[start]) // 4
        pieces[index] = struct.pack(">hH", -(kind | words >> 16), words & 0xFFFF)
    return b"".join(pieces)


def part(left, top, width, height):
    """A recipe for the picture of `width` x `height` samples at `left`, `top` of a GPR."""

    def recipe(cut):
        tiff = raw_vendor_tiff.Tiff(cut.data)
        raw = next(entries for entries in tiff.every_directory() if 259 in entries and tiff.values(entries[259]) == [9])
        source = (tiff.values(raw[256])[0], tiff.values(raw[257])[0])
        offset, length = tiff.values(raw[324])[0], tiff.values(raw[325])[0]
        data = cut_stream(bytes(cut.data[offset:offset + length]), source, left, top, width, height)
        cut.data[offset:offset + len(data)] = data
        cut.drop(offset + len(data), length - len(data))
        for tag, value in ((256, width), (257, height), (322, width), (323, height), (325, len(data))):
            tiff.patch(raw[tag], value)
        tiff.patch(raw[ACTIVE_AREA], 0, 0, height, width)
        for tag, value in ((CROP_ORIGIN, (0, 1, 0, 1)), (CROP_SIZE, (width, 1, height, 1))):
            struct.pack_into(tiff.order + "4I", cut.data, raw[tag].offset, *value)

    return recipe


RECIPES = {
    # Every wavelet has an output of odd width, and the second one of odd height.
    "gopro-hero7-black": part(1600, 1200, 498, 380),
    # The smallest picture of three wavelets: every row and column is one of a border or beside one.
    "gopro-hero7-black--smallest": part(1600, 1200, 34, 34),
    "gopro-hero11-black": part(1600, 1200, 448, 346),
}
