#!/usr/bin/env python3
"""Fonts with bitmap glyphs, and the bitmaps FreeType reads from them, in tests/assets/verification/graphics/bitmap-glyphs.

Usage: bitmap_glyph_reference.py [--check]

Needs fontTools and freetype-py over a FreeType with libpng, such as Debian's (freetype-py's own has none: delete its libfreetype.so). The tool draws the glyphs itself. color.ttf has CBDT pictures
in the formats 1, 6, 17, 18 and 19, mask.ttf EBDT bitmaps of 1, 2, 4 and 8 bits in the formats 1, 2 and 5 to 9, and apple.ttf sbix
pictures over outlines; the first two use the index formats 1 to 5. glyphs.txt has a line `FONT STRIKE PPEM GLYPH LEFT TOP WIDTH HEIGHT`
for each bitmap, and bitmaps.bin.gz their pixels in that order: a byte of coverage for mask.ttf, else red, green, blue and alpha,
multiplied by the alpha. --check compares both with the committed files.
"""
import argparse, gzip, io, pathlib, random, struct, sys, zlib

import freetype
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import newTable

OUT = pathlib.Path(__file__).resolve().parents[2] / "tests/assets/verification/graphics/bitmap-glyphs"
UNITS = 1000


def png(width, height, kind, noise):
    """A PNG of colour type 6 (red, green, blue, alpha), 3 (a palette with transparency) or 2 (red, green, blue)."""
    chunks = []

    def chunk(name, data):
        chunks.append(struct.pack(">I", len(data)) + name + data + struct.pack(">I", zlib.crc32(name + data)))

    chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, kind, 0, 0, 0))
    if kind == 3:
        chunk(b"PLTE", noise.randbytes(48))
        chunk(b"tRNS", noise.randbytes(16))
    if kind == 3:
        rows = [bytes(noise.randrange(16) for _ in range(width)) for _ in range(height)]
    else:
        rows = [noise.randbytes(width * {2: 3, 6: 4}[kind]) for _ in range(height)]
    chunk(b"IDAT", zlib.compress(b"".join(b"\0" + row for row in rows), 9))
    chunk(b"IEND", b"")
    return b"\x89PNG\r\n\x1a\n" + b"".join(chunks)


def small(width, height, left, top):
    return struct.pack(">BBbbB", height, width, left, top, width + 1)


def big(width, height, left, top):
    return small(width, height, left, top) + struct.pack(">bbB", 0, 0, height + 1)


def premultiplied(count, noise):
    return b"".join(bytes(min(alpha, noise.randrange(256)) for _ in range(3)) + bytes([alpha]) for alpha in noise.randbytes(count))


