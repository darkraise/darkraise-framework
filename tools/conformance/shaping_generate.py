#!/usr/bin/env python3
"""Writes the shaping corpora of the text shaping plan (D14) or fetches the nightly one's fonts.

shaping_generate.py --unicode --out DIR
shaping_generate.py --out DIR
shaping_generate.py --nightly --out DIR
shaping_generate.py --materialize-nightly DIR

--unicode writes conformance/unicode: BidiTest.txt, BidiCharacterTest.txt, LineBreakTest.txt and
GraphemeBreakTest.txt of Unicode 16.0.0, unchanged under cases/, with the Unicode License v3 and source.json.

Without it, the generator reads HarfBuzz 11.4.5's shaping tests (test/shape/data/{in-house,aots,text-rendering-tests})
from the release archive and writes one case per .tests line. A case whose font has a licence the generator confirms
(the aots and text-rendering-tests licence files, or a known licence in name records 13 and 14) goes into
conformance/shaping with its font under cases/ (and into it too when it names no font file, a system font); every other
case goes into conformance/shaping-nightly, whose fonts --materialize-nightly takes from the same pinned archive. Both
sets are written from one pass, so the two invocations agree. Each case carries, computed with the pinned fontTools in
its own virtual environment: the expectation with glyph names turned into ids, the shaper HarfBuzz would choose (a port
of hb_ot_shaper_categorize), the lookup types its enabled features reach, the tables and fallbacks it uses, and its
group (the latest shaping phase whose work it needs). conformance/shaping/exclusions.json lists each case a portable
API cannot run, with the reason derive_exclusion gives. Network access is needed on the first run.
"""
import argparse
import hashlib
import json
import os
import re
import shlex
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from fonts_generate import cache_root, fetch, make_venv  # noqa: E402
from generate import GenerateError, file_sha256, write_json  # noqa: E402

HARFBUZZ = {
    "name": "HarfBuzz", "version": "11.4.5", "licence": "Old MIT",
    "commit": "22f77d48abc35c1e053d02f1ada0d8f1ce1b8423",
    "url": "https://github.com/harfbuzz/harfbuzz/releases/download/11.4.5/harfbuzz-11.4.5.tar.xz",
    "sha256": "0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa", "size": 18150652,
}
ARCHIVE_ROOT = "harfbuzz-11.4.5"
SETS = ("in-house", "aots", "text-rendering-tests")
UCD = "https://www.unicode.org/Public/16.0.0/ucd/"
# The Unicode corpus's files, kept unchanged.
UNICODE_TESTS = {
    "BidiTest.txt": (UCD + "BidiTest.txt", "93e5eb9d88ca89dcf895f5576486a3363762ad2aa8f2db2fa56fe60cb82b9520"),
    "BidiCharacterTest.txt": (UCD + "BidiCharacterTest.txt",
                              "d04a51a90052dcd71c4e91ee5b3a9d973ee35c12406b5a99875ac8163c8f2804"),
    "LineBreakTest.txt": (UCD + "auxiliary/LineBreakTest.txt",
                          "910759a611a479f37df4f535d2e64d7589be3c5ac5f7491cf1fb4fa4cdb211e9"),
    "GraphemeBreakTest.txt": (UCD + "auxiliary/GraphemeBreakTest.txt",
                              "ee2b9354d270ac061b29f09662cafea06341d77e704b8cc6bd72aaeeda363cb5"),
}
UNICODE_LICENCE = ("https://www.unicode.org/license.txt",
                   "e7a93b009565cfce55919a381437ac4db883e9da2126fa28b91d12732bc53d96")
# The character data the generator reads to guess a case's script and find its marks; not committed here.
UCD_INPUTS = {
    "UnicodeData.txt": (UCD + "UnicodeData.txt", "ff58e5823bd095166564a006e47d111130813dcf8bf234ef79fa51a870edb48f"),
    "Scripts.txt": (UCD + "Scripts.txt", "9e88f0a677df47311106340be8ede2ecdacd9c1c931831218d2be6d5508e0039"),
    "PropertyValueAliases.txt": (UCD + "PropertyValueAliases.txt",
                                 "440fd3e5460b9bfe31da67b6f923992e1989d31fe2ed91e091c4b8f8e2620bf9"),
}
SPDX = "https://raw.githubusercontent.com/spdx/license-list-data/d46e94e2c78ceede1cfc63cfa0396472d2798d4c/text/"
# Licence texts shipped under conformance/shaping/cases/licences/.
LICENCE_TEXTS = {
    "OFL-1.1": ("ofl-1.1.txt", SPDX + "OFL-1.1.txt", "8eea8287e5876b539670cadb82e99f9a7afddec6f6730811be1daf25d2e9bcfd"),
    "CC0-1.0": ("cc0-1.0.txt", SPDX + "CC0-1.0.txt", "a2010f343487d3f7618affe54f789f5487602331c0a8d03f49e9a7c547cf0499"),
    "Apache-2.0": ("apache-2.0.txt", SPDX + "Apache-2.0.txt",
                   "074e6e32c86a4c0ef8b3ed25b721ca23aca83df277cd88106ef7177c354615ff"),
    "MIT (fontTools)": ("fonttools-mit.txt", "https://raw.githubusercontent.com/fonttools/fonttools/4.69.1/LICENSE",
                        "6787208f83f659ccbc2223b2fde952ffa6f7e8aca62f1a8a2bf5bc51bb1b2383"),
}
# The archive's own licence files, copied beside them.
ARCHIVE_LICENCES = {
    "harfbuzz-copying.txt": "COPYING",
    "aots-copying.txt": "test/shape/data/aots/COPYING",
    "text-rendering-tests-copying.txt": "test/shape/data/text-rendering-tests/COPYING",
}
# A known licence in name records 13 and 14 of an in-house font, by a fragment of either record.
KNOWN_LICENCES = (
    ("scripts.sil.org/OFL", "OFL-1.1"), ("licenses/OFL-1.1", "OFL-1.1"), ("Open Font License", "OFL-1.1"),
    ("creativecommons.org/publicdomain/zero/1.0", "CC0-1.0"),
    ("fonttools/blob/master/LICENSE", "MIT (fontTools)"),
    ("apache.org/licenses/LICENSE-2.0", "Apache-2.0"),
)
SET_LICENCES = {"aots": "Apache-2.0", "text-rendering-tests": "Apache-2.0"}

