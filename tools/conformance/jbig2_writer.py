"""A JBIG2 encoder for what no public encoder writes: generic regions of every template with any adaptive pixels,
typical prediction and any size, refinement regions of both templates, pattern dictionaries and halftone regions, all
arithmetic, and a refined symbol instance in Huffman coding. It follows T.88's procedures pixel by pixel from the figures, shares no code with the codec under test or
with PDFium, and is slow. A bitmap is a list of rows, each a list of 0 (white) and 1 (black)."""

import struct

from jbig2_reference import (END_OF_FILE, END_OF_PAGE, PAGE_INFORMATION, Segment)

# T.88 Table E.1: Qe, the next index after an MPS and after an LPS, and whether the LPS switches the MPS.
QE = [
    (0x5601, 1, 1, 1), (0x3401, 2, 6, 0), (0x1801, 3, 9, 0), (0x0AC1, 4, 12, 0), (0x0521, 5, 29, 0),
    (0x0221, 38, 33, 0), (0x5601, 7, 6, 1), (0x5401, 8, 14, 0), (0x4801, 9, 14, 0), (0x3801, 10, 14, 0),
    (0x3001, 11, 17, 0), (0x2401, 12, 18, 0), (0x1C01, 13, 20, 0), (0x1601, 29, 21, 0), (0x5601, 15, 14, 1),
    (0x5401, 16, 14, 0), (0x5101, 17, 15, 0), (0x4801, 18, 16, 0), (0x3801, 19, 17, 0), (0x3401, 20, 18, 0),
    (0x3001, 21, 19, 0), (0x2801, 22, 19, 0), (0x2401, 23, 20, 0), (0x2201, 24, 21, 0), (0x1C01, 25, 22, 0),
    (0x1801, 26, 23, 0), (0x1601, 27, 24, 0), (0x1401, 28, 25, 0), (0x1201, 29, 26, 0), (0x1101, 30, 27, 0),
    (0x0AC1, 31, 28, 0), (0x09C1, 32, 29, 0), (0x08A1, 33, 30, 0), (0x0521, 34, 31, 0), (0x0441, 35, 32, 0),
    (0x02A1, 36, 33, 0), (0x0221, 37, 34, 0), (0x0141, 38, 35, 0), (0x0111, 39, 36, 0), (0x0085, 40, 37, 0),
    (0x0049, 41, 38, 0), (0x0025, 42, 39, 0), (0x0015, 43, 40, 0), (0x0009, 44, 41, 0), (0x0005, 45, 42, 0),
    (0x0001, 45, 43, 0), (0x5601, 46, 46, 0),
]

# Figures 3 to 6, each template's fixed pixels as (x, y) from the coded pixel, its adaptive pixels' nominal places, and
# the context of the typical prediction bit as the pixels it sets (figures 8 to 11).
TEMPLATES = {
    0: ([(-1, 0), (-2, 0), (-3, 0), (-4, 0), None, (2, -1), (1, -1), (0, -1), (-1, -1), (-2, -1), None, None, (1, -2),
         (0, -2), (-1, -2), None], [(3, -1), (-3, -1), (2, -2), (-2, -2)], 0x9B25),
    1: ([(-1, 0), (-2, 0), (-3, 0), None, (2, -1), (1, -1), (0, -1), (-1, -1), (-2, -1), (2, -2), (1, -2), (0, -2),
         (-1, -2)], [(3, -1)], 0x0795),
    2: ([(-1, 0), (-2, 0), None, (1, -1), (0, -1), (-1, -1), (-2, -1), (1, -2), (0, -2), (-1, -2)], [(2, -1)], 0x00E5),
    3: ([(-1, 0), (-2, 0), (-3, 0), (-4, 0), None, (1, -1), (0, -1), (-1, -1), (-2, -1), (-3, -1)], [(2, -1)], 0x0195),
}
# Figures 12 and 13: ("r", x, y) is a pixel of the reference bitmap, ("c", x, y) of the coded one.
REFINEMENT = {
    0: ([("r", 1, 1), ("r", 0, 1), ("r", -1, 1), ("r", 1, 0), ("r", 0, 0), ("r", -1, 0), ("r", 1, -1), ("r", 0, -1),
         "ref-at", ("c", -1, 0), ("c", 1, -1), ("c", 0, -1), "cur-at"], 0x0010),
    1: ([("r", 1, 1), ("r", 0, 1), ("r", 1, 0), ("r", 0, 0), ("r", -1, 0), ("r", 0, -1), ("c", -1, 0), ("c", 1, -1),
         ("c", 0, -1), ("c", -1, -1)], 0x0008),
}
OR, AND, XOR, XNOR, REPLACE = range(5)


