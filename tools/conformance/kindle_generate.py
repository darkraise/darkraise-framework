#!/usr/bin/env python3
"""Writes the Kindle corpus: tests/assets/verification/conformance/kindle (cases/kindle.zip, cases.json).

Two books of Project Gutenberg in the two formats its site offers, whose text has to be that of the EPUB beside them, and
small books this tool writes itself, one for each part of the formats: text packed as phrases (HUFF and CDIC), two books in a
file, fragments, drawings and fonts, text for Palm devices, KFX (kfx_books.py). What the small ones must give stands beside them in cases.json.

Usage: python3 tools/conformance/kindle_generate.py FOLDER [--seeds DIR]
       (FOLDER has <id>.epub, <id>.kf8.images.mobi and <id>.kindle.images.mobi of the books in BOOKS, from
       https://www.gutenberg.org/ebooks/<id>.epub3.images and so on; --seeds writes the small books into DIR too)
"""

import hashlib
import heapq
import html
import json
import re
import struct
import sys
import zipfile
import zlib
from collections import Counter
from pathlib import Path

import kfx_books

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "kindle"
BOOKS = ["11", "84"]
NONE = 0xFFFFFFFF
PNG = bytes.fromhex(
    "89504e470d0a1a0a0000000d49484452000000030000000208000000000b81e7c60000000f49444154789c63f8ffff3f03100300017f00df"
    "3e0eb20000000049454e44ae426082"
)
# The mark of a font is enough for the reader.
FONT = b"\0\1\0\0" + bytes(range(256)) * 8


def varlen(value):
    out = [value & 0x7F | 0x80]
    while value := value >> 7:
        out.insert(0, value & 0x7F)
    return bytes(out)


def pack_palmdoc(text):
    """Every kind of code: letters, pairs of space and letter, repeats, and bytes that stand for themselves."""
    out, i = bytearray(), 0
    while i < len(text):
        best = (0, 0)
        for length in range(10, 2, -1):
            at = text.rfind(text[i : i + length], max(0, i - 2047), i) if i + length <= len(text) else -1
            if at >= 0:
                best = (i - at, length)
                break
        if best[1]:
            pair = 0x8000 | best[0] << 3 | best[1] - 3
            out += pair.to_bytes(2, "big")
            i += best[1]
        elif text[i] == 0x20 and i + 1 < len(text) and 0x40 <= text[i + 1] < 0x80:
            out.append(text[i + 1] ^ 0x80)
            i += 2
        elif text[i] == 0 or 9 <= text[i] < 0x80:
            out.append(text[i])
            i += 1
        else:
            run = i + 1
            while run < len(text) and run - i < 8 and (text[run] >= 0x80 or 1 <= text[run] <= 8):
                run += 1
            out.append(run - i)
            out += text[i:run]
            i = run
    return bytes(out)