COMMIT_BYTE_BUDGET = 25 * 1000 * 1000
GROUPS = ("basic", "gsub", "gpos", "extended", "arabic", "indic", "use")
# The by-design exclusion reasons (D14) in the order derive_exclusion tries them, then the one that can hide a defect.
REASONS = ("disabled-upstream", "system-font", "dfont", "option-not-offered", "hinted-funcs", "extents", "aat")
DEVIATION = "deviation"
TOLERANCES = {"positions": 0, "scaledPositions": 1}

STAGE2_TIMEOUT_SECONDS = 3600


# ---------------------------------------------------------------------------------------------------------------------
# Stage 1: the system Python.


def fetch_licence_texts():
    return {key: fetch(url, sha) for key, (_, url, sha) in LICENCE_TEXTS.items()}


def harfbuzz_archive():
    return fetch(HARFBUZZ["url"], HARFBUZZ["sha256"])


def unpacked_harfbuzz():
    """The pinned archive's members the generator reads, unpacked once into the conformance cache."""
    archive = harfbuzz_archive()
    root = os.path.join(cache_root(), f"shaping-harfbuzz-{HARFBUZZ['sha256'][:16]}")
    marker = os.path.join(root, ".complete")
    if os.path.isfile(marker):
        return os.path.join(root, ARCHIVE_ROOT)
    shutil.rmtree(root, ignore_errors=True)
    work = tempfile.mkdtemp(dir=cache_root(), prefix=".shaping-harfbuzz-")
    try:
        wanted = [f"{ARCHIVE_ROOT}/test/shape/", f"{ARCHIVE_ROOT}/src/ms-use/", f"{ARCHIVE_ROOT}/COPYING"]
        with tarfile.open(archive) as tar:
            members = [m for m in tar.getmembers() if any(m.name.startswith(w) for w in wanted)]
            for member in members:
                parts = member.name.split("/")
                if os.path.isabs(member.name) or ".." in parts or not (member.isfile() or member.isdir()):
                    raise GenerateError(f"the HarfBuzz archive holds an unsafe member: {member.name}")
            tar.extractall(work, members=members, **({"filter": "data"} if hasattr(tarfile, "data_filter") else {}))
        os.replace(work, root)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    with open(marker, "w", encoding="utf-8") as f:
        f.write(HARFBUZZ["sha256"] + "\n")
    return os.path.join(root, ARCHIVE_ROOT)


def write_unicode(out):
    os.makedirs(os.path.join(out, "cases", "licences"))
    files = []
    for name, (url, sha) in UNICODE_TESTS.items():
        shutil.copyfile(fetch(url, sha), os.path.join(out, "cases", name))
        files.append({"file": f"cases/{name}", "url": url, "sha256": sha})
    shutil.copyfile(fetch(*UNICODE_LICENCE), os.path.join(out, "cases", "licences", "unicode-license-v3.txt"))
    write_json(os.path.join(out, "source.json"), {
        "schemaVersion": 1,
        "unicodeVersion": "16.0.0",
        "licence": "Unicode License v3",
        "licenceText": {"file": "cases/licences/unicode-license-v3.txt", "url": UNICODE_LICENCE[0],
                        "sha256": UNICODE_LICENCE[1]},
        "files": files,
        "generator": "tools/conformance/shaping_generate.py --unicode",
    })


def materialize_nightly(target):
    """Copies each font the nightly cases.json pins from the pinned HarfBuzz archive into target/cases."""
    with open(os.path.join(target, "cases.json"), encoding="utf-8") as f:
        fonts = json.load(f)["fonts"]
    tree = unpacked_harfbuzz()
    for rel, font in sorted(fonts.items()):
        source = os.path.join(tree, *font["member"].split("/")[1:])
        if not os.path.isfile(source) or file_sha256(source) != font["sha256"]:
            raise GenerateError(f"{font['member']}: missing from the archive or not its pinned SHA-256")
        path = os.path.join(target, *rel.split("/"))
        if os.path.isfile(path) and file_sha256(path) == font["sha256"]:
            continue
        os.makedirs(os.path.dirname(path), exist_ok=True)
        shutil.copyfile(source, path + ".partial")
        os.replace(path + ".partial", path)
    print(f"::notice::materialized {len(fonts)} fonts of shaping-nightly into {target}")


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--out")
    parser.add_argument("--unicode", action="store_true")
    parser.add_argument("--nightly", action="store_true")
    parser.add_argument("--materialize-nightly", metavar="DIR")
    parser.add_argument("--stage2", help=argparse.SUPPRESS)
    args = parser.parse_args(argv)
    try:
        if args.materialize_nightly:
            materialize_nightly(args.materialize_nightly)
            return 0
        if args.stage2:
            with open(args.stage2, encoding="utf-8") as f:
                return stage2(args.out, json.load(f))
        if not args.out:
            parser.error("--out is required")
        out = os.path.abspath(args.out)
        if os.path.lexists(out):
            print(f"shaping_generate.py: out exists: {out}", file=sys.stderr)
            return 2
        if args.unicode:
            try:
                write_unicode(out)
            except BaseException:
                shutil.rmtree(out, ignore_errors=True)
                raise
            return 0
        tree = unpacked_harfbuzz()
        job = {
            "tree": tree, "nightly": args.nightly,
            "licences": fetch_licence_texts(),
            "ucd": {name: fetch(url, sha) for name, (url, sha) in UCD_INPUTS.items()},
        }
        python = make_venv()
        os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
        work = tempfile.mkdtemp(dir=os.path.dirname(out), prefix=".shaping-generate-")
        try:
            path = os.path.join(work, "job.json")
            with open(path, "w", encoding="utf-8") as f:
                json.dump(job, f)
            env = dict(os.environ, SOURCE_DATE_EPOCH="0", PYTHONHASHSEED="0")
            result = subprocess.run([python, "-I", os.path.abspath(__file__), "--out", out, "--stage2", path], env=env,
                                    timeout=STAGE2_TIMEOUT_SECONDS)
            if result.returncode != 0:
                shutil.rmtree(out, ignore_errors=True)
                return result.returncode
        finally:
            shutil.rmtree(work, ignore_errors=True)
    except (GenerateError, subprocess.TimeoutExpired, OSError) as error:
        print(f"::error::shaping_generate.py: {error}", file=sys.stderr)
        if args.out and not args.stage2:
            shutil.rmtree(os.path.abspath(args.out), ignore_errors=True)
        return 1
    return 0


# ---------------------------------------------------------------------------------------------------------------------
# The test lines and hb-shape's options (util/shape-options.hh, font-options.hh, text-options.hh, shape-format.hh).

