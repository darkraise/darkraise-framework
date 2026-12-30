"""The recipes of conformance/raw-vendor-legacy: Kodak, Leaf, Minolta and Epson (raw_vendor_cut.py)."""

import struct

from raw_vendor_cut import BLOCK, drop_previews, packed_rows
from raw_vendor_tiff import Tiff

SOF3 = 0xC3
LINEAR_TABLE = 2317
LARGE = 256
# A reader takes the largest picture for the sensor's, so the previews beside one of a few rows get fewer.
PREVIEW_ROWS = 8


def shorten_jpeg(data, start, rows):
    """Writes `rows` as the height of the lossless JPEG frame of the stream at `start`."""
    at = start + 2
    while True:
        lead, marker, size = struct.unpack_from(">BBH", data, at)
        if lead != 0xFF or size < 2:
            raise ValueError(f"the JPEG's segment at {at} is damaged")
        if marker == SOF3:
            struct.pack_into(">H", data, at + 5, rows)
            return
        at += 2 + size


def drop_blobs(cut, tiff, entries, wanted=()):
    """Leaves out the long values of a directory, but for the tags in `wanted`."""
    for entry in entries.values():
        if entry.length > LARGE and entry.tag not in wanted:
            cut.drop(entry.offset, entry.length)


def kodak(rows, slack):
    """A DCS camera's file: one strip, compressed row by row. A table of the blocks' places, which no decoder needs, is left
    out, and so are the curves and maps of Kodak's own directory but the one the samples go through."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        directories = drop_previews(cut, tiff)
        raw = max(directories, key=lambda entries: tiff.values(entries[257])[0])
        for entries in directories:
            drop_blobs(cut, tiff, entries, (330, 291))
            cut.drop(tiff.values(entries[273])[0], tiff.values(entries[279])[0])
            if entries is not raw:
                tiff.patch(entries[257], PREVIEW_ROWS)
        for entries in directories:
            if 33424 in entries:
                drop_blobs(cut, tiff, tiff.directory(tiff.values(entries[33424])[0])[0], (LINEAR_TABLE,))
        offset, length = tiff.values(raw[273])[0], tiff.values(raw[279])[0]
        cut.keep(offset, int(length * rows / tiff.values(raw[257])[0] * slack) + BLOCK)
        if tiff.values(raw[259]) == [7]:
            shorten_jpeg(cut.data, offset, rows)
        tiff.patch(raw[257], rows)

    return recipe


def easy_share(rows, start):
    """A KDC of the EasyShare cameras: 12 bits a sample from `start` on, the height in the Exif directory and in Kodak's."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        first = drop_previews(cut, tiff)[0]
        own = tiff.directory(tiff.values(first[65024])[0])[0]
        drop_blobs(cut, tiff, own)
        exif = tiff.directory(tiff.values(first[34665])[0])[0]
        width = tiff.values(own[64019])[0]
        cut.drop(start, len(cut.data) - start)
        cut.keep(start, rows * width * 3 // 2)
        tiff.patch(own[64020], rows)
        tiff.patch(exif[40963], rows)

    return recipe


def dc120(*bands):
    """The DC120, whose size no file states: each band is a first row and a number of rows that stay, and the others are
    black, so that their zeros need no place in the cut."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        raw = max(drop_previews(cut, tiff), key=lambda entries: tiff.values(entries[257])[0])
        start, length = tiff.values(raw[273])[0], tiff.values(raw[279])[0]
        kept = {start + row * 848: bytes(cut.data[start + row * 848:start + (row + rows) * 848]) for row, rows in bands}
        cut.drop(start, length)
        cut.data[start:start + length] = bytes(length)
        for offset, samples in kept.items():
            cut.data[offset:offset + len(samples)] = samples
            cut.keep(offset, len(samples))

    return recipe


def mrw(rows):
    """An MRW: the height in its PRD block, the samples behind all blocks. The camera's preview, which its maker note holds or
    names, is left out."""

    def recipe(cut):
        data = cut.data
        start = struct.unpack_from(">I", data, 4)[0] + 8
        at, blocks = 8, {}
        while at < start:
            length = struct.unpack_from(">I", data, at + 4)[0]
            blocks[bytes(data[at + 1:at + 4])] = at + 8
            at += 8 + length
        height, width = struct.unpack_from(">HH", data, blocks[b"PRD"] + 8)
        stored = data[blocks[b"PRD"] + 16]
        tiff = Tiff(data, blocks[b"TTW"])
        first = tiff.directory(tiff.first)[0]
        exif = tiff.directory(tiff.values(first[34665])[0])[0]
        note = tiff.directory(exif[37500].offset - tiff.base)[0]
        drop_blobs(cut, tiff, note)
        if 0x88 in note:
            cut.drop(tiff.base + tiff.values(note[0x88])[0], tiff.values(note[0x89])[0])
        cut.drop(start, len(data) - start)
        cut.keep(start, rows * width * stored // 8)
        struct.pack_into(">H", data, blocks[b"PRD"] + 8, rows)

    return recipe


def erf(rows):
    """An ERF: equal rows, and a JPEG behind them that the maker note names."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        raw = max(tiff.every_directory(), key=lambda entries: tiff.values(entries[257])[0])
        end = tiff.values(raw[273])[0] + tiff.values(raw[279])[0]
        packed_rows(rows)(cut)
        cut.drop(end, len(cut.data) - end)

    return recipe


def mos(rows):
    """A MOS of one lossless JPEG stream. Of its records the long ones keep their heads only, but for the JPEG preview."""

    def recipe(cut):
        data = cut.data
        tiff = Tiff(data)
        raw = tiff.directory(tiff.first)[0]
        cut.drop(raw[700].offset, raw[700].length)
        at, end = raw[34310].offset, raw[34310].offset + raw[34310].length
        while data[at:at + 4] == b"PKTS" and at < end:
            name, length = struct.unpack_from(">40sI", data, at + 8)
            if length > BLOCK and not name.startswith((b"JPEG_preview_data\0", b"camera_profile\0")):
                cut.drop(at + 52, length)
            at += 52 + length
        height, start, length = (tiff.values(raw[tag])[0] for tag in (257, 324, 325))
        cut.drop(start, len(data) - start)
        cut.keep(start, int(length * rows / height * 1.3) + BLOCK)
        shorten_jpeg(data, start, rows)
        tiff.patch(raw[257], rows)
        tiff.patch(raw[323], rows)

    return recipe


RECIPES = {
    "minolta-dynax-5d": mrw(32),
    "minolta-dimage-5": mrw(32),
    "epson-r-d1": erf(32),
    "kodak-p880": easy_share(32, 77152),
    "kodak-dcs520c": kodak(64, 1.3),
    "kodak-dcs760c": kodak(48, 1.3),
    "kodak-dc120": dc120((0, 64), (480, 32), (944, 32)),
    "leaf-aptus-22": mos(32),
}
