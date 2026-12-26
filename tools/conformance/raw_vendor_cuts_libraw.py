"""The recipes of conformance/raw-vendor-libraw: the compressions whose decoders come from LibRaw (raw_vendor_cut.py)."""

import array
import os
import struct
import sys
import tempfile

import raw_vendor_full
from raw_vendor_cut import BLOCK, packed_rows, share, tiff_rows
from raw_vendor_cuts_medium import Iiq, iiq
from raw_vendor_tiff import Tiff

RW2_WIDTH, RW2_HEIGHT, RW2_BITS, RW2_FORMAT, RW2_PREVIEW = 0x02, 0x03, 0x0A, 0x2D, 0x2E
RW2_STRIP_BITS, RW2_STRIP_HEIGHTS, RW2_STRIPS = 0x46, 0x48, 0x44
RW2_BYTES, RW2_OFFSET = 279, 280
RW2_SLOPES, RW2_STARTS, RW2_LARGEST, RW2_FIRST, RW2_DROPPED = 0x39, 0x3A, 0x3B, 0x3C, 0x41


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


def rw2(cut):
    """The numbers of a Panasonic file, all in its first directory; leaves out the previews, which lie before the samples."""
    tiff = Tiff(cut.data)
    entries, _ = tiff.directory(tiff.first)
    preview, start = entries[RW2_PREVIEW].offset, tiff.values(entries[RW2_OFFSET])[0]
    cut.drop(preview, start - preview)
    return tiff, entries, start


def rw2_blocks(rows, samples, unit=1):
    """An RW2 of blocks of 16 bytes that hold `samples` samples: the first `rows` rows, in whole units of `unit` bytes. The
    directory's count of bytes, by which LibRaw tells the form, follows them unless it is 0."""

    def recipe(cut):
        tiff, entries, start = rw2(cut)
        length = rows * tiff.values(entries[RW2_WIDTH])[0] // samples * 16
        cut.drop(start, len(cut.data) - start)
        cut.keep(start, share(length, unit))
        tiff.patch(entries[RW2_HEIGHT], rows)
        if tiff.values(entries[RW2_BYTES])[0]:
            tiff.patch(entries[RW2_BYTES], length)

    return recipe


def rw2_12_bits(rows, samples, width, unit=1):
    """rw2_blocks with blocks that hold `samples` samples of 12 bits, which no free file of formats 5 and 6 has: the camera's
    own bytes, read so. `width` fills a row's bytes."""

    def recipe(cut):
        tiff, entries, _ = rw2(cut)
        tiff.patch(entries[RW2_WIDTH], width)
        tiff.patch(entries[RW2_BITS], 12)
        rw2_blocks(rows, samples, unit)(cut)

    return recipe


def rw2_strips(rows, slack):
    """An RW2 of format 8: the first `rows` rows of every strip. slack: the bytes kept, over the average of so many rows."""

    def recipe(cut):
        tiff, entries, start = rw2(cut)
        height = tiff.values(entries[RW2_HEIGHT])[0]
        cut.drop(start, len(cut.data) - start)
        heights = entries[RW2_STRIP_HEIGHTS].offset
        for i in range(tiff.number(heights, "H")):
            offset = tiff.number(entries[RW2_STRIPS].offset + 2 + 4 * i, "I")
            bits = tiff.number(entries[RW2_STRIP_BITS].offset + 2 + 4 * i, "I")
            cut.keep(offset, int(bits / 8 * rows / height * slack) + BLOCK)
            struct.pack_into(tiff.order + "H", cut.data, heights + 2 + 2 * i, rows)
        tiff.patch(entries[RW2_HEIGHT], rows)

    return recipe


def rw2_strips_bent(rows, slopes, starts, largest, first, dropped):
    """rw2_strips of a file that leaves out the lowest bits of a difference, `dropped` of them by the count of its bits, and
    bends its samples by a curve of six pieces, which no free file does. `largest` is the largest sample, `first` what the
    four places of a cell start from. The bits behind a code then mean something else, so the samples are spread over their
    whole range."""

    def recipe(cut):
        rw2_strips(rows, slack=1.2)(cut)
        tiff, entries, _ = rw2(cut)
        for tag, form, values in ((RW2_SLOPES, "H6I", slopes), (RW2_STARTS, "H12H", [part for start in starts for part in (0, start)]),
                                  (RW2_DROPPED, "H17H", dropped)):
            entry = entries[tag]
            if entry.length != struct.calcsize("<" + form):
                raise ValueError(f"tag {tag:#x} holds {entry.length} bytes")
            struct.pack_into(tiff.order + form, cut.data, entry.offset, 17 if tag == RW2_DROPPED else 6, *values)
        tiff.patch(entries[RW2_LARGEST], largest)
        for i, value in enumerate(first):
            tiff.patch(entries[RW2_FIRST + i], value)

    return recipe