VALUE_OPTIONS = {"--shaper", "--shapers", "--font-funcs", "--face-loader", "--features", "--variations", "--font-size",
                 "--font-ptem", "--face-index", "--direction", "--script", "--language", "--cluster-level",
                 "--unicodes-before", "--unicodes-after", "--not-found-variation-selector-glyph", "--not-found-glyph"}
FLAG_OPTIONS = {"--bot", "--eot", "--preserve-default-ignorables", "--remove-default-ignorables", "--ned",
                "--no-clusters", "--no-glyph-names", "--no-positions", "--no-advances", "--show-flags",
                "--show-extents", "--single-par", "--unsafe-to-concat", "--verify", "--safe-to-insert-tatweel"}


def parse_codepoints(text):
    """hb-shape's --unicodes list: hex numbers, each optionally prefixed U+, separated by commas or spaces."""
    values = []
    for token in re.split(r"[,\s]+", text.strip()):
        if token:
            values.append(int(token[2:] if token[:2].upper() == "U+" else token, 16))
    return values


def parse_options(options):
    """The options of one test line as hb-shape reads them; raises GenerateError on one it does not know."""
    tokens = shlex.split(options)
    parsed = {}
    i = 0
    while i < len(tokens):
        token = tokens[i]
        name, eq, value = token.partition("=")
        if name in VALUE_OPTIONS:
            if not eq:
                i += 1
                if i >= len(tokens):
                    raise GenerateError(f"{name} without a value in {options!r}")
                value = tokens[i]
            parsed[name] = value
        elif name in FLAG_OPTIONS and not eq:
            parsed[name] = True
        else:
            raise GenerateError(f"unknown hb-shape option {token!r} in {options!r}")
        i += 1
    return parsed


def parse_feature(text):
    """hb_feature_from_string: [+-]tag[[start[:end]]][=value]; start and end are code-point indices, end exclusive."""
    m = re.fullmatch(r"\s*([+-]?)([A-Za-z0-9 ]{1,4})(?:\[(\d*)(?:(:)(\d*))?\])?(?:=(\d+|on|off|true|false))?\s*", text)
    if not m:
        raise GenerateError(f"unparsed feature {text!r}")
    sign, tag, start, colon, end, value = m.groups()
    tag = (tag + "    ")[:4]
    if value is None:
        value = 0 if sign == "-" else 1
    elif value in ("on", "true"):
        value = 1
    elif value in ("off", "false"):
        value = 0
    else:
        value = int(value)
    first = int(start) if start else None
    if start is not None and colon is None:
        last = first + 1 if first is not None else None
    else:
        last = int(end) if end else None
    return {"tag": tag, "value": value, "start": first, "end": last}


def parse_variation(text):
    m = re.fullmatch(r"\s*([A-Za-z0-9 ]{1,4})\s*=\s*(-?[0-9.]+)\s*", text)
    if not m:
        raise GenerateError(f"unparsed variation {text!r}")
    return {"tag": (m.group(1) + "    ")[:4], "value": float(m.group(2))}


def direction_of(value):
    """hb_direction_from_string: the first letter decides."""
    first = value[:1].lower()
    return {"l": "ltr", "r": "rtl", "t": "ttb", "b": "btt"}.get(first)


GLYPH = re.compile(r"(?P<g>[^=@+<#]+?)(?:=(?P<cl>\d+))?(?:@(?P<dx>-?\d+),(?P<dy>-?\d+))?"
                   r"(?:\+(?P<ax>-?\d+)(?:,(?P<ay>-?\d+))?)?(?:<(?P<ext>[^>]*)>)?(?:#(?P<fl>[0-9A-Fa-f]+))?")


def parse_expected(text):
    """hb-shape's text serialization: [glyph=cluster@dx,dy+ax,ay<extents>#flags|...]; None for '*'."""
    if text == "*":
        return None
    if not (text.startswith("[") and text.endswith("]")):
        raise GenerateError(f"unparsed expectation {text!r}")
    body = text[1:-1]
    glyphs = []
    for item in body.split("|") if body else []:
        m = GLYPH.fullmatch(item)
        if not m:
            raise GenerateError(f"unparsed glyph {item!r} in {text!r}")
        glyphs.append(m.groupdict())
    return glyphs


def read_tests(tree):
    """Every case line of the three suites as (set, file, line number, shapers directive, fields)."""
    for set_name in SETS:
        directory = os.path.join(tree, "test", "shape", "data", set_name, "tests")
        for file in sorted(os.listdir(directory)):
            if not file.endswith(".tests"):
                continue
            shapers = None
            with open(os.path.join(directory, file), encoding="utf-8") as f:
                for number, line in enumerate(f, 1):
                    line = line.strip()
                    if not line or line.startswith("#"):
                        continue
                    if line.startswith("@"):
                        directive = line.split("#")[0].strip()[1:]
                        name, _, values = directive.partition("=")
                        if name.strip() in ("shaper", "shapers"):
                            shapers = values.strip()
                        continue
                    fields = line.split(";")
                    if len(fields) != 4:
                        raise GenerateError(f"{set_name}/{file}:{number}: not four fields")
                    yield set_name, file, number, shapers, fields


def disabled_upstream(tree):
    """The .tests files HarfBuzz's meson.build lists as disabled, per set."""
    disabled = {}
    for set_name in SETS:
        with open(os.path.join(tree, "test", "shape", "data", set_name, "meson.build"), encoding="utf-8") as f:
            text = f.read()
        found = []
        for m in re.finditer(r"disabled_\w+\s*=\s*\[(.*?)\]", text, re.S):
            found += re.findall(r"'([^']+\.tests)'", m.group(1))
        disabled[set_name] = sorted(set(found))
    return disabled


def options_tokens(options):
    return shlex.split(options)


def option_value(options, name):
    parsed = parse_options(options)
    return parsed.get(name)


def derive_exclusion(row, disabled, tables):
    """The by-design reason a portable API cannot run a case, or None. ShapingExclusionTests derives the same.

    row holds the case's set, file, shapers directive, raw font path and raw options; tables is the set of table tags
    of its face, or None when there is no readable face."""
    if row["file"] in disabled[row["set"]] or (row["shapers"] is not None
                                               and "ot" not in row["shapers"].split(",")):
        return "disabled-upstream"
    if row["fontPath"].startswith("/"):
        return "system-font"
    if row["fontPath"].lower().endswith(".dfont"):
        return "dfont"
    options = parse_options(row["options"])
    if options.get("--shaper") == "fallback" or "--not-found-variation-selector-glyph" in options:
        return "option-not-offered"
    if options.get("--font-funcs") == "ft":
        return "hinted-funcs"
    if options.get("--show-extents"):
        return "extents"
    if tables is not None and applies_aat(tables, options):
        return "aat"
    return None


