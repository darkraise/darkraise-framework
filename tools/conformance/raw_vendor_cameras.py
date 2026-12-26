"""Writes the camera table: colour matrices, black and white levels of camera models that do not state them in the file.

    python3 tools/conformance/raw_vendor_cameras.py            write both files
    python3 tools/conformance/raw_vendor_cameras.py --check    exit 1 when a file is not what the pinned sources give

Cameras/CameraTable.Data.cs holds the table of dcraw 9.28 (adobe_coeff). LibRaw/CameraTable.LibRaw.cs holds the rows of
LibRaw's table (src/tables/colordata.cpp) that dcraw lacks or states otherwise, and nothing else; of two rows with the same
name its row counts, and the engine compiles without it. Where one of its rows covers a camera that dcraw has a longer row
for, as "K-3" the K-3 II, it stands under dcraw's name too. dcraw takes the first row whose prefix the camera's name starts with, the engine the
longest: a row an earlier, shorter one hides is dropped, so that both give the same. Rows of makers no reader handles and
rows of four-colour sensors, which the engine refuses, are left out.

A negative black is a fallback, which counts only when the file states none. LibRaw writes it so; dcraw's one case are the
rows of Panasonic's sensors, whose 15 it adds to the file's black."""

import argparse
import hashlib
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import generate  # noqa: E402
import raw_vendor_build  # noqa: E402

RAW = os.path.join(raw_vendor_build.REPO, "src", "Darkraise", "Imaging", "Formats", "Raw")
OPEN = os.path.join(RAW, "Cameras", "CameraTable.Data.cs")
LATER = os.path.join(RAW, "LibRaw", "CameraTable.LibRaw.cs")
# LibRaw's maker index, and the maker's name as VendorTiff.Make gives it.
MAKERS = {"Canon": "Canon", "Epson": "Epson", "Fujifilm": "Fujifilm", "Hasselblad": "Hasselblad", "Kodak": "Kodak",
          "Leaf": "Leaf", "Leica": "Leica", "Minolta": "Minolta", "Nikon": "Nikon", "Olympus": "Olympus",
          "Panasonic": "Panasonic", "Pentax": "Pentax", "PhaseOne": "Phase One", "Ricoh": "Ricoh", "Samsung": "Samsung",
          "Sigma": "Sigma", "Sony": "Sony"}
ATTESTATION = ("// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use\n"
               "// and public NuGet distribution.\n")


# Names whose row stays dcraw's. NikonGains scales the D1's balance as dcraw does, which fits dcraw's matrix alone. LibRaw
# lists the EOS D6000 as Kodak's DCS560C, with the same matrix.
DCRAWS = ("Nikon D1", "Canon EOS D6000")


def integers(text):
    return [int(value, 0) for value in re.findall(r"-?\b(?:0x[0-9a-fA-F]+|\d+)\b", text)]


def rows(table, pattern):
    """(name, black, white, matrix) of each row of a C table, in order, the hidden ones left out."""
    # Some rows have an older matrix in a comment, others are a comment as a whole.
    table = re.sub(r"/\*.*?\*/|//[^\n]*", "", table, flags=re.S)
    found, names = [], []
    for match in re.finditer(pattern, table, re.S):
        name, numbers = match["name"], integers(match["numbers"])
        black, white, matrix = numbers[0], numbers[1], numbers[2:]
        if any(name.lower().startswith(earlier.lower()) for earlier in names):
            continue
        names.append(name)
        if len(matrix) > 9 and any(matrix[9:]):
            continue
        matrix = [] if not any(matrix) else (matrix + [0] * 9)[:9]
        # A short holds a white level over 32767 as a negative number.
        found.append((name, black, white & 0xFFFF, tuple(matrix)))
    return found


def dcraw_rows():
    archive = generate.fetch(pin("dcraw"))
    with open(archive, encoding="latin-1") as f:
        text = f.read()
    start = text.index("const char *prefix;", text.index("void CLASS adobe_coeff"))
    table = text[start:text.index("double cam_xyz[4][3];", start)]
    makers = tuple(name + " " for name in MAKERS.values())
    found = rows(table, r'\{ "(?P<name>[^"]+)", (?P<numbers>[^{}]*\{[^{}]*\})')
    return [(name, -black if name.startswith(("Panasonic ", "Leica ")) else black & 0xFFFF, white, matrix)
            for name, black, white, matrix in found if name.startswith(makers)]


