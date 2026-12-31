#!/usr/bin/env python3
"""Writes the Unicode 16.0 data tables of src/Darkraise/Text/Unicode (text shaping plan, D2).

generate.py              write the tables into the repository
generate.py --out DIR    write them under DIR, at the same relative paths, instead
generate.py --fetch      download every input whose file is missing or differs from its pin, then write

The inputs are committed under tools/unicode and pinned by SHA-256 in inputs.json: nineteen files of the Unicode
Character Database 16.0.0 under ucd/, and under ms-use/ Microsoft's IndicSyllabicCategory-Additional.txt,
IndicPositionalCategory-Additional.txt and IndicShapingInvalidCluster.txt as HarfBuzz 11.4.5 carries them. A file
that differs from its pin stops the generator.

Each per-code-point property is a three-stage table of bytes: the code point's high bits index the first stage, which
names a block of the second, which names a block of the third holding the values; equal blocks are stored once, and
the stage sizes are chosen per table to make it smallest. Several properties share a byte where an algorithm reads
them together (bidi, line breaking, grapheme clusters). The USE category, the Indic categories and the vowel
constraints are derived from the inputs as HarfBuzz 11.4.5's gen-use-table.py, gen-indic-table.py and
gen-vowel-constraints.py derive them; those three parts are ports of HarfBuzz's Python (Old MIT,
THIRD-PARTY-NOTICES.md), and the C# files they write open with HarfBuzz's origin header.

It also writes tests/Darkraise.AotTests/Modules/UnicodeSamples.g.cs: each table's values at a few hundred code points,
which the NativeAOT check compares with the tables compiled into the binary.
"""
import argparse
import collections
import hashlib
import json
import os
import sys
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
INPUTS = os.path.join(HERE, "inputs.json")
DATA_DIR = "src/Darkraise/Text/Unicode/Data"
SCRIPT_FILE = "src/Darkraise/Text/Unicode/UnicodeScript.g.cs"
SAMPLES_FILE = "tests/Darkraise.AotTests/Modules/UnicodeSamples.g.cs"
MAX = 0x110000

HARFBUZZ_SOURCE = "https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/"
ATTESTATION = (
    "// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use\n"
    "// and public NuGet distribution.\n"
)

# The orders of the C# enums of src/Darkraise/Text/Unicode/UnicodeProperties.cs.
GENERAL_CATEGORIES = (
    "Cc", "Cf", "Cn", "Co", "Cs", "Ll", "Lm", "Lo", "Lt", "Lu", "Mc", "Me", "Mn", "Nd", "Nl", "No", "Pc", "Pd", "Pe",
    "Pf", "Pi", "Po", "Ps", "Sc", "Sk", "Sm", "So", "Zl", "Zp", "Zs",
)
BIDI_CLASSES = (
    "L", "R", "AL", "EN", "ES", "ET", "AN", "CS", "NSM", "BN", "B", "S", "WS", "ON", "LRE", "LRO", "RLE", "RLO", "PDF",
    "LRI", "RLI", "FSI", "PDI",
)
BRACKET_TYPES = ("n", "o", "c")
VERTICAL_ORIENTATIONS = ("R", "Tr", "U", "Tu")
LINE_BREAK_CLASSES = (
    "BK", "CR", "LF", "CM", "NL", "SG", "WJ", "ZW", "GL", "SP", "ZWJ", "B2", "BA", "BB", "HY", "CB", "CL", "CP", "EX",
    "IN", "NS", "OP", "QU", "IS", "NU", "PO", "PR", "SY", "AI", "AK", "AL", "AP", "AS", "CJ", "EB", "EM", "H2", "H3",
    "HL", "ID", "JL", "JV", "JT", "RI", "SA", "VF", "VI", "XX",
)
GRAPHEME_BREAKS = (
    "Other", "CR", "LF", "Control", "Extend", "ZWJ", "Regional_Indicator", "Prepend", "SpacingMark", "L", "V", "T",
    "LV", "LVT",
)
CONJUNCT_BREAKS = ("None", "Linker", "Consonant", "Extend")

# The binary properties a regular expression names that no other table gives (ECMA-262, table "Binary Unicode property
# aliases"): the name, its alias or the name again, and the file. Changes_When_NFKC_Casefolded is left out: its file is
# larger than all the others.
BINARY_PROPERTIES = tuple(
    (name, alias, path)
    for path, names in (
        ("PropList.txt", (
            ("ASCII_Hex_Digit", "AHex"), ("Bidi_Control", "Bidi_C"), ("Dash", "Dash"), ("Deprecated", "Dep"),
            ("Diacritic", "Dia"), ("Extender", "Ext"), ("Hex_Digit", "Hex"), ("IDS_Binary_Operator", "IDSB"),
            ("IDS_Trinary_Operator", "IDST"), ("Ideographic", "Ideo"), ("Join_Control", "Join_C"),
            ("Logical_Order_Exception", "LOE"), ("Noncharacter_Code_Point", "NChar"), ("Pattern_Syntax", "Pat_Syn"),
            ("Pattern_White_Space", "Pat_WS"), ("Quotation_Mark", "QMark"), ("Radical", "Radical"),
            ("Regional_Indicator", "RI"), ("Sentence_Terminal", "STerm"), ("Soft_Dotted", "SD"),
            ("Terminal_Punctuation", "Term"), ("Unified_Ideograph", "UIdeo"), ("Variation_Selector", "VS"),
            ("White_Space", "space"),
        )),
        ("DerivedCoreProperties.txt", (
            ("Alphabetic", "Alpha"), ("Case_Ignorable", "CI"), ("Cased", "Cased"), ("Changes_When_Casefolded", "CWCF"),
            ("Changes_When_Casemapped", "CWCM"), ("Changes_When_Lowercased", "CWL"),
            ("Changes_When_Titlecased", "CWT"), ("Changes_When_Uppercased", "CWU"),
            ("Default_Ignorable_Code_Point", "DI"), ("Grapheme_Base", "Gr_Base"), ("Grapheme_Extend", "Gr_Ext"),
            ("ID_Continue", "IDC"), ("ID_Start", "IDS"), ("Lowercase", "Lower"), ("Math", "Math"),
            ("Uppercase", "Upper"), ("XID_Continue", "XIDC"), ("XID_Start", "XIDS"),
        )),
        ("emoji/emoji-data.txt", (
            ("Emoji", "Emoji"), ("Emoji_Component", "EComp"), ("Emoji_Modifier", "EMod"),
            ("Emoji_Modifier_Base", "EBase"), ("Emoji_Presentation", "EPres"), ("Extended_Pictographic", "ExtPict"),
        )),
    )
    for name, alias in names
)

# HarfBuzz 11.4.5's category numbers: the export lines of hb-ot-shaper-use-machine.rl, and of the Indic, Khmer and
# Myanmar machines, whose names share their numbers.
USE_NUMBERS = {
    "O": 0, "B": 1, "N": 4, "GB": 5, "CGJ": 6, "SUB": 11, "H": 12, "HN": 13, "ZWNJ": 14, "WJ": 16, "R": 18, "CS": 43,
    "IS": 44, "Sk": 48, "G": 49, "J": 50, "SB": 51, "SE": 52, "HVM": 53, "HM": 54, "HR": 55, "RK": 56, "FAbv": 24,
    "FBlw": 25, "FPst": 26, "MAbv": 27, "MBlw": 28, "MPst": 29, "MPre": 30, "CMAbv": 31, "CMBlw": 32, "VAbv": 33,
    "VBlw": 34, "VPst": 35, "VPre": 22, "VMAbv": 37, "VMBlw": 38, "VMPst": 39, "VMPre": 23, "SMAbv": 41, "SMBlw": 42,
    "FMAbv": 45, "FMBlw": 46, "FMPst": 47,
}
INDIC_CATEGORY_NUMBERS = {
    "X": 0, "C": 1, "V": 2, "N": 3, "H": 4, "ZWNJ": 5, "ZWJ": 6, "M": 7, "SM": 8, "A": 9, "VD": 9, "PLACEHOLDER": 10,
    "DOTTEDCIRCLE": 11, "RS": 12, "MPst": 13, "Repha": 14, "Ra": 15, "CM": 16, "Symbol": 17, "CS": 18, "SMPst": 57,
    "VAbv": 20, "VBlw": 21, "VPre": 22, "VPst": 23, "Robatic": 25, "Xgroup": 26, "Ygroup": 27, "IV": 2, "DB": 3,
    "GB": 10, "As": 32, "MH": 35, "MR": 36, "MW": 37, "MY": 38, "PT": 39, "VS": 40, "ML": 41,
}
INDIC_POSITION_NUMBERS = {
    "START": 0, "RA_TO_BECOME_REPH": 1, "PRE_M": 2, "PRE_C": 3, "BASE_C": 4, "AFTER_MAIN": 5, "ABOVE_C": 6,
    "BEFORE_SUB": 7, "BELOW_C": 8, "AFTER_SUB": 9, "BEFORE_POST": 10, "POST_C": 11, "AFTER_POST": 12, "SMVD": 13,
    "END": 14,
}

