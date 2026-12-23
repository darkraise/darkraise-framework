"""The recipes of conformance/raw-vendor-canon (raw_vendor_cut.py)."""

import struct

from raw_vendor_cut import BLOCK, drop_previews
from raw_vendor_tiff import Tiff


def cr2(rows):
    """A CR2 whose JPEG frame states `rows` rows; one of four components holds two rows of the picture in each. Its slices
    then fill the picture in another order than the camera's. LibRaw wants more rows than the sensor's top margin."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        directories = drop_previews(cut, tiff)
        raw = next(entries for entries in directories if 0xC640 in entries)
        for entries in directories:
            if entries is not raw and 273 in entries and 279 in entries:
                cut.drop(tiff.values(entries[273])[0], tiff.values(entries[279])[0])
        offset, length = tiff.values(raw[273])[0], tiff.values(raw[279])[0]
        frame = cut.data.index(b"\xff\xc3", offset, offset + 4096)
        height = struct.unpack_from(">H", cut.data, frame + 5)[0]
        struct.pack_into(">H", cut.data, frame + 5, rows)
        cut.drop(offset, length)
        cut.keep(offset, int(length * rows / height * 2) + BLOCK)

    return recipe


RECIPES = {
    "canon-eos-5d-mark-ii": cr2(32),
}
