"""The recipes of conformance/raw-vendor-canon (raw_vendor_cut.py). LibRaw refuses a picture of fewer than 22 lit rows."""

import struct

from raw_vendor_cut import BLOCK, drop_previews
from raw_vendor_tiff import Tiff

EXIF, MAKER_NOTE = 0x8769, 0x927C
EARLY_STREAM, ASPECT_INFO, SENSOR_INFO = 0x81, 0x9A, 0xE0


def maker_note(tiff, directories):
    exif = next(tiff.directory(tiff.values(entries[EXIF])[0])[0] for entries in directories if EXIF in entries)
    return tiff.directory(exif[MAKER_NOTE].offset)[0]


def shorten(cut, offset, length, rows):
    """Has the lossless JPEG frame at offset state `rows` rows and keeps that share of its bytes and a half more: the first
    rows of a picture need not be the average ones."""
    frame = cut.data.index(b"\xff\xc3", offset, offset + 4096)
    height = struct.unpack_from(">H", cut.data, frame + 5)[0]
    struct.pack_into(">H", cut.data, frame + 5, rows)
    cut.drop(offset, length)
    cut.keep(offset, int(length * rows / height * 1.5) + BLOCK)


def cr2(rows, slices=None, sensor=None, aspect=None):
    """A CR2 whose JPEG frame states `rows` rows; one of four components holds two rows of the picture in each. Its slices
    then fill the picture in another order than the camera's.

    slices: tag 50752 anew, for a frame that LibRaw folds: it halves a width of over four times the height.
    sensor: the height, left, top, right and bottom the maker note states of the sensor, whose size counts only when it is the
    picture's. aspect: the height of the chosen part."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        directories = drop_previews(cut, tiff)
        raw = next(entries for entries in directories if 0xC640 in entries)
        start = tiff.values(raw[273])[0]
        for entries in directories:
            if entries is not raw and 273 in entries and 279 in entries:
                # Bytes that no directory names follow the last strip before the picture.
                offset = tiff.values(entries[273])[0]
                cut.drop(offset, start - offset)
                # The largest directory is the picture's; the camera's RGB thumbnail is larger than so few rows.
                if 256 in entries:
                    tiff.patch(entries[256], 1)
        shorten(cut, start, tiff.values(raw[279])[0], rows)
        if slices:
            tiff.patch(raw[0xC640], *slices)
        note = maker_note(tiff, directories)
        if sensor:
            height, *edges = sensor
            values = tiff.values(note[SENSOR_INFO])
            tiff.patch(note[SENSOR_INFO], *values[:2], height, *values[3:5], *edges)
        if aspect:
            tiff.patch(note[ASPECT_INFO], *tiff.values(note[ASPECT_INFO])[:2], aspect)

    return recipe


def early(rows):
    """The TIFF of an EOS-1D, whose maker note alone names the stream; its frame holds two rows of the picture in each."""

    def recipe(cut):
        tiff = Tiff(cut.data)
        directories = drop_previews(cut, tiff)
        for entries in directories:
            cut.drop(tiff.values(entries[273])[0], tiff.values(entries[279])[0])
        offset = tiff.values(maker_note(tiff, directories)[EARLY_STREAM])[0]
        shorten(cut, offset, len(cut.data) - offset, rows)

    return recipe


def heap_records(data, start, length):
    """{type: (offset, length)} of a CIFF heap and the heaps in it."""
    table = start + struct.unpack_from("<I", data, start + length - 4)[0]
    found = {}
    for i in range(struct.unpack_from("<H", data, table)[0]):
        kind, size, offset = struct.unpack_from("<HII", data, table + 2 + 10 * i)
        if kind & 0x3800 in (0x2800, 0x3000):
            found.update(heap_records(data, start + offset, size))
        elif not kind & 0xC000:
            found[kind] = (start + offset, size)
    return found


def crw(rows):
    """A CRW of `rows` rows, a multiple of eight. The low bits of all rows come before the compressed samples, so those move
    down to where they start after the low bits of a few. The records of the size and of the sensor
    state the whole picture as the one to show."""

    def recipe(cut):
        data = cut.data
        start = struct.unpack_from("<I", data, 2)[0]
        records = heap_records(data, start, len(data) - start)
        cut.drop(*records[0x2007])
        sensor = records[0x1031][0]
        width, height = struct.unpack_from("<2H", data, sensor + 2)
        struct.pack_into("<2I", data, records[0x1810][0], width, rows)
        struct.pack_into("<H", data, sensor + 4, rows)
        struct.pack_into("<4H", data, sensor + 10, 0, 0, width, rows)
        offset, length = records[0x2005]
        old, new = (offset + 514 + width * count // 4 for count in (height, rows))
        size = int((offset + length - old) * rows / height * 1.5) + BLOCK
        data[new:new + size] = data[old:old + size]
        cut.drop(offset, length)
        cut.keep(offset, new + size - offset)

    return recipe


SOURCES = [
    {
        "id": "canon-powershot-g12",
        "variant": "colour data stored as bytes",
        "url": "https://raw.pixls.us/getfile.php/1767/nice/Canon%20-%20PowerShot%20G12%20-%20RAW%20(4:3).cr2",
        "sha256": "6f2750c7cb144eee80a91431e2ce8df66dd229c3e1f1453bf80409ca669a8614",
        "size": 10663261,
        "licence": "CC0-1.0",
        "origin": "raw.pixls.us, Canon PowerShot G12, RAW (4:3)",
    },
]

RECIPES = {
    "canon-eos-1d": early(12),
    "canon-eos-5d-mark-ii": cr2(12, slices=(2, 976, 944)),
    "canon-eos-5ds": cr2(14, sensor=(28, 196, 2, 8883, 25), aspect=24),
    "canon-eos-7d": cr2(32, sensor=(32, 0, 0, 3887, 31), aspect=32),
    "canon-eos-40d": cr2(40, sensor=(40, 0, 0, 1943, 39), aspect=32),
    "canon-powershot-g12": cr2(24, slices=(1, 952, 920)),
    "canon-eos-10d": crw(32),
    "canon-eos-d30": crw(32),
}
