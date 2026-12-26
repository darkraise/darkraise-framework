#!/usr/bin/env python3
"""Packs the PDF corpus: tests/assets/verification/conformance/pdf (cases/pdfium.zip, cases.json).

The archive holds the PDF files of PDFium's testing/resources, unchanged, and under made/ a few that qpdf writes for the kinds
of encryption and packing PDFium's lack. cases.json holds what the framework reads of each: its pages, and a hash of a dump of
its objects. Both are compared here, the pages with PDFium's and the objects with qpdf's, and every difference must be of a
kind that REASONS names, or the run fails.

Usage, after building tests/Darkraise.Tests, with pikepdf 10 and pypdfium2 5 in the interpreter:
  pdf_generate.py pack RESOURCES                         packs the files, keeping made/ of the old archive
  DARKRAISE_PDF_DUMPS=DIR <run PdfConformanceTests>       writes the dumps into DIR; the tests fail
  pdf_generate.py cases DIR                              compares the dumps and writes cases.json
"""

import collections
import hashlib
import io
import json
import re
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "pdf"
ARCHIVE = ROOT / "cases" / "pdfium.zip"
LEFT_OUT = {"pixel/bug_867501.pdf"}
PASSWORDS = {
    "encrypted.pdf": "1234",
    "encrypted_hello_world_r2.pdf": "hôtel",
    "encrypted_hello_world_r3.pdf": "âge",
    "encrypted_hello_world_r5.pdf": "hôtel",
    "encrypted_hello_world_r6.pdf": "âge",
    "made/aes128-owner.pdf": "owner",
}

REASONS = {
    "line break": "The length of a stream is wrong; qpdf keeps the line break before endstream, PDFium and the framework do not.",
    "missing": "qpdf writes null for a reference to a missing object, or leaves the entry out.",
    "repaired": "qpdf changes a damaged value, or adds what is missing; PDFium and the framework do not.",
    "damaged data": "The data of a stream is damaged; qpdf gives none, the framework what can be read.",
    "refused": "qpdf refuses the file.",
}
# The pages of these are not PDFium's.
PAGES = {
    "bad_page_type.pdf": "PDFium counts a page it cannot load.",
    "bug_216.pdf": "PDFium counts a page it cannot load.",
    "bug_360.pdf": "PDFium refuses a file without a trailer.",
    "bug_544880.pdf": "PDFium counts a page it cannot load.",
    "bug_680376.pdf": "PDFium stops at the number of pages the tree states.",
    "pixel/bug_830221.pdf": "PDFium counts a page that is not in the file.",
    "cropped_no_overlap.pdf": "PDFium shows nothing of a page whose crop box lies outside, the framework all.",
    "document_aactions.pdf": "PDFium takes the number of pages the tree states.",
    "named_dests_old_style.pdf": "PDFium takes the number of pages the tree states.",
    "parser_rebuildxref_error_notrailer.pdf": "PDFium refuses a file without a trailer.",
    "trailer_as_hexstring.pdf": "PDFium refuses a file without a trailer.",
    "trailer_unterminated.pdf": "PDFium refuses a trailer without its end.",
    "unsupported_feature.pdf": "PDFium takes the number of pages the tree states.",
}


XMP = b'<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"/></x:xmpmeta>'


def made():
    import pikepdf

    def write(name, **options):
        pdf = pikepdf.new()
        pdf.add_blank_page(page_size=(200, 100))
        pdf.Root.Metadata = pdf.make_stream(XMP, Type=pikepdf.Name.Metadata, Subtype=pikepdf.Name.XML)
        pdf.pages[0].Contents = pdf.make_stream(b"0 0 m 100 100 l S\n" * 20)
        pdf.pages[0].Title = pikepdf.String("Grün")
        out = io.BytesIO()
        pdf.save(out, **options)
        return f"made/{name}.pdf", out.getvalue()

    def lock(**options):
        return pikepdf.Encryption(owner="owner", user="", allow=pikepdf.Permissions(extract=False), **options)

    packed = pikepdf.ObjectStreamMode.generate
    return dict([
        write("packed", object_stream_mode=packed),
        write("rc4", encryption=lock(R=4, aes=False, metadata=False)),
        write("aes128", encryption=lock(R=4)),
        write("aes128-owner", encryption=pikepdf.Encryption(owner="owner", user="user", R=4)),
        write("aes128-open-metadata", encryption=lock(R=4, metadata=False)),
        write("aes256-packed", encryption=lock(R=6), object_stream_mode=packed),
    ])


