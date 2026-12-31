#!/usr/bin/env python3
"""Writes the Office corpus: tests/assets/verification/conformance/office (cases/office.zip, source.json).

The sample files of four libraries, and what other programs read in them: python-docx the paragraphs and tables of a
document, openpyxl the values, formats and formulas of a workbook, LibreOffice the text a cell shows, python-pptx the shapes
of a presentation. SheetJS's tables give the text of a number in a format as Excel shows it. cases.json, in the archive, has
all of that; a file in DIFFERENT is only opened, because the reason beside it says that the other program is wrong or
reads something else on purpose.

Usage: python3 tools/conformance/office_generate.py FOLDER [--seeds DIR]
       (needs Docker with network, for LibreOffice in debian:13, and python-docx 1.2.0, openpyxl 3.1.5 and python-pptx 1.0.2;
       FOLDER gets the repositories of SOURCES and, in "shown", the texts of LibreOffice; --seeds writes small files into DIR for the fuzz target office-read too)
"""

import csv
import datetime
import hashlib
import io
import json
import re
import subprocess
import sys
import tempfile
import warnings
import zipfile
from pathlib import Path

import docx
import openpyxl
import pptx
from docx.table import Table, _Cell
from openpyxl.worksheet.formula import ArrayFormula, DataTableFormula

ROOT = Path(__file__).resolve().parents[2] / "tests" / "assets" / "verification" / "conformance" / "office"
SOURCES = {
    "calamine": ("https://github.com/tafia/calamine", "9022e357094bf006bb6f66ea040ba362c52c95ce", "MIT", "LICENSE-MIT.md"),
    "docx": (
        "https://github.com/python-openxml/python-docx",
        "e45454602b53e8e572b179ccf1c91093ec9f4ed7",
        "MIT",
        "LICENSE",
    ),
    "mammoth": (
        "https://github.com/mwilliamson/python-mammoth",
        "99a5a90e1a27a4159e542e22104ebbf179439ef2",
        "BSD-2-Clause",
        "LICENSE",
    ),
    "pptx": ("https://github.com/scanny/python-pptx", "278b47b1dedd5b46ee84c286e77cdfb0bf4594be", "MIT", "LICENSE"),
    "ssf": ("https://github.com/SheetJS/ssf", "0df2ab980280401609eb6ea6b67c70d792ad73ca", "Apache-2.0", "LICENSE"),
}
SETUP = (
    "apt-get update -qq && apt-get install -y -qq --no-install-recommends libreoffice-writer-nogui libreoffice-calc-nogui"
    " fonts-dejavu-core >/dev/null 2>&1"
)
# Every sheet as text, each cell as it is shown.
AS_SHOWN = "csv:Text - txt - csv (StarCalc):44,34,76,1,,0,false,false,true,false,false,-1"
CONVERT = f"""
export HOME=/tmp/home; mkdir -p $HOME
for f in /in/*; do timeout 60 soffice --headless --convert-to '{AS_SHOWN}' --outdir /out "$f" >/dev/null 2>&1 || echo "failed $f"; done
"""
# A table of somebody's own data.
LEFT_OUT = {"EMSI_JobChange_UK.xlsx"}
MOST_BYTES = 100_000
DIFFERENT = {
    "docx/par-known-styles.docx": "a style that the file does not describe keeps its name here",
    "mammoth/text-box.docx": "the text of a box is read here",
    "calamine/date_east_asian.xlsx": "openpyxl does not know the formats of East Asian versions of Excel",
    "calamine/macro_sheets.xlsm": "sheets of macros are left out here",
    "calamine/has_x000D_.xlsx": "openpyxl leaves the characters that Excel writes as _x000D_ as they are",
    "calamine/has_x000D_inline.xlsx": "the same",
    "calamine/has_x000D_str.xlsx": "the same",
    "calamine/string_bom.xlsx": "the same, of _xFFFE_",
}
# Files whose cells LibreOffice does not show as Excel does.
NOT_SHOWN = {
    "date_east_asian_explicit.xlsx": "it cuts seconds and does not round them, and its day 0 is another",
    "date_quoted_format.xlsx": "years of Japanese emperors are not built here",
    "inlineStr_with_value.xlsx": "it does not show a value beside a text",
    "new_error_values.xlsx": "it does not know the newer errors",
    "unrecognized_error_value.xlsx": "it does not know an error that Excel has not either",
}
FORMATS = {
    0: "General", 1: "0", 2: "0.00", 3: "#,##0", 4: "#,##0.00", 9: "0%", 10: "0.00%", 11: "0.00E+00", 12: "# ?/?",
    13: "# ??/??", 14: "m/d/yy", 15: "d-mmm-yy", 16: "d-mmm", 17: "mmm-yy", 18: "h:mm AM/PM", 19: "h:mm:ss AM/PM", 20: "h:mm",
    21: "h:mm:ss", 22: "m/d/yy h:mm", 37: "#,##0 ;(#,##0)", 38: "#,##0 ;[Red](#,##0)", 39: "#,##0.00;(#,##0.00)",
    40: "#,##0.00;[Red](#,##0.00)", 45: "mm:ss", 46: "[h]:mm:ss", 47: "mmss.0", 48: "##0.0E+0", 49: "@",
}  # fmt: skip


