from pathlib import Path
from textwrap import wrap

from PIL import Image, ImageDraw, ImageFont
from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.style import WD_STYLE_TYPE
from docx.enum.table import WD_CELL_VERTICAL_ALIGNMENT, WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Inches, Pt, RGBColor


OUT = Path(__file__).parent
ASSETS = OUT / "assets"
ASSETS.mkdir(exist_ok=True)
DOCX = OUT / "RScript_reverse_engineering_reference.docx"

NAVY = "#17365D"
BLUE = "#2E74B5"
BLUE_LIGHT = "#E8EEF5"
INK = "#1F2937"
MUTED = "#5B6573"
PALE = "#F7F9FC"
LINE = "#D5DCE5"
GREEN = "#2B7A5A"
ORANGE = "#B55D00"
RED = "#B42318"


def font(size, bold=False):
    candidates = [
        "C:/Windows/Fonts/arial.ttf",
        "C:/Windows/Fonts/segoeui.ttf",
    ]
    if bold:
        candidates = [
            "C:/Windows/Fonts/arialbd.ttf",
            "C:/Windows/Fonts/segoeuib.ttf",
        ] + candidates
    for candidate in candidates:
        if Path(candidate).exists():
            return ImageFont.truetype(candidate, size)
    return ImageFont.load_default()


def code_font(size):
    for candidate in ("C:/Windows/Fonts/consola.ttf", "C:/Windows/Fonts/cour.ttf"):
        if Path(candidate).exists():
            return ImageFont.truetype(candidate, size)
    return ImageFont.load_default()


def pil_color(value):
    return value if value.startswith("#") else "#" + value


def arrow(draw, start, end, color=NAVY, width=5):
    color = pil_color(color)
    draw.line([start, end], fill=color, width=width)
    x1, y1 = start
    x2, y2 = end
    dx, dy = x2 - x1, y2 - y1
    length = max((dx * dx + dy * dy) ** 0.5, 1)
    ux, uy = dx / length, dy / length
    px, py = -uy, ux
    head = 18
    p1 = (x2 - head * ux + head * 0.6 * px, y2 - head * uy + head * 0.6 * py)
    p2 = (x2 - head * ux - head * 0.6 * px, y2 - head * uy - head * 0.6 * py)
    draw.polygon([end, p1, p2], fill=color)


def rounded_box(draw, box, title, body, fill=PALE, border=BLUE, title_color=NAVY):
    x1, y1, x2, y2 = box
    draw.rounded_rectangle(box, radius=22, fill=pil_color(fill), outline=pil_color(border), width=3)
    tf = font(27, True)
    bf = font(19)
    draw.text((x1 + 24, y1 + 18), title, font=tf, fill=pil_color(title_color))
    y = y1 + 65
    width_chars = max(18, int((x2 - x1 - 48) / 11.5))
    for raw in body.split("\n"):
        for line in wrap(raw, width=width_chars) or [""]:
            draw.text((x1 + 24, y), line, font=bf, fill=INK)
            y += 25


def draw_wrapped(draw, text, x, y, width_chars, text_font, fill, line_height):
    for line in wrap(text, width=width_chars):
        draw.text((x, y), line, font=text_font, fill=fill)
        y += line_height


def diagram_architecture(path):
    im = Image.new("RGB", (1800, 980), "white")
    d = ImageDraw.Draw(im)
    d.text((55, 28), "RScript architecture and artifact flow", font=font(40, True), fill=NAVY)
    rounded_box(d, (75, 170, 445, 390), "Authoring surface", "Graph board\nworld objects, states, dialogs\noperations, conditions, variables", "EDF4FB", BLUE)
    rounded_box(d, (75, 540, 445, 760), "External inputs", "cfg.txt function catalog\nsyntax schemes and icon packs\nLang/Main/CacheData DAT and TXT", "F8F4EC", ORANGE, ORANGE)
    rounded_box(d, (680, 170, 1120, 390), "Compiler / exporter", "link validation\nlayout-order traversal\ncode generation and validation\ntranslation-key extraction", "EEF8F2", GREEN, GREEN)
    rounded_box(d, (680, 540, 1120, 760), "Decompiler / importer", "SCR version-aware reader\nreconstructs graph and source\noptional Lang.dat dialog recovery", "FDF0F0", RED, RED)
    rounded_box(d, (1355, 120, 1725, 315), "Project formats", "SVR legacy board\nRSON editable JSON\nRSM modular export", "EDF4FB", BLUE)
    rounded_box(d, (1355, 425, 1725, 620), "Runtime outputs", "SCR compiled binary\nTXT script text\nDAT language and data", "EEF8F2", GREEN, GREEN)
    rounded_box(d, (1355, 730, 1725, 875), "CLI", "--cli -b / -d / -x\nbatch automation", "F8F4EC", ORANGE, ORANGE)
    arrow(d, (445, 280), (680, 280), BLUE)
    arrow(d, (445, 650), (680, 650), ORANGE)
    arrow(d, (1120, 280), (1355, 218), GREEN)
    arrow(d, (1120, 330), (1355, 520), GREEN)
    arrow(d, (1355, 575), (1120, 650), RED)
    arrow(d, (1540, 315), (1540, 425), NAVY)
    arrow(d, (1540, 620), (1540, 730), ORANGE)
    im.save(path)