def applies_aat(tables, options):
    """HarfBuzz 11.4.5 shapes with morx, kerx or trak here (hb-ot-shape.cc: _hb_apply_morx and the planner)."""
    direction = direction_of(options.get("--direction", "")) or "ltr"
    horizontal = direction in ("ltr", "rtl")
    if ("morx" in tables or "mort" in tables) and (horizontal or "GSUB" not in tables):
        return True
    if "kerx" in tables and not ("GSUB" in tables and "GPOS" in tables):
        return True
    return "trak" in tables and "STAT" in tables


# ---------------------------------------------------------------------------------------------------------------------
# Stage 2: runs inside the pinned environment.


def stage2(out, job):
    try:
        Generator(out, job).run()
    except GenerateError as error:
        print(f"::error::shaping_generate.py: {error}", file=sys.stderr)
        return 1
    return 0


class UnicodeData:
    """Script, general category and combining class of each code point, from UCD 16.0.0."""

    def __init__(self, paths):
        self.long_to_short = {}
        with open(paths["PropertyValueAliases.txt"], encoding="utf-8") as f:
            for line in f:
                fields = [x.strip() for x in line.split("#")[0].split(";")]
                if len(fields) >= 3 and fields[0] == "sc":
                    self.long_to_short[fields[2]] = fields[1]
        self.scripts = {}
        with open(paths["Scripts.txt"], encoding="utf-8") as f:
            for line in f:
                fields = [x.strip() for x in line.split("#")[0].split(";")]
                if len(fields) != 2:
                    continue
                first, _, last = fields[0].partition("..")
                code = self.long_to_short[fields[1]]
                for cp in range(int(first, 16), int(last or first, 16) + 1):
                    self.scripts[cp] = code
        self.category = {}
        self.ccc = {}
        with open(paths["UnicodeData.txt"], encoding="utf-8") as f:
            rows = [line.split(";") for line in f]
        for i, row in enumerate(rows):
            cp = int(row[0], 16)
            if row[1].endswith(", Last>"):
                start = int(rows[i - 1][0], 16)
                for c in range(start, cp + 1):
                    self.category[c] = row[2]
                    self.ccc[c] = int(row[3])
            else:
                self.category[cp] = row[2]
                self.ccc[cp] = int(row[3])

    def script(self, cp):
        return self.scripts.get(cp, "Zzzz")


# hb_script_get_horizontal_direction (hb-common.cc).
RTL_SCRIPTS = {"Arab", "Hebr", "Syrc", "Thaa", "Cprt", "Khar", "Phnx", "Nkoo", "Lydi", "Avst", "Armi", "Phli", "Prti",
               "Sarb", "Orkh", "Samr", "Mand", "Merc", "Mero", "Mani", "Mend", "Nbat", "Narb", "Palm", "Phlp", "Hatr",
               "Adlm", "Rohg", "Sogo", "Sogd", "Elym", "Chrs", "Yezi", "Ougr", "Gara"}
# hb_ot_new_tag_from_script (hb-ot-tag.cc).
NEW_TAGS = {"Beng": "bng2", "Deva": "dev2", "Gujr": "gjr2", "Guru": "gur2", "Knda": "knd2", "Mlym": "mlm2",
            "Orya": "ory2", "Taml": "tml2", "Telu": "tel2", "Mymr": "mym2"}
# hb_ot_old_tag_from_script's exceptions.
OLD_TAGS = {"Hira": "kana", "Laoo": "lao ", "Yiii": "yi  ", "Nkoo": "nko ", "Vaii": "vai ", "Zmth": "math"}
INDIC_SCRIPTS = {"Beng", "Deva", "Gujr", "Guru", "Knda", "Mlym", "Orya", "Taml", "Telu"}
# The scripts hb_ot_shaper_categorize sends to the USE when the font has a script-specific GSUB script.
USE_SCRIPTS = {
    "Tibt", "Mong", "Sinh", "Buhd", "Hano", "Tglg", "Tagb", "Limb", "Tale", "Bugi", "Khar", "Sylo", "Tfng", "Bali",
    "Nkoo", "Phag", "Cham", "Kali", "Lepc", "Rjng", "Saur", "Sund", "Egyp", "Java", "Kthi", "Mtei", "Lana", "Tavt",
    "Batk", "Brah", "Mand", "Cakm", "Plrd", "Shrd", "Takr", "Dupl", "Gran", "Khoj", "Sind", "Mahj", "Mani", "Modi",
    "Hmng", "Phlp", "Sidd", "Tirh", "Ahom", "Mult", "Adlm", "Bhks", "Marc", "Newa", "Gonm", "Soyo", "Zanb", "Dogr",
    "Gong", "Rohg", "Maka", "Medf", "Sogo", "Sogd", "Elym", "Nand", "Hmnp", "Wcho", "Chrs", "Diak", "Kits", "Yezi",
    "Cpmn", "Ougr", "Tnsa", "Toto", "Vith", "Kawi", "Nagm", "Gara", "Gukh", "Krai", "Onao", "Sunu", "Todr", "Tutg",
}
SHAPER_GROUP = {"default": None, "arabic": "arabic", "hebrew": "arabic", "indic": "indic", "khmer": "indic",
                "myanmar": "indic", "myanmar-zawgyi": "indic", "use": "use", "thai": "use", "hangul": "use"}
# hb-ot-shape.cc's common, horizontal and vertical features and each shaper's own (its collect_features), all of
# which a run may turn on; a user feature of value 0 over the whole text turns one off.
COMMON_FEATURES = {"abvm", "blwm", "ccmp", "locl", "mark", "mkmk", "rlig", "frac", "numr", "dnom", "rand", "trak",
                   "Harf", "HARF", "Buzz", "BUZZ", "rvrn", "ltra", "ltrm", "rtla", "rtlm", "stch"}
