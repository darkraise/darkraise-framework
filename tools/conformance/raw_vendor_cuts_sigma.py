"""The recipes of conformance/raw-vendor-sigma: Sigma's X3F (raw_vendor_cut.py).

The SD14 stores each row on its own, and the DP1 its three planes one after the other, row after row: their cuts are the
camera's own bytes with fewer rows. The Merrills' and Quattros' planes take much more. Their cuts leave out of each plane the
codes of the other rows and columns, and the codes that stay follow each other. Only the first two samples of the first two
rows are coded anew, for a row starts from those of the row two above it. The Quattro keeps its columns, by whose number the
reference knows the camera.

The camera's settings (CAMF) take up to 4.6 MB. A cut keeps the entries that state levels, areas and colours, scrambled again
in the camera's own way, and their KeepImageArea says what the cut has of the sensor."""

import struct

ALIGNMENT = 16
HEADER, DIRECTORY_HEADER, DIRECTORY_ENTRY = 28, 12, 12
COLUMNS, ROWS = 16, 20
QUATTRO = (0x23, 0x25, 0x27)
KEPT = {"ImageDepth", "CAMERAID", "WhiteBalance", "ActiveImageArea", "DarkShieldTop", "DarkShieldBottom", "DarkShieldColRange",
        "KeepImageArea", "SaturationLevel", "RawSaturationLevel", "SensorAdjustmentGainFact", "TempGainFact",
        "FNumberGainFact"}
LISTS = {"WhiteBalanceGains", "WhiteBalanceColorCorrections", "DP1_WhiteBalanceGains", "DP1_WhiteBalanceColorCorrections",
         "WhiteBalanceIlluminants", "WhiteBalanceCorrections"}


def u32(data, offset):
    return struct.unpack_from("<I", data, offset)[0]


class Bits:
    """The bits of a stream, first the highest of each byte; `value` holds 64 KiB of them at a time."""

    CHUNK = 1 << 16

    def __init__(self, data, offset):
        self.data, self.next, self.value, self.count = data, offset, 0, 0

    def peek(self, count):
        while self.count < count:
            self.value = (self.value & (1 << self.count) - 1) << 32 | int.from_bytes(self.data[self.next:self.next + 4], "big")
            self.next, self.count = self.next + 4, self.count + 32
        return self.value >> self.count - count & (1 << count) - 1

    def take(self, count):
        bits = self.peek(count)
        self.count -= count
        return bits


class Writer:
    def __init__(self):
        self.data, self.held, self.count = bytearray(), 0, 0

    def put(self, bits, count):
        self.held, self.count = self.held << count | bits, self.count + count
        whole = self.count >> 3
        if whole:
            self.count &= 7
            self.data += (self.held >> self.count).to_bytes(whole, "big")
            self.held &= (1 << self.count) - 1

    def finish(self):
        self.put(0, -self.count % 8)
        return bytes(self.data)


class Codes:
    """The table at `offset`: pairs of a length and a code, whose place is the bits of the difference after the code."""

    def __init__(self, data, offset):
        self.pairs, self.direct = [], [None] * 256
        while data[offset]:
            length, code = data[offset], data[offset + 1]
            for i in range(code, code + (1 << 8 - length)):
                self.direct[i] = (length, len(self.pairs))
            self.pairs.append((code >> 8 - length, length))
            offset += 2
        self.end = offset + 2

    def copy(self, bits, out, count):
        """Moves count codes and their differences."""
        for _ in range(count):
            length, size = self.direct[bits.peek(8)]
            out.put(bits.take(length + size), length + size)

    def skip(self, bits, count):
        for _ in range(count):
            bits.take(sum(self.direct[bits.peek(8)]))

    def take(self, bits):
        """The next difference."""
        length, size = self.direct[bits.peek(8)]
        bits.take(length)
        number = bits.take(size) if size else 0
        return number if size == 0 or number >> size - 1 else number - (1 << size) + 1

    def put(self, out, difference):
        size = abs(difference).bit_length()
        out.put(*self.pairs[size])
        out.put(difference if difference >= 0 else difference + (1 << size) - 1, size)


def sections(data):
    """(identifier, type of an image, offset, size, the size's place in the directory) of each section."""
    directory = u32(data, len(data) - 4)
    for i in range(u32(data, directory + 8)):
        place = directory + DIRECTORY_HEADER + i * DIRECTORY_ENTRY
        offset, size = u32(data, place), u32(data, place + 4)
        name = bytes(data[offset:offset + 4])
        yield name, u32(data, offset + 8) if name == b"SECi" else None, offset, size, place + 4


def raw_section(data):
    return next((offset, size, place) for _, kind, offset, size, place in sections(data) if kind in (1, 3))


