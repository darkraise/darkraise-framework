#!/usr/bin/env python3
"""JBIG2 streams and their reference decoders: the segment reader, the split of a file into a PDF's globals and page
streams, and one function per decoder that returns a page's bitmap.

    jbig2_reference.py list FILE                       the segments of a .jb2 file
    jbig2_reference.py compare FILE...                 each page through every decoder: sizes, black pixels, agreement
    jbig2_reference.py decode FILE PAGE OUT.pbm [--tool pdfium|jbig2dec|poppler]

PDFium (the pinned wheel jbig2_build.py unpacks) and poppler (the host's pdfimages, optional) read the page from a
one-image PDF this module writes, whose image object they return without rendering; jbig2dec reads the globals and
page streams themselves. A bitmap is (width, height, bytes): rows of (width + 7) / 8 bytes, the first pixel in the
highest bit, 1 black, the bits past the width 0."""

import argparse
import ctypes
import os
import shutil
import struct
import subprocess
import sys
import tempfile
from dataclasses import dataclass, field

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import jbig2_build  # noqa: E402

SIGNATURE = b"\x97JB2\r\n\x1a\n"
UNKNOWN = 0xFFFFFFFF
PAGE_INFORMATION, END_OF_PAGE, END_OF_STRIPE, END_OF_FILE = 48, 49, 50, 51
GENERIC_REGIONS = (36, 38, 39)
TOOL_TIMEOUT_SECONDS = 120


class StreamError(Exception):
    pass