HORIZONTAL_FEATURES = {"calt", "clig", "curs", "dist", "kern", "liga", "rclt"}
VERTICAL_FEATURES = {"vert", "vkrn"}
SHAPER_FEATURES = {
    "default": set(),
    "arabic": {"stch", "ccmp", "locl", "isol", "fina", "fin2", "fin3", "medi", "med2", "init", "rlig", "calt", "mset"},
    "hebrew": set(),
    "indic": {"locl", "ccmp", "nukt", "akhn", "rphf", "rkrf", "pref", "blwf", "abvf", "half", "pstf", "vatu", "cjct",
              "init", "pres", "abvs", "blws", "psts", "haln", "dist", "abvm", "blwm"},
    "khmer": {"locl", "ccmp", "pref", "blwf", "abvf", "pstf", "cfar", "pres", "abvs", "blws", "psts"},
    "myanmar": {"locl", "ccmp", "rphf", "pref", "blwf", "pstf", "pres", "abvs", "blws", "psts"},
    "myanmar-zawgyi": set(),
    "use": {"locl", "ccmp", "nukt", "akhn", "rphf", "pref", "rkrf", "abvf", "blwf", "half", "pstf", "vatu", "cjct",
            "isol", "init", "medi", "fina", "abvs", "blws", "haln", "pres", "psts"},
    "thai": set(),
    "hangul": {"ljmo", "vjmo", "tjmo"},
}
FALLBACK_POSITION = {"default", "arabic", "hebrew"}
VOWEL_CONSTRAINT_SHAPERS = {"indic", "khmer", "myanmar", "use"}
ARABIC_FALLBACK_FEATURES = ("isol", "fina", "medi", "init")
# The characters _hb_ot_shape_fallback_spaces gives a width when the font lacks them (hb-unicode.hh space_fallback).
FALLBACK_SPACES = set(range(0x2000, 0x200B)) | {0x202F, 0x205F, 0x3000}


def categorize(script, direction, gsub_script):
    """hb_ot_shaper_categorize (hb-ot-shaper.hh), with HarfBuzz's shaper names written in lower case."""
    horizontal = direction in ("ltr", "rtl")
    if script in ("Arab", "Syrc"):
        if (gsub_script != "DFLT" or script == "Arab") and horizontal:
            return "arabic"
        return "default"
    if script in ("Thai", "Laoo"):
        return "thai"
    if script == "Hang":
        return "hangul"
    if script == "Hebr":
        return "hebrew"
    if script in INDIC_SCRIPTS:
        if gsub_script in ("DFLT", "latn"):
            return "default"
        if gsub_script is not None and gsub_script.endswith("3"):
            return "use"
        return "indic"
    if script == "Khmr":
        return "khmer"
    if script == "Mymr":
        if gsub_script in ("DFLT", "latn", "mymr"):
            return "default"
        return "myanmar"
    if script == "Qaag":
        return "myanmar-zawgyi"
    if script in USE_SCRIPTS:
        if gsub_script in ("DFLT", "latn"):
            return "default"
        return "use"
    return "default"


def script_tags(script):
    """hb_ot_all_tags_from_script (hb-ot-tag.cc)."""
    tags = []
    if script is None:
        return tags
    new = NEW_TAGS.get(script)
    if new is not None:
        if new != "mym2":
            tags.append(new[:3] + "3")
        tags.append(new)
    old = OLD_TAGS.get(script, script[0].lower() + script[1:])
    tags.append(old)
    return tags


def select_script(table, tags):
    """hb_ot_layout_table_select_script: the script record and the tag chosen, DFLT, dflt and latn tried last."""
    if table is None or table.ScriptList is None:
        return None, None
    records = {r.ScriptTag: r for r in table.ScriptList.ScriptRecord}
    for tag in [*tags, "DFLT", "dflt", "latn"]:
        if tag in records:
            return records[tag], tag
    return None, None


def langsys_features(record, any_language):
    """The feature indices of the default language system, or of every one when the case names a language."""
    if record is None:
        return None, []
    systems = [record.Script.DefaultLangSys] if record.Script.DefaultLangSys is not None else []
    if any_language or not systems:
        systems += [r.LangSys for r in record.Script.LangSysRecord]
    required = None
    indices = []
    for system in systems:
        if system is None:
            continue
        if required is None and system.ReqFeatureIndex != 0xFFFF:
            required = system.ReqFeatureIndex
        indices += list(system.FeatureIndex)
    return required, indices


def lookup_indices(table, required, indices, enabled):
    if table is None or table.FeatureList is None:
        return set()
    found = set()
    records = table.FeatureList.FeatureRecord
    for i in ([required] if required is not None else []) + indices:
        if i < len(records) and (i == required or records[i].FeatureTag in enabled):
            found.update(records[i].Feature.LookupListIndex)
    return found


def nested_lookups(subtable):
    """The lookup indices a contextual subtable's records name."""
    found = set()

    def walk(obj, depth):
        if depth > 8 or obj is None:
            return
        if isinstance(obj, list):
            for item in obj:
                walk(item, depth + 1)
            return
        if hasattr(obj, "LookupListIndex") and hasattr(obj, "SequenceIndex"):
            found.add(obj.LookupListIndex)
            return
        if hasattr(obj, "__dict__"):
            for key, value in vars(obj).items():
                if key.endswith(("Set", "Rule", "Record", "Sets", "Rules", "Records")) or isinstance(value, list):
                    walk(value, depth + 1)

    walk(subtable, 0)
    return found


def reachable_types(table, tag, start):
    """The lookup types (with Extension subtables counted as both 7 or 9 and their inner type) reachable from start."""
    if table is None or table.LookupList is None:
        return set()
    lookups = table.LookupList.Lookup
    extension = 7 if tag == "GSUB" else 9
    seen, pending, types = set(), list(start), set()
    while pending:
        index = pending.pop()
        if index in seen or index >= len(lookups):
            continue
        seen.add(index)
        lookup = lookups[index]
        for subtable in lookup.SubTable:
            kind = lookup.LookupType
            if kind == extension or hasattr(subtable, "ExtSubTable"):
                types.add(f"{tag}-{extension}")
                kind = subtable.ExtensionLookupType
                subtable = subtable.ExtSubTable
            types.add(f"{tag}-{kind}")
            if (tag == "GSUB" and kind in (5, 6)) or (tag == "GPOS" and kind in (7, 8)):
                pending.extend(nested_lookups(subtable))
    return types


def table_or_none(font, tag):
    return font[tag].table if tag in font else None