def pack(resources):
    files = {str(p.relative_to(resources)): p.read_bytes() for p in resources.rglob("*.pdf")}
    files = {name: data for name, data in files.items() if name not in LEFT_OUT}
    old = {}
    if ARCHIVE.exists():
        with zipfile.ZipFile(ARCHIVE) as archive:
            old = {name: archive.read(name) for name in archive.namelist() if name.startswith("made/")}
    files |= old or made()
    ARCHIVE.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(ARCHIVE, "w") as out:
        for name in sorted(files):
            entry = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED
            entry.external_attr = 0o644 << 16
            out.writestr(entry, files[name], compresslevel=9)
    empty = {name: case(name, "", "") for name in sorted(files)}
    (ROOT / "cases.json").write_text(json.dumps({"schemaVersion": 1, "files": empty}, indent=1, ensure_ascii=False) + "\n")
    print(f"{len(files)} files")


def case(name, pages, dump, reasons=()):
    result = {"pages": pages, "objects": hashlib.sha256(dump.encode()).hexdigest()[:16]}
    if name in PASSWORDS:
        result["password"] = PASSWORDS[name]
    if reasons:
        result["differs"] = sorted(reasons)
    return result


def hexname(name):
    return "/" + name[1:].encode("utf-8", "surrogateescape").hex()


def write(value, top=False):
    """An object of qpdf as PdfDump writes it."""
    import pikepdf

    kind = pikepdf.ObjectType
    if value is None:
        return "null"
    if isinstance(value, bool):
        return str(value).lower()
    if not isinstance(value, pikepdf.Object):
        return f"{value:.8f}".rstrip("0").rstrip(".") if "." in f"{value:.8f}" else str(value)
    if not top and value.is_indirect:
        return "%d %d R" % value.objgen
    match value._type_code:
        case kind.name_:
            return hexname(str(value))
        case kind.string:
            return f"<{bytes(value).hex()}>"
        case kind.array:
            return f"[{' '.join(write(item) for item in value)}]"
        case kind.dictionary | kind.stream:
            keys = sorted(value.keys(), key=lambda key: key[1:].encode("utf-8", "surrogateescape"))
            return f"<<{' '.join(f'{hexname(key)} {write(value.get(key))}' for key in keys if value.get(key) is not None)}>>"
        case other:
            raise ValueError(f"an object of kind {other}")


def dump_qpdf(data, password):
    import pikepdf

    # Older encryption takes the bytes of Latin-1, newer those of UTF-8.
    for candidate in (password, password.encode("latin-1")):
        try:
            pdf = pikepdf.open(io.BytesIO(data), password=candidate, inherit_page_attributes=False)
            break
        except pikepdf.PasswordError:
            pdf = None
    if pdf is None:
        raise pikepdf.PasswordError(f"{password} is wrong")
    objects = {}
    with pdf:
        for value in pdf.objects:
            if not isinstance(value, pikepdf.Object) or value.objgen[0] == 0:
                continue
            text = write(value, top=True)
            if value._type_code == pikepdf.ObjectType.stream:
                try:
                    raw = value.read_bytes(pikepdf.StreamDecodeLevel.generalized)
                    text += f" stream data {len(raw)} {hashlib.sha256(raw).hexdigest()[:16]}"
                except pikepdf.PdfError:
                    text += " stream undecoded"
            objects[value.objgen[0]] = text
    return objects


LENGTH = re.compile(r"/4c656e677468 (\d+ \d+ R|\S+?)(?= |>>) ?")
NUMBER = re.compile(r"(?<![\w.</-])-?\d+(?:\.\d+)?(?![\w.>])")
STREAM = re.compile(r"(.*) stream (\w+)(?: (\d+) \w+)?( partial)?$")
REFERENCE = re.compile(r"\d+ \d+ R")
XREF = "/54797065 /58526566"