def key_stream(key, count):
    for _ in range(count):
        key = (key * 1597 + 51749 & 0xFFFFFFFF) % 244944
        part = key * 301593171 >> 24 & 0xFFFFFFFF
        yield (((key << 8) - part & 0xFFFFFFFF) >> 1) + part >> 17 & 0xFF


def entries(settings):
    """(name, the entry's place, its bytes) of the unscrambled settings."""
    at = 0
    while at + 20 <= len(settings) and settings[at:at + 4] in (b"CMbP", b"CMbT", b"CMbM"):
        size, name = u32(settings, at + 8), u32(settings, at + 12)
        entry = settings[at:at + size]
        yield bytes(entry[name:entry.index(0, name)]).decode("latin-1"), at, entry
        at += size


def matrix_values(entry):
    """Where the entry's numbers start."""
    return u32(entry, u32(entry, 16) + 8)


def keep_area(settings, first, columns, rows):
    """KeepImageArea of the first columns of the rows from `first` on; the numbers' place and their bytes."""
    at, entry = next((at, entry) for name, at, entry in entries(settings) if name == "KeepImageArea")
    place = matrix_values(entry)
    left, top = struct.unpack_from("<2I", entry, place)
    return at + place, struct.pack("<4I", left, top + first, left + columns - 1, top + first + rows - 1)


def names_of(entry):
    """The entries a list names."""
    value = u32(entry, 16)
    base = u32(entry, value + 4)
    for i in range(u32(entry, value)):
        name = base + u32(entry, value + 12 + 8 * i)
        yield bytes(entry[name:entry.index(0, name)]).decode("latin-1")


def fewer_settings(cut, columns, rows, first=0):
    offset, size = next((offset, size) for name, _, offset, size, _ in sections(cut.data) if name == b"SECc")
    kind, decoded_size, start, block = struct.unpack_from("<4I", cut.data, offset + 8)
    data = offset + HEADER
    if kind == 2:
        stream = list(key_stream(u32(cut.data, offset + 24), size - HEADER))
        settings = bytes(byte ^ key for byte, key in zip(cut.data[data:offset + size], stream))
        place, area = keep_area(settings, first, columns, rows)
        for i, byte in enumerate(area):
            cut.data[data + place + i] = byte ^ stream[place + i]
        return

    codes = Codes(cut.data, data)
    settings = bytearray(decode_settings(codes, Bits(cut.data, data + 32), kind, decoded_size, start, block))
    place, area = keep_area(settings, first, columns, rows)
    settings[place:place + len(area)] = area
    all_entries = list(entries(settings))
    wanted = KEPT | LISTS | {name for listed, _, entry in all_entries if listed in LISTS for name in names_of(entry)}
    settings = b"".join(entry for name, _, entry in all_entries if name in wanted)
    packed = encode_settings(codes, settings, kind, start, block)
    struct.pack_into("<I", cut.data, offset + 12, len(settings))
    struct.pack_into("<I", cut.data, data + 28, len(packed))
    cut.data[data + 32:data + 32 + len(packed)] = packed
    cut.drop(offset, size)
    cut.keep(offset, HEADER + 32 + len(packed) + 32)


def predicted(kind, start, block, count, difference):
    """The numbers of the settings; difference(prediction) gives the next one."""
    if kind == 5:
        number = start
        for _ in range(count):
            number = difference(number)
            yield number
        return
    above, last = [[start, start], [start, start]], [0, 0]
    for i in range(count):
        row, column = divmod(i, block)
        side = column & 1
        last[side] = difference(above[row & 1][side] if column < 2 else last[side])
        if column < 2:
            above[row & 1][side] = last[side]
        yield last[side]