def raw_glyph_names(font):
    """Glyph names as HarfBuzz prints them: post (formats 1 and 2), else a non-CID CFF charset; None without names."""
    from fontTools.ttLib import standardGlyphOrder
    count = font["maxp"].numGlyphs
    if "post" in font.reader:
        data = font.reader["post"]
        version = struct.unpack(">I", data[:4])[0]
        if version == 0x00010000:
            return standardGlyphOrder.standardGlyphOrder[:count]
        if version == 0x00020000:
            n = struct.unpack(">H", data[32:34])[0]
            indices = struct.unpack(f">{n}H", data[34:34 + 2 * n])
            strings, offset = [], 34 + 2 * n
            while offset < len(data):
                length = data[offset]
                strings.append(data[offset + 1:offset + 1 + length].decode("latin-1"))
                offset += 1 + length
            names = []
            for i in range(count):
                index = indices[i] if i < n else 0
                if index < 258:
                    names.append(standardGlyphOrder.standardGlyphOrder[index])
                else:
                    names.append(strings[index - 258] if index - 258 < len(strings) else "")
            return names
    if "CFF " in font:
        top = font["CFF "].cff.topDictIndex[0]
        if not hasattr(top, "ROS"):
            return list(top.charset)[:count]
    return None


def write_cases(path, header, cases):
    """cases.json with one compact line per case, so the file stays small and a diff names the cases it changes."""
    text = json.dumps(header, indent=2)[:-2]
    lines = [json.dumps(case, separators=(",", ":"), ensure_ascii=False) for case in cases]
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text + ',\n  "cases": [\n    ' + ",\n    ".join(lines) + "\n  ]\n}\n")


def font_tables(font):
    return sorted(t for t in font.reader.keys() if t != "GlyphOrder")