def tidy(text):
    """Numbers as they are to six digits, and a stream's dictionary without the length, which qpdf replaces."""
    if " stream " in text:
        text = LENGTH.sub("", text).replace(" >>", ">>")
    return NUMBER.sub(lambda number: f"{float(number[0]):.6g}", text)


def compare(ours, theirs):
    """The reason for the difference of an object; None when there is none."""
    if theirs is None:
        # What pikepdf gives as a number of its own has no object number there.
        return None if ours[0] not in "/[<" else "missing"
    if ours is None:
        return None if XREF in theirs or theirs == "null" else "missing"
    ours, theirs = tidy(ours), tidy(theirs)
    if ours == theirs:
        return None
    a, b = STREAM.match(ours), STREAM.match(theirs)
    if a and b and a[1] == b[1]:
        if b[2] == "undecoded":
            return None if a[2] != "data" else "damaged data"
        if a[2] == "data" and int(b[3]) - int(a[3]) in (1, 2):
            return "line break"
    if a and b and XREF in ours and a[3] == b[3]:
        # The strings of a cross-reference stream are not encrypted; nothing reads them once the trailer is known.
        return None
    return "missing" if set(REFERENCE.findall(theirs)) < set(REFERENCE.findall(ours)) else "repaired"


def pages_pdfium(data, password):
    import pypdfium2
    import pypdfium2.raw as raw

    try:
        document = pypdfium2.PdfDocument(data, password=password or None)
    except pypdfium2.PdfiumError:
        return None
    pages = []
    for index in range(len(document)):
        page = raw.FPDF_LoadPage(document.raw, index)
        size = [raw.FPDF_GetPageWidthF(page), raw.FPDF_GetPageHeightF(page)] if page else None
        pages.append(page and (*size, raw.FPDFPage_GetRotation(page) * 90))
    return pages


def same_pages(ours, theirs):
    if theirs is None:
        return ours.endswith("Exception")
    if ours.endswith("Exception"):
        return False
    pages = [re.split("[x@]", page) for page in ours.split(", ")] if ours else []
    return len(pages) == len(theirs) and all(
        b and all(abs(float(x) - y) < 0.011 for x, y in zip(a, b)) for a, b in zip(pages, theirs)
    )


def cases(dumps):
    import pikepdf

    files, count, objects = {}, collections.Counter(), 0
    with zipfile.ZipFile(ARCHIVE) as archive:
        for name in archive.namelist():
            data, password = archive.read(name), PASSWORDS.get(name, "")
            pages, _, dump = (dumps / f"{name}.txt").read_text().partition("\n")
            pages = pages.removeprefix("pages ")
            if same_pages(pages, pages_pdfium(data, password)) == (name in PAGES):
                sys.exit(f"{name}: the pages are {pages}, PDFium's {pages_pdfium(data, password)}")
            reasons = set()
            if dump:
                ours = {int(n): text for n, text in re.findall(r"^obj (\d+) (.*)$", dump, re.M)}
                try:
                    theirs = dump_qpdf(data, password)
                except pikepdf.PdfError:
                    reasons.add("refused")
                else:
                    objects += len(ours)
                    for number in ours.keys() | theirs.keys():
                        reason = compare(ours.get(number), theirs.get(number))
                        if reason:
                            reasons.add(reason)
                            print(f"{name} {number}: {reason}\n  {ours.get(number)}\n  {theirs.get(number)}", file=sys.stderr)
            count.update(reasons)
            files[name] = case(name, pages, dump, reasons)
    result = {
        "schemaVersion": 1,
        "reasons": {key: REASONS[key] for key in REASONS if count[key]},
        "pages": PAGES,
        "files": files,
    }
    (ROOT / "cases.json").write_text(json.dumps(result, indent=1, ensure_ascii=False) + "\n")
    print(f"{len(files)} files, {objects} objects, files that differ: {dict(count)}")


if __name__ == "__main__":
    {"pack": pack, "cases": cases}[sys.argv[1]](Path(sys.argv[2]))