def bitmap(form, depth, metrics, noise, parts=()):
    """A glyph's record in a CBDT or EBDT table."""
    width, height = metrics[:2]
    head = {1: small, 2: small, 8: small, 17: small, 6: big, 7: big, 9: big, 18: big}.get(form)
    head = head(*metrics) if head else b""
    if form >= 17:
        picture = png(width, height, noise.choice((2, 3, 6)), noise)
        return head + struct.pack(">I", len(picture)) + picture
    if form >= 8:
        record = b"".join(struct.pack(">Hbb", *part) for part in parts)
        return head + (b"\0" if form == 8 else b"") + struct.pack(">H", len(parts)) + record
    if depth == 32:
        return head + premultiplied(width * height, noise)
    if form in (1, 6):
        unused = -width * depth % 8
        rows = [noise.getrandbits(width * depth) << unused for _ in range(height)]
        return head + b"".join(row.to_bytes((width * depth + unused) // 8, "big") for row in rows)
    bits = width * height * depth
    return head + (noise.getrandbits(bits) << -bits % 8).to_bytes((bits + 7) // 8, "big")


def tables(strikes, version):
    """The location and the data table; a strike is (ppem, depth, [(index format, image format, metrics, {glyph: record})])."""
    data = bytearray(struct.pack(">HH", version, 0))
    sizes, lists, at = [], [], 8 + 48 * len(strikes)
    for ppem, depth, groups in strikes:
        entries, bodies = b"", b""
        for index, form, metrics, glyphs in groups:
            ids = sorted(glyphs)
            start, offsets = len(data), {}
            for glyph in ids:
                offsets[glyph] = len(data) - start
                data += glyphs[glyph]
            end = len(data) - start
            body = struct.pack(">HHI", index, form, start)
            if index in (1, 3):
                places = [offsets.get(glyph) for glyph in range(ids[0], ids[-1] + 1)] + [end]
                for i in reversed(range(len(places))):
                    places[i] = places[i + 1] if places[i] is None else places[i]
                body += struct.pack(f">{len(places)}{'I' if index == 1 else 'H'}", *places)
            elif index == 4:
                body += struct.pack(">I", len(ids))
                body += b"".join(struct.pack(">HH", glyph, offsets[glyph]) for glyph in ids) + struct.pack(">HH", 0, end)
            else:
                body += struct.pack(">I", len(glyphs[ids[0]])) + big(*metrics)
                if index == 5:
                    body += struct.pack(f">I{len(ids)}H", len(ids), *ids)
            body += bytes(-len(body) % 4)
            entries += struct.pack(">HHI", ids[0], ids[-1], 8 * len(groups) + len(bodies))
            bodies += body
        line = struct.pack(">bbBbbbbbbbbb", ppem, 0, ppem, 0, 0, 0, 0, 0, 0, 0, 0, 0)
        ids = [glyph for group in groups for glyph in group[3]]
        sizes.append(
            struct.pack(">IIII", at, len(entries + bodies), len(groups), 0)
            + line * 2
            + struct.pack(">HHBBBb", min(ids), max(ids), ppem, ppem, depth, 1)
        )
        lists.append(entries + bodies)
        at += len(lists[-1])
    return struct.pack(">HHI", version, 0, len(strikes)) + b"".join(sizes + lists), bytes(data)


def same_size(form, depth, metrics, count, noise):
    """Records of one length, as the index formats 2 and 5 want them."""
    records = [bitmap(form, depth, metrics, noise) for _ in range(count)]
    longest = max(map(len, records))
    return [record + bytes(longest - len(record)) for record in records]


def color_font(noise):
    def strike(ppem):
        size = ppem * 3 // 4
        shared = (size, size + 1, 2, size - 1)
        first, second, third, fourth = same_size(19, 32, shared, 4, noise)
        return (
            ppem,
            32,
            [
                # Glyph 2 has no bitmap.
                (1, 17, None, {1: bitmap(17, 32, (size, size, 1, size), noise), 3: bitmap(17, 32, (size + 3, 5, -4, 3), noise)}),
                (3, 18, None, {4: bitmap(18, 32, (7, size, 0, -2), noise)}),
                (2, 19, shared, {5: first, 6: second}),
                (4, 17, None, {7: bitmap(17, 32, (3, 3, 0, 3), noise), 9: bitmap(17, 32, (size, 2, 1, 2), noise)}),
                (5, 19, shared, {10: third, 12: fourth}),
                (1, 1, None, {13: bitmap(1, 32, (6, 7, -1, 7), noise)}),
                (3, 6, None, {14: bitmap(6, 32, (9, 4, 2, 3), noise)}),
            ],
        )

    places, data = tables([strike(16), strike(32)], 3)
    return font(15, {"CBLC": places, "CBDT": data})


def mask_font(noise):
    strikes = []
    for ppem, depth in ((9, 1), (11, 2), (13, 4), (15, 8)):
        shared = (ppem - 2, ppem - 1, 1, ppem - 2)
        whole = (ppem + 2, ppem, 0, ppem - 3)
        # FreeType takes the offset to the right for bits, not pixels.
        parts = [(1, 0, 0), (2, 3, 2), (6, 2, 1)] if depth == 1 else [(1, 0, 0), (2, 0, 2), (6, 0, 1)]
        first, second, third = same_size(5, depth, shared, 3, noise)
        groups = [
            (1, 1, None, {1: bitmap(1, depth, (5, 7, -1, 6), noise)}),
            (3, 2, None, {2: bitmap(2, depth, (7, 5, 1, 5), noise)}),
            (2, 5, shared, {3: first}),
            (5, 5, shared, {4: second, 6: third}),
            (1, 6, None, {7: bitmap(6, depth, (6, 6, 0, 6), noise)}),
            (4, 7, None, {8: bitmap(7, depth, (3, 9, 2, 7), noise)}),
            (1, 8, None, {9: bitmap(8, depth, whole, noise, parts)}),
            (1, 9, None, {10: bitmap(9, depth, whole, noise, parts[1:] + [(9, 0, 0)])}),
        ]
        strikes.append((ppem, depth, groups))
    places, data = tables(strikes, 2)
    return font(11, {"EBLC": places, "EBDT": data})


def apple_font(noise):
    # The corner of each glyph's outline, on whole pixels in both strikes; None for no outline.
    corners = [None, None, (100, -200), (0, 0), (-150, 300)]
    pictures = b""
    strikes = []
    for ppem in (20, 40):
        size = ppem // 2
        records = [
            b"",
            struct.pack(">hh4s", 1, -3, b"png ") + png(size, size + 2, 6, noise),
            struct.pack(">hh4s", 2, 1, b"png ") + png(size + 1, size, 3, noise),
            struct.pack(">hh4sH", 0, 0, b"dupe", 2),
            struct.pack(">hh4s", -2, 0, b"png ") + png(3, size, 2, noise),
        ]
        offsets, at = [], 4 + 4 * (len(records) + 1)
        for record in records:
            offsets.append(at)
            at += len(record)
        strikes.append(struct.pack(f">HH{len(offsets) + 1}I", ppem, 72, *offsets, at) + b"".join(records))
    head = struct.pack(">HHI", 1, 1, len(strikes))
    at = len(head) + 4 * len(strikes)
    for strike in strikes:
        pictures += struct.pack(">I", at)
        at += len(strike)
    return font(len(corners), {"sbix": head + pictures + b"".join(strikes)}, corners)


def font(count, extra, corners=None):
    order = [".notdef"] + [f"g{i}" for i in range(1, count)]
    builder = FontBuilder(UNITS, isTTF=True)
    builder.setupGlyphOrder(order)
    builder.setupCharacterMap({0x40 + i: name for i, name in enumerate(order) if i})
    metrics = {name: (UNITS, 0) for name in order}
    if corners:
        glyphs = {}
        for name, corner in zip(order, corners):
            pen = TTGlyphPen(None)
            if corner:
                x, y = corner
                points = [(x, y), (x, y + 400), (x + 500, y + 400), (x + 500, y)]
                pen.moveTo(points[0])
                for point in points[1:]:
                    pen.lineTo(point)
                pen.closePath()
                metrics[name] = (UNITS, x)
            glyphs[name] = pen.glyph()
        builder.setupGlyf(glyphs)
    builder.setupHorizontalMetrics(metrics)
    builder.setupHorizontalHeader(ascent=800, descent=-200)
    builder.setupNameTable({"familyName": "Darkraise Bitmap Test", "styleName": "Regular"})
    builder.setupOS2()
    builder.setupPost(keepGlyphNames=False)
    for tag, data in extra.items():
        table = newTable(tag)
        table = type("Raw", (), {"decompile": None, "compile": lambda self, font, data=data: data, "tableTag": tag})()
        builder.font[tag] = table
    builder.font["head"].created = builder.font["head"].modified = 3_800_000_000
    builder.font.recalcTimestamp = False
    if not corners:
        for tag in ("glyf", "loca"):
            if tag in builder.font:
                del builder.font[tag]
    file = io.BytesIO()
    builder.font.save(file)
    return file.getvalue()


def read(name, data, is_mask):
    face = freetype.Face(io.BytesIO(data))
    lines, pixels = [], b""
    for strike in range(face.num_fixed_sizes):
        face.select_size(strike)
        ppem = face.size.y_ppem
        for glyph in range(face.num_glyphs):
            try:
                face.load_glyph(glyph, freetype.FT_LOAD_COLOR | freetype.FT_LOAD_SBITS_ONLY | freetype.FT_LOAD_NO_HINTING)
            except freetype.FT_Exception:
                continue
            slot = face.glyph
            drawn = slot.bitmap
            if not drawn.width:
                continue
            lines.append(f"{name} {strike} {ppem} {glyph} {slot.bitmap_left} {slot.bitmap_top} {drawn.width} {drawn.rows}")
            pixels += unpack(drawn, is_mask)
    return lines, pixels


def unpack(drawn, is_mask):
    raw, out = bytes(drawn.buffer), bytearray()
    depth = {1: 1, 2: 8, 3: 2, 4: 4, 7: 32}[drawn.pixel_mode]
    assert is_mask == (depth != 32)
    for y in range(drawn.rows):
        row = raw[y * drawn.pitch :]
        for x in range(drawn.width):
            if depth == 32:
                blue, green, red, alpha = row[x * 4 : x * 4 + 4]
                out += bytes((red, green, blue, alpha))
            else:
                full = (1 << depth) - 1
                out.append((row[x * depth // 8] >> (8 - depth - x * depth % 8) & full) * 255 // full)
    return bytes(out)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    check = parser.parse_args().check
    files, lines, pixels = {}, [], b""
    for seed, (name, build) in enumerate((("color.ttf", color_font), ("mask.ttf", mask_font), ("apple.ttf", apple_font))):
        files[name] = build(random.Random(seed))
        more, drawn = read(name, files[name], name == "mask.ttf")
        lines += more
        pixels += drawn
    files["glyphs.txt"] = ("\n".join(lines) + "\n").encode()
    if check:
        same = all((OUT / name).read_bytes() == data for name, data in files.items())
        same = same and gzip.decompress((OUT / "bitmaps.bin.gz").read_bytes()) == pixels
        print("ok" if same else "the references differ from the committed ones")
        return 0 if same else 1
    OUT.mkdir(parents=True, exist_ok=True)
    for name, data in files.items():
        (OUT / name).write_bytes(data)
    (OUT / "bitmaps.bin.gz").write_bytes(gzip.compress(pixels, 9, mtime=0))
    print(f"{len(lines)} bitmaps, {len(pixels)} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