def libraw_rows():
    import tarfile
    with tarfile.open(generate.fetch(pin("LibRaw"))) as tar:
        member = next(entry for entry in tar.getmembers() if entry.name.endswith("/src/tables/colordata.cpp"))
        text = tar.extractfile(member).read().decode("latin-1")
    start = text.index("} table[] = {", text.index("LibRaw::adobe_coeff"))
    table = text[start:text.index("double cam_xyz[4][3];", start)]
    found = []
    for maker, name in MAKERS.items():
        pattern = (r"\{\s*LIBRAW_CAMERAMAKER_" + maker + r',\s*"(?P<name>[^"]*)",\s*(?P<numbers>[^{}]*\{[^{}]*\})')
        found += [(f"{name} {model}".rstrip(), *values) for model, *values in rows(table, pattern)]
    return found


def pin(name):
    return raw_vendor_build.load_pins()[name]


def text_of(table):
    lines = []
    for name, black, white, matrix in table:
        if "|" in name or not name.isascii():
            raise generate.GenerateError(f"a name the table's form cannot hold: {name}")
        lines.append(f"{name}|{black}|{white}|{','.join(map(str, matrix))}\n")
    return "".join(sorted(lines, key=str.lower))


def longest(table, name):
    found = [row for row in table if name.lower().startswith(row[0].lower())]
    return max(found, key=lambda row: len(row[0])) if found else None


def letters(name):
    """What the engine compares of a name."""
    return name.lower().replace(" ", "").replace("-", "")


def renamed(later, base):
    """LibRaw's rows under the longer names of dcraw that they cover with another matrix."""
    found = []
    for name, _, _, matrix in base:
        covering = [row for row in later if letters(name).startswith(letters(row[0]))]
        row = max(covering, key=lambda row: len(letters(row[0])), default=None)
        if row and letters(row[0]) != letters(name) and row[3] != matrix:
            found.append((name, *row[1:]))
    return found


def differing(later, base):
    """LibRaw's rows that change what the table answers. A row that shields a longer or equal name of dcraw stays too."""
    later = [row for row in later + renamed(later, base) if row[0] not in DCRAWS]
    kept = [row for row in later if (longest(base, row[0]) or ("", 0, 0, ()))[1:] != row[1:]]
    names = {row[0] for row in kept}
    return kept + [row for row in later if row[0] not in names and longest(kept, row[0]) is not None]


def files():
    base = dcraw_rows()
    later = differing(libraw_rows(), base)
    dcraw = pin("dcraw")
    libraw = pin("LibRaw")
    open_file = ("// Origin: https://dechifro.org/dcraw/dcraw.c (adobe_coeff)\n"
                 f"// Version: {dcraw['version']}, ported to C#.\n"
                 "// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).\n" + ATTESTATION +
                 "// Written by tools/conformance/raw_vendor_cameras.py; not to be edited.\n"
                 "namespace Darkraise.Imaging.Formats.Raw.Cameras;\n\ninternal static partial class CameraTable\n{\n"
                 f"    // {len(base)} rows: name|black|white|nine integers of 1/10,000 from XYZ (D65) to the camera's colours.\n"
                 '    private static ReadOnlySpan<byte> Rows =>\n        """\n' + text_of(base) + '"""u8;\n}\n')
    later_file = ("// Origin: https://www.libraw.org LibRaw/src/tables/colordata.cpp (adobe_coeff)\n"
                  f"// Version: {libraw['version']}, ported to C#.\n"
                  "// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).\n" + ATTESTATION +
                  "// Written by tools/conformance/raw_vendor_cameras.py; not to be edited.\n"
                  "namespace Darkraise.Imaging.Formats.Raw.Cameras;\n\ninternal static partial class CameraTable\n{\n"
                  "    static partial void LaterRows(ref ReadOnlySpan<byte> rows) =>\n"
                  '        rows =\n            """\n' + text_of(later) + '"""u8;\n}\n')
    return {OPEN: (open_file, len(base)), LATER: (later_file, len(later))}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    failed = 0
    for path, (text, count) in files().items():
        name = os.path.relpath(path, raw_vendor_build.REPO)
        if args.check:
            current = None
            if os.path.isfile(path):
                with open(path, encoding="utf-8") as f:
                    current = f.read()
            if current != text:
                print(f"{name} is not what the pinned sources give" if current else f"{name} is missing")
                failed = 1
            continue
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        print(name, count, "rows", len(text), "bytes", hashlib.sha256(text.encode()).hexdigest()[:12])
    return failed


if __name__ == "__main__":
    sys.exit(main())