def diagram_graph(path):
    im = Image.new("RGB", (1800, 1040), "white")
    d = ImageDraw.Draw(im)
    d.text((55, 28), "Graph model: board representation versus generated control flow", font=font(38, True), fill=NAVY)
    rounded_box(d, (80, 155, 460, 400), "World nodes", "Star, Planet, Ship, Item, Place, Group\nState owns behavior and may reference world nodes", "EEF8F2", GREEN, GREEN)
    rounded_box(d, (80, 570, 460, 815), "Dialog nodes", "Dialog -> DialogMsg -> DialogAnswer\nanswers may feed operations, conditions, or messages", "FDF0F0", RED, RED)
    rounded_box(d, (710, 155, 1090, 400), "Code nodes", "Operation: statement text\nIf / While: condition and nested paths\nEther: notification/message action", "EDF4FB", BLUE)
    rounded_box(d, (710, 570, 1090, 815), "Layout metadata", "x,y board position\nparent relationship\nlink number, arrow, priority\nvisual labels and icon selection", "F8F4EC", ORANGE, ORANGE)
    rounded_box(d, (1340, 290, 1720, 640), "Compilation semantics", "outgoing operations / Ether sorted by board Y then X\nconditions emit nested blocks\nstate links sorted by priority\ndialog target uses index in emitted collection", "F4F7FB", NAVY, NAVY)
    arrow(d, (460, 270), (710, 270), GREEN)
    arrow(d, (460, 690), (710, 690), RED)
    arrow(d, (1090, 270), (1340, 390), BLUE)
    arrow(d, (1090, 690), (1340, 540), ORANGE)
    d.text((90, 900), "Important invariant: the board is not merely cosmetic. Its topology and node placement determine the emitted order where a link does not carry an explicit priority.", font=font(22), fill=INK)
    im.save(path)


def diagram_pipeline(path):
    im = Image.new("RGB", (1800, 820), "white")
    d = ImageDraw.Draw(im)
    d.text((55, 28), "Legacy compiler algorithm reconstructed from Form_Build.pas", font=font(38, True), fill=NAVY)
    steps = [
        ("1. Collect", "Enumerate graph entities and classify global / local variables, stars, places, items, groups, states and dialogs."),
        ("2. Validate", "Check required names, uniqueness, cardinality of required links, and compile each generated code fragment."),
        ("3. Order", "Find roots with no incoming links. Sort ordinary code targets by board position; sort state transitions by explicit priority."),
        ("4. Emit code", "Depth-first emit Operations and Ether actions, then nested if blocks, state changes, dialog changes and answer additions."),
        ("5. Externalize text", "Replace quoted string literals with CT(\"Script.<name>.<id>\") and Format() calls; retain translation keys."),
        ("6. Serialize", "Write version/header, entity sections, generated code, dialog/state sections and final size into a binary buffer."),
    ]
    x = 80
    for idx, (title, body) in enumerate(steps):
        rounded_box(d, (x, 205, x + 245, 610), title, body, "EDF4FB" if idx % 2 == 0 else "EEF8F2", BLUE if idx % 2 == 0 else GREEN, NAVY)
        if idx < len(steps) - 1:
            arrow(d, (x + 245, 408), (x + 285, 408), NAVY)
        x += 290
    d.rounded_rectangle((120, 670, 1680, 785), radius=16, fill=pil_color("F8F4EC"), outline=ORANGE, width=2)
    draw_wrapped(d, "Failure behavior: an invalid graph reference, duplicate identifier, missing required link, or expression compiler error aborts the build and reports an error. 4.13f improves the line and board-element location of compile errors.", 150, 694, 128, font(20), INK, 25)
    im.save(path)


def diagram_formats(path):
    im = Image.new("RGB", (1800, 780), "white")
    d = ImageDraw.Draw(im)
    d.text((55, 28), "Format relationships and fidelity boundaries", font=font(38, True), fill=NAVY)
    rounded_box(d, (100, 185, 445, 470), "SVR", "Legacy board format\nDelphi binary serialization\nversioned project persistence\nolder editor source proves this path", "F8F4EC", ORANGE, ORANGE)
    rounded_box(d, (555, 185, 900, 470), "RSON", "Editable JSON project\nscript paths and export flags\nVisual.Objects + Visual.Links\nBlockPar string table", "EDF4FB", BLUE)
    rounded_box(d, (1010, 185, 1355, 470), "SCR", "Compiled runtime binary\nversioned section sequence\nscript code and game entities\ndecompiler supports v6, v7 and v8", "EEF8F2", GREEN, GREEN)
    rounded_box(d, (1465, 185, 1710, 470), "RSM", "New 4.14f/4.15f export\noptionally split by modules\nmain, vars, world, places, states, dialogs, code", "FDF0F0", RED, RED)
    arrow(d, (445, 320), (555, 320), ORANGE)
    arrow(d, (900, 320), (1010, 320), GREEN)
    arrow(d, (900, 410), (1465, 410), RED)
    draw_wrapped(d, "DAT / TXT are linked auxiliary data rather than alternatives to the project graph: Lang.dat is used for dialog text recovery; Main and CacheData can be linked for build or editing.", 105, 570, 128, font(23), INK, 29)
    draw_wrapped(d, "Conversion caveat: decompilation is a reconstruction. Incomplete Lang.dat keys, legacy SCR version differences, and escaping rules can prevent a byte-identical round trip even when the recovered project recompiles.", 105, 655, 128, font(23), RED, 29)
    im.save(path)


def shade(cell, fill):
    tc_pr = cell._tc.get_or_add_tcPr()
    shd = tc_pr.find(qn("w:shd"))
    if shd is None:
        shd = OxmlElement("w:shd")
        tc_pr.append(shd)
    shd.set(qn("w:fill"), fill.lstrip("#"))


def set_cell_margin(cell, top=80, start=120, bottom=80, end=120):
    tc = cell._tc
    tc_pr = tc.get_or_add_tcPr()
    tc_mar = tc_pr.first_child_found_in("w:tcMar")
    if tc_mar is None:
        tc_mar = OxmlElement("w:tcMar")
        tc_pr.append(tc_mar)
    for side, value in (("top", top), ("start", start), ("bottom", bottom), ("end", end)):
        node = tc_mar.find(qn(f"w:{side}"))
        if node is None:
            node = OxmlElement(f"w:{side}")
            tc_mar.append(node)
        node.set(qn("w:w"), str(value))
        node.set(qn("w:type"), "dxa")


