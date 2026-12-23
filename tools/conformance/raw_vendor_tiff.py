"""Reads and patches the TIFF structure of camera files for the vendor raw corpora: raw_vendor_full.py and the cut
recipes. A value is changed in place and never moves, so every offset in a file, those inside maker notes included, stays
right."""

import struct

TYPE_SIZE = {1: 1, 2: 1, 3: 2, 4: 4, 5: 8, 6: 1, 7: 1, 8: 2, 9: 4, 10: 8, 11: 4, 12: 8, 13: 4}
INTEGER = {1: "B", 3: "H", 4: "I", 6: "b", 8: "h", 9: "i", 13: "I"}


class Entry:
    def __init__(self, tag, kind, count, offset):
        self.tag, self.kind, self.count, self.offset = tag, kind, count, offset

    @property
    def length(self):
        return TYPE_SIZE.get(self.kind, 1) * self.count


class Tiff:
    """The directories of a TIFF structure at base inside data, a bytearray."""

    def __init__(self, data, base=0):
        self.data, self.base = data, base
        self.order = "<" if data[base:base + 2] == b"II" else ">"
        self.first = self.number(base + 4, "I")

    def number(self, at, code):
        return struct.unpack_from(self.order + code, self.data, at)[0]

    def directory(self, offset, skip=0):
        """{tag: Entry} and the offset of the next directory. skip: bytes a maker note holds before its count."""
        at = self.base + offset + skip
        count, entries = self.number(at, "H"), {}
        for i in range(count):
            field = at + 2 + 12 * i
            entry = Entry(self.number(field, "H"), self.number(field + 2, "H"), self.number(field + 4, "I"), field + 8)
            if entry.length > 4:
                entry.offset = self.base + self.number(field + 8, "I")
            entries[entry.tag] = entry
        return entries, self.number(at + 2 + 12 * count, "I") if at + 6 + 12 * count <= len(self.data) else 0

    def values(self, entry):
        size = TYPE_SIZE[entry.kind]
        return [self.number(entry.offset + size * i, INTEGER[entry.kind]) for i in range(entry.count)]

    def bytes(self, entry):
        return bytes(self.data[entry.offset:entry.offset + entry.length])

    def patch(self, entry, *values):
        """Overwrites the first values of an integer entry; an entry too short for them is an error."""
        if len(values) > entry.count:
            raise ValueError(f"tag {entry.tag} holds {entry.count} values, not {len(values)}")
        for i, value in enumerate(values):
            struct.pack_into(self.order + INTEGER[entry.kind], self.data, entry.offset + TYPE_SIZE[entry.kind] * i, value)

    def every_directory(self):
        """The first chain and every SubIFD, one level deep, in file order."""
        found, offset = [], self.first
        while offset and len(found) < 64:
            entries, offset = self.directory(offset)
            found.append(entries)
            if 330 in entries:
                found += [self.directory(child)[0] for child in self.values(entries[330])]
        return found


def vc5_directory(path):
    """The TIFF of a GPR and its raw directory, the one of compression 9."""
    with open(path, "rb") as f:
        tiff = Tiff(bytearray(f.read()))
    return tiff, next(entries for entries in tiff.every_directory() if 259 in entries and tiff.values(entries[259]) == [9])


def vc5_tile(path):
    """Where the VC-5 stream of a GPR lies."""
    tiff, raw = vc5_directory(path)
    offset, length = ((324, 325) if 324 in raw else (273, 279))
    return {"offset": tiff.values(raw[offset])[0], "length": tiff.values(raw[length])[0], "width": tiff.values(raw[256])[0],
            "height": tiff.values(raw[257])[0], "pattern": list(tiff.bytes(raw[33422]))}


def gpr_facts(path):
    """What the tags of a GPR state, in the units of its stored samples. `area` and `crop` are left, top, width, height."""
    tiff, raw = vc5_directory(path)
    first = tiff.every_directory()[0]

    def numbers(entries, tag, default):
        entry = entries.get(tag)
        if entry is None:
            return default
        if entry.kind not in (5, 10):
            return tiff.values(entry)
        pairs = struct.unpack_from(tiff.order + ("i" if entry.kind == 10 else "I") * 2 * entry.count, tiff.data, entry.offset)
        return [pairs[i] / pairs[i + 1] for i in range(0, len(pairs), 2)]

    width, height = numbers(raw, 256, None)[0], numbers(raw, 257, None)[0]
    top, left, bottom, right = numbers(raw, 50829, [0, 0, height, width])
    crop = [*numbers(raw, 50719, [0, 0]), *numbers(raw, 50720, [right - left, bottom - top])]
    return {"make": tiff.bytes(first[271]).rstrip(b"\0 ").decode(), "model": tiff.bytes(first[272]).rstrip(b"\0 ").decode(),
            "decoder": "vc5", "rawSize": [width, height], "area": [left, top, right - left, bottom - top], "crop": crop,
            "bits": numbers(raw, 258, None)[0], "pattern": list(tiff.bytes(raw[33422])),
            "blackRepeat": numbers(raw, 50713, [1, 1]), "black": numbers(raw, 50714, [0]), "white": numbers(raw, 50717, None),
            "neutral": numbers(first, 50728, None)}
