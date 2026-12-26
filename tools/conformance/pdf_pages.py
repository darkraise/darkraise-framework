#!/usr/bin/env python3
"""Packs the pictures of the PDF corpus: tests/assets/verification/conformance/pdf (cases/pages.zip, pages.json).

The archive holds under pdf/ the files PDFium's testing/resources/pixel has as templates, under pdfium/ PDFium's picture of the
first three pages of each of them and of each file of cases/pdfium.zip, and under approved/ the framework's own picture of
each page that differs from PDFium's in more than SHARE of its pixels. pages.json lists the pages, those with the key of the
reason in REASONS; a page that differs without one fails the run, and so does a reason that no page needs.

Usage, after building tests/Darkraise.Tests, with pypdfium2 5, numpy and Pillow in the interpreter:
  pdf_pages.py pack RESOURCES                                writes the archive without approved pictures
  DARKRAISE_PDF_PICTURES=DIR <run PdfPictureTests>           writes the framework's pictures into DIR
  pdf_pages.py approve DIR                                   compares them and adds the approved ones
"""

import io
import json
import re
import sys
import zipfile
from pathlib import Path

from pdf_generate import ARCHIVE, LEFT_OUT, PASSWORDS, ROOT, start_pdfium

PICTURES = ROOT / "cases" / "pages.zip"
PAGES = 3
# A pixel differs when a part of its colour is further than this from the other's; the share of such pixels may be this.
DISTANCE = 48
SHARE = 0.005
# PDFium shows an empty sheet for a page that is not in the file.
WITHOUT_PAGES = {"pixel/bug_830221.pdf"}
REASONS = {
    "alpha": "PDFium applies a constant alpha twice to a glyph drawn by a program, and not at all to a coloured tile.",
    "checked": "The picture is PDFium's own expected one: the version that made pdfium/ still had the bug that the file is for.",
    "colors": "The colours are what the file says; PDFium's shading comes out in others.",
    "damaged": "The file is damaged and PDFium gives up where the rest can be read.",
    "dot": "PDFium draws a line of no length a pixel longer.",
    "empty": "PDFium shows nothing of a page that can be drawn.",
    "font": "The font is not in the file, and the one in its place is not the same.",
    "form": "Form fields and free text without an appearance are not drawn.",
    "jpx": "PDFium leaves out the alpha or the colour space of a JPEG 2000 picture.",
    "mesh": "PDFium draws a mesh's patches with other steps.",
    "text": "The edges of turned or small text fall on other parts of the pixels.",
    "tile": "PDFium rounds the size of small tiles, or of an image in a glyph, to whole pixels.",
}
DIFFERENT = {
    page: reason
    for reason, pages in {
        "alpha": "pixel/bug_1693.0 pixel/bug_1746.0",
        "checked": "pixel/bug_1304714.0 pixel/bug_394767650.0 pixel/bug_41470360.0 pixel/bug_42270732.0 "
        "pixel/bug_42270979_1.0 pixel/bug_42270979_2.0 pixel/bug_42270979_3.0 pixel/bug_845697.0",
        "colors": "pixel/bug_42271010.0",
        "damaged": "pixel/bug_412524377.1 pixel/bug_524043_6.0 pixel/bug_543018_2.0 pixel/bug_557223.0 pixel/bug_603518.0",
        "dot": "pixel/bug_1983.0",
        "empty": "linearized_bug_1055.1 linearized_bug_1055.2",
        "font": "bug_650.0 pixel/bug_42270459_2.0 pixel/bug_601362.0 pixel/bug_736703.0 pixel/bug_846.0 pixel/bug_909762.0",
        "form": "bug_707673.0 freetext_annotation_without_da.0 listbox_form.0 pixel/bug_1372651.0 pixel/bug_40643646.0 "
        "pixel/bug_477200528.0 pixel/bug_733528.0 pixel/checkboxes.0 pixel/freetext_annotation_with_da.0 "
        "pixel/freetext_annotation_without_da.0 pixel/scrollable_widgets1.0 pixel/scrollable_widgets2.0 "
        "pixel/text_form_custom_font.0 pixel/text_form_multiline.0",
        "jpx": "pixel/jpxdecode.0 pixel/jpxdecode_smask_in_data_2.0 pixel/jpxdecode_with_mismatch_colorspace.0 "
        "pixel/jpxdecode_without_bitspercomponent.0 pixel/jpxdecode_without_colorspace.0",
        "mesh": "pixel/shade-tensor.0 pixel/shade.0",
        "text": "bug_642.0 cropped_text.2 rotated_text.0 split_streams.0 text_in_page_marked.0 "
        "text_in_page_marked_indirect.0",
        "tile": "pixel/bug_42270577.0 pixel/type3_xobject.0",
    }.items()
    for page in pages.split()
}


def include(path):
    text = b""
    for line in path.read_bytes().splitlines(True):
        name = re.match(rb"\s*\{\{include\s+(\S+)\}\}", line)
        text += include(path.parent / name[1].decode()) if name else line
    return text