def set_table_geometry(table, widths):
    table.autofit = False
    table.alignment = WD_TABLE_ALIGNMENT.LEFT
    tbl_pr = table._tbl.tblPr
    layout = tbl_pr.first_child_found_in("w:tblLayout")
    if layout is None:
        layout = OxmlElement("w:tblLayout")
        tbl_pr.append(layout)
    layout.set(qn("w:type"), "fixed")
    tbl_w = tbl_pr.first_child_found_in("w:tblW")
    tbl_w.set(qn("w:w"), str(sum(widths)))
    tbl_w.set(qn("w:type"), "dxa")
    tbl_ind = tbl_pr.first_child_found_in("w:tblInd")
    if tbl_ind is None:
        tbl_ind = OxmlElement("w:tblInd")
        tbl_pr.append(tbl_ind)
    tbl_ind.set(qn("w:w"), "120")
    tbl_ind.set(qn("w:type"), "dxa")
    grid = table._tbl.tblGrid
    for child in list(grid):
        grid.remove(child)
    for width in widths:
        col = OxmlElement("w:gridCol")
        col.set(qn("w:w"), str(width))
        grid.append(col)
    for row in table.rows:
        for idx, cell in enumerate(row.cells):
            tc_w = cell._tc.tcPr.tcW
            tc_w.set(qn("w:w"), str(widths[idx]))
            tc_w.set(qn("w:type"), "dxa")
            set_cell_margin(cell)
            cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.TOP


def mark_first_row_header(table):
    tr_pr = table.rows[0]._tr.get_or_add_trPr()
    header = OxmlElement("w:tblHeader")
    header.set(qn("w:val"), "true")
    tr_pr.append(header)


def add_page_field(paragraph):
    run = paragraph.add_run()
    fld_char1 = OxmlElement("w:fldChar")
    fld_char1.set(qn("w:fldCharType"), "begin")
    instr_text = OxmlElement("w:instrText")
    instr_text.set(qn("xml:space"), "preserve")
    instr_text.text = "PAGE"
    fld_char2 = OxmlElement("w:fldChar")
    fld_char2.set(qn("w:fldCharType"), "end")
    run._r.append(fld_char1)
    run._r.append(instr_text)
    run._r.append(fld_char2)


def set_run(run, size=11, color=INK, bold=None, italic=False, name="Calibri"):
    run.font.name = name
    run._element.rPr.rFonts.set(qn("w:ascii"), name)
    run._element.rPr.rFonts.set(qn("w:hAnsi"), name)
    run.font.size = Pt(size)
    run.font.color.rgb = RGBColor.from_string(color.lstrip("#"))
    if bold is not None:
        run.bold = bold
    run.italic = italic


def set_para(p, before=0, after=6, line=1.25, keep=False):
    fmt = p.paragraph_format
    fmt.space_before = Pt(before)
    fmt.space_after = Pt(after)
    fmt.line_spacing = line
    fmt.keep_with_next = keep