def documents(container, out, indent=""):
    """A line for each paragraph, row and cell."""
    for block in container.iter_inner_content():
        if not isinstance(block, Table):
            style = re.sub("^H(?=eading )", "h", (block._p.style and block.style.name) or "")
            out.append(f"{indent}P|{style}|{block.text}")
            continue
        for row in block._tbl.tr_lst:
            out.append(indent + "R")
            for cell in row.tc_lst:
                if cell.vMerge != "continue":
                    out.append(f"{indent}C {cell.grid_span}x{max(1, cell.bottom - cell.top)}")
                    documents(_Cell(cell, block), out, indent + " ")
    return out


def plain(value):
    if isinstance(value, (datetime.datetime, datetime.date, datetime.time, datetime.timedelta)):
        return None
    return value


def workbooks(path, shown):
    """The cells of each sheet: value (null for a date, whose text says enough), format, formula and text."""
    values, formulas = openpyxl.load_workbook(path, data_only=True), openpyxl.load_workbook(path)
    out = {}
    for sheet in formulas.worksheets:
        cells = out[sheet.title] = {}
        text = shown / f"{path.stem}-{sheet.title}.csv"
        is_shown = text.exists() and path.name not in NOT_SHOWN
        rows = list(csv.reader(io.StringIO(text.read_text("utf-8", "replace"), newline=""))) if is_shown else None
        # Not iter_rows, which goes through a million empty ones when a single cell stands below them.
        for _, cell in sorted(sheet._cells.items()):
            if isinstance(cell, openpyxl.cell.cell.MergedCell):
                continue
            value = values[sheet.title][cell.coordinate].value
            formula = cell.value if cell.data_type == "f" else None
            if isinstance(formula, ArrayFormula):
                formula = formula.text
            if isinstance(formula, DataTableFormula):
                formula = None
            if value is None and formula is None:
                continue
            place = rows[cell.row - 1] if rows and cell.row <= len(rows) else []
            # LibreOffice calculates formulas itself.
            seen = place[cell.column - 1] if rows and formula is None and cell.column <= len(place) else None
            is_date = plain(value) is None and value is not None
            # Excel writes format 14 by its number; the standard has this text for it, and Excel shows the other.
            code = "m/d/yyyy" if cell.number_format == "mm-dd-yy" else cell.number_format
            cells[cell.coordinate] = [plain(value), code, formula and formula.lstrip("="), seen, is_date]
    return out