def expand(path):
    """What PDFium's testing/tools/fixup_pdf_template.py makes of a template."""
    lines = include(path).splitlines(True)
    lengths, inside, size = [], False, 0
    for line in lines:
        if line.startswith(b"endstream"):
            inside = False
            lengths.append(size)
        elif inside:
            size += len(line)
        elif line.startswith(b"stream"):
            inside, size = True, 0
    out, objects, table, stream = bytearray(), {}, 0, 0
    for line in lines:
        stream += line.startswith(b"endstream")
        if b"{{streamlen}}" in line:
            line = line.replace(b"{{streamlen}}", b"/Length %d" % (lengths[stream] if stream < len(lengths) else 0))
        line = line.replace(b"{{header}}", b"%PDF-1.7\n%\xa0\xf2\xa4\xf4")
        head = re.search(rb"\{\{object (\d+) (\d+)\}\}", line)
        if head:
            objects[int(head[1])] = (len(out) + head.start(), int(head[2]))
            line = line.replace(head[0], b"%s %s obj" % (head[1], head[2]))
        last = max(objects, default=0)
        if b"{{xref}}" in line:
            table = len(out)
            free = b"0000000000 65535 f \n"
            entries = b"".join(b"%010d %05d n \n" % objects[i] if i in objects else free for i in range(1, last + 1))
            line = line.replace(b"{{xref}}", (b"xref\n0 %d\n" % (last + 1) + free + entries).rstrip(b"\n"))
        line = line.replace(b"{{trailer}}", b"trailer <<\n  /Root 1 0 R\n  /Size %d\n>>" % (last + 1))
        line = line.replace(b"{{trailersize}}", b"/Size %d" % (last + 1))
        line = re.sub(rb"\{\{startxrefobj (\d+) \d+\}\}", lambda at: b"startxref\n%d" % objects[int(at[1])][0], line)
        line = line.replace(b"{{startxref}}", b"startxref\n%d" % table)
        if b"{{" in line:
            sys.exit(f"{path}: {line}")
        out += line
    return bytes(out)


def png(pixels):
    from PIL import Image

    data = io.BytesIO()
    Image.fromarray(pixels).save(data, "PNG", optimize=True)
    return data.getvalue()


def pages_pdfium(name, data):
    """PDFium's pictures of a file's first pages, a pixel a point, on white."""
    import numpy
    import pypdfium2

    try:
        document = pypdfium2.PdfDocument(data, password=PASSWORDS.get(name) or None)
    except pypdfium2.PdfiumError:
        return
    document.init_forms()
    for index in range(min(PAGES, len(document))):
        try:
            bitmap = document[index].render(force_bitmap_format=pypdfium2.raw.FPDFBitmap_BGRA, rev_byteorder=True)
        except (pypdfium2.PdfiumError, ValueError):
            # No page, or one without a size.
            continue
        pixels = numpy.frombuffer(bitmap.buffer, numpy.uint8).reshape(bitmap.height, bitmap.width, 4)
        yield f"{name.removesuffix('.pdf')}.{index}", png(pixels[..., :3])


def write(files):
    with zipfile.ZipFile(PICTURES, "w") as out:
        for name in sorted(files):
            entry = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED if name.endswith(".pdf") else zipfile.ZIP_STORED
            entry.external_attr = 0o644 << 16
            out.writestr(entry, files[name], compresslevel=9)


def write_list(pages):
    result = {"schemaVersion": 1, "distance": DISTANCE, "share": SHARE, "reasons": REASONS, "pages": pages}
    (ROOT / "pages.json").write_text(json.dumps(result, indent=1, ensure_ascii=False) + "\n")


def pack(resources):
    start_pdfium()
    with zipfile.ZipFile(ARCHIVE) as archive:
        documents = {name: archive.read(name) for name in archive.namelist()}
    files = {}
    for path in resources.glob("pixel/*.in"):
        name = f"pixel/{path.stem}.pdf"
        if name in documents or name in LEFT_OUT:
            continue
        documents[name] = files[f"pdf/{name}"] = expand(path)
    count = len(files)
    for name in sorted(documents.keys() - WITHOUT_PAGES):
        for page, picture in pages_pdfium(name, documents[name]):
            files[f"pdfium/{page}.png"] = picture
    write(files)
    write_list({name[7:-4]: None for name in sorted(files) if name.startswith("pdfium/")})
    print(f"{count} documents, {len(files) - count} pictures, {PICTURES.stat().st_size} bytes")


def approve(drawn):
    import numpy
    from PIL import Image

    with zipfile.ZipFile(PICTURES) as archive:
        files = {name: archive.read(name) for name in archive.namelist() if not name.startswith("approved/")}
    pages, unknown = {}, []
    for name in sorted(files):
        if not name.startswith("pdfium/"):
            continue
        page = name[7:-4]
        theirs = numpy.asarray(Image.open(io.BytesIO(files[name]))).astype(int)
        path = drawn / f"{page}.png"
        ours = numpy.asarray(Image.open(path).convert("RGB")).astype(int) if path.exists() else theirs[:0]
        if path.exists() and all(abs(a - b) <= 1 for a, b in zip(ours.shape, theirs.shape)):
            height, width = min(ours.shape[0], theirs.shape[0]), min(ours.shape[1], theirs.shape[1])
            share = (abs(ours[:height, :width] - theirs[:height, :width]).max(2) > DISTANCE).mean()
        else:
            share = 1
        pages[page] = DIFFERENT.get(page)
        if (share > SHARE) != (page in DIFFERENT):
            unknown.append(f"{page}: {share:.2%}")
        elif page in DIFFERENT and path.exists():
            files[f"approved/{page}.png"] = png(ours.astype(numpy.uint8))
    unused = REASONS.keys() ^ set(DIFFERENT.values())
    if unknown or unused:
        sys.exit("\n".join([*unknown, *unused]))
    write(files)
    write_list(pages)
    print(f"{len(pages)} pages, {len(DIFFERENT)} approved, {PICTURES.stat().st_size} bytes")


if __name__ == "__main__":
    {"pack": pack, "approve": approve}[sys.argv[1]](Path(sys.argv[2]))