class Phrases:
    """Text as Huffman codes of phrases, where the phrase of a word that was seen is a text of such codes itself."""

    def __init__(self, texts):
        words = Counter(word for text in texts for word in re.findall(rb"[A-Za-z]{4,12} ", text))
        self.phrases = [bytes([i]) for i in range(256)] + [word for word, count in words.most_common(200) if count > 1]
        self.numbers = {phrase: i for i, phrase in enumerate(self.phrases)}
        counts = Counter({i: 1 for i in range(len(self.phrases))})
        for text in texts:
            counts.update(self.split(text))
        heap = [(count, i, (i,)) for i, count in counts.items()]
        heapq.heapify(heap)
        lengths = [0] * len(self.phrases)
        while len(heap) > 1:
            (a, _, one), (b, tie, other) = heapq.heappop(heap), heapq.heappop(heap)
            for i in one + other:
                lengths[i] += 1
            heapq.heappush(heap, (a + b, tie, one + other))
        # The shortest codes have the highest numbers; the phrases are stored in the order of the codes.
        self.order = sorted(range(len(lengths)), key=lambda i: (lengths[i], i))
        self.codes, self.limits, code, length = {}, [(0, 0)] * 33, 0, 0
        for place, i in enumerate(self.order):
            while length < lengths[i]:
                length, code = length + 1, code * 2 + 1
                self.limits[length] = (code + 1, place + code)
            self.codes[i] = (code, length)
            self.limits[length] = (code, self.limits[length][1])
            code -= 1

    def split(self, text, words=True):
        at = 0
        while at < len(text):
            word = re.match(rb"[A-Za-z]{4,12} ", text[at:]) if words else None
            number = self.numbers.get(word[0]) if word else None
            yield number if number is not None else text[at]
            at += len(word[0]) if number is not None else 1

    def pack(self, text, words=True):
        bits = "".join(format(code, f"0{length}b") for code, length in (self.codes[i] for i in self.split(text, words)))
        # What fills the last byte may not be a whole code; the longest codes are the ones of zeros.
        assert self.codes[self.order[-1]][1] > 7
        bits += "0" * (-len(bits) % 8)
        return int(bits or "0", 2).to_bytes(len(bits) // 8, "big")

    def records(self):
        starts = b""
        for first in range(256):
            for length in range(1, 9):
                low, last = self.limits[length]
                if first >> 8 - length >= low and any(size == length for _, size in self.codes.values()):
                    starts += (last << 8 | 0x80 | length).to_bytes(4, "big")
                    break
            else:
                starts += (9).to_bytes(4, "big")
        lengths = b"".join(
            struct.pack(">II", *(self.limits[i] if self.limits[i] != (0, 0) else (0xFFFFFFFF, 0))) for i in range(1, 33)
        )
        # Both tables follow once more with their bytes the other way round, which some readers ask for.
        turned = b"".join(starts[i : i + 4][::-1] for i in range(0, 1024, 4))
        turned += b"".join(lengths[i : i + 4][::-1] for i in range(0, 256, 4))
        huff = b"HUFF" + struct.pack(">IIIII", 24, 24, 24 + 1024, 24 + 1280, 24 + 2304) + starts + lengths + turned
        out = [huff]
        for start in range(0, len(self.order), 256):
            offsets, texts = b"", b""
            part = self.order[start : start + 256]
            for i in part:
                phrase, plain = self.phrases[i], 0x8000
                if len(phrase) > 1:
                    phrase, plain = self.pack(phrase, words=False), 0
                offsets += struct.pack(">H", 512 + len(texts))
                texts += struct.pack(">H", len(phrase) | plain) + phrase
            out.append(b"CDIC" + struct.pack(">III", 16, len(self.order), 8) + offsets.ljust(512, b"\0") + texts)
        return out


def index(entries, tags, texts=()):
    """The records of an index. An entry is (name, {tag: [values]}); a tag is (number, values, mask)."""
    table = b"".join(bytes([tag, size, mask, 0]) for tag, size, mask in tags) + bytes([0, 0, 0, 1])
    body, places = b"", b""
    for name, values in entries:
        control, rest = 0, b""
        for tag, size, mask in tags:
            if tag in values:
                control |= mask
                rest += b"".join(varlen(value) for value in values[tag])
        places += struct.pack(">H", 192 + len(body))
        body += bytes([len(name)]) + name.encode() + bytes([control]) + rest
    body += b"\0" * (-len(body) % 4)

    def header(count, start, total=None, strings=0):
        kind = (1, 0, start, count, NONE) if total is None else (0, 2, start, count, 65001)
        head = b"INDX" + struct.pack(">IIIIIIIIIIII", 192, 0, *kind, NONE, total or 0, 0, 0, 0)
        return (head + struct.pack(">I", strings)).ljust(192, b"\0")

    tagx = b"TAGX" + struct.pack(">II", 12 + len(table), 1) + table
    out = [header(1, 192 + len(tagx), len(entries), 1 if texts else 0) + tagx + b"IDXT\0\0"]
    out.append(header(len(entries), 192 + len(body)) + body + b"IDXT" + places)
    if texts:
        out.append(b"".join(varlen(len(text)) + text for text in texts))
    return out


def contents(titles):
    """The table of contents. A title is (text, level, parent, {tag: values})."""
    texts, places = [], []
    for title, *_ in titles:
        places.append(sum(len(varlen(len(text))) + len(text) for text in texts))
        texts.append(title.encode())
    entries = []
    for i, (_, level, parent, place) in enumerate(titles):
        values = {3: [places[i]], 4: [level], **place}
        if parent is not None:
            values[21] = [parent]
        if children := [k for k, title in enumerate(titles) if title[2] == i]:
            values[22], values[23] = [children[0]], [children[-1]]
        entries.append((f"{i:03}", values))
    return index(entries, [(1, 1, 1), (3, 1, 2), (4, 1, 4), (6, 2, 8), (21, 1, 16), (22, 1, 32), (23, 1, 64)], texts)


def exth(values):
    body = b"".join(struct.pack(">II", kind, len(value) + 8) + value for kind, value in values)
    return b"EXTH" + struct.pack(">II", 12 + len(body), len(values)) + body + b"\0" * (-len(body) % 4)


def book(text, version, title, *, method=2, encoding=65001, values=(), parts=None, files=(), extras=0, base=None):
    """The records of a book. parts are the records of its indexes by the place of their number in the header."""
    packed = [text[i : i + 4096] for i in range(0, len(text), 4096)]
    phrases = Phrases(packed) if method == 17480 else None
    pack = {1: bytes, 2: pack_palmdoc, 17480: phrases.pack if phrases else None}[method]
    tail = b"\x55\x82" if extras == 2 else b""
    records = [pack(part) + tail for part in packed]
    numbers = {}
    for place, more in (parts or {}).items():
        numbers[place] = len(records) + 1
        records += more
    if 192 in numbers:
        numbers[196] = (len(parts[192][0]) - 12) // 8
    if phrases:
        huff = phrases.records()
        numbers[112], numbers[116] = len(records) + 1, len(huff)
        records += huff
    numbers[108] = base if base is not None else len(records) + 1
    records += files
    length = 264 if version >= 8 else 232
    table = exth(list(values))
    name = title.encode() if encoding == 65001 else title.encode("cp1252")
    head = bytearray(16 + length)
    struct.pack_into(">HHIHHHH", head, 0, method, 0, len(text), len(packed), 4096, 0, 0)
    head[16:20] = b"MOBI"
    for i in range(40, 16 + length, 4):
        struct.pack_into(">I", head, i, NONE)
    struct.pack_into(">IIIII", head, 20, length, 2, encoding, 7, version)
    struct.pack_into(">II", head, 84, len(head) + len(table), len(name))
    struct.pack_into(">I", head, 92, 0x0409)
    struct.pack_into(">II", head, 104, version, numbers.pop(108))
    struct.pack_into(">II", head, 112, 0, 0)
    struct.pack_into(">I", head, 128, 0x50)
    struct.pack_into(">I", head, 240, extras)
    for place, number in numbers.items():
        struct.pack_into(">I", head, place, number)
    return [bytes(head) + table + name + b"\0\0", *records]


def database(records, kind=b"BOOKMOBI", name=b"A_book"):
    start = 78 + len(records) * 8 + 2
    head = name.ljust(32, b"\0") + bytes(28) + kind + bytes(8) + struct.pack(">H", len(records))
    for i, record in enumerate(records):
        head += struct.pack(">II", start, i)
        start += len(record)
    return head + b"\0\0" + b"".join(records)


def kf8(*, method=2, base=None, values=(), files=None, extras=0):
    """Two documents: one with two fragments, a style, a drawing and links, and one that a link leads to."""
    pages = [
        (
            '<?xml version="1.0"?><html xmlns="http://www.w3.org/1999/xhtml"><head><title>One</title>'
            '<link rel="stylesheet" type="text/css" href="kindle:flow:0001?mime=text/css"/></head><body aid="0"></body></html>',
            [
                '<h1 aid="1">First – part</h1><p aid="2">See <a href="kindle:pos:fid:0002:off:000000000K">there</a>.</p>',
                '<p><img src="kindle:embed:0001?mime=image/png" alt="p"/><img src="kindle:flow:0002?mime=image/svg+xml" alt=""/></p>',
            ],
        ),
        (
            '<html xmlns="http://www.w3.org/1999/xhtml"><head><title></title></head><body></body></html>',
            ['<p>Before it.</p><p id="there">The second part, the second part.</p>'],
        ),
    ]
    text, skeletons, fragments = b"", [], []
    for number, (skeleton, inside) in enumerate(pages):
        skeleton, start = skeleton.encode(), len(text)
        at = start + skeleton.index(b"</body>")
        text += skeleton
        skeletons.append((f"SKEL{number:010}", {1: [len(inside)], 6: [start, len(skeleton)]}))
        offset = 0
        for part in inside:
            part = part.encode()
            fragments.append((f"{at:010}", {2: [0], 3: [number], 4: [len(fragments)], 6: [offset, len(part)]}))
            text += part
            offset += len(part)
            at += len(part)
    ends = [len(text)]
    for flow in (
        b"@font-face { font-family: F; src: url(kindle:embed:0002?mime=font/ttf); } p { color: #222; }",
        b'<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 3 2">'
        b'<image width="3" height="2" xlink:href="kindle:embed:0001?mime=image/png"/></svg>',
    ):
        text += flow
        ends.append(len(text))
    fdst = b"FDST" + struct.pack(">II", 12, len(ends))
    for start, end in zip([0, *ends], ends):
        fdst += struct.pack(">II", start, end)
    parts = {
        192: [fdst],
        248: index(fragments, [(2, 1, 1), (3, 1, 2), (4, 1, 4), (6, 2, 8)], [b"P-//*[@aid='0']"]),
        252: index(skeletons, [(1, 1, 1), (6, 2, 2)]),
        244: contents([("One", 0, None, {6: [0, 0]}), ("Two", 0, None, {6: [2, 20]}), ("In two", 1, 1, {6: [2, 0]})]),
    }
    return book(text, 8, "A new book", method=method, parts=parts, base=base, values=values, extras=extras, files=files or [])


def font():
    packed, key = bytearray(zlib.compress(FONT)), bytes(range(1, 21))
    for i in range(min(1040, len(packed))):
        packed[i] ^= key[i % 20]
    return b"FONT" + struct.pack(">IIIII", len(FONT), 3, 24 + 20, 20, 24) + key + packed


def small_books():
    shown = (
        "<p height=\"1em\" width=\"0pt\" align=\"center\"><font size=\"5\"><b>One café</b></font></p>"
        "<i><p>Two.</p><p>Three, two, three, two.</p></i><img recindex=\"00001\"/><br/>"
    )
    links = '<html><head><guide><reference type="toc" title="Contents" filepos={toc:010} /></guide></head><body>' + shown
    second = "<mbp:pagebreak/><h2>Second</h2><ul><li>An <a filepos={one:010}>entry</a></li></ul>"
    toc = (
        "<mbp:pagebreak/><p>Contents</p><blockquote><a filepos={one:010}>One</a><blockquote><a filepos={two:010}>Second</a>"
        "</blockquote></blockquote></body></html>"
    )
    whole = links + second + toc
    size = lambda text: len(text.format(toc=0, one=0, two=0).encode("cp1252"))
    places = {"one": size(links[: links.index("<p ")]), "two": size(links + "<mbp:pagebreak/>"), "toc": size(links + second)}
    old = whole.format(**places)
    values = [(100, b"A. Author"), (100, b"B &amp; C"), (503, b"The title"), (524, b"en"), (106, b"2026"), (201, struct.pack(">I", 0))]
    listed = contents([("One", 0, None, {1: [places["one"]]}), ("Second", 1, 0, {1: [places["two"]]})])
    first = book(old.encode("cp1252"), 6, "caf\u00e9", encoding=1252, values=values, files=[PNG, b"\xe9\x8e\r\n"])
    pages = [["OnecaféTwo.Three,two,three,two.", "SecondAnentry", "ContentsOneSecond"], ["One", " Second"]]
    news = [["First–partSeethere.", "Beforeit.Thesecondpart,thesecondpart."], ["One", "Two", " In two"]]

    # A new book behind an old one, whose first record the old one names.
    start = len(first) + 1
    both = book(
        old.encode("cp1252"), 6, "caf\u00e9", encoding=1252, values=[*values, (121, struct.pack(">I", start))],
        files=[PNG, font()],
    )
    start = len(both) + 1
    both = book(
        old.encode("cp1252"), 6, "caf\u00e9", encoding=1252, values=[*values, (121, struct.pack(">I", start))],
        files=[PNG, font()],
    )
    files = [PNG, font()]
    fixed = [(122, b"true"), (126, b"600x800"), (527, b"rtl"), *values]
    plain = "A line & another.\n\nThe <second> line."
    palm = struct.pack(">HHIHHI", 2, 0, len(plain), 1, 4096, 0)
    locked = bytearray(first[0])
    struct.pack_into(">H", locked, 12, 2)
    kfx = kfx_books.small_books(PNG, FONT)
    return {
        "old.mobi": (database(first), "Mobi", *pages),
        "old-index.mobi": (
            database(book(old.encode("cp1252"), 6, "x", encoding=1252, values=values, files=[PNG], parts={244: listed})),
            "Mobi", *pages,
        ),
        "old-phrases.mobi": (
            database(book(old.encode("cp1252"), 6, "x", encoding=1252, values=values, files=[PNG], method=17480, extras=2)),
            "Mobi", *pages,
        ),
        "new.azw3": (database(kf8(values=values, files=files, extras=2)), "Kf8", *news),
        "new-plain.azw3": (database(kf8(values=fixed, files=files, method=1)), "Kf8", *news),
        "new-phrases.azw3": (database(kf8(values=values, files=files, method=17480)), "Kf8", *news),
        "both.mobi": (database([*both, b"BOUNDARY", *kf8(values=values, base=0)]), "Kf8", *news),
        "text.pdb": (database([palm, pack_palmdoc(plain.encode())], b"TEXtREAd"), "PalmDoc", ["Aline&another.The<second>line."], []),
        "locked.mobi": (database([bytes(locked), *first[1:]]), None, [], []),
        **{name: (data, "Kfx" if pages else None, pages, titles) for name, (data, pages, titles) in kfx.items()},
    }


def text_of(epub):
    """The letters of the documents of an EPUB in the order of its spine."""
    with zipfile.ZipFile(epub) as archive:
        package = next(name for name in archive.namelist() if name.endswith(".opf"))
        opf = archive.read(package).decode()
        items = {}
        for item in re.findall(r"<item\s[^>]*>", opf):
            items[re.search(r'\sid="([^"]*)"', item)[1]] = re.search(r'href="([^"]*)"', item)[1]
        texts = []
        for item in re.findall(r"<itemref\s[^>]*>", opf):
            path = package.rpartition("/")[0] + "/" + items[re.search(r'idref="([^"]*)"', item)[1]]
            page = archive.read(path.lstrip("/")).decode()
            page = re.sub(r"<!--.*?-->|<[^>]*>", "", page[page.index("<body") :], flags=re.S)
            texts.append(re.sub(r"\s", "", html.unescape(page)))
        return "".join(texts)


def main():
    folder = Path(sys.argv[1])
    cases, files = {}, {}
    for name, (data, kind, pages, titles) in small_books().items():
        files[name] = data
        cases[name] = {"format": kind, "pages": pages, "titles": titles} if kind else {"isRefused": True}
        if "--seeds" in sys.argv:
            Path(sys.argv[sys.argv.index("--seeds") + 1], name).write_bytes(data)
    for number in BOOKS:
        text = text_of(folder / f"{number}.epub")
        for name, kind in ((f"{number}.kf8.images.mobi", "Kf8"), (f"{number}.kindle.images.mobi", "Mobi")):
            files[name] = (folder / name).read_bytes()
            cases[name] = {"format": kind, "length": len(text), "sha256": hashlib.sha256(text.encode()).hexdigest()}
    (ROOT / "cases").mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(ROOT / "cases" / "kindle.zip", "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for name, data in sorted(files.items()):
            archive.writestr(zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0)), data, zipfile.ZIP_DEFLATED, 9)
    (ROOT / "cases.json").write_text(json.dumps({"schemaVersion": 1, "samples": cases}, indent=2, ensure_ascii=False) + "\n")
    print(len(files), "books,", (ROOT / "cases" / "kindle.zip").stat().st_size, "bytes")


main()
