"""The committed vendor raw corpora, conformance/raw-vendor-<part>: cuts of the CC0 files of raw-vendor-full.

    python3 tools/conformance/raw_vendor_cut.py PART [ID...]            fetch the files, cut them, write PART's cases
    python3 tools/conformance/raw_vendor_cut.py PART --check [ID...]    fail when a cut or a reference would change

A cut is a camera's own file with fewer rows. The recipe of a case patches the numbers that state the height, in place, and
names the bytes the decoder reads; previews and the rest of the picture are left out. cases/<id>.cut holds the kept ranges
one after the other, and cases.json their places: a test puts them back into a file of the original length whose other bytes
are zeros, so every offset, inside maker notes too, is the camera's.

The reference is raw_vendor_reference (raw_vendor_build.py) on that file, and is kept only when it equals the reference on
the patched file with nothing left out. cases.json holds, per case, `facts` as raw_vendor_full.py writes them and
`samples`: size, SHA-256, probes, and `rows`, the first eight digits of the SHA-256 of each row, which name the first wrong
one. A Phase One's case has `corrected` too, in the same form. The recipes of a part are RECIPES of raw_vendor_cuts_<part>.py: {id: function(Cut)}; the ids are raw-vendor-full's, or those
of the file's own SOURCES, whose whole files no nightly run reads, with an optional suffix after two hyphens for a second cut
of the same file."""

import argparse
import hashlib
import importlib
import json
import os
import re
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import generate  # noqa: E402
import raw_vendor_build  # noqa: E402
import raw_vendor_full  # noqa: E402
import raw_vendor_tiff  # noqa: E402

TARGET = os.path.dirname(raw_vendor_build.SOURCE)  # and "-" and the part: .gitattributes puts conformance/*/cases in LFS
# Two kept ranges closer than this become one: a range costs a row of cases.json.
GAP = 64
# What a recipe keeps beyond the average share of its rows.
BLOCK = 4096


class Cut:
    """What a recipe works on: `data`, the whole file to patch in place, and the ranges to keep or to leave out."""

    def __init__(self, data):
        self.data, self.original = data, bytes(data)
        self.kept, self.dropped = [], []

    def keep(self, offset, length):
        self.kept.append((offset, min(offset + length, len(self.data))))

    def drop(self, offset, length):
        self.dropped.append((offset, min(offset + length, len(self.data))))

    def ranges(self):
        """Everything not dropped, and what is kept inside the dropped, in file order."""
        size = len(self.data)
        marks = [(0, size, True)] + [(*each, False) for each in self.dropped] + [(*each, True) for each in self.kept]
        edges = sorted({0, size} | {edge for start, end, _ in marks for edge in (start, end)})
        found = []
        for start, end in zip(edges, edges[1:]):
            wanted = [keep for low, high, keep in marks if low <= start and end <= high][-1]
            if not wanted:
                continue
            if found and start - found[-1][1] <= GAP:
                found[-1][1] = end
            else:
                found.append([start, end])
        return [(start, end - start) for start, end in found]


