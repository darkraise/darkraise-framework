"""The recipes of conformance/raw-vendor-crx: Canon CR3 (raw_vendor_cut.py). The two plain ones are in raw-vendor-libraw.

A camera writes few of the forms CRX has. LibRaw decodes whatever bits stand behind a valid table, so `stream` writes the
other forms: a table of its own over pieces of a camera's bands, in the camera's file with its other pictures left out."""

import math
import struct

from raw_vendor_cut import BLOCK

TILE, PLANE, BAND = 1, 2, 3
# Bytes of a camera's lossless plane that are sure to last for a sample of any band.
BYTES_PER_SAMPLE = 2


class Track:
    """The CRX track of the most samples: the payload of its CMP1 box, the places of its stream's offset and size, and its table."""

    def __init__(self, data):
        self.data = data
        self.headers, at = [], 0
        while (at := data.find(b"CMP1", at)) >= 0:
            self.headers.append(at + 4)
            at += 4
        self.header = max(self.headers, key=lambda place: math.prod(struct.unpack_from(">2I", data, place + 8)))
        self.offset_place = data.find(b"co64", self.header) + 12
        self.size_place = data.find(b"stsz", self.header) + 16
        self.offset = struct.unpack_from(">Q", data, self.offset_place)[0]
        self.table = struct.unpack_from(">I", data, self.header + 28)[0]

    def entries(self):
        """Per band: tile, plane and band, the place of its entry, and its data's offset and length. Then the quantiser
        table's offset and length, as band None."""
        at, tile, plane, band = self.offset, -1, 0, 0
        tile_end = plane_end = self.offset + self.table
        while at < self.offset + self.table:
            mark, size, length = struct.unpack_from(">HHI", self.data, at)
            if mark >> 8 != 0xFF:
                break
            kind = mark & 0xF
            if kind == TILE:
                tile, plane = tile + 1, -1
                plane_end, tile_end = tile_end, tile_end + length
                if size == 16:
                    steps, extra = struct.unpack_from(">IH", self.data, at + 12)
                    yield tile, None, None, at, plane_end, steps
                    plane_end += steps + extra
            elif kind == PLANE:
                plane, band = plane + 1, 0
                place, plane_end = plane_end, plane_end + length
            else:
                yield tile, plane, band, at, place, length
                band, place = band + 1, place + length
            at += size + 4

    def shrink_others(self):
        """The other CRX tracks are small pictures; a reader takes the track of the most samples."""
        for header in self.headers:
            if header != self.header:
                for place in (12, 20):
                    struct.pack_into(">I", self.data, header + place, 2)


def drop_extras(cut):
    """The thumbnail and the XMP packet, but for their boxes' heads."""
    thumbnail = cut.data.find(b"THMB")
    cut.drop(thumbnail + 20, struct.unpack_from(">I", cut.data, thumbnail - 4)[0] - 24)


def metadata(data, track):
    """The place of the offset of the timed metadata, which hold the gains and black of the frame; their offset and size."""
    entry = data.find(b"CTMD", data.find(b"stsd", track.offset_place))
    place = data.find(b"co64", entry) + 12
    size = struct.unpack_from(">I", data, data.find(b"stsz", entry) + 8)[0]
    return place, struct.unpack_from(">Q", data, place)[0], size


