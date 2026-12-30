"""Small Kindle books in the KFX format, for kindle_generate.py: containers of values in the binary form of Amazon Ion.

A name of the format is its number, as in the table of kfx_converter (MIT); a name of a file is a Name and gets a number of its
own. The books have what the parts of the format can say, more than the free converters write.
"""

import struct

FIRST_OWN = 852
TEXT, CONTAINER, IMAGE, LIST, ITEM, TABLE, ROW, RULE = 269, 270, 271, 276, 277, 278, 279, 596


class Sym(int):
    """The number of a name that every file knows."""


class Name(str):
    """A name that the file gives."""


class Writer:
    def __init__(self):
        self.names = []

    def number(self, name):
        if name not in self.names:
            self.names.append(name)
        return FIRST_OWN + self.names.index(name)

    def value(self, value):
        if value is None:
            return b"\x0f"
        if isinstance(value, bool):
            return b"\x11" if value else b"\x10"
        if isinstance(value, (Sym, Name)):
            return tagged(7, magnitude(self.number(value) if isinstance(value, Name) else value))
        if isinstance(value, int):
            return tagged(2 if value >= 0 else 3, magnitude(abs(value)))
        if isinstance(value, float):
            # A decimal: the digits before a power of ten.
            digits, power = round(value * 1000), 3
            while power and digits % 10 == 0:
                digits, power = digits // 10, power - 1
            sign, body = 0x80 if digits < 0 else 0, magnitude(abs(digits))
            body = (b"\0" + body if body and body[0] & 0x80 else body or b"\0")
            return tagged(5, bytes([0x80 | (0x40 if power else 0) | power, body[0] | sign]) + body[1:])
        if isinstance(value, str):
            return tagged(8, value.encode())
        if isinstance(value, list):
            return tagged(11, b"".join(map(self.value, value)))
        fields = ((self.number(name) if isinstance(name, Name) else name, field) for name, field in value.items())
        body = b"".join(varint(name) + self.value(field) for name, field in fields)
        # A structure of one byte would be one whose fields are in order.
        return tagged(13, body)