def rw2_format_7(rows, bits):
    """An RW2 of format 7, which no free file has: the first samples of a format 6 file's rows, as LibRaw reads them, packed
    from the lowest bit of each block on. LibRaw reads whole groups of 16 rows only."""

    samples = 9 if bits == 14 else 10

    def recipe(cut):
        width, picture = decode(cut.data)
        tiff, entries, start = rw2(cut)
        stored = width // samples * samples
        packed = bytearray()
        for y in range(rows):
            row = picture[y * width:y * width + stored]
            for x in range(0, stored, samples):
                block = sum(value >> 14 - bits << bits * i for i, value in enumerate(row[x:x + samples]))
                packed += block.to_bytes(16, "little")
        cut.data[start:start + len(packed)] = packed
        cut.drop(start, len(cut.data) - start)
        cut.keep(start, len(packed))
        tiff.patch(entries[RW2_WIDTH], stored)
        tiff.patch(entries[RW2_HEIGHT], rows)
        tiff.patch(entries[RW2_BITS], bits)
        tiff.patch(entries[RW2_FORMAT], 7)
        tiff.patch(entries[RW2_BYTES], len(packed))

    return recipe


def decode(data):
    """The width and the samples of a whole file, by the reference."""
    with tempfile.TemporaryDirectory(prefix="raw-vendor-") as folder:
        path, out = os.path.join(folder, "whole.rw2"), os.path.join(folder, "samples")
        with open(path, "wb") as f:
            f.write(data)
        result = raw_vendor_full.reference("samples", path, out)
        if result.returncode != 0:
            raise ValueError(result.stderr.strip())
        with open(out, "rb") as f:
            width = int(f.readline().split()[1])
            samples = array.array("H", f.read())
    if sys.byteorder == "big":
        samples.byteswap()
    return width, samples


def iiq_sv2(rows, split):
    """An IIQ of format 6 of `rows` rows, with the parts of the sensor meeting at row `split`. LibRaw refuses a row of which it cannot tell the end, so the samples end with the
    last of the rows' starts."""

    def recipe(cut):
        file = Iiq(cut)
        table, height = file.place(0x21C), file.value(0x109)
        starts = sorted(file.number(table + 4 * y) for y in range(height))
        iiq(rows, split=split)(cut)
        last = max(file.number(table + 4 * y) for y in range(rows))
        end = next(start for start in starts if start > last)
        struct.pack_into("<I", cut.data, file.entry(0x10F)[3] - 4, end)

    return recipe


def without(start, end, recipe):
    """recipe, and without the bytes from start to end: a preview that only a maker note names."""

    def both(cut):
        recipe(cut)
        cut.drop(start, end - start)

    return both


RECIPES = {
    "fujifilm-x-t3": raf(6),
    "fujifilm-x-t50": raf(6),
    "fujifilm-gfx50s-ii": raf(4),
    "panasonic-dc-gh5s": rw2_blocks(32, 9, unit=0x4000),
    "panasonic-dc-s5": rw2_blocks(32, 11),
    "panasonic-dc-s5m2": rw2_strips(24, slack=1.2),
    "panasonic-dc-gh5s--12-bits": rw2_12_bits(24, 10, 3120, unit=0x4000),
    "panasonic-dc-s5--12-bits": rw2_12_bits(32, 14, 7728),
    # Half, double, nothing, a quarter, as it is, and the largest sample.
    "panasonic-dc-s5m2--curve-and-dropped-bits": rw2_strips_bent(
        24, slopes=[0x01, 0x11, 0x1F, 0x02, 0x00, 0x1F], starts=[0, 600, 3000, 5000, 9000, 14000],
        largest=16000, first=[400, 800, 1600, 6000],
        dropped=[0, 0, 0, 1, 1, 2, 2, 3, 1, 0, 2, 4, 3, 1, 2, 0, 0]),
    "panasonic-dc-s5--format-7-12-bits": rw2_format_7(32, 12),
    "panasonic-dc-s5--format-7-14-bits": rw2_format_7(32, 14),
    "nikon-d4s": without(44136, 184268, packed_rows(32)),
    "phase-one-iq180": iiq_sv2(32, split=18),
    "canon-powershot-sx70-hs": cr3(48),
    "canon-eos-250d": cr3(48),
    "om-system-3": without_note_preview(tiff_rows(32, slack=1.3)),
}