def shapes(all_shapes, out, grouped=False):
    def paragraphs(frame):
        return [[one.level, one.text.replace("\v", "\n")] for one in frame.paragraphs]

    for shape in all_shapes:
        if shape.shape_type == 6:
            shapes(shape.shapes, out, True)
            continue
        box = None if grouped else [round((x or 0) / 12700, 1) for x in (shape.left, shape.top, shape.width, shape.height)]
        if getattr(shape, "has_table", False) and shape.has_table:
            rows = [[paragraphs(cell.text_frame) for cell in row.cells if not cell.is_spanned] for row in shape.table.rows]
            out.append(["table", shape.name, box, rows])
        elif shape.has_text_frame:
            # One without a text is only a drawing.
            if shape.text_frame.text:
                out.append(["text", shape.name, box, paragraphs(shape.text_frame)])
        elif "Picture" in type(shape).__name__:
            try:
                out.append(["picture", shape.name, box, len(shape.image.blob)])
            except (ValueError, KeyError, AttributeError):
                pass
    return out


def presentations(path):
    out = []
    for slide in pptx.Presentation(path).slides:
        frame = slide.notes_slide.notes_text_frame if slide.has_notes_slide else None
        notes = [one.text for one in frame.paragraphs if one.text] if frame is not None else []
        out.append({"shapes": shapes(slide.shapes, []), "notes": notes})
    return out


def numbers(folder):
    """Triples of format, value and text from the tables, of the large ones only every so many lines."""
    out = []
    for name, step in {"comma": 1, "exp": 1, "cal": 20011, "dates": 20011, "times": 100003}.items():
        with open(folder / f"{name}.tsv", encoding="utf-8") as file:
            codes = file.readline().rstrip("\n").split("\t")
            for number, line in enumerate(file):
                value, *texts = line.rstrip("\n").split("\t")
                if number % step or not re.match(r"^-?[\d.]+(E[-+]?\d+)?$", value):
                    continue
                # The Muslim calendar is not built.
                pairs = [(code, text) for code, text in zip(codes[1:], texts) if "B2" not in code and not text.startswith("|")]
                out += [[code, float(value), text.replace("|", "")] for code, text in pairs]

    def add(code, value, text):
        out.append([FORMATS[code] if isinstance(code, int) else code, value, str(text)])

    for value, code, text in json.loads((folder / "general.json").read_text()):
        if not isinstance(value, (str, bool)) and value is not None:
            add(code, value, text)
    for value, texts, *_ in json.loads((folder / "implied.json").read_text()):
        for code, text in texts if isinstance(texts, list) else []:
            add(code, value, text)
    for value, code, text, *_ in json.loads((folder / "fraction.json").read_text()):
        add(code, value, text)
    for code, *texts in json.loads((folder / "oddities.json").read_text()):
        for one in texts:
            if isinstance(one, list) and len(one) == 2 and isinstance(one[0], (int, float, str)) and not isinstance(one[0], bool):
                add(code, *one)
    return [one for one in out if (one[0], one[1]) not in NUMBERS_LEFT_OUT]


# Where the tables are not Excel's: a wider space than the digits need, and a text that has no number.
NUMBERS_LEFT_OUT = {
    ("# ??/?????????", 0.123251512342345),
    ("# ?? / ?????????", 0.123251512342345),
    ('A"TODO"', -1),
    ("\\r", -1),
    ('_($* #,##0_);_($* (#,##0);_($* "-"_);_(@_)', ""),
    ("[Red]General ;[Blue]General\\ ;[Green]Generalp;[Yellow]General'", -25),
    ("B2yyyymmdd", 0),
}


