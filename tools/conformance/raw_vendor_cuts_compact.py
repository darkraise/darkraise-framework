"""The recipes of conformance/raw-vendor-compact: Panasonic, Olympus, Pentax and Samsung (raw_vendor_cut.py)."""

import struct

from raw_vendor_cut import packed_rows, share, tiff_rows
from raw_vendor_tiff import Tiff

PANASONIC_BLOCK = 0x4000


def without(start, end, recipe):
    """recipe, and without the bytes from start to end: blobs and previews that only a maker note names."""

    def both(cut):
        recipe(cut)
        cut.drop(start, end - start)

    return both


def short_strip(rows, slack):
    """tiff_rows, and a strip that states about the bytes kept: a whole one of 36 MB would do for a far larger picture."""

    def recipe(cut):
        raw, tiff, height = tiff_rows(rows, slack=slack)(cut)
        tiff.patch(raw[279], int(tiff.values(raw[279])[0] * rows / height * slack))

    return recipe


def groups(real, end, rows=436):
    """Samsung's third compression, whose picture LibRaw refuses below 436 rows: `real` rows of the camera, up to `end`
    bytes from the strip's start, and after them rows without a difference, which hold the header's first value in every sample."""

    def empty_row(width, options):
        # Per group: the step stays (lossy, each fourth one), the prediction stays, and a bit says that there are no lengths,
        # or they are stated all the same: zeros at first and then no change.
        lossy, always = not options & 4, options & 1
        bits = "".join(("00" if lossy and group % 4 == 0 else "") + "1"
                       + ("1" if not always else "1" * 8 + "0" * 16 if group == 0 else "0" * 8)
                       for group in range(width // 16))
        words = [int(bits[i:i + 32].ljust(32, "0"), 2) for i in range(0, len(bits), 32)]
        return struct.pack(f"<{len(words)}I", *words).ljust(share(len(words) * 4), b"\0")

    def recipe(cut):
        raw, tiff, _ = tiff_rows(rows, slack=0)(cut)
        start, width = tiff.values(raw[273])[0], tiff.values(raw[256])[0]
        options = cut.data[start + 9]
        if options & 2:
            raise ValueError(f"a stream with the options {options}")
        filled = empty_row(width, options) * (rows - real)
        cut.data[start + end:start + end + len(filled)] = filled
        cut.drop(start, len(cut.data) - start)
        cut.keep(start, end + len(filled))

    return recipe


def rw2(rows, row_bytes=None):
    """A Panasonic file, whose first directory has numbers of its own: the height in tag 3, the samples at tag 280 in whole
    blocks, or without one at tag 273 in rows of row_bytes."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        entries, _ = tiff.directory(tiff.first)
        if 46 in entries:
            cut.drop(entries[46].offset, entries[46].length)
        start = tiff.values(entries[280 if 280 in entries else 273])[0]
        width = tiff.values(entries[2])[0]
        length = rows * row_bytes if row_bytes else share(rows * (width // 14) * 16, PANASONIC_BLOCK)
        cut.drop(start, len(cut.data) - start)
        cut.keep(start, length)
        tiff.patch(entries[3], rows)
        if row_bytes:
            tiff.patch(entries[279], length)

    return recipe


def interlaced(rows, row_bytes, field=2048):
    """An ORF of all even rows and then all odd ones, which start at a multiple of `field` bytes from the first: the odd rows
    move up to where they belong with fewer rows. The camera's directory leaves out the last row; the cut's does not."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        entries, _ = tiff.directory(tiff.first)
        start = tiff.values(entries[273])[0]
        half = (tiff.values(entries[257])[0] + 1) // 2
        old, new = (start + share(count * row_bytes, field) for count in (half, rows // 2))
        cut.data[new:new + rows // 2 * row_bytes] = cut.data[old:old + rows // 2 * row_bytes]
        cut.drop(start, len(cut.data) - start)
        cut.keep(start, new - start + rows // 2 * row_bytes)
        tiff.patch(entries[257], rows)

    return recipe


def words(rows):
    """An ORF of 16-bit words in many strips that follow each other."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        entries, _ = tiff.directory(tiff.first)
        start, width = tiff.values(entries[273])[0], tiff.values(entries[256])[0]
        cut.drop(start, len(cut.data) - start)
        cut.keep(start, rows * width * 2)
        tiff.patch(entries[257], rows)
        # A decoder tells words from compressed samples by a first strip of less than a seventh of a byte a sample.
        tiff.patch(entries[279], *[1] * entries[279].count)

    return recipe


SOURCES = [
    {
        "id": "pentax-ist-ds",
        "variant": "packed 12 bits as TIFF compression 32773",
        "url": "https://raw.pixls.us/getfile.php/4392/nice/Pentax%20-%20%2Aist%20DS%20-%2012bit%2012bit%20uncompressed%20(3:2).pef",
        "sha256": "27809a7d252d515685ed4e6091b70ab25348502baeb75db03ce7b4f1d9549b76",
        "size": 10287201,
        "licence": "CC0-1.0",
        "origin": "raw.pixls.us, Pentax *ist DS, 12bit uncompressed (3:2)",
    },
    {
        "id": "pentax-k-3-ii",
        "variant": "Huffman, 14 bits, covered columns on both sides",
        "url": "https://raw.pixls.us/getfile.php/1364/nice/Pentax%20-%20K-3%20II%20-%2014bit%20(3:2).PEF",
        "sha256": "bc188a34fa4f7d9a29ba0636f8e6a94f700d300ca29a3f4e0a0a83b3ce830b0f",
        "size": 38377846,
        "licence": "CC0-1.0",
        "origin": "raw.pixls.us, Pentax K-3 II, 14bit (3:2)",
    },
]

RECIPES = {
    "pentax-k10d": tiff_rows(48),
    "pentax-k-1-mark-ii": without(78048, 161490, tiff_rows(40, slack=1.1)),
    "pentax-k-3-ii": without(17554, 152482, short_strip(24, slack=1.1)),
    "pentax-ist-d": packed_rows(24),
    "pentax-ist-ds": packed_rows(24),
    "olympus-e-pm2": without(20960, 1458176, tiff_rows(32, slack=1.3)),
    "olympus-c5060wz": interlaced(32, 3912),
    "olympus-e-10": words(24),
    "samsung-nx300": without(60000, 881501, tiff_rows(32, slack=1.3)),
    "samsung-nx-mini": without(50000, 319298, tiff_rows(40, slack=1.15)),
    "samsung-nx500": without(60000, 423773, groups(24, 97488)),
    "samsung-nx500-compression-32773-lossle": without(60000, 427917, groups(8, 54480)),
    "samsung-nx10": without(40000, 107898, packed_rows(32)),
    "panasonic-dmc-lx7": rw2(48),
    "panasonic-dmc-gf1": rw2(32),
    "panasonic-dmc-fz8": rw2(32, 5008),
}