def decode_settings(codes, bits, kind, size, start, block):
    def following(prediction):
        return prediction + codes.take(bits)

    if kind == 5:
        return bytes(number & 0xFF for number in predicted(kind, start, block, size, following))
    words = list(predicted(kind, start, block, (size * 2 + 2) // 3, following)) + [0]
    pairs = zip(words[::2], words[1::2])
    return b"".join(((a & 0xFFF) << 12 | b & 0xFFF).to_bytes(3, "big") for a, b in pairs)[:size]


def encode_settings(codes, settings, kind, start, block):
    out = Writer()
    if kind == 5:
        numbers = iter(settings)
        count = len(settings)
    else:
        padded = settings + bytes(-len(settings) % 3)
        triples = [int.from_bytes(padded[i:i + 3], "big") for i in range(0, len(padded), 3)]
        numbers = iter([number for triple in triples for number in (triple >> 12, triple & 0xFFF)])
        count = len(triples) * 2

    def following(prediction):
        number = next(numbers)
        codes.put(out, number - prediction)
        return number

    for _ in predicted(kind, start, block, count, following):
        pass
    return out.finish()


def previews(cut, kept):
    """Leaves the previews out but for their first bytes, where one names the camera."""
    for _, kind, offset, size, _ in sections(cut.data):
        if kind == 2:
            cut.drop(offset + HEADER + kept, size - HEADER - kept)


def coded_rows(rows):
    """The first rows of the SD14's Huffman codes. The table of their places ends the section, and so moves its end."""

    def recipe(cut):
        previews(cut, 0)
        offset, size, place = raw_section(cut.data)
        height = u32(cut.data, offset + ROWS)
        table = offset + size - 4 * height
        start = offset + HEADER + 2048 + 4096
        cut.drop(start, table - start)
        cut.keep(start, u32(cut.data, table + 4 * rows))
        cut.drop(table + 4 * rows, 4 * (height - rows))
        struct.pack_into("<I", cut.data, offset + ROWS, rows)
        struct.pack_into("<I", cut.data, place, size - 4 * (height - rows))
        fewer_settings(cut, u32(cut.data, offset + COLUMNS), rows)

    return recipe


def planes_of(data):
    """(the codes, [(the first byte, bytes)], [(columns, rows)] and the header's place of the sizes) of a raw section."""
    offset, _, _ = raw_section(data)
    columns, rows = struct.unpack_from("<2I", data, offset + COLUMNS)
    at, sizes = offset + HEADER, [(columns, rows)] * 3
    stated = u32(data, offset + 12) in QUATTRO
    if stated:
        sizes = [struct.unpack_from("<2H", data, at + 4 * i) for i in range(3)]
        at += 12
    codes = Codes(data, at + 8)
    at = codes.end + (4 if stated else 0)
    lengths = struct.unpack_from("<3I", data, at)
    planes, at = [], at + 12
    for length in lengths:
        planes.append((at, length))
        at += -(-length // ALIGNMENT) * ALIGNMENT
    return codes, planes, sizes


def plane_rows(rows):
    """The first rows of each plane, whose other bytes are left out in their place."""

    def recipe(cut):
        previews(cut, 0)
        offset, size, _ = raw_section(cut.data)
        codes, planes, sizes = planes_of(cut.data)
        cut.drop(planes[0][0], offset + size - planes[0][0])
        for (start, _), (columns, _) in zip(planes, sizes):
            bits = Bits(cut.data, start)
            codes.skip(bits, columns * rows)
            cut.keep(start, bits.next - start + 32)
        struct.pack_into("<I", cut.data, offset + ROWS, rows)
        fewer_settings(cut, sizes[2][0], rows)

    return recipe


def plane_part(rows, first=0, columns=None):
    """The first columns, or all, of the rows from `first` on of each plane."""

    def recipe(cut):
        previews(cut, 1024)
        offset, size, _ = raw_section(cut.data)
        codes, planes, sizes = planes_of(cut.data)
        step = sizes[2][0] // sizes[0][0]
        shown = columns or sizes[2][0]
        start_level = u32(cut.data, offset + HEADER + (12 if step > 1 else 0)) & 0xFFFF
        streams = []
        for (start, _), (width, _), scale in zip(planes, sizes, (step, step, 1)):
            bits, out = Bits(cut.data, start), Writer()
            starts = [[start_level] * 2, [start_level] * 2]
            for y in range((first + rows) // scale):
                above = starts[y & 1]
                before, row = list(above), y - first // scale
                for x in range(2):
                    above[x] += codes.take(bits)
                    if row >= 0:
                        codes.put(out, above[x] - (start_level if row < 2 else before[x]))
                if row >= 0:
                    codes.copy(bits, out, shown // scale - 2)
                    codes.skip(bits, width - shown // scale)
                else:
                    codes.skip(bits, width - 2)
            streams.append(out.finish())
        begin = at = planes[0][0]
        struct.pack_into("<3I", cut.data, begin - 12, *map(len, streams))
        for stream in streams:
            cut.data[at:at + len(stream)] = stream
            at += -(-len(stream) // ALIGNMENT) * ALIGNMENT
        cut.drop(begin, offset + size - begin)
        cut.keep(begin, at - begin + 32)
        struct.pack_into("<2I", cut.data, offset + COLUMNS, shown, rows)
        if step > 1:
            for i, scale in enumerate((step, step, 1)):
                struct.pack_into("<2H", cut.data, offset + HEADER + 4 * i, shown // scale, rows // scale)
        fewer_settings(cut, shown, rows, first)

    return recipe


RECIPES = {
    "sigma-sd14": coded_rows(40),
    "sigma-dp1": plane_rows(40),
    "sigma-dp2-merrill": plane_part(96, columns=640),
    "sigma-sd-quattro": plane_part(22, first=70),
}