class Generator:
    def __init__(self, out, job):
        self.out = out
        self.job = job
        self.tree = job["tree"]
        self.nightly = job["nightly"]
        self.ucd = UnicodeData(job["ucd"])
        self.fonts = {}
        self.invalid_clusters = self.read_invalid_clusters()

    def read_invalid_clusters(self):
        sequences = []
        with open(os.path.join(self.tree, "src", "ms-use", "IndicShapingInvalidCluster.txt"), encoding="utf-8") as f:
            for line in f:
                body = line.split("#")[0].split(";")[0].strip()
                if body:
                    sequences.append(tuple(int(x, 16) for x in body.split()))
        return sequences

    def run(self):
        import fontTools
        from fonts_generate import PINS
        if fontTools.version != PINS["fonttools"]["version"]:
            raise GenerateError(f"fontTools {fontTools.version} is not the pinned {PINS['fonttools']['version']}")
        disabled = disabled_upstream(self.tree)
        rows = [self.case(*item) for item in read_tests(self.tree)]
        for row in rows:
            facts = self.fonts.get((row["fontFile"], row["faceIndex"]))
            row["exclusion"] = derive_exclusion(row, disabled, set(facts["tables"]) if facts else None)
        commit = [r for r in rows if r["fontFile"] is None or self.font_info(r["fontFile"])["licence"] is not None]
        committed = {r["id"] for r in commit}
        nightly = [r for r in rows if r["id"] not in committed]
        os.makedirs(self.out)
        if self.nightly:
            self.write_set(nightly, "nightly", disabled)
        else:
            self.write_set(commit, "commit", disabled)
            self.write_exclusions(rows)
        self.report(rows, commit, nightly)

    # A font file of the archive: its licence and where the corpus keeps it.
    def font_info(self, rel):
        info = self.fonts.setdefault(("file", rel), {})
        if not info:
            path = os.path.join(self.tree, "test", "shape", "data", *rel.split("/"))
            set_name = rel.split("/")[0]
            info["path"] = path
            info["sha256"] = file_sha256(path)
            info["licence"] = SET_LICENCES.get(set_name) or self.name_licence(path)
            info["corpusPath"] = "cases/" + rel.replace("/fonts/", "/", 1)
        return info

    def name_licence(self, path):
        from fontTools.ttLib import TTFont, TTLibError
        try:
            font = TTFont(path, fontNumber=0, lazy=True)
        except (TTLibError, OSError, struct.error):
            return None
        if "name" not in font:
            return None
        text = " ".join(r.toUnicode() for r in font["name"].names if r.nameID in (13, 14))
        for fragment, licence in KNOWN_LICENCES:
            if fragment in text:
                return licence
        return None

    def open_face(self, rel, face_index):
        from fontTools.ttLib import TTFont, TTLibError
        key = (rel, face_index)
        if key not in self.fonts:
            path = self.font_info(rel)["path"]
            try:
                font = TTFont(path, fontNumber=face_index)
                self.fonts[key] = {"font": font, "tables": font_tables(font), "names": raw_glyph_names(font)}
            except (TTLibError, OSError, struct.error, AssertionError):
                self.fonts[key] = None
        return self.fonts[key]

    def case(self, set_name, file, number, shapers, fields):
        font_path, options, unicodes, expected = fields
        stem = file[:-len(".tests")]
        row = {"id": f"{set_name}/{stem}/{number}", "set": set_name, "file": file, "line": number, "shapers": shapers,
               "fontPath": font_path, "options": options, "unicodes": unicodes, "expected": expected}
        parsed = parse_options(options)
        row["fontFile"] = None
        face_index = int(parsed.get("--face-index", "0"))
        row["faceIndex"] = face_index
        if not font_path.startswith(("/", '"/')):
            rel = os.path.normpath(os.path.join(set_name, "tests", font_path)).replace(os.sep, "/")
            if not rel.startswith(f"{set_name}/fonts/"):
                raise GenerateError(f"{row['id']}: font outside its set: {font_path}")
            row["fontFile"] = rel
            self.font_info(rel)
        row["text"] = parse_codepoints(unicodes)
        row["before"] = parse_codepoints(parsed.get("--unicodes-before", ""))
        row["after"] = parse_codepoints(parsed.get("--unicodes-after", ""))
        row["args"] = self.arguments(parsed)
        face = self.open_face(row["fontFile"], face_index) if row["fontFile"] and not row["fontFile"].endswith(
            ".dfont") else None
        row["glyphs"] = self.expectation(row, face)
        row.update(self.analysis(row, face))
        return row

    @staticmethod
    def arguments(parsed):
        args = {}
        if "--direction" in parsed:
            args["direction"] = direction_of(parsed["--direction"])
        if "--script" in parsed:
            args["script"] = parsed["--script"]
        if "--language" in parsed:
            args["language"] = parsed["--language"]
        if "--features" in parsed:
            args["features"] = [parse_feature(f) for f in parsed["--features"].split(",") if f.strip()]
        if "--variations" in parsed:
            args["variations"] = [parse_variation(v) for v in parsed["--variations"].split(",") if v.strip()]
        if "--font-size" in parsed:
            sizes = [float(x) for x in re.split(r"[ ,]+", parsed["--font-size"].strip())]
            args["fontSize"] = sizes if len(sizes) == 2 else [sizes[0], sizes[0]]
        if "--font-ptem" in parsed:
            args["fontPtem"] = float(parsed["--font-ptem"])
        if "--cluster-level" in parsed:
            args["clusterLevel"] = int(parsed["--cluster-level"])
        for option, key in (("--bot", "bot"), ("--eot", "eot"), ("--remove-default-ignorables", "removeDefaultIgnorables"),
                            ("--preserve-default-ignorables", "preserveDefaultIgnorables")):
            if parsed.get(option):
                args[key] = True
        ned = bool(parsed.get("--ned"))
        args["show"] = {
            "names": not parsed.get("--no-glyph-names"),
            "clusters": not (ned or parsed.get("--no-clusters")),
            "positions": not parsed.get("--no-positions"),
            "advances": not (ned or parsed.get("--no-advances")),
            "flags": bool(parsed.get("--show-flags")),
        }
        return args

    def expectation(self, row, face):
        """The expectation in hb-shape's own text form with each glyph name a single glyph of the font bears turned
        into its id; a name two glyphs share stays a name, and gidN (HarfBuzz's form for an unnamed glyph) is N."""
        glyphs = parse_expected(row["expected"])
        if glyphs is None:
            return None
        if not row["args"]["show"]["names"]:
            return row["expected"]
        by_name = {}
        for gid, name in enumerate((face["names"] if face else None) or []):
            if name:
                by_name.setdefault(name, []).append(gid)
        items = []
        for item, g in zip(row["expected"][1:-1].split("|"), glyphs):
            token = g["g"]
            if token in by_name:
                ids = by_name[token]
                token = str(ids[0]) if len(ids) == 1 else token
            elif re.fullmatch(r"gid\d+", token):
                token = token[3:]
            elif face is not None:
                raise GenerateError(f"{row['id']}: glyph name {token!r} is not in the font")
            items.append(token + item[len(g["g"]):])
        return "[" + "|".join(items) + "]"

    def analysis(self, row, face):
        """The shaper and what the case needs, as far as the font's tables tell; None fields for no readable face."""
        args = row["args"]
        text = row["text"]
        script = None
        if "script" in args:
            script = (args["script"][:4] + "    ")[:4].strip()
            script = script[0].upper() + script[1:].lower()
        else:
            for cp in text:
                s = self.ucd.script(cp)
                if s not in ("Zyyy", "Zinh", "Zzzz"):
                    script = s
                    break
        direction = args.get("direction") or ("rtl" if script in RTL_SCRIPTS else "ltr")
        result = {"script": script, "direction": direction, "shaper": None, "gsubScript": None, "lookups": [],
                  "uses": [], "group": None}
        if face is None:
            return result
        font = face["font"]
        tags = script_tags(script)
        gsub, gpos = table_or_none(font, "GSUB"), table_or_none(font, "GPOS")
        gsub_record, gsub_script = select_script(gsub, tags)
        gpos_record, gpos_script = select_script(gpos, tags)
        shaper = categorize(script, direction, gsub_script)
        result["shaper"] = shaper
        result["gsubScript"] = gsub_script
        horizontal = direction in ("ltr", "rtl")
        enabled = COMMON_FEATURES | (HORIZONTAL_FEATURES if horizontal else VERTICAL_FEATURES) | SHAPER_FEATURES[shaper]
        for feature in args.get("features", []):
            if feature["value"]:
                enabled.add(feature["tag"])
            elif feature["start"] is None and feature["end"] is None:
                enabled.discard(feature["tag"])
        any_language = "language" in args
        gsub_required, gsub_indices = langsys_features(gsub_record, any_language)
        gpos_required, gpos_indices = langsys_features(gpos_record, any_language)
        gsub_types = reachable_types(gsub, "GSUB", lookup_indices(gsub, gsub_required, gsub_indices, enabled))
        disable_gpos = shaper == "hebrew" and gpos_script != "hebr"
        apply_gpos = gpos is not None and not disable_gpos and gpos.LookupList is not None and bool(
            gpos.LookupList.Lookup)
        gpos_types = reachable_types(gpos, "GPOS", lookup_indices(gpos, gpos_required, gpos_indices, enabled)) \
            if apply_gpos else set()
        kern_tag = "kern" if horizontal else "vkrn"
        has_gpos_kern = apply_gpos and gpos.FeatureList is not None and any(
            gpos.FeatureList.FeatureRecord[i].FeatureTag == kern_tag for i in gpos_indices
            if i < len(gpos.FeatureList.FeatureRecord))
        uses = set()
        kern_formats = []
        # kern and both fallbacks only move glyphs, so they count where the case asserts positions.
        positions = args["show"]["positions"]
        if positions and "kern" in font and (not has_gpos_kern or not apply_gpos):
            kern = font["kern"]
            subtables = getattr(kern, "kernTables", [])
            if subtables:
                uses.add("kern")
                major = 1 if getattr(kern, "version", 0) == 1.0 else 0
                kern_formats = sorted({f"kern-{major}-{t.format}" for t in subtables})
                uses.update(kern_formats)
        apply_kern = "kern" in uses
        marks = any(self.ucd.ccc.get(cp, 0) != 0 or self.ucd.category.get(cp, "Cn") in ("Mn", "Me") for cp in text)
        if positions and not apply_gpos and shaper in FALLBACK_POSITION and marks:
            uses.add("fallback-positioning")
        cmap = font.getBestCmap() or {}
        if positions and any(cp in FALLBACK_SPACES and cp not in cmap for cp in text):
            uses.add("fallback-spaces")
        if not horizontal:
            uses.add("vertical")
        variable = "fvar" in font and bool(args.get("variations"))
        if variable:
            uses.add("variations")
            if (gsub is not None and getattr(gsub, "FeatureVariations", None) is not None) or (
                    apply_gpos and getattr(gpos, "FeatureVariations", None) is not None):
                uses.add("feature-variations")
            if apply_gpos and gpos_types and "GDEF" in font and getattr(font["GDEF"].table, "VarStore", None):
                uses.add("variation-index")
        if shaper == "arabic" and script == "Arab":
            found = set()
            if gsub is not None and gsub.FeatureList is not None:
                found = {gsub.FeatureList.FeatureRecord[i].FeatureTag for i in gsub_indices
                         if i < len(gsub.FeatureList.FeatureRecord)}
            if not any(tag in found for tag in ARABIC_FALLBACK_FEATURES):
                uses.add("arabic-fallback")
        if shaper in VOWEL_CONSTRAINT_SHAPERS and self.has_invalid_cluster(text):
            uses.add("vowel-constraints")
        lookups = sorted(gsub_types | gpos_types, key=lambda t: (t[:4], int(t[5:])))
        result["lookups"] = lookups
        result["uses"] = sorted(uses)
        group = "basic"
        if gsub_types:
            group = "gsub"
        if gpos_types:
            group = "gpos"
        if uses - {"arabic-fallback", "vowel-constraints"} or apply_kern:
            group = "extended"
        shaper_group = SHAPER_GROUP[shaper]
        if shaper_group is not None:
            group = shaper_group
        result["group"] = group
        return result

    def has_invalid_cluster(self, text):
        for sequence in self.invalid_clusters:
            n = len(sequence)
            for i in range(len(text) - n + 1):
                if tuple(text[i:i + n]) == sequence:
                    return True
        return False

    # ---- writing

    @staticmethod
    def corpus_row(row):
        """A case as cases.json keeps it. Its set, file and line are its id's parts, its font is cases/<set>/<the
        raw path's file name>, and what its expectation shows follows from its options, so none is repeated."""
        out = {"id": row["id"], "fontPath": row["fontPath"]}
        if row["faceIndex"]:
            out["faceIndex"] = row["faceIndex"]
        if row["shapers"] is not None:
            out["shapers"] = row["shapers"]
        out["options"] = row["options"]
        out["text"] = row["text"]
        for key in ("before", "after"):
            if row[key]:
                out[key] = row[key]
        out["expected"] = row["expected"]
        if row["glyphs"] != row["expected"]:
            out["glyphs"] = row["glyphs"]
        args = {k: v for k, v in row["args"].items() if k != "show"}
        if args:
            out["args"] = args
        for key in ("script", "direction", "shaper", "gsubScript", "lookups", "uses", "group"):
            if row[key]:
                out[key] = row[key]
        return out

    def write_set(self, rows, name, disabled):
        cases_dir = os.path.join(self.out, "cases")
        os.makedirs(cases_dir)
        fonts = {}
        for row in rows:
            if row["fontFile"] is None:
                continue
            info = self.font_info(row["fontFile"])
            entry = fonts.setdefault(info["corpusPath"], {
                "sha256": info["sha256"], "licence": info["licence"],
                "member": f"{ARCHIVE_ROOT}/test/shape/data/{row['fontFile']}",
            })
            face = self.fonts.get((row["fontFile"], row["faceIndex"]))
            entry.setdefault("faces", {})[str(row["faceIndex"])] = face["tables"] if face else None
        if name == "commit":
            os.makedirs(os.path.join(cases_dir, "licences"))
            for rel, entry in sorted(fonts.items()):
                target = os.path.join(self.out, *rel.split("/"))
                os.makedirs(os.path.dirname(target), exist_ok=True)
                shutil.copyfile(os.path.join(self.tree, *entry["member"].split("/")[1:]), target)
            for key, path in self.job["licences"].items():
                shutil.copyfile(path, os.path.join(cases_dir, "licences", LICENCE_TEXTS[key][0]))
            for target, member in ARCHIVE_LICENCES.items():
                shutil.copyfile(os.path.join(self.tree, *member.split("/")), os.path.join(cases_dir, "licences", target))
        else:
            os.rmdir(cases_dir)
        counts = {group: sum(1 for r in rows if r["group"] == group and r["exclusion"] is None) for group in GROUPS}
        write_cases(os.path.join(self.out, "cases.json"), {
            "schemaVersion": 1,
            "set": name,
            "harfbuzz": {"version": HARFBUZZ["version"], "commit": HARFBUZZ["commit"]},
            "tolerances": TOLERANCES,
            "groups": list(GROUPS),
            "fonts": dict(sorted(fonts.items())),
        }, [self.corpus_row(r) for r in rows])
        byte_count = sum(os.path.getsize(os.path.join(d, f)) for d, _, files in os.walk(self.out) for f in files)
        source = {
            "schemaVersion": 1,
            "set": name,
            "harfbuzz": HARFBUZZ,
            "fonttools": self.fonttools_pin(),
            "suites": {s: f"{ARCHIVE_ROOT}/test/shape/data/{s}" for s in SETS},
            "disabledUpstream": disabled,
            "ucd": {name_: {"url": url, "sha256": sha} for name_, (url, sha) in UCD_INPUTS.items()},
            "licences": {key: {"file": f"cases/licences/{file}", "url": url, "sha256": sha}
                         for key, (file, url, sha) in LICENCE_TEXTS.items()} if name == "commit" else None,
            "runningCases": counts,
            "generator": "tools/conformance/shaping_generate.py" + (" --nightly" if name == "nightly" else ""),
        }
        if name == "commit":
            source["bytes"] = byte_count
            source["byteBudget"] = COMMIT_BYTE_BUDGET
            if byte_count > COMMIT_BYTE_BUDGET:
                raise GenerateError(f"the commit set holds {byte_count} bytes, over its {COMMIT_BYTE_BUDGET} budget")
        else:
            del source["licences"]
        write_json(os.path.join(self.out, "source.json"), source)

    @staticmethod
    def fonttools_pin():
        from fonts_generate import PINS
        pin = PINS["fonttools"]
        return {"name": pin["name"], "version": pin["version"], "licence": pin["licence"]}

    def write_exclusions(self, rows):
        excluded = [{"id": r["id"], "reason": r["exclusion"]} for r in rows if r["exclusion"] is not None]
        counts = {reason: sum(1 for e in excluded if e["reason"] == reason) for reason in REASONS}
        write_json(os.path.join(self.out, "exclusions.json"), {
            "schemaVersion": 1,
            "reasons": list(REASONS) + [DEVIATION],
            "counts": counts,
            "cases": excluded,
        })

    def report(self, rows, commit, nightly):
        def tally(items):
            return {g: sum(1 for r in items if r["group"] == g and r["exclusion"] is None) for g in GROUPS}
        excluded = [r for r in rows if r["exclusion"] is not None]
        print(f"cases {len(rows)}: commit {len(commit)}, nightly {len(nightly)}, excluded {len(excluded)}")
        for reason in REASONS:
            print(f"  {reason}: {sum(1 for r in excluded if r['exclusion'] == reason)}")
        print(f"running by group, commit: {tally(commit)}")
        print(f"running by group, nightly: {tally(nightly)}")


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