def magnitude(number):
    return number.to_bytes((number.bit_length() + 7) // 8, "big")


def varint(number):
    out = [number & 0x7F | 0x80]
    while number := number >> 7:
        out.insert(0, number & 0x7F)
    return bytes(out)


def tagged(kind, body):
    return bytes([kind << 4 | len(body)]) + body if len(body) < 14 else bytes([kind << 4 | 14]) + varint(len(body)) + body


def ion(body):
    return b"\xe0\x01\x00\xea" + body


def container(parts, *, protection=0, packing=0, imported=851):
    """A file of parts: (kind, name, value or bytes)."""
    writer = Writer()
    head = ion(writer.value({410: packing, 411: protection}))
    index, bodies = b"", b""
    for kind, name, value in parts:
        body = value if isinstance(value, bytes) else ion(writer.value(value))
        part = b"ENTY" + struct.pack("<HI", 1, 10 + len(head)) + head + body
        number = writer.number(name) if isinstance(name, Name) else name
        index += struct.pack("<IIQQ", number, kind, len(bodies), len(part))
        bodies += part
    table = writer.value({6: [{4: "YJ_symbols", 5: 10, 8: imported}], 7: [str(name) for name in writer.names]})
    # The table is marked as one, by an annotation.
    table = ion(tagged(14, varint(1) + varint(3) + table))
    start = 18 + len(index)
    info = ion(
        writer.value({409: "CR!TEST", 410: 0, 411: 0, 412: 4096, 413: 18, 414: len(index), 415: start, 416: len(table)})
    )
    header = b"CONT" + struct.pack("<HIII", 2, start + len(table) + len(info), start + len(table), len(info))
    return header + index + table + info + bodies


def em(number):
    return {307: float(number), 306: Sym(308)}


def text(number, index, **more):
    return {155: number, 159: Sym(TEXT), 145: {4: Name("content_1"), 403: index}} | more


def part(start, length, **more):
    return {143: start, 144: length} | {int(key[1:]): value for key, value in more.items()}


def new_book(png, font):
    texts = [
        "First things",
        "Once upon a \U0001f600 time, bold and both, H2O. See there or outside or never.",
        "Kanji \u6f22\u5b57 here",
        "One",
        "Two",
        "Inner",
        "Head",
        "Cell",
        "A note.",
        "two  gaps\nand a line",
        "Second",
        "The second part, where a link ends inside.",
    ]
    marks = [
        part(20, 13, _157=Name("bold")),
        part(29, 4, _157=Name("both")),
        # Reaches over the end of the one before it.
        part(31, 4, _157=Name("lined")),
        part(36, 1, _157=Name("low")),
        part(44, 5, _179=Name("inside")),
        part(53, 7, _179=Name("outside"), _157=Name("lined")),
        part(64, 5, _179=Name("script")),
        part(500, 5, _157=Name("bold")),
    ]
    table = {
        155: 30, 159: Sym(TABLE), 152: [{56: {307: 40.0, 306: Sym(314)}}, {56: {307: 60.0, 306: Sym(314)}}],
        146: [
            {159: Sym(151), 146: [{159: Sym(ROW), 146: [{159: Sym(CONTAINER), 148: 2, 146: [text(31, 6)]}]}]},
            {159: Sym(454), 146: [{159: Sym(ROW), 146: [text(32, 7), {159: Sym(IMAGE), 175: Name("picture")}]}]},
        ],
    }
    first = [
        text(10, 0) | {790: 1, 157: Name("title")},
        text(11, 1) | {157: Name("drop"), 142: marks},
        text(12, 2) | {142: [part(6, 2, _756="\u304b\u3093\u3058")]},
        {155: 13, 159: Sym(TEXT), 146: ["With ", {155: 14, 159: Sym(IMAGE), 601: Sym(283), 175: Name("picture"), 584: "a <picture>"}, " in it."]},
        # A part of its own.
        Name("items"),
        table,
        {155: 40, 159: Sym(RULE)},
        {155: 41, 159: Sym(CONTAINER), 615: Sym(281), 146: [text(42, 8)]},
        text(43, 9),
        {155: 44, 159: Sym(IMAGE), 175: Name("gone"), 584: "A lost picture"},
    ]
    items = {
        155: 20, 159: Sym(LIST), 100: Sym(343), 104: 3,
        146: [text(21, 3) | {159: Sym(ITEM)}, {155: 22, 159: Sym(ITEM), 146: [text(23, 4), {159: Sym(LIST), 146: [text(24, 5) | {159: Sym(ITEM)}]}]}],
    }
    entry = lambda label, number, *more: {241: {244: label}, 246: {155: number, 143: 0}, 247: list(more)}
    values = {"title": "The new book", "author": "A. Author", "language": "en", "cover_image": "picture", "ASIN": "B000000001"}
    metadata = [{492: key, 307: value} for key, value in values.items()] + [{492: "author", 307: "B & C"}]
    return [
        (490, 348, {491: [{495: "kindle_title_metadata", 258: metadata}]}),
        (538, 348, {169: [{178: Sym(351), 170: [Name("one"), Name("two")]}], 192: Sym(376)}),
        (389, 348, [{178: Sym(351), 392: [{235: Sym(236), 247: []}, Name("toc")]}]),
        (391, Name("toc"), {235: Sym(212), 247: [entry("One", 10, entry("A table", 30)), Name("unit")]}),
        (393, Name("unit"), entry("Two", 2)),
        (260, Name("one"), {174: Name("one"), 141: [{155: 1, 159: Sym(TEXT), 176: Name("story_1")}]}),
        (260, Name("two"), {174: Name("two"), 141: [{155: 2, 159: Sym(TEXT), 176: Name("story_2")}]}),
        (259, Name("story_1"), {176: Name("story_1"), 146: first}),
        (259, Name("story_2"), {176: Name("story_2"), 146: [text(50, 10) | {790: 1}, text(51, 11)]}),
        (608, Name("items"), items),
        (145, Name("content_1"), {4: Name("content_1"), 146: texts}),
        (157, Name("title"), {173: Name("title"), 13: Sym(361), 16: {307: 1.5, 306: Sym(505)}, 34: Sym(320), 47: {307: 1.0, 306: Sym(310)}, 11: "F,serif"}),
        (157, Name("bold"), {13: Sym(361)}),
        (157, Name("both"), {13: Sym(361), 12: Sym(382), 10: "de"}),
        (157, Name("lined"), {23: Sym(328), 19: 0xFFA00000}),
        (157, Name("low"), {44: Sym(371)}),
        (157, Name("drop"), {125: 2, 126: 1, 36: em(1), 789: Sym(353)}),
        (266, Name("inside"), {180: Name("inside"), 183: {155: 51, 143: 16}}),
        (266, Name("outside"), {180: Name("outside"), 186: "https://example.org/?a=1&b=2"}),
        (266, Name("script"), {180: Name("script"), 186: "javascript:alert(1)"}),
        (164, Name("picture"), {175: Name("picture"), 165: "resource/picture", 161: Sym(284), 162: "image/png"}),
        (417, Name("resource/picture"), png),
        (262, Name("face"), {11: "F", 165: "resource/font", 13: Sym(361)}),
        (418, Name("resource/font"), font),
    ]


def old_book(png):
    """Its metadata have numbers as names, its texts stand in the elements, and a page is there for turned devices only."""
    page = lambda story, **more: {155: 1, 159: Sym(CONTAINER), 176: Name(story)} | more
    cover = page("cover") | {156: Sym(326), 66: 1400, 67: 2100}
    return [
        (258, 348, {153: "The old book", 222: "A. Author", 10: "ja", 424: Name("picture"), 216: Sym(221), 169: [{170: [Name("c"), Name("t")]}]}),
        (260, Name("c"), {141: [{171: [Sym(525)], 159: Sym(TEXT), 176: Name("turned")}, cover]}),
        (260, Name("t"), {141: [{155: 3, 159: Sym(TEXT), 176: Name("words")}]}),
        (259, Name("cover"), {146: [{159: Sym(IMAGE), 175: Name("picture")}]}),
        (259, Name("words"), {146: [{155: 4, 159: Sym(TEXT), 145: "Words of their own."}, {159: Sym(TEXT)}]}),
        (164, Name("picture"), {175: Name("picture"), 165: "resource/picture"}),
        (417, Name("resource/picture"), png),
    ]


def small_books(png, font):
    """By name: the file, its texts without spaces and its table of contents; no text where it is refused."""
    new = new_book(png, font)
    first = (
        "FirstthingsOnceupona\U0001f600time,boldandboth,H2O.Seethereoroutsideornever.Kanji\u6f22\u5b57\u304b\u3093\u3058here"
        "Withinit.OneTwoInnerHeadCellAnote.twogapsandalineAlostpicture"
    )
    second = "SecondThesecondpart,wherealinkendsinside."
    pdf = [(164, Name("page"), {175: Name("page"), 165: "resource/page", 161: Sym(565)})]
    return {
        "new.kfx": (container(new), [first, second], ["One", " A table", "Two"]),
        # Ion counts the names of a table from behind its own nine on.
        "new-counted.kfx": (container(new, imported=842), [first, second], ["One", " A table", "Two"]),
        "old.kfx": (container(old_book(png)), ["", "Wordsoftheirown."], []),
        "locked.kfx": (container(new, protection=1), None, []),
        "packed.kfx": (container(new, packing=1), None, []),
        "pdf.kfx": (container(new + pdf), None, []),
    }