HEADER = (
    "// <auto-generated>\n"
    "// Written by tools/unicode/generate.py from the Unicode Character Database {unicode}; do not edit.\n"
    "// </auto-generated>\n"
)


class GenerateError(Exception):
    pass


# ---------------------------------------------------------------------------------------------------------------------
# Inputs.


def load_pins():
    with open(INPUTS, encoding="utf-8") as f:
        return json.load(f)


def sha256_of(path):
    with open(path, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


def check_inputs(pins, fetch=False):
    for entry in pins["files"]:
        path = os.path.join(HERE, entry["path"])
        if fetch and (not os.path.isfile(path) or sha256_of(path) != entry["sha256"]):
            with urllib.request.urlopen(entry["url"], timeout=120) as response:
                data = response.read()
            if hashlib.sha256(data).hexdigest() != entry["sha256"]:
                raise GenerateError(f"{entry['url']} does not match its pin")
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as f:
                f.write(data)
        if not os.path.isfile(path):
            raise GenerateError(f"tools/unicode/{entry['path']} is missing (run with --fetch)")
        if sha256_of(path) != entry["sha256"]:
            raise GenerateError(f"tools/unicode/{entry['path']} differs from its pin in inputs.json")


def ucd_path(name):
    return os.path.join(HERE, "ucd", name)


def ms_use_path(name):
    return os.path.join(HERE, "ms-use", name)


def data_lines(path):
    """Each data line's fields, comments and blank lines left out."""
    with open(path, encoding="utf-8") as f:
        for line in f:
            body = line.split("#", 1)[0].strip()
            if body:
                yield [field.strip() for field in body.split(";")]


def code_range(text):
    parts = text.split("..")
    start = int(parts[0], 16)
    return start, (int(parts[1], 16) if len(parts) > 1 else start)


def missing_lines(path):
    """The (start, end, values) of each '# @missing:' line, in file order."""
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("# @missing:"):
                fields = [field.strip() for field in line[len("# @missing:"):].split(";")]
                start, end = code_range(fields[0])
                yield start, end, fields[1:]


def property_aliases():
    """For each property short name, a map from every alias of each value to its short name, and the values in order."""
    aliases = collections.defaultdict(dict)
    order = collections.defaultdict(list)
    for fields in data_lines(ucd_path("PropertyValueAliases.txt")):
        prop = fields[0]
        if prop == "ccc":
            fields = [fields[0]] + fields[2:]
        short = fields[1]
        order[prop].append((short, fields[2] if len(fields) > 2 else short))
        for alias in fields[1:]:
            aliases[prop][alias] = short
    return aliases, order


def enumerated(path, prop, aliases, field=1, default=None, select=None):
    """An enumerated property's short value per code point: the @missing lines, then the data lines over them."""
    values = [default] * MAX
    for start, end, rest in missing_lines(path):
        if select is not None:
            if rest[0] != select:
                continue
            rest = rest[1:]
        value = aliases[prop].get(rest[0], rest[0]) if prop else rest[0]
        values[start:end + 1] = [value] * (end - start + 1)
    for fields in data_lines(path):
        if select is not None and (len(fields) < 3 or fields[1] != select):
            continue
        start, end = code_range(fields[0])
        raw = fields[field]
        value = aliases[prop].get(raw, raw) if prop else raw
        values[start:end + 1] = [value] * (end - start + 1)
    return values


def binary_property(path, name):
    flags = bytearray(MAX)
    for fields in data_lines(path):
        if len(fields) >= 2 and fields[1] == name:
            start, end = code_range(fields[0])
            flags[start:end + 1] = b"\x01" * (end - start + 1)
    return flags


def unicode_data():
    """General category, combining class, Bidi_Mirrored and canonical decomposition per code point, ranges expanded."""
    gc = ["Cn"] * MAX
    ccc = bytearray(MAX)
    mirrored = bytearray(MAX)
    decompositions = {}
    first = None
    for fields in data_lines(ucd_path("UnicodeData.txt")):
        code = int(fields[0], 16)
        name = fields[1]
        if name.endswith(", First>"):
            first = code
            continue
        start = first if name.endswith(", Last>") else code
        first = None
        count = code - start + 1
        gc[start:code + 1] = [fields[2]] * count
        ccc[start:code + 1] = bytes([int(fields[3])]) * count
        if fields[9] == "Y":
            mirrored[start:code + 1] = b"\x01" * count
        mapping = fields[5]
        if mapping and not mapping.startswith("<"):
            decompositions[code] = tuple(int(v, 16) for v in mapping.split())
    return gc, ccc, mirrored, decompositions


# ---------------------------------------------------------------------------------------------------------------------
# Three-stage tables.


class Trie:
    def __init__(self, values, missing):
        self.values = bytes(values)
        self.missing = missing
        best = None
        for b3 in range(3, 9):
            for b2 in range(2, 9):
                candidate = self._build(b2, b3)
                if best is None or candidate["bytes"] < best["bytes"]:
                    best = candidate
        self.__dict__.update(best)

    def _build(self, b2, b3):
        leaf_size, block_size = 1 << b3, 1 << b2
        leaves, leaf_ids = {}, []
        for at in range(0, MAX, leaf_size):
            chunk = self.values[at:at + leaf_size]
            leaf_ids.append(leaves.setdefault(chunk, len(leaves)))
        blocks, block_ids = {}, []
        for at in range(0, len(leaf_ids), block_size):
            chunk = tuple(leaf_ids[at:at + block_size])
            block_ids.append(blocks.setdefault(chunk, len(blocks)))
        stage2 = [leaf for block in blocks for leaf in block]
        stage3 = b"".join(leaves)
        wide1, wide2 = len(blocks) > 256, len(leaves) > 256
        size = len(block_ids) * (2 if wide1 else 1) + len(stage2) * (2 if wide2 else 1) + len(stage3)
        return {"b2": b2, "b3": b3, "stage1": block_ids, "stage2": stage2, "stage3": stage3, "wide1": wide1,
                "wide2": wide2, "bytes": size}

    def lookup(self, code):
        block = self.stage1[code >> (self.b2 + self.b3)]
        leaf = self.stage2[(block << self.b2) | ((code >> self.b3) & ((1 << self.b2) - 1))]
        return self.stage3[(leaf << self.b3) | (code & ((1 << self.b3) - 1))]


def span_literal(name, element, numbers, indent="    ", visibility="private"):
    lines = [f"{indent}{visibility} static ReadOnlySpan<{element}> {name} =>", f"{indent}["]
    row, width = [], len(indent) + 4
    for number in numbers:
        text = f"{number},"
        if row and width + len(text) + 1 > 120:
            lines.append(indent + "    " + " ".join(row))
            row, width = [], len(indent) + 4
        row.append(text)
        width += len(text) + 1
    if row:
        lines.append(indent + "    " + " ".join(row))
    lines.append(f"{indent}];")
    return "\n".join(lines)


def trie_class(name, summary, trie):
    shift1 = trie.b2 + trie.b3
    type1 = "ushort" if trie.wide1 else "byte"
    type2 = "ushort" if trie.wide2 else "byte"
    size = (f"Stage1.Length{' * sizeof(ushort)' if trie.wide1 else ''} + Stage2.Length"
            f"{' * sizeof(ushort)' if trie.wide2 else ''} + Stage3.Length")
    return "\n".join([
        f"// {summary}",
        f"internal static class {name}",
        "{",
        f"    private const byte Missing = {trie.missing};",
        "",
        "    internal static int Bytes => " + size + ";",
        "",
        "    internal static byte Get(int codePoint)",
        "    {",
        "        if ((uint)codePoint > 0x10FFFF)",
        "            return Missing;",
        f"        int block = Stage1[codePoint >> {shift1}];",
        f"        int leaf = Stage2[(block << {trie.b2}) | ((codePoint >> {trie.b3}) & {(1 << trie.b2) - 1})];",
        f"        return Stage3[(leaf << {trie.b3}) | (codePoint & {(1 << trie.b3) - 1})];",
        "    }",
        "",
        span_literal("Stage1", type1, trie.stage1),
        "",
        span_literal("Stage2", type2, trie.stage2),
        "",
        span_literal("Stage3", "byte", trie.stage3),
        "}",
    ])


def packed_ranges(flags):
    """The ranges of a set in order, each as the gap since the last one's end and its length less one, in LEB128."""
    packed, end, code = bytearray(), 0, flags.find(1)
    while code >= 0:
        after = flags.find(0, code)
        after = MAX if after < 0 else after
        for number in (code - end, after - code - 1):
            while number >= 0x80:
                packed.append(number & 0x7F | 0x80)
                number >>= 7
            packed.append(number)
        end, code = after, flags.find(1, after)
    return packed


# ---------------------------------------------------------------------------------------------------------------------
# HarfBuzz 11.4.5's derivations, ported from its Python (Old MIT).
#
# The three functions below follow gen-use-table.py, gen-indic-table.py and gen-vowel-constraints.py statement for
# statement where they compute values; the C and Rust printing is replaced by the tables above.


def hb_read(path, field_of=lambda fields: fields[1]):
    """gen-*.py's input loop: a value per line's range; UnicodeData.txt's First and Last lines are not expanded."""
    values = {}
    for fields in data_lines(path):
        if len(fields) == 1:
            continue
        start, end = code_range(fields[0])
        value = field_of(fields)
        if value is None:
            continue
        for u in range(start, end + 1):
            values[u] = value
    return values


USE_DISABLED_SCRIPTS = {"Arabic", "Lao", "Samaritan", "Syriac", "Thai"}


def use_categories():
    """gen-use-table.py: the USE category of every code point it lists; every other one is O."""
    isc = hb_read(ucd_path("IndicSyllabicCategory.txt"))
    ipc = hb_read(ucd_path("IndicPositionalCategory.txt"))
    ajt = hb_read(ucd_path("ArabicShaping.txt"), lambda f: "jt_" + f[2])
    udi = hb_read(ucd_path("DerivedCoreProperties.txt"),
                  lambda f: f[1] if f[1] == "Default_Ignorable_Code_Point" else None)
    ugc = hb_read(ucd_path("UnicodeData.txt"), lambda f: f[2])
    blocks = hb_read(ucd_path("Blocks.txt"))
    scripts = hb_read(ucd_path("Scripts.txt"))
    isc.update(hb_read(ms_use_path("IndicSyllabicCategory-Additional.txt"),
                       lambda f: "Syllable_Modifier" if f[1] == "Consonant_Final_Modifier" else f[1]))
    ipc.update(hb_read(ms_use_path("IndicPositionalCategory-Additional.txt"),
                       lambda f: "Not_Applicable" if f[1] == "NA" else f[1]))

    defaults = ("Other", "Not_Applicable", "jt_X", "", "Cn", "No_Block", "Unknown")
    sources = (isc, ipc, ajt, udi, ugc, blocks, scripts)
    combined = {}
    for i, d in enumerate(sources):
        for u, v in d.items():
            if u not in combined:
                if i >= 4:
                    continue
                combined[u] = list(defaults)
            combined[u][i] = v
    combined = {k: v for k, v in combined.items() if v[6] not in USE_DISABLED_SCRIPTS}

    def is_BASE(U, UISC, UDI, UGC, AJT):
        return (UISC in ["Number", "Consonant", "Consonant_Head_Letter", "Tone_Letter", "Vowel_Independent"] or
                AJT in ["jt_C", "jt_D", "jt_L", "jt_R"] and UISC != "Joiner" or
                (UGC == "Lo" and UISC in ["Avagraha", "Bindu", "Consonant_Final", "Consonant_Medial",
                                          "Consonant_Subjoined", "Vowel", "Vowel_Dependent"]))

    def is_BASE_NUM(U, UISC, UDI, UGC, AJT):
        return UISC == "Brahmi_Joining_Number"

    def is_BASE_OTHER(U, UISC, UDI, UGC, AJT):
        if UISC == "Consonant_Placeholder":
            return True
        return U in [0x2015, 0x2022, 0x25FB, 0x25FC, 0x25FD, 0x25FE]

    def is_CGJ(U, UISC, UDI, UGC, AJT):
        return UISC == "Joiner" or UDI and UGC in ["Mc", "Me", "Mn"]

    def is_CONS_FINAL(U, UISC, UDI, UGC, AJT):
        return (UISC == "Consonant_Final" and UGC != "Lo") or UISC == "Consonant_Succeeding_Repha"

    def is_CONS_FINAL_MOD(U, UISC, UDI, UGC, AJT):
        return UISC == "Syllable_Modifier"

    def is_CONS_MED(U, UISC, UDI, UGC, AJT):
        return UISC == "Consonant_Medial" and UGC != "Lo" or UISC == "Consonant_Initial_Postfixed"

    def is_CONS_MOD(U, UISC, UDI, UGC, AJT):
        return UISC in ["Nukta", "Gemination_Mark", "Consonant_Killer"]

    def is_CONS_SUB(U, UISC, UDI, UGC, AJT):
        return UISC == "Consonant_Subjoined" and UGC != "Lo"

    def is_CONS_WITH_STACKER(U, UISC, UDI, UGC, AJT):
        return UISC == "Consonant_With_Stacker"

    def is_HALANT(U, UISC, UDI, UGC, AJT):
        return UISC == "Virama" and not is_HALANT_OR_VOWEL_MODIFIER(U, UISC, UDI, UGC, AJT)

    def is_HALANT_OR_VOWEL_MODIFIER(U, UISC, UDI, UGC, AJT):
        return U == 0x0DCA

    def is_HALANT_NUM(U, UISC, UDI, UGC, AJT):
        return UISC == "Number_Joiner"

    def is_HIEROGLYPH(U, UISC, UDI, UGC, AJT):
        return UISC == "Hieroglyph"

    def is_HIEROGLYPH_JOINER(U, UISC, UDI, UGC, AJT):
        return UISC == "Hieroglyph_Joiner"

    def is_HIEROGLYPH_MIRROR(U, UISC, UDI, UGC, AJT):
        return UISC == "Hieroglyph_Mirror"

    def is_HIEROGLYPH_MOD(U, UISC, UDI, UGC, AJT):
        return UISC == "Hieroglyph_Modifier"

    def is_HIEROGLYPH_SEGMENT_BEGIN(U, UISC, UDI, UGC, AJT):
        return UISC in ["Hieroglyph_Mark_Begin", "Hieroglyph_Segment_Begin"]

    def is_HIEROGLYPH_SEGMENT_END(U, UISC, UDI, UGC, AJT):
        return UISC in ["Hieroglyph_Mark_End", "Hieroglyph_Segment_End"]

    def is_INVISIBLE_STACKER(U, UISC, UDI, UGC, AJT):
        return UISC == "Invisible_Stacker" and not is_SAKOT(U, UISC, UDI, UGC, AJT)

    def is_ZWNJ(U, UISC, UDI, UGC, AJT):
        return UISC == "Non_Joiner"

    def is_OTHER(U, UISC, UDI, UGC, AJT):
        return ((UGC == "Po" or UISC in ["Consonant_Dead", "Joiner", "Modifying_Letter", "Other"])
                and not is_BASE(U, UISC, UDI, UGC, AJT)
                and not is_BASE_OTHER(U, UISC, UDI, UGC, AJT)
                and not is_CGJ(U, UISC, UDI, UGC, AJT)
                and not is_SYM_MOD(U, UISC, UDI, UGC, AJT)
                and not is_Word_Joiner(U, UISC, UDI, UGC, AJT))

    def is_REORDERING_KILLER(U, UISC, UDI, UGC, AJT):
        return UISC == "Reordering_Killer"

    def is_REPHA(U, UISC, UDI, UGC, AJT):
        return UISC in ["Consonant_Preceding_Repha", "Consonant_Prefixed"]

    def is_SAKOT(U, UISC, UDI, UGC, AJT):
        return U == 0x1A60

    def is_SYM_MOD(U, UISC, UDI, UGC, AJT):
        return UISC == "Symbol_Modifier"

    def is_VOWEL(U, UISC, UDI, UGC, AJT):
        return UISC == "Pure_Killer" or UGC != "Lo" and UISC in ["Vowel", "Vowel_Dependent"]

    def is_VOWEL_MOD(U, UISC, UDI, UGC, AJT):
        return (UISC in ["Tone_Mark", "Cantillation_Mark", "Register_Shifter", "Visarga"] or
                UGC != "Lo" and UISC == "Bindu")

    def is_Word_Joiner(U, UISC, UDI, UGC, AJT):
        return (UDI and U not in [0x115F, 0x1160, 0x3164, 0xFFA0, 0x1BCA0, 0x1BCA1, 0x1BCA2, 0x1BCA3]
                and UISC == "Other"
                and not is_CGJ(U, UISC, UDI, UGC, AJT)) or UGC == "Cn"

    use_mapping = {
        "B": is_BASE, "N": is_BASE_NUM, "GB": is_BASE_OTHER, "CGJ": is_CGJ, "F": is_CONS_FINAL,
        "FM": is_CONS_FINAL_MOD, "M": is_CONS_MED, "CM": is_CONS_MOD, "SUB": is_CONS_SUB,
        "CS": is_CONS_WITH_STACKER, "H": is_HALANT, "HVM": is_HALANT_OR_VOWEL_MODIFIER, "HN": is_HALANT_NUM,
        "IS": is_INVISIBLE_STACKER, "G": is_HIEROGLYPH, "HM": is_HIEROGLYPH_MOD, "HR": is_HIEROGLYPH_MIRROR,
        "J": is_HIEROGLYPH_JOINER, "SB": is_HIEROGLYPH_SEGMENT_BEGIN, "SE": is_HIEROGLYPH_SEGMENT_END,
        "ZWNJ": is_ZWNJ, "O": is_OTHER, "RK": is_REORDERING_KILLER, "R": is_REPHA, "Sk": is_SAKOT,
        "SM": is_SYM_MOD, "V": is_VOWEL, "VM": is_VOWEL_MOD, "WJ": is_Word_Joiner,
    }
    use_positions = {
        "F": {"Abv": ["Top"], "Blw": ["Bottom"], "Pst": ["Right"]},
        "M": {"Abv": ["Top"], "Blw": ["Bottom", "Bottom_And_Left", "Bottom_And_Right"], "Pst": ["Right"],
              "Pre": ["Left", "Top_And_Bottom_And_Left"]},
        "CM": {"Abv": ["Top"], "Blw": ["Bottom", "Overstruck"]},
        "V": {"Abv": ["Top", "Top_And_Bottom", "Top_And_Bottom_And_Right", "Top_And_Right"],
              "Blw": ["Bottom", "Overstruck", "Bottom_And_Right"], "Pst": ["Right"],
              "Pre": ["Left", "Top_And_Left", "Top_And_Left_And_Right", "Left_And_Right"]},
        "VM": {"Abv": ["Top"], "Blw": ["Bottom", "Overstruck"], "Pst": ["Right"], "Pre": ["Left"]},
        "SM": {"Abv": ["Top"], "Blw": ["Bottom"]},
        "H": None, "HM": None, "HR": None, "HVM": None, "IS": None, "B": None,
        "FM": {"Abv": ["Top"], "Blw": ["Bottom"], "Pst": ["Not_Applicable"]},
        "R": None, "RK": None, "SUB": None,
    }

    out = {}
    items = use_mapping.items()
    for U, (UISC, UIPC, AJT, UDI, UGC, UBlock, _) in combined.items():
        if 0x1CE2 <= U <= 0x1CE8:
            UISC = "Cantillation_Mark"
        if 0x0F18 <= U <= 0x0F19 or 0x0F3E <= U <= 0x0F3F:
            UISC = "Vowel_Dependent"
        if U == 0x1CED:
            UISC = "Tone_Mark"

        values = [k for k, v in items if v(U, UISC, UDI, UGC, AJT)]
        if len(values) != 1:
            raise GenerateError(f"USE: U+{U:04X} has categories {values}")
        USE = values[0]

        if U in [0x11302, 0x11303, 0x114C1]:
            UIPC = "Top"
        if U == 0x113CF:
            UIPC = "Bottom"

        if not (UIPC in ["Not_Applicable", "Visual_Order_Left"] or U in {0x0F7F, 0x11A3A} or USE in use_positions):
            raise GenerateError(f"USE: U+{U:04X} has position {UIPC} for {USE}")

        pos_mapping = use_positions.get(USE, None)
        if pos_mapping:
            values = [k for k, v in pos_mapping.items() if v and UIPC in v]
            if len(values) != 1:
                raise GenerateError(f"USE: U+{U:04X} has positions {values}")
            USE = USE + values[0]
        out[U] = USE
    return out


INDIC_ALLOWED_SINGLES = [0x00A0, 0x25CC]
INDIC_ALLOWED_BLOCKS = [
    "Basic Latin", "Latin-1 Supplement", "Devanagari", "Bengali", "Gurmukhi", "Gujarati", "Oriya", "Tamil", "Telugu",
    "Kannada", "Malayalam", "Myanmar", "Khmer", "Vedic Extensions", "General Punctuation",
    "Superscripts and Subscripts", "Devanagari Extended", "Myanmar Extended-B", "Myanmar Extended-A",
    "Myanmar Extended-C",
]
INDIC_CATEGORY_MAP = {
    "Other": "X", "Avagraha": "Symbol", "Bindu": "SM", "Brahmi_Joining_Number": "PLACEHOLDER",
    "Cantillation_Mark": "A", "Consonant": "C", "Consonant_Dead": "C", "Consonant_Final": "CM",
    "Consonant_Head_Letter": "C", "Consonant_Initial_Postfixed": "C", "Consonant_Killer": "M",
    "Consonant_Medial": "CM", "Consonant_Placeholder": "PLACEHOLDER", "Consonant_Preceding_Repha": "Repha",
    "Consonant_Prefixed": "X", "Consonant_Subjoined": "CM", "Consonant_Succeeding_Repha": "CM",
    "Consonant_With_Stacker": "CS", "Gemination_Mark": "SM", "Invisible_Stacker": "H", "Joiner": "ZWJ",
    "Modifying_Letter": "X", "Non_Joiner": "ZWNJ", "Nukta": "N", "Number": "PLACEHOLDER",
    "Number_Joiner": "PLACEHOLDER", "Pure_Killer": "M", "Register_Shifter": "RS", "Syllable_Modifier": "SM",
    "Tone_Letter": "X", "Tone_Mark": "N", "Virama": "H", "Visarga": "SM", "Vowel": "V", "Vowel_Dependent": "M",
    "Vowel_Independent": "V",
}
INDIC_POSITION_MAP = {
    "Not_Applicable": "END", "Left": "PRE_C", "Top": "ABOVE_C", "Bottom": "BELOW_C", "Right": "POST_C",
    "Bottom_And_Right": "POST_C", "Left_And_Right": "POST_C", "Top_And_Bottom": "BELOW_C",
    "Top_And_Bottom_And_Left": "BELOW_C", "Top_And_Bottom_And_Right": "POST_C", "Top_And_Left": "ABOVE_C",
    "Top_And_Left_And_Right": "POST_C", "Top_And_Right": "POST_C", "Overstruck": "AFTER_MAIN",
    "Visual_order_left": "PRE_M",
}
INDIC_CATEGORY_OVERRIDES = {
    **{u: "VS" for u in range(0xFE00, 0xFE10)},
    0x2015: "PLACEHOLDER", 0x2022: "PLACEHOLDER", 0x25FB: "PLACEHOLDER", 0x25FC: "PLACEHOLDER",
    0x25FD: "PLACEHOLDER", 0x25FE: "PLACEHOLDER",
    0x0930: "Ra", 0x09B0: "Ra", 0x09F0: "Ra", 0x0A30: "Ra", 0x0AB0: "Ra", 0x0B30: "Ra", 0x0BB0: "Ra", 0x0C30: "Ra",
    0x0CB0: "Ra", 0x0D30: "Ra",
    0x0953: "SM", 0x0954: "SM", 0x0A40: "MPst", 0x0A72: "C", 0x0A73: "C", 0x1CF5: "C", 0x1CF6: "C",
    **{u: "A" for u in range(0x1CE2, 0x1CE9)}, 0x1CED: "A",
    **{u: "Symbol" for u in range(0xA8F2, 0xA8F8)},
    0x1CE9: "Symbol", 0x1CEA: "Symbol", 0x1CEB: "Symbol", 0x1CEC: "Symbol", 0x1CEE: "Symbol", 0x1CEF: "Symbol",
    0x1CF0: "Symbol", 0x1CF1: "Symbol",
    0x0A51: "M", 0x11301: "SM", 0x11302: "SM", 0x11303: "SM", 0x1133B: "N", 0x1133C: "N", 0x0AFB: "N", 0x0B55: "N",
    0x09FC: "PLACEHOLDER", 0x0C80: "PLACEHOLDER", 0x0D04: "PLACEHOLDER", 0x25CC: "DOTTEDCIRCLE",
    0x179A: "Ra", 0x17CC: "Robatic", 0x17C9: "Robatic", 0x17CA: "Robatic",
    0x17C6: "Xgroup", 0x17CB: "Xgroup", 0x17CD: "Xgroup", 0x17CE: "Xgroup", 0x17CF: "Xgroup", 0x17D0: "Xgroup",
    0x17D1: "Xgroup", 0x17C7: "Ygroup", 0x17C8: "Ygroup", 0x17DD: "Ygroup", 0x17D3: "Ygroup",
    0x17D9: "PLACEHOLDER",
    0x104E: "C", 0x1004: "Ra", 0x101B: "Ra", 0x105A: "Ra", 0x1032: "A", 0x1036: "A", 0x103A: "As", 0x103E: "MH",
    0x1060: "ML", 0x103C: "MR", 0x103D: "MW", 0x1082: "MW", 0x103B: "MY", 0x105E: "MY", 0x105F: "MY",
    0x1063: "PT", 0x1064: "PT", 0x1069: "PT", 0x106A: "PT", 0x106B: "PT", 0x106C: "PT", 0x106D: "PT",
    0xAA7B: "PT",
    0x1038: "SM", 0x1087: "SM", 0x1088: "SM", 0x1089: "SM", 0x108A: "SM", 0x108B: "SM", 0x108C: "SM",
    0x108D: "SM", 0x108F: "SM", 0x109A: "SM", 0x109B: "SM", 0x109C: "SM", 0x104A: "PLACEHOLDER",
}
INDIC_POSITION_OVERRIDES = {0x0A51: "BELOW_C", 0x0B01: "BEFORE_SUB"}


def indic_categories():
    """gen-indic-table.py: (category, position) of each code point it lists; every other one is (X, END)."""
    sources = (hb_read(ucd_path("IndicSyllabicCategory.txt")), hb_read(ucd_path("IndicPositionalCategory.txt")),
               hb_read(ucd_path("Blocks.txt")))
    defaults = ("Other", "Not_Applicable", "No_Block")
    combined = {}
    for i, d in enumerate(sources):
        for u, v in d.items():
            if i == 2 and u not in combined:
                continue
            if u not in combined:
                combined[u] = list(defaults)
            combined[u][i] = v
    combined = {k: v for k, v in combined.items() if k in INDIC_ALLOWED_SINGLES or v[2] in INDIC_ALLOWED_BLOCKS}

    def matra_pos_left(u, block):
        return "PRE_M"

    def matra_pos_right(u, block):
        if block == "Devanagari": return "AFTER_SUB"  # noqa: E701
        if block == "Bengali": return "AFTER_POST"  # noqa: E701
        if block == "Gurmukhi": return "AFTER_POST"  # noqa: E701
        if block == "Gujarati": return "AFTER_POST"  # noqa: E701
        if block == "Oriya": return "AFTER_POST"  # noqa: E701
        if block == "Tamil": return "AFTER_POST"  # noqa: E701
        if block == "Telugu": return "BEFORE_SUB" if u <= 0x0C42 else "AFTER_SUB"  # noqa: E701
        if block == "Kannada": return "BEFORE_SUB" if u < 0x0CC3 or u > 0x0CD6 else "AFTER_SUB"  # noqa: E701
        if block == "Malayalam": return "AFTER_POST"  # noqa: E701
        return "AFTER_SUB"

    def matra_pos_top(u, block):
        if block == "Devanagari": return "AFTER_SUB"  # noqa: E701
        if block == "Gurmukhi": return "AFTER_POST"  # noqa: E701
        if block == "Gujarati": return "AFTER_SUB"  # noqa: E701
        if block == "Oriya": return "AFTER_MAIN"  # noqa: E701
        if block == "Tamil": return "AFTER_SUB"  # noqa: E701
        if block == "Telugu": return "BEFORE_SUB"  # noqa: E701
        if block == "Kannada": return "BEFORE_SUB"  # noqa: E701
        return "AFTER_SUB"

    def matra_pos_bottom(u, block):
        if block == "Devanagari": return "AFTER_SUB"  # noqa: E701
        if block == "Bengali": return "AFTER_SUB"  # noqa: E701
        if block == "Gurmukhi": return "AFTER_POST"  # noqa: E701
        if block == "Gujarati": return "AFTER_POST"  # noqa: E701
        if block == "Oriya": return "AFTER_SUB"  # noqa: E701
        if block == "Tamil": return "AFTER_POST"  # noqa: E701
        if block == "Telugu": return "BEFORE_SUB"  # noqa: E701
        if block == "Kannada": return "BEFORE_SUB"  # noqa: E701
        if block == "Malayalam": return "AFTER_POST"  # noqa: E701
        return "AFTER_SUB"

    def indic_matra_position(u, pos, block):
        if pos == "PRE_C": return matra_pos_left(u, block)  # noqa: E701
        if pos == "POST_C": return matra_pos_right(u, block)  # noqa: E701
        if pos == "ABOVE_C": return matra_pos_top(u, block)  # noqa: E701
        if pos == "BELOW_C": return matra_pos_bottom(u, block)  # noqa: E701
        raise GenerateError(f"Indic: U+{u:04X} has matra position {pos}")

    def position_to_category(pos):
        return {"PRE_C": "VPre", "ABOVE_C": "VAbv", "BELOW_C": "VBlw", "POST_C": "VPst"}[pos]

    defaults = (INDIC_CATEGORY_MAP[defaults[0]], INDIC_POSITION_MAP[defaults[1]], defaults[2])

    indic_data = {}
    for k, (cat, pos, block) in combined.items():
        cat = INDIC_CATEGORY_MAP[cat]
        if cat == "SM" and pos == "Not_Applicable":
            cat = "SMPst"
        pos = INDIC_POSITION_MAP[pos]
        indic_data[k] = (cat, pos, block)

    for k, new_cat in INDIC_CATEGORY_OVERRIDES.items():
        (cat, pos, _) = indic_data.get(k, defaults)
        indic_data[k] = (new_cat, pos, sources[2][k])

    positioned_categories = ("CM", "SM", "RS", "H", "M", "MPst")
    for k, (cat, pos, block) in indic_data.items():
        if cat not in positioned_categories:
            pos = "END"
            indic_data[k] = (cat, pos, block)

    consonant_categories = ("C", "CS", "Ra", "CM", "V", "PLACEHOLDER", "DOTTEDCIRCLE")
    matra_categories = ("M", "MPst")
    smvd_categories = ("SM", "SMPst", "VD", "A", "Symbol")
    for k, (cat, pos, block) in indic_data.items():
        if cat in consonant_categories:
            pos = "BASE_C"
        elif cat in matra_categories:
            if block.startswith("Khmer") or block.startswith("Myanmar"):
                cat = position_to_category(pos)
            else:
                pos = indic_matra_position(k, pos, block)
        elif cat in smvd_categories:
            pos = "SMVD"
        indic_data[k] = (cat, pos, block)

    for k, new_pos in INDIC_POSITION_OVERRIDES.items():
        (cat, pos, _) = indic_data.get(k, defaults)
        indic_data[k] = (cat, new_pos, sources[2][k])

    return {u: (cat, pos) for u, (cat, pos, _) in indic_data.items()}


class ConstraintSet:
    """gen-vowel-constraints.py's set of prohibited sequences: a sequence that another one starts replaces it."""

    def __init__(self, constraint):
        self._c = constraint

    def add(self, constraint):
        if not constraint:
            return
        first = constraint[0]
        rest = constraint[1:]
        if isinstance(self._c, list):
            if constraint == self._c[:len(constraint)]:
                self._c = constraint
            elif self._c != constraint[:len(self._c)]:
                self._c = {self._c[0]: ConstraintSet(self._c[1:])}
        if isinstance(self._c, dict):
            if first in self._c:
                self._c[first].add(rest)
            else:
                self._c[first] = ConstraintSet(rest)

    def sequences(self, prefix=()):
        if isinstance(self._c, list):
            yield prefix + tuple(self._c)
            return
        for first, rest in sorted(self._c.items()):
            yield from rest.sequences(prefix + (first,))


def vowel_constraints():
    """gen-vowel-constraints.py: per script, in the order scripts first appear in Scripts.txt, its sequences."""
    scripts, script_order = {}, {}
    for fields in data_lines(ucd_path("Scripts.txt")):
        start, end = code_range(fields[0])
        for u in range(start, end + 1):
            scripts[u] = fields[1]
        script_order.setdefault(fields[1], start)
    constraints = {}
    with open(ms_use_path("IndicShapingInvalidCluster.txt"), encoding="utf-8") as f:
        while True:
            line = f.readline()
            if not line:
                raise GenerateError("IndicShapingInvalidCluster.txt has no '#' line ending its header")
            if line.strip() == "#":
                break
        for line in f:
            body = line.split("#", 1)[0]
            constraint = [int(cp, 16) for cp in body.split(";")[0].split()]
            if not constraint:
                continue
            if len(constraint) < 2:
                raise GenerateError(f"prohibited sequence is too short: {constraint}")
            script = scripts[constraint[0]]
            if script in constraints:
                constraints[script].add(constraint)
            else:
                constraints[script] = ConstraintSet(constraint)
    return [(script, list(constraints[script].sequences()))
            for script in sorted(constraints, key=lambda s: script_order[s])]


JOINING_NUMBERS = {"U": 0, "L": 1, "R": 2, "D": 3, "C": 3, "ALAPH": 4, "DALATH_RISH": 5, "T": 7, "X": 8}

ARABIC_LIGATURES = (
    0xF2EE, 0xFC08, 0xFC0E, 0xFC12, 0xFC32, 0xFC3F, 0xFC40, 0xFC41, 0xFC42,
    0xFC44, 0xFC4E, 0xFC5E, 0xFC60, 0xFC61, 0xFC62, 0xFC6A, 0xFC6D, 0xFC6F,
    0xFC70, 0xFC73, 0xFC75, 0xFC86, 0xFC8F, 0xFC91, 0xFC94, 0xFC9C, 0xFC9D,
    0xFC9E, 0xFC9F, 0xFCA1, 0xFCA2, 0xFCA3, 0xFCA4, 0xFCA8, 0xFCAA, 0xFCAC,
    0xFCB0, 0xFCC9, 0xFCCA, 0xFCCB, 0xFCCC, 0xFCCD, 0xFCCE, 0xFCCF, 0xFCD0,
    0xFCD1, 0xFCD2, 0xFCD3, 0xFCD5, 0xFCDA, 0xFCDB, 0xFCDC, 0xFCDD, 0xFD30,
    0xFD88, 0xFEF5, 0xFEF6, 0xFEF7, 0xFEF8, 0xFEF9, 0xFEFA, 0xFEFB, 0xFEFC,
    0xF201, 0xF211, 0xF2EE,
)

ARABIC_PUA_LIGATURES = (
    "F201;PUA ARABIC LIGATURE LELLAH ISOLATED FORM;Lo;0;AL;<isolated> 0644 0644 0647;;;;N;;;;;",
    "F211;PUA ARABIC LIGATURE LAM WITH MEEM WITH JEEM INITIAL FORM;Lo;0;AL;<initial> 0644 0645 062C;;;;N;;;;;",
    "F2EE;PUA ARABIC LIGATURE SHADDA WITH FATHATAN ISOLATED FORM;Lo;0;AL;<isolated> 0020 064B 0651;;;;N;;;;;",
)


def arabic_joining():
    """gen-arabic-table.py's joining table: each code point ArabicShaping.txt lists; every other one is X."""
    values = bytearray([JOINING_NUMBERS["X"]]) * MAX
    for fields in data_lines(ucd_path("ArabicShaping.txt")):
        u = int(fields[0], 16)
        if fields[3] in ("ALAPH", "DALATH RISH"):
            values[u] = JOINING_NUMBERS[fields[3].replace(" ", "_")]
        else:
            values[u] = JOINING_NUMBERS[fields[2]]
    return values


def arabic_shaping():
    """gen-arabic-table.py's shaping table and its three ligature tables, from UnicodeData.txt's presentation forms."""
    shapes, ligatures = {}, {}
    lines = [[f.strip() for f in line.split(";")] for line in ARABIC_PUA_LIGATURES]
    for fields in list(data_lines(ucd_path("UnicodeData.txt"))) + lines:
        if fields[5][0:1] != "<":
            continue
        items = fields[5].split(" ")
        shape, items = items[0][1:-1], tuple(int(x, 16) for x in items[1:])
        c = int(fields[0], 16)
        if shape not in ("initial", "medial", "isolated", "final"):
            continue
        if len(items) != 1:
            # Mark ligatures start with a space and are in visual order: the space goes and the items are reversed.
            if items[0] == 0x0020:
                items = items[:0:-1]
                shape = None
            if c not in ARABIC_LIGATURES:
                continue
            ligatures.setdefault(items, {})[shape] = c
        else:
            shapes.setdefault(items[0], {})[shape] = c

    first, last = min(shapes), max(shapes)
    forms = []
    for u in range(first, last + 1):
        forms.extend(shapes[u].get(shape, 0) if u in shapes else 0
                     for shape in ("initial", "medial", "final", "isolated"))

    ligas_2, ligas_3, ligas_mark_2 = {}, {}, {}
    for key in ligatures:
        for shape in ligatures[key]:
            c = ligatures[key][shape]
            if len(key) == 3:
                if shape == "isolated":
                    liga = (shapes[key[0]]["initial"], shapes[key[1]]["medial"], shapes[key[2]]["final"])
                elif shape == "final":
                    liga = (shapes[key[0]]["medial"], shapes[key[1]]["medial"], shapes[key[2]]["final"])
                elif shape == "initial":
                    liga = (shapes[key[0]]["initial"], shapes[key[1]]["medial"], shapes[key[2]]["medial"])
                else:
                    raise GenerateError(f"unexpected ligature shape {shape}")
                ligas_3.setdefault(liga[0], []).append((liga[1], liga[2], c))
            elif len(key) == 2:
                if shape is None:
                    ligas_mark_2.setdefault(key[0], []).append((key[1], c))
                    continue
                if shape == "isolated":
                    liga = (shapes[key[0]]["initial"], shapes[key[1]]["final"])
                elif shape == "final":
                    liga = (shapes[key[0]]["medial"], shapes[key[1]]["final"])
                elif shape == "initial":
                    liga = (shapes[key[0]]["initial"], shapes[key[1]]["medial"])
                else:
                    raise GenerateError(f"unexpected ligature shape {shape}")
                ligas_2.setdefault(liga[0], []).append((liga[1], c))
            else:
                raise GenerateError(f"unexpected number of ligature components: {key}")

    def flatten(table):
        entries = []
        for head in sorted(table):
            entries.extend((head, len(table[head])))
            for ligature in table[head]:
                entries.extend(ligature)
        return entries

    return {"first": first, "last": last, "forms": forms, "ligatures3": flatten(ligas_3),
            "ligatures": flatten(ligas_2), "mark_ligatures": flatten(ligas_mark_2)}


# ---------------------------------------------------------------------------------------------------------------------
# Building the tables.


def script_aliases():
    """Each script's names: the short one, the long one and any other."""
    return {fields[1]: fields[1:] for fields in data_lines(ucd_path("PropertyValueAliases.txt")) if fields[0] == "sc"}


def string_literal(name, text, indent="    "):
    lines = [f"{indent}internal const string {name} ="]
    pieces = [text[i:i + 100] for i in range(0, len(text), 100)]
    lines += [f'{indent}    {"+ " if i else ""}"{piece}"' for i, piece in enumerate(pieces)]
    return "\n".join(lines) + ";"


def script_tag(code):
    return (ord(code[0]) << 24) | (ord(code[1]) << 16) | (ord(code[2]) << 8) | ord(code[3])


def build():
    pins = load_pins()
    aliases, order = property_aliases()

    gc_names, ccc, mirrored, decompositions = unicode_data()
    gc = bytes(GENERAL_CATEGORIES.index(v) for v in gc_names)

    bidi_names = enumerated(ucd_path("extracted/DerivedBidiClass.txt"), "bc", aliases)
    brackets, bracket_types = {}, bytearray(MAX)
    for fields in data_lines(ucd_path("BidiBrackets.txt")):
        code = int(fields[0], 16)
        brackets[code] = int(fields[1], 16)
        bracket_types[code] = BRACKET_TYPES.index(fields[2])
    mirrors = {int(f[0], 16): int(f[1], 16) for f in data_lines(ucd_path("BidiMirroring.txt"))}
    bidi = bytes(BIDI_CLASSES.index(bidi_names[u]) | (bracket_types[u] << 5) | (mirrored[u] << 7) for u in range(MAX))

    lb_names = enumerated(ucd_path("LineBreak.txt"), "lb", aliases)
    eaw_names = enumerated(ucd_path("EastAsianWidth.txt"), "ea", aliases)
    pictographic = binary_property(ucd_path("emoji/emoji-data.txt"), "Extended_Pictographic")
    line_break = bytes(
        LINE_BREAK_CLASSES.index(lb_names[u]) | ((eaw_names[u] in ("F", "W", "H")) << 6)
        | ((pictographic[u] and gc_names[u] == "Cn") << 7)
        for u in range(MAX))

    vo_names = enumerated(ucd_path("VerticalOrientation.txt"), "vo", aliases)
    vertical = bytes(VERTICAL_ORIENTATIONS.index(v) for v in vo_names)

    gcb_names = enumerated(ucd_path("auxiliary/GraphemeBreakProperty.txt"), None, aliases, default="Other")
    incb_names = enumerated(ucd_path("DerivedCoreProperties.txt"), None, aliases, field=2, select="InCB")
    grapheme = bytes(
        GRAPHEME_BREAKS.index(gcb_names[u]) | (CONJUNCT_BREAKS.index(incb_names[u]) << 4) | (pictographic[u] << 6)
        for u in range(MAX))

    script_values = [short for short, _ in order["sc"]]
    script_names = {short: long for short, long in order["sc"]}
    script_palette = ["Zzzz"] + [s for s in script_values if s != "Zzzz"]
    script_index = {s: i for i, s in enumerate(script_palette)}
    sc = enumerated(ucd_path("Scripts.txt"), "sc", aliases)
    script = bytes(script_index[sc[u]] for u in range(MAX))
    extension_sets, extension = [()], bytearray(MAX)
    set_index = {(): 0}
    for fields in data_lines(ucd_path("ScriptExtensions.txt")):
        start, end = code_range(fields[0])
        members = tuple(script_index[aliases["sc"][s]] for s in fields[1].split())
        if members not in set_index:
            set_index[members] = len(extension_sets)
            extension_sets.append(members)
        extension[start:end + 1] = bytes([set_index[members]]) * (end - start + 1)

    exclusions = set()
    for fields in data_lines(ucd_path("CompositionExclusions.txt")):
        start, end = code_range(fields[0])
        exclusions.update(range(start, end + 1))
    canonical = {u: d for u, d in decompositions.items() if not 0xAC00 <= u < 0xAC00 + 11172}
    if any(len(d) not in (1, 2) for d in canonical.values()):
        raise GenerateError("a canonical decomposition is longer than two code points")
    # Full_Composition_Exclusion: the excluded characters, the singletons, and the non-starter decompositions.
    full_exclusion = exclusions | {u for u, d in canonical.items() if len(d) == 1 or ccc[u] != 0 or ccc[d[0]] != 0}
    decomposed = sorted(canonical)
    composable = sorted((canonical[u], i) for i, u in enumerate(decomposed)
                        if len(canonical[u]) == 2 and u not in full_exclusion and ccc[u] == 0)

    use = use_categories()
    use_table = bytearray(MAX)
    for u, name in use.items():
        use_table[u] = USE_NUMBERS[name]

    indic = indic_categories()
    default_indic = INDIC_CATEGORY_NUMBERS["X"] | (INDIC_POSITION_NUMBERS["END"] << 8)
    indic_values = {u: INDIC_CATEGORY_NUMBERS[c] | (INDIC_POSITION_NUMBERS[p] << 8) for u, (c, p) in indic.items()}
    indic_palette = [default_indic] + sorted(set(indic_values.values()) - {default_indic})
    indic_index = {v: i for i, v in enumerate(indic_palette)}
    indic_table = bytearray(MAX)
    for u, v in indic_values.items():
        indic_table[u] = indic_index[v]

    vowels = [(script_tag(aliases["sc"][name]), sequences) for name, sequences in vowel_constraints()]

    tries = {
        "GeneralCategoryTable": (Trie(gc, GENERAL_CATEGORIES.index("Cn")),
                                 "General_Category per code point, in the order of GeneralCategory."),
        "CombiningClassTable": (Trie(ccc, 0), "Canonical_Combining_Class per code point."),
        "BidiTable": (Trie(bidi, BIDI_CLASSES.index("L")),
                      "Bidi_Class (bits 0-4), Bidi_Paired_Bracket_Type (bits 5-6) and Bidi_Mirrored (bit 7)."),
        "LineBreakTable": (Trie(line_break, LINE_BREAK_CLASSES.index("XX")),
                           "Line_Break (bits 0-5), East_Asian_Width F, W or H (bit 6), and Extended_Pictographic "
                           "with General_Category Cn (bit 7)."),
        "GraphemeTable": (Trie(grapheme, 0),
                          "Grapheme_Cluster_Break (bits 0-3), Indic_Conjunct_Break (bits 4-5) and "
                          "Extended_Pictographic (bit 6)."),
        "VerticalOrientationTable": (Trie(vertical, 0),
                                     "Vertical_Orientation per code point: R 0, Tr 1, U 2, Tu 3."),
        "ScriptTable": (Trie(script, 0), "Script per code point, as an index into ScriptTags."),
        "ScriptExtensionTable": (Trie(extension, 0),
                                 "Script_Extensions per code point, as an index into its sets; 0 when it is the "
                                 "code point's Script alone."),
        "UseCategoryTable": (Trie(use_table, USE_NUMBERS["O"]),
                             "HarfBuzz's USE category per code point, by the numbers of hb-ot-shaper-use-machine.rl."),
        "IndicCategoryTable": (Trie(indic_table, 0), "HarfBuzz's Indic categories per code point, as an index into "
                                                     "IndicCategories.Values."),
        "ArabicJoiningTable": (Trie(arabic_joining(), JOINING_NUMBERS["X"]),
                               "HarfBuzz's Arabic joining type per code point: U 0, L 1, R 2, D and C 3, the ALAPH "
                               "group 4, the DALATH RISH group 5, T 7, and 8 for a code point ArabicShaping.txt does "
                               "not list."),
    }
    return {
        "pins": pins, "tries": tries, "script_palette": script_palette, "script_names": script_names,
        "extension_sets": extension_sets, "decomposed": decomposed, "canonical": canonical, "composable": composable,
        "mirrors": mirrors, "brackets": brackets, "indic_palette": indic_palette, "vowels": vowels,
        "arabic": arabic_shaping(), "script_aliases": script_aliases(),
        "binary": [(name, alias, packed_ranges(binary_property(ucd_path(path), name)))
                   for name, alias, path in BINARY_PROPERTIES],
    }


# ---------------------------------------------------------------------------------------------------------------------
# C# output.

PORTED = {"UseCategoryTable": "gen-use-table.py", "IndicCategoryTable": "gen-indic-table.py",
          "IndicCategories": "gen-indic-table.py", "VowelConstraintTable": "gen-vowel-constraints.py",
          "ArabicJoiningTable": "gen-arabic-table.py", "ArabicShapingData": "gen-arabic-table.py"}


def file_header(name, unicode):
    lines = []
    if name in PORTED:
        lines.append(f"// Origin: {HARFBUZZ_SOURCE}{PORTED[name]}\n"
                     "// Version: HarfBuzz 11.4.5, ported to C#.\n"
                     "// Licence: Old MIT (THIRD-PARTY-NOTICES.md).\n" + ATTESTATION)
    lines.append(HEADER.format(unicode=unicode))
    return "".join(lines)


def csharp_file(name, unicode, body):
    return (file_header(name, unicode) + "\nnamespace Darkraise.Text.Unicode.Data;\n\n" + body.rstrip("\n") + "\n")


def outputs(model):
    unicode = model["pins"]["unicode"]
    files = {}
    for name, (trie, summary) in model["tries"].items():
        files[f"{DATA_DIR}/{name}.g.cs"] = csharp_file(name, unicode, trie_class(name, summary, trie))

    palette = model["script_palette"]
    extension_offsets, extension_members = [0], []
    for members in model["extension_sets"]:
        extension_members.extend(members)
        extension_offsets.append(len(extension_members))
    files[f"{DATA_DIR}/ScriptData.g.cs"] = csharp_file("ScriptData", unicode, "\n".join([
        "// The scripts ScriptTable and the extension sets index, as UnicodeScript values (ISO 15924 tags); then each",
        "// Script_Extensions set of ScriptExtensionTable as the indices into ScriptTags of its scripts. Names has the",
        "// names of each script in the order of ScriptTags, the short one first, commas between those of one script.",
        "internal static class ScriptData",
        "{",
        "    internal static int Bytes =>",
        "        ScriptTags.Length * sizeof(uint)",
        "        + ExtensionOffsets.Length * sizeof(ushort)",
        "        + ExtensionScripts.Length",
        "        + Names.Length * sizeof(char);",
        "",
        span_literal("ScriptTags", "uint", [script_tag(s) for s in palette], visibility="internal"),
        "",
        span_literal("ExtensionOffsets", "ushort", extension_offsets, visibility="internal"),
        "",
        span_literal("ExtensionScripts", "byte", extension_members, visibility="internal"),
        "",
        string_literal("Names", " ".join(",".join(model["script_aliases"][s]) for s in palette)),
        "}",
    ]))

    binary_offsets, binary_ranges = [0], bytearray()
    for _, _, packed in model["binary"]:
        binary_ranges += packed
        binary_offsets.append(len(binary_ranges))
    files[f"{DATA_DIR}/BinaryPropertyData.g.cs"] = csharp_file("BinaryPropertyData", unicode, "\n".join([
        "// The binary properties a regular expression can name and no other table gives: the names of each, commas",
        "// between those of one, where its ranges start in Ranges, and the ranges, each as the gap since the last one's",
        "// end and its length less one, in LEB128.",
        "internal static class BinaryPropertyData",
        "{",
        "    internal static int Bytes => Names.Length * sizeof(char) + Offsets.Length * sizeof(ushort) + Ranges.Length;",
        "",
        string_literal("Names", " ".join(name if name == alias else f"{name},{alias}" for name, alias, _ in model["binary"])),
        "",
        span_literal("Offsets", "ushort", binary_offsets, visibility="internal"),
        "",
        span_literal("Ranges", "byte", binary_ranges, visibility="internal"),
        "}",
    ]))

    decomposed, canonical = model["decomposed"], model["canonical"]
    pairs = []
    for u in decomposed:
        d = canonical[u]
        pairs.extend((d[0], d[1] if len(d) == 2 else 0))
    files[f"{DATA_DIR}/DecompositionData.g.cs"] = csharp_file("DecompositionData", unicode, "\n".join([
        "// Every canonical decomposition but the Hangul syllables', one step deep: the decomposed code points in",
        "// ascending order, and per code point the first and second code points it decomposes to (0 for a singleton).",
        "// Compositions lists, in ascending order of the pair, the indices of the two-code-point decompositions a",
        "// composition gives back: the code point is a starter and not Full_Composition_Exclusion.",
        "internal static class DecompositionData",
        "{",
        "    internal static int Bytes =>",
        "        CodePoints.Length * sizeof(int) + Pairs.Length * sizeof(int) + Compositions.Length * sizeof(ushort);",
        "",
        span_literal("CodePoints", "int", decomposed, visibility="internal"),
        "",
        span_literal("Pairs", "int", pairs, visibility="internal"),
        "",
        span_literal("Compositions", "ushort", [i for _, i in model["composable"]], visibility="internal"),
        "}",
    ]))

    mirrors, brackets = model["mirrors"], model["brackets"]
    files[f"{DATA_DIR}/BidiData.g.cs"] = csharp_file("BidiData", unicode, "\n".join([
        "// Bidi_Mirroring_Glyph (BidiMirroring.txt) and Bidi_Paired_Bracket (BidiBrackets.txt): each code point in",
        "// ascending order, and the code point it maps to.",
        "internal static class BidiData",
        "{",
        "    internal static int Bytes =>",
        "        (MirrorCodePoints.Length + MirrorTargets.Length + BracketCodePoints.Length + BracketPairs.Length)",
        "        * sizeof(int);",
        "",
        span_literal("MirrorCodePoints", "int", sorted(mirrors), visibility="internal"),
        "",
        span_literal("MirrorTargets", "int", [mirrors[u] for u in sorted(mirrors)], visibility="internal"),
        "",
        span_literal("BracketCodePoints", "int", sorted(brackets), visibility="internal"),
        "",
        span_literal("BracketPairs", "int", [brackets[u] for u in sorted(brackets)], visibility="internal"),
        "}",
    ]))

    files[f"{DATA_DIR}/IndicCategories.g.cs"] = csharp_file("IndicCategories", unicode, "\n".join([
        "// The values of IndicCategoryTable: hb_indic_get_categories's category in the low byte (the numbers of the",
        "// Indic, Khmer and Myanmar machines) and its ot_position_t in the high byte; index 0 is (X, POS_END).",
        "internal static class IndicCategories",
        "{",
        "    internal static int Bytes => Values.Length * sizeof(ushort);",
        "",
        span_literal("Values", "ushort", model["indic_palette"], visibility="internal"),
        "}",
    ]))

    entries = []
    for tag, sequences in model["vowels"]:
        entries.extend((tag, len(sequences)))
        for sequence in sequences:
            entries.append(len(sequence))
            entries.extend(sequence)
    files[f"{DATA_DIR}/VowelConstraintTable.g.cs"] = csharp_file("VowelConstraintTable", unicode, "\n".join([
        "// IndicShapingInvalidCluster.txt's prohibited sequences per script, where a sequence another one starts",
        "// stands for both: a UnicodeScript value, its count of sequences, then each sequence's length and code",
        "// points. HarfBuzz inserts a dotted circle before the last code point of a sequence the text holds.",
        "internal static class VowelConstraintTable",
        "{",
        "    internal static int Bytes => Entries.Length * sizeof(int);",
        "",
        span_literal("Entries", "int", entries, visibility="internal"),
        "}",
    ]))

    arabic = model["arabic"]
    files[f"{DATA_DIR}/ArabicShapingData.g.cs"] = csharp_file("ArabicShapingData", unicode, "\n".join([
        "// The Arabic Presentation Forms of UnicodeData.txt, for shaping a font that has them and no GSUB: per code",
        "// point from First to Last, its initial, medial, final and isolated forms (0 for none); then the ligatures",
        "// HarfBuzz synthesizes, each list as a first component, its count of ligatures, and per ligature the other",
        "// components and the ligature: Ligatures3 of three letters, Ligatures of two, MarkLigatures of two marks.",
        "internal static class ArabicShapingData",
        "{",
        f"    internal const int First = 0x{arabic['first']:04X};",
        "",
        f"    internal const int Last = 0x{arabic['last']:04X};",
        "",
        "    internal static int Bytes =>",
        "        (Forms.Length + Ligatures3.Length + Ligatures.Length + MarkLigatures.Length) * sizeof(ushort);",
        "",
        span_literal("Forms", "ushort", arabic["forms"], visibility="internal"),
        "",
        span_literal("Ligatures3", "ushort", arabic["ligatures3"], visibility="internal"),
        "",
        span_literal("Ligatures", "ushort", arabic["ligatures"], visibility="internal"),
        "",
        span_literal("MarkLigatures", "ushort", arabic["mark_ligatures"], visibility="internal"),
        "}",
    ]))

    files[SCRIPT_FILE] = script_enum(model, unicode)
    files[SAMPLES_FILE] = samples(model, unicode)
    return files


def script_enum(model, unicode):
    names = model["script_names"]
    lines = [
        HEADER.format(unicode=unicode),
        "namespace Darkraise.Text.Unicode;",
        "",
        "/// <summary>",
        f"/// The scripts of the Unicode {unicode} Script property (UAX #24). Each value is the script's ISO 15924 code",
        "/// as four ASCII bytes, the first in the highest byte, as OpenType and HarfBuzz write script tags.",
        "/// </summary>",
        "public enum UnicodeScript",
        "{",
        "    /// <summary>No script; the default value, which no character has.</summary>",
        "    None = 0,",
    ]
    for code in sorted(model["script_palette"], key=lambda c: names[c]):
        long = names[code]
        member = long.replace("_", "")
        lines += ["", f"    /// <summary>{long.replace('_', ' ')} (<c>{code}</c>).</summary>",
                  f"    {member} = 0x{script_tag(code):08X},"]
    lines.append("}")
    return "\n".join(lines) + "\n"


SAMPLE_POINTS = (
    0x0000, 0x0009, 0x000A, 0x000D, 0x0020, 0x0028, 0x0029, 0x0030, 0x0041, 0x005B, 0x00A0, 0x00AD, 0x00E9, 0x0301,
    0x0344, 0x0374, 0x05D0, 0x0627, 0x0644, 0x064B, 0x0660, 0x06F0, 0x0700, 0x0710, 0x0915, 0x0930, 0x093C, 0x093F,
    0x094D, 0x0985, 0x09CB, 0x0B48, 0x0D4A, 0x0E01, 0x0F73, 0x1000, 0x103A, 0x1100, 0x1160, 0x11A8, 0x1780, 0x17D2,
    0x1A60, 0x1B05, 0x1CED, 0x200B, 0x200C, 0x200D, 0x2028, 0x2029, 0x202E, 0x2066, 0x2069, 0x20AC, 0x2329, 0x232A,
    0x25CC, 0x3008, 0x3042, 0x3400, 0x4E00, 0xA960, 0xAC00, 0xAC01, 0xD7A3, 0xD800, 0xDFFF, 0xE000, 0xFB1D, 0xFE0F,
    0xFEFF, 0xFF08, 0xFFFD, 0x10000, 0x10900, 0x11301, 0x1BCA0, 0x1D15E, 0x1E900, 0x1F1E6, 0x1F3FB, 0x1F600, 0x1FFFD,
    0x20000, 0x2FFFD, 0x30000, 0xE0001, 0xE0100, 0xF0000, 0x10FFFF,
)


def samples(model, unicode):
    points = sorted(set(SAMPLE_POINTS) | set(range(0, MAX, 4111)))
    lines = [
        HEADER.format(unicode=unicode),
        "namespace Darkraise.AotTests.Modules;",
        "",
        "// Each Unicode data table's values at a few hundred code points, as the generator computed them.",
        "internal static class UnicodeSamples",
        "{",
        span_literal("CodePoints", "int", points, visibility="internal"),
    ]
    for name, (trie, _) in model["tries"].items():
        lines += ["", span_literal(name.removesuffix("Table"), "byte", [trie.values[u] for u in points],
                                   visibility="internal")]
    lines.append("}")
    return "\n".join(lines) + "\n"


def write(files, out):
    for relative, text in files.items():
        path = os.path.join(out, relative)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--out", help="write under this directory instead of the repository")
    parser.add_argument("--fetch", action="store_true", help="download missing or changed inputs first")
    args = parser.parse_args(argv)
    try:
        check_inputs(load_pins(), fetch=args.fetch)
        model = build()
    except GenerateError as error:
        print(f"generate.py: {error}", file=sys.stderr)
        return 1
    files = outputs(model)
    write(files, args.out or ROOT)
    total = sum(trie.bytes for trie, _ in model["tries"].values())
    print(f"wrote {len(files)} files; the three-stage tables hold {total} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
