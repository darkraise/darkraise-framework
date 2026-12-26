"""The recipes of conformance/raw-vendor-medium: Phase One and Hasselblad (raw_vendor_cut.py)."""

import struct

from raw_vendor_cut import BLOCK
from raw_vendor_tiff import Tiff

DEFECTS, FLOAT_FIELD, RED_AND_BLUE = 0x400, 0x401, 0x40B
FLAT_FIELDS = (FLOAT_FIELD, 0x410, 0x416, RED_AND_BLUE)
BAD_COLUMNS = (131, 137)
# A kind of defect that no reader mends.
NO_DEFECT = 138


class Iiq:
    """The directory of an IIQ file and of its corrections; every number is little-endian in the files cut here."""

    def __init__(self, cut):
        self.data = cut.data
        self.base = cut.data.index(b"IIII", 0, 32)
        self.entries = self.read(self.base + self.number(self.base + 8), 16)
        self.block = self.place(0x110)
        self.corrections = self.read(self.block + self.number(self.block + 8), 12)

    def number(self, at, code="I"):
        return struct.unpack_from("<" + code, self.data, at)[0]

    def read(self, at, size):
        """[(tag, length, value, place of the value)]"""
        found = []
        for i in range(self.number(at)):
            entry = at + 8 + size * i
            value = entry + size - 4
            found.append((self.number(entry), self.number(value - 4), self.number(value), value))
        return found

    def entry(self, tag):
        return next((entry for entry in self.entries if entry[0] == tag), None)

    def value(self, tag):
        return self.entry(tag)[2]

    def place(self, tag):
        return self.base + self.value(tag)

    def patch(self, tag, value):
        struct.pack_into("<I", self.data, self.entry(tag)[3], value)


def iiq(rows, top=None, split=None, stored=None, calibrated=True):
    """An IIQ of `rows` stored rows from the top. top: the first lit row, for a camera with a deep border, and so that of its
    flat fields. split: the row that parts the sensor's halves, so that both are among the rows; the fields of the lower half
    move there. stored: the compressed rows kept, when fewer; the table of the row starts names them again and again.
    calibrated: False leaves the sensor's corrections out.

    Single defects are moved into the rows that are left. Bad columns are made no defect: LibRaw mends them by a rule of its
    own, and the tests judge them by dcraw's."""

    def recipe(cut):
        file = Iiq(cut)
        height, first, middle = file.value(0x109), file.value(0x10B), 0
        split_entry = file.entry(0x224)
        if split_entry:
            middle = split_entry[2]
            if split is not None:
                file.patch(0x224, split)
        new_first = first if top is None else top
        file.patch(0x109, rows)
        file.patch(0x10B, new_first)
        file.patch(0x10D, rows - new_first)

        # The preview of the TIFF around it, which LibRaw would take for the picture if it were the larger one.
        tiff = Tiff(cut.data)
        for entries in tiff.every_directory():
            if 273 in entries and 279 in entries:
                for offset, length in zip(tiff.values(entries[273]), tiff.values(entries[279])):
                    cut.drop(offset, length)
                tiff.patch(entries[257], 1)

        data, length = file.place(0x10F), file.entry(0x10F)[1]
        cut.drop(data, length)
        if file.value(0x10E) == 0:
            cut.keep(data, rows * file.value(0x108) * 2)
        else:
            table = file.place(0x21C)
            starts = [file.number(table + 4 * y) for y in range(height)]
            later = sorted(starts)
            count = stored or rows
            for y in range(rows):
                struct.pack_into("<I", cut.data, table + 4 * y, starts[y % count])
            for start in starts[:count]:
                after = next((other for other in later if other > start), length)
                cut.keep(data + start, after - start + 8)
            for tag in (0x21C, 0x223, 0x25A):
                entry = file.entry(tag)
                if entry:
                    cut.drop(file.base + entry[2] + 4 * rows, entry[1] - 4 * rows)
        for tag in (0x21F, 0x258):
            entry = file.entry(tag)
            if entry:
                cut.drop(file.base + entry[2], entry[1])

        if not calibrated:
            cut.drop(file.block, file.entry(0x110)[1])
            struct.pack_into("<I", cut.data, file.entry(0x110)[3] - 4, 0)
            return
        for tag, size, value, _ in file.corrections:
            at = file.block + value
            if tag == DEFECTS:
                for entry in range(at, at + size - 7, 8):
                    struct.pack_into("<H", cut.data, entry + 2, file.number(entry + 2, "H") % rows)
                    if file.number(entry + 4, "H") in BAD_COLUMNS:
                        struct.pack_into("<H", cut.data, entry + 4, NO_DEFECT)
            elif tag in FLAT_FIELDS:
                field(cut, file, tag, at, size, rows, {first: new_first, middle: split})

    return recipe


def field(cut, file, tag, at, size, rows, moved):
    """Keeps of a flat field the grid rows that the picture's rows meet, after moving it to where the rows are."""
    left, top, wide, high, across, down = struct.unpack_from("<6H", cut.data, at)
    if moved.get(top) is not None:
        top = moved[top]
        struct.pack_into("<H", cut.data, at + 2, top)
    row = -(-wide // across) * (4 if tag == FLOAT_FIELD else 2) * (2 if tag == RED_AND_BLUE else 1)
    met = max(0, -(-(rows - top) // down)) + 1 if top < rows else 0
    if 16 + met * row < size:
        cut.drop(at + 16 + met * row, size - 16 - met * row)


def hasselblad(rows, slack=1.3):
    """A compressed 3FR of `rows` rows. Its strip states the bytes of uncompressed samples, so the file's end counts."""

    def recipe(cut):
        raw, tiff, offset, height = hasselblad_strip(cut)
        cut.drop(offset, len(cut.data) - offset)
        cut.keep(offset, int((len(cut.data) - offset) * rows / height * slack) + BLOCK)
        tiff.patch(raw[257], rows)

    return recipe


def hasselblad_words(rows, blank):
    """A 3FR in words of `rows` rows, of which all but `rows - blank` are made 0: the sensor's border alone is 96 rows."""

    def recipe(cut):
        raw, tiff, offset, _ = hasselblad_strip(cut)
        width = tiff.values(raw[256])[0]
        start = offset + blank * width * 2
        cut.data[offset:start] = bytes(start - offset)
        cut.drop(offset, len(cut.data) - offset)
        cut.keep(start, (rows - blank) * width * 2)
        tiff.patch(raw[257], rows)

    return recipe


def hasselblad_strip(cut):
    """The sensor's directory; leaves out what lies between the first preview and its samples."""
    tiff = Tiff(cut.data)
    directories = tiff.every_directory()
    raw = next(entries for entries in directories if tiff.values(entries[262]) == [32803])
    offset = tiff.values(raw[273])[0]
    preview = tiff.values(directories[0][273])[0]
    cut.drop(preview, offset - preview)
    return raw, tiff, offset, tiff.values(raw[257])[0]


RECIPES = {
    "phase-one-p65plus": iiq(40, split=24),
    "phase-one-p65plus-l": iiq(32, split=17, calibrated=False),
    "phase-one-iq3-100mp": iiq(28, top=2, split=15, stored=16),
    "phase-one-h25": iiq(32, top=3),
    "hasselblad-h3d": hasselblad(28),
    "hasselblad-x1d": hasselblad_words(120, blank=106),
}