class ArithmeticEncoder:
    """Annex E's encoder; finish() ends the data with the marker FF AC."""

    def __init__(self):
        self.a, self.c, self.ct, self.out, self.states = 0x8000, 0, 12, bytearray(1), {}

    def encode(self, bit, context):
        index, mps = self.states.get(context, (0, 0))
        qe, next_mps, next_lps, switch = QE[index]
        self.a -= qe
        if bit == mps:
            if self.a & 0x8000:
                self.c += qe
                return
            if self.a < qe:
                self.a = qe
            else:
                self.c += qe
            self.states[context] = (next_mps, mps)
        else:
            if self.a < qe:
                self.c += qe
            else:
                self.a = qe
            self.states[context] = (next_lps, mps ^ switch)
        while True:
            self.a <<= 1
            self.c <<= 1
            self.ct -= 1
            if self.ct == 0:
                self.byte_out()
            if self.a & 0x8000:
                return

    def byte_out(self):
        if self.out[-1] != 0xFF and self.c >= 0x8000000:
            self.out[-1] += 1
            self.c &= 0x7FFFFFF
        if self.out[-1] == 0xFF:
            self.out.append(self.c >> 20)
            self.c &= 0xFFFFF
            self.ct = 7
        else:
            self.out.append(self.c >> 19)
            self.c &= 0x7FFFF
            self.ct = 8

    def finish(self):
        limit = self.c + self.a
        self.c |= 0xFFFF
        if self.c >= limit:
            self.c -= 0x8000
        for _ in range(2):
            self.c <<= self.ct
            self.byte_out()
        if self.out[-1] == 0xFF:
            self.out.pop()
        return bytes(self.out[1:]) + b"\xff\xac"


def integer(encoder, name, value):
    """Annex A.2: a value of the integer coder called name, None for out of band."""
    size = abs(value or 0)
    base, prefix, width = next(line for line in ((0, "0", 2), (4, "10", 4), (20, "110", 6), (84, "1110", 8),
                                                 (340, "11110", 12), (4436, "11111", 32))
                               if size < line[0] + (1 << line[2]))
    previous = 1
    for bit in map(int, f"{int(value is None or value < 0)}{prefix}{size - base:0{width}b}"):
        encoder.encode(bit, (name, previous))
        previous = previous << 1 | bit if previous < 256 else (previous << 1 | bit) & 511 | 256


# Annex B's lines the Huffman functions below need: the first value, the prefix and the range's length in bits.
HUFFMAN = {
    1: ((0, "0", 4), (16, "10", 8), (272, "110", 16)),
    2: ((0, "0", 0), (1, "10", 0), (2, "110", 0), (3, "1110", 3), (11, "11110", 6)),
    4: ((1, "0", 0), (2, "10", 0), (3, "110", 0), (4, "1110", 3), (12, "11110", 6)),
    6: ((0, "00", 7), (128, "010", 7), (256, "011", 8)),
    11: ((1, "0", 0), (2, "10", 1), (4, "1100", 0)),
    15: ((-8, "111100", 2), (-4, "11100", 1), (-2, "1100", 0), (-1, "100", 0), (0, "0", 0), (1, "101", 0),
         (2, "1101", 0), (3, "11101", 1), (5, "111101", 2)),
}
OUT_OF_BAND = {2: "111111", 8: "01"}


class BitWriter:
    def __init__(self):
        self.bits = ""

    def code(self, table, value):
        first, prefix, width = next(line for line in HUFFMAN[table] if line[0] <= value < line[0] + (1 << line[2]))
        self.bits += prefix + (f"{value - first:0{width}b}" if width else "")

    def data(self, data):
        """The bytes, from the next byte boundary on."""
        self.bits += "0" * (-len(self.bits) % 8) + "".join(f"{byte:08b}" for byte in data)

    def finish(self):
        self.data(b"")
        return bytes(int(self.bits[i:i + 8], 2) for i in range(0, len(self.bits), 8))