def seeds():
    """Small files for the fuzz target, most as the plain text of their parts, by their names."""
    main = "http://schemas.openxmlformats.org"
    spaces = f'xmlns:a="{main}/drawingml/2006/main" xmlns:r="{main}/officeDocument/2006/relationships"'
    word = f'xmlns:w="{main}/wordprocessingml/2006/main" {spaces}'
    sheet = f'xmlns="{main}/spreadsheetml/2006/main" {spaces}'
    slide = f'xmlns:p="{main}/presentationml/2006/main" {spaces}'

    def relations(part, *targets):
        folder, name = part.rsplit("/", 1)
        items = "".join(
            f'<Relationship Id="r{i + 1}" Type="{main}/officeDocument/2006/relationships/{kind}" Target="{target}"'
            + (' TargetMode="External"/>' if ":" in target else "/>")
            for i, (kind, target) in enumerate(targets)
        )
        return f"{folder}/_rels/{name}.rels", f'<Relationships xmlns="{main}/package/2006/relationships">{items}</Relationships>'

    def pack(*parts):
        return b"\0".join(f"{path}\n{content}".encode() for path, content in parts)

    def document(body, *others):
        return pack(("word/document.xml", f"<w:document {word}><w:body>{body}</w:body></w:document>"), *others)

    def text(words, settings="", look=""):
        return f"<w:p><w:pPr>{settings}</w:pPr><w:r><w:rPr>{look}</w:rPr><w:t>{words}</w:t></w:r></w:p>"

    def mark(kind):
        return f'<w:r><w:fldChar w:fldCharType="{kind}"/></w:r>'

    def workbook(rows, *others, extras="", names=""):
        return pack(
            ("xl/workbook.xml", f'<workbook {sheet}><sheets><sheet name="A" r:id="r1"/></sheets>{names}</workbook>'),
            ("xl/worksheets/s.xml", f"<worksheet {sheet}><sheetData>{rows}</sheetData>{extras}</worksheet>"),
            relations("xl/workbook.xml", ("worksheet", "worksheets/s.xml"), ("sharedStrings", "t.xml"), ("styles", "y.xml")),
            *others,
        )

    def shape(place, box, words):
        look = f'<a:xfrm><a:off x="{box}" y="0"/><a:ext cx="{box}" cy="9999"/></a:xfrm>' if box else ""
        holder = f"<p:nvSpPr><p:cNvPr id='2' name='n'/><p:nvPr>{place}</p:nvPr></p:nvSpPr><p:spPr>{look}</p:spPr>"
        return f"<p:sp>{holder}<p:txBody>{words}</p:txBody></p:sp>"

    def presentation(shapes, *others):
        return pack(
            (
                "ppt/p.xml",
                f'<p:presentation {slide}><p:sldIdLst><p:sldId r:id="r1"/></p:sldIdLst><p:sldSz cx="9144000" cy="6858000"/>'
                "</p:presentation>",
            ),
            relations("ppt/p.xml", ("slide", "s.xml")),
            ("ppt/s.xml", f"<p:sld {slide}><p:cSld><p:spTree>{shapes}</p:spTree></p:cSld></p:sld>"),
            *others,
        )

    levels = "".join(
        f'<w:lvl w:ilvl="{i}"><w:start w:val="{i + 3}"/><w:numFmt w:val="{kind}"/><w:lvlText w:val="%{i + 1}."/></w:lvl>'
        for i, kind in enumerate(("upperRoman", "lowerLetter", "bullet"))
    )
    numbering = f'<w:abstractNum w:abstractNumId="1">{levels}</w:abstractNum><w:num w:numId="5"><w:abstractNumId w:val="1"/></w:num>'
    styles = (
        '<w:style w:type="paragraph" w:styleId="H"><w:name w:val="heading 2"/><w:pPr><w:outlineLvl w:val="1"/></w:pPr></w:style>'
        '<w:style w:type="character" w:styleId="S"><w:name w:val="Strong"/><w:basedOn w:val="B"/></w:style>'
        '<w:style w:type="character" w:styleId="B"><w:rPr><w:b/></w:rPr></w:style>'
    )
    formats = ["#,##0.00_);[Red](#,##0.00)", "# ??/??", "0.0##E+00", "[h]:mm:ss.00", "[&gt;9]d mmm yyyy;@", '[$€-407]0.0,"x"%']
    pairs = "".join(f'<numFmt numFmtId="{170 + i}" formatCode="{code.replace(chr(34), "&quot;")}"/>' for i, code in enumerate(formats))
    looks = "".join(f'<xf numFmtId="{170 + i}"/>' for i in range(len(formats)))
    numbers = "".join(
        f'<row r="{i + 1}">' + "".join(f'<c s="{k}"><v>{value}</v></c>' for k in range(len(formats))) + "</row>"
        for i, value in enumerate(("1234.567", "-0.0625", "45306.99999", "1e21", "0"))
    )
    layout = f'<p:cSld><p:spTree>{shape("<p:ph idx=%s7%s/>" % (chr(34), chr(34)), 5555, "")}</p:spTree></p:cSld>'
    bullets = '<p:txStyles><p:bodyStyle><a:lvl1pPr><a:buChar char="-"/></a:lvl1pPr></p:bodyStyle></p:txStyles>'
    paragraph = '<a:p><a:pPr lvl="1"><a:buAutoNum type="arabicPeriod"/></a:pPr><a:r><a:rPr b="1" sz="2000"/><a:t>one</a:t></a:r><a:br/></a:p>'
    cell = f"<a:txBody>{paragraph}</a:txBody>"
    return {
        "word-text": document(
            text("Title", '<w:pStyle w:val="H"/>')
            + text("strong", "", '<w:rStyle w:val="S"/><w:i/><w:color w:val="FF0000"/><w:sz w:val="27"/>')
            + '<w:p><w:bookmarkStart w:id="1" w:name="here"/><w:r><w:t>a</w:t><w:tab/><w:br/><w:t xml:space="preserve"> b</w:t></w:r>'
            '<w:hyperlink w:anchor="here"><w:r><w:t>go</w:t></w:r></w:hyperlink><w:del><w:r><w:delText>x</w:delText></w:r></w:del></w:p>',
            relations("word/document.xml", ("styles", "styles.xml")),
            ("word/styles.xml", f"<w:styles {word}>{styles}</w:styles>"),
        ),
        "word-lists": document(
            "".join(
                text(words, f'<w:numPr><w:ilvl w:val="{level}"/><w:numId w:val="5"/></w:numPr>')
                for words, level in (("a", 0), ("b", 1), ("c", 2), ("d", 0))
            ),
            relations("word/document.xml", ("numbering", "n.xml")),
            ("word/n.xml", f"<w:numbering {word}>{numbering}</w:numbering>"),
        ),
        "word-table": document(
            '<w:tbl><w:tr><w:trPr><w:tblHeader/></w:trPr><w:tc><w:tcPr><w:gridSpan w:val="2"/></w:tcPr>' + text("a") + "</w:tc></w:tr>"
            '<w:tr><w:tc><w:tcPr><w:vMerge w:val="restart"/></w:tcPr>' + text("b") + "</w:tc><w:tc>" + text("c") + "</w:tc></w:tr>"
            '<w:tr><w:tc><w:tcPr><w:vMerge/></w:tcPr><w:p/></w:tc><w:tc>' + text("d") + "</w:tc></w:tr></w:tbl>"
        ),
        "word-notes": document(
            f"<w:p>{mark('begin')}<w:r><w:instrText> HYPERLINK \"https://example.com/\" </w:instrText></w:r>{mark('separate')}"
            f"<w:r><w:t>link</w:t></w:r>{mark('end')}<w:r><w:footnoteReference w:id=\"2\"/></w:r></w:p>"
            '<w:sectPr><w:headerReference w:type="default" r:id="r2"/><w:pgSz w:w="12240" w:h="15840"/></w:sectPr>',
            relations("word/document.xml", ("footnotes", "f.xml"), ("header", "h.xml")),
            ("word/f.xml", f'<w:footnotes {word}><w:footnote w:id="2">{text("below")}</w:footnote></w:footnotes>'),
            ("word/h.xml", f"<w:hdr {word}>{text('above')}</w:hdr>"),
        ),
        "sheet-cells": workbook(
            '<row r="1"><c r="B1" t="s"><v>1</v></c><c t="inlineStr"><is><t>in</t></is></c><c t="b"><v>1</v></c><c t="e"><v>#N/A</v></c></row>'
            '<row r="2" hidden="1"><c r="A2" t="str"><f>A1&amp;"x"</f><v>x</v></c><c t="d"><v>2023-03-15T12:00:00</v></c></row>',
            ("xl/t.xml", f"<sst {sheet}><si><t>a</t></si><si><r><t>b_x000D_</t></r><r><t> c</t></r></si></sst>"),
        ),
        "sheet-formats": workbook(numbers, ("xl/y.xml", f"<styleSheet {sheet}><numFmts>{pairs}</numFmts><cellXfs>{looks}</cellXfs></styleSheet>")),
        "sheet-formulas": workbook(
            '<row r="1"><c r="A1"><f t="shared" si="0" ref="A1:C3">SUM($B1:B$2,2:2,D:D)+\'x\'!E5&amp;"A1"</f><v>1</v></c></row>'
            '<row r="3"><c r="C3"><f t="shared" si="0"/><v>1</v></c></row>'
        ),
        "sheet-extras": workbook(
            '<row r="1"><c><v>1</v></c></row>',
            relations("xl/worksheets/s.xml", ("hyperlink", "https://example.com/"), ("comments", "../c.xml")),
            (
                "xl/c.xml",
                f'<comments {sheet}><authors><author>Me</author></authors><commentList><comment ref="A1" authorId="0">'
                "<text><t>note</t></text></comment></commentList></comments>",
            ),
            extras='<cols><col min="1" max="3" width="12.5"/></cols><mergeCells><mergeCell ref="A2:B3"/></mergeCells>'
            '<hyperlinks><hyperlink ref="A1" r:id="r1" location="x"/></hyperlinks>',
            names='<definedNames><definedName name="N" localSheetId="0">A!$A$1</definedName></definedNames>',
        ),
        "slides-text": presentation(
            shape('<p:ph type="title"/>', 0, "<a:p><a:r><a:t>Title</a:t></a:r></a:p>") + shape('<p:ph idx="7"/>', 0, paragraph),
            relations("ppt/s.xml", ("slideLayout", "l.xml"), ("notesSlide", "n.xml")),
            ("ppt/l.xml", f"<p:sldLayout {slide}>{layout}</p:sldLayout>"),
            relations("ppt/l.xml", ("slideMaster", "m.xml")),
            ("ppt/m.xml", f"<p:sldMaster {slide}>{layout}{bullets}</p:sldMaster>"),
            (
                "ppt/n.xml",
                f'<p:notes {slide}><p:cSld><p:spTree>{shape("<p:ph type=%sbody%s/>" % (chr(34), chr(34)), 0, paragraph)}'
                "</p:spTree></p:cSld></p:notes>",
            ),
        ),
        "slides-table": presentation(
            '<p:grpSp><p:grpSpPr><a:xfrm><a:off x="1" y="2"/><a:ext cx="30" cy="40"/><a:chOff x="0" y="0"/><a:chExt cx="3" cy="4"/>'
            "</a:xfrm></p:grpSpPr>" + shape("", 1, paragraph) + "</p:grpSp><p:graphicFrame><p:xfrm/><a:graphic><a:graphicData>"
            f'<a:tbl><a:tblPr firstRow="1"/><a:tr><a:tc gridSpan="2" rowSpan="2">{cell}</a:tc><a:tc hMerge="1"/><a:tc>{cell}</a:tc></a:tr>'
            f'<a:tr><a:tc vMerge="1"/><a:tc vMerge="1"/><a:tc>{cell}</a:tc></a:tr></a:tbl></a:graphicData></a:graphic></p:graphicFrame>'
        ),
    }