@dataclass
class Segment:
    number: int
    type: int
    page: int = 1
    refs: list = field(default_factory=list)
    data: bytes = b""
    unknown_length: bool = False
    wide_page: bool = False
    deferred: bool = False

    def header(self, page=None):
        page = self.page if page is None else page
        count = len(self.refs)
        size = 1 if self.number <= 256 else 2 if self.number <= 65536 else 4
        out = struct.pack(">IB", self.number,
                          self.type | (0x40 if self.wide_page else 0) | (0x80 if self.deferred else 0))
        out += bytes([count << 5]) if count <= 4 else struct.pack(">I", 0xE0000000 | count) + bytes(count // 8 + 1)
        out += b"".join(ref.to_bytes(size, "big") for ref in self.refs)
        out += struct.pack(">I", page) if self.wide_page else bytes([page])
        return out + struct.pack(">I", UNKNOWN if self.unknown_length else len(self.data))


def parse(data, embedded=False):
    """The segments of a file (sequential or random access), or of a stream without a file header."""
    pos, random_access = 0, False
    if not embedded:
        if not data.startswith(SIGNATURE):
            raise StreamError("no JBIG2 file header")
        random_access = not data[8] & 1
        pos = 9 if data[8] & 2 else 13
    segments, lengths = [], []

    def body(segment, length):
        nonlocal pos
        if length == UNKNOWN:
            end = data.index(b"\0\0" if data[pos + 17] & 1 else b"\xff\xac", pos + 18)
            length = end + 6 - pos
        segment.data = data[pos:pos + length]
        pos += length

    while pos < len(data):
        number, flags = struct.unpack_from(">IB", data, pos)
        pos += 5
        count = data[pos] >> 5
        if count == 7:
            count = struct.unpack_from(">I", data, pos)[0] & 0x1FFFFFFF
            pos += 4 + count // 8 + 1
        else:
            pos += 1
        size = 1 if number <= 256 else 2 if number <= 65536 else 4
        refs = [int.from_bytes(data[pos + i * size:pos + (i + 1) * size], "big") for i in range(count)]
        pos += count * size
        wide = bool(flags & 0x40)
        page = struct.unpack_from(">I", data, pos)[0] if wide else data[pos]
        pos += 4 if wide else 1
        length = struct.unpack_from(">I", data, pos)[0]
        pos += 4
        segment = Segment(number, flags & 63, page, refs, b"", length == UNKNOWN, wide, bool(flags & 0x80))
        segments.append(segment)
        lengths.append(length)
        if not random_access:
            body(segment, length)
        if segment.type == END_OF_FILE:
            break
    if random_access:
        for segment, length in zip(segments, lengths):
            body(segment, length)
    return segments


def file_bytes(segments, random_access=False, pages=None):
    """A .jb2 file of the segments; pages None leaves the page count out of the header."""
    out = SIGNATURE + bytes([(0 if random_access else 1) | (2 if pages is None else 0)])
    if pages is not None:
        out += struct.pack(">I", pages)
    if random_access:
        return out + b"".join(s.header() for s in segments) + b"".join(s.data for s in segments)
    return out + b"".join(s.header() + s.data for s in segments)


def page_numbers(segments):
    return [s.page for s in segments if s.type == PAGE_INFORMATION]


def embedded(segments, page):
    """The globals and page streams a PDF holds for one page: no file header, end of page or end of file, and page
    association 1 (PDF 32000-1, 7.4.7)."""
    globals_ = b"".join(s.header() + s.data for s in segments if s.page == 0 and s.type != END_OF_FILE)
    body = b"".join(s.header(1) + s.data for s in segments
                    if s.page == page and s.type not in (END_OF_PAGE, END_OF_FILE))
    return globals_, body


def page_size(segments, page):
    width = height = last = None
    for s in segments:
        if s.page == page and s.type == PAGE_INFORMATION:
            width, height = struct.unpack_from(">II", s.data)
        elif s.page == page and s.type == END_OF_STRIPE:
            last = struct.unpack(">I", s.data)[0] + 1
    return width, last if height == UNKNOWN else height


def pdf(globals_, body, width, height):
    """A one-page PDF whose only content is the image."""
    content = b"%d 0 0 %d 0 0 cm /I Do" % (width, height)
    parameters = b"/DecodeParms<</JBIG2Globals 6 0 R>>" if globals_ else b""
    objects = [
        b"<</Type/Catalog/Pages 2 0 R>>",
        b"<</Type/Pages/Kids[3 0 R]/Count 1>>",
        b"<</Type/Page/Parent 2 0 R/MediaBox[0 0 %d %d]/Contents 4 0 R/Resources<</XObject<</I 5 0 R>>>>>>"
        % (width, height),
        b"<</Length %d>>stream\n%s\nendstream" % (len(content), content),
        b"<</Type/XObject/Subtype/Image/Width %d/Height %d/ColorSpace/DeviceGray/BitsPerComponent 1"
        b"/Filter/JBIG2Decode%s/Length %d>>stream\n%s\nendstream" % (width, height, parameters, len(body), body),
    ]
    if globals_:
        objects.append(b"<</Length %d>>stream\n%s\nendstream" % (len(globals_), globals_))
    out, offsets = b"%PDF-1.7\n", []
    for i, text in enumerate(objects):
        offsets.append(len(out))
        out += b"%d 0 obj\n%s\nendobj\n" % (i + 1, text)
    table = b"".join(b"%010d 00000 n \n" % offset for offset in offsets)
    return out + (b"xref\n0 %d\n0000000000 65535 f \n%strailer<</Size %d/Root 1 0 R>>\nstartxref\n%d\n%%%%EOF\n"
                  % (len(objects) + 1, table, len(objects) + 1, len(out)))


def clear_padding(width, height, rows):
    stride = (width + 7) // 8
    rows = bytearray(rows[:stride * height])
    if width & 7:
        mask = 0xFF00 >> (width & 7) & 0xFF
        for y in range(height):
            rows[(y + 1) * stride - 1] &= mask
    return width, height, bytes(rows)


def read_pbm(data):
    fields, pos = [], 2
    if data[:2] != b"P4":
        raise StreamError("not a raw PBM")
    while len(fields) < 2:
        while data[pos] in b" \t\r\n":
            pos += 1
        start = pos
        while data[pos] not in b" \t\r\n":
            pos += 1
        fields.append(int(data[start:pos]))
    return clear_padding(*fields, data[pos + 1:])


def write_pbm(bitmap):
    return b"P4\n%d %d\n" % bitmap[:2] + bitmap[2]


def read_bmp(data):
    """A 1-bit BMP as a bitmap, its dark palette entry black."""
    offset, = struct.unpack_from("<I", data, 10)
    width, height = struct.unpack_from("<ii", data, 18)
    stride, row_bytes = (width + 31) // 32 * 4, (width + 7) // 8
    flip = 0xFF if data[54] == 0 else 0
    rows = b"".join(bytes(b ^ flip for b in data[offset + y * stride:offset + y * stride + row_bytes])
                    for y in (range(height - 1, -1, -1) if height > 0 else range(-height)))
    return clear_padding(width, abs(height), rows)


def with_jbig2dec(globals_, body, width, height):
    """jbig2dec's page, or None when it reports a failure or gives none."""
    tool = os.path.join(jbig2_build.tool_dir(), "bin", "jbig2dec")
    with tempfile.TemporaryDirectory() as work:
        page, out = os.path.join(work, "page"), os.path.join(work, "out.pbm")
        with open(page, "wb") as f:
            f.write(body)
        command = [tool, "-q", "-o", out]
        if globals_:
            with open(os.path.join(work, "globals"), "wb") as f:
                f.write(globals_)
            command += [os.path.join(work, "globals"), page]
        else:
            command += ["-e", page]
        subprocess.run(command, capture_output=True, timeout=TOOL_TIMEOUT_SECONDS)
        if not os.path.isfile(out) or not os.path.getsize(out):
            return None
        with open(out, "rb") as f:
            return read_pbm(f.read())


def with_poppler(globals_, body, width, height):
    """The host's pdfimages, a witness only: None where it is not installed or fails."""
    tool = shutil.which("pdfimages")
    if not tool:
        return None
    with tempfile.TemporaryDirectory() as work:
        with open(os.path.join(work, "page.pdf"), "wb") as f:
            f.write(pdf(globals_, body, width, height))
        subprocess.run([tool, os.path.join(work, "page.pdf"), os.path.join(work, "i")], capture_output=True,
                       timeout=TOOL_TIMEOUT_SECONDS)
        out = os.path.join(work, "i-000.pbm")
        if not os.path.isfile(out):
            return None
        with open(out, "rb") as f:
            return read_pbm(f.read())


_pdfium = None


def pdfium_library():
    global _pdfium
    if _pdfium is None:
        sys.path.insert(0, os.path.join(jbig2_build.tool_dir(), "pdfium"))
        import pypdfium2.raw
        pypdfium2.raw.FPDF_InitLibrary()
        _pdfium = pypdfium2.raw
    return _pdfium


def with_pdfium(globals_, body, width, height):
    """PDFium's page, or None when it refuses the stream."""
    raw = pdfium_library()
    text = pdf(globals_, body, width, height)
    # PDFium reads the document's bytes until it is closed, so the buffer must outlive this call.
    buffer = ctypes.create_string_buffer(text, len(text))
    document = raw.FPDF_LoadMemDocument(buffer, len(text), None)
    page = raw.FPDF_LoadPage(document, 0)
    try:
        bitmap = raw.FPDFImageObj_GetBitmap(raw.FPDFPage_GetObject(page, 0))
        if not bitmap:
            return None
        width, height = raw.FPDFBitmap_GetWidth(bitmap), raw.FPDFBitmap_GetHeight(bitmap)
        stride = raw.FPDFBitmap_GetStride(bitmap)
        step = {raw.FPDFBitmap_Gray: 1, raw.FPDFBitmap_BGR: 3, raw.FPDFBitmap_BGRx: 4,
                raw.FPDFBitmap_BGRA: 4}[raw.FPDFBitmap_GetFormat(bitmap)]
        samples = ctypes.string_at(raw.FPDFBitmap_GetBuffer(bitmap), stride * height)
        raw.FPDFBitmap_Destroy(bitmap)
        rows = bytearray()
        for y in range(height):
            line = samples[y * stride:y * stride + width * step:step]
            bits = "".join("0" if sample else "1" for sample in line) + "0" * (-width % 8)
            rows += int(bits, 2).to_bytes((width + 7) // 8, "big")
        return width, height, bytes(rows)
    finally:
        raw.FPDF_ClosePage(page)
        raw.FPDF_CloseDocument(document)


DECODERS = {"pdfium": with_pdfium, "jbig2dec": with_jbig2dec, "poppler": with_poppler}


def black(bitmap):
    return sum(b.bit_count() for b in bitmap[2])


def main(argv):
    parser = argparse.ArgumentParser(prog="jbig2_reference.py", description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("command", choices=("list", "compare", "decode"))
    parser.add_argument("arguments", nargs="+")
    parser.add_argument("--tool", choices=tuple(DECODERS), default="pdfium")
    args = parser.parse_args(argv)
    if args.command == "decode":
        path, page, out = args.arguments
        with open(path, "rb") as f:
            segments = parse(f.read())
        bitmap = DECODERS[args.tool](*embedded(segments, int(page)), *page_size(segments, int(page)))
        if bitmap is None:
            print(f"{args.tool} gives no bitmap", file=sys.stderr)
            return 1
        with open(out, "wb") as f:
            f.write(write_pbm(bitmap))
        return 0
    for path in args.arguments:
        with open(path, "rb") as f:
            segments = parse(f.read())
        if args.command == "list":
            for s in segments:
                print(f"{s.number} type {s.type} page {s.page} refs {s.refs} {len(s.data)} bytes {s.data[:24].hex()}")
            continue
        for page in page_numbers(segments):
            size = page_size(segments, page)
            results = {name: decode(*embedded(segments, page), *size) for name, decode in DECODERS.items()}
            print(os.path.basename(path), page, size, {
                name: "none" if bitmap is None else f"{black(bitmap)} black" + ("" if bitmap == results["pdfium"]
                                                                                 else " DIFFERS")
                for name, bitmap in results.items()})
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
