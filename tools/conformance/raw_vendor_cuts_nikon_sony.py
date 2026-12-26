"""The recipes of conformance/raw-vendor-nikon-sony (raw_vendor_cut.py)."""

import struct

import raw_vendor_tiff
from raw_vendor_cut import BLOCK, drop_previews, packed_rows, tiff_rows, tile_rows

SUB_IFDS, PRIVATE_DATA = 330, 50740


def note_preview_rows(rows):
    """The Nikon 1 cameras: the maker's note names a preview of a megabyte that no directory does."""

    def recipe(cut):
        tiff_rows(rows, slack=1.5)(cut)
        note = raw_vendor_tiff.Tiff(cut.data, cut.data.index(b"Nikon\0\2") + 10)
        pointer = note.directory(note.first)[0][17]
        entries = note.directory(note.values(pointer)[0])[0]
        cut.drop(note.base + note.values(entries[513])[0], note.values(entries[514])[0])

    return recipe


def z6_rows(rows):
    """The Z 6 has a second picture of 758x505 with the sensor's compression, which would be larger than the cut one."""

    def recipe(cut):
        raw, tiff, _ = tiff_rows(rows, slack=1.5)(cut)
        for entries in tiff.every_directory():
            if 257 in entries and entries[257].offset != raw[257].offset:
                tiff.patch(entries[257], min(tiff.values(entries[257])[0], 1))

    return recipe


def a100_rows(rows):
    """The DSLR-A100: no directory describes its picture. The entry for one holds the samples' offset, and a block of
    Minolta's their height. The samples are stored column by column, so that fewer rows are the start of the stream."""

    def recipe(cut):
        tiff = raw_vendor_tiff.Tiff(cut.data)
        first = drop_previews(cut, tiff)[0]
        offset = tiff.values(first[SUB_IFDS])[0]
        block = struct.unpack("<I", tiff.bytes(first[PRIVATE_DATA]))[0]
        at, end = block + 8, block + 8 + struct.unpack_from("<I", cut.data, block + 4)[0]
        while cut.data[at:at + 4] != b"\0PRD":
            at += 8 + struct.unpack_from("<I", cut.data, at + 4)[0]
            if at >= end:
                raise ValueError("no PRD part")
        height = struct.unpack_from("<H", cut.data, at + 16)[0]
        length = len(cut.data) - offset
        cut.drop(offset, length)
        cut.keep(offset, length * rows * 3 // (2 * height) + BLOCK)
        struct.pack_into("<H", cut.data, at + 16, rows)
        # LibRaw takes the preview's size when that is the larger one.
        tiff.patch(first[257], rows // 2)

    return recipe


RECIPES = {
    "nikon-d3-lossy-type-2-split-curve": tiff_rows(48),
    "nikon-d3-lossless-14-bits": tiff_rows(24, slack=1.5),
    "nikon-z-6": z6_rows(32),
    "nikon-d780-12-bits": tiff_rows(32, slack=1.5),
    "nikon-d6": packed_rows(24),
    "nikon-d6-14-bits-packed": packed_rows(24),
    "nikon-d100": packed_rows(32),
    "nikon-d1x": tiff_rows(48, slack=1.5),
    "nikon-1-v1": note_preview_rows(24),
    "nikon-coolpix-p330": packed_rows(24),
    "nikon-coolpix-p7700": packed_rows(24),
    "nikon-coolpix-a1000": packed_rows(24),
    "sony-dslr-a100": a100_rows(32),
    "sony-dslr-a700": packed_rows(48),
    "sony-ilce-7s": packed_rows(48),
    "sony-ilce-1m2-lossless": tile_rows(512, 512),
    "sony-dsc-r1": packed_rows(24),
}