def show(books, shown, image):
    """Lets LibreOffice write the sheets of the books as text into a folder."""
    with tempfile.TemporaryDirectory() as work:
        for path in books:
            (Path(work) / path.name).write_bytes(path.read_bytes())
        shown.mkdir()
        # A damaged file has once made it write until the disk was full.
        limits = ["--network", "none", "--memory", "1500m", "--ulimit", "fsize=50000000", "--tmpfs", "/tmp:size=800m,exec"]
        mounts = ["-v", f"{work}:/in:ro", "-v", f"{shown}:/out"]
        subprocess.run(["docker", "run", "--rm", *limits, *mounts, image, "bash", "-c", CONVERT], check=True, timeout=3600)


def main():
    warnings.simplefilter("ignore")
    folder = Path(sys.argv[1])
    for name, (address, commit, *_) in SOURCES.items():
        if not (folder / name).exists():
            subprocess.run(["git", "clone", "-q", "--filter=blob:none", address, folder / name], check=True, timeout=900)
        subprocess.run(["git", "-C", folder / name, "checkout", "-q", commit], check=True, timeout=300)
    files = {}
    for name in ("calamine", "docx", "mammoth", "pptx"):
        for path in sorted((folder / name).rglob("*.*")):
            if path.suffix in (".docx", ".xlsx", ".xlsm", ".pptx") and path.name not in LEFT_OUT:
                if path.stat().st_size <= MOST_BYTES:
                    files.setdefault(f"{name}/{path.name}", path)
    image = "darkraise-office-generate"
    if subprocess.run(["docker", "image", "inspect", image], capture_output=True, timeout=60).returncode:
        subprocess.run(["docker", "build", "-q", "-t", image, "-"], input=f"FROM debian:13\nRUN {SETUP}\n".encode(), check=True, timeout=1800)
    shown = folder / "shown"
    if not shown.exists():
        show([path for path in files.values() if path.suffix.startswith(".xls")], shown, image)
    cases = {}
    for name, path in files.items():
        try:
            if path.suffix == ".docx":
                cases[name] = documents(docx.Document(path), [])
            elif path.suffix == ".pptx":
                cases[name] = presentations(path)
            else:
                cases[name] = workbooks(path, shown)
        except Exception as error:
            print(f"{name}: the other program cannot read it: {type(error).__name__} {str(error)[:80]}")
            cases[name] = None
        if name in DIFFERENT:
            cases[name] = None
    if "--seeds" in sys.argv:
        place = Path(sys.argv[sys.argv.index("--seeds") + 1])
        for name, content in seeds().items():
            (place / f"{name}.txt").write_bytes(content)
        for name in ("calamine/cell_cdata.xlsx", "calamine/date_east_asian_explicit.xlsx", "mammoth/utf8-bom.docx"):
            (place / name.split("/")[1]).write_bytes(files[name].read_bytes())
    contents = {f"files/{name}": path.read_bytes() for name, path in files.items()}
    contents["cases.json"] = json.dumps({"files": cases, "numbers": numbers(folder / "ssf" / "test")}, ensure_ascii=False).encode()
    for name, (*_, licence) in SOURCES.items():
        contents[f"licences/{name}.txt"] = (folder / name / licence).read_bytes()
    target = ROOT / "cases" / "office.zip"
    target.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for name, content in sorted(contents.items()):
            archive.writestr(zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0)), content, zipfile.ZIP_DEFLATED)
    source = {
        "schemaVersion": 1,
        "set": "commit",
        "sources": [
            {"name": name, "url": address, "version": commit, "licence": f"{terms} (licences/{name}.txt)"}
            for name, (address, commit, terms, _) in SOURCES.items()
        ],
        "origin": "tools/conformance/office_generate.py",
        "sha256": {"cases/office.zip": hashlib.sha256(target.read_bytes()).hexdigest()},
    }
    (ROOT / "source.json").write_text(json.dumps(source, indent=2) + "\n")
    print(len(files), "files,", target.stat().st_size, "bytes")


if __name__ == "__main__":
    main()
