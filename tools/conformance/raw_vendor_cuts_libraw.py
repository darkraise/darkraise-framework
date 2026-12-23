"""The recipes of conformance/raw-vendor-libraw: the compressions whose decoders come from LibRaw (raw_vendor_cut.py)."""

import struct

from raw_vendor_cut import BLOCK, share, tiff_rows
from raw_vendor_tiff import Tiff


def raf(lines):
    """A compressed RAF cut to `lines` lines of six rows. The stream starts with 16 bytes that state the size, the sizes of
    its stripes and, when lossy, a table of one byte a line and stripe, which moves up to the shorter size."""

    def recipe(cut):
        data = cut.data
        jpeg, jpeg_length = struct.unpack_from(">II", data, 0x54)
        # The camera's name is in the JPEG's Exif segment, which is at most 64 KB.
        cut.drop(jpeg + 0x11000, max(0, jpeg_length - 0x11000))
        base = struct.unpack_from(">I", data, 0x64)[0]
        tiff = Tiff(data, base)
        entries, _ = tiff.directory(tiff.first)
        raw, _ = tiff.directory(tiff.values(entries[0xF000])[0])
        tiff.patch(raw[0xF002], lines * 6)
        start = base + tiff.values(raw[0xF007])[0]
        signature, lossless, height, stripes, total = struct.unpack_from(">HB2xH6xBH", data, start)
        if signature != 0x4953 or total * 6 != height:
            raise ValueError("not a compressed RAF stream")
        struct.pack_into(">H", data, start + 5, lines * 6)
        struct.pack_into(">H", data, start + 14, lines)
        sizes = struct.unpack_from(f">{stripes}I", data, start + 16)
        table = start + 16 + share(stripes * 4)
        old, new = (0, 0) if lossless else (stripes * share(total), stripes * share(lines))
        steps = b"".join(bytes(data[table + i * share(total):table + i * share(total) + share(lines)])
                         for i in range(stripes)) if new else b""
        body = table + old
        kept = []
        for size in sizes:
            length = min(size, int(size * lines / total * 2) + BLOCK)
            kept.append(bytes(data[body:body + size]))
            cut.keep(table + new + sum(map(len, kept[:-1])), length)
            body += size
        moved = steps + b"".join(kept)
        data[table:table + len(moved)] = moved
        cut.drop(table + new, len(data) - table - new)
        cut.keep(start, table + new - start)

    return recipe


def cr3(rows):
    """A CR3 of one row of tiles cut to `rows` rows: the height in the CMP1 box and the sample entry, and the head of each band.
    LibRaw wants planes of 22 rows. A reader takes the track of the most samples, so the small picture's track shrinks to two rows."""

    def recipe(cut):
        data = cut.data
        boxes, at = [], 0
        while (at := data.find(b"CMP1", at)) >= 0:
            boxes.append(at + 4)
            at += 4
        header = max(boxes, key=lambda box: struct.unpack_from(">I", data, box + 8)[0])
        width, height, tile_width, tile_height = struct.unpack_from(">4I", data, header + 8)
        if tile_height != height:
            raise ValueError(f"{width}x{height} in tiles of {tile_width}x{tile_height}")
        head = struct.unpack_from(">I", data, header + 28)[0]
        chunk = data.find(b"co64", header)
        stream = struct.unpack_from(">Q", data, chunk + 12)[0]
        for box in boxes:
            struct.pack_into(">I", data, box + 12, 2)
            struct.pack_into(">I", data, box + 20, 2)
        struct.pack_into(">I", data, header + 12, rows)
        struct.pack_into(">I", data, header + 20, rows)
        entry = data.rfind(b"CRAW", 0, header)
        struct.pack_into(">H", data, entry + 4 + 26, rows)
        media = data.find(b"mdat")
        # Behind the name lies the box's size in 64 bits.
        cut.drop(media + 12, len(data) - media - 12)
        cut.keep(stream, head)
        preview = data.find(b"PRVW")
        cut.drop(preview + 24, struct.unpack_from(">I", data, preview - 4)[0] - 28)
        # The timed metadata, which hold the gains and black of the frame.
        entry = data.find(b"CTMD", data.find(b"stsd", chunk))
        size, place = data.find(b"stsz", entry), data.find(b"co64", entry)
        cut.keep(struct.unpack_from(">Q", data, place + 12)[0], struct.unpack_from(">I", data, size + 8)[0])
        # A tile's header, its planes' and their bands' follow one another; each states the bytes of its data.
        at, starts = stream, [stream + head] * 4
        while at < stream + head:
            sign, size, length = struct.unpack_from(">HHI", data, at)
            level = sign & 0xFF
            if level not in (1, 2, 3):
                break
            if level == 1 and size == 16:
                raise ValueError("a stream with a quantiser table")
            if level == 3:
                cut.keep(starts[3], int(length * rows / height * 2) + BLOCK)
            starts[level:] = [starts[level]] * (4 - level)
            starts[level] += length
            at += size + 4

    return recipe


def without_note_preview(recipe):
    """recipe, and without the JPEG that only the maker note names: the bytes from its start to the picture's strip."""

    def both(cut):
        raw, tiff, _ = recipe(cut)
        strip = tiff.values(raw[273])[0]
        # The JPEG signatures before it are the thumbnail's and bytes of the note.
        start = cut.data.find(b"\xff\xd8\xff", 0x9000, strip)
        if start < 0:
            raise ValueError("no preview before the strip")
        cut.drop(start, strip - start)

    return both


RECIPES = {
    "fujifilm-x-t3": raf(6),
    "fujifilm-x-t50": raf(6),
    "canon-powershot-sx70-hs": cr3(48),
    "canon-eos-250d": cr3(48),
    "om-system-3": without_note_preview(tiff_rows(32, slack=1.3)),
}
