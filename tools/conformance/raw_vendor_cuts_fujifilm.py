"""The recipes of conformance/raw-vendor-fujifilm: uncompressed RAF files (raw_vendor_cut.py)."""

import struct

from raw_vendor_tiff import Tiff

SOF = {0xC0, 0xC1, 0xC2, 0xC3}


def directory(data):
    """{tag: (offset, length)} of the big-endian directory of the file's first picture."""
    at = struct.unpack_from(">I", data, 0x5C)[0]
    count, at, found = struct.unpack_from(">I", data, at)[0], at + 4, {}
    for _ in range(count):
        tag, length = struct.unpack_from(">HH", data, at)
        found[tag] = (at + 4, length)
        at += 4 + length
    return found


def drop_jpeg(cut):
    """Leaves out the camera's JPEG from behind its frame header on. Its Exif segment names the camera; a segment of a
    declared length below 2, which no camera writes, is an error."""
    data = cut.data
    start, length = struct.unpack_from(">II", data, 0x54)
    at = start + 2
    while True:
        lead, marker, size = struct.unpack_from(">BBH", data, at)
        if lead != 0xFF or size < 2 or at + 2 + size > start + length:
            raise ValueError(f"the JPEG's segment at {at} is damaged")
        at += 2 + size
        if marker in SOF:
            break
    cut.drop(at, start + length - at)


def strip(rows, lit, stored=True):
    """A RAF with a TIFF structure: its height and its strip's length say `rows` rows, and so does the height of the lit part,
    number `lit` of table 0xC000, to which a reader would stretch the picture. stored: whether the stored height of
    Fujifilm's directory changes too; not where a reader knows the lit part by it."""

    def recipe(cut):
        data = cut.data
        drop_jpeg(cut)
        base = struct.unpack_from(">I", data, 0x64)[0]
        tiff = Tiff(data, base)
        entries, _ = tiff.directory(tiff.first)
        raw, _ = tiff.directory(tiff.values(entries[0xF000])[0])
        height, length = tiff.values(raw[0xF002])[0], tiff.values(raw[0xF008])[0]
        if length % height:
            raise ValueError(f"a strip of {length} bytes is not {height} equal rows")
        tiff.patch(raw[0xF002], rows)
        tiff.patch(raw[0xF008], length // height * rows)
        found = directory(data)
        if struct.unpack_from("<I", data, found[0xC000][0] + 4 * lit)[0] != height:
            raise ValueError(f"number {lit} of the table is not the height")
        struct.pack_into("<I", data, found[0xC000][0] + 4 * lit, rows)
        if stored:
            struct.pack_into(">H", data, found[0x100][0], rows)
        # A reader looks no further than the first pair of the table that can be a size.
        place, size = found[0xC000]
        cut.drop(place + 64, size - 64)
        # Zeros between the JPEG and the directory.
        behind = sum(struct.unpack_from(">II", data, 0x54))
        gap = data[behind:struct.unpack_from(">I", data, 0x5C)[0]]
        if not any(gap):
            cut.drop(behind, len(gap))
        start = base + tiff.values(raw[0xF007])[0]
        cut.drop(start, len(data) - start)
        cut.keep(start, length // height * rows)

    return recipe


def words(*bands):
    """A RAF whose data are 16-bit words and nothing else, at its own size: LibRaw refuses a SuperCCD of a few rows, whose
    turned picture is much larger than its samples. Each band is a first row and a number of rows that stay; the others
    are black, so that their zeros need no place in the cut."""

    def recipe(cut):
        data = cut.data
        drop_jpeg(cut)
        height, width = struct.unpack_from(">HH", data, directory(data)[0x100][0])
        start, stride = struct.unpack_from(">I", data, 0x64)[0], width * 2
        kept = {row: bytes(data[start + row * stride:start + (row + rows) * stride]) for row, rows in bands}
        if max(row + rows for row, rows in bands) > height:
            raise ValueError(f"the picture has {height} rows")
        cut.drop(start, len(data) - start)
        data[start:start + height * stride] = bytes(height * stride)
        for row, samples in kept.items():
            data[start + row * stride:start + row * stride + len(samples)] = samples
            cut.keep(start + row * stride, len(samples))

    return recipe


RECIPES = {
    "fujifilm-x-t10": strip(24, lit=2, stored=False),
    "fujifilm-x-pro1": strip(24, lit=1),
    "fujifilm-finepix-s5000": words((0, 24), (1072, 16), (2144, 16)),
    "fujifilm-finepix-s2pro": words((16, 16), (1088, 8), (2176, 16)),
}