def share(count, unit=16):
    """count rounded up to a multiple of unit."""
    return -(-count // unit) * unit


def drop_previews(cut, tiff):
    """Leaves out every JPEG the directories name; returns the directories."""
    directories = tiff.every_directory()
    for entries in directories:
        if 513 in entries and 514 in entries:
            cut.drop(tiff.values(entries[513])[0], tiff.values(entries[514])[0])
    return directories


def tile_rows(width, rows, tag=lambda entries: True):
    """A recipe for a picture of tiles: its first row of tiles, up to column `width`, a whole number of tiles, and `rows` rows,
    at most a tile's height."""

    def recipe(cut):
        tiff = raw_vendor_tiff.Tiff(cut.data)
        directories = drop_previews(cut, tiff)
        raw = next(entries for entries in directories if {256, 257, 322, 324, 325} <= entries.keys() and tag(entries))
        across = width // tiff.values(raw[322])[0]
        tiles = list(zip(tiff.values(raw[324]), tiff.values(raw[325])))
        for index, (offset, length) in enumerate(tiles):
            if index >= across:
                cut.drop(offset, length)
        for entries in directories:
            if entries is not raw and 273 in entries and 279 in entries:
                for offset, length in zip(tiff.values(entries[273]), tiff.values(entries[279])):
                    cut.drop(offset, length)
        tiff.patch(raw[256], width)
        tiff.patch(raw[257], rows)

    return recipe


def tiff_rows(rows, tag=lambda entries: True, start=(273, 279), slack=2.0, base=0):
    """A recipe for a TIFF-like file whose picture is one strip decoded from the top: `rows` rows of the largest directory
    `tag` accepts. The strip's length tag keeps its value where a decoder tells the form by it. slack: the bytes kept, over
    the average of so many rows."""

    def recipe(cut):
        tiff = raw_vendor_tiff.Tiff(cut.data, base)
        directories = drop_previews(cut, tiff)
        sized = [entries for entries in directories if {256, 257, start[0], start[1]} <= entries.keys() and tag(entries)]
        raw = max(sized, key=lambda entries: tiff.values(entries[256])[0] * tiff.values(entries[257])[0])
        for entries in directories:
            if entries is raw or start[0] not in entries or start[1] not in entries:
                continue
            for offset, length in zip(tiff.values(entries[start[0]]), tiff.values(entries[start[1]])):
                cut.drop(offset, length)
        height = tiff.values(raw[257])[0]
        offset, length = tiff.values(raw[start[0]])[0], tiff.values(raw[start[1]])[0]
        cut.drop(offset, length)
        cut.keep(offset, int(length * rows / height * slack) + BLOCK)
        tiff.patch(raw[257], rows)
        return raw, tiff, height

    return recipe


def packed_rows(rows, **options):
    """tiff_rows for uncompressed and fixed-rate strips, whose decoder is told by the strip's length over the size."""

    def recipe(cut):
        raw, tiff, height = tiff_rows(rows, slack=1.0, **options)(cut)
        length = tiff.values(raw[279])[0]
        if length % height:
            raise generate.GenerateError(f"a strip of {length} bytes is not {height} equal rows")
        tiff.patch(raw[279], length // height * rows)

    return recipe


def write_sparse(path, size, data, ranges):
    with open(path, "wb") as f:
        f.truncate(size)
        for offset, length in ranges:
            f.seek(offset)
            f.write(data[offset:offset + length])


def reference(path, folder):
    """The facts, and the stages by their names in a case."""
    if path.lower().endswith(".gpr"):
        return raw_vendor_tiff.gpr_facts(path), {"samples": read_rows("samples", path, folder)}
    facts, error = raw_vendor_full.read_facts(path)
    if facts is None or facts["unpack"] != 0:
        raise generate.GenerateError(f"the reference refuses the cut: {error or facts['unpack']}")
    return facts, {name: read_rows(name, path, folder)
                   for name in ("samples", *(("corrected",) if "phaseOne" in facts else ()))}


def read_rows(name, path, folder):
    out = os.path.join(folder, name)
    result = raw_vendor_full.vc5(path, out) if path.lower().endswith(".gpr") else raw_vendor_full.reference(name, path, out)
    # LibRaw says of a damaged stream only this, and ends well.
    if result.returncode != 0 or "data corrupted" in result.stderr:
        raise generate.GenerateError(f"the reference gives no {name}: {result.stderr.strip()}")
    stage = raw_vendor_full.read_stage(out)
    with open(out, "rb") as f:
        f.readline()
        size = stage["width"] * stage["channels"] * (4 if stage["kind"] == "F32" else 2)
        stage["rows"] = [hashlib.sha256(f.read(size)).hexdigest()[:8] for _ in range(stage["height"])]
    return stage


def make(name, recipe, source, folder):
    extension = os.path.splitext(source["url"])[1]
    with open(generate.fetch(source), "rb") as f:
        cut = Cut(bytearray(f.read()))
    recipe(cut)
    size, ranges = len(cut.data), cut.ranges()
    path = os.path.join(folder, name + extension)
    write_sparse(path, size, cut.data, ranges)
    facts, stages = reference(path, folder)
    with open(path, "wb") as f:
        f.write(cut.data)
    whole = reference(path, folder)
    os.unlink(path)
    if whole != (facts, stages):
        named = [key for key in facts if facts[key] != whole[0].get(key)]
        named += [f"row {y} of {key}" for key, stage in stages.items()
                  for y, pair in enumerate(zip(stage["rows"], whole[1][key]["rows"])) if pair[0] != pair[1]]
        raise generate.GenerateError(f"{name}: the cut leaves out bytes the reference reads: {', '.join(named[:8])} differ")
    kept = b"".join(bytes(cut.data[offset:offset + length]) for offset, length in ranges)
    return kept, {"id": name, "file": f"cases/{name}.cut", "source": source["id"], "extension": extension.lower(),
                  "length": size, "ranges": [list(each) for each in ranges], "sha256": hashlib.sha256(kept).hexdigest(),
                  "facts": facts, **stages}


def write_cases(path, part, rows):
    document = {"schemaVersion": 1, "generator": "tools/conformance/raw_vendor_cut.py " + part}
    with open(path, "w", encoding="utf-8") as f:
        f.write(json.dumps(document, indent=2)[:-2] + ',\n  "cases": [\n')
        f.write(",\n".join("    " + json.dumps(row) for row in rows))
        f.write("\n  ]\n}\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("part")
    parser.add_argument("ids", nargs="*")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--out", metavar="DIR", help="writes the part there, not over the committed one")
    args = parser.parse_args()
    if not re.fullmatch(r"[a-z0-9-]+", args.part):
        parser.error("PART is a lower-case name")
    part = importlib.import_module("raw_vendor_cuts_" + args.part.replace("-", "_"))
    recipes = part.RECIPES
    sources = {entry["id"]: entry for entry in [*raw_vendor_full.load()["files"], *getattr(part, "SOURCES", [])]}
    raw_vendor_build.build(raw_vendor_build.load_pins())
    target = args.out or f"{TARGET}-{args.part}"
    path = os.path.join(target, "cases.json")
    rows = {}
    if os.path.isfile(path):
        with open(path, encoding="utf-8") as f:
            rows = {row["id"]: row for row in json.load(f)["cases"]}
    os.makedirs(os.path.join(target, "cases"), exist_ok=True)
    failed = 0
    for name, recipe in recipes.items():
        if args.ids and name not in args.ids:
            continue
        with tempfile.TemporaryDirectory(prefix="raw-vendor-") as folder:
            data, row = make(name, recipe, sources[name.split("--")[0]], folder)
        if args.check:
            if rows.get(name) != row:
                print(f"{name} would change")
                failed = 1
            continue
        with open(os.path.join(target, "cases", name + ".cut"), "wb") as f:
            f.write(data)
        rows[name] = row
        print(name, len(data), "bytes", len(row["ranges"]), "ranges", row["samples"]["width"], row["samples"]["height"],
              row["facts"]["decoder"], flush=True)
        write_cases(path, args.part, [rows[each] for each in recipes if each in rows])
    return failed


if __name__ == "__main__":
    sys.exit(main())