def pixel(bitmap, x, y):
    return bitmap[y][x] if 0 <= y < len(bitmap) and 0 <= x < len(bitmap[y]) else 0


def generic(bitmap, template, at=None, typical=False, skip=None, coder=None):
    """6.2.5: the bitmap's arithmetic data, or, into a coder that goes on, nothing."""
    pixels, nominal, typical_context = TEMPLATES[template]
    at = iter(at or nominal)
    pixels = [p or next(at) for p in pixels]
    encoder = coder or ArithmeticEncoder()
    previous_typical = 0
    for y, row in enumerate(bitmap):
        if typical:
            same = int(row == (bitmap[y - 1] if y else [0] * len(row)))
            encoder.encode(same ^ previous_typical, typical_context)
            previous_typical = same
            if same:
                continue
        for x, bit in enumerate(row):
            if skip and skip[y][x]:
                continue
            encoder.encode(bit, sum(pixel(bitmap, x + dx, y + dy) << i for i, (dx, dy) in enumerate(pixels)))
    return None if coder else encoder.finish()


def refinement(bitmap, reference, template, at=((-1, -1), (-1, -1)), typical=False, dx=0, dy=0):
    """6.3.5: the bitmap coded against the reference, whose pixel (x - dx, y - dy) is under the coded (x, y)."""
    pixels, typical_context = REFINEMENT[template]
    pixels = [("c", *at[0]) if p == "cur-at" else ("r", *at[1]) if p == "ref-at" else p for p in pixels]
    encoder = ArithmeticEncoder()
    previous_typical = 0

    def around(x, y):
        return {pixel(reference, x - dx + i, y - dy + j) for i in (-1, 0, 1) for j in (-1, 0, 1)}

    for y, row in enumerate(bitmap):
        predicted = [around(x, y) for x in range(len(row))]
        on = int(typical and all(len(p) > 1 or row[x] in p for x, p in enumerate(predicted)))
        if typical:
            encoder.encode(on ^ previous_typical, typical_context)
            previous_typical = on
        for x, bit in enumerate(row):
            if on and len(predicted[x]) == 1:
                continue
            context = 0
            for i, (plane, px, py) in enumerate(pixels):
                value = pixel(bitmap, x + px, y + py) if plane == "c" else pixel(reference, x - dx + px, y - dy + py)
                context |= value << i
            encoder.encode(bit, context)
    return encoder.finish()


# ------------------------------------------------------------------ segments

def region(width, height, x=0, y=0, operator=OR):
    return struct.pack(">IIIIB", width, height, x, y, operator)


def at_bytes(at):
    return b"".join(struct.pack(">bb", x, y) for x, y in at)


def page_information(number, width, height, page=1, black=False, operator=OR, override=True, stripe=None):
    """The page's flags are lossless, its default pixel and operator, and the operator override."""
    flags = 1 | (4 if black else 0) | operator << 3 | (0x40 if override else 0)
    striping = 0 if stripe is None else 0x8000 | stripe
    return Segment(number, PAGE_INFORMATION, page, [], struct.pack(">IIIIBH", width, height, 0, 0, flags, striping))


def generic_region(number, bitmap, template, page=1, at=None, typical=False, x=0, y=0, operator=OR, kind=38):
    flags = template << 1 | (8 if typical else 0)
    data = region(len(bitmap[0]), len(bitmap), x, y, operator) + bytes([flags])
    return Segment(number, kind, page, [], data + at_bytes(at or TEMPLATES[template][1])
                   + generic(bitmap, template, at, typical))


def refinement_region(number, bitmap, reference, template, refs, page=1, at=((-1, -1), (-1, -1)), typical=False,
                      x=0, y=0, operator=REPLACE, kind=42):
    data = region(len(bitmap[0]), len(bitmap), x, y, operator) + bytes([template | (2 if typical else 0)])
    data += at_bytes(at) if template == 0 else b""
    return Segment(number, kind, page, refs, data + refinement(bitmap, reference, template, at, typical))