def rows(count):
    """A CR3 of one row of tiles cut to `count` rows: the height in the CMP1 box, and the head of each band and of the
    quantiser table, whose rows stand for two of a plane's."""

    def recipe(cut):
        data = cut.data
        track = Track(data)
        height, tile_height = (struct.unpack_from(">I", data, track.header + place)[0] for place in (12, 20))
        if tile_height != height:
            raise ValueError(f"{height} rows in tiles of {tile_height}")
        track.shrink_others()
        for place in (12, 20):
            struct.pack_into(">I", data, track.header + place, count)
        drop_extras(cut)
        packet = struct.unpack_from(">I", data, 24)[0] + 24
        media = data.find(b"mdat", packet)
        # Behind the name lies the box's size in 64 bits.
        cut.drop(packet, media - 4 - packet)
        cut.drop(media + 12, len(data) - media - 12)
        at = packet
        while at < media - 4:
            # The head of each box, and that of the preview inside one.
            cut.keep(at, 72)
            at += struct.unpack_from(">I", data, at)[0]
        cut.keep(track.offset, track.table)
        cut.keep(*metadata(data, track)[1:])
        for *_, offset, length in track.entries():
            cut.keep(offset, int(length * count / height * 1.25) + BLOCK // 8)

    return recipe


def stream(width, height, tile, levels=0, mosaic=0, encoding=0, bits=14, planes=4, transformed=None,
           rounding=(0, 0, 0, 0), line_above=True, quantizer=4, steps=None, start=0):
    """A CR3 whose stream is written anew: width x height samples in tiles of `tile`, `levels` wavelet levels, and the other
    fields of the CMP1 box and of the planes' and bands' entries. Every band is a piece of a plane of the camera's stream, which
    is to be lossless. steps: a base and a scale for the bands' quantisers, for version 2, whose tiles have a table of them. start: moves the
    pieces, for a damaged run is an error in both decoders."""

    def recipe(cut):
        data = cut.data
        track = Track(data)
        track.shrink_others()
        sources = [(offset, length) for tile_index, _, _, _, offset, length in track.entries() if tile_index == 0]
        scale = 2 if planes == 4 else 1
        columns, lines = -(-width // tile[0]), -(-height // tile[1])
        table, body, taken = b"", b"", start
        for index in range(columns * lines):
            across = min(tile[0], width - index % columns * tile[0]) // scale
            down = min(tile[1], height - index // columns * tile[1]) // scale
            quantizers = quantizer_table(across, down) if steps else b""
            parts, tile_data = b"", quantizers
            for plane in range(planes):
                entries, plane_data = b"", b""
                for band in range(3 * levels + 1):
                    level = levels if band == 0 else levels - (band - 1) // 3
                    size = (((across >> level) + 3) * ((down >> level) + 3)) * BYTES_PER_SAMPLE
                    offset, length = sources[plane]
                    if taken + size > length:
                        raise ValueError("the camera's plane is too short")
                    piece = bytes(data[offset + taken:offset + taken + size])
                    taken += size
                    # The stream's last bytes are not the band's: both forms of the entry say how many.
                    if steps:
                        entries += struct.pack(">HHIHHIHH", 0xFF13, 16, size, band << 12, steps[1], steps[0], 5, 0)
                    else:
                        entries += struct.pack(">HHII", 0xFF03, 8, size,
                                               band << 28 | (quantizer + band) << 19 | 3)
                    plane_data += piece
                flags = plane << 4 | line_above << 3 | rounding[plane] << 1
                parts += struct.pack(">HHII", 0xFF12 if steps else 0xFF02, 8, len(plane_data), flags << 24) + entries
                tile_data += plane_data
            if steps:
                table += struct.pack(">HHIHHIHH", 0xFF11, 16, len(tile_data), index, 0x4000, len(quantizers), 0, 0)
            else:
                table += struct.pack(">HHIHH", 0xFF01, 8, len(tile_data), index, 0)
            table += parts
            body += tile_data

        place, offset, size = metadata(data, track)
        timed = bytes(data[offset:offset + size])
        # The movie box and a new media box right behind it.
        end = struct.unpack_from(">I", data, 24)[0] + 24
        content = table + body
        del data[end:]
        data += struct.pack(">I4s", 8 + len(content) + len(timed), b"mdat") + content + timed
        struct.pack_into(">Q", data, place, end + 8 + len(content))
        struct.pack_into(">Q", data, track.offset_place, end + 8)
        struct.pack_into(">I", data, track.size_place, len(content))
        header = track.header
        struct.pack_into(">H", data, header + 4, 0x200 if steps else 0x100)
        struct.pack_into(">4I4BI", data, header + 8, width, height, *tile, bits, planes << 4 | mosaic, encoding << 4 | levels,
                         (columns > 1) << 7 | (lines > 1) << 6, len(table))
        if transformed:
            # The box takes in the next one, to be long enough for the field.
            following = struct.unpack_from(">I", data, header - 8)[0] + header - 8
            struct.pack_into(">I", data, header - 8, following - header + 8 + struct.unpack_from(">I", data, following)[0])
            data[header + 32] |= 0x80
            data[header + 56] = 0x40
            data[header + 84] = transformed
        drop_extras(cut)

    return recipe


def quantizer_table(width, height):
    """The coded quantisers of a tile of width x height samples of a plane: an entry for eight samples of two lines, from 6 to
    36 in slopes and steps."""
    across, down = -(-width // 8), -(-height // 2)
    table = [[6 + (3 * x + y) % 19 + (12 if (x // 3 + y // 5) % 4 == 0 else 0) for x in range(across)] for y in range(down)]
    bits, shift = "", 0
    for y, line in enumerate(table):
        for x, value in enumerate(line):
            here = table[y - 1][x] if y else line[x - 1] if x else 4
            if y and x:
                left, corner = line[x - 1], table[y - 1][x - 1]
                here = sorted((left, here, left + here - corner))[1]
            change = value - here
            code = 2 * change if change >= 0 else -2 * change - 1
            zeros = code >> shift
            if zeros > 22:
                bits += "0" * 23 + "1" + format(code, "08b")
            else:
                bits += "0" * zeros + "1" + format(code, "b").zfill(shift)[len(format(code, "b").zfill(shift)) - shift:]
            if y and x < across - 1:
                code = code + 2 * abs(table[y - 1][x + 1] - table[y - 1][x]) >> 1
            scaled = code >> shift
            shift = min(shift - (code < (1 << shift) // 2) + (scaled > 2) + (scaled > 5), 7)
    bits += "0" * (-len(bits) % 8)
    return int(bits, 2).to_bytes(len(bits) // 8, "big")


SMALL = (128, 48, (128, 48))

# No tile of a picture with wavelets has another one below: there LibRaw 0.22.1 skips the last line of the upper tile and
# reads the lower one's first from the wrong place. Quantisers stay below 36, from where on it shifts by 32 bits.
RECIPES = {
    "canon-eos-r5-mark-ii": rows(48),
    "canon-eos-r6": rows(48),
    "canon-powershot-sx70-hs--tiles": stream(300, 100, (160, 52), mosaic=1),
    "canon-powershot-sx70-hs--signed": stream(*SMALL, encoding=1, mosaic=2),
    "canon-powershot-sx70-hs--transformed": stream(*SMALL, encoding=3, mosaic=3, transformed=12),
    "canon-powershot-sx70-hs--rounded": stream(*SMALL, rounding=(1, 2, 3, 0)),
    "canon-powershot-sx70-hs--coefficients": stream(*SMALL, line_above=False),
    "canon-powershot-sx70-hs--one-plane": stream(*SMALL, planes=1, bits=8),
    "canon-powershot-sx70-hs--one-level": stream(262, 90, (90, 90), levels=1, quantizer=20, start=1511),
    "canon-powershot-sx70-hs--two-levels": stream(250, 86, (86, 86), levels=2, start=1511),
    "canon-powershot-sx70-hs--two-levels-table": stream(274, 94, (94, 94), levels=2, steps=(3, 10), start=1511),
    "canon-powershot-sx70-hs--three-levels": stream(238, 82, (82, 82), levels=3, start=1511),
    "canon-powershot-sx70-hs--three-levels-table": stream(250, 86, (86, 86), levels=3, steps=(3, 11)),
}