def build_doc():
    for name, maker in (
        ("architecture.png", diagram_architecture),
        ("graph_semantics.png", diagram_graph),
        ("compile_pipeline.png", diagram_pipeline),
        ("format_relationships.png", diagram_formats),
    ):
        maker(ASSETS / name)

    doc = Document()
    sec = doc.sections[0]
    sec.top_margin = Inches(1)
    sec.bottom_margin = Inches(1)
    sec.left_margin = Inches(1)
    sec.right_margin = Inches(1)
    sec.header_distance = Inches(0.492)
    sec.footer_distance = Inches(0.492)

    styles = doc.styles
    normal = styles["Normal"]
    normal.font.name = "Calibri"
    normal._element.rPr.rFonts.set(qn("w:ascii"), "Calibri")
    normal._element.rPr.rFonts.set(qn("w:hAnsi"), "Calibri")
    normal.font.size = Pt(11)
    normal.font.color.rgb = RGBColor.from_string(INK.lstrip("#"))
    normal.paragraph_format.space_after = Pt(6)
    normal.paragraph_format.line_spacing = 1.25
    for name, size, color, before, after in (
        ("Heading 1", 16, BLUE, 18, 10),
        ("Heading 2", 13, BLUE, 14, 7),
        ("Heading 3", 12, NAVY, 10, 5),
    ):
        style = styles[name]
        style.font.name = "Calibri"
        style._element.rPr.rFonts.set(qn("w:ascii"), "Calibri")
        style._element.rPr.rFonts.set(qn("w:hAnsi"), "Calibri")
        style.font.size = Pt(size)
        style.font.bold = True
        style.font.color.rgb = RGBColor.from_string(color.lstrip("#"))
        style.paragraph_format.space_before = Pt(before)
        style.paragraph_format.space_after = Pt(after)
        style.paragraph_format.keep_with_next = True
    for style_name in ("List Bullet", "List Number"):
        st = styles[style_name]
        st.font.name = "Calibri"
        st.font.size = Pt(11)
        st.paragraph_format.left_indent = Inches(0.375)
        st.paragraph_format.first_line_indent = Inches(-0.188)
        st.paragraph_format.space_after = Pt(4)
        st.paragraph_format.line_spacing = 1.25
    code_style = styles.add_style("Code Block", WD_STYLE_TYPE.PARAGRAPH)
    code_style.font.name = "Consolas"
    code_style._element.rPr.rFonts.set(qn("w:ascii"), "Consolas")
    code_style._element.rPr.rFonts.set(qn("w:hAnsi"), "Consolas")
    code_style.font.size = Pt(8.6)
    code_style.font.color.rgb = RGBColor.from_string(INK.lstrip("#"))
    code_style.paragraph_format.space_after = Pt(0)
    code_style.paragraph_format.line_spacing = 1.0

    header = sec.header.paragraphs[0]
    header.alignment = WD_ALIGN_PARAGRAPH.LEFT
    set_para(header, 0, 0, 1)
    r = header.add_run("RSCRIPT REVERSE-ENGINEERING REFERENCE")
    set_run(r, 8.5, MUTED, True)
    r = header.add_run("   |   static analysis   |   24 Aug 2026")
    set_run(r, 8.5, MUTED)
    footer = sec.footer.paragraphs[0]
    footer.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    set_para(footer, 0, 0, 1)
    r = footer.add_run("RScript technical reference  |  page ")
    set_run(r, 8.5, MUTED)
    add_page_field(footer)

    def para(text="", style=None, before=0, after=6, line=1.25, align=None):
        p = doc.add_paragraph(style=style)
        if text:
            r = p.add_run(text)
            set_run(r)
        set_para(p, before, after, line)
        if align is not None:
            p.alignment = align
        return p

    def heading(text, level=1):
        p = doc.add_paragraph(style=f"Heading {level}")
        r = p.add_run(text)
        set_run(r, [None, 16, 13, 12][level], [None, BLUE, BLUE, NAVY][level], True)
        return p

    def bullets(items):
        for text in items:
            p = doc.add_paragraph(style="List Bullet")
            r = p.add_run(text)
            set_run(r)

    def table(headers, rows, widths, small=False):
        t = doc.add_table(rows=1, cols=len(headers))
        set_table_geometry(t, widths)
        for i, item in enumerate(headers):
            cell = t.rows[0].cells[i]
            shade(cell, BLUE_LIGHT)
            p = cell.paragraphs[0]
            set_para(p, 0, 0, 1.05)
            r = p.add_run(item)
            set_run(r, 9 if small else 9.5, NAVY, True)
        for row in rows:
            cells = t.add_row().cells
            for i, value in enumerate(row):
                p = cells[i].paragraphs[0]
                set_para(p, 0, 0, 1.08)
                r = p.add_run(str(value))
                set_run(r, 8.8 if small else 9.5)
        set_table_geometry(t, widths)
        mark_first_row_header(t)
        doc.add_paragraph().paragraph_format.space_after = Pt(1)
        return t

    def callout(label, text, color=BLUE_LIGHT, border=BLUE):
        t = doc.add_table(rows=1, cols=1)
        set_table_geometry(t, [9360])
        mark_first_row_header(t)
        c = t.cell(0, 0)
        shade(c, color)
        p = c.paragraphs[0]
        set_para(p, 0, 0, 1.15)
        r = p.add_run(label + "  ")
        set_run(r, 10.5, NAVY, True)
        r = p.add_run(text)
        set_run(r, 10.5)
        doc.add_paragraph().paragraph_format.space_after = Pt(1)

    def code_block(text):
        t = doc.add_table(rows=1, cols=1)
        set_table_geometry(t, [9360])
        mark_first_row_header(t)
        c = t.cell(0, 0)
        shade(c, "F3F6FA")
        p = c.paragraphs[0]
        p.style = "Code Block"
        r = p.add_run(text)
        set_run(r, 8.6, INK, name="Consolas")
        doc.add_paragraph().paragraph_format.space_after = Pt(1)

    def figure(name, caption):
        p = doc.add_paragraph()
        p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        p.paragraph_format.space_before = Pt(4)
        p.paragraph_format.space_after = Pt(3)
        inline_shape = p.add_run().add_picture(str(ASSETS / name), width=Inches(6.25))
        inline_shape._inline.docPr.set("descr", caption)
        inline_shape._inline.docPr.set("title", "RScript diagram")
        cp = doc.add_paragraph()
        cp.alignment = WD_ALIGN_PARAGRAPH.CENTER
        set_para(cp, 0, 8, 1.0)
        r = cp.add_run(caption)
        set_run(r, 9, MUTED, italic=True)

    # Cover
    p = para("TECHNICAL REFERENCE", before=34, after=6, line=1)
    r = p.runs[0]
    set_run(r, 10, BLUE, True)
    p = para("RScript\nReverse-Engineering Reference", before=0, after=8, line=1.03)
    for r in p.runs:
        set_run(r, 27, NAVY, True)
    p = para("Architecture, file formats, graph semantics, compiler logic, and the 4.15f application", after=20, line=1.1)
    set_run(p.runs[0], 14, MUTED)
    table(
        ["Analysis target", "Evidence", "Scope"],
        [[
            "Legacy source: D:\\Games Modding\\SRHD\\_tools\\rscript\nNewer app: RScript_4.15f\\RScript.exe",
            "Pascal source, deployed files, PE metadata/imports, strings, changelog, CLI/hotkey references, sample RSON, companion SCR/SVR reverse scripts",
            "Static and source-guided behavior reconstruction. The 4.15f executable was not executed or dynamically instrumented.",
        ]],
        [2100, 3900, 3360], small=True,
    )
    callout("Bottom line", "RScript is a graph-first authoring environment for Rangers scripts. The old Delphi 6 code reveals the core model and compiler; 4.15f is a modern Delphi/VCL continuation that adds JSON-like RSON projects, SCR decompilation, integrated DAT handling, CLI automation, richer editing, and RSM export.", "EEF8F2", GREEN)
    para("Prepared 24 Aug 2026. File facts for RScript.exe: version 4.15.0.0, 32-bit native Windows GUI PE, SHA-256 1CF7724E37657E00103652D4843C8A4D3DCFEEDAA533703CE8EA82209252693F.", after=0, line=1.1)
    for r in doc.paragraphs[-1].runs:
        set_run(r, 9, MUTED, italic=True)
    doc.add_page_break()

    heading("1. Executive findings")
    para("The available legacy project is a complete Delphi 6 source tree dated 2004. Its project file creates a board editor, graph library, object-specific property forms, a build form, a BlockPar parser, and a binary buffer. The newer 4.15f package preserves the same core class vocabulary in its native executable - TGraphPoint, TGraphLink, TFormBuild, TFormMain, TFormState, TFormDialog, TBlockParEC, and TCodeAnalyzerEC - which is strong evidence of a source-lineage upgrade rather than a new unrelated tool.")
    para("The modern package changes the user-facing project model from the legacy SVR board serialization to RSON (JSON with a different extension), while retaining compiled SCR production. It also exposes a reverse path: SCR v6, v7, and v8 files can be decompiled to an editable RSON project, optionally recovering dialog text from Lang.dat. The changelog records focused compatibility and reliability work through 4.15f.")
    callout("Evidence discipline", "Statements labeled direct are seen in source, files, PE metadata, or bundled documentation. Statements labeled inference are behavior-level deductions from those direct observations; undocumented binary internals are not presented as fact.", "F8F4EC", ORANGE)
    table(
        ["Finding", "Confidence", "Why"],
        [
            ("Graph board is semantic input, not only visual layout.", "High", "Legacy compiler follows graph links and sorts some branches by board position."),
            ("4.15f continues the legacy Delphi codebase conceptually.", "High", "Same native Delphi/VCL ecosystem, matching class names, BlockPar and graph types, and feature continuity."),
            ("RSON is the normal editable project representation in 4.15f.", "High", "Bundled CLI/changelog plus inspected RSON sample structure."),
            ("4.15f validates the same broad graph-to-SCR pipeline.", "Medium-high", "Bundled form names, configuration, changelog, SCR support and direct legacy source lineage."),
            ("Exact 4.15f internal method bodies match the 2004 code byte-for-byte.", "Not claimed", "Native executable lacks managed metadata and was not disassembled or dynamically traced."),
        ],
        [3300, 1050, 5010], small=True,
    )

    heading("2. Targets and method")
    table(
        ["Target", "What was inspected", "What it establishes"],
        [
            ("Legacy rscript", "Delphi DPR, .pas units, DFMs, CFG.TXT, images, and SVR samples.", "Original object model, persistence, board interaction, compile algorithm, configuration parser."),
            ("RScript_4.15f", "RScript.exe metadata and PE imports; 216 icon bitmaps; five JSON schemes; cfg/changelog/CLI/hotkeys text files.", "Modern technology, forms/types, delivered feature surface, command syntax, version history."),
            ("Project corpus", "A 261,067-byte RSON project plus local SCR/SVR corpus and companion Python SCR/SVR readers.", "Current RSON shape and independently readable compiled/legacy-format concepts."),
        ],
        [1750, 3600, 4010], small=True,
    )
    bullets([
        "Static analysis only for 4.15f: no execution, debugger attachment, process injection, network activity, or modification of game/tool files.",
        "Native PE inspection reports a PE32 GUI executable (machine 0x014C), 11 sections, no CLR directory, and file version 4.15.0.0. Runtime type strings identify Embarcadero Delphi System.*, Vcl.* and System.JSON components.",
        "The import surface is desktop-oriented: Win32 UI, GDI, common controls, dialogs, shell integration, registry, OLE, printing and file I/O. No statically imported WinINet, WinHTTP, WinSock or URLMon networking library was found.",
    ])
    figure("architecture.png", "Figure 1. Directly observed file/package capabilities and reconstructed data flow.")

    heading("3. Legacy source architecture")
    heading("3.1 Application composition", 2)
    para("The legacy RScript.dpr is an application shell that instantiates every object editor at startup. Form_Main owns the interactive board. GraphUnit implements generic nodes, links, rectangle annotations, hit-testing, drawing, persistence and relationship lookup. src/main.pas registers concrete graph object interfaces and gates legal link creation. Form_Build traverses the graph and creates compiled output. The EC_* units provide storage, parsing, strings, files, memory and threads.")
    table(
        ["Unit / subsystem", "Responsibility", "Key evidence"],
        [
            ("Form_Main.pas", "Canvas drawing, selection, panning, pointer events, object insertion, load/save and UI state.", "DIDraw, DIMouseDown/Move/Up, PointCreate, New/Save/Load handlers."),
            ("GraphUnit.pas", "Generic in-memory graph and drawing geometry.", "TGraphPoint, TGraphLink, TGraphRectText; link search, hit test, persistence."),
            ("src/main.pas", "Registers node factories and enforces legal connection pairs.", "CreateByName, MainCreateLink, loop guards and CFG function catalog initialization."),
            ("src/Form_Build.pas", "Validation, code emission, localization transformation and binary output.", "BuildCode_r, BuildCodeText, BitBtnBuildClick."),
            ("EC_BlockPar.pas", "Nested name/value/block configuration and language-data structure.", "TBlockParEC parser, binary/text save/load, sorted index."),
            ("EC_Buf.pas", "Bounds-checked growable binary stream for primitive values and strings.", "Add/Get for bytes, ints, floats, bools, ANSI and UTF-16 strings."),
        ],
        [2100, 3900, 3360], small=True,
    )
    heading("3.2 Board model", 2)
    para("TGraphPoint holds local position, display text, optional parent, image key and text rectangle. WorldPos recursively sums a node's parent positions, so the parent relationship supports grouped movement. TGraphLink joins two points, carries a link number and optional arrow, and owns calculated line geometry. TGraphRectText stores free-form board annotations. Global lists hold points, links, annotations and node factories.")
    figure("graph_semantics.png", "Figure 2. The graph combines simulation entities, control flow, dialog flow and board metadata.")

    heading("4. Graph semantics and constraints")
    heading("4.1 Node families", 2)
    table(
        ["Family", "Node types", "Compilation role"],
        [
            ("World", "Star, Planet, Ship, Item, Place, Group", "Defines the world/object records serialized into SCR and referenced by states or links."),
            ("State", "State, StateLink", "Defines behavior, movement, attack/item actions and transition conditions. A StateLink has expression and priority."),
            ("Control flow", "Operation (Top), If, While, Variable, Ether", "Generates script statements, conditional blocks, variables and message actions."),
            ("Dialog", "Dialog, DialogMsg, DialogAnswer", "Builds dialog sequence and answer paths; text becomes localization-aware source code."),
            ("Presentation", "GraphRectText, parent links, icons, coordinates", "Organizes the board. Some placement and parent semantics affect emitted behavior."),
        ],
        [1650, 3150, 4560], small=True,
    )
    heading("4.2 Link policy", 2)
    para("The source function MainCreateLink is a rule engine, not a generic free-form edge creator. It accepts recognized pairings, rejects duplicate full links, replaces mutually exclusive containment links where necessary, applies direction to asymmetric edges, and rejects cycles for If-to-If and Operation-to-Operation chains. State-to-State links are specialized TStateLink instances so they can carry a condition and priority.")
    bullets([
        "Examples of world links: Star-Star produces a TStarLink; Star-Ship and Star-Planet become directed attachment links; Group-Planet and Group-State are directed; an Item is constrained to one of Planet, Group or Place by replacement logic.",
        "Examples of behavior links: State-If, If-State, If-Operation, If-Ether, and State-State are accepted. State-State transitions receive priority-sensitive code generation.",
        "Examples of dialog links: Dialog-DialogMsg, DialogMsg-DialogAnswer, DialogAnswer-DialogMsg, plus selected links between dialogs/answers and control nodes. Several paths replace an existing incoming target to preserve a single continuation.",
    ])
    callout("Modeling implication", "A board edit can change generated order even without editing code text. Put independent Operations/Ether nodes at deliberate coordinates; use StateLink priority where execution order must not depend on layout.", "FDF0F0", RED)

    heading("5. Core algorithms")
    heading("5.1 Graph-to-code generation", 2)
    para("BuildCode_r is the central recursive emitter. It first gathers outgoing Operations and Ether nodes, orders them by Y then X position, emits each action, and recursively visits its descendants. It next gathers outgoing If nodes in the same spatial order and emits if (<expr>) { ... }. State transitions are handled specially: outgoing State nodes from a State are ordered by TStateLink.FPriority and emit guarded ChangeState(index); exit;. Non-state sources use their first spatially ordered target as an unconditional state change. Dialog message changes and dialog answer additions are emitted after those categories.")
    code_block(
        "emit(node, indent):\n"
        "  actions = outgoing(node, Operation or Ether); sort(actions, y, x)\n"
        "  for a in actions: emit_action(a); emit(a, indent + 1)\n"
        "  conditions = outgoing(node, If); sort(conditions, y, x)\n"
        "  for c in conditions: emit 'if (expr) {'; emit(c, indent + 1); emit '}'\n"
        "  emit_state_transitions(node)  # priority for State sources, else spatial first\n"
        "  emit_dialog_targets(node)     # DChange / DAdd using collection indices"
    )
    table(
        ["Ordering rule", "Purpose", "Complexity / risk"],
        [
            ("Spatial sort", "Provides deterministic source order for ordinary action/condition branches.", "Legacy code uses pairwise swaps: O(k^2) for k targets. Layout changes can change behavior."),
            ("StateLink priority sort", "Makes competing state transitions explicit.", "Also pairwise O(k^2). Equal priorities retain input/list order rather than an explicit tie-break contract."),
            ("Cycle prevention", "Prevents recursive If or Operation traversal from looping indefinitely.", "MainCreateLink detects a reachable target before adding those edge classes."),
        ],
        [2100, 3650, 3610], small=True,
    )
    figure("compile_pipeline.png", "Figure 3. Compiler stages observed in the legacy build handler and carried forward conceptually in 4.15f.")

    heading("5.2 Text and localization transformation", 2)
    para("The legacy builder scans tokenized generated code for string literals. A double-quoted literal becomes a translation table entry and is replaced with CT(\"Script.<ScriptName>.<id>\"). The builder tries to reuse a prior translation ID for identical text; otherwise it assigns a new ID. Tag-like content inside a literal is replaced with numbered Format() placeholders, except formatting tags such as <br>, <Player>, <PlayerFull>, <clr>, and color tags. Name(Player()) and ShortName(Player()) are normalized to PlayerFull and Player respectively. This makes author-facing text externalizable while preserving runtime substitutions.")
    code_block(
        "source:  \"Welcome, <Name(Player())>! <ShipName>\"\n"
        "step 1: normalize player tag; turn other replacement tag into <0>\n"
        "key:     Script.Example.42 = Welcome, <PlayerFull>! <0>\n"
        "output:  Format(CT(\"Script.Example.42\"), \"<0>\", ShipName)"
    )
    heading("5.3 BlockPar indexed lookup", 2)
    para("TBlockParEC stores a linked sequence of elements plus an optional sorted pointer array. Array_Find performs binary search using ComparerStrEC. Duplicate names are represented as a contiguous run: the first element stores group count and following entries record offsets. Insertion binary-searches the target position, updates this duplicate-run bookkeeping, grows the array, and shifts pointers with MoveMemory. Lookup is O(log n) when sorting is enabled; insertion/deletion has O(n) shifting cost.")
    heading("5.4 Binary buffer discipline", 2)
    para("TBufEC keeps current length, capacity, read/write position and an allocated buffer. Capacity grows with a 256-byte surplus. Every getter checks bounds, and setters/checkers validate new length and pointer movement. The writer supports fixed primitives and NUL-terminated ANSI/UTF-16 strings. This is the substrate for legacy SVR persistence and compiled SCR section writing.")

    heading("6. Project and runtime formats")
    figure("format_relationships.png", "Figure 4. Editable, legacy, compiled and modular artifacts in the RScript workflow.")
    table(
        ["Format", "Role", "Directly established behavior"],
        [
            (".svr", "Legacy visual-project persistence", "Old source stores a file version, board graph and main project state using TBufEC and virtual Save/Load methods."),
            (".rson", "Modern editable project", "A JSON-compatible project with script paths/flags, Visual.Objects, Visual.Links and BlockPar strings. Changelog says it replaced the .json extension."),
            (".scr", "Compiled game script", "CLI builds RSON to SCR; 4.15f decompiles SCR v6/v7/v8 into RSON, optionally using Lang.dat."),
            (".rsm", "Modern export representation", "4.14f/4.15f adds RSON-to-RSM export, either one file or split into main/vars/world/places/states/dialogs/code modules."),
            (".dat / .txt", "Linked data and text artifacts", "Lang/Main/CacheData link to projects; DAT can be built from TXT; Lang.dat can restore dialog content."),
            ("cfg.txt + JSON schemes", "Configuration/UI support", "Function signatures, colors and link colors live in cfg; JSON supplies code/project highlighting, folding, pair matching and completion proposals."),
        ],
        [1200, 2100, 6060], small=True,
    )
    heading("6.1 RSON schema observed in an in-use project", 2)
    para("An inspected 261,067-byte RSON file has scalar metadata FileID, FileVersion, ViewPos.x/y, ScriptName, ScriptFileOut, ScriptTextOut, LangDatIn/Out, MainDatIn/Out, CacheDatIn/Out, and ExportLangTxt/ExportLangDat. Its Visual.Objects array contains one record grouping typed collections. The same sample had 247 Visual.Links and 88 BlockPar.EC entries, confirming that project layout and non-visual string data are persisted together.")
    table(
        ["Object collection", "Representative persisted fields", "Why it matters"],
        [
            ("Operations / Statements", "Type, Name, Pos.x/y, Parent, Code.Type, Code", "Shows executable text and board layout are both first-class project data."),
            ("States", "Move, MoveObj, Attack.Count, TakeItem, TakeAllItem, OnTalk, OnActCode, EType, EUnique, EMsg", "Captures state machine behavior and message hooks."),
            ("World objects", "Stars: constellation/priority; Planets: race/economy; Ships/Groups: owner, type, ranges and status", "Matches the legacy compilation entity families."),
            ("Dialog collections", "DialogMessages and DialogAnswers carry Msg and numeric references", "Preserves dialog graph content independently of generated runtime code."),
            ("Visual.Links", "Type, Begin, End, Nom, Arrow", "Retains graph topology and edge presentation data."),
        ],
        [1900, 4300, 3160], small=True,
    )
    heading("6.2 SCR binary layout", 2)
    para("The companion Python reader/writer independently describes the older compiled sequence as: uint version; uint offset placeholder; global variables; global code; local variables; constellation count; stars; places; items; groups; group links; init/turn/dialog-begin code; states; dialogs; dialog messages; dialog answers. The legacy build source writes the same broad categories. The helper itself supports v6/v7, while RScript 4.15f's shipped changelog explicitly declares v6/v7/v8 decompilation support. Therefore the sequence is a high-confidence baseline, not a claim that all v8 fields are identical.")
    callout("Round-trip boundary", "A decompiled SCR is an editable reconstruction, not necessarily the original source project. Recovering dialog text depends on Lang.dat; escaping may require the optional triple-backslash setting; new 4.15f errors identify missing Lang.dat keys more precisely.", "FDF0F0", RED)

    heading("7. RScript 4.15f reverse-engineering profile")
    heading("7.1 Executable and package facts", 2)
    table(
        ["Property", "Observed value", "Interpretation"],
        [
            ("File identity", "RScript.exe, version 4.15.0.0, FileDescription/ProductName RScript, copyright indiemagpie.", "Release artifact, final 4.15f changelog entry dated 04 Aug 2026."),
            ("PE form", "PE32 x86 GUI (machine 0x014C); entry RVA 0x0053A240; no CLR directory; 11 sections.", "Native application, not a .NET assembly. ILSpy correctly rejects it for lack of managed metadata."),
            ("Framework", "Strings reference System.*, Vcl.Graphics, Vcl.Controls, Vcl.ComCtrls, Vcl.Dialogs, System.JSON and Delphi class signatures.", "Modern Embarcadero Delphi/VCL build, but the exact IDE version is not proven."),
            ("Resource package", "216 BMP icons in Default, Denball and Murgesku themes; 5 JSON scheme files; cfg/changelog/CLI/hotkeys docs.", "Visual theming and editor behavior are data-driven outside the executable."),
            ("Static imports", "Windows UI/GDI, dialogs, shell, registry, OLE, common controls, printer and file APIs.", "Desktop editor with registry-backed settings and file integration. No static network-import evidence."),
        ],
        [1800, 3900, 3660], small=True,
    )
    heading("7.2 Recovered modern form inventory", 2)
    para("Native type strings directly expose TFormMain, TFormBuild, TFormCode, TFormDAT, TFormRSON, TFormSCR, TFormExportRsm, TFormSearch, TFormFindReplace, TFormSettings, TFormFastEdit, TFormWhile, and the object editors carried forward from the legacy program. This inventory corroborates the packaged text documentation without assuming individual method implementations.")
    table(
        ["Modern surface", "Direct evidence", "Likely role (inference where noted)"],
        [
            ("RSON / SCR / RSM forms", "TFormRSON, TFormSCR, TFormExportRsm type strings; CLI and changelog.", "Project editor, SCR decompile/import view, and modular export UI."),
            ("DAT workflow", "TFormDAT, BlockPar.EC strings and changelog.", "Built-in DAT editing/conversion; 4.0 removed BlockParEditor 1.8 as a required dependency."),
            ("Code editing", "TFormCode, syntax schemes with Highlighter/CodeFolding/MatchingPair/CompletionProposal.", "Syntax-highlighted editor with folding, bracket pairing and completion."),
            ("Search and bulk editing", "TFormSearch/TFormFindReplace/TFormFastEdit plus 4.11f release notes.", "Search results, focus-centering, code find/replace and faster edit behavior."),
            ("Settings/theme/icons", "TFormSettings; Dark/Light schemes; cfg color sets; 216 icon assets.", "Themes, icon packs, display/edit preferences and zoom/mesh choices."),
        ],
        [1950, 3800, 3610], small=True,
    )
    heading("7.3 Feature evolution relevant to 4.15f", 2)
    table(
        ["Version", "Documented change", "Engineering significance"],
        [
            ("4.0f", "SCR v6/v7/v8 decompilation; RSON restoration; integrated BlockPar; icon packs; search redesign.", "Introduces the bidirectional project/compiled workflow and removes an external DAT dependency."),
            ("4.6f-4.8f", "Faster buffer, diagnostics, BlockPar fixes, DAT TXT build and batch conversion/dump tools.", "Focus on large-script performance and migration reliability."),
            ("4.11f", "Native BlockPar replacement, selection rectangle/bulk operations, search centering, no zoom flicker.", "Reworks shared infrastructure and board ergonomics."),
            ("4.12f-4.13f", "Wine mesh-size fix; error line and board-element identification.", "Improves cross-platform behavior and compiler diagnosis."),
            ("4.14f-4.15f", "RSM export and CLI update; DAT-from-TXT update; missing Lang.dat keys report exact error.", "Adds export architecture and finalizes data/decompile feedback."),
        ],
        [1250, 4150, 3960], small=True,
    )

    heading("8. CLI and operator workflow")
    table(
        ["Command", "Inputs", "Output / behavior"],
        [
            ("RScript.exe --cli -b project.rson", "RSON; build options stored inside project.", "Compiles script using project parameters."),
            ("RScript.exe --cli -b project.rson out.scr out.txt --full", "RSON plus explicit SCR/TXT paths.", "Compiles with caller-supplied output parameters."),
            ("RScript.exe --cli -x project.rson out.rsm", "RSON, target RSM.", "Exports one RSM file."),
            ("RScript.exe --cli -x project.rson out.rsm --split", "RSON, target root.", "Exports modular RSM files (main/vars/world/places/states/dialogs/code)."),
            ("RScript.exe --cli -d in.scr out.rson [--langdat Lang.dat]", "Compiled SCR; optional Lang.dat.", "Decompiles to RSON; optional language data assists dialog recovery."),
        ],
        [3700, 2300, 3360], small=True,
    )
    heading("8.1 Recommended safe workflow", 2)
    bullets([
        "Keep editable RSON and emitted SCR separate in source control. Treat SCR as a build product and retain the RSON board as the authoritative editable source.",
        "When adding independent actions from one node, position them intentionally or add explicit structure; the legacy compiler sorts by Y then X before generating code.",
        "For a decompiled project, first build without triple-backslash escaping. Enable it only when a recovered literal prevents recompilation, exactly as the tool documentation advises.",
        "Provide the corresponding Lang.dat during decompilation whenever dialog text matters. Review missing-key diagnostics instead of accepting silent text loss.",
        "Use --cli in repeatable build scripts and reserve GUI operations for topology editing, visual diagnosis, and interactive recovery work.",
    ])
    heading("8.2 Board hotkeys visible in 4.15f", 2)
    para("The bundled hotkey reference documents Ctrl+S save, Ctrl+B build, Ctrl+F element-number search, Space/Insert for insertion, Delete for quick deletion, Ctrl+C for copying, Ctrl-drag for creating parent links, and Ctrl-click to remove a parent link. The code editor documents indent/outdent, find, delete line/to-caret, comment toggles, and line markers navigated with F2. These are operational evidence of the richer selection and editor facilities, not just icon-level hints.")

    heading("9. Risks, compatibility and test strategy")
    table(
        ["Risk", "Cause", "Practical mitigation"],
        [
            ("Unintended execution order", "Board-coordinate sorting is a semantic order source for ordinary branches.", "Review generated code/log; place nodes deliberately; favor priority-bearing state links for transitions."),
            ("Lossy decompile recovery", "SCR omits authoring choices and dialog text may be external to SCR.", "Archive RSON; use matching Lang.dat; compare recovered code before replacing originals."),
            ("String/escaping build errors", "Localization extraction, Format tags and legacy escape handling transform source strings.", "Build early; use diagnostic line/object data; use triple-backslash fallback only when required."),
            ("DAT compatibility failure", "BlockPar/DAT handling changed across releases and source files can have missing keys.", "Use 4.15f built-in converter; keep TXT source; test a small fixture and inspect exact error keys."),
            ("Platform/UI differences", "4.12f fixes Wine mesh-size behavior; zoom and DPI changed in prior releases.", "Store mesh size in settings, test target Wine/Windows environments, avoid relying on view scale for grid behavior."),
        ],
        [2100, 3600, 3660], small=True,
    )
    heading("9.1 Suggested validation matrix", 2)
    table(
        ["Test", "Success condition", "Evidence to retain"],
        [
            ("RSON -> SCR", "Build succeeds with expected output and no diagnostics.", "CLI log, output hashes, generated text and SCR."),
            ("SCR -> RSON -> SCR", "Recovered project recompiles; expected functional properties and entity counts match.", "Original/rebuilt diff, decompiler diagnostics, Lang.dat version."),
            ("Layout-order regression", "Moving unlinked siblings changes only intended generated statement order.", "Before/after generated code snapshots."),
            ("DAT/TXT conversion", "Rebuilt DAT resolves all referenced keys and dialogs.", "Key list, missing-key report, sample in-game/manual validation."),
            ("RSM export", "Single and --split exports contain all expected modules and can be reviewed deterministically.", "Module manifest and file hashes."),
        ],
        [2000, 4200, 3160], small=True,
    )

    heading("10. Source map and limits")
    para("The following primary local artifacts were inspected. This report does not rely on an internet source or execution trace. It deliberately separates static facts from inferences so it can serve as an engineering baseline for future debugger-assisted reverse engineering.")
    table(
        ["Artifact", "Used for"],
        [
            (r"D:\Games Modding\SRHD\_tools\rscript\RScript.dpr", "Legacy application composition and forms."),
            (r"D:\Games Modding\SRHD\_tools\rscript\GraphUnit.pas", "Graph structures, geometry, lookup and persistence."),
            (r"D:\Games Modding\SRHD\_tools\rscript\src\main.pas", "Node registration, legal links and graph-loop guards."),
            (r"D:\Games Modding\SRHD\_tools\rscript\src\Form_Build.pas", "Compiler traversal, text localization and build validation."),
            (r"D:\Games Modding\SRHD\_tools\rscript\EC_BlockPar.pas and EC_Buf.pas", "Config/data parser and binary-buffer algorithms."),
            (r"D:\Games Modding\SRHD\_tools\RScript_4.15f\RScript.exe", "PE identity, native VCL/JSON type strings and static imports."),
            (r"D:\Games Modding\SRHD\_tools\RScript_4.15f\{changelog,cli,hotkeys,cfg}.txt", "Release history, CLI, workflow and function/theme metadata."),
            (r"D:\Games Modding\SRHD\_tools\RScript_4.15f\Schemes\*.json", "Code-editor feature configuration."),
            (r"D:\Games Modding\SRHD\HowToReverse\scr_dump\rscript\file\{scr,svr,enums}.py", "Companion serialization model used to corroborate formats."),
            (r"D:\Games Modding\SRHD\dev_mod_tool\...\PC_final_orig+block_pirates.rson", "Current RSON schema observation."),
        ],
        [4400, 4960], small=True,
    )
    callout("What remains for a deeper phase", "To derive exact 4.15f method-level differences, run a controlled dynamic analysis on copied fixture files, capture file I/O, and use native Delphi-aware disassembly with RTTI/VMT recovery. That scope is intentionally outside this static reference.", "F8F4EC", ORANGE)

    doc.core_properties.title = "RScript Reverse-Engineering Reference"
    doc.core_properties.subject = "RScript architecture, formats and algorithms"
    doc.core_properties.author = "Codex"
    doc.core_properties.comments = "Static reverse-engineering documentation created from local source and package evidence."
    doc.save(DOCX)
    print(DOCX)


if __name__ == "__main__":
    build_doc()