def pattern_dictionary(number, patterns, template, page=1):
    """7.4.4: the patterns side by side in one generic region whose first adaptive pixel is a pattern's width left."""
    width, height = len(patterns[0][0]), len(patterns[0])
    joined = [[bit for pattern in patterns for bit in pattern[y]] for y in range(height)]
    at = [(-width, 0), *TEMPLATES[0][1][1:]] if template == 0 else [(-width, 0)]
    data = struct.pack(">BBBI", template << 1, width, height, len(patterns) - 1)
    return Segment(number, 16, page, [], data + generic(joined, template, at))


def halftone_region(number, values, count, template, refs, size, offset=(0, 0), vector=(0, 0), page=1, operator=OR,
                    black=False, kind=22, skip=None):
    """7.4.5: values is the grid of pattern indices, coded in Gray code, the highest plane first (Annex C). offset and
    vector are in 1/256 pixel."""
    encoder = ArithmeticEncoder()
    planes = (count - 1).bit_length()
    for plane in range(planes - 1, -1, -1):
        generic([[(v ^ v >> 1) >> plane & 1 for v in row] for row in values], template, None, False, skip, encoder)
    flags = template << 1 | (8 if skip else 0) | operator << 4 | (0x80 if black else 0)
    data = region(*size) + struct.pack(">BIIiiHH", flags, len(values[0]), len(values), *offset, *vector)
    return Segment(number, kind, page, refs, data + encoder.finish())


def huffman_symbol(number, symbol, page=1):
    """7.4.2: a Huffman dictionary (tables B.4, B.2 and B.1) of one symbol, 11 to 74 wide and 4 to 11 high, its
    collective bitmap uncompressed."""
    writer = BitWriter()
    writer.code(4, len(symbol))
    writer.code(2, len(symbol[0]))
    writer.bits += OUT_OF_BAND[2]
    writer.code(1, 0)
    writer.data(packed(symbol)[2])
    for run in (0, 1):
        writer.code(1, run)
    return Segment(number, 0, page, [], struct.pack(">HII", 1, 1, 1) + writer.finish())


def huffman_refined_text(number, bitmap, symbol, template, refs, size, s, refine=(0, 0), page=1):
    """7.4.3: a Huffman text region (tables B.6, B.8, B.11, B.15 and B.1) of one instance, whose symbol, the only one,
    is refined to the bitmap: its top left at (s, 0), refine its reference's X and Y offsets [RDX, RDY]."""
    wider, taller = len(bitmap[0]) - len(symbol[0]), len(bitmap) - len(symbol)
    writer = BitWriter()
    # The symbol identifiers' own table: run code 1 has a one-bit code, and the only symbol a code of length 1.
    writer.bits = "".join("0001" if n == 1 else "0000" for n in range(35)) + "0"
    writer.data(b"")
    writer.code(11, 1)
    writer.code(11, 1)
    writer.code(6, s)
    writer.bits += "01"
    for value in (wider, taller, *refine):
        writer.code(15, value)
    # Table 12: the reference lies half the growth, rounded down, from the refined bitmap's corner.
    data = refinement(bitmap, symbol, template, dx=wider // 2 + refine[0], dy=taller // 2 + refine[1])
    writer.code(1, len(data))
    writer.data(data)
    writer.bits += OUT_OF_BAND[8]
    header = region(*size) + struct.pack(">HH", 0x0013 | template << 15, 0x1540)
    header += b"" if template else at_bytes(((-1, -1), (-1, -1)))
    return Segment(number, 6, page, refs, header + struct.pack(">I", 1) + writer.finish())


def end_of_page(number, page=1):
    return Segment(number, END_OF_PAGE, page)


def end_of_file(number):
    return Segment(number, END_OF_FILE, 0)


def packed(bitmap):
    """The bitmap as jbig2_reference's (width, height, rows)."""
    width = len(bitmap[0])
    rows = b"".join(int("".join(map(str, row)) + "0" * (-width % 8), 2).to_bytes((width + 7) // 8, "big")
                    for row in bitmap)
    return width, len(bitmap), rows
